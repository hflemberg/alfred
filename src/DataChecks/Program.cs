using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;

// Persistence and synchronization checks against SQL Server LocalDB with synthetic data only.
static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
{ if (!result) throw new Exception("Data check failed: " + check); }
static async Task Rejected(Func<Task> action)
{
    try { await action(); } catch (DbUpdateException) { return; }
    throw new Exception("Constraint was not enforced");
}

var name = "AlfredChecks_" + Guid.NewGuid().ToString("N");
var connectionString = $@"Server=(localdb)\MSSQLLocalDB;Database={name};Integrated Security=true";
using var key = RSA.Create(2048);
var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> {
    ["Alfred:Database"] = connectionString, ["Bank:ApplicationId"] = Guid.NewGuid().ToString(),
    ["Bank:PrivateKey"] = key.ExportPkcs8PrivateKeyPem(), ["Bank:RedirectUri"] = "https://localhost/live/bank/callback", ["Bank:CallbackWaitSeconds"] = "1" }).Build();
var clock = new Clock();
var bank = new Fake(clock);

// A new provider instance per call stands in for a restart or redeployment.
ServiceProvider Host()
{
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddAlfredData(settings, cloud: false);
    services.AddSingleton<TimeProvider>(clock);
    services.AddSingleton(_ => new EnableBanking(settings, bank));
    services.AddSingleton<BankStore>();
    return services.BuildServiceProvider();
}
var host = Host();
var factory = host.GetRequiredService<IDbContextFactory<AlfredDb>>();
AlfredDb Db() => factory.CreateDbContext();
// The bank routes over real HTTP with the application's log filter.
async Task RouteChecks()
{
    var logs = new Logs();
    var builder = WebApplication.CreateBuilder();
    builder.Logging.ClearProviders();
    builder.Logging.AddProvider(logs);
    builder.Logging.AddFilter(AlfredLogging.Allows);
    builder.Services.AddAlfredData(settings, cloud: false);
    builder.Services.AddSingleton(_ => new EnableBanking(settings, bank));
    builder.Services.AddSingleton<BankStore>();
    foreach (var setting in settings.AsEnumerable()) builder.Configuration[setting.Key] = setting.Value;
    await using var app = builder.Build();
    app.MapBankRoutes(bank);
    app.Urls.Add("http://127.0.0.1:0");
    await app.StartAsync();
    using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.First()) };

    async Task<string> Begin()
    {
        var response = await client.PostAsync("/konti/connect", new FormUrlEncodedContent([new("bank", "Testbank")]));
        Require(response.StatusCode == HttpStatusCode.Redirect);
        return bank.State!;
    }
    async Task<string> Before()
    {
        await using var db = Db();
        return (await db.SourceConnections.SingleAsync()).ProtectedSession!;
    }
    var stored = await Before();
    bank.Requests.Clear();

    // A callback with the wrong state is refused without creating a session.
    var state = await Begin();
    var wrong = await client.GetAsync("/live/bank/callback?code=synthetic-code&state=wrong");
    Require(wrong.StatusCode == HttpStatusCode.BadRequest && !bank.Requests.Contains("/sessions"));

    // Cancelled consent returns a retry page, stores nothing and uses up the state.
    var cancelled = await client.GetAsync("/live/bank/callback?error=access_denied&state=" + state);
    Require(cancelled.StatusCode == HttpStatusCode.BadRequest);
    Require((await cancelled.Content.ReadAsStringAsync()).Contains("annulleret"));
    var replay = await client.GetAsync("/live/bank/callback?code=synthetic-code&state=" + state);
    Require(replay.StatusCode == HttpStatusCode.BadRequest && !bank.Requests.Contains("/sessions"));
    Require(await Before() == stored);

    // A failed exchange is logged with type, status and error code only.
    bank.SessionsFail = "ASPSP_ERROR";
    state = await Begin();
    var failed = await client.GetAsync("/live/bank/callback?code=synthetic-code&state=" + state);
    Require(failed.StatusCode == HttpStatusCode.BadGateway);
    var log = string.Join("\n", logs.Lines);
    Require(log.Contains("BankApiException") && log.Contains("400") && log.Contains("ASPSP_ERROR"));
    foreach (var secret in new[] { "synthetic-code", state, "secret", "synthetic-detail", "/live/bank" })
        Require(!log.Contains(secret), "Log leaked " + secret);
    bank.SessionsFail = null;

    // A long first import outlives the callback: the browser returns while the import goes on.
    var release = new TaskCompletionSource();
    bank.BeforeTransactions = () => release.Task;
    state = await Begin();
    var callback = client.GetAsync("/live/bank/callback?code=synthetic-code&state=" + state);
    try
    {
        Require(await Task.WhenAny(callback, Task.Delay(TimeSpan.FromSeconds(10))) == callback, "callback returns during a long import");
        Require((await callback).StatusCode == HttpStatusCode.Redirect);
        Require((await client.GetStringAsync("/konti")).Contains("Posteringer hentes"));
    }
    finally { release.SetResult(); }
    for (var wait = 0; wait < 100; wait++)
    {
        await using var db = Db();
        if ((await db.SourceConnections.SingleAsync()).LeaseId == null) break;
        await Task.Delay(100);
    }
    bank.BeforeTransactions = null;
    Require(!(await client.GetStringAsync("/konti")).Contains("Posteringer hentes"));
    await app.StopAsync();
}

