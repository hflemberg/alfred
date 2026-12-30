using Microsoft.EntityFrameworkCore;

public sealed record SectionInput(Guid Id, string? Name);
public sealed record CostInput(Guid Id, Guid Section, Guid? Parent, string? Name, Dictionary<int, decimal>? Amounts);
public sealed record YearInput(int Revision, decimal? Opening, Dictionary<int, decimal>? Transfer, Dictionary<int, decimal>? Known,
    List<SectionInput>? Sections, List<CostInput>? Costs);
public sealed record LinkInput(long Posting, int Year, int Month, Guid? Cost);

public sealed record YearView(int Year, int Revision, decimal? Opening, Dictionary<int, decimal> Transfer, Dictionary<int, decimal> Known,
    List<SectionInput> Sections, List<CostInput> Costs);
public sealed record AccountView(long Id, string Name);
public sealed record PostingView(long Id, string Date, string Name, decimal Value, long Account);
public sealed record BudgetView(string Today, long? Account, List<AccountView> Accounts, List<YearView> Years,
    List<LinkInput> Links, List<PostingView> Postings);

// Why nothing was changed, and the status that says so.
public sealed record BudgetResult(string? Error = null, int Status = 200, int Revision = 0)
{
    public static BudgetResult Refused(string error = "Ændringen kunne ikke gemmes.", int status = 400) => new(error, status);
    public static readonly BudgetResult Stale = new("Budgettet er ændret et andet sted. Det er hentet igen; prøv ændringen igen.", 409);
}

// Every change is one transaction, so it happens completely or not at all.
public class BudgetStore(IDbContextFactory<AlfredDb> factory)
{
    static bool IsYear(int year) => year is >= 2000 and <= 2099;
    static bool IsAmount(decimal n) => Math.Abs(n) < 1_000_000_000m && decimal.Round(n, 2) == n;
    static bool IsMonths(Dictionary<int, decimal>? values) => values == null || values.All(x => x.Key is >= 1 and <= 12 && IsAmount(x.Value));
    static bool IsName(string? name, int length) => !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= length;

    Task<BudgetResult> InTransaction(Func<AlfredDb, Task<BudgetResult>> change, CancellationToken ct) => InTransaction(change, BudgetResult.Stale, ct);

