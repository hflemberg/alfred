using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;

static class AnalysisChecks
{
    static void Require(bool result, [CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Analysis check failed: " + check); }

    public static async Task Run(IDbContextFactory<AlfredDb> factory, ReceiptPipeline pipeline)
    {
        // Merchant names without card words and shop numbers.
        Require(Merchants.Name("DK           FOETEX TESTBY 123") == "FOETEX TESTBY");
        Require(Merchants.Name("Debitcard DK Mob.Pay*REMA1000") == "REMA1000");
        Require(Merchants.Name("MobilePay: Person A") == "Person A");
        Require(Merchants.Name("BS TOTALKREDIT A/S") == "TOTALKREDIT A/S");
        Require(Merchants.Name("12345") == "12345");

        Task<AnalysisView> View() => Analysis.View(factory, pipeline, default);
        AnalysisExpense One(AnalysisView view, string name, int day) =>
            view.Expenses.Single(e => e.Name.StartsWith(name) && e.Date.EndsWith($"-12-{day:00}"));
        string? Category(AnalysisView view, long? id) => view.Groups.SelectMany(g => g.Categories).SingleOrDefault(c => c.Id == id)?.Name;

        var view = await View();
        // Copenhagen is past midnight.
        Require(view.Today == "2026-12-16");
        Require(view.Groups.Count == 8 && view.Groups.All(g => g.Categories.Count > 0));
        // Only an account with exactly the mockup's name is named.
        Require(view.Groups.Single(g => g.Name == "Mad & husholdning").Account == "Mad & husholdning");
        Require(view.Groups.Single(g => g.Name == "Bolig & faste udgifter").Account == "Budget");
        Require(view.Groups.Single(g => g.Name == "Bil & transport").Account == null);

        // Transfers, savings pairs and income are left out. Refunds are netted.
        Require(!view.Expenses.Any(e => e.Name is "Til Budget" or "Flytning 1" or "Flytning 2" or "Lønoverførsel" or "Ukendt indbetaling"));
        Require(view.Expenses.Count == 11);
        Require(view.Expenses.Single(e => e.Parts.Any(p => p.Amount == -50)).Name == "MAGASIN TESTBY");
        Require(Category(view, One(view, "TOTALKREDIT", 1).Parts[0].Category) == "Realkredit & lån");
        Require(Category(view, One(view, "MCD", 9).Parts[0].Category) == "Café & restaurant");
        Require(One(view, "Person A", 8).Parts[0].Category == null);
        Require(One(view, "FOETEX", 10).Mixed && !One(view, "MCD", 9).Mixed);

        // A matched receipt whose lines add up is split on its lines.
        var split = One(view, "NETTO", 15);
        Require(split.Parts.Count == 2 && split.Parts.Sum(p => p.Amount) == 100 && split.Parts.All(p => p.Line != null));
        Require(split.Parts.All(p => Category(view, p.Category) == "Madvarer"));

        long Id(string name) => view.Groups.SelectMany(g => g.Categories).Single(c => c.Name == name).Id;
        async Task<Posting> Stored(long id)
        {
            await using var db = await factory.CreateDbContextAsync();
            return await db.Postings.AsNoTracking().SingleAsync(p => p.PostingId == id);
        }

        // One expense: a manual choice that rules never overwrite, also when it is none.
        var mcd = One(view, "MCD", 9);
        Require(await Analysis.Change(factory, pipeline, new(mcd.Id, null, Id("Andet"), false), default));
        var netto = view.Expenses.Single(e => e.Date == "2026-11-12");
        Require(await Analysis.Change(factory, pipeline, new(netto.Id, null, null, false), default));
        await using (var db = await factory.CreateDbContextAsync()) await Categorizer.Apply(db, default);
        Require((await Stored(mcd.Id)) is { ManualCategory: true, CategoryRuleId: null } a && a.CategoryId == Id("Andet"));
        Require((await Stored(netto.Id)) is { ManualCategory: true, CategoryId: null });

        // One receipt line. It stays when the receipt is read into new lines.
        Require(await Analysis.Change(factory, pipeline, new(split.Id, split.Parts[1].Line, Id("Rengøringsartikler"), false), default));
        await using (var db = await factory.CreateDbContextAsync())
        {
            var old = await db.ReceiptExtractions.AsNoTracking().SingleAsync();
            var version = new ReceiptExtraction { ReceiptId = old.ReceiptId, GroupingRevision = 2, MergeVersion = "owner-1", ReviewState = "Confirmed",
                MergedJson = "{}", Total = old.Total, Currency = old.Currency, PurchaseDate = old.PurchaseDate, Merchant = old.Merchant };
            db.Add(version);
            await db.SaveChangesAsync();
            db.AddRange(new ReceiptLine { ExtractionId = version.ExtractionId, Position = 1, OriginalText = "Rugbrød", Amount = 70 },
                new ReceiptLine { ExtractionId = version.ExtractionId, Position = 2, OriginalText = "Opvaskemiddel", Amount = 30 });
            await db.SaveChangesAsync();
        }
        var reread = One(await View(), "NETTO", 15);
        Require(Category(view, reread.Parts.Single(p => p.Item == "Opvaskemiddel").Category) == "Rengøringsartikler");
        Require(Category(view, reread.Parts.Single(p => p.Item == "Rugbrød").Category) == "Madvarer");

        // A rule for the merchant replaces earlier single choices and takes new postings.
        var people = view.Expenses.Where(e => e.Name == "Person A").ToList();
        Require(await Analysis.Change(factory, pipeline, new(people[0].Id, null, Id("Andet"), false), default));
        Require(await Analysis.Change(factory, pipeline, new(people[1].Id, null, Id("Børn, legetøj & gaver"), true), default));
        Require((await View()).Expenses.Where(e => e.Name == "Person A").All(e => e.Parts[0].Category == Id("Børn, legetøj & gaver")));
        var rule = (await View()).Rules.Single();
        Require(rule.Merchant == "Person A");
        await using (var db = await factory.CreateDbContextAsync())
        {
            var account = await db.Accounts.FirstAsync();
            db.Add(new Posting { AccountId = account.AccountId, ExternalPostingId = "new", BookingDate = new(2026, 12, 16), Amount = -5, Description = "MOBILEPAY: PERSON A" });
            await db.SaveChangesAsync();
            await Categorizer.Apply(db, default);
            Require((await db.Postings.AsNoTracking().SingleAsync(p => p.ExternalPostingId == "new")) is { ManualCategory: false } p
                && p.CategoryId == Id("Børn, legetøj & gaver") && p.CategoryRuleId == rule.Id);
        }
        Require(await Analysis.RemoveRule(factory, rule.Id, default));
        view = await View();
        Require(view.Rules.Count == 0 && view.Expenses.Where(e => e.Name.Equals("person a", StringComparison.OrdinalIgnoreCase)).All(e => e.Parts[0].Category == null));

        // Given back to the rules, a choice is theirs again.
        Require(await Analysis.Automatic(factory, mcd.Id, default));
        Require((await Stored(mcd.Id)) is { ManualCategory: false, CategoryRuleId: not null } back && back.CategoryId == Id("Café & restaurant"));
        Require(!await Analysis.Automatic(factory, 999999, default));

        // Money in whose category is removed is no longer a refund.
        var refund = view.Expenses.First(e => e.Parts.Count == 1 && e.Parts[0].Amount < 0);
        Require(await Analysis.Change(factory, pipeline, new(refund.Id, null, null, false), default));
        Require((await View()).Expenses.All(e => e.Id != refund.Id));

        // Unknown postings, categories and lines change nothing.
        Require(!await Analysis.Change(factory, pipeline, new(999999, null, null, false), default));
        Require(!await Analysis.Change(factory, pipeline, new(mcd.Id, null, 1, false), default));
        Require(!await Analysis.Change(factory, pipeline, new(mcd.Id, null, SpendingCategories.Income, false), default));
        Require(!await Analysis.Change(factory, pipeline, new(mcd.Id, 999999, Id("Andet"), false), default));
        Require(!await Analysis.RemoveRule(factory, 999999, default));
    }
}
