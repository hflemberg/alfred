using System.Net;
using Microsoft.EntityFrameworkCore;

// The background round, automatic grouping and matching, and the owner's corrections, against LocalDB.
static class BookChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Receipt book check failed: " + check); }

    public static async Task Run(HttpClient client, IDbContextFactory<AlfredDb> factory, ReceiptPipeline pipeline,
        DocumentAnalyzer analyzer, ReceiptOptions options, FakeDrive drive, FakeAnalyzer azure, Func<Task> reset)
    {
        AlfredDb Db() => factory.CreateDbContext();
        async Task<long> Image(string key)
        {
            await using var db = Db();
            return (await db.ReceiptImages.SingleAsync(i => i.FileId == "secret-file-" + key && i.IsCurrent)).ReceiptImageId;
        }
        async Task<Receipt> Of(string key)
        {
            await using var db = Db();
            var image = await db.ReceiptImages.SingleAsync(i => i.FileId == "secret-file-" + key && i.IsCurrent);
            return await db.Receipts.SingleAsync(r => r.ReceiptId == image.ReceiptId);
        }
        async Task<long> Posting(decimal amount, int day)
        {
            await using var db = Db();
            var account = await db.Accounts.FirstOrDefaultAsync();
            if (account == null)
            {
                db.Add(account = new Account { Name = "Syntetisk konto" });
                await db.SaveChangesAsync();
            }
            var posting = new Posting
            { AccountId = account.AccountId, Amount = amount, BookingDate = new(2026, 1, day), Description = "Syntetisk kortkøb" };
            db.Add(posting);
            await db.SaveChangesAsync();
            return posting.PostingId;
        }
        Task<HttpResponseMessage> Post(string url, params (string Key, object Value)[] form) => client.PostAsync(url,
            new FormUrlEncodedContent(form.Select(f => new KeyValuePair<string, string>(f.Key, f.Value.ToString()!))));

        // With the setting off a round downloads and sends nothing.
        await reset();
        drive.Requests.Clear();
        await pipeline.RunAutomatic(default);
        Require(drive.Requests.Count == 0 && azure.Requests.Count == 0);

        // With it on, one round imports, reads every file, groups and matches.
        await reset(); options.Enabled = true;
        drive.Files = [FakeDrive.Image("a", "Bon A.png"), FakeDrive.Image("bottom", "Lang bon 2.png"), FakeDrive.Image("top", "Lang bon 1.png"),
            FakeDrive.Raw("pdf", "Police.pdf", "application/pdf", [.. PhotoChecks.Pdf(3), .. "|pdf"u8]),
            FakeDrive.Raw("large", "Stort billede.png", "image/png", PhotoChecks.Large()),
            FakeDrive.Raw("heic", "Telefon.heic", "image/heif", PhotoChecks.Heic())];
        var coffee = await Posting(-37.50m, 2);
        var long_ = await Posting(-65m, 6);
        await Posting(-200m, 8);
        await pipeline.RunAutomatic(default);
        Require(azure.Submitted == 6 && azure.Sent.All(b => b.Length <= PhotoPreparer.MaximumBytes));
        Require(await pipeline.Quota(default) == (7, 450));
        var receipt = await Of("top");
        Require(receipt is { GroupingState: "Auto", MatchState: "Auto" } && receipt.PostingId == long_);
        Require((await Of("bottom")).ReceiptId == receipt.ReceiptId && (await Of("a")).PostingId == coffee);
        var view = (await pipeline.View(receipt.ReceiptId, default))!;
        Require(view.Files.Select(f => f.FileName).SequenceEqual(["Lang bon 1.png", "Lang bon 2.png"]));
        Require(view.Lines.Count == 4 && view.Summary is { Total: 65m, Images: 2, Matched: true, ByOwner: false });
        // A PDF of three pages is read for two and waits for the owner.
        Require((await Of("pdf")) is { GroupingState: "Pending", PostingId: null });
        var loose = await pipeline.Unidentified(default);
        Require(loose.Single(r => r.FileName == "Police.pdf") is { Hold: ReceiptGrouping.Truncated, Pages: 3, Document: true });
        Require(loose.Count == 3 && loose.All(r => r.Status == "Read"));
        await using (var db = Db())
            Require(await db.ImageExtractions.CountAsync() == 6 && await db.Receipts.CountAsync(r => r.GroupingState == "Dissolved") == 1);

        // Another round sends nothing again and changes nothing.
        await pipeline.RunAutomatic(default);
        Require(azure.Submitted == 6 && (await Of("top")).GroupingRevision == receipt.GroupingRevision);

        // Images a browser cannot show are converted.
        var shown = await client.GetAsync("/live/receipts/images/" + await Image("heic"));
        Require(shown.Content.Headers.ContentType?.MediaType == "image/jpeg");
        shown = await client.GetAsync("/live/receipts/images/" + await Image("pdf"));
        Require(shown.Content.Headers.ContentType?.MediaType == "application/pdf");

        // Reordering is bound to the revision the owner saw.
        var id = receipt.ReceiptId;
        var bottom = await Image("bottom");
        var top = await Image("top");
        Require((await Post($"/live/receipts/r/{id}/move", ("revision", receipt.GroupingRevision - 1), ("image", bottom), ("step", -1))).StatusCode == HttpStatusCode.Conflict);
        Require((await Post($"/live/receipts/r/{id}/move", ("revision", receipt.GroupingRevision), ("image", bottom), ("step", -1))).StatusCode == HttpStatusCode.OK);
        view = (await pipeline.View(id, default))!;
        Require(view.Files[0].FileName == "Lang bon 2.png" && view.Summary.ByOwner);
        Require(await pipeline.Move(id, view.Revision, bottom, 1, default) == EditOutcome.Done);
        view = (await pipeline.View(id, default))!;
        // The match comes back because the same posting still fits.
        Require(view.Lines.Count == 4 && view.Linked?.Id == long_);

        // A file taken out is not grouped again by itself.
        Require(await pipeline.Remove(id, view.Revision, bottom, default) == EditOutcome.Done);
        await pipeline.RunAutomatic(default);
        Require((await Of("bottom")) is { GroupingState: "Pending", PostingId: null });
        Require((await pipeline.Unidentified(default)).Single(r => r.Id == bottom).Hold == ReceiptPipeline.Split);
        view = (await pipeline.View(id, default))!;
        Require(view.Files.Count == 1 && view.Linked == null);

        // Combining by hand. A second identical click changes nothing.
        Require(await pipeline.Dissolve(id, view.Revision, default) == EditOutcome.Done);
        Require(await pipeline.View(id, default) == null);
        var combined = await Post("/live/receipts/combine", ("image", top), ("image", bottom));
        Require(combined.StatusCode == HttpStatusCode.OK);
        receipt = await Of("top");
        Require(receipt is { GroupingState: "Manual" } && receipt.PostingId == long_ && (await Of("bottom")).ReceiptId == receipt.ReceiptId);
        Require((await Post("/live/receipts/combine", ("image", top), ("image", bottom))).StatusCode == HttpStatusCode.Conflict);
        Require((await Post("/live/receipts/combine")).StatusCode == HttpStatusCode.BadRequest);

        // A removed match stays removed, and can be set by hand.
        id = receipt.ReceiptId;
        Require(await pipeline.Unlink(id, receipt.GroupingRevision, default) == EditOutcome.Done);
        await pipeline.RunAutomatic(default);
        Require((await Of("top")) is { PostingId: null, MatchState: "Rejected" });
        view = (await pipeline.View(id, default))!;
        Require(view.Choices.Single().Id == long_);
        // Editing the receipt does not bring a removed match back.
        Require(await pipeline.Move(id, view.Revision, bottom, -1, default) == EditOutcome.Done);
        view = (await pipeline.View(id, default))!;
        Require(await pipeline.Move(id, view.Revision, bottom, 1, default) == EditOutcome.Done);
        Require((await Of("top")) is { PostingId: null, MatchState: "Rejected" });
        view = (await pipeline.View(id, default))!;
        Require(await pipeline.Link(id, view.Revision, coffee, default) == EditOutcome.Taken);
        Require(await pipeline.Link(id, view.Revision, long_, default) == EditOutcome.Done);
        Require((await Of("top")) is { MatchState: "Manual" });

        // Corrected values make a new version, keep the lines and are matched afresh.
        var later = await Posting(-70m, 6);
        view = (await pipeline.View(id, default))!;
        Require((await Post($"/live/receipts/r/{id}/correct", ("revision", view.Revision), ("merchant", "Testmarkedet"), ("date", "05-01-2026"),
            ("total", "70,00"), ("currency", "dkk"))).StatusCode == HttpStatusCode.OK);
        view = (await pipeline.View(id, default))!;
        Require(view.Summary.Total == 70m && view.Lines.Count == 4 && view.Linked?.Id == later);
        Require((await Post($"/live/receipts/r/{id}/correct", ("revision", view.Revision), ("total", "1.000,00"))).StatusCode == HttpStatusCode.BadRequest);
        await using (var db = Db())
            Require(await db.ReceiptExtractions.AnyAsync(e => e.ReceiptId == id && e.MergeVersion == "owner-1" && e.ReviewState == "Confirmed")
                && await db.ReceiptExtractions.CountAsync(e => e.ReceiptId == id) >= 2);

        // A refund receipt is matched to the deposit, not to a purchase of the same size.
        await Posting(-25m, 7);
        var deposit = await Posting(25m, 9);
        drive.Files.Add(FakeDrive.Raw("refund", "Retur.png", "image/png", [.. drive.Files[0].Bytes[..^2], .. "|refund"u8]));
        await pipeline.RunAutomatic(default);
        Require((await Of("refund")).PostingId == deposit);

        // A replaced file suspends its receipt and link until the owner has looked again.
        drive.Files[2] = FakeDrive.Image("top", "Lang bon 1.png", "2");
        await pipeline.RunAutomatic(default);
        Require((await Of("bottom")) is { GroupingState: "Pending", PostingId: null });
        Require((await pipeline.Unidentified(default)).Any(r => r.Hold == ReceiptPipeline.Replaced));

        // The monthly limit counts pages, so a two-page PDF does not fit in the last one.
        await reset(); options.Enabled = true; options.MonthlyLimit = 1;
        drive.Files = [FakeDrive.Raw("pdf", "Police.pdf", "application/pdf", [.. PhotoChecks.Pdf(2), .. "|pdf"u8])];
        await pipeline.RunAutomatic(default);
        Require(azure.Requests.Count == 0 && await pipeline.Quota(default) == (0, 1));
        options.MonthlyLimit = 2;
        await Posting(-200m, 8);
        await pipeline.RunAutomatic(default);
        Require(azure.Submitted == 1 && await pipeline.Quota(default) == (2, 2));
        Require((await Of("pdf")) is { GroupingState: "Auto", PostingId: not null });

        // The limit and a throttle end the round. A failing file is given up after three rounds.
        await reset(); options.Enabled = true; options.MonthlyLimit = 1;
        await pipeline.RunAutomatic(default);
        Require(azure.Submitted == 1);
        await reset(); options.Enabled = true;
        azure.ThrottleNext = 1;
        await pipeline.RunAutomatic(default);
        Require(azure.Submitted == 1);
        analyzer.Resume();
        await reset(); options.Enabled = true;
        drive.Files = [FakeDrive.Image("a", "Bon A.png")];
        azure.FailNext = 10;
        for (var round = 0; round < 5; round++) await pipeline.RunAutomatic(default);
        Require(azure.Submitted == 3);
    }
}
