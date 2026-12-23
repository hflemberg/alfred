using System.Security.Cryptography;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

// Reading is off unless the server setting says "enabled". It then covers every imported photo and PDF, in the background.
public sealed class ReceiptOptions
{
    public bool Enabled { get; set; }
    // The free tier allows 500 pages a month; the default leaves room for other checks.
    public int MonthlyLimit { get; set; } = 450;

    public static ReceiptOptions From(IConfiguration config) => new()
    {
        Enabled = config["ALFRED_RECEIPT_ANALYSIS"] == "enabled",
        MonthlyLimit = int.TryParse(config["ALFRED_RECEIPT_MONTHLY_LIMIT"], out var limit) ? Math.Clamp(limit, 0, 500) : 450
    };
}

public enum AnalyzeOutcome { Done, Disabled, NotFound, NotEligible, Changed, Unsupported, TooLarge, QuotaReached, Throttled, Refused, Failed, Unavailable }
public sealed record ImportResult(int Added, int Replaced);
public sealed record ReceiptRow(long Id, string FileName, string Status, string? Merchant, DateOnly? Date, decimal? Total, string? Currency,
    bool Document = false, int? Pages = null, long? ReceiptId = null, bool Accepted = false, string? Hold = null, string[]? With = null);
public sealed record ReceiptLineRow(string Text, decimal? Quantity, decimal? Amount);
public sealed record ReceiptDetail(ReceiptRow Row, List<ReceiptLineRow> Lines);

