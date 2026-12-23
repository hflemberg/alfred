using System.Security.Cryptography;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using Microsoft.EntityFrameworkCore;

// Reading is off unless the server setting says "enabled". Each image still needs its own owner action.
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

public enum AnalyzeOutcome { Done, Disabled, NotFound, NotEligible, Changed, Unsupported, TooLarge, QuotaReached, Throttled, Refused, Failed }
public sealed record ImportResult(int Added, int Replaced);
public sealed record ReceiptRow(long Id, string FileName, string Status, string? Merchant, DateOnly? Date, decimal? Total, string? Currency);
public sealed record ReceiptLineRow(string Text, decimal? Quantity, decimal? Amount);
public sealed record ReceiptDetail(ReceiptRow Row, List<ReceiptLineRow> Lines);

// Imports Drive references, reads single images on request and stores the unconfirmed result.
public sealed class ReceiptPipeline(IDbContextFactory<AlfredDb> factory, ReceiptDrive drive, ReceiptOptions options,
    ILogger<ReceiptPipeline> log, DocumentAnalyzer? analyzer = null)
{
    public const string Provider = "googledrive";
    public const string Pending = "Pending", Processing = "Processing", Read = "Read", Failed = "Failed", Unsupported = "Unsupported";
    const string MergeVersion = "single-image-1";
    // Free tier file limit.
    const int MaximumBytes = 4_000_000;
    static readonly TimeSpan Abandoned = TimeSpan.FromMinutes(10);
    // The test host runs as a single instance, so in-process locks serialize imports and submissions.
    readonly SemaphoreSlim importing = new(1, 1), reading = new(1, 1);

    public bool AnalysisEnabled => options.Enabled && analyzer != null;

    // Idempotent: one row per file revision. Nothing is downloaded.
    public async Task<ImportResult> Import(CancellationToken ct)
    {
        await importing.WaitAsync(ct);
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
            }
            connection.LastSuccessUtc = connection.LastAttemptUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return new(added, replaced);
        }
        finally { importing.Release(); }
    }

    public async Task<AnalyzeOutcome> Analyze(long imageId, CancellationToken ct)
    {
        if (!AnalysisEnabled) return AnalyzeOutcome.Disabled;
        await reading.WaitAsync(ct);
        try
        {
            ReceiptImage image;
            ReceiptSubmission submission;
            await using (var db = await factory.CreateDbContextAsync(ct))
            {
                var found = await db.ReceiptImages.SingleOrDefaultAsync(i => i.ReceiptImageId == imageId, ct);
                if (found == null) return AnalyzeOutcome.NotFound;
                var recent = DateTime.UtcNow - Abandoned;
                var eligible = found.IsCurrent && (found.Status is Pending or Failed || found.Status == Processing
                    && !await db.ReceiptSubmissions.AnyAsync(s => s.ReceiptImageId == imageId && s.SubmittedUtc > recent, ct));
                if (!eligible) return AnalyzeOutcome.NotEligible;
                var now = DateTime.UtcNow;
                var month = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
                if (await db.ReceiptSubmissions.CountAsync(s => s.SubmittedUtc >= month, ct) >= options.MonthlyLimit)
                    return AnalyzeOutcome.QuotaReached;
                if (analyzer!.CoolingDown) return AnalyzeOutcome.Throttled;
                image = found;
                image.Status = Processing;
                db.Add(submission = new ReceiptSubmission { ReceiptImageId = imageId, SubmittedUtc = now });
                await db.SaveChangesAsync(ct);
            }

            byte[] bytes;
            try
            {
                if (image.MimeType is not ("image/jpeg" or "image/png"))
                    return await NotSent(imageId, submission, Unsupported, AnalyzeOutcome.Unsupported, ct);
                if (await drive.Content(image.FileId, ct) is not var (content, _))
                    return await NotSent(imageId, submission, Pending, AnalyzeOutcome.Changed, ct);
                // The stored reference must still describe the bytes that are about to be read.
                if (image.ContentHash is { } hash && !hash.Equals(Convert.ToHexString(MD5.HashData(content)), StringComparison.OrdinalIgnoreCase))
                    return await NotSent(imageId, submission, Pending, AnalyzeOutcome.Changed, ct);
                if (content.Length > MaximumBytes)
                    return await NotSent(imageId, submission, Unsupported, AnalyzeOutcome.TooLarge, ct);
                bytes = content;
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                Report(e);
                return await NotSent(imageId, submission, Pending, AnalyzeOutcome.Failed, ct);
            }

            try
            {
                var raw = await analyzer!.Analyze(bytes, ct);
                await Store(imageId, raw, ct);
                log.LogInformation("Receipt image read");
                return AnalyzeOutcome.Done;
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                Report(e);
                await SetStatus(imageId, Failed, ct);
                return (e as AnalyzerException)?.Failure switch
                {
                    AnalyzerFailure.Throttled => AnalyzeOutcome.Throttled,
                    AnalyzerFailure.Refused => AnalyzeOutcome.Refused,
                    _ => AnalyzeOutcome.Failed
                };
            }
            finally { Array.Clear(bytes); }
        }
        finally { reading.Release(); }
    }

    // Never log messages or payloads: they can carry identifiers or receipt text.
    void Report(Exception e) => log.LogWarning("Receipt reading failed {Type}", e.GetType().Name);

    async Task SetStatus(long imageId, string status, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.ReceiptImages.Where(i => i.ReceiptImageId == imageId).ExecuteUpdateAsync(u => u.SetProperty(i => i.Status, status), ct);
    }

    // Nothing left the server, so the attempt does not count against the monthly limit.
    async Task<AnalyzeOutcome> NotSent(long imageId, ReceiptSubmission submission, string status, AnalyzeOutcome outcome, CancellationToken ct)
    {
        await using (var db = await factory.CreateDbContextAsync(ct))
            await db.ReceiptSubmissions.Where(s => s.ReceiptSubmissionId == submission.ReceiptSubmissionId).ExecuteDeleteAsync(ct);
        await SetStatus(imageId, status, ct);
        return outcome;
    }

    // Raw reading, provisional one-photo receipt, merged version and lines are saved together.
    async Task Store(long imageId, string raw, CancellationToken ct)
    {
        var parsed = ReceiptReading.Parse(raw);
        await using var strategyContext = await factory.CreateDbContextAsync(ct);
        await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var image = await db.ReceiptImages.SingleAsync(i => i.ReceiptImageId == imageId, ct);
            var source = new ImageExtraction { ReceiptImageId = imageId, EngineVersion = parsed.Engine, RawJson = raw, Confidence = parsed.Confidence };
            db.Add(source);
            var receipt = image.ReceiptId is { } id ? await db.Receipts.SingleAsync(r => r.ReceiptId == id, ct) : null;
            if (receipt == null) db.Add(receipt = new Receipt());
            await db.SaveChangesAsync(ct);
            image.ReceiptId = receipt.ReceiptId;
            image.Position ??= 1;
            image.Status = Read;
            var merged = new ReceiptExtraction
            {
                ReceiptId = receipt.ReceiptId, GroupingRevision = receipt.GroupingRevision, MergeVersion = MergeVersion,
                MergedJson = JsonSerializer.Serialize(parsed), Merchant = parsed.Merchant, PurchaseDate = parsed.PurchaseDate,
                Total = parsed.Total, Currency = parsed.Currency
            };
            db.Add(merged);
            await db.SaveChangesAsync(ct);
            db.Add(new ExtractionInput { ExtractionId = merged.ExtractionId, ImageExtractionId = source.ImageExtractionId, Position = 1 });
            var position = 0;
            db.AddRange(parsed.Lines.Select(line => new ReceiptLine
            {
                ExtractionId = merged.ExtractionId, Position = ++position, OriginalText = line.Text, Quantity = line.Quantity,
                UnitPrice = line.UnitPrice, Amount = line.Amount,
                SourceReferences = JsonSerializer.Serialize(new { source.ImageExtractionId, Line = position })
            }));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
    }

    async Task<List<(ReceiptRow Row, long? ExtractionId)>> Current(long? imageId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var images = await db.ReceiptImages.AsNoTracking().Where(i => i.IsCurrent && (imageId == null || i.ReceiptImageId == imageId))
            .OrderByDescending(i => i.ReceiptImageId).ToListAsync(ct);
        var receipts = images.Where(i => i.ReceiptId != null).Select(i => i.ReceiptId!.Value).ToList();
        var latest = (await db.ReceiptExtractions.AsNoTracking().Where(e => receipts.Contains(e.ReceiptId)).ToListAsync(ct))
            .GroupBy(e => e.ReceiptId).ToDictionary(g => g.Key, g => g.MaxBy(e => e.ExtractionId)!);
        var recent = DateTime.UtcNow - Abandoned;
        var running = (await db.ReceiptSubmissions.Where(s => s.SubmittedUtc > recent).Select(s => s.ReceiptImageId).ToListAsync(ct)).ToHashSet();
        return images.Select(i =>
        {
            var e = i.ReceiptId is { } id ? latest.GetValueOrDefault(id) : null;
            var status = i.Status == Processing && !running.Contains(i.ReceiptImageId) ? Failed : i.Status;
            return (new ReceiptRow(i.ReceiptImageId, i.FileName, status, e?.Merchant, e?.PurchaseDate, e?.Total, e?.Currency), e?.ExtractionId);
        }).ToList();
    }

    public async Task<List<ReceiptRow>> Rows(CancellationToken ct) => (await Current(null, ct)).Select(r => r.Row).ToList();

    public async Task<ReceiptDetail?> Detail(long imageId, CancellationToken ct)
    {
        var found = await Current(imageId, ct);
        if (found.Count == 0) return null;
        var (row, extraction) = found[0];
        await using var db = await factory.CreateDbContextAsync(ct);
        var lines = await db.ReceiptLines.AsNoTracking().Where(l => l.ExtractionId == extraction).OrderBy(l => l.Position)
            .Select(l => new ReceiptLineRow(l.OriginalText, l.Quantity, l.Amount)).ToListAsync(ct);
        return new(row, lines);
    }

    public async Task<IResult?> Image(long imageId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var file = await db.ReceiptImages.Where(i => i.ReceiptImageId == imageId && i.IsCurrent).Select(i => i.FileId).SingleOrDefaultAsync(ct);
        return file == null ? null : await drive.Read(file, ct);
    }
}

public static class ReceiptPipelineSetup
{
    // Needs saved data. The analyzer exists only in Azure, where the app identity signs in without keys.
    public static void AddReceiptPipeline(this IServiceCollection services, IConfiguration config, bool cloud)
    {
        if (string.IsNullOrWhiteSpace(config["Alfred:Database"])) return;
        services.AddSingleton(ReceiptOptions.From(config));
        services.AddSingleton<ReceiptPipeline>();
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
