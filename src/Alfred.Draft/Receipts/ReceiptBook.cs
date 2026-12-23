using System.Text.Json;
using Microsoft.EntityFrameworkCore;

public enum EditOutcome { Done, NotFound, Stale, Invalid, Taken }
public sealed record ReceiptSummary(long Id, long FirstImageId, string FileName, int Images, string Status, string? Merchant,
    DateOnly? Date, decimal? Total, string? Currency, bool ByOwner, bool Matched);
public sealed record PostingChoice(long Id, DateOnly Date, decimal Amount, string Currency, string Description, string Account);
public sealed record ReceiptView(ReceiptSummary Summary, int Revision, List<ReceiptRow> Files, List<ReceiptLineRow> Lines,
    PostingChoice? Linked, List<PostingChoice> Choices);
sealed record HoldNote(string Hold, string[]? With, Decisions? Kept = null);
// What the owner had decided about a receipt that was taken apart. It applies again to exactly the same files.
sealed record Decisions(List<long> Files, long? Values, long? Posting);
// Stored with owner values: the fields the owner emptied, which a later reading must not fill again.
sealed record Emptied(string[]? Cleared);

// Receipts as the owner sees them, the rules that group and match them, and the owner's corrections.
public sealed partial class ReceiptPipeline
{
    public const string Waiting = "Pending", Automatic = "Auto", ByOwner = "Manual", Dissolved = "Dissolved";
    // Why a file waits for the owner, besides the reasons grouping gives.
    public const string Split = "Owner", Replaced = "Replaced";
    const string Unlinked = "Rejected", OwnerMerge = "owner-1";

    static bool Accepted(string state) => state is Automatic or ByOwner;
    static string Note(string hold, string[]? with = null, Decisions? kept = null) => JsonSerializer.Serialize(new HoldNote(hold, with, kept));

    static Task<ReceiptExtraction?> OwnerValues(AlfredDb db, long receipt, CancellationToken ct) => db.ReceiptExtractions.AsNoTracking()
        .Where(e => e.ReceiptId == receipt && e.MergeVersion == OwnerMerge).OrderByDescending(e => e.ExtractionId).FirstOrDefaultAsync(ct);
    static HoldNote? Held(string? evidence)
    {
        try { return evidence == null ? null : JsonSerializer.Deserialize<HoldNote>(evidence); }
        catch (JsonException) { return null; }
    }