try
{
    await DataSetup.Migrate(settings);
    await DataSetup.Migrate(settings);
    await using (var db = Db())
    {
        Require(!db.Database.HasPendingModelChanges());
        Require(await db.AccountGroups.CountAsync() == 1);
        db.AppUsers.Add(new AppUser { Role = "Owner" });
        await db.SaveChangesAsync();
    }
    await using (var db = Db()) { db.AppUsers.Add(new AppUser { Role = "Owner" }); await Rejected(() => db.SaveChangesAsync()); }
    await using (var db = Db()) { db.ReceiptSettings.Add(new ReceiptSetting { SettingId = 2, ConnectionId = 999 }); await Rejected(() => db.SaveChangesAsync()); }

    var store = host.GetRequiredService<BankStore>();
    JsonNode Consent() => bank.Session();
    var id = await store.SaveConsent("Testbank", Consent(), DateTime.UtcNow.AddDays(90), default);
    Require(await store.Sync(id, default));
    long accountId;
    List<long> postings;
    await using (var db = Db())
    {
        var connection = await db.SourceConnections.SingleAsync();
        Require(connection.Status == BankStore.Connected && connection.LastSuccessUtc != null && connection.LeaseId == null);
        Require(connection.NextDueUtc > DateTime.UtcNow.AddHours(23.9) && connection.NextDueUtc <= DateTime.UtcNow.AddHours(24.01));
        Require(!connection.ProtectedSession!.Contains("secret"));
        var account = await db.Accounts.SingleAsync();
        accountId = account.AccountId;
        Require(account is { Balance: 1000.20m, Currency: "DKK", BalanceType: "CLBD", Name: "Lønkonto ··0001" });
        // The whole account number is kept: a Danish IBAN as registration and account number.
        Require(account.Number == "0000 0000000001");
        // Two identical purchases without references stay distinct; the pending item is not imported.
        var rows = await db.Postings.OrderBy(p => p.PostingId).ToListAsync();
        Require(rows.Count == 4 && rows.Count(p => p.Description == "Kaffe") == 2);
        Require(rows.Any(p => p.Amount == -12.34m) && rows.Any(p => p.Amount == 500m && p.Description == "Arbejdsgiver"));
        postings = rows.Select(p => p.PostingId).ToList();
        var category = db.Categories.Add(new Category { Name = "Dagligvarer" }).Entity;
        await db.SaveChangesAsync();
        rows[0].CategoryId = category.CategoryId;
        rows[0].ManualCategory = true;
        // The owner's comment and link are not the bank's, so reading again leaves them.
        rows[0].Comment = "Syntetisk note";
        (rows[0].LinkedPostingId, rows[1].LinkedPostingId) = (rows[1].PostingId, rows[0].PostingId);
        // Nor is a budget link.
        db.Add(new BudgetYear { Year = 2026 });
        db.Add(new BudgetLink { PostingId = rows[2].PostingId, Year = 2026, Month = 1 });
        await db.SaveChangesAsync();
    }
    Require(bank.Requests.Any(r => r.Contains("strategy=longest")) && bank.Requests.Any(r => r.Contains("continuation_key=next")));

    // An account saved before the number was kept asks for its details once. A refusal leaves the run as it was.
    async Task<string?> Number() { await using var db = Db(); return (await db.Accounts.AsNoTracking().SingleAsync()).Number; }
    async Task<bool> Synced()
    {
        await using (var db = Db()) await db.SourceConnections.ExecuteUpdateAsync(u => u.SetProperty(c => c.NextDueUtc, DateTime.UtcNow.AddMinutes(-1)));
        return await store.Sync(id, default);
    }
    async Task Forget() { await using var db = Db(); await db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.Number, (string?)null)); }
    await Forget();
    bank.Details = false;
    Require(await Synced() && (await store.Connections(default)).Single().Status == BankStore.Connected && await Number() == null);
    bank.Details = true;
    Require(await Synced() && await Number() == "1111 2222222222");
    bank.Requests.Clear();
    Require(await Synced() && !bank.Requests.Any(r => r.EndsWith("/details")));
    // The bank's own number is used when the IBAN is not Danish, and the IBAN when there is nothing else.
    string? Read(string json) => BankStore.AccountNumber(JsonNode.Parse(json)!);
    Require(Read("""{"account_id":{"iban":"DK00 0000 0000 0000 02"}}""") == "0000 0000000002");
    Require(Read("""{"account_id":{"iban":"SE0000000000000000000003"},"all_account_ids":[{"scheme_name":"BBAN","identification":"33334444444444"}]}""") == "3333 4444444444");
    Require(Read("""{"account_id":{"iban":"SE0000000000000000000003"}}""") == "SE0000000000000000000003");
    Require(Read("""{"account_id":{"other":{"scheme_name":"CPAN","identification":"0000"}}}""") == null);

    // Not due yet.
    Require(!await store.Sync(id, default));

    async Task Due(Action<SourceConnection>? change = null)
    {
        await using var db = Db();
        var connection = await db.SourceConnections.SingleAsync();
        connection.NextDueUtc = DateTime.UtcNow.AddMinutes(-1);
        change?.Invoke(connection);
        await db.SaveChangesAsync();
    }

    // Restart: a fresh service provider reads the stored session and replays idempotently.
    await host.DisposeAsync();
    host = Host();
    factory = host.GetRequiredService<IDbContextFactory<AlfredDb>>();
    store = host.GetRequiredService<BankStore>();
    bank.Requests.Clear();
    await Due();
    await store.SyncDue(default);
    Require(!bank.Requests.Any(r => r.Contains("strategy=longest")) && bank.Requests.Any(r => r.Contains("/transactions?date_from=")));
    await using (var db = Db())
    {
        Require(postings.SequenceEqual(await db.Postings.OrderBy(p => p.PostingId).Select(p => p.PostingId).ToListAsync()));
        Require((await db.Postings.OrderBy(p => p.PostingId).FirstAsync()) is { ManualCategory: true, CategoryId: not null });
        var pair = await db.Postings.OrderBy(p => p.PostingId).Take(2).ToListAsync();
        Require(pair[0].Comment == "Syntetisk note" && pair[0].LinkedPostingId == pair[1].PostingId && pair[1].LinkedPostingId == pair[0].PostingId);
        Require((await db.Set<BudgetLink>().SingleAsync()).PostingId == postings[2]);
        // Later checks look for one text in the page, and a link names the other posting.
        foreach (var posting in pair) posting.LinkedPostingId = null;
        await db.SaveChangesAsync();
    }

    // A live lease blocks a second worker; an expired one is reclaimed.
    await Due(c => { c.LeaseId = Guid.NewGuid(); c.LeaseUntilUtc = DateTime.UtcNow.AddMinutes(5); });
    Require(!await store.Sync(id, default));
    await Due(c => c.LeaseUntilUtc = DateTime.UtcNow.AddMinutes(-1));
    Require(await store.Sync(id, default));

    // A worker whose lease was taken over writes nothing.
    await Due();
    bank.Booked = "Ny post";
    bank.BeforeTransactions = async () => {
        await using var db = Db();
        await db.SourceConnections.ExecuteUpdateAsync(u => u.SetProperty(c => c.LeaseId, Guid.NewGuid()));
    };
    Require(!await store.Sync(id, default));
    bank.BeforeTransactions = null;
    await using (var db = Db()) Require(await db.Postings.CountAsync() == 4);
    bank.Booked = null;
    await Due(c => c.LeaseUntilUtc = null);

    // Provider failure keeps data and retries later.
    bank.Fail = "ASPSP_ERROR";
    Require(await store.Sync(id, default));
    await using (var db = Db())
    {
        var connection = await db.SourceConnections.SingleAsync();
        Require(connection.Status == BankStore.Failed && connection.NextDueUtc > DateTime.UtcNow.AddHours(5));
        Require(await db.Postings.CountAsync() == 4);
    }
    bank.Fail = null;

    // Expiry reported by the provider pauses the schedule.
    await Due();
    bank.Status = "EXPIRED";
    Require(await store.Sync(id, default));
    var paused = (await store.Connections(default)).Single();
    Require(BankStore.NeedsRenewal(paused, DateTime.UtcNow) && paused.NextDueUtc == null);
    Require((await SavedBankPages.HomeNotice(store, default)).Contains("Forny samtykke"));
    bank.Requests.Clear();
    await store.SyncDue(default);
    Require(bank.Requests.Count == 0);

    // The same applies when the stored expiry passes, and when an account call reports it.
    bank.Status = "AUTHORIZED";
    await store.SaveConsent("Testbank", Consent(), DateTime.UtcNow.AddDays(90), default);
    bank.Fail = "EXPIRED_SESSION";
    Require(await store.Sync(id, default) && (await store.Connections(default)).Single().Status == BankStore.RenewalRequired);
    bank.Fail = null;

    // Renewal with new provider account IDs keeps internal IDs and adds nothing twice.
    bank.Generation++;
    Require(await store.SaveConsent("Testbank", Consent(), DateTime.UtcNow.AddDays(5), default) == id);
    Require(await store.Sync(id, default));
    await using (var db = Db())
    {
        Require((await db.Accounts.SingleAsync()).AccountId == accountId && await db.Postings.CountAsync() == 4);
        Require(await db.SourceConnections.CountAsync() == 1);
    }
    Require(BankStore.ExpiresSoon((await store.Connections(default)).Single(), DateTime.UtcNow));

    async Task<string> AccountPage(params (string Key, string Value)[] query) => (await SavedBankPages.Postings(factory, accountId,
        new QueryCollection(query.ToDictionary(q => q.Key, q => new Microsoft.Extensions.Primitives.StringValues(q.Value))), default,
        new ReceiptPipeline(factory, new ReceiptDrive(new HttpClient(), "", _ => throw new InvalidOperationException()),
            new ReceiptOptions(), Microsoft.Extensions.Logging.Abstractions.NullLogger<ReceiptPipeline>.Instance))).Html;
    async Task Consented()
    {
        bank.Requests.Clear();
        await store.SaveConsent("Testbank", Consent(), DateTime.UtcNow.AddDays(90), default);
    }
    async Task Run(string expected = BankStore.Connected)
    {
        Require(await store.Sync(id, default));
        Require((await store.Connections(default)).Single().Status == expected, expected);
    }
    async Task Renew() { await Consented(); await Run(); }
    bool AskedLongest() => bank.Requests.Any(r => r.Contains("strategy=longest"));
    async Task<Account> Stored() { await using var db = Db(); return await db.Accounts.AsNoTracking().SingleAsync(); }
    async Task<bool> HasOld() { await using var db = Db(); return await db.Postings.AnyAsync(p => p.Description == "Gammel post"); }
    const string Incomplete = "Historikken kan være ufuldstændig";

    // The first import fails and succeeds hours later: the bank now returns 90 days, so history is flagged as short.
    bank.Older = true;
    await using (var db = Db()) await db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.SyncedUtc, (DateTime?)null));
    await Consented();
    bank.Fail = "ASPSP_ERROR";
    await Run(BankStore.Failed);
    bank.Fail = null;
    clock.Advance(TimeSpan.FromHours(6));
    await Due();
    bank.Requests.Clear();
    await Run();
    Require(AskedLongest() && !await HasOld());
    Require((await Stored()).HistoryShort && (await AccountPage()).Contains(Incomplete));

    // The next consent asks for the long period again, and a prompt import reads all of it.
    await Renew();
    Require(AskedLongest() && await HasOld());
    Require(!(await Stored()).HistoryShort && !(await AccountPage()).Contains(Incomplete));
    // Daily runs after that stay incremental.
    await Due();
    bank.Requests.Clear();
    await Run();
    Require(!AskedLongest());

    // Every new consent asks again, also for complete accounts. A late run that overlaps saved history leaves no hole.
    await Consented();
    clock.Advance(TimeSpan.FromHours(2));
    await Run();
    Require(AskedLongest() && !(await Stored()).HistoryShort);

    // A gap longer than the bank allows falls back to 89 days instead of failing on every run.
    clock.Advance(TimeSpan.FromDays(100));
    await Due();
    bank.Requests.Clear();
    await Run();
    Require(!AskedLongest() && bank.Requests.Any(r => r.Contains($"date_from={clock.Now.AddDays(-89):yyyy-MM-dd}")));
    Require((await Stored()) is { HistoryShort: true } stored && stored.SyncedUtc > clock.Now.AddMinutes(-5));

    // The same hole after a new consent whose import runs late.
    await Renew();
    Require(!(await Stored()).HistoryShort);
    clock.Advance(TimeSpan.FromDays(100));
    await Consented();
    clock.Advance(TimeSpan.FromHours(2));
    await Run();
    Require(AskedLongest() && (await Stored()).HistoryShort);
    await Renew();
    bank.Older = false;

    // An import where no row can be read does not count as synchronized.
    bank.OnlyBadRows = true;
    var before = await Stored();
    var succeeded = (await store.Connections(default)).Single().LastSuccessUtc;
    await Due();
    await Run(BankStore.Failed);
    Require((await Stored()).SyncedUtc == before.SyncedUtc && (await Stored()).SkippedRows > 0);
    Require((await store.Connections(default)).Single().LastSuccessUtc == succeeded);
    await Consented();
    await Run(BankStore.Failed);
    bank.OnlyBadRows = false;
    await Due();
    bank.Requests.Clear();
    await Run();
    Require(AskedLongest() && (await Stored()).SyncedUtc > before.SyncedUtc && (await Stored()).SkippedRows == 0);

    // References differing only in letter case or trailing space are separate postings and replay cleanly.
    bank.CaseReferences = true;
    async Task<int> Cased() { await using var db = Db(); return await db.Postings.CountAsync(p => p.Description == "Sag"); }
    for (var run = 0; run < 2; run++)
    {
        await Due();
        await Run();
        Require(await Cased() == 3);
    }
    bank.CaseReferences = false;
    int saved;
    await using (var db = Db())
    {
        await db.Postings.Where(p => p.Description == "Sag" || p.Description == "Gammel post").ExecuteDeleteAsync();
        saved = await db.Postings.CountAsync();
    }
    Require(saved == 4);

    // Unreadable and other-currency rows are skipped and counted; the balance and other postings are saved.
    await using (var db = Db()) await db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.Balance, (decimal?)null));
    bank.BadRows = true;
    bank.Booked = "God post";
    await Due();
    Require(await store.Sync(id, default) && (await store.Connections(default)).Single().Status == BankStore.Connected);
    await using (var db = Db())
    {
        Require((await db.Accounts.SingleAsync()).Balance == 1000.20m);
        Require(await db.Postings.CountAsync() == 5 && await db.Postings.AnyAsync(p => p.Description == "God post"));
    }
    var partial = await AccountPage();
    Require(partial.Contains("Mindst 3 posteringer kunne ikke læses") && !partial.Contains("Udenlandsk"));
    // A later replay of a shorter window does not forget them. A new consent reads everything again.
    bank.BadRows = false;
    await Due();
    Require(await store.Sync(id, default) && (await AccountPage()).Contains("Mindst 3 posteringer"));
    await Renew();
    Require(AskedLongest() && !(await AccountPage()).Contains("kunne ikke læses"));
    bank.Booked = null;

    // Amount filters read a point as a decimal separator only when it cannot mean thousands.
    foreach (var amount in new[] { "12,34", "12.34" })
    {
        var filtered = await AccountPage(("min", amount), ("max", amount));
        Require(filtered.Contains("Testbutik") && !filtered.Contains("Arbejdsgiver"));
    }
    Require((await AccountPage(("max", "1.000"))).Contains("Arbejdsgiver"));
    foreach (var amount in new[] { "1.2345", "12.34,5", "1,000.50" })
    {
        var rejected = await AccountPage(("min", amount));
        Require(rejected.Contains("role=\"alert\">Brug beløb") && !rejected.Contains("Testbutik"));
    }

    // The long fetch names no start date, so the provider goes back as far as the bank holds.
    bool Unbounded() => bank.Requests.Where(r => r.Contains("/transactions")).All(r => r.Contains("strategy=longest") && !r.Contains("date_from"));
    async Task<Dictionary<long,(string?, long?, bool, decimal)>> Snapshot()
    {
        await using var db = Db();
        return await db.Postings.ToDictionaryAsync(p => p.PostingId, p => (p.ExternalPostingId, p.CategoryId, p.ManualCategory, p.Amount));
    }
    bool Kept(Dictionary<long,(string?, long?, bool, decimal)> earlier, Dictionary<long,(string?, long?, bool, decimal)> now) =>
        earlier.All(p => now.TryGetValue(p.Key, out var row) && row.Equals(p.Value));

    // Renewal of an account with saved history reads the long history again. Rows with and without references
    // keep their identity and the owner's categories, and only older rows are added.
    await Renew();
    await using (var db = Db())
    {
        var category = await db.Categories.SingleAsync(c => c.Name == "Dagligvarer");
        foreach (var row in await db.Postings.Where(p => p.Description == "Kaffe").ToListAsync())
        { row.CategoryId = category.CategoryId; row.ManualCategory = true; }
        await db.SaveChangesAsync();
    }
    var earlier = await Snapshot();
    Require(earlier.Values.Count(p => p.Item1!.StartsWith("fp:") && p.Item3) == 2);
    bank.Older = bank.OlderWithoutReference = true;
    clock.Advance(TimeSpan.FromDays(1));
    await Renew();
    Require(AskedLongest() && Unbounded(), "renewal asks for the longest history");
    var renewed = await Snapshot();
    Require(Kept(earlier, renewed) && renewed.Count == earlier.Count + 2);
    await Renew();
    var again = await Snapshot();
    Require(Kept(renewed, again) && again.Count == renewed.Count);
    bank.Older = bank.OlderWithoutReference = false;

    // Years of history arrive in many pages and take longer than one lease. The import keeps its lease and finishes.
    bank.Pages = 600;
    bank.BeforeTransactions = async () =>
    {
        if (bank.Page is not (> 0 and <= 5)) return;
        clock.Advance(TimeSpan.FromMinutes(4));
        await using var db = Db();
        await db.SourceConnections.ExecuteUpdateAsync(u => u.SetProperty(c => c.LeaseUntilUtc, c => c.LeaseUntilUtc!.Value.AddMinutes(-4)));
    };
    await Renew();
    bank.BeforeTransactions = null;
    async Task<int> Paged() { await using var db = Db(); return await db.Postings.CountAsync(p => p.Description == "Arkiv"); }
    Require(await Paged() == 600);

    // A passing error in the middle of the history is retried on the same page.
    bank.Pages = 3;
    bank.FailPage = 2;
    bank.PageError = "ASPSP_ERROR";
    bank.PageFailures = 1;
    await Renew();
    Require(bank.Requests.Count(r => r.EndsWith("continuation_key=p2")) == 2);

    // A rate limit in the middle keeps the pages already read and leaves the long fetch to be repeated.
    bank.Pages = 6;
    bank.FailPage = 5;
    bank.PageError = "ASPSP_RATE_LIMIT_EXCEEDED";
    bank.PageFailures = 1;
    await using (var db = Db()) await db.Postings.Where(p => p.Description == "Arkiv").ExecuteDeleteAsync();
    var synced = (await Stored()).SyncedUtc;
    await Consented();
    await Run(BankStore.Failed);
    Require(await Paged() == 4 && (await Stored()).SyncedUtc == synced);
    Require(bank.Requests.Count(r => r.EndsWith("continuation_key=p5")) == 1);
    var partly = await Snapshot();
    await Due();
    bank.Requests.Clear();
    await Run();
    Require(AskedLongest() && await Paged() == 6 && Kept(partly, await Snapshot()));
    bank.Pages = 0;

    await RouteChecks();

    // Groups and own names. The bank's name, a new consent and a new identification never overwrite them.
    // A save is the whole arrangement: the groups in order, their accounts in order and every name.
    async Task<(List<Account> Accounts, List<AccountGroup> Groups)> Organised()
    {
        await using var db = Db();
        return (await db.Accounts.AsNoTracking().OrderBy(a => a.Position).ToListAsync(),
            await db.AccountGroups.AsNoTracking().OrderBy(g => g.Position).ToListAsync());
    }
    Task<string?> Save(IEnumerable<(string Key, string Name, long[] Members)> layout, Dictionary<long, string>? names = null,
        long[]? deleted = null, params (string Key, string Value)[] extra)
    {
        var fields = new List<(string Key, string Value)>(extra);
        foreach (var (key, name, members) in layout)
        {
            fields.Add(("group", key));
            fields.Add(($"group-{key}-name", name));
            fields.AddRange(members.Select(id => ($"members-{key}", id.ToString())));
        }
        fields.AddRange((names ?? []).Select(n => ($"account-{n.Key}-name", n.Value)));
        fields.AddRange((deleted ?? []).Select(id => ("deleted", id.ToString())));
        return AccountOrganisation.Save(factory, new Microsoft.AspNetCore.Http.FormCollection(fields.GroupBy(f => f.Key)
            .ToDictionary(g => g.Key, g => new Microsoft.Extensions.Primitives.StringValues(g.Select(f => f.Value).ToArray()))), default);
    }
    Dictionary<long, string> Own(string name) => new() { [accountId] = name };
    Require(await Save([("1", "  Øvrige ", []), ("new1", "  Hverdag  ", [accountId])], Own("Løn <egen>")) == null);
    var organised = await Organised();
    var group = organised.Groups.Single(g => g.Name == "Hverdag").AccountGroupId;
    Require(organised.Groups.Select(g => g.Name).SequenceEqual(["Øvrige", "Hverdag"]));
    Require(organised.Accounts.Single() is { CustomName: "Løn <egen>", Name: "Lønkonto ··0001" } own && own.AccountGroupId == group);

    // Nothing is changed by a request with any fault in it.
    var h = group.ToString();
    (string, string, long[])[] good = [("1", "Ændret", []), (h, "Ændret også", [accountId])];
    var changed = Own("Ændret");
    foreach (var (expected, fault) in new (string, Func<Task<string?>>)[]
    {
        ("for langt", () => Save(good, Own(new string('a', 101)))),
        ("for langt", () => Save(good, Own("to\nlinjer"))),
        ("ændret sig", () => Save([("1", "Ændret", []), (h, "Ændret også", [999999])], changed)),
        ("ændret sig", () => Save([("1", "Ændret", []), (h, "Ændret også", [])], changed)),
        ("ændret sig", () => Save([("1", "Ændret", [accountId]), (h, "Ændret også", [accountId])], changed)),
        ("ændret sig", () => Save(good, new() { [accountId] = "Ændret", [999999] = "Ukendt" })),
        ("ændret sig", () => Save(good, [])),
        ("ændret sig", () => Save([.. good, ("999999", "Ukendt", [])], changed)),
        ("ændret sig", () => Save([("1", "Ændret", [accountId])], changed)),
        ("ændret sig", () => Save([.. good, ("1", "Ændret", [])], changed)),
        ("ændret sig", () => Save([(h, "Ændret også", [accountId])], changed)),
        ("ændret sig", () => Save(good, changed, [999999])),
        ("ændret sig", () => Save(good, changed, [group])),
        ("kan ikke slettes", () => Save([(h, "Ændret også", [accountId])], changed, [1])),
        ("Giv gruppen et navn", () => Save([("1", "Ændret", []), (h, " ", [accountId])], changed)),
        ("begge hedde ændret", () => Save([("1", "Ændret", []), (h, "ændret", [accountId])], changed)),
        ("for langt", () => Save([.. good, ("new1", new string('a', 61), [])], changed)),
        ("Giv gruppen et navn", () => Save([.. good, ("new1", "", [])], changed))
    })
    {
        var error = await fault();
        Require(error?.Contains(expected) == true, expected + ": " + error);
        var after = await Organised();
        Require(after.Accounts.Single() is { CustomName: "Løn <egen>" } same && same.AccountGroupId == group);
        Require(after.Groups.Select(g => g.Name).SequenceEqual(["Øvrige", "Hverdag"]), expected);
    }

    // The same account under a new consent: a new provider ID, then a new identification hash as well.
    // The group order and the renamed default group stay too.
    Require(await Save([(h, "Hverdag", [accountId]), ("1", "Øvrige", [])], Own("Løn <egen>")) == null);
    bank.Description = "Min egen lønkonto";
    bank.Generation = 2;
    await Renew();
    bank.Hash = "secret-hash-new";
    bank.Generation = 3;
    await Renew();
    organised = await Organised();
    Require(organised.Accounts.Single() is { CustomName: "Løn <egen>", Name: "Min egen lønkonto ··0001", ExternalAccountId: "secret-hash-new" } kept
        && kept.AccountId == accountId && kept.AccountGroupId == group);
    Require(organised.Groups.Select(g => g.Name).SequenceEqual(["Hverdag", "Øvrige"]));
    Require((await AccountPage()).Contains(WebUtility.HtmlEncode("Løn <egen>")) && !(await AccountPage()).Contains(WebUtility.HtmlEncode("Min egen lønkonto")));
    // A description that is only a number says nothing, so the product name is used.
    bank.Description = "1234 567890";
    await Renew();
    Require((await Organised()).Accounts.Single().Name == "Lønkonto ··0001");

    // Accounts take the order they are sent in, within and across groups.
    long second;
    await using (var db = Db())
    {
        var extra = db.Add(new Account { Name = "Opsparing (ferie)", Position = 99 }).Entity;
        await db.SaveChangesAsync();
        second = extra.AccountId;
    }
    var both = new Dictionary<long, string> { [accountId] = "Løn", [second] = "Opsparing (ferie)" };
    Require(await Save([(h, "Hverdag", [second, accountId]), ("1", "Øvrige", [])], both) == null);
    organised = await Organised();
    Require(organised.Accounts.Select(a => a.AccountId).SequenceEqual([second, accountId]));
    // A name equal to the bank's is not an own name.
    Require(organised.Accounts[0] is { CustomName: null } && organised.Accounts.All(a => a.AccountGroupId == group));

    // An emptied name shows the bank's again, and a deleted group gives its accounts back without deleting any.
    both[accountId] = "  ";
    Require(await Save([("1", "", [second, accountId])], both, [group]) == null);
    organised = await Organised();
    Require(organised.Accounts.Count == 2 && organised.Accounts.All(a => a is { CustomName: null, AccountGroupId: 1 }));
    Require(organised.Groups.Single().Name == "Konti");

    await using (var db = Db())
        Require(await db.DataProtectionKeys.AllAsync(k => k.Xml!.Contains("encryptedSecret")) && await db.DataProtectionKeys.AnyAsync());
    Console.WriteLine("Migration, persistence and synchronization checks passed.");
}
finally
{
    await using var db = Db();
    await db.Database.EnsureDeletedAsync();
    await host.DisposeAsync();
}

