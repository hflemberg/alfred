using Microsoft.EntityFrameworkCore;

// Budget rules against SQL Server LocalDB. Synthetic data only.
// --browser serves Økonomi over made-up accounts and postings for design/tests/budget.live.js.
static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
{ if (!result) throw new Exception("Budget check failed: " + check); }

var browser = args.Contains("--browser");
var name = browser ? "AlfredBudgetBrowser" : "AlfredBudget_" + Guid.NewGuid().ToString("N");
var connection = $@"Server=(localdb)\MSSQLLocalDB;Database={name};Integrated Security=true";
Shell.Clock = new FixedClock();

if (browser)
{
    await BrowserHost.Run(connection, [.. args.Where(a => a != "--browser")]);
    return;
}

var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Alfred:Database"] = connection }).Build();
var services = new ServiceCollection();
services.AddLogging();
services.AddAlfredData(settings, cloud: false);
await using var provider = services.BuildServiceProvider();
var factory = provider.GetRequiredService<IDbContextFactory<AlfredDb>>();
AlfredDb Db() => factory.CreateDbContext();
var store = new BudgetStore(factory);
Task<BudgetView> View() => store.View(default);
async Task<int> Saved(int year, YearInput input)
{
    var result = await store.Save(year, input, default);
    Require(result.Error == null);
    return result.Revision;
}

