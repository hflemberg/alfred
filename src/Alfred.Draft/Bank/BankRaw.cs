using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

// Temporary: the bank's own answers in one file for the owner to look at. Nothing is stored, imported or logged but
// the error codes. Remove this file, its route and its button when the owner has seen what the bank returns.
public sealed partial class BankStore
{
    public const int RawDays = 30;
    // Paging stops here; thirty days of one account never come close.
    const int RawPages = 20;
    // Without a filter first, then the reserved statuses asked for by name: the provider does not say whether they
    // are part of the answer without it.
    static readonly string?[] RawStatuses = [null, "PDNG", "HOLD"];

    // What the owner gets: a file when the bank answered anything with data, else why not.
    public sealed record RawResult(byte[]? File, Refreshed Problem);

    public async Task<RawResult> Raw(IReadOnlyDictionary<string,string>? present, CancellationToken ct)
    {
        var connections = (await Connections(ct)).Where(c => c.ProtectedSession != null).ToList();
        api.Present.Value = present;
        var now = time.GetUtcNow().UtcDateTime;
        var from = DateOnly.FromDateTime(now).AddDays(-RawDays);
        var (answered, limited, expired, failed) = (false, false, false, false);
        using var buffer = new MemoryStream();
        await using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteString("fetchedUtc", now);
            json.WriteString("dateFrom", from.ToString("yyyy-MM-dd"));
            json.WriteBoolean("psuHeadersSent", present != null);
            json.WriteStartArray("accounts");
            foreach (var connection in connections)
            {
                void Problem(string problem)
                {
                    json.WriteStartObject();
                    json.WriteString("bank", connection.Name);
                    json.WriteString("problem", problem);
                    json.WriteEndObject();
                }
                if (NeedsRenewal(connection, DateTime.UtcNow)) { expired = true; Problem("consent expired"); continue; }
                Session session;
                try
                {
                    session = JsonSerializer.Deserialize<Session>(protector.Unprotect(connection.ProtectedSession!))!;
                    var state = await api.Call("sessions/" + Uri.EscapeDataString(session.Id), ct);
                    if (state["status"]?.ToString() is { } status && status != "AUTHORIZED")
                        throw new BankApiException(401, "EXPIRED_SESSION");
                }
                catch (Exception e) when (!ct.IsCancellationRequested)
                {
                    Report(e);
                    var consent = e is BankApiException { NeedsConsent: true };
                    if (consent) expired = true;
                    else if (e is BankApiException { Status: 429 }) limited = true;
                    else failed = true;
                    Problem(consent ? "consent expired" : "no session answer");
                    continue;
                }
                List<Account> accounts;
                await using (var db = await factory.CreateDbContextAsync(ct))
                    accounts = await db.Accounts.AsNoTracking().Where(a => a.ConnectionId == connection.ConnectionId)
                        .OrderBy(a => a.Position).ToListAsync(ct);
                foreach (var account in accounts)
                {
                    if (!session.Accounts.TryGetValue(account.ExternalAccountId!, out var uid)) continue;
                    json.WriteStartObject();
                    json.WriteString("bank", connection.Name);
                    json.WriteString("account", account.CustomName ?? account.Name);
                    json.WriteStartArray("responses");
                    // A refusal for too many calls or for the consent ends this account's calls.
                    var stopped = false;
                    async Task<string?> Ask(string request, string path, int page)
                    {
                        json.WriteStartObject();
                        json.WriteString("request", request);
                        json.WriteNumber("page", page);
                        string? next = null;
                        try
                        {
                            var answer = await api.Raw($"accounts/{Uri.EscapeDataString(uid)}/{path}", ct);
                            json.WriteNumber("status", answer.Status);
                            json.WritePropertyName("body");
                            var body = Parsed(answer.Body);
                            // The bank's text goes in as it came, not parsed and written again.
                            if (body == null) json.WriteStringValue(answer.Body);
                            else json.WriteRawValue(answer.Body, skipInputValidation: true);
                            using (body)
                            {
                                var root = body?.RootElement.ValueKind == JsonValueKind.Object ? body.RootElement : (JsonElement?)null;
                                string? Text(string name) => root is { } o && o.TryGetProperty(name, out var value)
                                    && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                                if (answer.Status is >= 200 and < 300) { answered = true; next = Text("continuation_key"); }
                                else
                                {
                                    var error = new BankApiException(answer.Status, Text("error"));
                                    Report(error);
                                    if (error.NeedsConsent) { expired = true; stopped = true; }
                                    else if (BankStore.Problem(error) == Refreshed.Limited) { limited = true; stopped = true; }
                                    else failed = true;
                                }
                            }
                        }
                        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or OperationCanceledException)
                        {
                            Report(e);
                            failed = true;
                            json.WriteString("problem", "no answer");
                        }
                        json.WriteEndObject();
                        return next;
                    }
                    await Ask("balances", "balances", 1);
                    foreach (var status in RawStatuses)
                    {
                        if (stopped) break;
                        var query = $"transactions?date_from={from:yyyy-MM-dd}" + (status == null ? "" : "&transaction_status=" + status);
                        string? next = null;
                        var page = 0;
                        do
                        {
                            next = await Ask(query, query + (next == null ? "" : "&continuation_key=" + Uri.EscapeDataString(next)), ++page);
                        } while (!string.IsNullOrEmpty(next) && !stopped && page < RawPages);
                    }
                    json.WriteEndArray();
                    json.WriteEndObject();
                }
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        return answered ? new(buffer.ToArray(), Refreshed.Done)
            : new(null, limited ? Refreshed.Limited : expired ? Refreshed.Expired : failed ? Refreshed.Failed : Refreshed.Refused);
    }

    static JsonDocument? Parsed(string body)
    {
        try { return JsonDocument.Parse(body); }
        catch (JsonException) { return null; }
    }
}
