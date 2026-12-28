using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

// The merchant behind a posting text, without card words and shop numbers.
public static class Merchants
{
    const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly Regex Prefix = new(@"^(debitkort |debitcard |dk-nota[cz]?#? ?|dk |mobilepay: ?|forretning: |bs )", Options);
    static readonly Regex MobilePay = new(@"^.*(mobilepay:?|mob\.pay\*?) ?", Options);

    // What the rules are matched against.
    public static string Text(string? description)
    {
        var text = Regex.Replace(description ?? "", @"\s+", " ").Trim();
        while (Prefix.Match(text) is { Success: true } prefix) text = text[prefix.Length..].TrimStart();
        var tail = MobilePay.Replace(text, "").Trim();
        return tail.Length > 0 ? tail : text;
    }

    // What the owner sees and makes rules about.
    public static string Name(string? description)
    {
        var text = Text(description);
        var name = Regex.Replace(text, @"( +[#*]?\d[\d./-]+)+$", "").Trim();
        return name.Length > 0 ? name : text.Length > 0 ? text : "Uden tekst";
    }
}

// Gives every posting without a choice of the owner's the category of the best rule. Safe to run at any time.
public static class Categorizer
{
    sealed record Compiled(CategoryRule Rule, Regex? Pattern);

    public static async Task Apply(AlfredDb db, CancellationToken ct)
    {
        var rules = (await db.CategoryRules.AsNoTracking().Where(r => r.IsActive).ToListAsync(ct)).Select(Compile)
            .Where(r => r != null).Select(r => r!).OrderByDescending(r => r.Rule.Priority).ToList();
        var postings = await db.Postings.AsNoTracking().Where(p => !p.ManualCategory)
            .Select(p => new { p.PostingId, p.Description, p.Amount, p.CategoryId, p.CategoryRuleId, p.RuleRevision }).ToListAsync(ct);
        var changes = postings.Select(p => (p, Rule: Best(rules, p.Description, p.Amount)))
            .Where(x => x.p.CategoryId != x.Rule?.CategoryId || x.p.CategoryRuleId != x.Rule?.CategoryRuleId || x.p.RuleRevision != x.Rule?.Revision)
            .GroupBy(x => (x.Rule?.CategoryId, x.Rule?.CategoryRuleId, x.Rule?.Revision), x => x.p.PostingId);
        foreach (var change in changes)
        {
            var (category, rule, revision) = change.Key;
            foreach (var ids in change.Chunk(1000))
                // A choice made meanwhile stays.
                await db.Postings.Where(p => ids.Contains(p.PostingId) && !p.ManualCategory).ExecuteUpdateAsync(u => u
                    .SetProperty(p => p.CategoryId, category).SetProperty(p => p.CategoryRuleId, rule)
                    .SetProperty(p => p.RuleRevision, revision), ct);
        }
    }

    // What the rules give this posting, whatever it has now.
    public static async Task<long?> Suggest(AlfredDb db, Posting posting, CancellationToken ct) =>
        Best((await db.CategoryRules.AsNoTracking().Where(r => r.IsActive).ToListAsync(ct)).Select(Compile)
            .Where(r => r != null).Select(r => r!).OrderByDescending(r => r.Rule.Priority).ToList(), posting.Description, posting.Amount)?.CategoryId;

    static Compiled? Compile(CategoryRule rule)
    {
        if (rule.Source == CategoryRule.Owner) return new(rule, null);
        try { return new(rule, new Regex(rule.Pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1))); }
        catch (ArgumentException) { return null; }
    }

    // The highest priority wins. Rules of equal priority that disagree leave the posting for the owner.
    static CategoryRule? Best(List<Compiled> rules, string description, decimal amount)
    {
        var text = Merchants.Text(description).ToLowerInvariant();
        var name = Merchants.Name(description);
        CategoryRule? best = null;
        foreach (var (rule, pattern) in rules)
        {
            if (best != null && rule.Priority < best.Priority) break;
            // Income is only money coming in.
            if (rule.CategoryId == SpendingCategories.Income && amount <= 0) continue;
            if (pattern == null ? !string.Equals(name, rule.Pattern, StringComparison.OrdinalIgnoreCase) : !pattern.IsMatch(text)) continue;
            if (best == null) best = rule;
            else if (best.CategoryId != rule.CategoryId) return null;
        }
        return best;
    }
}