sealed class Logs : ILoggerProvider, ILogger
{
    public System.Collections.Concurrent.ConcurrentQueue<string> Lines = new();
    public ILogger CreateLogger(string category) => this;
    public IDisposable? BeginScope<T>(T state) where T : notnull => null;
    public bool IsEnabled(LogLevel level) => true;
    public void Log<T>(LogLevel level, EventId id, T state, Exception? e, Func<T,Exception?,string> format) =>
        Lines.Enqueue(format(state, e) + e);
    public void Dispose() { }
}

sealed class Clock : TimeProvider
{
    TimeSpan offset;
    public void Advance(TimeSpan by) => offset += by;
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + offset;
    public DateTime Now => GetUtcNow().UtcDateTime;
}

// Behaves as documented at https://enablebanking.com/docs/faq: strategy=longest returns what is available without
// a period error, and many banks limit history to 90 days once about an hour has passed since authorization.
sealed class Fake(Clock clock) : HttpMessageHandler
{
    public List<string> Requests = [];
    public int Generation = 1;
    public string Status = "AUTHORIZED";
    public string? Fail, Booked;
    public bool Older, OlderWithoutReference, BadRows, OnlyBadRows, CaseReferences;
    // Extra pages after the second one, each with one posting; one of them can fail a number of times.
    public int Pages, FailPage, PageFailures;
    public int? Page;
    public string? PageError;
    DateTime authorized = clock.Now;
    bool Limited => clock.Now - authorized > TimeSpan.FromHours(1);
    public string? State, SessionsFail, Description;
    public string Hash = "secret-hash";
    public Func<Task>? BeforeTransactions;
    public bool Details = true;
    string Uid => "secret-uid-" + Generation;

