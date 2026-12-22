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
    ["Bank:PrivateKey"] = key.ExportPkcs8PrivateKeyPem(), ["Bank:RedirectUri"] = "https://localhost/live/bank/callback" }).Build();
var bank = new Fake();

// A new provider instance per call stands in for a restart or redeployment.
ServiceProvider Host()
{
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddAlfredData(settings, cloud: false);
    services.AddSingleton(_ => new EnableBanking(settings, bank));
    services.AddSingleton<BankStore>();
    return services.BuildServiceProvider();
}
var host = Host();
var factory = host.GetRequiredService<IDbContextFactory<AlfredDb>>();
AlfredDb Db() => factory.CreateDbContext();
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
        // Two identical purchases without references stay distinct; the pending item is not imported.
        var rows = await db.Postings.OrderBy(p => p.PostingId).ToListAsync();
        Require(rows.Count == 4 && rows.Count(p => p.Description == "Kaffe") == 2);
        Require(rows.Any(p => p.Amount == -12.34m) && rows.Any(p => p.Amount == 500m && p.Description == "Arbejdsgiver"));
        postings = rows.Select(p => p.PostingId).ToList();
        var category = db.Categories.Add(new Category { Name = "Dagligvarer" }).Entity;
        await db.SaveChangesAsync();
        rows[0].CategoryId = category.CategoryId;
        rows[0].ManualCategory = true;
        await db.SaveChangesAsync();
    }
    Require(bank.Requests.Any(r => r.Contains("strategy=longest")) && bank.Requests.Any(r => r.Contains("continuation_key=next")));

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
    Require((await SavedBankPages.HubNotice(store, default)).Contains("Forny samtykke"));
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

    // A bank rejecting the long period falls back to 89 days.
    bank.RejectLongPeriod = true;
    bank.Requests.Clear();
    await using (var db = Db()) await db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.SyncedUtc, (DateTime?)null));
    await Due();
    Require(await store.Sync(id, default) && (await store.Connections(default)).Single().Status == BankStore.Connected);
    Require(bank.Requests.Any(r => r.Contains($"date_from={DateTime.UtcNow.AddDays(-89):yyyy-MM-dd}")));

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

sealed class Fake : HttpMessageHandler
{
    public List<string> Requests = [];
    public int Generation = 1;
    public string Status = "AUTHORIZED";
    public string? Fail, Booked;
    public bool RejectLongPeriod;
    public Func<Task>? BeforeTransactions;
    string Uid => "secret-uid-" + Generation;

    public JsonNode Session() => JsonSerializer.SerializeToNode(new {
        session_id = "secret-session-" + Generation,
        accounts = new[] { new { uid = Uid, identification_hash = "secret-hash", product = "Lønkonto", currency = "DKK",
            account_id = new { iban = "DK0000000000000001" } } } })!;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
    {
        var url = req.RequestUri!.PathAndQuery;
        Requests.Add(url);
        HttpResponseMessage Reply(object body, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = JsonContent.Create(body) };
        object Row(string? reference, string text, string amount, string direction = "DBIT", string status = "BOOK") => new {
            entry_reference = reference, status, booking_date = "2026-01-02", remittance_information = direction == "DBIT" ? new[] { text } : [],
            credit_debit_indicator = direction, debtor = new { name = text }, transaction_amount = new { amount, currency = "DKK" } };
        if (url == "/sessions/secret-session-" + Generation) return Reply(new { status = Status });
        if (url == $"/accounts/{Uid}/balances") return Reply(new { balances = new[] { new { balance_type = "CLBD", balance_amount = new { amount = "1000.20", currency = "DKK" } } } });
        if (!url.StartsWith($"/accounts/{Uid}/transactions")) throw new Exception("Unexpected request");
        if (Fail != null) return Reply(new { error = Fail }, HttpStatusCode.BadRequest);
        if (RejectLongPeriod && url.Contains("strategy=longest")) return Reply(new { error = "WRONG_TRANSACTIONS_PERIOD" }, HttpStatusCode.UnprocessableEntity);
        if (BeforeTransactions != null) await BeforeTransactions();
        if (url.Contains("continuation_key=next"))
        {
            var rows = new List<object> { Row(null, "Kaffe", "25.00"), Row(null, "Venter", "9.00", status: "PDNG") };
            if (Booked != null) rows.Add(Row("new", Booked, "1.00"));
            return Reply(new { transactions = rows });
        }
        return Reply(new { continuation_key = "next", transactions = new[] {
            Row("r1", "Testbutik", "12.34"), Row("r2", "Arbejdsgiver", "500.00", "CRDT"), Row(null, "Kaffe", "25.00") } });
    }
}
