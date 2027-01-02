using System.Text.Json;
using Microsoft.EntityFrameworkCore;

public enum EditOutcome { Done, NotFound, Stale, Invalid, Taken, NotMoved }
// Review: the lines do not add up, and the owner has neither typed the total nor saved the receipt. The total is then
// neither shown nor matched, unless the bank has confirmed it.
public sealed record ReceiptSummary(long Id, long FirstImageId, string FileName, int Images, string Status, string? Merchant,
    DateOnly? Date, decimal? Total, string? Currency, bool ByOwner, bool Matched, bool Review = false, string FileNames = "", bool Confirmed = false)
{
    public decimal? ShownTotal => Review && !Confirmed ? null : Total;
    // The line sum, when the total was rounded as cash is.
    public decimal? Exact { get; init; }
    // The comment and what a change of it is bound to.
    public string? Comment { get; init; }
    public int Revision { get; init; }
    // Billede, PDF or both, for the list.
    public string FileType { get; init; } = "Billede";
}
public sealed record PostingChoice(long Id, DateOnly Date, decimal Amount, string Currency, string Description, string Account,
    long AccountId = 0, string? Number = null);
public sealed record ReceiptView(ReceiptSummary Summary, int Revision, List<ReceiptRow> Files, List<ReceiptLineRow> Lines,
    PostingChoice? Linked, List<PostingChoice> Choices, string? Comment = null, bool Edited = false, bool Read = false)
{
    // The matched posting is among the choices only because it is matched.
    public bool LinkedOutside { get; init; }
}
// One receipt of a posting, or one that is free to be given it.
public sealed record ReceiptChoice(long Id, int Revision, string FileName, string? Merchant, DateOnly? Date, decimal? Total,
    string? Currency, string Text = "");
// Free is every receipt without a posting, newest first, for when none of them fits.
public sealed record PostingMatch(PostingChoice Posting, ReceiptChoice? Linked, List<ReceiptChoice> Choices, List<ReceiptChoice> Free)
{
    // The pictures of the receipt the posting has.
    public List<ReceiptRow> Files { get; init; } = [];
}
// Every posting one receipt can be given by hand, newest first.
public sealed record FreePostings(string Currency, List<PostingChoice> Postings, List<(long Id, string Name)> Accounts);
// Index is the line's place before the edit, or -1 for an added line. Units says that the quantity and unit price were
// sent; without it a line keeps what it has.
public sealed record EditLine(int Index, string Text, string? Comment, decimal? Amount, decimal? Quantity = null,
    decimal? UnitPrice = null, bool Units = false);
// Posting is only read when MatchChanged. Lines null leaves the lines as they are.
public sealed record ReceiptEdit(string? Merchant, DateOnly? Date, decimal? Total, string? Currency, string? Comment,
    List<EditLine>? Lines, bool MatchChanged = false, long? Posting = null);
// Total is the one a posting confirmed, when Hold is "Bank".
sealed record HoldNote(string Hold, string[]? With, decimal? Total = null);
// Stored with a version: the fields the owner emptied, which a later reading must not fill again, whether the owner
// typed the total, whether the lines are the owner's own, and whether the owner has saved the receipt as it is.
sealed record Emptied(string[]? Cleared, bool? TotalTyped = null, bool? Lines = null, bool? Checked = null);

// Receipts as the owner sees them, the rules that approve and match them, and the owner's corrections.
public sealed partial class ReceiptPipeline
{
    public const string Waiting = "Pending", Automatic = "Auto", ByOwner = "Manual", Dissolved = "Dissolved";
    // Why a file waits for the owner, besides the reasons grouping gives.
    public const string Split = "Owner", Replaced = "Replaced";
    const string Unlinked = "Rejected", OwnerMerge = "owner-1", SecondMerge = "second-pass-1";
    // Kept on a receipt that was accepted because a posting confirmed its total, although its lines do not add up.
    const string Bank = "Bank";

    static bool Accepted(string state) => state is Automatic or ByOwner;
    static string Note(string hold, string[]? with = null) => JsonSerializer.Serialize(new HoldNote(hold, with));

    static Emptied Marks(ReceiptExtraction? version) =>
        version == null ? new(null) : JsonSerializer.Deserialize<Emptied>(version.MergedJson) ?? new(null);
    // A version the owner saved before the mark existed holds a typed total.
    static bool Typed(ReceiptExtraction? version) =>
        version != null && (Marks(version).TotalTyped ?? version.MergeVersion == OwnerMerge) && version.Total != null;
    // "Gem" on the receipt is the owner's approval of what it says. Nothing asks to be checked after it.
    static bool Checked(ReceiptExtraction? version) => version != null && Marks(version).Checked == true;
    static bool NeedsReview(ReceiptExtraction? version, IReadOnlyCollection<decimal?> lines) => version is { Total: { } total }
        && lines.Count > 0 && !Checked(version) && !Typed(version) && !ReceiptMatching.AddsUp(lines, total, version.Currency);
    static decimal? Exact(ReceiptExtraction? version, IReadOnlyCollection<decimal?> lines) =>
        version == null || Typed(version) ? null : ReceiptMatching.Exact(lines, version.Total, version.Currency);

    // The confirmation holds only for the total it was given for.
    static bool Confirmed(Receipt receipt, ReceiptExtraction? version) =>
        version?.Total is { } total && Held(receipt.Evidence) is { Hold: Bank } note && note.Total == total;
    // A confirmed receipt stays to be checked until its lines add up, also when nothing was read as a line.
    static bool Review(Receipt receipt, ReceiptExtraction? version, IReadOnlyCollection<decimal?> lines) =>
        NeedsReview(version, lines) || lines.Count == 0 && Confirmed(receipt, version) && !Typed(version) && !Checked(version);