    public JsonNode Session()
    {
        authorized = clock.Now;
        return JsonSerializer.SerializeToNode(new {
        session_id = "secret-session-" + Generation,
        accounts = new[] { new { uid = Uid, identification_hash = Hash, identification_hashes = new[] { Hash, "secret-hash" },
            details = Description, product = "Lønkonto", name = "Testejer", currency = "DKK",
            account_id = new { iban = "DK0000000000000001" } } } })!;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
    {
        var url = req.RequestUri!.PathAndQuery;
        Requests.Add(url);
        HttpResponseMessage Reply(object body, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = JsonContent.Create(body) };
        object Row(string? reference, string text, string amount, string direction = "DBIT", string status = "BOOK") => new {
            entry_reference = reference, status, booking_date = "2026-01-02", remittance_information = direction == "DBIT" ? new[] { text } : [],
            credit_debit_indicator = direction, debtor = new { name = text }, transaction_amount = new { amount, currency = "DKK" } };
        if (url.StartsWith("/aspsps")) return Reply(new { aspsps = new[] { new { name = "Testbank", maximum_consent_validity = 15552000 } } });
        if (url == "/auth")
        {
            State = JsonNode.Parse(await req.Content!.ReadAsStringAsync(token))!["state"]!.ToString();
            return Reply(new { url = "https://enablebanking.com/mock" });
        }
        if (url == "/sessions") return SessionsFail != null
            ? Reply(new { error = SessionsFail, message = "synthetic-detail" }, HttpStatusCode.BadRequest) : Reply(Session());
        if (url == "/sessions/secret-session-" + Generation) return Reply(new { status = Status });
        if (url == $"/accounts/{Uid}/balances") return Reply(new { balances = new[] { new { balance_type = "CLBD", balance_amount = new { amount = "1000.20", currency = "DKK" } } } });
        if (url == $"/accounts/{Uid}/details") return Details ? Reply(new { account_id = new { iban = "DK0011112222222222" } })
            : Reply(new { error = "ASPSP_ERROR" }, HttpStatusCode.BadRequest);
        if (!url.StartsWith($"/accounts/{Uid}/transactions")) throw new Exception("Unexpected request");
        if (Fail != null) return Reply(new { error = Fail }, HttpStatusCode.BadRequest);
        var longest = url.Contains("strategy=longest");
        if (!longest && Limited && DateOnly.ParseExact(url.Split("date_from=")[1][..10], "yyyy-MM-dd")
            < DateOnly.FromDateTime(clock.Now.AddDays(-89))) return Reply(new { error = "WRONG_TRANSACTIONS_PERIOD" }, HttpStatusCode.UnprocessableEntity);
        Page = url.Contains("continuation_key=p") ? int.Parse(url.Split("continuation_key=p")[1]) : null;
        if (BeforeTransactions != null) await BeforeTransactions();
        if (Page is { } page)
        {
            if (page == FailPage && PageFailures > 0)
            {
                PageFailures--;
                return Reply(new { error = PageError }, PageError == "ASPSP_RATE_LIMIT_EXCEEDED" ? HttpStatusCode.TooManyRequests : HttpStatusCode.BadRequest);
            }
            return Reply(new { continuation_key = page < Pages ? "p" + (page + 1) : null, transactions = new[] { Row("page-" + page, "Arkiv", "1.00") } });
        }
        if (url.Contains("continuation_key=next"))
        {
            var rows = new List<object> { Row(null, "Kaffe", "25.00"), Row(null, "Venter", "9.00", status: "PDNG") };
            if (Booked != null) rows.Add(Row("new", Booked, "1.00"));
            if (BadRows)
            {
                rows.Add(new { entry_reference = "secret-eur", status = "BOOK", booking_date = "2026-01-02",
                    remittance_information = new[] { "Udenlandsk" }, transaction_amount = new { amount = "5.00", currency = "EUR" } });
                rows.Add(Row("secret-amount", "Udenlandsk", "ukendt"));
                rows.Add(new { entry_reference = "secret-shape", status = "BOOK", booking_date = "2026-01-02", transaction_amount = "5.00" });
            }
            if (OnlyBadRows) rows = [new { entry_reference = "secret-bad", status = "BOOK", booking_date = "2026-01-02", transaction_amount = "5.00" }];
            return Reply(new { continuation_key = Pages > 0 ? "p1" : null, transactions = rows });
        }
        if (OnlyBadRows) return Reply(new { continuation_key = "next", transactions = Array.Empty<object>() });
        var first = new List<object> { Row("r1", "Testbutik", "12.34"), Row("r2", "Arbejdsgiver", "500.00", "CRDT"), Row(null, "Kaffe", "25.00") };
        if (Older && longest && !Limited) first.Add(Row("old", "Gammel post", "7.00"));
        if (OlderWithoutReference && longest && !Limited) first.Add(Row(null, "Gammel kontant", "3.00"));
        if (CaseReferences) first.AddRange([Row("Ab-1", "Sag", "1.00"), Row("aB-1", "Sag", "2.00"), Row("Ab-1 ", "Sag", "3.00")]);
        return Reply(new { continuation_key = "next", transactions = first });
    }
}
