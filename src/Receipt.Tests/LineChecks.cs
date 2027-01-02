using System.Net;
using Microsoft.EntityFrameworkCore;

// Quantity and unit price on item lines, and renaming a store on the receipts shown.
public static class LineChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Line check failed: " + check); }

    public static async Task Run(HttpClient client, IDbContextFactory<AlfredDb> factory, ReceiptPipeline pipeline,
        ReceiptOptions options, FakeDrive drive, Func<Task> reset)
    {
        // The rules of the design: what is stated counts, otherwise one unit at the line's amount.
        static bool Is(decimal? amount, decimal? quantity, decimal? price, decimal count, decimal? each) =>
            LineUnits.Of(amount, quantity, price) == (count, each);
        Require(Is(19.95m, 3, null, 3, 6.65m) && Is(14, null, 7, 2, 7) && Is(22.5m, null, 9, 1, 22.5m));
        Require(Is(22, 0.815m, 26.99m, 0.815m, 26.99m) && Is(-10, null, null, 1, -10) && Is(3, 2, 1.5m, 2, 1.5m));
        Require(Is(null, null, null, 1, null) && Is(5, 0, null, 1, 5));

        async Task<long> Id(string name)
        {
            await using var db = await factory.CreateDbContextAsync();
            return (await db.ReceiptImages.SingleAsync(i => i.FileName == name && i.IsCurrent)).ReceiptImageId;
        }
        async Task<(long Id, string? Merchant, string State, int Versions, List<ReceiptLine> Lines, string Json, long? Posting)> State(long image)
        {
            await using var db = await factory.CreateDbContextAsync();
            var id = (await db.ReceiptImages.SingleAsync(i => i.ReceiptImageId == image)).ReceiptId!.Value;
            var receipt = await db.Receipts.SingleAsync(r => r.ReceiptId == id);
            var latest = await db.ReceiptExtractions.Where(e => e.ReceiptId == id).OrderByDescending(e => e.ExtractionId).FirstAsync();
            return (id, latest.Merchant, receipt.GroupingState, await db.ReceiptExtractions.CountAsync(e => e.ReceiptId == id),
                await db.ReceiptLines.Where(l => l.ExtractionId == latest.ExtractionId).OrderBy(l => l.Position).ToListAsync(), latest.MergedJson, receipt.PostingId);
        }
        async Task<(HttpStatusCode Status, string Text)> Post(string path, params (string, string)[] fields)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path)
            { Content = new FormUrlEncodedContent(fields.Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2))) };
            request.Headers.Add("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
            using var response = await client.SendAsync(request);
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }
        async Task Approve(long image, string merchant, params EditLine[] lines)
        {
            var draft = (await pipeline.Draft(image, default))!;
            Require(await pipeline.Approve(image, draft.Revision,
                new ReceiptEdit(merchant, new(2026, 1, 2), lines.Sum(l => l.Amount), "DKK", null, [.. lines]), default) == EditOutcome.Done);
        }

        await reset();
        await pipeline.Import(default);
        var (a, b, c) = (await Id("Syntetisk 01.png"), await Id("Syntetisk 02.png"), await Id("Syntetisk 03.png"));
        await Approve(a, "Bageren", new EditLine(-1, "Ris", null, 19.95m), new EditLine(-1, "Pant", null, 3));
        await Approve(b, "Bageren", new EditLine(-1, "Brød", null, 30));
        await Approve(c, "Kiosken", new EditLine(-1, "Avis", null, 20));
        var receipt = await State(a);
        // As a reading stores them: a quantity on one line, a unit price on the other.
        await using (var db = await factory.CreateDbContextAsync())
        {
            var ids = receipt.Lines.Select(l => l.ReceiptLineId).ToList();
            await db.ReceiptLines.Where(l => l.ReceiptLineId == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(l => l.Quantity, 3m));
            await db.ReceiptLines.Where(l => l.ReceiptLineId == ids[1]).ExecuteUpdateAsync(u => u.SetProperty(l => l.UnitPrice, 1.5m));
        }

        // The page fills both from what is stored, without reading anything again.
        var page = await client.GetStringAsync($"/kvitteringer/r/{receipt.Id}");
        Require(page.Contains(">Antal</th>") && page.Contains(">Stk. pris</th>"));
        Require(page.Contains("name=\"quantity\" inputmode=\"decimal\" placeholder=\"1\" value=\"3\"") && page.Contains("value=\"6,65\""));
        Require(page.Contains("value=\"2\"") && page.Contains("value=\"1,50\""));

        var view = (await pipeline.View(receipt.Id, default))!;
        (string, string)[] Form(int revision, string firstName, string firstAmount, string quantity, string price) =>
        [
            ("revision", revision.ToString()), ("merchant", "Bageren"), ("date", "02-01-2026"), ("total", "22,95"), ("currency", "DKK"),
            ("comment", ""), ("match", ""), ("saved-match", ""),
            ("line", "0"), ("text", firstName), ("note", ""), ("quantity", quantity), ("price", price), ("amount", firstAmount),
            ("line", "1"), ("text", "Pant"), ("note", ""), ("quantity", "2"), ("price", "1,50"), ("amount", "3,00")
        ];
        // Saving what the page shows changes nothing.
        var before = await State(a);
        Require((await Post($"/kvitteringer/r/{receipt.Id}/save", Form(view.Revision, "Ris", "19,95", "3", "6,65"))).Status == HttpStatusCode.OK);
        var after = await State(a);
        Require(after.Versions == before.Versions && after.Lines[0].UnitPrice == null && after.Lines[1].Quantity == null);

        // A changed name and amount keep the unit price.
        view = (await pipeline.View(receipt.Id, default))!;
        Require((await Post($"/kvitteringer/r/{receipt.Id}/save", Form(view.Revision, "Jasminris", "21,00", "3", "6,65"))).Status == HttpStatusCode.OK);
        after = await State(a);
        Require(after.Lines[0] is { OriginalText: "Jasminris", Amount: 21, Quantity: 3, UnitPrice: 6.65m });
        Require(LineUnits.Of(after.Lines[1].Amount, after.Lines[1].Quantity, after.Lines[1].UnitPrice) == (2, 1.5m) && after.Lines[1].UnitPrice == 1.5m);

        // A weight with three decimals, and an emptied price that is filled again.
        view = (await pipeline.View(receipt.Id, default))!;
        Require((await Post($"/kvitteringer/r/{receipt.Id}/save", Form(view.Revision, "Jasminris", "21,00", "0,452", ""))).Status == HttpStatusCode.OK);
        Require((await State(a)).Lines[0] is { Quantity: 0.452m, UnitPrice: 46.46m, Amount: 21 });

        // What cannot be a quantity or a price saves nothing.
        view = (await pipeline.View(receipt.Id, default))!;
        before = await State(a);
        foreach (var (quantity, price) in new[] { ("0", "1,00"), ("to", "1,00"), ("1,2345", "1,00"), ("1", "x") })
            Require((await Post($"/kvitteringer/r/{receipt.Id}/save", Form(view.Revision, "Jasminris", "21,00", quantity, price))).Status == HttpStatusCode.BadRequest);
        Require((await State(a)).Versions == before.Versions);

        // Renaming: only the receipts sent and carrying exactly that name.
        var list = await client.GetStringAsync("/kvitteringer");
        Require(list.Contains("id=\"store-rename\"") && list.Contains("data-store=\"Bageren\"") && list.Contains("id=\"picture-dialog\""));
        var (one, two, three) = (await State(a), await State(b), await State(c));
        var renamed = await Post("/kvitteringer/omdoeb", ("from", "Bageren"), ("to", "  Byens Bager "), ("id", one.Id.ToString()), ("id", three.Id.ToString()));
        Require(renamed.Status == HttpStatusCode.OK && renamed.Text.Contains("data-store=\"Byens Bager\""));
        var (first, second, third) = (await State(a), await State(b), await State(c));
        Require(first.Merchant == "Byens Bager" && second.Merchant == "Bageren" && third.Merchant == "Kiosken" && third.Versions == three.Versions);
        Require(first.State == one.State && first.Lines.Select(l => (l.OriginalText, l.Amount, l.Quantity, l.UnitPrice))
            .SequenceEqual(one.Lines.Select(l => (l.OriginalText, l.Amount, l.Quantity, l.UnitPrice))));
        foreach (var empty in new[] { "   ", new string('x', 401) })
            Require((await Post("/kvitteringer/omdoeb", ("from", "Bageren"), ("to", empty), ("id", two.Id.ToString()))).Status == HttpStatusCode.BadRequest);

        // A receipt nobody approved keeps what it is: not checked and still automatic. A new reading keeps the new name.
        await reset(); options.Enabled = true;
        await pipeline.RunAutomatic(default);
        a = await Id("Syntetisk 01.png");
        var read = await State(a);
        Require(read.Merchant != null && read.State != "Owner");
        Require(await pipeline.Rename([read.Id], read.Merchant!, "Nyt navn", default) == 1);
        var now = await State(a);
        Require(now.Merchant == "Nyt navn" && now.State == read.State && !now.Json.Contains("\"Checked\":true") && !now.Json.Contains("\"TotalTyped\":true"));
        var at = drive.Files.FindIndex(f => f.Id == "secret-file-a");
        drive.Files[at] = drive.Files[at] with { Revision = "secret-rev-new" };
        await pipeline.RunAutomatic(default);
        var replaced = await Id("Syntetisk 01.png");
        Require((await State(replaced)).Merchant == "Nyt navn");
        Console.WriteLine("Quantity, unit price and store rename checks passed.");
    }
}