    async Task<BudgetResult> InTransaction(Func<AlfredDb, Task<BudgetResult>> change, BudgetResult clash, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        try
        {
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var result = await change(db);
                if (result.Error == null) await transaction.CommitAsync(ct);
                return result;
            });
        }
        // Two writes at the same moment: the later one loses.
        catch (DbUpdateException) { return clash; }
    }

    // The account chosen under Indstillinger, or else the one named "Budget".
    static async Task<long?> Account(AlfredDb db, CancellationToken ct) =>
        (await db.BudgetSettings.AsNoTracking().FirstOrDefaultAsync(ct))?.AccountId
        ?? (await db.Accounts.AsNoTracking().OrderBy(a => a.AccountId).ToListAsync(ct))
            .FirstOrDefault(a => a.DisplayName.Equals("Budget", StringComparison.OrdinalIgnoreCase))?.AccountId;

    public async Task<BudgetView> View(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var years = await db.BudgetYears.AsNoTracking().OrderBy(x => x.Year).ToListAsync(ct);
        var months = (await db.BudgetMonths.AsNoTracking().ToListAsync(ct)).ToLookup(x => x.Year);
        var sections = (await db.BudgetSections.AsNoTracking().OrderBy(x => x.Position).ToListAsync(ct)).ToLookup(x => x.Year);
        var costs = (await db.BudgetCosts.AsNoTracking().OrderBy(x => x.Position).ToListAsync(ct)).ToLookup(x => x.BudgetSectionId);
        var amounts = (await db.BudgetAmounts.AsNoTracking().ToListAsync(ct)).ToLookup(x => x.BudgetCostId);
        var links = await db.BudgetLinks.AsNoTracking().ToListAsync(ct);
        var account = await Account(db, ct);
        var accounts = await db.Accounts.AsNoTracking().OrderBy(a => a.Position).ThenBy(a => a.AccountId).ToListAsync(ct);
        // The budget account's postings, and any other posting a line already holds.
        var postings = await db.Postings.AsNoTracking()
            .Where(p => p.AccountId == account || db.BudgetLinks.Any(l => l.PostingId == p.PostingId))
            .OrderByDescending(p => p.BookingDate).ThenByDescending(p => p.PostingId)
            .Select(p => new { p.PostingId, p.BookingDate, p.Description, p.Amount, p.AccountId }).ToListAsync(ct);

        return new(Shell.Now.ToString("yyyy-MM-dd"), account,
            [.. accounts.Select(a => new AccountView(a.AccountId, a.DisplayName))],
            [.. years.Select(y => new YearView(y.Year, y.Revision, y.Opening,
                months[y.Year].Where(m => m.Transfer != null).ToDictionary(m => m.Month, m => m.Transfer!.Value),
                months[y.Year].Where(m => m.Known != null).ToDictionary(m => m.Month, m => m.Known!.Value),
                [.. sections[y.Year].Select(s => new SectionInput(s.BudgetSectionId, s.Name))],
                [.. sections[y.Year].SelectMany(s => costs[s.BudgetSectionId]).Select(c => new CostInput(c.BudgetCostId,
                    c.BudgetSectionId, c.ParentCostId, c.Name, amounts[c.BudgetCostId].ToDictionary(a => a.Month, a => a.Amount)))]))],
            [.. links.Select(l => new LinkInput(l.PostingId, l.Year, l.Month, l.BudgetCostId))],
            [.. postings.Select(p => new PostingView(p.PostingId, p.BookingDate.ToString("yyyy-MM-dd"), p.Description, p.Amount, p.AccountId))]);
    }

    // The whole year as the page has it. Rows that are gone are deleted with their links.
    public Task<BudgetResult> Save(int year, YearInput input, CancellationToken ct)
    {
        var sections = input.Sections ?? [];
        var costs = input.Costs ?? [];
        if (!IsYear(year) || input.Opening is { } opening && !IsAmount(opening) || !IsMonths(input.Transfer) || !IsMonths(input.Known)
            || sections.Count > 100 || costs.Count > 1000
            || sections.Any(s => s == null || s.Id == Guid.Empty || !IsName(s.Name, 40))
            || costs.Any(c => c == null || c.Id == Guid.Empty || !IsName(c.Name, 60) || !IsMonths(c.Amounts))
            || sections.Select(s => s.Id).Distinct().Count() != sections.Count
            || costs.Select(c => c.Id).Distinct().Count() != costs.Count)
            return Task.FromResult(BudgetResult.Refused());
        var byId = costs.ToDictionary(c => c.Id);
        var known = sections.Select(s => s.Id).ToHashSet();
        // A part stands under a cost of the same section that is not itself a part.
        if (costs.Any(c => !known.Contains(c.Section) || c.Parent is { } parent
                && (!byId.TryGetValue(parent, out var above) || above.Parent != null || above.Section != c.Section || parent == c.Id)))
            return Task.FromResult(BudgetResult.Refused());

        return InTransaction(async db =>
        {
            var row = await db.BudgetYears.FindAsync([year], ct);
            if ((row?.Revision ?? 0) != input.Revision) return BudgetResult.Stale;
            if (row == null) db.BudgetYears.Add(row = new() { Year = year });
            row.Opening = input.Opening;
            row.Revision++;

            var oldSections = await db.BudgetSections.Where(x => x.Year == year).ToListAsync(ct);
            var sectionIds = oldSections.Select(x => x.BudgetSectionId).ToList();
            var oldCosts = await db.BudgetCosts.Where(x => sectionIds.Contains(x.BudgetSectionId)).ToListAsync(ct);
            var costIds = oldCosts.Select(x => x.BudgetCostId).ToList();
            // An id already used by another year is not this year's to change.
            var newSections = known.Except(sectionIds).ToList();
            var newCosts = byId.Keys.Except(costIds).ToList();
            if (await db.BudgetSections.AnyAsync(x => newSections.Contains(x.BudgetSectionId), ct)
                || await db.BudgetCosts.AnyAsync(x => newCosts.Contains(x.BudgetCostId), ct)) return BudgetResult.Refused();

            db.BudgetMonths.RemoveRange(await db.BudgetMonths.Where(x => x.Year == year).ToListAsync(ct));
            db.BudgetAmounts.RemoveRange(await db.BudgetAmounts.Where(x => costIds.Contains(x.BudgetCostId)).ToListAsync(ct));
            var gone = costIds.Except(byId.Keys).ToList();
            await db.BudgetLinks.Where(l => l.Year == year && l.BudgetCostId != null && gone.Contains(l.BudgetCostId.Value)).ExecuteDeleteAsync(ct);
            // Parents are cleared first, so rows can be moved and removed in any order.
            foreach (var cost in oldCosts) cost.ParentCostId = null;
            await db.SaveChangesAsync(ct);

            db.BudgetCosts.RemoveRange(oldCosts.Where(x => gone.Contains(x.BudgetCostId)));
            await db.SaveChangesAsync(ct);
            db.BudgetSections.RemoveRange(oldSections.Where(x => !known.Contains(x.BudgetSectionId)));
            for (var i = 0; i < sections.Count; i++)
            {
                var section = oldSections.FirstOrDefault(x => x.BudgetSectionId == sections[i].Id)
                    ?? db.BudgetSections.Add(new() { BudgetSectionId = sections[i].Id, Year = year }).Entity;
                section.Name = sections[i].Name!.Trim();
                section.Position = i;
            }
            var rows = new Dictionary<Guid, BudgetCost>();
            for (var i = 0; i < costs.Count; i++)
            {
                var cost = oldCosts.FirstOrDefault(x => x.BudgetCostId == costs[i].Id)
                    ?? db.BudgetCosts.Add(new() { BudgetCostId = costs[i].Id }).Entity;
                cost.BudgetSectionId = costs[i].Section;
                cost.Name = costs[i].Name!.Trim();
                cost.Position = i;
                rows[cost.BudgetCostId] = cost;
            }
            await db.SaveChangesAsync(ct);

            foreach (var cost in costs)
            {
                rows[cost.Id].ParentCostId = cost.Parent;
                db.BudgetAmounts.AddRange((cost.Amounts ?? []).Select(a => new BudgetAmount { BudgetCostId = cost.Id, Month = a.Key, Amount = a.Value }));
            }
            for (var month = 1; month <= 12; month++)
            {
                decimal? transfer = input.Transfer != null && input.Transfer.TryGetValue(month, out var t) ? t : null;
                decimal? balance = input.Known != null && input.Known.TryGetValue(month, out var k) ? k : null;
                if (transfer != null || balance != null) db.BudgetMonths.Add(new() { Year = year, Month = month, Transfer = transfer, Known = balance });
            }
            await db.SaveChangesAsync(ct);
            return new(Revision: row.Revision);
        }, ct);
    }

    public Task<BudgetResult> Remove(int year, CancellationToken ct) => InTransaction(async db =>
    {
        if (await db.BudgetYears.FindAsync([year], ct) == null) return BudgetResult.Refused("Budgettet findes ikke længere.", 404);
        var sections = db.BudgetSections.Where(x => x.Year == year).Select(x => x.BudgetSectionId);
        var costs = db.BudgetCosts.Where(x => sections.Contains(x.BudgetSectionId));
        await db.BudgetLinks.Where(l => l.Year == year).ExecuteDeleteAsync(ct);
        await db.BudgetAmounts.Where(a => costs.Select(c => c.BudgetCostId).Contains(a.BudgetCostId)).ExecuteDeleteAsync(ct);
        await costs.Where(c => c.ParentCostId != null).ExecuteDeleteAsync(ct);
        await costs.ExecuteDeleteAsync(ct);
        await db.BudgetSections.Where(x => x.Year == year).ExecuteDeleteAsync(ct);
        await db.BudgetMonths.Where(x => x.Year == year).ExecuteDeleteAsync(ct);
        await db.BudgetYears.Where(x => x.Year == year).ExecuteDeleteAsync(ct);
        return new();
    }, ct);

    // Whether the line still stands in Budget status: its month has an amount.
    static async Task<bool> HasLine(AlfredDb db, int year, int month, Guid? cost, CancellationToken ct)
    {
        if (cost == null) return await db.BudgetMonths.AnyAsync(m => m.Year == year && m.Month == month && m.Transfer != null && m.Transfer != 0, ct);
        var ids = await (from c in db.BudgetCosts
                         join s in db.BudgetSections on c.BudgetSectionId equals s.BudgetSectionId
                         where s.Year == year && (c.BudgetCostId == cost && c.ParentCostId == null || c.ParentCostId == cost)
                         select new { c.BudgetCostId, c.ParentCostId }).ToListAsync(ct);
        if (!ids.Any(x => x.BudgetCostId == cost)) return false;
        // A cost with parts holds their sum.
        var counted = ids.Count == 1 ? [cost.Value] : ids.Where(x => x.ParentCostId != null).Select(x => x.BudgetCostId).ToList();
        return await db.BudgetAmounts.Where(a => counted.Contains(a.BudgetCostId) && a.Month == month).SumAsync(a => (decimal?)a.Amount, ct) is { } sum && sum != 0;
    }

    static readonly BudgetResult Used = BudgetResult.Refused("Posteringen er allerede brugt på en anden linje.", 409);

    public Task<BudgetResult> Link(LinkInput input, CancellationToken ct) => InTransaction(async db =>
    {
        var account = await Account(db, ct);
        if (input.Month is < 1 or > 12 || !await db.Postings.AnyAsync(p => p.PostingId == input.Posting && p.AccountId == account, ct)
            || !await HasLine(db, input.Year, input.Month, input.Cost, ct)) return BudgetResult.Refused();
        var link = await db.BudgetLinks.FindAsync([input.Posting], ct);
        if (link != null)
        {
            if (link.Year == input.Year && link.Month == input.Month && link.BudgetCostId == input.Cost) return new();
            if (await HasLine(db, link.Year, link.Month, link.BudgetCostId, ct)) return Used;
            db.BudgetLinks.Remove(link);
            await db.SaveChangesAsync(ct);
        }
        db.BudgetLinks.Add(new() { PostingId = input.Posting, Year = input.Year, Month = input.Month, BudgetCostId = input.Cost });
        await db.SaveChangesAsync(ct);
        return new();
    }, Used, ct);

    public Task<BudgetResult> Unlink(long posting, CancellationToken ct) => InTransaction(async db =>
    {
        await db.BudgetLinks.Where(l => l.PostingId == posting).ExecuteDeleteAsync(ct);
        return new();
    }, ct);

    public Task<BudgetResult> Choose(long account, CancellationToken ct) => InTransaction(async db =>
    {
        if (!await db.Accounts.AnyAsync(a => a.AccountId == account, ct)) return BudgetResult.Refused("Kontoen findes ikke.");
        var setting = await db.BudgetSettings.FirstOrDefaultAsync(ct) ?? db.BudgetSettings.Add(new()).Entity;
        setting.AccountId = account;
        await db.SaveChangesAsync(ct);
        return new();
    }, ct);
}