// Imports Drive references, reads files, groups them into receipts and links those to bank postings.
public sealed partial class ReceiptPipeline(IDbContextFactory<AlfredDb> factory, ReceiptDrive drive, ReceiptOptions options,
    ILogger<ReceiptPipeline> log, DocumentAnalyzer? analyzer = null)
{
    public const string Provider = "googledrive";
    public const string Pending = "Pending", Processing = "Processing", Read = "Read", Failed = "Failed", Unsupported = "Unsupported";
    const string SingleMerge = "single-image-1", OverlapMerge = "overlap-1";
    // Automatic reading gives up on a file after this many sends. The owner can still send it.
    const int Attempts = 3;
    static readonly TimeSpan Abandoned = TimeSpan.FromMinutes(10);
    // The test host runs as a single instance, so in-process locks serialize submissions and changes to receipts.
    readonly SemaphoreSlim editing = new(1, 1), reading = new(1, 1), converting = new(1, 1);
    readonly MemoryCache converted = new(new MemoryCacheOptions { SizeLimit = 32_000_000 });

    public bool AnalysisEnabled => options.Enabled && analyzer != null;

    // Idempotent: one row per file revision. Nothing is downloaded.
    public async Task<ImportResult> Import(CancellationToken ct)
    {
        await editing.WaitAsync(ct);
        try
        {
            var files = await drive.Images(ct);
            var folder = drive.Folder!;
            await using var db = await factory.CreateDbContextAsync(ct);
            var connection = await db.SourceConnections.SingleOrDefaultAsync(c => c.Provider == Provider, ct);
            if (connection == null)
            {
                db.Add(connection = new SourceConnection { Provider = Provider, ExternalId = "receipts", Name = "Google Drev", Status = "Connected" });
                await db.SaveChangesAsync(ct);
            }
            var setting = await db.ReceiptSettings.SingleOrDefaultAsync(ct);
            if (setting == null) db.Add(setting = new ReceiptSetting { ConnectionId = connection.ConnectionId });
            setting.FolderId = folder;
            var known = (await db.ReceiptImages.Where(i => i.ConnectionId == connection.ConnectionId).ToListAsync(ct))
                .GroupBy(i => i.FileId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
            int added = 0, replaced = 0;
            var affected = new HashSet<long>();
            foreach (var file in files.DistinctBy(f => f.Id))
            {
                var revisions = known.GetValueOrDefault(file.Id) ?? [];
                var image = revisions.SingleOrDefault(i => i.Revision == file.Revision);
                foreach (var old in revisions.Where(i => i != image && i.IsCurrent))
                {
                    old.IsCurrent = false;
                    replaced++;
                    if (old.ReceiptId is { } id) affected.Add(id);
                }
                if (image == null)
                {
                    db.Add(image = new ReceiptImage { ConnectionId = connection.ConnectionId, FileId = file.Id, Revision = file.Revision });
                    added++;
                }
                else if (!image.IsCurrent && image.ReceiptId is { } id) affected.Add(id);
                image.IsCurrent = true;
                image.FolderId = folder;
                image.FileName = file.Name;
                image.MimeType = file.MimeType;
                image.ContentHash = file.Md5;
            }
            // A replaced photo suspends the reading and any bank link until the owner has checked it again.
            foreach (var receipt in await db.Receipts.Where(r => affected.Contains(r.ReceiptId)).ToListAsync(ct))
            {
                receipt.GroupingState = "Pending";
                receipt.GroupingRevision++;
                receipt.CurrentExtractionId = null;
                receipt.PostingId = null;
                Forget(receipt);
                receipt.Evidence = Note(Replaced);
            }
            connection.LastSuccessUtc = connection.LastAttemptUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return new(added, replaced);
        }
        finally { editing.Release(); }
    }

    // One file the owner asked for, followed by grouping and matching.
    public async Task<AnalyzeOutcome> Analyze(long imageId, CancellationToken ct)
    {
        var outcome = await ReadFile(imageId, ct);
        if (outcome == AnalyzeOutcome.Done) await Reconcile(ct);
        return outcome;
    }

    // One background round. Importing and reading need the server setting; grouping and matching are local.
    public async Task RunAutomatic(CancellationToken ct)
    {
        if (AnalysisEnabled)
        {
            try { await Import(ct); }
            catch (Exception e) when (!ct.IsCancellationRequested) { Report(e); }
            List<long> waiting = [];
            if (!analyzer!.BackingOff)
            {
                await using var db = await factory.CreateDbContextAsync(ct);
                waiting = await db.ReceiptImages
                    .Where(i => i.IsCurrent && (i.Status == Pending || i.Status == Failed || i.Status == Processing)
                        && db.ReceiptSubmissions.Count(s => s.ReceiptImageId == i.ReceiptImageId) < Attempts)
                    .OrderBy(i => i.ReceiptImageId).Select(i => i.ReceiptImageId).ToListAsync(ct);
            }
            foreach (var id in waiting)
            {
                var outcome = await ReadFile(id, ct);
                if (outcome is AnalyzeOutcome.Disabled or AnalyzeOutcome.QuotaReached or AnalyzeOutcome.Throttled or AnalyzeOutcome.Refused
                    or AnalyzeOutcome.Unavailable)
                    break;
            }
        }
        await Reconcile(ct);
    }

    static DateTime Month(DateTime now) => new(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

    // Pages sent this month. A PDF counts one for each page the service reads.
    public async Task<(int Used, int Limit)> Quota(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var month = Month(DateTime.UtcNow);
        return (await db.ReceiptSubmissions.Where(s => s.SubmittedUtc >= month).SumAsync(s => s.Pages, ct), options.MonthlyLimit);
    }

    async Task<AnalyzeOutcome> ReadFile(long imageId, CancellationToken ct)
    {
        if (!AnalysisEnabled) return AnalyzeOutcome.Disabled;
        await reading.WaitAsync(ct);
        try
        {
            ReceiptImage image;
            ReceiptSubmission submission;
            string before;
            await using (var db = await factory.CreateDbContextAsync(ct))
            {
                var found = await db.ReceiptImages.SingleOrDefaultAsync(i => i.ReceiptImageId == imageId, ct);
                if (found == null) return AnalyzeOutcome.NotFound;
                var recent = DateTime.UtcNow - Abandoned;
                var eligible = found.IsCurrent && (found.Status is Pending or Failed || found.Status == Processing
                    && !await db.ReceiptSubmissions.AnyAsync(s => s.ReceiptImageId == imageId && s.SubmittedUtc > recent, ct));
                if (!eligible) return AnalyzeOutcome.NotEligible;
                var now = DateTime.UtcNow;
                var month = Month(now);
                if (await db.ReceiptSubmissions.Where(s => s.SubmittedUtc >= month).SumAsync(s => s.Pages, ct) >= options.MonthlyLimit)
                    return AnalyzeOutcome.QuotaReached;
                if (analyzer!.CoolingDown) return AnalyzeOutcome.Throttled;
                image = found;
                before = found.Status == Processing ? Pending : found.Status;
                image.Status = Processing;
                db.Add(submission = new ReceiptSubmission { ReceiptImageId = imageId, SubmittedUtc = now });
                await db.SaveChangesAsync(ct);
            }

            Prepared prepared;
            try
            {
                (byte[] Bytes, string Type)? downloaded;
                try { downloaded = await drive.Content(image.FileId, ct); }
                // Drive or its sign-in is down: that would hit every file, so the round ends.
                catch (Exception e) when (!ct.IsCancellationRequested && ServiceWide(e))
                {
                    Report(e);
                    return await NotSent(imageId, submission, before, AnalyzeOutcome.Unavailable, ct);
                }
                if (downloaded is not var (content, _))
                    return await NotSent(imageId, submission, Pending, AnalyzeOutcome.Changed, ct);
                // The stored reference must still describe the bytes that are about to be read.
                if (image.ContentHash is { } hash && !hash.Equals(Convert.ToHexString(MD5.HashData(content)), StringComparison.OrdinalIgnoreCase))
                    return await NotSent(imageId, submission, Pending, AnalyzeOutcome.Changed, ct);
                if (PhotoPreparer.ForAnalysis(content) is not { } ready)
                    return await NotSent(imageId, submission, Unsupported,
                        PhotoPreparer.IsPdf(content) ? AnalyzeOutcome.TooLarge : AnalyzeOutcome.Unsupported, ct);
                prepared = ready;
                var pages = prepared.Document ? Math.Min(prepared.Pages ?? PhotoPreparer.PagesRead, PhotoPreparer.PagesRead) : 1;
                await using var db = await factory.CreateDbContextAsync(ct);
                await db.ReceiptImages.Where(i => i.ReceiptImageId == imageId)
                    .ExecuteUpdateAsync(u => u.SetProperty(i => i.PageCount, prepared.Document ? prepared.Pages : null), ct);
                var month = Month(submission.SubmittedUtc);
                var others = await db.ReceiptSubmissions
                    .Where(s => s.SubmittedUtc >= month && s.ReceiptSubmissionId != submission.ReceiptSubmissionId).SumAsync(s => s.Pages, ct);
                if (others + pages > options.MonthlyLimit)
                    return await NotSent(imageId, submission, Pending, AnalyzeOutcome.QuotaReached, ct);
                await db.ReceiptSubmissions.Where(s => s.ReceiptSubmissionId == submission.ReceiptSubmissionId)
                    .ExecuteUpdateAsync(u => u.SetProperty(s => s.Pages, pages), ct);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                Report(e);
                return await NotSent(imageId, submission, Pending, AnalyzeOutcome.Failed, ct);
            }
            var bytes = prepared.Bytes;

            try
            {
                var raw = await analyzer!.Analyze(bytes, ct);
                await Store(imageId, raw, prepared.Document, ct);
                log.LogInformation("Receipt image read");
                return AnalyzeOutcome.Done;
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                Report(e);
                var failure = e as AnalyzerException;
                var outcome = failure?.Failure switch
                {
                    AnalyzerFailure.Throttled => AnalyzeOutcome.Throttled,
                    AnalyzerFailure.Refused => AnalyzeOutcome.Refused,
                    AnalyzerFailure.Unavailable => AnalyzeOutcome.Unavailable,
                    _ => AnalyzeOutcome.Failed
                };
                if (failure is { Accepted: false })
                {
                    // Not accepted, so nothing was read. Only a file the service cannot read uses up an attempt.
                    if (failure.Failure != AnalyzerFailure.Rejected) return await NotSent(imageId, submission, before, outcome, ct);
                    await using var db = await factory.CreateDbContextAsync(ct);
                    await db.ReceiptSubmissions.Where(s => s.ReceiptSubmissionId == submission.ReceiptSubmissionId)
                        .ExecuteUpdateAsync(u => u.SetProperty(s => s.Pages, 0), ct);
                }
                await SetStatus(imageId, Failed, ct);
                return outcome;
            }
            finally { Array.Clear(bytes); }
        }
        finally { reading.Release(); }
    }

    static bool ServiceWide(Exception e) => e is not HttpRequestException { StatusCode: { } status }
        || status is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.TooManyRequests || (int)status >= 500;

    // Never log messages or payloads: they can carry identifiers or receipt text.
    void Report(Exception e) => log.LogWarning("Receipt reading failed {Type}", e.GetType().Name);

    async Task SetStatus(long imageId, string status, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.ReceiptImages.Where(i => i.ReceiptImageId == imageId).ExecuteUpdateAsync(u => u.SetProperty(i => i.Status, status), ct);
    }

    // Nothing was accepted for reading, so the attempt does not count against the monthly limit.
    async Task<AnalyzeOutcome> NotSent(long imageId, ReceiptSubmission submission, string status, AnalyzeOutcome outcome, CancellationToken ct)
    {
        await using (var db = await factory.CreateDbContextAsync(ct))
            await db.ReceiptSubmissions.Where(s => s.ReceiptSubmissionId == submission.ReceiptSubmissionId).ExecuteDeleteAsync(ct);
        await SetStatus(imageId, status, ct);
        return outcome;
    }

    // The raw result is kept as long as the receipt. A file that is new gets a receipt of its own, to be grouped later.
    async Task Store(long imageId, string raw, bool document, CancellationToken ct)
    {
        var parsed = ReceiptReading.Parse(raw, document);
        await editing.WaitAsync(ct);
        try
        {
            await Write(async db =>
            {
                var image = await db.ReceiptImages.SingleAsync(i => i.ReceiptImageId == imageId, ct);
                db.Add(new ImageExtraction { ReceiptImageId = imageId, EngineVersion = parsed.Engine, RawJson = raw, Confidence = parsed.Confidence });
                var receipt = image.ReceiptId is { } id ? await db.Receipts.SingleAsync(r => r.ReceiptId == id, ct) : null;
                if (receipt == null) db.Add(receipt = new Receipt());
                await db.SaveChangesAsync(ct);
                image.ReceiptId = receipt.ReceiptId;
                image.Position ??= 1;
                image.Status = Read;
                await db.SaveChangesAsync(ct);
                await Rebuild(db, receipt, ct);
                return true;
            }, ct);
        }
        finally { editing.Release(); }
    }

    public async Task<IResult?> Image(long imageId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var file = await db.ReceiptImages.AsNoTracking().SingleOrDefaultAsync(i => i.ReceiptImageId == imageId && i.IsCurrent, ct);
        // Folder membership is checked on every request, also when the picture is cached.
        if (file == null || await drive.Listed(file.FileId, ct) is not { } type) return null;
        if (type is "image/jpeg" or "image/png" or "image/gif" or "image/webp" or "application/pdf")
            return await Download(file.FileId, ct) is var (bytes, shown) ? Results.Bytes(bytes, shown) : null;

        // Formats a browser cannot show are converted: one at a time on the small instance, and only once.
        var key = (file.FileId, file.Revision, file.ContentHash);
        if (!converted.TryGetValue(key, out (byte[] Bytes, string Type) picture))
        {
            await converting.WaitAsync(ct);
            try
            {
                if (!converted.TryGetValue(key, out picture))
                {
                    if (await Download(file.FileId, ct) is not { } made) return null;
                    picture = made;
                    converted.Set(key, picture, new MemoryCacheEntryOptions()
                        .SetSize(picture.Bytes.Length).SetSlidingExpiration(TimeSpan.FromMinutes(30)));
                }
            }
            finally { converting.Release(); }
        }
        return Results.Bytes(picture.Bytes, picture.Type);
    }

    async Task<(byte[] Bytes, string Type)?> Download(string file, CancellationToken ct) =>
        await drive.Content(file, ct) is var (content, _) ? PhotoPreparer.ForDisplay(content) : null;
}

public static class ReceiptPipelineSetup
{
    // Needs saved data. The analyzer exists only in Azure, where the app identity signs in without keys.
    public static void AddReceiptPipeline(this IServiceCollection services, IConfiguration config, bool cloud)
    {
        if (string.IsNullOrWhiteSpace(config["Alfred:Database"])) return;
        services.AddSingleton(ReceiptOptions.From(config));
        services.AddSingleton<ReceiptPipeline>();
        services.AddHostedService<ReceiptWorker>();
        var endpoint = config["ALFRED_DOCUMENT_ENDPOINT"];
        if (!cloud || !DocumentAnalyzer.ValidEndpoint(endpoint)) return;
        services.AddSingleton(provider =>
        {
            var identity = new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned);
            var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 4_000_000 };
            return new DocumentAnalyzer(http, new Uri(endpoint!), async ct => (await identity.GetTokenAsync(
                new TokenRequestContext(["https://cognitiveservices.azure.com/.default"]), ct)).Token, TimeSpan.FromSeconds(2),
                provider.GetRequiredService<ILogger<ReceiptPipeline>>());
        });
    }
}

// Keeps receipts current without the owner: new files, then grouping and bank matching.
public sealed class ReceiptWorker(ReceiptPipeline pipeline, ILogger<ReceiptPipeline> log) : BackgroundService
{
    static readonly TimeSpan Start = TimeSpan.FromMinutes(1), Interval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(Start, ct);
            using var timer = new PeriodicTimer(Interval);
            do
            {
                try { await pipeline.RunAutomatic(ct); }
                catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning("Receipt round failed {Type}", e.GetType().Name); }
            }
            while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}
