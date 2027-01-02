using Microsoft.EntityFrameworkCore;

// Pictures that are not approved yet. Their page looks like a receipt's; nothing there is matched, and only
// approving makes them a receipt. Pictures put together wait as one, which automatic approval leaves alone.
public sealed partial class ReceiptPipeline
{
    // The waiting pictures, one group for each receipt in the making, in the order of its pictures.
    public async Task<List<List<ReceiptRow>>> Pictures(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await Files(db, ct)).Where(f => f.Receipt == null || !Accepted(f.Receipt.GroupingState))
            .GroupBy(f => f.Receipt?.ReceiptId ?? -f.Image.ReceiptImageId)
            .Select(g => g.OrderBy(f => f.Image.Position).ThenBy(f => f.Image.ReceiptImageId).Select(Row).ToList()).ToList();
    }

    // The page of the pictures this one belongs to. Null when the picture is gone or already part of a receipt.
    public async Task<ReceiptView?> Draft(long imageId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var all = await Files(db, ct);
        var own = all.SingleOrDefault(f => f.Image.ReceiptImageId == imageId);
        if (own == null || own.Receipt != null && Accepted(own.Receipt.GroupingState)) return null;
        var files = own.Receipt == null ? [own]
            : all.Where(f => f.Receipt?.ReceiptId == own.Receipt.ReceiptId).OrderBy(f => f.Image.Position).ToList();
        var version = own.Version;
        var lines = version == null ? [] : await db.ReceiptLines.AsNoTracking().Where(l => l.ExtractionId == version.ExtractionId)
            .OrderBy(l => l.Position).Select(l => new ReceiptLineRow(l.OriginalText, l.Quantity, l.Amount, l.Comment, l.UnitPrice)).ToListAsync(ct);
        var status = new[] { Processing, Failed, Unsupported, Pending }.FirstOrDefault(s => files.Any(f => f.Status == s)) ?? Read;
        var summary = new ReceiptSummary(own.Receipt?.ReceiptId ?? 0, files[0].Image.ReceiptImageId, files[0].Image.FileName, files.Count,
            status, version?.Merchant, version?.PurchaseDate, version?.Total, version?.Currency?.Trim(), false, false);
        return new(summary, own.Receipt?.GroupingRevision ?? 0, files.Select(Row).ToList(), lines, null, [], own.Receipt?.Comment,
            false, version != null);
    }

    // Saves what the owner typed and makes the pictures a receipt. A date and a total are required; the lines need
    // not add up.
    public async Task<EditOutcome> Approve(long imageId, int revision, ReceiptEdit edit, CancellationToken ct)
    {
        if (edit.Date == null || edit.Total == null) return EditOutcome.Invalid;
        var outcome = await Locked(async db =>
        {
            var (state, receipt, _) = await Holding(db, imageId, revision, ct);
            if (receipt == null) return state;
            var applied = await Apply(db, receipt, edit with { MatchChanged = false }, true, ct);
            if (applied != EditOutcome.Done) return applied;
            await db.SaveChangesAsync(ct);
            receipt.CurrentExtractionId = await db.ReceiptExtractions.Where(e => e.ReceiptId == receipt.ReceiptId)
                .MaxAsync(e => (long?)e.ExtractionId, ct);
            if (receipt.GroupingState != ByOwner)
            {
                receipt.GroupingState = ByOwner;
                receipt.GroupingRevision++;
            }
            receipt.Evidence = null;
            return EditOutcome.Done;
        }, ct);
        if (outcome == EditOutcome.Done) await Reconcile(ct);
        return outcome;
    }

    // Deletes pictures that are not approved: their files are moved to "Slettet" in Drive, and only when all of them
    // are there is what was read and written removed. Nothing is ever deleted on Drive.
    public async Task<EditOutcome> Delete(long imageId, int revision, CancellationToken ct)
    {
        await editing.WaitAsync(ct);
        try
        {
            List<ReceiptImage> images;
            await using (var db = await factory.CreateDbContextAsync(ct))
            {
                var image = await db.ReceiptImages.AsNoTracking().SingleOrDefaultAsync(i => i.ReceiptImageId == imageId && i.IsCurrent, ct);
                if (image == null) return EditOutcome.NotFound;
                var receipt = image.ReceiptId is { } id ? await db.Receipts.AsNoTracking().SingleAsync(r => r.ReceiptId == id, ct) : null;
                if (receipt != null && Accepted(receipt.GroupingState) || (receipt?.GroupingRevision ?? 0) != revision)
                    return EditOutcome.Stale;
                images = receipt == null ? [image]
                    : await db.ReceiptImages.AsNoTracking().Where(i => i.ReceiptId == receipt.ReceiptId).ToListAsync(ct);
            }
            var moved = new List<(string Id, string From, string To)>();
            var done = false;
            try
            {
                if (!await Remove(images, moved, ct)) return EditOutcome.NotMoved;
                await Write(async db =>
                {
                    await Erase(db, images.Select(i => i.ReceiptImageId).ToList(), ct);
                    return true;
                }, ct);
                done = true;
            }
            finally
            {
                // What was moved goes back when not everything could be done, also when the owner stopped waiting.
                if (!done) await PutBack(moved);
            }
        }
        finally { editing.Release(); }
        await Reconcile(ct);
        return EditOutcome.Done;
    }

    async Task<bool> Remove(List<ReceiptImage> images, List<(string Id, string From, string To)> moved, CancellationToken ct)
    {
        try
        {
            // Every folder must be there before anything is moved.
            var folders = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var from in images.Select(From).Distinct())
            {
                if (await drive.RemovedFolder(from, ct) is not { } to) return false;
                folders[from] = to;
            }
            foreach (var file in images.DistinctBy(i => i.FileId))
            {
                var from = From(file);
                // Noted first: a request that breaks off may still have moved the file.
                moved.Add((file.FileId, from, folders[from]));
                if (!await drive.Move(file.FileId, from, folders[from], ct)) return false;
            }
            return true;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Moving a receipt file failed {Type}", e.GetType().Name);
            return false;
        }
    }

    async Task PutBack(List<(string Id, string From, string To)> moved)
    {
        foreach (var (id, from, to) in moved)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await drive.Move(id, to, from, limit.Token); }
            catch (Exception e) { log.LogWarning("Putting a receipt file back failed {Type}", e.GetType().Name); }
        }
    }

    // Everything read from these pictures and written about them goes. Their rows stay, without anything but what
    // names the file, so that it is not imported again.
    static async Task Erase(AlfredDb db, List<long> files, CancellationToken ct)
    {
        var receipts = await db.ReceiptImages.Where(i => files.Contains(i.ReceiptImageId) && i.ReceiptId != null)
            .Select(i => i.ReceiptId!.Value).Distinct().ToListAsync(ct);
        foreach (var receipt in await db.Receipts.Where(r => receipts.Contains(r.ReceiptId)).ToListAsync(ct))
            await Delete(db, receipt, ct);
        var readings = db.ImageExtractions.Where(e => files.Contains(e.ReceiptImageId));
        await db.ExtractionInputs.Where(i => readings.Any(e => e.ImageExtractionId == i.ImageExtractionId)).ExecuteDeleteAsync(ct);
        await readings.ExecuteDeleteAsync(ct);
        foreach (var image in await db.ReceiptImages.Where(i => files.Contains(i.ReceiptImageId)).ToListAsync(ct))
        {
            (image.IsCurrent, image.DeletedUtc) = (false, DateTime.UtcNow);
            (image.FileName, image.ContentHash, image.MimeType) = ("", null, null);
            (image.CapturedUtc, image.UploadedUtc, image.PageCount) = (null, null, null);
        }
    }

    // Other waiting pictures join after those already there, in the order chosen.
    public Task<EditOutcome> Gather(long imageId, int revision, IReadOnlyList<long> imageIds, CancellationToken ct) => Locked(async db =>
    {
        var (state, receipt, images) = await Holding(db, imageId, revision, ct);
        if (receipt == null) return state;
        var wanted = imageIds.Distinct().Where(id => images.All(i => i.ReceiptImageId != id)).ToList();
        if (wanted.Count == 0) return EditOutcome.Invalid;
        var added = await db.ReceiptImages.Where(i => wanted.Contains(i.ReceiptImageId) && i.IsCurrent).ToListAsync(ct);
        if (added.Count != wanted.Count) return EditOutcome.NotFound;
        var old = added.Where(i => i.ReceiptId != null).Select(i => i.ReceiptId!.Value).Distinct().ToList();
        if (await db.Receipts.AnyAsync(r => old.Contains(r.ReceiptId) && (r.GroupingState == Automatic || r.GroupingState == ByOwner), ct))
            return EditOutcome.Stale;
        receipt.GroupingRevision++;
        receipt.Evidence = Note(Split);
        await Arrange(db, receipt, [.. images, .. wanted.Select(id => added.Single(i => i.ReceiptImageId == id))], ct);
        await Tidy(db, old, ct);
        await Rebuild(db, receipt, ct);
        return EditOutcome.Done;
    }, ct);

    // One picture is taken out and waits on its own again.
    public Task<EditOutcome> Take(long imageId, int revision, long taken, CancellationToken ct) => Locked(async db =>
    {
        var (state, receipt, images) = await Holding(db, imageId, revision, ct);
        if (receipt == null) return state;
        if (images.Count < 2 || images.SingleOrDefault(i => i.ReceiptImageId == taken) is not { } image) return EditOutcome.Invalid;
        receipt.GroupingRevision++;
        receipt.Evidence = Note(Split);
        await db.SaveChangesAsync(ct);
        await Loosen(db, image, receipt.MatchState, ct);
        await Arrange(db, receipt, images.Where(i => i != image).ToList(), ct);
        await Rebuild(db, receipt, ct);
        return EditOutcome.Done;
    }, ct);

    public Task<EditOutcome> Turn(long imageId, int revision, long moved, int step, CancellationToken ct) => Locked(async db =>
    {
        var (state, receipt, images) = await Holding(db, imageId, revision, ct);
        if (receipt == null) return state;
        var from = images.FindIndex(i => i.ReceiptImageId == moved);
        var to = from + Math.Sign(step);
        if (from < 0 || to < 0 || to >= images.Count || to == from) return EditOutcome.Invalid;
        (images[from], images[to]) = (images[to], images[from]);
        receipt.GroupingRevision++;
        receipt.Evidence = Note(Split);
        await Arrange(db, receipt, images, ct);
        await Rebuild(db, receipt, ct);
        return EditOutcome.Done;
    }, ct);

    // The receipt in the making that holds this picture, made when the picture has not been read and so has none.
    // Without one the outcome says why.
    static async Task<(EditOutcome State, Receipt? Receipt, List<ReceiptImage> Images)> Holding(AlfredDb db, long imageId, int revision,
        CancellationToken ct)
    {
        var image = await db.ReceiptImages.SingleOrDefaultAsync(i => i.ReceiptImageId == imageId && i.IsCurrent, ct);
        if (image == null) return (EditOutcome.NotFound, null, []);
        var receipt = image.ReceiptId is { } id ? await db.Receipts.SingleAsync(r => r.ReceiptId == id, ct) : null;
        if (receipt != null && Accepted(receipt.GroupingState) || (receipt?.GroupingRevision ?? 0) != revision)
            return (EditOutcome.Stale, null, []);
        if (receipt == null)
        {
            db.Add(receipt = new Receipt());
            await db.SaveChangesAsync(ct);
            await Arrange(db, receipt, [image], ct);
        }
        return (EditOutcome.Done, receipt, await db.ReceiptImages.Where(i => i.ReceiptId == receipt.ReceiptId && i.IsCurrent)
            .OrderBy(i => i.Position).ToListAsync(ct));
    }

    // What an approved receipt says is kept as its own before a replaced file is read, so that it does not change.
    static async Task Keep(AlfredDb db, Receipt receipt, CancellationToken ct)
    {
        var latest = await db.ReceiptExtractions.AsNoTracking().Where(e => e.ReceiptId == receipt.ReceiptId)
            .OrderByDescending(e => e.ExtractionId).FirstOrDefaultAsync(ct);
        if (latest == null) return;
        var lines = await db.ReceiptLines.AsNoTracking().Where(l => l.ExtractionId == latest.ExtractionId).OrderBy(l => l.Position).ToListAsync(ct);
        var copy = new ReceiptExtraction
        {
            ReceiptId = receipt.ReceiptId, GroupingRevision = receipt.GroupingRevision, MergeVersion = OwnerMerge,
            MergedJson = System.Text.Json.JsonSerializer.Serialize(new
            { latest.Merchant, Date = latest.PurchaseDate, latest.Total, latest.Currency, Marks(latest).Cleared, TotalTyped = false, Lines = true, Checked = Checked(latest) }),
            Merchant = latest.Merchant, PurchaseDate = latest.PurchaseDate, Total = latest.Total, Currency = latest.Currency
        };
        db.Add(copy);
        await db.SaveChangesAsync(ct);
        foreach (var line in lines) (line.ReceiptLineId, line.ExtractionId) = (0, copy.ExtractionId);
        db.AddRange(lines);
        receipt.CurrentExtractionId = copy.ExtractionId;
    }
}
