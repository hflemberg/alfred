using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

public sealed record AnalysisCategory(long Id, string Name);
public sealed record AnalysisGroup(string Name, string? Account, List<AnalysisCategory> Categories);
// Spending is positive, a refund negative. A part with a line is one item line of the matched receipt.
public sealed record AnalysisPart(long? Line, long? Category, decimal Amount, string? Item);
public sealed record AnalysisExpense(long Id, string Date, string Name, string Account, bool Mixed, List<AnalysisPart> Parts);
public sealed record AnalysisRule(long Id, string Merchant, long? Category);
public sealed record AnalysisView(string Today, List<AnalysisGroup> Groups, List<AnalysisExpense> Expenses, List<AnalysisRule> Rules);
public sealed record CategoryChange(long Posting, long? Line, long? Category, bool Rule);

// What the Analyse tab shows and changes. The page does the periods and sums; this decides what counts as spending.
public static class Analysis
{
    const string Owner = "Owner";
    // Two sides of a transfer between own accounts are booked at most this far apart.
    const int TransferDays = 2;

    public static async Task<AnalysisView> View(IDbContextFactory<AlfredDb> factory, ReceiptPipeline? pipeline, CancellationToken ct,
        bool categorise = true)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        // Only a page that shows the result writes the rules' categories; Alfred's tools only read.
        if (categorise) await Categorizer.Apply(db, ct);
        var accounts = await db.Accounts.AsNoTracking().ToListAsync(ct);
        // Amounts of different currencies cannot be added, so only kroner count.
        var kroner = accounts.Where(a => a.Currency.Trim() == "DKK").ToDictionary(a => a.AccountId);
        var ids = kroner.Keys.ToList();
        var postings = await db.Postings.AsNoTracking().Where(p => ids.Contains(p.AccountId) && p.Status == "Booked" && p.Amount != 0)
            .OrderBy(p => p.BookingDate).ThenBy(p => p.PostingId).ToListAsync(ct);
        var lines = pipeline == null ? [] : await pipeline.MatchedLines(ct);
        var chosen = await LineChoices(db, ct);
        var moved = OwnTransfers(postings);

        var expenses = new List<AnalysisExpense>();
        foreach (var p in postings)
        {
            if (moved.Contains(p.PostingId) || p.CategoryId is SpendingCategories.Transfers or SpendingCategories.Income) continue;
            // Money in counts only as a refund of its category, so without one it stays out.
            if (p.Amount > 0 && p.CategoryId == null) continue;
            List<AnalysisPart> parts = lines.TryGetValue(p.PostingId, out var receipt) && receipt.Lines.Sum(l => l.Amount) == -p.Amount
                ? receipt.Lines.Select(l => new AnalysisPart(l.Id,
                    chosen.TryGetValue((receipt.ReceiptId, l.Text, l.Amount), out var own) ? own : p.CategoryId, l.Amount, l.Text)).ToList()
                : [new(null, p.CategoryId, -p.Amount, null)];
            var text = Merchants.Text(p.Description);
            expenses.Add(new(p.PostingId, p.BookingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Merchants.Name(p.Description),
                kroner[p.AccountId].DisplayName, Regex.IsMatch(text, SpendingCategories.Supermarkets, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), parts));
        }

