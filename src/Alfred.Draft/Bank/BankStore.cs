using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

// What came of the owner asking for new data.
public enum Refreshed { Done, Recent, Running, Limited, Refused, Failed, Expired }

// Persists the consent and imports accounts, balances and booked transactions.
public sealed partial class BankStore(IDbContextFactory<AlfredDb> factory, EnableBanking api,
    IDataProtectionProvider protection, ILogger<BankStore> log, TimeProvider? clock = null)
{
    // Banks typically offer the full history only for about an hour after the owner authorizes.
    static readonly TimeSpan FullHistory = TimeSpan.FromHours(1);
    readonly TimeProvider time = clock ?? TimeProvider.System;
    public const string Provider = "enablebanking";
    public const string Connected = "Connected", Failed = "Failed", RenewalRequired = "RenewalRequired";
    static readonly TimeSpan Interval = TimeSpan.FromHours(24), Retry = TimeSpan.FromHours(6), Lease = TimeSpan.FromMinutes(10);
    static readonly TimeSpan Warning = TimeSpan.FromDays(14);
    // Pressing again right after a successful fetch asks the bank for nothing.
    static readonly TimeSpan Pause = TimeSpan.FromMinutes(1);
    // Page sizes are the bank's choice, so years of history can take thousands of pages. The bound only stops a runaway.
    const int MaxPages = 10_000;
    static readonly TimeSpan Heartbeat = TimeSpan.FromMinutes(1), PageTimeout = TimeSpan.FromMinutes(2);
    readonly IDataProtector protector = protection.CreateProtector("Alfred.Bank.Session.v1");

    sealed record Session(string Id, Dictionary<string,string> Accounts, DateTime ConsentedUtc);
    sealed record Entry(string Key, DateOnly Date, decimal Amount, string Currency, string Description, string? Method);
    sealed class StaleLease : Exception;
    sealed class UnreadableImport : Exception;

    public static bool NeedsRenewal(SourceConnection c, DateTime now) =>
        c.Status == RenewalRequired || c.ConsentUntilUtc <= now;
    public static bool ExpiresSoon(SourceConnection c, DateTime now) =>
        !NeedsRenewal(c, now) && c.ConsentUntilUtc <= now + Warning;

    public async Task<List<SourceConnection>> Connections(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.SourceConnections.AsNoTracking().Where(c => c.Provider == Provider).OrderBy(c => c.Name).ToListAsync(ct);
    }

    // Replaces the stored consent. Accounts keep their internal IDs through the stable identification hash, and with
    // them the owner's names, groups and order.
    public async Task<long> SaveConsent(string bank, JsonNode response, DateTime validUntil, CancellationToken ct)
    {
        var shared = response["accounts"]!.AsArray().Where(a => a?["uid"] != null)
            .Select(a => (Data: a!, Id: a!["identification_hash"]?.ToString() ?? a["uid"]!.ToString()))
            .DistinctBy(a => a.Id).ToList();
        var session = new Session(response["session_id"]!.ToString(), shared.ToDictionary(a => a.Id, a => a.Data["uid"]!.ToString()),
            time.GetUtcNow().UtcDateTime);
        var secret = protector.Protect(JsonSerializer.Serialize(session));
        var until = DateTimeOffset.TryParse(response["access"]?["valid_until"]?.ToString(), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var provided) ? provided.UtcDateTime : validUntil;
        await using var strategyContext = await factory.CreateDbContextAsync(ct);
        return await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var external = "DK/" + bank;
            var connection = await db.SourceConnections.SingleOrDefaultAsync(c => c.Provider == Provider && c.ExternalId == external, ct);
            if (connection == null) db.Add(connection = new SourceConnection { Provider = Provider, ExternalId = external });
            connection.Name = bank;
            connection.ProtectedSession = secret;
            connection.ConsentUntilUtc = until;
            connection.Status = Connected;
            connection.NextDueUtc = DateTime.UtcNow.AddMinutes(-1);
            connection.LeaseId = null;
            connection.LeaseUntilUtc = null;
            await db.SaveChangesAsync(ct);
            var existing = await db.Accounts.Where(a => a.ConnectionId == connection.ConnectionId).ToListAsync(ct);
            var position = await db.Accounts.MaxAsync(a => (int?)a.Position, ct) ?? -1;
            foreach (var (data, id) in shared)
            {
                var account = existing.SingleOrDefault(a => a.ExternalAccountId == id);
                // The provider lists the other hashes an account may have had. One that no shared account claims is it.
                if (account == null && data["identification_hashes"] is JsonArray hashes)
                {
                    var known = hashes.Select(h => h?.ToString()).ToHashSet();
                    account = existing.FirstOrDefault(a => known.Contains(a.ExternalAccountId) && shared.All(s => s.Id != a.ExternalAccountId));
                    if (account != null) account.ExternalAccountId = id;
                }
                if (account == null) db.Add(account = new Account { ConnectionId = connection.ConnectionId, ExternalAccountId = id, Position = ++position });
                // The numbered fallback name stays as it was, also after the owner has moved the account.
                var name = AccountName(data, account.Position);
                account.Number = AccountNumber(data) ?? account.Number;
                if (account.Name.Length == 0 || !name.StartsWith("Konto ", StringComparison.Ordinal)) account.Name = name;
                if (data["currency"]?.ToString() is { Length: 3 } currency) account.Currency = currency;
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return connection.ConnectionId;
        });
    }

    static string AccountName(JsonNode data, int position)
    {
        // "details" describes this account, set by the holder or the bank. "product" is the kind of account, which many
        // accounts share, and "name" is the holder. A value without a letter is only a number.
        var name = new[] { data["details"], data["product"], data["name"] }
            .Select(n => n is JsonValue ? n.ToString().Trim() : null).FirstOrDefault(n => n != null && n.Any(char.IsLetter))
            ?? $"Konto {position + 1}";
        var iban = data["account_id"]?["iban"]?.ToString();
        if (iban is { Length: > 4 }) name += " ··" + iban[^4..];
        return name.Length > 400 ? name[..400] : name;
    }

    // The full account number. A Danish IBAN holds the registration number and the account number.
    public static string? AccountNumber(JsonNode data)
    {
        static string? Text(JsonNode? node) => node is JsonValue && node.ToString().Replace(" ", "") is { Length: > 0 and <= 34 } text ? text : null;
        static string Split(string digits) => digits.Length == 14 && digits.All(char.IsAsciiDigit) ? digits[..4] + " " + digits[4..] : digits;
        var identifiers = new[] { data["account_id"]?["other"] }
            .Concat(data["all_account_ids"] as JsonArray ?? Enumerable.Empty<JsonNode?>());
        var iban = Text(data["account_id"]?["iban"]);
        if (iban is { Length: 18 } && iban.StartsWith("DK", StringComparison.Ordinal)) return Split(iban[4..]);
        var bban = identifiers.OfType<JsonObject>().Where(i => i["scheme_name"]?.ToString() == "BBAN")
            .Select(i => Text(i["identification"])).FirstOrDefault(i => i != null);
        return bban != null ? Split(bban) : iban;
    }

    // Accounts saved without a number ask for it once, within the consent already given. A refusal waits for the next run.
    async Task FillNumber(Account account, string uid, CancellationToken ct)
    {
        try
        {
            if (AccountNumber(await api.Call($"accounts/{uid}/details", ct)) is not { } number) return;
            await using var db = await factory.CreateDbContextAsync(ct);
            await db.Accounts.Where(a => a.AccountId == account.AccountId)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.Number, number), ct);
        }
        catch (Exception e) when (IsAccountFailure(e, ct)) { Report(e); }
    }

    public async Task SyncDue(CancellationToken ct)
    {
        List<long> due;
        await using (var db = await factory.CreateDbContextAsync(ct))
            due = await db.SourceConnections.Where(c => c.Provider == Provider && c.ProtectedSession != null
                && c.Status != RenewalRequired && c.NextDueUtc <= DateTime.UtcNow).Select(c => c.ConnectionId).ToListAsync(ct);
        foreach (var id in due) await Sync(id, ct);
    }

    // The owner's own request: fetches now, whether or not the daily run is due, under the same lease.
    public async Task<Refreshed> Refresh(long connectionId, IReadOnlyDictionary<string,string>? present, CancellationToken ct)
    {
        SourceConnection? connection;
        await using (var db = await factory.CreateDbContextAsync(ct))
            connection = await db.SourceConnections.AsNoTracking()
                .SingleOrDefaultAsync(c => c.ConnectionId == connectionId && c.Provider == Provider, ct);
        var now = DateTime.UtcNow;
        if (connection?.ProtectedSession == null || NeedsRenewal(connection, now)) return Refreshed.Expired;
        if (connection.LeaseUntilUtc > now) return Refreshed.Running;
        if (connection.Status == Connected && connection.LastSuccessUtc > now - Pause) return Refreshed.Recent;
        api.Present.Value = present;
        return await Run(connectionId, asked: true, ct) ?? Refreshed.Running;
    }

    // Returns false when the connection is not due or another worker holds it.
    public async Task<bool> Sync(long connectionId, CancellationToken ct) => await Run(connectionId, asked: false, ct) != null;

    async Task<Refreshed?> Run(long connectionId, bool asked, CancellationToken ct)
    {
        var lease = Guid.NewGuid();
        SourceConnection connection;
        await using (var db = await factory.CreateDbContextAsync(ct))
        {
            // DateTime.UtcNow inside the query is database time.
            var claimed = await db.SourceConnections.Where(c => c.ConnectionId == connectionId && c.ProtectedSession != null
                    && c.Status != RenewalRequired && (asked || c.NextDueUtc <= DateTime.UtcNow)
                    && (c.LeaseUntilUtc == null || c.LeaseUntilUtc < DateTime.UtcNow))
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.LeaseId, lease)
                    .SetProperty(c => c.LeaseUntilUtc, c => DateTime.UtcNow.AddMinutes(Lease.TotalMinutes))
                    .SetProperty(c => c.LastAttemptUtc, c => DateTime.UtcNow), ct);
            if (claimed == 0) return null;
            connection = await db.SourceConnections.AsNoTracking().SingleAsync(c => c.ConnectionId == connectionId, ct);
        }
        var status = Connected;
        var next = Interval;
        var problem = Refreshed.Done;
        DateTime? until = connection.ConsentUntilUtc;
        try
        {
            if (until <= DateTime.UtcNow) throw new BankApiException(401, "EXPIRED_SESSION");
            var session = JsonSerializer.Deserialize<Session>(protector.Unprotect(connection.ProtectedSession!))!;
            var state = await api.Call("sessions/" + Uri.EscapeDataString(session.Id), ct);
            if (state["status"]?.ToString() is { } providerStatus && providerStatus != "AUTHORIZED")
                throw new BankApiException(401, "EXPIRED_SESSION");
            List<Account> accounts;
            await using (var db = await factory.CreateDbContextAsync(ct))
                accounts = await db.Accounts.AsNoTracking().Where(a => a.ConnectionId == connectionId).OrderBy(a => a.Position).ToListAsync(ct);
            foreach (var account in accounts)
            {
                if (!session.Accounts.TryGetValue(account.ExternalAccountId!, out var uid)) continue;
                if (account.Number == null) await FillNumber(account, Uri.EscapeDataString(uid), ct);
                try { await Import(connectionId, lease, account, Uri.EscapeDataString(uid), session.ConsentedUtc, ct); }
                catch (Exception e) when (IsAccountFailure(e, ct))
                {
                    status = Failed;
                    next = e is BankApiException { Status: 429 } ? Interval : Retry;
                    if (problem != Refreshed.Limited) problem = Problem(e);
                    Report(e);
                }
            }
        }
        catch (StaleLease) { return null; }
        catch (BankApiException e) when (e.NeedsConsent) { status = RenewalRequired; problem = Refreshed.Expired; Report(e); }
        catch (Exception e) when (!ct.IsCancellationRequested) { status = Failed; next = Retry; problem = Problem(e); Report(e); }
        await using (var db = await factory.CreateDbContextAsync(ct))
        {
            var success = status == Connected ? DateTime.UtcNow : connection.LastSuccessUtc;
            DateTime? due = status == RenewalRequired ? null : DateTime.UtcNow + next;
            await db.SourceConnections.Where(c => c.ConnectionId == connectionId && c.LeaseId == lease)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.Status, status).SetProperty(c => c.LastSuccessUtc, success)
                    .SetProperty(c => c.NextDueUtc, due).SetProperty(c => c.LeaseId, (Guid?)null)
                    .SetProperty(c => c.LeaseUntilUtc, (DateTime?)null), ct);
        }
        // New postings get their category by the rules. A failure here leaves the synchronization as it was.
        try
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await Categorizer.Apply(db, ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { log.LogWarning("Categorisation failed {Type}", e.GetType().Name); }
        log.LogInformation("Bank synchronization finished with status {Status}", status);
        return problem;
    }

    // Too many calls, a request the bank will not take, or something that may pass by itself.
    static Refreshed Problem(Exception e) => e is BankApiException provider
        ? provider.Status == 429 || provider.Code == "ASPSP_RATE_LIMIT_EXCEEDED" ? Refreshed.Limited
            : provider.Status is >= 400 and < 500 ? Refreshed.Refused : Refreshed.Failed
        : Refreshed.Failed;

    static bool IsAccountFailure(Exception e, CancellationToken ct) =>
        !ct.IsCancellationRequested && e is not StaleLease && e is not BankApiException { NeedsConsent: true };

    // Never log messages: they can carry provider identifiers or financial text.
    void Report(Exception e) => log.LogWarning("Bank synchronization error {Type} {Status} {Code}",
        e.GetType().Name, (e as BankApiException)?.Status, (e as BankApiException)?.Code);

    async Task Import(long connectionId, Guid lease, Account account, string uid, DateTime consented, CancellationToken ct)
    {
        var balances = (await api.Call($"accounts/{uid}/balances", ct))["balances"]!.AsArray();
        var balance = balances.FirstOrDefault(b => b?["balance_type"]?.ToString() is "CLBD" or "ITBD") ?? balances.FirstOrDefault();
        var now = time.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        var rows = new List<JsonNode>();
        var complete = false;
        var historyShort = false;
        ExceptionDispatchInfo? interrupted = null;
        var renewed = DateTimeOffset.MinValue;
        // A long history outlasts one lease, so it is extended between pages.
        async Task KeepLease()
        {
            if (time.GetUtcNow() - renewed < Heartbeat) return;
            await using var db = await factory.CreateDbContextAsync(ct);
            await Extend(db, connectionId, lease, ct);
            renewed = time.GetUtcNow();
        }
        Task FetchFrom(DateOnly from) => Fetch(uid, from, rows, KeepLease, ct);
        // Every consent reads the long history once, until that import has succeeded.
        if (account.SyncedUtc is { } synced && synced >= consented)
        {
            var from = DateOnly.FromDateTime(synced).AddDays(-14);
            historyShort = account.HistoryShort;
            try { await FetchFrom(from); }
            // After a long pause the bank may refuse the whole period. Take what it allows and record the hole.
            catch (BankApiException e) when (e.Code is "WRONG_TRANSACTIONS_PERIOD" && from < today.AddDays(-89))
            {
                rows.Clear();
                await FetchFrom(today.AddDays(-89));
                historyShort |= DateOnly.FromDateTime(synced) < today.AddDays(-89);
            }
        }
        else
        {
            // The bank returns what it has for this strategy and does not report a shortened period.
            try
            {
                await Fetch(uid, null, rows, KeepLease, ct);
                complete = now - consented <= FullHistory;
                // A late read may stop at 90 days. That leaves no hole only when complete saved history reaches into them.
                historyShort = !complete && !(!account.HistoryShort && account.SyncedUtc >= now.AddDays(-89));
            }
            // The full history may not be offered again, so keep what arrived before reporting the failure.
            catch (Exception e) when (rows.Count > 0 && e is not StaleLease && !ct.IsCancellationRequested)
            { interrupted = ExceptionDispatchInfo.Capture(e); }
        }
        var (entries, skipped) = Parse(rows, account.Currency);
        if (skipped > 0) log.LogWarning("Bank rows skipped {Count}", skipped);
        var unreadable = entries.Count == 0 && skipped > 0;
        await using var strategyContext = await factory.CreateDbContextAsync(ct);
        await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await Extend(db, connectionId, lease, ct);
            var target = await db.Accounts.SingleAsync(a => a.AccountId == account.AccountId, ct);
            if (balance != null && Number(balance["balance_amount"]) is { } value)
            {
                target.Balance = value;
                target.BalanceType = balance["balance_type"]?.ToString();
                target.BalanceUtc = now;
                if (balance["balance_amount"]?["currency"]?.ToString() is { Length: 3 } currency) target.Currency = currency;
            }
            var known = await db.Postings.Where(p => p.AccountId == account.AccountId && p.ExternalPostingId != null)
                .ToDictionaryAsync(p => p.ExternalPostingId!, ct);
            foreach (var entry in entries)
            {
                // Category fields are deliberately left alone so owner choices survive replays.
                if (!known.TryGetValue(entry.Key, out var posting))
                    db.Add(posting = new Posting { AccountId = account.AccountId, ExternalPostingId = entry.Key });
                posting.BookingDate = entry.Date;
                posting.Amount = entry.Amount;
                posting.Description = entry.Description;
                posting.PaymentMethod = entry.Method;
            }
            // An import with nothing readable is not a synchronization, so the same period is asked for again.
            if (!unreadable && interrupted == null)
            {
                target.SyncedUtc = now;
                target.HistoryShort = historyShort;
            }
            // Nothing complete was saved before, so say that the list may lack older postings.
            else if (interrupted != null && target.SyncedUtc == null) target.HistoryShort = true;
            // A shorter window cannot tell whether earlier rows were recovered, so only a complete read lowers the count.
            target.SkippedRows = complete ? skipped : Math.Max(skipped, target.SkippedRows);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
        interrupted?.Throw();
        // Keeps the balance and the skipped count, but reports the run as failed.
        if (unreadable) throw new UnreadableImport();
    }

    static async Task Extend(AlfredDb db, long connectionId, Guid lease, CancellationToken ct)
    {
        var owned = await db.SourceConnections.Where(c => c.ConnectionId == connectionId && c.LeaseId == lease
                && c.LeaseUntilUtc > DateTime.UtcNow)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.LeaseUntilUtc, c => DateTime.UtcNow.AddMinutes(Lease.TotalMinutes)), ct);
        if (owned == 0) throw new StaleLease();
    }

    // Without a start date the provider goes back as far as the bank offers (strategy=longest).
    // Rows are added as they arrive, so the caller still has them when a later page fails.
    async Task Fetch(string uid, DateOnly? from, List<JsonNode> rows, Func<Task> keepLease, CancellationToken ct)
    {
        string? next = null;
        var seen = new HashSet<string>();
        do
        {
            var path = $"accounts/{uid}/transactions?" + (from is { } date ? $"date_from={date:yyyy-MM-dd}" : "strategy=longest") +
                (next == null ? "" : "&continuation_key=" + Uri.EscapeDataString(next));
            var page = await Page(path, keepLease, ct);
            rows.AddRange(page["transactions"]!.AsArray().Select(r => r!));
            next = page["continuation_key"]?.ToString();
            if (!string.IsNullOrEmpty(next) && (!seen.Add(next) || seen.Count > MaxPages))
                throw new InvalidDataException("Transaction paging did not finish");
        } while (!string.IsNullOrEmpty(next));
    }

    // Passing errors are retried on the same page. A rate limit is not: more calls would not help.
    async Task<JsonNode> Page(string path, Func<Task> keepLease, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            await keepLease();
            try { return await api.Call(path, ct, timeout: PageTimeout); }
            catch (Exception e) when (attempt < 3 && !ct.IsCancellationRequested && IsPassing(e))
            { await Task.Delay(TimeSpan.FromSeconds(attempt), ct); }
        }
    }

    static bool IsPassing(Exception e) => e is BankApiException provider
        ? provider.Status >= 500 || provider.Code == "ASPSP_ERROR"
        : e is HttpRequestException or OperationCanceledException;

    static decimal? Number(JsonNode? amount) =>
        decimal.TryParse(amount?["amount"]?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    // Pending items change before booking and are not imported.
    // A row that cannot be read is counted and left out, so it does not block the rest of the account.
    static (List<Entry> Entries, int Skipped) Parse(List<JsonNode> rows, string accountCurrency)
    {
        var result = new List<Entry>();
        var seen = new Dictionary<string,int>();
        var skipped = 0;
        foreach (var row in rows)
        {
            try
            {
                if (row["status"]?.ToString() is { } status && status != "BOOK") continue;
                if (Parse(row, accountCurrency) is not { } entry) { skipped++; continue; }
                // Identical rows are separate purchases; number them within the fetched whole days.
                seen[entry.Key] = seen.GetValueOrDefault(entry.Key) + 1;
                result.Add(entry with { Key = $"{entry.Key}#{seen[entry.Key]}" });
            }
            // Thrown when a row or one of its fields has an unexpected JSON shape.
            catch (Exception e) when (e is InvalidOperationException or NullReferenceException) { skipped++; }
        }
        return (result, skipped);
    }

    static Entry? Parse(JsonNode row, string accountCurrency)
    {
        var dateText = row["booking_date"]?.ToString() ?? row["value_date"]?.ToString() ?? row["transaction_date"]?.ToString();
        if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            || Number(row["transaction_amount"]) is not { } amount || Math.Abs(amount) >= 1_000_000_000_000_000m) return null;
        var debit = row["credit_debit_indicator"]?.ToString() == "DBIT";
        amount = debit ? -Math.Abs(amount) : Math.Abs(amount);
        var currency = row["transaction_amount"]?["currency"]?.ToString() ?? accountCurrency;
        if (currency != accountCurrency) return null;
        var lines = row["remittance_information"] is JsonArray text
            ? string.Join(" ", text.Select(t => t?.ToString()).Where(t => !string.IsNullOrWhiteSpace(t))) : "";
        var party = row[debit ? "creditor" : "debtor"]?["name"]?.ToString();
        var method = row["bank_transaction_code"]?["description"]?.ToString();
        var description = lines.Length > 0 ? lines : party ?? method ?? "";
        // entry_reference is stable per account. transaction_id is not and is ignored.
        // Always hashed: the database compares text without regard to letter case or trailing spaces.
        var reference = row["entry_reference"]?.ToString();
        var key = !string.IsNullOrEmpty(reference)
            ? "ref:" + Hash(reference)
            : "fp:" + Hash(JsonSerializer.Serialize(new object?[] { date, row["value_date"]?.ToString(), amount, currency,
                lines, row["creditor"]?["name"]?.ToString(), row["debtor"]?["name"]?.ToString(), row["reference_number"]?.ToString() }));
        return new Entry(key, date, amount, currency, Limit(description, 2000), method == null ? null : Limit(method, 400));
    }

    static string Limit(string text, int length) => text.Length > length ? text[..length] : text;
    static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

// Runs in the web process. Overdue work is picked up after restarts; missed days coalesce into one run.
public sealed class BankSyncWorker(BankStore store, ILogger<BankStore> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        var ready = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await store.SyncDue(stoppingToken);
                if (!ready) log.LogInformation("Bank synchronization schedule is active");
                ready = true;
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                ready = false;
                log.LogWarning("Bank schedule check failed {Type}", e.GetType().Name);
            }
            try { await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken); }
            catch (OperationCanceledException) { }
        }
    }
}
