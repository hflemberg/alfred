using Microsoft.EntityFrameworkCore;

// The owner's comments on postings and the links between them. They share the receipts' lock, so a match made in the
// background never crosses a comment being saved.
public sealed partial class ReceiptPipeline
{
    public const int PostingCommentLimit = 500, CommentLimit = 10_000;

    static string? Lines(string? first, string? second) => first == null ? second : second == null ? first : first + "\n" + second;

    // A posting with a receipt has no comment of its own. Whatever attached it, the words move to the receipt, under
    // what the receipt already says. Run at the end of every change.
    static async Task MoveComments(AlfredDb db, CancellationToken ct)
    {
        var found = await (from r in db.Receipts
            join p in db.Postings on r.PostingId equals p.PostingId
            where p.Comment != null
            select new { Receipt = r, Posting = p }).ToListAsync(ct);
        if (found.Count == 0) return;
        foreach (var pair in found)
        {
            pair.Receipt.Comment = Lines(pair.Receipt.Comment, pair.Posting.Comment);
            pair.Posting.Comment = null;
            // A receipt page opened before this shows the old comment, so it may not be saved over the new one.
            pair.Receipt.GroupingRevision++;
        }
        await db.SaveChangesAsync(ct);
    }

    // An empty text removes the comment. A posting with a receipt shows and changes the receipt's comment, which is
    // stored once; the caller names the receipt and the revision it saw.
    public Task<EditOutcome> Comment(long postingId, string? text, CancellationToken ct, long? receiptId = null, int revision = 0) => Locked(async db =>
    {
        var comment = string.IsNullOrWhiteSpace(text) ? null : text.ReplaceLineEndings("\n").Trim();
        if (comment?.Length > (receiptId == null ? PostingCommentLimit : CommentLimit)) return EditOutcome.Invalid;
        var posting = await db.Postings.SingleOrDefaultAsync(p => p.PostingId == postingId, ct);
        if (posting == null) return EditOutcome.NotFound;
        var receipt = await db.Receipts.SingleOrDefaultAsync(r => r.PostingId == postingId, ct);
        if (receiptId == null)
        {
            if (receipt != null) return EditOutcome.Taken;
            posting.Comment = comment;
            return EditOutcome.Done;
        }
        if (receipt == null || receipt.ReceiptId != receiptId || receipt.GroupingRevision != revision) return EditOutcome.Stale;
        if (receipt.Comment != comment)
        {
            receipt.Comment = comment;
            receipt.GroupingRevision++;
        }
        return EditOutcome.Done;
    }, ct);

    public Task<EditOutcome> Pair(long postingId, long otherId, CancellationToken ct) => Locked(async db =>
    {
        if (postingId == otherId) return EditOutcome.Invalid;
        var both = await db.Postings.Where(p => p.PostingId == postingId || p.PostingId == otherId).ToListAsync(ct);
        if (both.Count != 2) return EditOutcome.NotFound;
        if (both.Any(p => p.LinkedPostingId != null)) return EditOutcome.Taken;
        (both[0].LinkedPostingId, both[1].LinkedPostingId) = (both[1].PostingId, both[0].PostingId);
        return EditOutcome.Done;
    }, ct);

    public Task<EditOutcome> Unpair(long postingId, CancellationToken ct) => Locked(async db =>
    {
        var both = await db.Postings.Where(p => p.PostingId == postingId || p.LinkedPostingId == postingId).ToListAsync(ct);
        if (both.Count == 0) return EditOutcome.NotFound;
        foreach (var posting in both) posting.LinkedPostingId = null;
        return EditOutcome.Done;
    }, ct);
}
