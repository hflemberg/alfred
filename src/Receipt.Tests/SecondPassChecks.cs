using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

// The second reading pass, cash rounding, rival claimants and receipts in another currency. All synthetic.
public static class SecondPassChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string check = "")
    { if (!result) throw new Exception("Second pass check failed: " + check); }

    static List<decimal?>? Amounts(decimal total, string currency, double slope, params (string, int)[][] rows) =>
        SecondPass.Read(JsonSerializer.Serialize(new { pages = FakeAnalyzer.Pages(slope, rows) }), total, currency)?.Select(l => l.Amount).ToList();

    public static void Pure()
    {
        // The weekday leads, and the year is named only outside the current one.
        Require(Shell.Weekday(new(2026, 1, 6)) == "tirs 6. jan." && Shell.Weekday(new(2025, 12, 20)) == "lør 20. dec. 2025");
        static bool Are(List<decimal?>? found, params decimal[] wanted) => found != null && found.SequenceEqual(wanted.Select(a => (decimal?)a));
        // Only the right-hand column counts, also on a tilted picture, and the product names the discounted line.
        foreach (var slope in new[] { 0, 0.08 }) Require(Are(Amounts(55m, "DKK", slope, FakeAnalyzer.TwoColumns), 25m, 30m));
        var lines = SecondPass.Read(JsonSerializer.Serialize(new { pages = FakeAnalyzer.Pages(0, FakeAnalyzer.TwoColumns) }), 55m, "DKK")!;
        Require(lines[0].Text == "Juice" && lines[1].Text == "Bolle");
        // A discount in the right column counts against, with the minus after the number.
        Require(Are(Amounts(15.45m, "DKK", 0, [("Ris", 100), ("18,95", 420)], [("Kort", 100), ("3,50-", 420)], [("TOTAL", 100), ("15,45", 420)]), 18.95m, -3.5m));
        // Numbers without decimals are amounts when the total is printed so.
        Require(Are(Amounts(115m, "DKK", 0, [("1 Skål", 120), ("100", 420)], [("1 Avocado", 120), ("15", 420)], [("Total DKK", 120), ("115", 420)]), 100m, 15m));
        // Items follow the column headings, and a zero at the end of a row of amounts sums a column.
        Require(Are(Amounts(205m, "DKK", 0, [("Dato Beløb", 150)], [("Side", 100), ("205,00", 420)], [("Vare Antal Beløb", 200)],
            [("Passage", 150), ("205,00", 420)], [("Valuta", 100), ("41,00", 300), ("0,00", 420)], [("Betalt", 100), ("205,00", 420)]), 205m));
        // Cash is rounded to 50 øre, in kroner only, and never by more than 0.25.
        (string, int)[] pill = [("Vitamin", 120), ("125,40", 420)];
        Require(Are(Amounts(125.5m, "DKK", 0, pill, [("At betale", 120), ("125,50", 420)]), 125.4m));
        Require(Amounts(125.5m, "EUR", 0, pill, [("At betale", 120), ("125,50", 420)]) == null);
        Require(Amounts(125.52m, "DKK", 0, pill, [("At betale", 120), ("125,52", 420)]) == null);
        Require(Amounts(126m, "DKK", 0, pill, [("At betale", 120), ("126,00", 420)]) == null);
        Require(ReceiptMatching.Exact([125.4m], 125.5m, "DKK") == 125.4m && ReceiptMatching.Exact([125.5m], 125.5m, null) == null);
        // Nothing is left out to reach the total, and without a stated total nothing is read.
        Require(Amounts(30m, "DKK", 0, [("Te", 100), ("10,00", 420)], [("Ost", 100), ("20,00", 420)], [("Pose", 100), ("5,00", 420)], [("TOTAL", 100), ("30,00", 420)]) == null);
        Require(Amounts(10m, "DKK", 0, [("Te", 100), ("10,00", 420)], [("Kontant", 100), ("10,00", 420)]) == null);
        Require(SecondPass.Read("{}", 10m, "DKK") == null && SecondPass.Read("not json", 10m, "DKK") == null);
    }

    public static async Task Run(IDbContextFactory<AlfredDb> factory, ReceiptPipeline pipeline, ReceiptOptions options,
        FakeDrive drive, FakeAnalyzer azure, Func<Task> reset)
    {
        AlfredDb Db() => factory.CreateDbContext();
        async Task Start(params (string Key, string Name)[] files)
        {
            await reset(); options.Enabled = true;
            drive.Files = [.. files.Select(f => FakeDrive.Image(f.Key, f.Name))];
        }
        async Task<long> Posting(decimal amount, int day = 4, string text = "PROEVEBAGEREN TESTBY")
        {
            await using var db = Db();
            var account = await db.Accounts.FirstOrDefaultAsync();
            if (account == null) db.Add(account = new Account { Name = "Syntetisk konto" });
            await db.SaveChangesAsync();
            var posting = new Posting { AccountId = account.AccountId, Amount = amount, BookingDate = new(2026, 1, day), Description = text };
            db.Add(posting);
            await db.SaveChangesAsync();
            return posting.PostingId;
        }
        async Task<Receipt> Of(string key)
        {
            await using var db = Db();
            var image = await db.ReceiptImages.SingleAsync(i => i.FileId == "secret-file-" + key && i.IsCurrent);
            return await db.Receipts.SingleAsync(r => r.ReceiptId == image.ReceiptId);
        }
        async Task<ReceiptView> View(string key) => (await pipeline.View((await Of(key)).ReceiptId, default))!;
        // As if the reading was stored before the app could read its words.
        async Task Words(bool stored)
        {
            await using var db = Db();
            foreach (var reading in await db.ImageExtractions.ToListAsync())
                reading.RawJson = stored ? reading.RawJson.Replace("\"unread\"", "\"pages\"") : reading.RawJson.Replace("\"pages\"", "\"unread\"");
            await db.SaveChangesAsync();
        }
        async Task HeldBefore()
        {
            await Start(("columns", "Bon.png"));
            await pipeline.Import(default);
            await using (var db = Db()) { var image = await db.ReceiptImages.SingleAsync(); Require(await pipeline.Analyze(image.ReceiptImageId, default) == AnalyzeOutcome.Done); }
        }

        // A reading with layout that adds up is a receipt at once, with the lines of the second pass.
        await Start(("columns", "Bon.png"));
        var posting = await Posting(-55m, 10, "ANDEN TEKST");
        await pipeline.RunAutomatic(default);
        var view = await View("columns");
        Require((await Of("columns")).PostingId == posting && view.Summary is { Review: false, ShownTotal: 55m });
        Require(view.Lines.Select(l => (l.Text, l.Amount)).SequenceEqual([("Juice", 25m), ("Bolle", 30m)]));

        // A picture already held takes the second pass from its stored reading, without another send.
        await HeldBefore();
        await Words(false);
        await using (var db = Db())
        {
            // The version written back then has the service's lines.
            var version = await db.ReceiptExtractions.OrderByDescending(e => e.ExtractionId).FirstAsync();
            db.ReceiptLines.RemoveRange(db.ReceiptLines.Where(l => l.ExtractionId == version.ExtractionId));
            db.Add(new ReceiptLine { ExtractionId = version.ExtractionId, Position = 1, OriginalText = "Juice", Amount = 30m });
            var receipt = await db.Receipts.SingleAsync();
            (receipt.GroupingState, receipt.CurrentExtractionId, receipt.Evidence) = ("Pending", null, "{\"Hold\":\"Sum\",\"With\":[]}");
            await db.SaveChangesAsync();
        }
        await Words(true);
        var sent = azure.Submitted;
        await pipeline.Reconcile(default);
        view = await View("columns");
        Require(azure.Submitted == sent && view.Lines.Count == 2 && !view.Summary.Review);
        // Comments, a removed match and further rounds leave it as it is.
        posting = await Posting(-55m, 10);
        await pipeline.Reconcile(default);
        view = await View("columns");
        Require(await pipeline.Save(view.Summary.Id, view.Revision, new ReceiptEdit(view.Summary.Merchant, view.Summary.Date, 55m, "DKK", "Min note",
            null, MatchChanged: true, Posting: null), default) == EditOutcome.Done);
        await pipeline.RunAutomatic(default);
        view = await View("columns");
        Require(view.Comment == "Min note" && view.Linked == null && (await Of("columns")).MatchState == "Rejected");

        // One an earlier version accepted on the bank's word gets its lines and loses the mark. The match stays.
        await HeldBefore();
        await Words(false);
        await using (var db = Db())
        {
            var receipt = await db.Receipts.SingleAsync();
            (receipt.GroupingState, receipt.CurrentExtractionId, receipt.Evidence) = ("Auto",
                await db.ReceiptExtractions.MaxAsync(e => (long?)e.ExtractionId), "{\"Hold\":\"Bank\",\"With\":null,\"Total\":55}");
            await db.SaveChangesAsync();
            var version = await db.ReceiptExtractions.OrderByDescending(e => e.ExtractionId).FirstAsync();
            db.ReceiptLines.RemoveRange(db.ReceiptLines.Where(l => l.ExtractionId == version.ExtractionId));
            db.Add(new ReceiptLine { ExtractionId = version.ExtractionId, Position = 1, OriginalText = "Juice", Amount = 30m });
            await db.SaveChangesAsync();
        }
        posting = await Posting(-55m, 10);
        await pipeline.Reconcile(default);
        Require((await View("columns")).Summary is { Review: true, Matched: true });
        await Words(true);
        await pipeline.Reconcile(default);
        view = await View("columns");
        Require(!view.Summary.Review && view.Lines.Count == 2 && view.Linked!.Id == posting && (await Of("columns")).MatchState == "Auto");

        // Another held reason still holds it.
        await Start(("columns", "Bon.png"));
        azure.Confidence = 0.5;
        await pipeline.RunAutomatic(default);
        Require((await Of("columns")).GroupingState == "Pending");

        // A total rounded for cash does not approve by itself. Once the owner has approved it, the bank may show the
        // rounded total or the line sum, not both at once.
        async Task ApproveRounded()
        {
            await pipeline.RunAutomatic(default);
            Require((await Of("rounded")) is { GroupingState: "Pending", PostingId: null });
            long image;
            await using (var db = Db()) image = (await db.ReceiptImages.SingleAsync(i => i.FileId == "secret-file-rounded" && i.IsCurrent)).ReceiptImageId;
            var page = (await pipeline.Draft(image, default))!;
            Require(await pipeline.Approve(image, page.Revision,
                new ReceiptEdit(page.Summary.Merchant, page.Summary.Date, 125.5m, "DKK", null, null), default) == EditOutcome.Done);
        }
        foreach (var amount in new[] { -125.5m, -125.4m })
        {
            await Start(("rounded", "Apotek.png"));
            posting = await Posting(amount, 9);
            await ApproveRounded();
            view = await View("rounded");
            Require(view.Linked!.Id == posting && view.Summary.Total == 125.5m);
        }
        await Start(("rounded", "Apotek.png"));
        await Posting(-125.5m, 9); posting = await Posting(-125.4m, 9);
        await ApproveRounded();
        view = await View("rounded");
        Require(view.Linked == null && view.Choices.Count == 2);
        Require(await pipeline.Link(view.Summary.Id, view.Revision, posting, default) == EditOutcome.Done);

        // A held picture that fits by date, amount and name is a rival: no new automatic match.
        await Start(("a", "Bon A.png"), ("rival", "Sløret.png"));
        await Posting(-37.5m, 3, "TESTKOEBMANDEN");
        await pipeline.RunAutomatic(default);
        Require((await Of("a")).PostingId == null && (await Of("rival")).GroupingState == "Pending");
        // Another shop's name does not make it one.
        await Start(("a", "Bon A.png"), ("rival", "Sløret.png"));
        posting = await Posting(-37.5m, 3, "SLAGTEREN");
        await pipeline.RunAutomatic(default);
        Require((await Of("a")).PostingId == posting);
        // A match made before the rival arrived stays.
        await Start(("a", "Bon A.png"));
        posting = await Posting(-37.5m, 3, "TESTKOEBMANDEN");
        await pipeline.RunAutomatic(default);
        drive.Files.Add(FakeDrive.Image("rival", "Sløret.png"));
        await pipeline.RunAutomatic(default);
        Require((await Of("a")).PostingId == posting && (await Of("rival")).GroupingState == "Pending");

        // Another currency: matched only by the owner, to kroner of the same sign within a week, whatever the amount.
        await Start(("foreign", "Rejse.png"));
        posting = await Posting(-74.62m, 9, "CAFE UDLAND");
        var back = await Posting(74.62m, 9);
        var late = await Posting(-74.62m, 17);
        await pipeline.RunAutomatic(default);
        view = await View("foreign");
        Require(view.Linked == null && view.Choices.Single().Id == posting);
        Require((await pipeline.Match(posting, default))!.Choices.Single().Currency == "EUR");
        Require((await pipeline.Match(back, default))!.Choices.Count == 0 && (await pipeline.Match(late, default))!.Choices.Count == 0);
        Require((await pipeline.Match(back, default))!.Free.Single().Id == view.Summary.Id);
        Require(await pipeline.Link(view.Summary.Id, view.Revision, back, default) == EditOutcome.Done);
        Require(await pipeline.Link(view.Summary.Id, (await View("foreign")).Revision, posting, default) == EditOutcome.Done);
        await pipeline.RunAutomatic(default);
        Require((await Of("foreign")) is { MatchState: "Manual" });
        // A matched posting is not offered elsewhere.
        Require((await pipeline.Match(posting, default))!.Choices.Count == 0);
    }
}