try
{
    await using (var db = Db()) await db.Database.MigrateAsync();

    // Nothing is made up.
    var view = await View();
    Require(view.Years.Count == 0 && view.Links.Count == 0 && view.Account == null && view.Today == "2026-05-15");

    var (budget, salary, postings) = await Synthetic.Seed(factory);
    view = await View();
    Require(view.Account == budget && view.Accounts.Count == 2 && view.Postings.All(p => p.Account == budget) && view.Postings.Count == 4);

    Guid home = Guid.NewGuid(), loan = Guid.NewGuid(), repay = Guid.NewGuid(), interest = Guid.NewGuid(), net = Guid.NewGuid();
    var input = new YearInput(0, 1000m, new() { [5] = 500m }, new() { [1] = -20m },
        [new(home, "Bolig")],
        [new(loan, home, null, "Lån", []), new(repay, home, loan, "Afdrag", new() { [5] = -100m }),
         new(interest, home, loan, "Renter", new() { [5] = -50m }), new(net, home, null, "Internet", new() { [5] = -299m, [6] = 0m })]);
    var revision = await Saved(2026, input);
    var year = (await View()).Years.Single();
    Require(revision == 1 && year is { Year: 2026, Revision: 1, Opening: 1000m });
    Require(year.Transfer[5] == 500m && year.Known[1] == -20m && year.Sections.Single().Name == "Bolig");
    Require(year.Costs.Count == 4 && year.Costs.Single(c => c.Id == repay).Parent == loan);
    // A typed 0 is kept; a month without one has nothing.
    Require(year.Costs.Single(c => c.Id == net).Amounts is { Count: 2 } amounts && amounts[6] == 0m);

    // A page that is behind is refused and changes nothing.
    Require((await store.Save(2026, input, default)).Status == 409);
    Require((await View()).Years.Single().Revision == 1);
    // Impossible input changes nothing.
    foreach (var wrong in new[]
    {
        input with { Revision = 1, Sections = [new(home, " ")] },
        input with { Revision = 1, Transfer = new() { [13] = 1m } },
        input with { Revision = 1, Transfer = new() { [1] = 1.001m } },
        input with { Revision = 1, Costs = [new(net, Guid.NewGuid(), null, "Uden sektion", [])] },
        input with { Revision = 1, Costs = [new(net, home, net, "Under sig selv", [])] }
    }) Require((await store.Save(2026, wrong, default)).Status == 400);
    Require((await store.Save(1999, input with { Revision = 0 }, default)).Status == 400);
    // Another year cannot take over this year's rows.
    Require((await store.Save(2027, input with { Revision = 0 }, default)).Status == 400);

    // Every year has its own rows.
    Guid other = Guid.NewGuid(), copy = Guid.NewGuid();
    await Saved(2027, new(0, null, [], [], [new(other, "Bolig")], [new(copy, other, null, "Internet", new() { [5] = -300m })]));
    await Saved(2026, input with { Revision = 1, Sections = [new(home, "Hjem")] });
    view = await View();
    Require(view.Years[0].Sections.Single().Name == "Hjem" && view.Years[1].Sections.Single().Name == "Bolig");
    Require(view.Years[0].Costs.Count == 4 && view.Years[1].Costs.Single().Amounts![5] == -300m);

    // Links: a posting stands on one line, a line takes several.
    var (rent, fiber, pay, elsewhere) = (postings[0], postings[1], postings[2], postings[4]);
    Require((await store.Link(new(rent, 2026, 5, loan), default)).Error == null);
    Require((await store.Link(new(rent, 2026, 5, loan), default)).Error == null);
    Require((await store.Link(new(fiber, 2026, 5, loan), default)).Error == null);
    Require((await store.Link(new(pay, 2026, 5, null), default)).Error == null);
    Require((await store.Link(new(rent, 2026, 5, net), default)).Status == 409);
    Require((await store.Link(new(rent, 2027, 5, copy), default)).Status == 409);
    // Only the budget account's postings, and only lines that are there: a part is no line of its own.
    Require((await store.Link(new(elsewhere, 2026, 5, net), default)).Status == 400);
    Require((await store.Link(new(postings[3], 2026, 5, repay), default)).Status == 400);
    Require((await store.Link(new(postings[3], 2026, 7, net), default)).Status == 400);
    Require((await store.Link(new(postings[3], 2026, 6, net), default)).Status == 400);
    Require((await View()).Links.Count == 3);
    await store.Unlink(fiber, default);
    Require((await View()).Links.Count == 2);

    // A line that loses its amount lets its posting be used elsewhere.
    var now = (await View()).Years[0];
    await Saved(2026, new(now.Revision, now.Opening, [], now.Known, now.Sections, now.Costs));
    Require((await store.Link(new(pay, 2026, 5, net), default)).Error == null);
    Require((await View()).Links.Single(l => l.Posting == pay).Cost == net);

    // Removing a cost removes its links, with its parts.
    now = (await View()).Years[0];
    await Saved(2026, new(now.Revision, now.Opening, now.Transfer, now.Known, now.Sections, [.. now.Costs.Where(c => c.Id == net)]));
    view = await View();
    Require(view.Years[0].Costs.Single().Id == net && view.Links.Single().Posting == pay);

    // The chosen account is kept, and a link made before still shows its posting.
    Require((await store.Choose(999, default)).Status == 400);
    Require((await store.Choose(salary, default)).Error == null);
    view = await View();
    Require(view.Account == salary && view.Postings.Any(p => p.Id == elsewhere) && view.Postings.Any(p => p.Id == pay));

    // Deleting a year takes its rows and links, and leaves the others and the postings.
    Require((await store.Remove(2026, default)).Error == null);
    Require((await store.Remove(2026, default)).Status == 404);
    view = await View();
    Require(view.Years.Single().Year == 2027 && view.Links.Count == 0);
    await using (var db = Db())
        Require(await db.BudgetSections.CountAsync() == 1 && await db.BudgetCosts.CountAsync() == 1
            && await db.BudgetAmounts.CountAsync() == 1 && await db.Postings.CountAsync() == 5);

    // Status actions: links stay at 0, suppression, locks, and a save that carries link changes.
    Guid flat = Guid.NewGuid(), car = Guid.NewGuid();
    await Saved(2028, new(0, null, new() { [5] = 500m }, [], [new(flat, "Bolig")], [new(car, flat, null, "Bil", new() { [5] = -10m, [6] = -10m })]));
    Require((await store.Choose(budget, default)).Error == null);
    Require((await store.Suppress(fiber, true, default)).Error == null);
    Require((await store.Suppress(fiber, true, default)).Error == null);
    Require((await View()).Suppressed.SequenceEqual([fiber]));
    Require((await store.Suppress(elsewhere, true, default)).Status == 400);
    // A link ends the suppression.
    Require((await store.Link(new(fiber, 2028, 5, car), default)).Error == null);
    Require((await View()).Suppressed.Count == 0);
    // A line set to 0 keeps its posting.
    var at = (await View()).Years.Single(y => y.Year == 2028);
    await Saved(2028, new(at.Revision, null, at.Transfer, [], at.Sections, [at.Costs.Single() with { Amounts = new() { [5] = 0m, [6] = -10m } }]));
    Require((await store.Link(new(fiber, 2028, 6, car), default)).Status == 409);
    // One save carries the year and its link changes, so they happen together.
    at = (await View()).Years.Single(y => y.Year == 2028);
    var same = new YearInput(at.Revision, null, at.Transfer, [], at.Sections, at.Costs);
    Require((await store.Save(2028, same with { Link = [new(fiber, 2028, 5, car)] }, default)).Error == null);
    Require((await store.Save(2028, same with { Revision = at.Revision + 1, Link = [new(rent, 2028, 6, car)], Unlink = [new(5, car)] }, default)).Error == null);
    Require((await View()).Links.Single(l => l.Year == 2028).Posting == rent);
    // A read workbook replaces the year and its links.
    at = (await View()).Years.Single(y => y.Year == 2028);
    Require((await store.Save(2028, new(at.Revision, null, at.Transfer, [], at.Sections, at.Costs, Replaced: true), default)).Error == null);
    Require((await View()).Links.All(l => l.Year != 2028));
    Require((await store.Lock(2028, 5, true, default)).Error == null);
    Require((await store.Lock(2028, 5, true, default)).Error == null);
    Require((await store.Lock(2029, 5, true, default)).Status == 400 && (await store.Lock(2028, 13, true, default)).Status == 400);
    Require((await View()).Locks.Single() is { Year: 2028, Month: 5 });
    Require((await store.Remove(2028, default)).Status == 409);
    Require((await store.Lock(2028, 5, false, default)).Error == null);
    Require((await store.Remove(2028, default)).Error == null);
    await using (var db = Db()) Require(await db.BudgetLocks.CountAsync() == 0);

    WorkbookChecks.Run();
    Console.WriteLine("Budget checks passed.");
}
finally
{
    await using var db = Db();
    await db.Database.EnsureDeletedAsync();
}