    // Whether the owner has saved the receipt as it now is.
    static async Task<bool> Saved(AlfredDb db, Receipt receipt, CancellationToken ct) => Checked(await db.ReceiptExtractions.AsNoTracking()
        .Where(e => e.ReceiptId == receipt.ReceiptId).OrderByDescending(e => e.ExtractionId).FirstOrDefaultAsync(ct));

    // Anything the owner wrote on the receipt. It is never overwritten by reading again.
    static async Task<bool> Edited(AlfredDb db, Receipt receipt, CancellationToken ct) => receipt.Comment != null
        || await db.ReceiptExtractions.AnyAsync(e => e.ReceiptId == receipt.ReceiptId && e.MergeVersion == OwnerMerge, ct);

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
            await MoveComments(db, ct);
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
            parsed.Lines, IsDocument(image), image.PageCount > PhotoPreparer.PagesRead,
            ReceiptMatching.AddsUp(parsed.Lines.Select(l => l.Amount).ToList(), parsed.Total, parsed.Currency)
                ? null : SecondPass.Read(source.RawJson, parsed.Total, parsed.Currency));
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
        var marks = Marks(owner);
        var cleared = marks.Cleared ?? [];

        var photos = read.Select(i => Reading(i, sources[i.ReceiptImageId])).ToList();
        var merged = ReceiptGrouping.Merge(photos);
        // A picture on its own whose lines do not add up takes those of the second pass, never over lines the owner wrote.
        var second = marks.Lines != true && photos is [{ Second: not null }];
        if (second) merged = ReceiptGrouping.Merge([photos[0] with { Lines = photos[0].Second! }]);
        var merchant = owner?.Merchant ?? (cleared.Contains("merchant") ? null : merged.Merchant);
        var date = owner?.PurchaseDate ?? (cleared.Contains("date") ? null : merged.Date);
        var total = owner?.Total ?? (cleared.Contains("total") ? null : merged.Total);
        var currency = owner?.Currency ?? (cleared.Contains("currency") ? null : merged.Currency);
        var version = new ReceiptExtraction
        {
            ReceiptId = receipt.ReceiptId, GroupingRevision = receipt.GroupingRevision,
            MergeVersion = second ? SecondMerge : read.Count == 1 ? SingleMerge : OverlapMerge,
            MergedJson = JsonSerializer.Serialize(new { Merchant = merchant, Date = date, Total = total, Currency = currency, merged.LinesAddUp,
                TotalTyped = Typed(owner), Checked = Checked(owner) }),
            Merchant = merchant, PurchaseDate = date, Total = total, Currency = currency
        };
        db.Add(version);
        await db.SaveChangesAsync(ct);
        var input = 0;
        db.AddRange(read.Select(i => new ExtractionInput
        { ExtractionId = version.ExtractionId, ImageExtractionId = sources[i.ReceiptImageId].ImageExtractionId, Position = ++input }));
        var position = 0;
        if (marks.Lines == true)
        {
            var own = await db.ReceiptLines.AsNoTracking().Where(l => l.ExtractionId == owner!.ExtractionId).OrderBy(l => l.Position).ToListAsync(ct);
            foreach (var line in own) (line.ReceiptLineId, line.ExtractionId) = (0, version.ExtractionId);
            db.AddRange(own);
        }
        else db.AddRange(merged.Lines.Select(line => new ReceiptLine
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
        await Reread(db, receipts, files, ct);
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
            var only = images[proposal.Images[0]];
            var target = receipts[only.ReceiptId!.Value];
            if (!proposal.Accepted)
            {
                target.Evidence = Note(proposal.Hold!, proposal.With?.Select(id => images[id].FileName).ToArray() ?? []);
                continue;
            }
            target.GroupingState = Automatic;
            target.Evidence = null;
            // A version written before the second pass still has the lines that did not add up.
            if (Reading(only, sources[only.ReceiptImageId]).Second != null) await Rebuild(db, target, ct);
            target.CurrentExtractionId = await db.ReceiptExtractions.Where(e => e.ReceiptId == target.ReceiptId)
                .MaxAsync(e => (long?)e.ExtractionId, ct);
        }
        await db.SaveChangesAsync(ct);
    }

    // A receipt the bank confirmed although its lines did not add up takes the second pass's lines when those do.
    // Its values, comment and match stay, and one the owner has changed is left alone.
    static async Task Reread(AlfredDb db, Dictionary<long, Receipt> receipts, Dictionary<long, List<ReceiptImage>> files,
        CancellationToken ct)
    {
        foreach (var receipt in receipts.Values.Where(r => r.GroupingState == Automatic && Held(r.Evidence)?.Hold == Bank))
        {
            if (files.GetValueOrDefault(receipt.ReceiptId) is not [{ IsCurrent: true } file] || await Edited(db, receipt, ct)) continue;
            var sources = await Readings(db, [file.ReceiptImageId], ct);
            if (!sources.TryGetValue(file.ReceiptImageId, out var source) || Reading(file, source).Second == null) continue;
            receipt.Evidence = null;
            receipt.GroupingRevision++;
            await Rebuild(db, receipt, ct);
        }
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

        var versions = latest.Values.Select(e => e.ExtractionId).ToList();
        var amounts = (await db.ReceiptLines.AsNoTracking().Where(l => versions.Contains(l.ExtractionId))
            .Select(l => new { l.ExtractionId, l.Amount }).ToListAsync(ct)).ToLookup(l => l.ExtractionId, l => l.Amount);

        // An earlier version accepted some receipts on the bank's word. Those stay, and stay linked by the same rule.
        bool Unproven(Receipt r) => Accepted(r.GroupingState) && latest.GetValueOrDefault(r.ReceiptId) is { } e
            && Confirmed(r, e) && Review(r, e, amounts[e.ExtractionId].ToList());

        // Raw is the read total, whether or not the lines bear it out. A held picture whose lines do not is a rival.
        MatchReceipt Candidate(Receipt r, bool raw = false, bool rivals = false)
        {
            var e = latest.GetValueOrDefault(r.ReceiptId);
            var lines = e == null ? [] : amounts[e.ExtractionId].ToList();
            var untrusted = e != null && !Confirmed(r, e) && NeedsReview(e, lines);
            var rival = rivals && untrusted && r.GroupingState == Waiting;
            var total = untrusted && !raw && !rival ? null : e?.Total;
            return new(r.ReceiptId, e?.PurchaseDate, total, e?.Currency, total > 0 && refunds.Contains(r.ReceiptId),
                Accepted(r.GroupingState) && r.CurrentExtractionId != null && r.MatchState != Unlinked && !Unproven(r),
                Exact(e, lines), rival, e?.Merchant);
        }
        var dates = latest.Values.Where(e => e.PurchaseDate != null).Select(e => e.PurchaseDate!.Value).ToList();
        var from = dates.DefaultIfEmpty(DateOnly.MaxValue).Min();
        var postings = await (from p in db.Postings
            join a in db.Accounts on p.AccountId equals a.AccountId
            where p.Status == "Booked" && p.BookingDate >= @from && p.BlockedReceiptId == null
            select new MatchPosting(p.PostingId, p.BookingDate, p.Amount, a.Currency, p.Description)).AsNoTracking().ToListAsync(ct);
        // Automatic links are judged again every time: a later reading or posting can make one ambiguous,
        // and the posting it rests on can change. Only the owner's links are settled.
        var owned = receipts.Where(r => r.PostingId != null && r.MatchState != Automatic).ToList();
        var taken = owned.Select(r => r.PostingId!.Value).ToHashSet();
        var open = receipts.Except(owned).ToList();
        var free = postings.Where(p => !taken.Contains(p.Id)).ToList();
        // Rivals stop new links only: a link made without them stays.
        var matches = ReceiptMatching.Match(open.Select(r => Candidate(r, rivals: true)).ToList(), free);
        var before = ReceiptMatching.Match(open.Select(r => Candidate(r)).ToList(), free);
        foreach (var r in open.Where(r => r.PostingId != null))
            if (before.GetValueOrDefault(r.ReceiptId) == r.PostingId) matches[r.ReceiptId] = r.PostingId!.Value;
        // The same rule for the unproven ones, and the posting must not name another shop. Every unlinked receipt that
        // could claim the posting counts against it.
        var claimed = open.Select(r => Candidate(r, raw: true)).ToList();
        foreach (var r in open.Where(Unproven))
        {
            var candidate = Candidate(r, raw: true);
            if (!candidate.DirectionUncertain && free.Where(p => ReceiptMatching.Fits(candidate, p)).ToList() is [var only]
                && claimed.Count(c => ReceiptMatching.Fits(c, only)) == 1 && !matches.ContainsValue(only.Id)
                && ReceiptMatching.NamesShop(latest[r.ReceiptId].Merchant, only.Text) != false)
                matches[r.ReceiptId] = only.Id;
        }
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
            foreach (var written in await db.Receipts.Where(r => old.Contains(r.ReceiptId) && r.Comment != null)
                .OrderBy(r => r.ReceiptId).Select(r => r.Comment).ToListAsync(ct)) target.Comment = Lines(target.Comment, written);
            await Arrange(db, target, wanted.Select(id => images.Single(i => i.ReceiptImageId == id)).ToList(), ct);
            await Tidy(db, old, ct);
            await Rebuild(db, target, ct);
            return (EditOutcome.Done, target.ReceiptId);
        }, ct);
        if (result.Item1 == EditOutcome.Done) await Reconcile(ct);
        return result;
    }

    // Nothing of a dissolved receipt is kept: its values, lines, comments, match and the readings of its pictures go,
    // so the same pictures are read and matched like new ones.
    static async Task Delete(AlfredDb db, Receipt receipt, CancellationToken ct)
    {
        var id = receipt.ReceiptId;
        var images = await db.ReceiptImages.Where(i => i.ReceiptId == id).ToListAsync(ct);
        var files = images.Select(i => i.ReceiptImageId).ToList();
        var versions = await db.ReceiptExtractions.Where(e => e.ReceiptId == id).Select(e => e.ExtractionId).ToListAsync(ct);
        (receipt.CurrentExtractionId, receipt.PostingId) = (null, null);
        foreach (var image in images)
        {
            (image.ReceiptId, image.Position) = (null, null);
            if (image.Status != Unsupported) image.Status = Pending;
        }
        await db.SaveChangesAsync(ct);
        var readings = db.ImageExtractions.Where(e => files.Contains(e.ReceiptImageId));
        await db.ExtractionInputs.Where(i => versions.Contains(i.ExtractionId) || readings.Any(e => e.ImageExtractionId == i.ImageExtractionId))
            .ExecuteDeleteAsync(ct);
        await db.LineClassifications.Where(c => db.ReceiptLines.Any(l => l.ReceiptLineId == c.ReceiptLineId && versions.Contains(l.ExtractionId)))
            .ExecuteDeleteAsync(ct);
        await db.ReceiptLines.Where(l => versions.Contains(l.ExtractionId)).ExecuteDeleteAsync(ct);
        await db.ReceiptExtractions.Where(e => e.ReceiptId == id).ExecuteDeleteAsync(ct);
        await readings.ExecuteDeleteAsync(ct);
        await db.Postings.Where(p => p.BlockedReceiptId == id)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.BlockedReceiptId, (long?)null), ct);
        db.Remove(receipt);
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
    static async Task Loosen(AlfredDb db, ReceiptImage image, string? match, CancellationToken ct)
    {
        var alone = new Receipt { Evidence = Note(Split), MatchState = match == Unlinked ? Unlinked : null };
        db.Add(alone);
        await db.SaveChangesAsync(ct);
        await Arrange(db, alone, [image], ct);
        await Rebuild(db, alone, ct);
    }

    static async Task TakeApart(AlfredDb db, Receipt receipt, List<ReceiptImage> images, CancellationToken ct)
    {
        await Delete(db, receipt, ct);
        foreach (var image in images) await Loosen(db, image, null, ct);
    }

    public Task<EditOutcome> Dissolve(long receiptId, int revision, CancellationToken ct) => Edit(receiptId, revision, async (db, receipt, images) =>
    {
        await TakeApart(db, receipt, images, ct);
        return EditOutcome.Done;
    }, ct);

    // Taking the only picture out is the same as dissolving.
    public Task<EditOutcome> Remove(long receiptId, int revision, long imageId, CancellationToken ct) => Edit(receiptId, revision, async (db, receipt, images) =>
    {
        if (images.SingleOrDefault(i => i.ReceiptImageId == imageId) is not { } image) return EditOutcome.NotFound;
        if (images.Count == 1)
        {
            await TakeApart(db, receipt, images, ct);
            return EditOutcome.Done;
        }
        var match = receipt.MatchState;
        Changed(receipt);
        receipt.GroupingState = ByOwner;
        await db.SaveChangesAsync(ct);
        await Loosen(db, image, match, ct);
        await Arrange(db, receipt, images.Where(i => i != image).ToList(), ct);
        await Rebuild(db, receipt, ct);
        return EditOutcome.Done;
    }, ct);

    // Unidentified pictures join the receipt after those it has, in the order chosen.
    public Task<EditOutcome> Add(long receiptId, int revision, IReadOnlyList<long> imageIds, CancellationToken ct) =>
        Edit(receiptId, revision, async (db, receipt, images) =>
    {
        var wanted = imageIds.Distinct().ToList();
        if (wanted.Count == 0) return EditOutcome.Invalid;
        var added = await db.ReceiptImages.Where(i => wanted.Contains(i.ReceiptImageId) && i.IsCurrent).ToListAsync(ct);
        if (added.Count != wanted.Count) return EditOutcome.NotFound;
        var old = added.Where(i => i.ReceiptId != null).Select(i => i.ReceiptId!.Value).Distinct().ToList();
        if (await db.Receipts.AnyAsync(r => old.Contains(r.ReceiptId) && (r.GroupingState == Automatic || r.GroupingState == ByOwner), ct))
            return EditOutcome.Stale;
        Changed(receipt);
        receipt.GroupingState = ByOwner;
        foreach (var written in await db.Receipts.Where(r => old.Contains(r.ReceiptId) && r.Comment != null)
            .OrderBy(r => r.ReceiptId).Select(r => r.Comment).ToListAsync(ct)) receipt.Comment = Lines(receipt.Comment, written);
        await Arrange(db, receipt, [.. images, .. wanted.Select(id => added.Single(i => i.ReceiptImageId == id))], ct);
        await Tidy(db, old, ct);
        await Rebuild(db, receipt, ct);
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
        CancellationToken ct) => Edit(receiptId, revision, async (db, receipt, _) =>
        await Apply(db, receipt, new(merchant, date, total, currency, receipt.Comment, null), false, ct), ct);

    // Everything the receipt page saves at once: the match, the values, the comment and the lines. All or nothing.
    public Task<EditOutcome> Save(long receiptId, int revision, ReceiptEdit edit, CancellationToken ct) =>
        Edit(receiptId, revision, async (db, receipt, _) =>
    {
        // The match was chosen against the saved values, so it is applied before they change.
        if (edit.MatchChanged)
        {
            var matched = edit.Posting is { } posting ? await Choose(db, receipt, posting, ct) : await Refuse(db, receipt, ct);
            if (matched != EditOutcome.Done) return matched;
        }
        return await Apply(db, receipt, edit, true, ct);
    }, ct);

    static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.ReplaceLineEndings(" ").Trim();

    // Approving is the owner saving the receipt page: also with nothing changed, what it says is then the owner's own.
    static async Task<EditOutcome> Apply(AlfredDb db, Receipt receipt, ReceiptEdit edit, bool approving, CancellationToken ct)
    {
        var (id, merchant, date, total) = (receipt.ReceiptId, Clean(edit.Merchant), edit.Date, edit.Total);
        var currency = Clean(edit.Currency)?.ToUpperInvariant();
        var comment = string.IsNullOrWhiteSpace(edit.Comment) ? null : edit.Comment.ReplaceLineEndings("\n").Trim();
        if (merchant?.Length > 400 || currency != null && (currency.Length != 3 || !currency.All(char.IsAsciiLetter))
            || total is { } t && Math.Abs(t) >= 1_000_000_000_000m || comment?.Length > CommentLimit) return EditOutcome.Invalid;
        var shown = await db.ReceiptExtractions.AsNoTracking().Where(e => e.ReceiptId == id)
            .OrderByDescending(e => e.ExtractionId).FirstOrDefaultAsync(ct);
        var shownId = shown?.ExtractionId;
        var lines = await db.ReceiptLines.AsNoTracking().Where(l => l.ExtractionId == shownId).OrderBy(l => l.Position).ToListAsync(ct);

        List<ReceiptLine>? changed = null;
        if (edit.Lines != null)
        {
            var next = new List<ReceiptLine>();
            foreach (var line in edit.Lines)
            {
                var before = line.Index >= 0 && line.Index < lines.Count ? lines[line.Index] : null;
                var text = Clean(line.Text);
                var note = Clean(line.Comment);
                // A line needs a name and an amount, except one the reading gave without and the owner left alone.
                if (text == null || text.Length > 1000 || note?.Length > 1000 || line.Amount is { } a && Math.Abs(a) >= 1_000_000_000_000m
                    || line.Amount == null && (before == null || before.Amount != null)) return EditOutcome.Invalid;
                var same = before != null && Clean(before.OriginalText) == text && before.Amount == line.Amount;
                if (line.Quantity is <= 0 or >= 1_000_000_000m || line.UnitPrice is { } p && Math.Abs(p) >= 1_000_000_000_000m)
                    return EditOutcome.Invalid;
                // A unit price is never lost by a correction. What the page filled in by itself is only stored once the
                // line or one of the two is changed.
                var (quantity, price) = (before?.Quantity, before?.UnitPrice);
                if (line.Units)
                {
                    var sent = LineUnits.Of(line.Amount, line.Quantity, line.UnitPrice);
                    if (!same || !LineUnits.Same(sent, LineUnits.Of(before!.Amount, before.Quantity, before.UnitPrice)))
                        (quantity, price) = (sent.Quantity, sent.UnitPrice);
                }
                next.Add(new ReceiptLine
                {
                    OriginalText = same ? before!.OriginalText : text, Comment = note, Amount = line.Amount, Position = next.Count + 1,
                    Quantity = quantity, UnitPrice = price, SourceReferences = before?.SourceReferences
                });
            }
            var unchanged = next.Count == lines.Count && next.Zip(lines).All(p => Clean(p.First.OriginalText) == Clean(p.Second.OriginalText)
                && p.First.Amount == p.Second.Amount && p.First.Comment == p.Second.Comment
                && p.First.Quantity == p.Second.Quantity && p.First.UnitPrice == p.Second.UnitPrice);
            if (!unchanged) changed = next;
        }

        // The page offers DKK when the reading gave no currency, which is not a change.
        var values = merchant != shown?.Merchant || date != shown?.PurchaseDate || total != shown?.Total
            || currency != shown?.Currency?.Trim() && !(shown?.Currency == null && currency == "DKK");
        if (comment != receipt.Comment?.ReplaceLineEndings("\n"))
        {
            receipt.Comment = comment;
            receipt.GroupingRevision++;
        }
        var approval = approving && !Checked(shown);
        if (!values && changed == null && !approval) return EditOutcome.Done;

        // A field is emptied by the owner when it had a value, or was emptied before and is left empty.
        var owner = await OwnerValues(db, id, ct);
        var earlier = Marks(owner).Cleared ?? [];
        string[] cleared = new (string Field, bool Empty, bool Had)[]
        {
            ("merchant", merchant == null, shown?.Merchant != null), ("date", date == null, shown?.PurchaseDate != null),
            ("total", total == null, shown?.Total != null), ("currency", currency == null, shown?.Currency != null)
        }.Where(f => f.Empty && (f.Had || earlier.Contains(f.Field))).Select(f => f.Field).ToArray();
        var typed = total != shown?.Total ? total != null : Typed(shown);
        var ownLines = changed != null || Marks(owner).Lines == true;
        var inputs = await db.ExtractionInputs.AsNoTracking().Where(i => i.ExtractionId == shownId).ToListAsync(ct);
        // Approving alone changes nothing a match was judged by, so the match stays.
        if (values || changed != null) Changed(receipt);
        else receipt.GroupingRevision++;
        receipt.GroupingState = ByOwner;
        var version = new ReceiptExtraction
        {
            ReceiptId = id, GroupingRevision = receipt.GroupingRevision, MergeVersion = OwnerMerge, ReviewState = "Confirmed",
            MergedJson = JsonSerializer.Serialize(new { merchant, date, total, currency, Cleared = cleared, TotalTyped = typed, Lines = ownLines, Checked = approving || Checked(shown) }),
            Merchant = merchant, PurchaseDate = date, Total = total, Currency = currency
        };
        db.Add(version);
        await db.SaveChangesAsync(ct);
        foreach (var line in changed ?? lines) (line.ReceiptLineId, line.ExtractionId) = (0, version.ExtractionId);
        foreach (var input in inputs) input.ExtractionId = version.ExtractionId;
        db.AddRange(changed ?? lines);
        db.AddRange(inputs);
        receipt.CurrentExtractionId = version.ExtractionId;
        return EditOutcome.Done;
    }

    // Renames the store on those of the receipts that carry exactly this name. Only the name changes: it is kept as the
    // owner's own, so a new reading does not bring the old one back, and nothing is approved by it.
    public Task<int> Rename(IReadOnlyList<long> receipts, string from, string to, CancellationToken ct) => Locked(async db =>
    {
        var renamed = 0;
        foreach (var receipt in await db.Receipts.Where(r => receipts.Contains(r.ReceiptId)).ToListAsync(ct))
        {
            if (!Accepted(receipt.GroupingState)) continue;
            var id = receipt.ReceiptId;
            var shown = await db.ReceiptExtractions.AsNoTracking().Where(e => e.ReceiptId == id)
                .OrderByDescending(e => e.ExtractionId).FirstOrDefaultAsync(ct);
            if (shown?.Merchant != from) continue;
            var owner = Marks(await OwnerValues(db, id, ct));
            var lines = await db.ReceiptLines.AsNoTracking().Where(l => l.ExtractionId == shown.ExtractionId).ToListAsync(ct);
            var inputs = await db.ExtractionInputs.AsNoTracking().Where(i => i.ExtractionId == shown.ExtractionId).ToListAsync(ct);
            receipt.GroupingRevision++;
            var version = new ReceiptExtraction
            {
                ReceiptId = id, GroupingRevision = receipt.GroupingRevision, MergeVersion = OwnerMerge, ReviewState = shown.ReviewState,
                MergedJson = JsonSerializer.Serialize(new { Merchant = to, Date = shown.PurchaseDate, shown.Total, shown.Currency,
                    Cleared = (owner.Cleared ?? []).Where(f => f != "merchant").ToArray(), TotalTyped = Typed(shown),
                    Lines = owner.Lines == true, Checked = Checked(shown) }),
                Merchant = to, PurchaseDate = shown.PurchaseDate, Total = shown.Total, Currency = shown.Currency
            };
            db.Add(version);
            await db.SaveChangesAsync(ct);
            foreach (var line in lines) (line.ReceiptLineId, line.ExtractionId) = (0, version.ExtractionId);
            foreach (var input in inputs) input.ExtractionId = version.ExtractionId;
            db.AddRange(lines);
            db.AddRange(inputs);
            receipt.CurrentExtractionId = version.ExtractionId;
            await db.SaveChangesAsync(ct);
            renamed++;
        }
        return renamed;
    }, ct);

    static async Task<List<decimal?>> Amounts(AlfredDb db, long? version, CancellationToken ct) =>
        await db.ReceiptLines.Where(l => l.ExtractionId == version).Select(l => l.Amount).ToListAsync(ct);

    // The owner may match any free posting; the rules above only say what is suggested. Moving a posting from another receipt, and leaving a posting, are never undone by
    // automatic matching.
    static async Task<EditOutcome> Choose(AlfredDb db, Receipt receipt, long postingId, CancellationToken ct)
    {
        var found = await (from p in db.Postings
            join a in db.Accounts on p.AccountId equals a.AccountId
            where p.PostingId == postingId
            select new MatchPosting(p.PostingId, p.BookingDate, p.Amount, a.Currency)).SingleOrDefaultAsync(ct);
        if (found == null) return EditOutcome.NotFound;
        if (receipt.PostingId == postingId) return EditOutcome.Done;
        // Only a free posting can be chosen. Its match has to be removed first.
        if (await db.Receipts.AnyAsync(r => r.PostingId == postingId && r.ReceiptId != receipt.ReceiptId, ct)) return EditOutcome.Taken;
        if (receipt.PostingId is { } old)
            (await db.Postings.SingleAsync(p => p.PostingId == old, ct)).BlockedReceiptId = receipt.ReceiptId;
        receipt.PostingId = null;
        // A posting is unique, so it is freed before it is taken.
        await db.SaveChangesAsync(ct);
        (receipt.PostingId, receipt.MatchState) = (postingId, ByOwner);
        receipt.GroupingRevision++;
        return EditOutcome.Done;
    }

    static async Task<EditOutcome> Refuse(AlfredDb db, Receipt receipt, CancellationToken ct)
    {
        if (receipt.PostingId is { } old)
            (await db.Postings.SingleAsync(p => p.PostingId == old, ct)).BlockedReceiptId = receipt.ReceiptId;
        (receipt.PostingId, receipt.MatchState) = (null, Unlinked);
        receipt.GroupingRevision++;
        return EditOutcome.Done;
    }

    // Replaces names the receipt the owner saw on the posting: it gives the posting up to this one, in the same change.
    public Task<EditOutcome> Link(long receiptId, int revision, long postingId, CancellationToken ct, long? replaces = null) =>
        Edit(receiptId, revision, async (db, receipt, _) =>
        {
            if (replaces is { } other && other != receiptId)
            {
                var holder = await db.Receipts.SingleOrDefaultAsync(r => r.ReceiptId == other && r.PostingId == postingId, ct);
                // Checked before anything is taken from the other receipt.
                if (holder == null) return EditOutcome.Stale;
                await Refuse(db, holder, ct);
                await db.SaveChangesAsync(ct);
            }
            return await Choose(db, receipt, postingId, ct);
        }, ct);

    public Task<EditOutcome> Unlink(long receiptId, int revision, CancellationToken ct) =>
        Edit(receiptId, revision, (db, receipt, _) => Refuse(db, receipt, ct), ct);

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
            IsDocument(image), image.PageCount, image.ReceiptId, receipt != null && Accepted(receipt.GroupingState), held?.Hold, held?.With,
            Captured: image.CapturedUtc, Uploaded: image.UploadedUtc) with { Picture = Version(image) };
    }

    // Every current file that is not part of an approved receipt.
    public async Task<List<ReceiptRow>> Unidentified(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await Files(db, ct)).Select(Row).Where(r => !r.Accepted).ToList();
    }

    static ReceiptSummary Summary(IReadOnlyList<Current> files, ILookup<long, decimal?> amounts)
    {
        var first = files.OrderBy(f => f.Image.Position).First();
        var receipt = first.Receipt!;
        // Once the owner has saved the receipt, that a file could not be read asks for nothing.
        var saved = Checked(first.Version);
        var status = new[] { Processing, Failed, Unsupported, Pending }
            .FirstOrDefault(s => !(saved && s is Failed or Unsupported) && files.Any(f => f.Status == s)) ?? Read;
        var lines = first.Version == null ? [] : amounts[first.Version.ExtractionId].ToList();
        return new(receipt.ReceiptId, first.Image.ReceiptImageId, first.Image.FileName, files.Count, status, first.Version?.Merchant,
            first.Version?.PurchaseDate, first.Version?.Total, first.Version?.Currency?.Trim(), receipt.GroupingState == ByOwner,
            receipt.PostingId != null, first.Version != null && Review(receipt, first.Version, lines),
            string.Join(" ", files.OrderBy(f => f.Image.Position).Select(f => f.Image.FileName)), Confirmed(receipt, first.Version))
            { Exact = Exact(first.Version, lines),
              Comment = receipt.Comment, Revision = receipt.GroupingRevision,
              // An image, a PDF, or both when the receipt's files differ.
              FileType = string.Join(" + ", files.Select(f => IsDocument(f.Image) ? "PDF" : "Billede").Distinct().Order(StringComparer.Ordinal)) };
    }

    // Every accepted receipt, newest purchase first and those without a date last.
    async Task<List<(ReceiptSummary Summary, Receipt Receipt)>> Accepted(AlfredDb db, CancellationToken ct)
    {
        var groups = (await Files(db, ct)).Where(f => f.Receipt != null && Accepted(f.Receipt.GroupingState))
            .GroupBy(f => f.Receipt!.ReceiptId).Select(g => g.ToList()).ToList();
        var versions = groups.Where(g => g[0].Version != null).Select(g => g[0].Version!.ExtractionId).ToList();
        var amounts = (await db.ReceiptLines.AsNoTracking().Where(l => versions.Contains(l.ExtractionId))
            .Select(l => new { l.ExtractionId, l.Amount }).ToListAsync(ct)).ToLookup(l => l.ExtractionId, l => l.Amount);
        return groups.Select(g => (Summary(g, amounts), g[0].Receipt!))
            .OrderByDescending(r => r.Item1.Date).ThenByDescending(r => r.Item1.Id).ToList();
    }

    public async Task<List<ReceiptSummary>> Receipts(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await Accepted(db, ct)).Select(r => r.Summary).ToList();
    }

    static IQueryable<PostingChoice> Postings(AlfredDb db, IQueryable<Posting> postings) => from p in postings
        join a in db.Accounts on p.AccountId equals a.AccountId
        orderby p.BookingDate, a.CustomName ?? a.Name, p.PostingId
        select new PostingChoice(p.PostingId, p.BookingDate, p.Amount, a.Currency, p.Description, a.CustomName ?? a.Name,
            a.AccountId, a.Number);

    public async Task<ReceiptView?> View(long receiptId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var all = await Accepted(db, ct);
        var found = all.Where(r => r.Summary.Id == receiptId).ToList();
        if (found.Count == 0) return null;
        var (summary, receipt) = found[0];
        var files = (await Files(db, ct)).Where(f => f.Receipt?.ReceiptId == receiptId).OrderBy(f => f.Image.Position).ToList();
        var version = files[0].Version?.ExtractionId;
        var lines = await db.ReceiptLines.AsNoTracking().Where(l => l.ExtractionId == version).OrderBy(l => l.Position)
            .Select(l => new ReceiptLineRow(l.OriginalText, l.Quantity, l.Amount, l.Comment, l.UnitPrice)).ToListAsync(ct);
        var linked = receipt.PostingId is { } posting
            ? await Postings(db, db.Postings.Where(p => p.PostingId == posting)).SingleOrDefaultAsync(ct) : null;
        // What the owner may choose: a free posting of the same amount and sign, booked on the purchase day or up to a
        // week after. A receipt in another currency may also take any kroner amount of the same sign.
        var taken = all.Where(r => r.Receipt.PostingId != null && r.Summary.Id != receiptId).Select(r => r.Receipt.PostingId!.Value).ToHashSet();
        List<PostingChoice> choices = [];
        if (summary is { ShownTotal: { } total, Date: { } date } && total != 0)
        {
            var to = date.AddDays(ReceiptMatching.OwnerDaysAfter);
            var mine = new MatchReceipt(receiptId, date, total, summary.Currency, false, true, summary.Exact);
            choices = (await Postings(db, db.Postings.Where(p => p.BookingDate >= date && p.BookingDate <= to)).ToListAsync(ct))
                .Where(p => !taken.Contains(p.Id) && ReceiptMatching.Choosable(mine, new(p.Id, p.Date, p.Amount, p.Currency.Trim()))).ToList();
        }
        var outside = linked != null && choices.All(c => c.Id != linked.Id);
        if (outside) choices.Add(linked!);
        choices = choices.OrderBy(c => c.Date).ThenBy(c => c.Account, StringComparer.Create(Shell.Danish, false)).ToList();
        var edited = receipt.Comment != null
            || await db.ReceiptExtractions.AnyAsync(e => e.ReceiptId == receiptId && e.MergeVersion == OwnerMerge, ct);
        return new(summary, receipt.GroupingRevision, files.Select(Row).ToList(), lines, linked, choices, receipt.Comment, edited,
            version != null) { LinkedOutside = outside };
    }

    public async Task<FreePostings?> Free(long receiptId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await db.Receipts.AnyAsync(r => r.ReceiptId == receiptId, ct)) return null;
        var currency = await db.ReceiptExtractions.Where(e => e.ReceiptId == receiptId).OrderByDescending(e => e.ExtractionId)
            .Select(e => e.Currency).FirstOrDefaultAsync(ct);
        var postings = await Postings(db, db.Postings.Where(p => !db.Receipts.Any(r => r.PostingId == p.PostingId && r.ReceiptId != receiptId)))
            .ToListAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().OrderBy(a => a.Position).ThenBy(a => a.AccountId).ToListAsync(ct);
        return new(currency?.Trim() ?? "DKK", postings.OrderByDescending(p => p.Date).ThenByDescending(p => p.Id).ToList(),
            accounts.Select(a => (a.AccountId, a.DisplayName)).ToList());
    }

    // The receipt of each matched posting among these.
    public async Task<Dictionary<long, ReceiptSummary>> Matched(IReadOnlyList<long> postings, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await Accepted(db, ct)).Where(r => r.Receipt.PostingId is { } id && postings.Contains(id))
            .ToDictionary(r => r.Receipt.PostingId!.Value, r => r.Summary);
    }

    // The item lines of the receipt on each posting, when they add up to what the receipt says in kroner.
    public async Task<Dictionary<long, (long ReceiptId, List<(long Id, string Text, decimal Amount)> Lines)>> MatchedLines(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var matched = (await Accepted(db, ct)).Where(r => r.Receipt.PostingId != null && !r.Summary.Review
            && (r.Summary.Currency ?? "DKK") == "DKK").ToList();
        var receipts = matched.Select(r => r.Receipt.ReceiptId).ToList();
        var versions = await db.ReceiptExtractions.AsNoTracking().Where(e => receipts.Contains(e.ReceiptId))
            .GroupBy(e => e.ReceiptId).Select(g => new { Receipt = g.Key, Version = g.Max(e => e.ExtractionId) })
            .ToDictionaryAsync(v => v.Receipt, v => v.Version, ct);
        var ids = versions.Values.ToList();
        var lines = (await db.ReceiptLines.AsNoTracking().Where(l => ids.Contains(l.ExtractionId)).OrderBy(l => l.Position).ToListAsync(ct))
            .ToLookup(l => l.ExtractionId);
        return matched.Where(r => versions.TryGetValue(r.Receipt.ReceiptId, out var v) && lines[v].Any() && lines[v].All(l => l.Amount != null))
            .ToDictionary(r => r.Receipt.PostingId!.Value, r => (r.Receipt.ReceiptId,
                lines[versions[r.Receipt.ReceiptId]].Select(l => (l.ReceiptLineId, l.OriginalText, l.Amount!.Value)).ToList()));
    }

    // Every posting that has a receipt, for the list's receipt filters.
    public async Task<List<long>> MatchedPostings(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await Accepted(db, ct)).Where(r => r.Receipt.PostingId != null).Select(r => r.Receipt.PostingId!.Value).ToList();
    }

    // The matched postings whose receipt carries a comment, for the list's comment filters.
    public async Task<List<long>> CommentedPostings(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await Accepted(db, ct)).Where(r => r.Receipt.PostingId != null && r.Receipt.Comment != null)
            .Select(r => r.Receipt.PostingId!.Value).ToList();
    }

    // One posting with its receipt, or the free receipts it can be given. Those in another currency come last.
    public async Task<PostingMatch?> Match(long postingId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var posting = await Postings(db, db.Postings.Where(p => p.PostingId == postingId)).SingleOrDefaultAsync(ct);
        if (posting == null) return null;
        var all = await Accepted(db, ct);
        static ReceiptChoice Choice((ReceiptSummary Summary, Receipt Receipt) r) => new(r.Summary.Id, r.Receipt.GroupingRevision,
            r.Summary.FileName, r.Summary.Merchant, r.Summary.Date, r.Summary.ShownTotal, r.Summary.Currency);
        var linked = all.Where(r => r.Receipt.PostingId == postingId).Select(Choice).FirstOrDefault();
        var choices = linked != null ? [] : all.Where(r => r.Receipt.PostingId == null && ReceiptMatching.Choosable(
                new(r.Summary.Id, r.Summary.Date, r.Summary.ShownTotal, r.Summary.Currency, false, true, r.Summary.Exact),
                new(posting.Id, posting.Date, posting.Amount, posting.Currency.Trim())))
            .Select(Choice).OrderBy(c => (c.Currency ?? "DKK") != "DKK").ToList();
        // What the popup's text field searches beside the store and the date: the files, the comment and the lines.
        var free = all.Where(r => r.Receipt.PostingId == null).ToList();
        var ids = free.Select(r => r.Summary.Id).ToList();
        var latest = await db.ReceiptExtractions.AsNoTracking().Where(e => ids.Contains(e.ReceiptId))
            .GroupBy(e => e.ReceiptId).Select(g => new { Receipt = g.Key, Version = g.Max(e => e.ExtractionId) })
            .ToDictionaryAsync(v => v.Receipt, v => v.Version, ct);
        var versions = latest.Values.ToList();
        var lines = (await db.ReceiptLines.AsNoTracking().Where(l => versions.Contains(l.ExtractionId))
            .Select(l => new { l.ExtractionId, l.OriginalText, l.Comment }).ToListAsync(ct)).ToLookup(l => l.ExtractionId);
        var files = linked == null ? [] : (await Files(db, ct)).Where(f => f.Receipt?.ReceiptId == linked.Id)
            .OrderBy(f => f.Image.Position).Select(Row).ToList();
        return new(posting, linked, choices, free.Select(r => Choice(r) with
        {
            Text = string.Join(' ', lines[latest.GetValueOrDefault(r.Summary.Id)].Select(l => l.OriginalText + " " + l.Comment)
                .Prepend(r.Receipt.Comment).Prepend(r.Summary.FileNames))
        }).ToList()) { Files = files };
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
            parsed.Lines.Select(l => new ReceiptLineRow(l.Text, l.Quantity, l.Amount, null, l.UnitPrice)).ToList());
    }
}
