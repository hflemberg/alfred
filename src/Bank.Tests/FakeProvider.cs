using System.Net;
using System.Text.Json;

// Synthetic stand-in for the provider. Never contacts the network.
public sealed class FakeProvider : HttpMessageHandler
{
    public bool Expired, Partial, Newer;
    // What the data calls answer instead of data.
    public int Refusal;
    // The names and values of the browser headers of the last data call.
    public Dictionary<string,string> Present = [];
    public List<string> Requests = [];
    int sessions;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
    {
        if (req.Headers.Authorization?.Scheme != "Bearer") throw new Exception();
        var path = req.RequestUri!.AbsolutePath;
        Requests.Add(req.RequestUri.PathAndQuery);
        var body = req.Content == null ? default : JsonSerializer.Deserialize<JsonElement>(await req.Content.ReadAsStringAsync(token));
        if (path == "/sessions" && body.GetProperty("code").GetString() == "demo") { Expired = false; sessions++; }
        var uid = "secret-uid-" + sessions;
        if (path.StartsWith("/accounts/", StringComparison.Ordinal))
        {
            Present = req.Headers.Where(h => h.Key.StartsWith("Psu-", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(h => h.Key, h => string.Join(", ", h.Value));
            if (Refusal != 0) return new HttpResponseMessage((HttpStatusCode)Refusal)
                {Content = JsonContent.Create(new {error = Refusal == 429 ? "ASPSP_RATE_LIMIT_EXCEEDED" : "WRONG_REQUEST_PARAMETERS"})};
        }
        // A status filter: one reserved card purchase, and the bank does not take HOLD.
        if (path.StartsWith("/accounts/", StringComparison.Ordinal) && req.RequestUri.Query.Contains("transaction_status="))
            return req.RequestUri.Query.Contains("transaction_status=PDNG")
                ? Json(HttpStatusCode.OK, "{\"transactions\":[{\"status\":\"PDNG\", \"transaction_amount\":{\"amount\":\"42.50\",\"currency\":\"DKK\"}, \"note\":\"Reserveret k\\u00f8b\"}]}")
                : Json(HttpStatusCode.UnprocessableEntity, "{\"error\":\"WRONG_REQUEST_PARAMETERS\"}");
        // Partial: one row arrives in another currency.
        var other = new {entry_reference="secret-ref-3", status="BOOK", booking_date="2026-01-03", remittance_information=new[]{"Udenlandsk"}, credit_debit_indicator="DBIT", transaction_amount=new{amount="5.00", currency="EUR"}};
        var more = req.RequestUri.Query.Contains("continuation_key=next");
        object response = path switch {
            "/aspsps" => new { aspsps = new[]{new {name="Testbank", country="DK", maximum_consent_validity=15552000}} },
            "/auth" => new { url="https://enablebanking.com/mock?state="+body.GetProperty("state").GetString() },
            "/sessions" when body.GetProperty("code").GetString()=="demo" => new {
                session_id = "secret-session-" + sessions,
                accounts = new[]{ new {uid, identification_hash="secret-hash", name="Budget <Test>", currency="DKK"} } },
            _ when path == "/sessions/secret-session-" + sessions => new { status = Expired ? "EXPIRED" : "AUTHORIZED" },
            _ when path == $"/accounts/{uid}/details" => new { account_id = new { iban="DK0000000000000001" } },
            _ when path == $"/accounts/{uid}/balances" => new { balances = new[]{ new {balance_type="CLBD", balance_amount=new {amount="1000.20", currency="DKK"}}} },
            _ when path == $"/accounts/{uid}/transactions" && !more => new { continuation_key = "next", transactions = new object[]{
                new {entry_reference="secret-ref-1", status="BOOK", booking_date="2026-01-02", remittance_information=new[]{"Testbutik"}, credit_debit_indicator="DBIT", transaction_amount=new{amount="12.34", currency="DKK"}}}},
            _ when path == $"/accounts/{uid}/transactions" => new { transactions = new object[]{
                new {status="BOOK", booking_date="2026-01-03", remittance_information=new[]{"Side to"}, credit_debit_indicator="DBIT", transaction_amount=new{amount="99.50", currency="DKK"}}}.Concat(Partial ? new object[]{other} : [])
                .Concat(Newer ? new object[]{new {entry_reference="secret-ref-4", status="BOOK", booking_date="2026-01-04", remittance_information=new[]{"Ny butik"}, credit_debit_indicator="DBIT", transaction_amount=new{amount="7.00", currency="DKK"}}} : []).ToArray()},
            _ => throw new Exception()
        };
        return new HttpResponseMessage(HttpStatusCode.OK){Content=JsonContent.Create(response)};
    }

    static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) {Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")};
}