    async Task<T> Write<T>(Func<AlfredDb, Task<T>> work, CancellationToken ct)
    {
        await using var strategyContext = await factory.CreateDbContextAsync(ct);
        return await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var result = await work(db);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return result;
        });
    }

    async Task<T> Locked<T>(Func<AlfredDb, Task<T>> work, CancellationToken ct)
    {
        await editing.WaitAsync(ct);
        try { return await Write(work, ct); }
        finally { editing.Release(); }
    }

    static bool IsDocument(ReceiptImage image) => image.MimeType == "application/pdf";

    // The latest successful reading of each file.
    static async Task<Dictionary<long, ImageExtraction>> Readings(AlfredDb db, List<long> images, CancellationToken ct)
    {
        var all = await db.ImageExtractions.AsNoTracking().Where(e => images.Contains(e.ReceiptImageId)).ToListAsync(ct);
        return all.GroupBy(e => e.ReceiptImageId).ToDictionary(g => g.Key, g => g.MaxBy(e => e.ImageExtractionId)!);
    }

    static PhotoReading Reading(ReceiptImage image, ImageExtraction source)
    {
        var parsed = ReceiptReading.Parse(source.RawJson, IsDocument(image));
        return new(image.ReceiptImageId, parsed.Merchant, parsed.PurchaseDate, parsed.Total, parsed.Currency, parsed.Confidence,
            parsed.Lines, IsDocument(image), image.PageCount > PhotoPreparer.PagesRead);
    }

    // Writes a new merged version from the receipt's files in order. Earlier versions stay as history.
    static async Task Rebuild(AlfredDb db, Receipt receipt, CancellationToken ct)
    {
        var images = await db.ReceiptImages.Where(i => i.ReceiptId == receipt.ReceiptId && i.IsCurrent).OrderBy(i => i.Position).ToListAsync(ct);
        var sources = await Readings(db, images.Select(i => i.ReceiptImageId).ToList(), ct);
        var read = images.Where(i => sources.ContainsKey(i.ReceiptImageId)).ToList();
        receipt.CurrentExtractionId = null;
        // What the owner typed is never replaced by a reading.
        var owner = await OwnerValues(db, receipt.ReceiptId, ct);
        if (read.Count == 0 && owner == null) { await db.SaveChangesAsync(ct); return; }
        var cleared = owner == null ? [] : JsonSerializer.Deserialize<Emptied>(owner.MergedJson)?.Cleared ?? [];

        var photos = read.Select(i => Reading(i, sources[i.ReceiptImageId])).ToList();
        var merged = ReceiptGrouping.Merge(photos);
        var merchant = owner?.Merchant ?? (cleared.Contains("merchant") ? null : merged.Merchant);
        var date = owner?.PurchaseDate ?? (cleared.Contains("date") ? null : merged.Date);
        var total = owner?.Total ?? (cleared.Contains("total") ? null : merged.Total);
        var currency = owner?.Currency ?? (cleared.Contains("currency") ? null : merged.Currency);
        var version = new ReceiptExtraction
        {
            ReceiptId = receipt.ReceiptId, GroupingRevision = receipt.GroupingRevision,
            MergeVersion = read.Count == 1 ? SingleMerge : OverlapMerge,
            MergedJson = JsonSerializer.Serialize(new { Merchant = merchant, Date = date, Total = total, Currency = currency, merged.LinesAddUp }),
            Merchant = merchant, PurchaseDate = date, Total = total, Currency = currency
        };
        db.Add(version);
        await db.SaveChangesAsync(ct);
        var input = 0;
        db.AddRange(read.Select(i => new ExtractionInput
        { ExtractionId = version.ExtractionId, ImageExtractionId = sources[i.ReceiptImageId].ImageExtractionId, Position = ++input }));
        var position = 0;
        db.AddRange(merged.Lines.Select(line => new ReceiptLine
        {
            ExtractionId = version.ExtractionId, Position = ++position, OriginalText = line.Line.Text, Quantity = line.Line.Quantity,
            UnitPrice = line.Line.UnitPrice, Amount = line.Line.Amount,
            SourceReferences = JsonSerializer.Serialize(line.Sources.Select(s => new
            { sources[s.ImageId].ImageExtractionId, s.Line }))
        }));
        if (Accepted(receipt.GroupingState)) receipt.CurrentExtractionId = version.ExtractionId;
        await db.SaveChangesAsync(ct);
    }

    // Puts the files on the receipt in this order. Positions are cleared first because they are unique.
    static async Task Arrange(AlfredDb db, Receipt receipt, List<ReceiptImage> images, CancellationToken ct)
    {
        foreach (var image in images) image.Position = null;
        await db.SaveChangesAsync(ct);
        for (var i = 0; i < images.Count; i++)
        {
            images[i].ReceiptId = receipt.ReceiptId;
            images[i].Position = i + 1;
        }
        await db.SaveChangesAsync(ct);
    }

    // A change to the files or values drops an automatic link, which is then judged again. The owner's stays.
    static void Changed(Receipt receipt)
    {
        receipt.GroupingRevision++;
        if (receipt.MatchState != Automatic) return;
        receipt.PostingId = null;
        receipt.MatchState = null;
    }

    // A removed match stays removed until the owner links a posting.
    static void Forget(Receipt receipt)
    {
        if (receipt.MatchState != Unlinked) receipt.MatchState = null;
    }

    static void Retire(Receipt receipt)
    {
        Changed(receipt);
        receipt.PostingId = null;
        receipt.GroupingState = Dissolved;
        receipt.CurrentExtractionId = null;
        receipt.Evidence = null;
    }

    // Retires receipts that lost their last current file.
    static async Task Tidy(AlfredDb db, IEnumerable<long> receipts, CancellationToken ct)
    {
        foreach (var id in receipts.Distinct())
            if (!await db.ReceiptImages.AnyAsync(i => i.ReceiptId == id && i.IsCurrent, ct))
                Retire(await db.Receipts.SingleAsync(r => r.ReceiptId == id, ct));
    }

    // Groups what has been read, then matches. Safe to repeat.
    public async Task Reconcile(CancellationToken ct)
    {
        await Locked(async db => { await Group(db, ct); return true; }, ct);
        await Locked(async db => { await Match(db, ct); return true; }, ct);
    }

    async Task Group(AlfredDb db, CancellationToken ct)
    {
        var receipts = await db.Receipts.Where(r => r.GroupingState != Dissolved).ToDictionaryAsync(r => r.ReceiptId, ct);
        var attached = await db.ReceiptImages.Where(i => i.ReceiptId != null).ToListAsync(ct);
        var files = attached.GroupBy(i => i.ReceiptId!.Value).ToDictionary(g => g.Key, g => g.ToList());
        // Only a file alone on a waiting receipt is grouped. The owner's splits and replaced files are left alone.
        var open = files.Where(f => receipts.TryGetValue(f.Key, out var r) && r.GroupingState == Waiting
                && Held(r.Evidence)?.Hold is not (Split or Replaced) && f.Value is [{ IsCurrent: true, Status: Read }])
            .Select(f => f.Value[0]).ToList();
        if (open.Count == 0) return;
        var sources = await Readings(db, open.Select(i => i.ReceiptImageId).ToList(), ct);
        var images = open.Where(i => sources.ContainsKey(i.ReceiptImageId)).ToDictionary(i => i.ReceiptImageId);
        var approved = receipts.Values.Where(r => Accepted(r.GroupingState) && r.CurrentExtractionId != null)
            .Select(r => r.CurrentExtractionId!.Value).ToList();
        var versions = await db.ReceiptExtractions.AsNoTracking().Where(e => approved.Contains(e.ExtractionId)).ToListAsync(ct);
        var lines = (await db.ReceiptLines.AsNoTracking().Where(l => approved.Contains(l.ExtractionId)).OrderBy(l => l.Position).ToListAsync(ct))
            .ToLookup(l => l.ExtractionId);
        var existing = versions.Select(v => new MergedReceipt(v.Merchant, v.PurchaseDate, v.Total, v.Currency,
            lines[v.ExtractionId].Select(l => new MergedLine(new(l.OriginalText, l.Quantity, l.UnitPrice, l.Amount), [])).ToList(), true)).ToList();

        foreach (var proposal in ReceiptGrouping.Group(images.Values.Select(i => Reading(i, sources[i.ReceiptImageId])).ToList(), existing))
        {
            var members = proposal.Images.Select(id => images[id]).ToList();
            if (!proposal.Accepted)
            {
                foreach (var member in members)
                    receipts[member.ReceiptId!.Value].Evidence = Note(proposal.Hold!,
                        members.Where(o => o != member).Select(o => o.FileName).ToArray());
                continue;
            }
            var target = receipts[members[0].ReceiptId!.Value];
            var emptied = members.Skip(1).Select(m => m.ReceiptId!.Value).ToList();
            if (emptied.Any(id => receipts[id].MatchState == Unlinked)) target.MatchState = Unlinked;
            target.GroupingState = Automatic;
            target.Evidence = null;
            if (members.Count == 1)
            {
                target.CurrentExtractionId = await db.ReceiptExtractions.Where(e => e.ReceiptId == target.ReceiptId)
                    .MaxAsync(e => (long?)e.ExtractionId, ct);
                continue;
            }
            target.GroupingRevision++;
            await Arrange(db, target, members, ct);
            await Tidy(db, emptied, ct);
            await Rebuild(db, target, ct);
        }
        await db.SaveChangesAsync(ct);
    }

    async Task Match(AlfredDb db, CancellationToken ct)
    {
        var receipts = await db.Receipts.Where(r => r.GroupingState != Dissolved
            && db.ReceiptImages.Any(i => i.ReceiptId == r.ReceiptId && i.IsCurrent)).ToListAsync(ct);
        var ids = receipts.Select(r => r.ReceiptId).ToList();
        var latest = (await db.ReceiptExtractions.AsNoTracking().Where(e => ids.Contains(e.ReceiptId)).ToListAsync(ct))
            .GroupBy(e => e.ReceiptId).ToDictionary(g => g.Key, g => g.MaxBy(e => e.ExtractionId)!);
        // The readings' full text decides whether a positive total might be money back.
        var texts = await (from i in db.ReceiptImages
            join e in db.ImageExtractions on i.ReceiptImageId equals e.ReceiptImageId
            where i.IsCurrent && i.ReceiptId != null && ids.Contains(i.ReceiptId.Value)
            select new { ReceiptId = i.ReceiptId!.Value, e.RawJson }).ToListAsync(ct);
        var refunds = texts.Where(t => ReceiptMatching.RefundWords(ReceiptReading.Parse(t.RawJson).Content ?? ""))
            .Select(t => t.ReceiptId).ToHashSet();

        MatchReceipt Candidate(Receipt r)
        {
            var e = latest.GetValueOrDefault(r.ReceiptId);
            return new(r.ReceiptId, e?.PurchaseDate, e?.Total, e?.Currency, e?.Total > 0 && refunds.Contains(r.ReceiptId),
                Accepted(r.GroupingState) && r.CurrentExtractionId != null && r.MatchState != Unlinked);
        }
        var dates = latest.Values.Where(e => e.PurchaseDate != null).Select(e => e.PurchaseDate!.Value).ToList();
        var from = dates.DefaultIfEmpty(DateOnly.MaxValue).Min();
        var postings = await (from p in db.Postings
            join a in db.Accounts on p.AccountId equals a.AccountId
            where p.Status == "Booked" && p.BookingDate >= @from
            select new MatchPosting(p.PostingId, p.BookingDate, p.Amount, a.Currency)).AsNoTracking().ToListAsync(ct);
        // Automatic links are judged again every time: a later reading or posting can make one ambiguous,
        // and the posting it rests on can change. Only the owner's links are settled.
        var owned = receipts.Where(r => r.PostingId != null && r.MatchState != Automatic).ToList();
        var taken = owned.Select(r => r.PostingId!.Value).ToHashSet();
        var open = receipts.Except(owned).ToList();
        var matches = ReceiptMatching.Match(open.Select(Candidate).ToList(), postings.Where(p => !taken.Contains(p.Id)).ToList());
        // Links are cleared first because a posting is unique.
        foreach (var r in open.Where(r => r.PostingId != null && (!matches.TryGetValue(r.ReceiptId, out var next) || next != r.PostingId)))
        {
            r.PostingId = null;
            r.MatchState = null;
        }
        await db.SaveChangesAsync(ct);
        foreach (var r in open)
            if (r.PostingId == null && matches.TryGetValue(r.ReceiptId, out var posting))
            {
                r.PostingId = posting;
                r.MatchState = Automatic;
            }
    }

    // The owner says these files are one receipt, in this order.
    public async Task<(EditOutcome Outcome, long ReceiptId)> Combine(IReadOnlyList<long> imageIds, CancellationToken ct)
    {
        var result = await Locked(async db =>
        {
            var wanted = imageIds.Distinct().ToList();
            var images = await db.ReceiptImages.Where(i => wanted.Contains(i.ReceiptImageId) && i.IsCurrent).ToListAsync(ct);
            if (wanted.Count == 0) return (EditOutcome.Invalid, 0L);
            if (images.Count != wanted.Count) return (EditOutcome.NotFound, 0L);
            var old = images.Where(i => i.ReceiptId != null).Select(i => i.ReceiptId!.Value).Distinct().ToList();
            // Files of an approved receipt have to be taken out of it first, so a second click changes nothing.
            if (await db.Receipts.AnyAsync(r => old.Contains(r.ReceiptId) && (r.GroupingState == Automatic || r.GroupingState == ByOwner), ct))
                return (EditOutcome.Stale, 0L);
            var target = new Receipt { GroupingState = ByOwner };
            db.Add(target);
            await db.SaveChangesAsync(ct);
            if (await db.Receipts.AnyAsync(r => old.Contains(r.ReceiptId) && r.MatchState == Unlinked, ct)) target.MatchState = Unlinked;
            await Arrange(db, target, wanted.Select(id => images.Single(i => i.ReceiptImageId == id)).ToList(), ct);
            await Tidy(db, old, ct);
            await Restore(db, target, wanted, ct);
            await Rebuild(db, target, ct);
            return (EditOutcome.Done, target.ReceiptId);
        }, ct);
        if (result.Item1 == EditOutcome.Done) await Reconcile(ct);
        return result;
    }

    // Restores the newest decisions about any of these files, if they were made about exactly these files.
    // A rejected match wins over an older link.
    static async Task Restore(AlfredDb db, Receipt target, List<long> images, CancellationToken ct)
    {
        var notes = await db.Receipts.AsNoTracking().Where(r => r.GroupingState == Dissolved && r.Evidence != null)
            .OrderByDescending(r => r.ReceiptId).Select(r => r.Evidence).ToListAsync(ct);
        var wanted = images.ToHashSet();
        var kept = notes.Select(n => Held(n)?.Kept)
            .FirstOrDefault(k => k != null && (k.Values != null || k.Posting != null) && wanted.Overlaps(k.Files));
        if (kept == null || !wanted.SetEquals(kept.Files)) return;
        if (kept.Values is { } id)
        {
            var values = await db.ReceiptExtractions.AsNoTracking().SingleAsync(e => e.ExtractionId == id, ct);
            values.ExtractionId = 0;
            values.ReceiptId = target.ReceiptId;
            values.GroupingRevision = target.GroupingRevision;
            db.Add(values);
        }
        if (kept.Posting is { } posting && target.MatchState != Unlinked && await db.Postings.AnyAsync(p => p.PostingId == posting, ct)
            && !await db.Receipts.AnyAsync(r => r.PostingId == posting, ct))
        {
            target.PostingId = posting;
            target.MatchState = ByOwner;
        }
        await db.SaveChangesAsync(ct);
    }

    // The receipt ceases to exist, but what the owner decided about it is remembered.
    static async Task TakeApart(AlfredDb db, Receipt receipt, List<ReceiptImage> images, CancellationToken ct)
    {
        var kept = new Decisions(images.Select(i => i.ReceiptImageId).ToList(),
            (await OwnerValues(db, receipt.ReceiptId, ct))?.ExtractionId, receipt.MatchState == ByOwner ? receipt.PostingId : null);
        Retire(receipt);
        receipt.Evidence = Note(Split, kept: kept);
        await db.SaveChangesAsync(ct);
    }

    // Every owner change is bound to the revision the owner saw.
    async Task<EditOutcome> Edit(long receiptId, int revision, Func<AlfredDb, Receipt, List<ReceiptImage>, Task<EditOutcome>> change,
        CancellationToken ct)
    {
        var outcome = await Locked(async db =>
        {
            var receipt = await db.Receipts.SingleOrDefaultAsync(r => r.ReceiptId == receiptId, ct);
            if (receipt == null || !Accepted(receipt.GroupingState)) return EditOutcome.NotFound;
            if (receipt.GroupingRevision != revision) return EditOutcome.Stale;
            var images = await db.ReceiptImages.Where(i => i.ReceiptId == receiptId && i.IsCurrent).OrderBy(i => i.Position).ToListAsync(ct);
            return await change(db, receipt, images);
        }, ct);
        if (outcome == EditOutcome.Done) await Reconcile(ct);
        return outcome;
    }

    // A file the owner took out gets its own waiting receipt, which automatic grouping leaves alone.
    static async Task Loosen(AlfredDb db, ReceiptImage image, Receipt from, CancellationToken ct)
    {
        var alone = new Receipt { Evidence = Note(Split), MatchState = from.MatchState == Unlinked ? Unlinked : null };
        db.Add(alone);
        await db.SaveChangesAsync(ct);
        await Arrange(db, alone, [image], ct);
        await Rebuild(db, alone, ct);
    }

    public Task<EditOutcome> Dissolve(long receiptId, int revision, CancellationToken ct) => Edit(receiptId, revision, async (db, receipt, images) =>
    {
        await TakeApart(db, receipt, images, ct);
        foreach (var image in images) await Loosen(db, image, receipt, ct);
        return EditOutcome.Done;
    }, ct);

    public Task<EditOutcome> Remove(long receiptId, int revision, long imageId, CancellationToken ct) => Edit(receiptId, revision, async (db, receipt, images) =>
    {
        if (images.SingleOrDefault(i => i.ReceiptImageId == imageId) is not { } image) return EditOutcome.NotFound;
        if (images.Count == 1) await TakeApart(db, receipt, images, ct);
        else
        {
            Changed(receipt);
            receipt.GroupingState = ByOwner;
        }
        await db.SaveChangesAsync(ct);
        await Loosen(db, image, receipt, ct);
        if (images.Count > 1)
        {
            await Arrange(db, receipt, images.Where(i => i != image).ToList(), ct);
            await Rebuild(db, receipt, ct);
        }
        return EditOutcome.Done;
    }, ct);

    public Task<EditOutcome> Move(long receiptId, int revision, long imageId, int step, CancellationToken ct) => Edit(receiptId, revision, async (db, receipt, images) =>
    {
        var from = images.FindIndex(i => i.ReceiptImageId == imageId);
        var to = from + Math.Sign(step);
        if (from < 0 || to < 0 || to >= images.Count || to == from) return EditOutcome.Invalid;
        (images[from], images[to]) = (images[to], images[from]);
        Changed(receipt);
        receipt.GroupingState = ByOwner;
        await Arrange(db, receipt, images, ct);
        await Rebuild(db, receipt, ct);
        return EditOutcome.Done;
    }, ct);

    // The owner's values replace the reading in a new version. The lines and their sources are kept.
    public Task<EditOutcome> Correct(long receiptId, int revision, string? merchant, DateOnly? date, decimal? total, string? currency,
        CancellationToken ct) => Edit(receiptId, revision, async (db, receipt, images) =>
    {
        merchant = string.IsNullOrWhiteSpace(merchant) ? null : merchant.Trim();
        currency = string.IsNullOrWhiteSpace(currency) ? null : currency.Trim().ToUpperInvariant();
        if (merchant?.Length > 400 || currency != null && (currency.Length != 3 || !currency.All(char.IsAsciiLetter))
            || total is { } t && Math.Abs(t) >= 1_000_000_000_000m) return EditOutcome.Invalid;
        var previous = receipt.CurrentExtractionId;
        var lines = await db.ReceiptLines.AsNoTracking().Where(l => l.ExtractionId == previous).ToListAsync(ct);
        var inputs = await db.ExtractionInputs.AsNoTracking().Where(i => i.ExtractionId == previous).ToListAsync(ct);
        // A field is emptied by the owner when it had a value, or was emptied before and is left empty.
        var shown = await db.ReceiptExtractions.AsNoTracking().Where(e => e.ReceiptId == receiptId)
            .OrderByDescending(e => e.ExtractionId).FirstOrDefaultAsync(ct);
        var earlier = (await OwnerValues(db, receiptId, ct)) is { } last
            ? JsonSerializer.Deserialize<Emptied>(last.MergedJson)?.Cleared ?? [] : [];
        string[] cleared = new (string Field, bool Empty, bool Had)[]
        {
            ("merchant", merchant == null, shown?.Merchant != null), ("date", date == null, shown?.PurchaseDate != null),
            ("total", total == null, shown?.Total != null), ("currency", currency == null, shown?.Currency != null)
        }.Where(f => f.Empty && (f.Had || earlier.Contains(f.Field))).Select(f => f.Field).ToArray();
        Changed(receipt);
        receipt.GroupingState = ByOwner;
        var version = new ReceiptExtraction
        {
            ReceiptId = receiptId, GroupingRevision = receipt.GroupingRevision, MergeVersion = OwnerMerge, ReviewState = "Confirmed",
            MergedJson = JsonSerializer.Serialize(new { merchant, date, total, currency, Cleared = cleared }),
            Merchant = merchant, PurchaseDate = date, Total = total, Currency = currency
        };
        db.Add(version);
        await db.SaveChangesAsync(ct);
        foreach (var line in lines) { line.ReceiptLineId = 0; line.ExtractionId = version.ExtractionId; }
        foreach (var input in inputs) input.ExtractionId = version.ExtractionId;
        db.AddRange(lines);
        db.AddRange(inputs);
        receipt.CurrentExtractionId = version.ExtractionId;
        return EditOutcome.Done;
    }, ct);

    public Task<EditOutcome> Link(long receiptId, int revision, long postingId, CancellationToken ct) => Edit(receiptId, revision, async (db, receipt, _) =>
    {
        if (!await db.Postings.AnyAsync(p => p.PostingId == postingId, ct)) return EditOutcome.NotFound;
        if (await db.Receipts.AnyAsync(r => r.PostingId == postingId && r.ReceiptId != receiptId, ct)) return EditOutcome.Taken;
        receipt.PostingId = postingId;
        receipt.MatchState = ByOwner;
        receipt.GroupingRevision++;
        return EditOutcome.Done;
    }, ct);

    public Task<EditOutcome> Unlink(long receiptId, int revision, CancellationToken ct) => Edit(receiptId, revision, (_, receipt, _) =>
    {
        receipt.PostingId = null;
        receipt.MatchState = Unlinked;
        receipt.GroupingRevision++;
        return Task.FromResult(EditOutcome.Done);
    }, ct);

    sealed record Current(ReceiptImage Image, Receipt? Receipt, ReceiptExtraction? Version, string Status);

    // Every current file with its receipt and newest merged values.
    async Task<List<Current>> Files(AlfredDb db, CancellationToken ct)
    {
        var images = await db.ReceiptImages.AsNoTracking().Where(i => i.IsCurrent).OrderByDescending(i => i.ReceiptImageId).ToListAsync(ct);
        var ids = images.Where(i => i.ReceiptId != null).Select(i => i.ReceiptId!.Value).Distinct().ToList();
        var receipts = await db.Receipts.AsNoTracking().Where(r => ids.Contains(r.ReceiptId)).ToDictionaryAsync(r => r.ReceiptId, ct);
        var latest = (await db.ReceiptExtractions.AsNoTracking().Where(e => ids.Contains(e.ReceiptId)).ToListAsync(ct))
            .GroupBy(e => e.ReceiptId).ToDictionary(g => g.Key, g => g.MaxBy(e => e.ExtractionId)!);
        var recent = DateTime.UtcNow - Abandoned;
        var running = (await db.ReceiptSubmissions.Where(s => s.SubmittedUtc > recent).Select(s => s.ReceiptImageId).ToListAsync(ct)).ToHashSet();
        return images.Select(i => new Current(i, i.ReceiptId is { } id ? receipts[id] : null,
            i.ReceiptId is { } key ? latest.GetValueOrDefault(key) : null,
            i.Status == Processing && !running.Contains(i.ReceiptImageId) ? Failed : i.Status)).ToList();
    }

    static ReceiptRow Row(Current file)
    {
        var (image, receipt, version, status) = file;
        var held = Held(receipt?.Evidence);
        return new ReceiptRow(image.ReceiptImageId, image.FileName, status, version?.Merchant, version?.PurchaseDate, version?.Total, version?.Currency,
            IsDocument(image), image.PageCount, image.ReceiptId, receipt != null && Accepted(receipt.GroupingState), held?.Hold, held?.With) with { Picture = Version(image) };
    }

    public async Task<List<ReceiptRow>> Unidentified(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await Files(db, ct)).Select(Row).Where(r => !r.Accepted).ToList();
    }

    static ReceiptSummary Summary(IReadOnlyList<Current> files)
    {
        var first = files.OrderBy(f => f.Image.Position).First();
        var receipt = first.Receipt!;
        var status = new[] { Processing, Failed, Unsupported, Pending }.FirstOrDefault(s => files.Any(f => f.Status == s)) ?? Read;
        return new(receipt.ReceiptId, first.Image.ReceiptImageId, first.Image.FileName, files.Count, status, first.Version?.Merchant,
            first.Version?.PurchaseDate, first.Version?.Total, first.Version?.Currency, receipt.GroupingState == ByOwner, receipt.PostingId != null);
    }

    public async Task<List<ReceiptSummary>> Receipts(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await Files(db, ct)).Where(f => f.Receipt != null && Accepted(f.Receipt.GroupingState))
            .GroupBy(f => f.Receipt!.ReceiptId).Select(g => Summary(g.ToList()))
            .OrderByDescending(r => r.Date).ThenByDescending(r => r.Id).ToList();
    }

    public async Task<ReceiptView?> View(long receiptId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var files = (await Files(db, ct)).Where(f => f.Receipt?.ReceiptId == receiptId && Accepted(f.Receipt.GroupingState))
            .OrderBy(f => f.Image.Position).ToList();
        if (files.Count == 0) return null;
        var receipt = files[0].Receipt!;
        var summary = Summary(files);
        var version = files[0].Version?.ExtractionId;
        var lines = await db.ReceiptLines.AsNoTracking().Where(l => l.ExtractionId == version).OrderBy(l => l.Position)
            .Select(l => new ReceiptLineRow(l.OriginalText, l.Quantity, l.Amount)).ToListAsync(ct);

        IQueryable<PostingChoice> Choose(IQueryable<Posting> postings) => from p in postings
            join a in db.Accounts on p.AccountId equals a.AccountId
            orderby p.BookingDate, p.PostingId
            select new PostingChoice(p.PostingId, p.BookingDate, p.Amount, a.Currency, p.Description, a.CustomName ?? a.Name);

        var linked = receipt.PostingId is { } posting
            ? await Choose(db.Postings.Where(p => p.PostingId == posting)).SingleOrDefaultAsync(ct) : null;
        List<PostingChoice> choices = [];
        // For the owner the window is wider than for automatic matching, but the amount must be the same.
        if (linked == null && summary is { Total: { } total, Date: { } date })
        {
            var from = date.AddDays(-7);
            var to = date.AddDays(30);
            choices = await Choose(db.Postings.Where(p => (p.Amount == total || p.Amount == -total) && p.BookingDate >= from
                && p.BookingDate <= to && !db.Receipts.Any(r => r.PostingId == p.PostingId))).Take(20).ToListAsync(ct);
        }
        return new(summary, receipt.GroupingRevision, files.Select(Row).ToList(), lines, linked, choices);
    }

    public async Task<ReceiptDetail?> Detail(long imageId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var file = (await Files(db, ct)).SingleOrDefault(f => f.Image.ReceiptImageId == imageId);
        if (file == null) return null;
        // The page is about this file, so it shows this file's own reading.
        var source = (await Readings(db, [imageId], ct)).GetValueOrDefault(imageId);
        var row = Row(file);
        if (source == null) return new(row with { Merchant = null, Date = null, Total = null, Currency = null }, []);
        var parsed = ReceiptReading.Parse(source.RawJson, IsDocument(file.Image));
        return new(row with { Merchant = parsed.Merchant, Date = parsed.PurchaseDate, Total = parsed.Total, Currency = parsed.Currency },
            parsed.Lines.Select(l => new ReceiptLineRow(l.Text, l.Quantity, l.Amount)).ToList());
    }
}
