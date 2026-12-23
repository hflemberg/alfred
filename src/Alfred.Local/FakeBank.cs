using System.Globalization;
using System.Text.Json.Nodes;

// Synthetic stand-in for Enable Banking. Never contacts the network.
sealed class FakeBank : HttpMessageHandler
{
    static readonly (string Uid, string Name, decimal Balance)[] Accounts =
    [
        ("main", "Lønkonto", 18450.25m), ("budget", "Budgetkonto", 6320.00m), ("saving", "Opsparing", 45000.00m)
    ];

    // Recent everyday postings, dated from today.
    static readonly (string Account, int DaysAgo, decimal Amount, string Text)[] Recent =
    [
        ("main", 1, -184.50m, "Testkøbmanden"), ("main", 2, -45.00m, "Prøvebageren"), ("main", 4, -399.00m, "Testforsikring"),
        ("main", 6, -219.95m, "Prøvecafeen"), ("main", 9, 32000.00m, "Løn (syntetisk)"), ("main", 12, -612.30m, "Testmarkedet"),
        ("main", 35, 32000.00m, "Løn (syntetisk)"), ("main", 40, -1250.00m, "Testværkstedet"),
        ("budget", 3, -8200.00m, "Husleje (syntetisk)"), ("budget", 5, -640.00m, "El og varme (syntetisk)"),
        ("budget", 8, 9000.00m, "Overførsel fra Lønkonto"), ("budget", 33, -8200.00m, "Husleje (syntetisk)"),
        ("saving", 8, 2000.00m, "Fast opsparing"), ("saving", 38, 2000.00m, "Fast opsparing")
    ];

    // The postings the synthetic receipts are matched with, on the dates the receipts show.
    static readonly (string Account, string Date, decimal Amount, string Text)[] ForReceipts =
    [
        ("main", "2026-01-02", -37.50m, "Testkøbmanden"), ("main", "2026-01-03", -100.00m, "Prøvebageren"),
        ("main", "2026-01-06", -65.00m, "Testmarkedet")
    ];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var parts = req.RequestUri!.AbsolutePath.Trim('/').Split('/');
        var uid = parts.Length == 3 ? parts[1] : "";
        object answer = parts[^1] switch
        {
            "aspsps" => new { aspsps = new[] { new { name = "Testbank", country = "DK", maximum_consent_validity = 15552000 } } },
            "balances" => new { balances = new[] { new { balance_type = "CLBD", balance_amount = Money(Accounts.Single(a => a.Uid == uid).Balance) } } },
            "transactions" => new { transactions = Postings(uid) },
            _ when parts[0] == "sessions" => new { status = "AUTHORIZED" },
            _ => throw new InvalidOperationException("Not part of the local bank")
        };
        return Task.FromResult(new HttpResponseMessage { Content = JsonContent.Create(answer) });
    }

    public static JsonNode Consent() => System.Text.Json.JsonSerializer.SerializeToNode(new
    {
        session_id = "local-session",
        accounts = Accounts.Select(a => new { uid = a.Uid, identification_hash = "local-" + a.Uid, product = a.Name, currency = "DKK" })
    })!;

    static object Money(decimal amount) => new { amount = Math.Abs(amount).ToString(CultureInfo.InvariantCulture), currency = "DKK" };

    static object[] Postings(string account) => Recent.Where(p => p.Account == account)
        .Select(p => (Date: DateTime.Today.AddDays(-p.DaysAgo).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), p.Amount, p.Text))
        .Concat(ForReceipts.Where(p => p.Account == account).Select(p => (p.Date, p.Amount, p.Text)))
        .Select((p, i) => (object)new
        {
            entry_reference = $"local-{account}-{i}", status = "BOOK", booking_date = p.Date, remittance_information = new[] { p.Text },
            credit_debit_indicator = p.Amount < 0 ? "DBIT" : "CRDT", transaction_amount = Money(p.Amount)
        }).ToArray();
}
