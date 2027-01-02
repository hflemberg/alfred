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

public enum AnalyzeOutcome { Done, Disabled, NotFound, NotEligible, Changed, Unsupported, TooLarge, QuotaReached, Throttled, Refused, Failed, Unavailable, Skipped }
public sealed record ImportResult(int Added, int Replaced);
public sealed record ReceiptRow(long Id, string FileName, string Status, string? Merchant, DateOnly? Date, decimal? Total, string? Currency,
    bool Document = false, int? Pages = null, long? ReceiptId = null, bool Accepted = false, string? Hold = null, string[]? With = null, string Picture = "",
    DateTime? Captured = null, DateTime? Uploaded = null);
public sealed record ReceiptLineRow(string Text, decimal? Quantity, decimal? Amount, string? Comment = null, decimal? UnitPrice = null);
public sealed record ReceiptDetail(ReceiptRow Row, List<ReceiptLineRow> Lines);

// Imports Drive references, reads files, groups them into receipts and links those to bank postings.
public sealed partial class ReceiptPipeline(IDbContextFactory<AlfredDb> factory, ReceiptDrive drive, ReceiptOptions options,
    ILogger<ReceiptPipeline> log, DocumentAnalyzer? analyzer = null)
{
    public const string Provider = "googledrive";
    public const string Pending = "Pending", Processing = "Processing", Read = "Read", Failed = "Failed", Unsupported = "Unsupported";
    const string SingleMerge = "single-image-1", OverlapMerge = "overlap-1";
    // Automatic reading gives up on a file the service cannot read after this many sends. The owner can still send it.
    // A file whose readings were lost this often may be fine, so it is tried again after a week.
    const int Attempts = 3;
    static readonly TimeSpan Later = TimeSpan.FromDays(7);
    // So many files skipped in a row is probably not about the files.
    const int Skips = 3;
    static readonly TimeSpan Abandoned = TimeSpan.FromMinutes(10);
    // The test host runs as a single instance, so in-process locks serialize submissions and changes to receipts.
    readonly SemaphoreSlim editing = new(1, 1), reading = new(1, 1), converting = new(1, 1);
    readonly MemoryCache converted = new(new MemoryCacheOptions { SizeLimit = 64_000_000 });

    public bool AnalysisEnabled => options.Enabled && analyzer != null;

    // Files that could not be fetched, converted or sent wait 30 minutes, doubling up to a day, so others get their turn.
    readonly System.Collections.Concurrent.ConcurrentDictionary<long, (int Times, DateTime Until)> deferred = new();

    // Forgets the waits and pictures held in memory, as a restart does.
    public void Resume() { deferred.Clear(); converted.Clear(); }

    void Defer(long id)
    {
        var times = deferred.GetValueOrDefault(id).Times;
        deferred[id] = (times + 1, DateTime.UtcNow + Backoff(times));
    }

    static TimeSpan Backoff(int times) => TimeSpan.FromMinutes(Math.Min(1440, 30 << Math.Min(times, 6)));

    // Accepted readings that were lost one after the other point to a common cause: the status, the result address,
    // the time it takes or storing it. Each costs pages, so rounds wait, longer for each one. Kept in the database.
    async Task<bool> Stalled(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var read = await db.ReceiptSubmissions.Where(s => s.Result == "Read").MaxAsync(s => (long?)s.ReceiptSubmissionId, ct) ?? 0;
        var lost = db.ReceiptSubmissions.Where(s => s.ReceiptSubmissionId > read && s.Result == null && s.Pages > 0);
        var count = await lost.CountAsync(ct);
        return count >= 2 && DateTime.UtcNow < await lost.MaxAsync(s => s.SubmittedUtc, ct) + Backoff(count - 2);
    }

    // Idempotent: one row per file revision. Nothing is downloaded.
    public async Task<ImportResult> Import(CancellationToken ct)
    {
        await editing.WaitAsync(ct);
        try
        {
            var folder = await Folder(ct) ?? throw new InvalidOperationException();
            var files = await drive.Images(folder, ct);
            return await Write(async db =>
            {
                var (connection, _) = await Source(db, ct);
                var known = (await db.ReceiptImages.Where(i => i.ConnectionId == connection.ConnectionId).ToListAsync(ct))
                    .GroupBy(i => i.FileId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
                int added = 0, replaced = 0;
                var affected = new HashSet<long>();
                var changes = new List<(ReceiptImage Old, ReceiptImage New)>();
                foreach (var file in files.DistinctBy(f => f.Id))
                {
                    var revisions = known.GetValueOrDefault(file.Id) ?? [];
                    // A deleted picture stays deleted, also when it is moved back or changed.
                    if (revisions.Any(i => i.DeletedUtc != null)) continue;
                    var image = revisions.SingleOrDefault(i => i.Revision == file.Revision);
                    var outdated = revisions.Where(i => i != image && i.IsCurrent).ToList();
                    foreach (var old in outdated)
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
                    changes.AddRange(outdated.Select(old => (old, image)));
                    image.IsCurrent = true;
                    image.FolderId = folder;
                    image.FileName = file.Name;
                    image.MimeType = file.MimeType;
                    image.ContentHash = file.Md5;
                    // Also filled in for pictures imported before these were kept.
                    image.CapturedUtc = file.Captured;
                    image.UploadedUtc = file.Uploaded;
                }
                await db.SaveChangesAsync(ct);
                // An approved receipt stays approved, with its values, comment and match, when a file is replaced. A picture
                // not yet approved is judged again from its new content.
                foreach (var receipt in await db.Receipts.Where(r => affected.Contains(r.ReceiptId)).ToListAsync(ct))
                {
                    receipt.GroupingRevision++;
                    if (Accepted(receipt.GroupingState))
                    {
                        // Saved lines are kept like everything else the owner approved.
                        if (!await Edited(db, receipt, ct) || await Saved(db, receipt, ct)) await Keep(db, receipt, ct);
                        foreach (var (old, image) in changes.Where(c => c.Old.ReceiptId == receipt.ReceiptId
                            && (c.New.ReceiptId == null || c.New.ReceiptId == receipt.ReceiptId)))
                        {
                            var position = old.Position;
                            old.Position = null;
                            await db.SaveChangesAsync(ct);
                            (image.ReceiptId, image.Position) = (receipt.ReceiptId, position ?? image.Position);
                        }
                        continue;
                    }
                    receipt.GroupingState = "Pending";
                    receipt.CurrentExtractionId = null;
                    receipt.PostingId = null;
                    Forget(receipt);
                    receipt.Evidence = Note(Replaced);
                }
                connection.LastSuccessUtc = connection.LastAttemptUtc = DateTime.UtcNow;
                return new ImportResult(added, replaced);
            }, ct);
        }
        finally { editing.Release(); }
    }

    // Where new pictures come from: the owner's choice, else the configured folder.
    public async Task<string?> Folder(CancellationToken ct)
    {
        if (drive.Folder is not { } configured) return null;
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.ReceiptSettings.Select(s => s.FolderId).SingleOrDefaultAsync(ct) is { Length: > 0 } chosen ? chosen : configured;
    }

    // Only a folder the service account can see may be chosen. What is already imported stays as it is.
    public async Task<bool> ChooseFolder(string folder, CancellationToken ct)
    {
        if ((await drive.Folders(ct)).All(f => f.Id != folder)) return false;
        await editing.WaitAsync(ct);
        try
        {
            return await Write(async db =>
            {
                var (_, setting) = await Source(db, ct);
                setting.FolderId = folder == drive.Folder ? "" : folder;
                return true;
            }, ct);
        }
        finally { editing.Release(); }
    }

    // The one source of pictures and its setting, made when first needed.
    static async Task<(SourceConnection, ReceiptSetting)> Source(AlfredDb db, CancellationToken ct)
    {
        var connection = await db.SourceConnections.SingleOrDefaultAsync(c => c.Provider == Provider, ct);
        if (connection == null)
        {
            db.Add(connection = new SourceConnection { Provider = Provider, ExternalId = "receipts", Name = "Google Drev", Status = "Connected" });
            await db.SaveChangesAsync(ct);
        }
        var setting = await db.ReceiptSettings.SingleOrDefaultAsync(ct);
        if (setting == null) db.Add(setting = new ReceiptSetting { ConnectionId = connection.ConnectionId });
        return (connection, setting);
    }

    // A file is only fetched while it is in the folder it was imported from.
    string From(ReceiptImage file) => file.FolderId is { Length: > 0 } folder ? folder : drive.Folder ?? "";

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
            if (!analyzer!.BackingOff && !await Stalled(ct)) await ReadWaiting(ct);
        }
        await Reconcile(ct);
    }

    async Task ReadWaiting(CancellationToken ct)
    {
        List<long> waiting;
        await using (var db = await factory.CreateDbContextAsync(ct))
        {
            var recent = DateTime.UtcNow - Later;
            waiting = (await db.ReceiptImages
                .Where(i => i.IsCurrent && (i.Status == Pending || i.Status == Failed || i.Status == Processing))
                .Select(i => new
                {
                    Id = i.ReceiptImageId,
                    Answered = db.ReceiptSubmissions.Count(s => s.ReceiptImageId == i.ReceiptImageId && s.Result == "Rejected"),
                    Lost = db.ReceiptSubmissions.Count(s => s.ReceiptImageId == i.ReceiptImageId && s.Result == null),
                    Last = db.ReceiptSubmissions.Where(s => s.ReceiptImageId == i.ReceiptImageId).Max(s => (DateTime?)s.SubmittedUtc)
                }).ToListAsync(ct))
                .Where(i => i.Answered < Attempts && (i.Lost < Attempts || i.Last < recent)
                    && !(deferred.TryGetValue(i.Id, out var wait) && wait.Until > DateTime.UtcNow))
                // Files that have lost nothing go first, so one that always fails does not stand in front.
                .OrderBy(i => i.Lost).ThenBy(i => i.Id).Select(i => i.Id).ToList();
        }
        var skipped = 0;
        foreach (var id in waiting)
        {
            var outcome = await ReadFile(id, ct);
            if (outcome is AnalyzeOutcome.Disabled or AnalyzeOutcome.QuotaReached or AnalyzeOutcome.Throttled or AnalyzeOutcome.Refused
                or AnalyzeOutcome.Unavailable)
                break;
            if (outcome == AnalyzeOutcome.Skipped)
            {
                Defer(id);
                if (++skipped < Skips) continue;
                analyzer!.BackOff();
                break;
            }
            skipped = 0;
            deferred.TryRemove(id, out _);
            if (outcome == AnalyzeOutcome.Failed && await Stalled(ct)) break;
        }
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
                try { downloaded = await drive.Content(image.FileId, From(image), ct); }
                catch (Exception e) when (!ct.IsCancellationRequested)
                {
                    Report(e);
                    // Drive refusing everything ends the round. Anything else may be this one file.
                    if (!ServiceWide(e)) return await NotSent(imageId, submission, before, AnalyzeOutcome.Skipped, ct);
                    // It may still be about this file, so the next round starts with the others.
                    Defer(imageId);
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
                return await NotSent(imageId, submission, before, AnalyzeOutcome.Skipped, ct);
            }
            var bytes = prepared.Bytes;

            try
            {
                var raw = await analyzer!.Analyze(bytes, ct);
                await Store(imageId, submission.ReceiptSubmissionId, raw, prepared.Document, ct);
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
                    AnalyzerFailure.Failed when !failure.Accepted => AnalyzeOutcome.Skipped,
                    _ => AnalyzeOutcome.Failed
                };
                // Not accepted, so nothing was read. Only a file the service cannot read uses up an attempt.
                if (failure is { Accepted: false } && failure.Failure != AnalyzerFailure.Rejected)
                    return await NotSent(imageId, submission, before, outcome, ct);
                if (failure?.Failure == AnalyzerFailure.Rejected)
                {
                    await using var db = await factory.CreateDbContextAsync(ct);
                    // An accepted request is billed, also when the file then turns out to be unreadable.
                    var pages = failure.Accepted ? 1 : 0;
                    await db.ReceiptSubmissions.Where(s => s.ReceiptSubmissionId == submission.ReceiptSubmissionId)
                        .ExecuteUpdateAsync(u => u.SetProperty(s => s.Result, "Rejected").SetProperty(s => s.Pages, s => s.Pages * pages), ct);
                    outcome = AnalyzeOutcome.Failed;
                }
                await SetStatus(imageId, Failed, ct);
                return outcome;
            }
            finally { Array.Clear(bytes); }
        }
        finally { reading.Release(); }
    }

    static bool ServiceWide(Exception e) => e is HttpRequestException { StatusCode: { } status }
        && (status is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.TooManyRequests || (int)status >= 500);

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
    async Task Store(long imageId, long submission, string raw, bool document, CancellationToken ct)
    {
        var parsed = ReceiptReading.Parse(raw, document);
        await editing.WaitAsync(ct);
        try
        {
            await Write(async db =>
            {
                var image = await db.ReceiptImages.SingleAsync(i => i.ReceiptImageId == imageId, ct);
                // Deleted while it was being read: the result is dropped.
                if (image.DeletedUtc != null)
                {
                    await db.ReceiptSubmissions.Where(s => s.ReceiptSubmissionId == submission)
                        .ExecuteUpdateAsync(u => u.SetProperty(s => s.Result, "Read"), ct);
                    return true;
                }
                db.Add(new ImageExtraction { ReceiptImageId = imageId, EngineVersion = parsed.Engine, RawJson = raw, Confidence = parsed.Confidence });
                var receipt = image.ReceiptId is { } id ? await db.Receipts.SingleAsync(r => r.ReceiptId == id, ct) : null;
                if (receipt == null) db.Add(receipt = new Receipt());
                await db.SaveChangesAsync(ct);
                image.ReceiptId = receipt.ReceiptId;
                image.Position ??= 1;
                image.Status = Read;
                await db.SaveChangesAsync(ct);
                await Rebuild(db, receipt, ct);
                await db.ReceiptSubmissions.Where(s => s.ReceiptSubmissionId == submission)
                    .ExecuteUpdateAsync(u => u.SetProperty(s => s.Result, "Read"), ct);
                return true;
            }, ct);
        }
        finally { editing.Release(); }
    }

    // Names one revision of a file in picture addresses without saying anything about it.
    static string Version(ReceiptImage file) => Convert.ToHexStringLower(
        SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{file.FileId}|{file.Revision}|{file.ContentHash}")))[..16];

    // side 0 is the file as it is. Folder membership is checked on every request, also when the picture is cached.
    public async Task<(byte[] Bytes, string Type, string Version)?> Image(long imageId, int side, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var file = await db.ReceiptImages.AsNoTracking().SingleOrDefaultAsync(i => i.ReceiptImageId == imageId && i.IsCurrent, ct);
        if (file == null || await drive.Find(file.FileId, From(file), ct) is not { } found) return null;
        if (found.Type == "application/pdf") side = 0;
        (byte[] Bytes, string Type) picture;
        var key = (file.FileId, file.Revision, file.ContentHash, side);
        if (converted.TryGetValue(key, out picture)) return (picture.Bytes, picture.Type, Version(file));

        // Originals a browser can show are passed on as they are and not kept.
        if (side == 0 && found.Type is "image/jpeg" or "image/png" or "image/gif" or "image/webp" or "application/pdf")
            return await drive.Download(file.FileId, found.Type, ct) is var (original, type) ? (original, type, Version(file)) : null;

        if (side > 0 && await drive.Thumbnail(found, side, ct) is { } rendition) picture = rendition;
        else
        {
            // Made here: one at a time on the small instance, and only once.
            await converting.WaitAsync(ct);
            try
            {
                if (!converted.TryGetValue(key, out picture))
                {
                    if (await drive.Download(file.FileId, found.Type, ct) is not var (content, _)) return null;
                    picture = PhotoPreparer.ForDisplay(content, side);
                }
            }
            finally { converting.Release(); }
        }
        converted.Set(key, picture, new MemoryCacheEntryOptions()
            .SetSize(picture.Bytes.Length).SetSlidingExpiration(TimeSpan.FromHours(2)));
        return (picture.Bytes, picture.Type, Version(file));
    }
}

public static class ReceiptPipelineSetup
{
    // Needs saved data. The analyzer exists only in Azure, where the app identity signs in without keys.
    public static void AddReceiptPipeline(this IServiceCollection services, IConfiguration config, bool cloud)
    {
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
