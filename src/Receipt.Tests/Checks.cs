using System.Net;
using Microsoft.EntityFrameworkCore;

static class Checks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Receipt check failed: " + check); }

    public static async Task Run(HttpClient client, IDbContextFactory<AlfredDb> factory, ReceiptPipeline pipeline,
        DocumentAnalyzer analyzer, ReceiptOptions options, FakeDrive drive, FakeAnalyzer azure, Logs logs, Func<Task> reset)
    {
        AlfredDb Db() => factory.CreateDbContext();
        async Task<long> Id(string key)
        {
            await using var db = Db();
            return (await db.ReceiptImages.SingleAsync(i => i.FileId == "secret-file-" + key && i.IsCurrent)).ReceiptImageId;
        }
        async Task<string> StatusOf(string key)
        {
            await using var db = Db();
            return (await db.ReceiptImages.SingleAsync(i => i.FileId == "secret-file-" + key && i.IsCurrent)).Status;
        }
        async Task<HttpResponseMessage> Send(long id, bool confirmed = true) => await client.PostAsync($"/kvitteringer/{id}/analyze",
            new FormUrlEncodedContent(confirmed ? [new("confirm", "yes")] : []));

        // Reading is off unless the owner sets the server setting.
        Require(!new ReceiptOptions().Enabled);
        IConfiguration Config(params (string Key, string Value)[] values) => new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value)).Build();
        Require(!ReceiptOptions.From(Config()).Enabled);
        Require(!ReceiptOptions.From(Config(("ALFRED_RECEIPT_ANALYSIS", "true"))).Enabled);
        Require(ReceiptOptions.From(Config(("ALFRED_RECEIPT_ANALYSIS", "enabled"))).Enabled);
        Require(ReceiptOptions.From(Config(("ALFRED_RECEIPT_MONTHLY_LIMIT", "9000"))).MonthlyLimit == 500);
        Require(DocumentAnalyzer.ValidEndpoint(FakeAnalyzer.Endpoint));
        Require(!DocumentAnalyzer.ValidEndpoint("https://other.invalid/") && !DocumentAnalyzer.ValidEndpoint(null));

        // The app identity has data roles only. The sequence default must still work through ownership chaining.
        await using (var db = Db())
        {
            await db.Database.OpenConnectionAsync();
            await db.Database.ExecuteSqlRawAsync("CREATE USER [app] WITHOUT LOGIN;" + DataSetup.Access("[app]"));
            await db.Database.ExecuteSqlRawAsync("EXECUTE AS USER = 'app';");
            db.Add(new Receipt());
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("REVERT;");
            await db.Receipts.ExecuteDeleteAsync();
        }

        // Import lists every page once, downloads nothing and reads nothing.
        var imported = await client.PostAsync("/kvitteringer/import", null);
        Require(imported.StatusCode == HttpStatusCode.OK);
        await client.PostAsync("/kvitteringer/import", null);
        await using (var db = Db())
        {
            Require(await db.ReceiptImages.CountAsync() == 3 && await db.SourceConnections.CountAsync() == 1);
            // The setting holds only a folder the owner has chosen.
            Require((await db.ReceiptSettings.SingleAsync()).FolderId == "");
        }
        Require(!drive.Requests.Any(r => r.Contains("alt=media")) && azure.Requests.Count == 0);

        // Switched off: the direct request is refused and nothing leaves.
        var a = await Id("a");
        var off = await Send(a);
        Require(off.StatusCode == HttpStatusCode.Conflict && azure.Requests.Count == 0 && !drive.Requests.Any(r => r.Contains("alt=media")));
        Require(await StatusOf("a") == "Pending");

        options.Enabled = true;
        Require((await Send(a, confirmed: false)).StatusCode == HttpStatusCode.BadRequest && azure.Requests.Count == 0);

        // One confirmed action reads one image, stores it and removes the Azure copy of the result.
        Require((await Send(a)).StatusCode == HttpStatusCode.OK);
        Require(azure.Submitted == 1 && azure.Requests.Count(r => r.StartsWith("DELETE")) == 1);
        await using (var db = Db())
        {
            var raw = await db.ImageExtractions.SingleAsync();
            Require(raw.RawJson.Contains("Testkøbmanden") || raw.RawJson.Contains("Testk\\u00F8bmanden"));
            Require(raw.EngineVersion == "prebuilt-receipt 2024-11-30" && raw.Confidence == 0.95m);
            var reading = await db.ReceiptExtractions.SingleAsync();
            Require(reading is { Merchant: "Testkøbmanden", Total: 37.50m, Currency: "DKK", ReviewState: "Pending" });
            Require(reading.PurchaseDate == new DateOnly(2026, 1, 2));
            var receipt = await db.Receipts.SingleAsync();
            // A complete reading that adds up is accepted automatically. No posting fits, so no bank link.
            Require(receipt is { GroupingState: "Auto", CurrentExtractionId: not null, PostingId: null });
            Require(await db.ReceiptLines.CountAsync() == 2 && await db.ExtractionInputs.CountAsync() == 1);
            Require((await db.ReceiptImages.SingleAsync(i => i.ReceiptImageId == a)) is { Status: "Read", Position: 1 });
        }
        Require((await Send(a)).StatusCode == HttpStatusCode.Conflict && azure.Submitted == 1);

        // A replaced file keeps the old evidence, suspends the old receipt and needs a new confirmed reading.
        drive.Files[0] = FakeDrive.Image("a", "Nyt navn.png", "2");
        drive.Files[1] = drive.Files[1] with { Name = "Omdøbt.png" };
        await client.PostAsync("/kvitteringer/import", null);
        await using (var db = Db())
        {
            Require(await db.ReceiptImages.CountAsync() == 4 && await db.ReceiptImages.CountAsync(i => i.IsCurrent) == 3);
            Require(await db.ImageExtractions.CountAsync() == 1);
            Require(await db.Receipts.SingleAsync() is { GroupingRevision: 2, GroupingState: "Pending", CurrentExtractionId: null, PostingId: null });
            Require(await db.ReceiptImages.AnyAsync(i => i.FileName == "Omdøbt.png" && i.Status == "Pending"));
        }

        // Changed, unreadable and oversized PDF files are never submitted and use no quota.
        await reset(); options.Enabled = true;
        drive.Files.Add(FakeDrive.Raw("g", "Ødelagt.png", "image/png", [1, 2, 3]));
        var oversized = new byte[4_000_001];
        "%PDF-1.7"u8.CopyTo(oversized);
        drive.Files.Add(FakeDrive.Raw("big", "Stor.pdf", "application/pdf", oversized));
        await client.PostAsync("/kvitteringer/import", null);
        Require((await Send(await Id("g"))).StatusCode == HttpStatusCode.UnprocessableEntity);
        Require((await Send(await Id("big"))).StatusCode == HttpStatusCode.UnprocessableEntity);
        drive.Files[0] = drive.Files[0] with { Bytes = [1, 2, 3] };
        Require((await Send(await Id("a"))).StatusCode == HttpStatusCode.Conflict);
        await using (var db = Db()) Require(await db.ReceiptSubmissions.CountAsync() == 0);
        Require(azure.Requests.Count == 0 && await StatusOf("a") == "Pending");

        // A failed reading stores nothing and can be sent again.
        await reset(); options.Enabled = true;
        await client.PostAsync("/kvitteringer/import", null);
        azure.FailNext = 1;
        Require((await Send(await Id("a"))).StatusCode == HttpStatusCode.BadGateway && await StatusOf("a") == "Failed");
        await using (var db = Db()) Require(await db.ImageExtractions.CountAsync() == 0 && await db.Receipts.CountAsync() == 0);
        Require(azure.Requests.Count(r => r.StartsWith("DELETE")) == 1);
        Require((await Send(await Id("a"))).StatusCode == HttpStatusCode.OK && await StatusOf("a") == "Read");

        // A result that Azure does not delete is logged without receipt data. The reading is still stored.
        await reset(); options.Enabled = true;
        await client.PostAsync("/kvitteringer/import", null);
        logs.Lines.Clear();
        Require((await Send(await Id("a"))).StatusCode == HttpStatusCode.OK);
        Require(!logs.Lines.Any(l => l.Contains("deletion")));
        foreach (var (key, status, throws, expected) in new[] {
            ("b", HttpStatusCode.InternalServerError, false, "Receipt result deletion failed 500"),
            ("c", HttpStatusCode.TooManyRequests, false, "Receipt result deletion failed 429") })
        {
            azure.DeleteStatus = status; azure.DeleteThrows = throws; logs.Lines.Clear();
            Require((await Send(await Id(key))).StatusCode == HttpStatusCode.OK && await StatusOf(key) == "Read");
            Require(logs.Lines.Count(l => l == expected) == 1);
        }
        await reset(); options.Enabled = true;
        await client.PostAsync("/kvitteringer/import", null);
        azure.DeleteThrows = true; logs.Lines.Clear();
        Require((await Send(await Id("a"))).StatusCode == HttpStatusCode.OK);
        Require(logs.Lines.Count(l => l == "Receipt result deletion failed HttpRequestException") == 1);
        Require(!logs.Lines.Any(l => l.Contains("secret-") || l.Contains("http") || l.Contains("Testk")));

        // Missing values stay empty. Several receipts in one photo give no fields.
        Require((await Send(await Id("c"))).StatusCode == HttpStatusCode.OK);
        azure.Documents = 2;
        Require((await Send(await Id("b"))).StatusCode == HttpStatusCode.OK);
        await using (var db = Db())
        {
            Require(await db.ReceiptExtractions.CountAsync(e => e.Total == null && e.Merchant == null) == 2);
            Require(await db.ReceiptLines.AnyAsync(l => l.OriginalText == "Ulæselig vare" && l.Amount == null));
        }

        // Throttling on submit stops further calls until the requested time. Polling waits and continues.
        await reset(); options.Enabled = true;
        await client.PostAsync("/kvitteringer/import", null);
        azure.ThrottleNext = 1;
        Require((await Send(await Id("a"))).StatusCode == HttpStatusCode.TooManyRequests && await StatusOf("a") == "Pending");
        var calls = azure.Requests.Count;
        Require((await Send(await Id("b"))).StatusCode == HttpStatusCode.TooManyRequests && azure.Requests.Count == calls);
        // Neither the throttled call nor the one refused during the pause counts toward the monthly limit.
        await using (var db = Db()) Require(await db.ReceiptSubmissions.CountAsync() == 0);
        analyzer.Resume();
        azure.ThrottlePoll = 2;
        Require((await Send(await Id("a"))).StatusCode == HttpStatusCode.OK);

        // The monthly limit is counted in the database.
        await using (var db = Db()) options.MonthlyLimit = await db.ReceiptSubmissions.CountAsync();
        calls = azure.Requests.Count;
        Require((await Send(await Id("b"))).StatusCode == HttpStatusCode.TooManyRequests && azure.Requests.Count == calls);
        Require(await StatusOf("b") == "Pending");
        options.MonthlyLimit = 450;

        // Two simultaneous confirmations submit once.
        calls = azure.Submitted;
        var b = await Id("b");
        var both = await Task.WhenAll(pipeline.Analyze(b, default), pipeline.Analyze(b, default));
        Require(azure.Submitted == calls + 1 && both.Count(r => r == AnalyzeOutcome.Done) == 1);

        // A result address on another host is refused before the token is sent there.
        azure.ForeignOperation = true;
        Require((await Send(await Id("c"))).StatusCode == HttpStatusCode.BadGateway);

        // Images are served through internal IDs only, and pages and logs carry no provider data.
        var image = await client.GetAsync("/kvitteringer/billeder/" + b);
        Require(image.StatusCode == HttpStatusCode.OK && image.Content.Headers.ContentType?.MediaType == "image/png");
        Require((await client.GetAsync("/kvitteringer/billeder/999999")).StatusCode == HttpStatusCode.NotFound);
        var pages = await client.GetStringAsync("/kvitteringer") + await client.GetStringAsync("/kvitteringer/" + b);
        var log = string.Join("\n", logs.Lines);
        Require(!pages.Contains("secret-") && !log.Contains("secret-") && !log.Contains("Testk") && !log.Contains("Syntetisk"));
        Require(log.Contains("AnalyzerException"));
    }
}