        var rules = await db.CategoryRules.AsNoTracking().Where(r => r.IsActive && r.Source == Owner).OrderBy(r => r.Pattern)
            .Select(r => new AnalysisRule(r.CategoryRuleId, r.Pattern, r.CategoryId)).ToListAsync(ct);
        // A group names its account only when exactly one account is called as in the mockup.
        var groups = SpendingCategories.Groups.Select(g => new AnalysisGroup(g.Name,
            accounts.Count(a => string.Equals(a.DisplayName.Trim(), g.Account, StringComparison.OrdinalIgnoreCase)) == 1 ? g.Account : null,
            g.Items.Select(i => new AnalysisCategory(i.Id, i.Name)).ToList())).ToList();
        return new(Shell.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), groups, expenses, rules);
    }

    // Equal opposite amounts on two of the owner's accounts, neither of them known as a purchase or refund.
    static HashSet<long> OwnTransfers(List<Posting> postings)
    {
        static bool Open(Posting p) => !p.ManualCategory && p.CategoryId is null or SpendingCategories.Transfers or SpendingCategories.Income;
        var incoming = postings.Where(p => p.Amount > 0 && Open(p)).ToLookup(p => p.Amount);
        var paired = new HashSet<long>();
        foreach (var p in postings.Where(p => p.Amount < 0 && Open(p)))
        {
            var other = incoming[-p.Amount].FirstOrDefault(q => q.AccountId != p.AccountId && !paired.Contains(q.PostingId)
                && Math.Abs(q.BookingDate.DayNumber - p.BookingDate.DayNumber) <= TransferDays);
            if (other == null) continue;
            paired.Add(p.PostingId);
            paired.Add(other.PostingId);
        }
        return paired;
    }

    // The owner's category of a receipt line, found again by text and amount when the receipt got new lines.
    static async Task<Dictionary<(long Receipt, string Text, decimal Amount), long?>> LineChoices(AlfredDb db, CancellationToken ct) =>
        (await (from c in db.LineClassifications.AsNoTracking()
                where c.IsActive && c.Source == Owner
                join l in db.ReceiptLines on c.ReceiptLineId equals l.ReceiptLineId
                join e in db.ReceiptExtractions on l.ExtractionId equals e.ExtractionId
                orderby c.CreatedUtc, c.ClassificationId
                select new { e.ReceiptId, l.OriginalText, l.Amount, c.CategoryId }).ToListAsync(ct))
        .GroupBy(x => (x.ReceiptId, x.OriginalText, x.Amount ?? 0)).ToDictionary(g => g.Key, g => g.Last().CategoryId);

    static bool Choosable(long? category) => category == null || SpendingCategories.Groups.Any(g => g.Items.Any(i => i.Id == category));

    // False when the posting, line or category is not one the owner can choose.
    public static async Task<bool> Change(IDbContextFactory<AlfredDb> factory, ReceiptPipeline? pipeline, CategoryChange change, CancellationToken ct)
    {
        if (!Choosable(change.Category)) return false;
        var lines = change.Line == null || pipeline == null ? null : await pipeline.MatchedLines(ct);
        await using var strategy = await factory.CreateDbContextAsync(ct);
        return await strategy.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var posting = await db.Postings.SingleOrDefaultAsync(p => p.PostingId == change.Posting, ct);
            if (posting == null) return false;
            if (change.Line is { } line)
            {
                if (lines == null || !lines.TryGetValue(posting.PostingId, out var receipt) || receipt.Lines.All(l => l.Id != line)) return false;
                await db.LineClassifications.Where(c => c.ReceiptLineId == line && c.Source == Owner).ExecuteDeleteAsync(ct);
                db.Add(new LineClassification { ReceiptLineId = line, CategoryId = change.Category, Source = Owner });
            }
            else if (change.Rule)
            {
                var merchant = Merchants.Name(posting.Description);
                if (merchant.Length > 2000) return false;
                var rule = await db.CategoryRules.FirstOrDefaultAsync(r => r.Source == Owner && r.Pattern == merchant, ct);
                if (rule == null) db.Add(rule = new CategoryRule { Source = Owner, Pattern = merchant, Priority = SpendingCategories.OwnerPriority });
                else rule.Revision++;
                (rule.CategoryId, rule.IsActive) = (change.Category, true);
                // Choosing a rule replaces the single choices made before for the same merchant.
                var manual = await db.Postings.Where(p => p.ManualCategory).ToListAsync(ct);
                foreach (var other in manual.Where(p => string.Equals(Merchants.Name(p.Description), merchant, StringComparison.OrdinalIgnoreCase)))
                    other.ManualCategory = false;
            }
            else
            {
                (posting.CategoryId, posting.ManualCategory, posting.CategoryRuleId, posting.RuleRevision) = (change.Category, true, null, null);
            }
            await db.SaveChangesAsync(ct);
            if (change.Rule && change.Line == null) await Categorizer.Apply(db, ct);
            await tx.CommitAsync(ct);
            return true;
        });
    }

    // Gives a posting back to the rules.
    public static async Task<bool> Automatic(IDbContextFactory<AlfredDb> factory, long postingId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (await db.Postings.Where(p => p.PostingId == postingId)
            .ExecuteUpdateAsync(u => u.SetProperty(p => p.ManualCategory, false), ct) == 0) return false;
        await Categorizer.Apply(db, ct);
        return true;
    }

    // The rule is kept, switched off, because postings record which rule chose their category.
    public static async Task<bool> RemoveRule(IDbContextFactory<AlfredDb> factory, long id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var rule = await db.CategoryRules.SingleOrDefaultAsync(r => r.CategoryRuleId == id && r.Source == Owner && r.IsActive, ct);
        if (rule == null) return false;
        rule.IsActive = false;
        rule.Revision++;
        await db.SaveChangesAsync(ct);
        await Categorizer.Apply(db, ct);
        return true;
    }
}
