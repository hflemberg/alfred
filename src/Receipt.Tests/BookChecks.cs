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
        // Parts of one receipt are not combined by themselves: both wait, unmatched.
        Require((await Of("a")).PostingId == coffee);
        var parts = await pipeline.Unidentified(default);
        Require(parts.Count(r => r.FileName.StartsWith("Lang bon")) == 2);
        await using (var db = Db()) Require(!await db.Receipts.AnyAsync(r => r.PostingId == long_));
        // The owner puts them together on the review page and approves.
        async Task CombineByHand()
        {
            var first = await Image("top");
            var page = (await pipeline.Draft(first, default))!;
            Require(await pipeline.Gather(first, page.Revision, [await Image("bottom")], default) == EditOutcome.Done);
            page = (await pipeline.Draft(first, default))!;
            Require(await pipeline.Approve(first, page.Revision,
                new("Testkøbmanden", new DateOnly(2026, 1, 6), 65m, "DKK", null, null), default) == EditOutcome.Done);
        }
        await CombineByHand();
        var receipt = await Of("top");
        Require(receipt is { GroupingState: "Manual", MatchState: "Auto" } && receipt.PostingId == long_);
        Require((await Of("bottom")).ReceiptId == receipt.ReceiptId);
        var view = (await pipeline.View(receipt.ReceiptId, default))!;
        Require(view.Files.Select(f => f.FileName).SequenceEqual(["Lang bon 1.png", "Lang bon 2.png"]));
        Require(view.Lines.Count == 4 && view.Summary is { Total: 65m, Images: 2, Matched: true, ByOwner: true });
        // A PDF of three pages is read for two and waits for the owner.
        Require((await Of("pdf")) is { GroupingState: "Pending", PostingId: null });
        var loose = await pipeline.Unidentified(default);
        Require(loose.Single(r => r.FileName == "Police.pdf") is { Hold: ReceiptGrouping.Truncated, Pages: 3, Document: true });
        loose = await pipeline.Unidentified(default);
        Require(loose.All(r => r.Status == "Read" && !r.FileName.StartsWith("Lang bon")));
        await using (var db = Db())
            Require(await db.ImageExtractions.CountAsync() == 6);

        // Another round sends nothing again and changes nothing.
        await pipeline.RunAutomatic(default);
        Require(azure.Submitted == 6 && (await Of("top")).GroupingRevision == receipt.GroupingRevision);

        // Images a browser cannot show are converted.
        var shown = await client.GetAsync("/kvitteringer/billeder/" + await Image("heic"));
        Require(shown.Content.Headers.ContentType?.MediaType == "image/jpeg");
        shown = await client.GetAsync("/kvitteringer/billeder/" + await Image("pdf"));
        Require(shown.Content.Headers.ContentType?.MediaType == "application/pdf");

        // Reordering is bound to the revision the owner saw.
        var id = receipt.ReceiptId;
        var bottom = await Image("bottom");
        var top = await Image("top");
        Require((await Post($"/kvitteringer/r/{id}/move", ("revision", receipt.GroupingRevision - 1), ("image", bottom), ("step", -1))).StatusCode == HttpStatusCode.Conflict);
        Require((await Post($"/kvitteringer/r/{id}/move", ("revision", receipt.GroupingRevision), ("image", bottom), ("step", -1))).StatusCode == HttpStatusCode.OK);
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
        // The approved total still stands, although the lines left no longer add up to it, so the same posting fits.
        Require(view.Files.Count == 1 && view.Linked?.Id == long_);

        // Dissolved, the pictures are read again, wait, and can be put together once more.
        Require(await pipeline.Dissolve(id, view.Revision, default) == EditOutcome.Done);
        Require(await pipeline.View(id, default) == null);
        await pipeline.RunAutomatic(default);
        await CombineByHand();
        receipt = await Of("top");
        Require(receipt is { GroupingState: "Manual" } && receipt.PostingId == long_ && (await Of("bottom")).ReceiptId == receipt.ReceiptId);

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
        // Only the same amount is suggested.
        Require(view.Choices.All(c => c.Id != coffee));
        Require(await pipeline.Link(id, view.Revision, long_, default) == EditOutcome.Done);
        Require((await Of("top")) is { MatchState: "Manual" });

        // Saved values make a new version and keep the lines and the owner's link.
        var later = await Posting(-70m, 6);
        view = (await pipeline.View(id, default))!;
        Task<HttpResponseMessage> Save(ReceiptView shown, string total, params (string Key, object Value)[] more) => Post($"/kvitteringer/r/{id}/save",
            [("revision", shown.Revision), ("merchant", "Testmarkedet"), ("date", "05-01-2026"), ("total", total), ("currency", "dkk"),
                .. shown.Lines.SelectMany((l, i) => new (string, object)[]
                    { ("line", i), ("text", l.Text), ("note", i == 0 ? "Til gæster" : ""), ("amount", Shell.Number(l.Amount!.Value)) }), .. more]);
        Require((await Save(view, "70,00", ("comment", "Weekend"))).StatusCode == HttpStatusCode.OK);
        view = (await pipeline.View(id, default))!;
        Require(view.Summary is { Total: 70m, Review: false } && view.Lines.Count == 4 && view.Linked?.Id == long_ && later != long_);
        Require(view is { Comment: "Weekend", Edited: true } && view.Lines[0].Comment == "Til gæster");
        // A refusal is plain text and changes nothing: an unusable total, or a total that is not the posting's amount.
        var refused = await Save(view, "1.000,0x");
        Require(refused.StatusCode == HttpStatusCode.BadRequest && refused.Content.Headers.ContentType?.MediaType == "text/plain");
        Require((await Save(view, "70,00", ("match", 999_999), ("saved-match", long_))).StatusCode == HttpStatusCode.NotFound);
        Require((await pipeline.View(id, default))!.Revision == view.Revision);
        // The match and the values are saved together. The posting that was left is not matched again by itself.
        Require((await Save(view, "70,00", ("match", later), ("saved-match", long_), ("comment", "Weekend"))).StatusCode == HttpStatusCode.OK);
        await pipeline.RunAutomatic(default);
        view = (await pipeline.View(id, default))!;
        Require(view.Linked?.Id == later);
        await using (var db = Db())
            Require((await db.Postings.SingleAsync(p => p.PostingId == long_)).BlockedReceiptId == id);
        await using (var db = Db())
            Require(await db.ReceiptExtractions.AnyAsync(e => e.ReceiptId == id && e.MergeVersion == "owner-1" && e.ReviewState == "Confirmed")
                && await db.ReceiptExtractions.CountAsync(e => e.ReceiptId == id) >= 2);

        // A refund receipt is matched to the deposit, not to a purchase of the same size.
        await Posting(-25m, 7);
        var deposit = await Posting(25m, 9);
        drive.Files.Add(FakeDrive.Image("refund", "Retur.png"));
        await pipeline.RunAutomatic(default);
        Require((await Of("refund")).PostingId == deposit);

        // An approved receipt nobody has written on also keeps its values and its match when its file is replaced.
        var untouched = (await Of("refund")).ReceiptId;
        drive.Files[^1] = FakeDrive.Image("refund", "Retur.png", "2");
        await pipeline.Import(default);
        await using (var db = Db())
            Require((await db.Receipts.SingleAsync(r => r.ReceiptId == untouched)) is { GroupingState: "Auto", PostingId: not null });
        // One the owner has written on keeps what they wrote, its pictures and its match.
        var kept = await Of("top");
        drive.Files[2] = FakeDrive.Image("top", "Lang bon 1.png", "2");
        await pipeline.RunAutomatic(default);
        Require((await Of("top")) is { GroupingState: "Manual" } next && next.ReceiptId == kept.ReceiptId && next.PostingId == kept.PostingId);
        view = (await pipeline.View(kept.ReceiptId, default))!;
        Require(view.Summary.Total == 70m && view.Comment == "Weekend" && view.Lines[0].Comment == "Til gæster" && view.Files.Count == 2);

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

        // The limit and a throttle end the round. A reading that keeps getting lost waits after two sends.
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
        Require(azure.Submitted == 2);

        // A picture is approved from its review page, with a date and a total, and only once.
        await reset(); options.Enabled = true;
        drive.Files = [FakeDrive.Raw("pdf", "Police.pdf", "application/pdf", [.. PhotoChecks.Pdf(3), .. "|pdf"u8])];
        azure.FailNext = 0;
        await pipeline.RunAutomatic(default);
        var held = await Image("pdf");
        var page = (await pipeline.Draft(held, default))!;
        ReceiptEdit Typed(DateOnly? date, decimal? total) => new("Testkøbmanden", date, total, "DKK", null, null);
        Require(await pipeline.Approve(held, page.Revision, Typed(null, 1m), default) == EditOutcome.Invalid);
        Require(await pipeline.Approve(held, page.Revision, Typed(new(2026, 1, 2), null), default) == EditOutcome.Invalid);
        Require(await pipeline.Approve(held, page.Revision + 1, Typed(new(2026, 1, 2), 1m), default) == EditOutcome.Stale);
        Require((await pipeline.Unidentified(default)).Count == 1);
        Require(await pipeline.Approve(held, page.Revision, Typed(new(2026, 1, 2), 1m), default) == EditOutcome.Done);
        Require((await Of("pdf")) is { GroupingState: "Manual", CurrentExtractionId: not null });
        Require(await pipeline.Approve(held, page.Revision, Typed(new(2026, 1, 2), 1m), default) == EditOutcome.Stale);
        Require((await pipeline.Unidentified(default)).Count == 0 && await pipeline.Draft(held, default) == null);

        // A picture not yet approved is matched to nothing, also not by hand.
        await reset(); options.Enabled = true;
        drive.Files = [FakeDrive.Raw("pdf", "Police.pdf", "application/pdf", [.. PhotoChecks.Pdf(3), .. "|pdf"u8])];
        var fitting = await Posting(-200m, 8);
        await pipeline.RunAutomatic(default);
        var waiting = await Of("pdf");
        Require(waiting is { GroupingState: "Pending", PostingId: null });
        Require(await pipeline.Link(waiting.ReceiptId, waiting.GroupingRevision, fitting, default) == EditOutcome.NotFound);

        // The camera's time, Danish, and Drive's creation time are kept, also for pictures imported before.
        await reset();
        drive.Files = [FakeDrive.Image("a", "Bon A.png")];
        await pipeline.Import(default);
        drive.Files[0] = drive.Files[0] with { Taken = "2026:07:05 14:30:00", Created = "2026-07-08T09:00:00.000Z" };
        await pipeline.Import(default);
        var dated = (await pipeline.Unidentified(default)).Single();
        Require(dated.Captured == new DateTime(2026, 7, 5, 12, 30, 0) && dated.Uploaded == new DateTime(2026, 7, 8, 9, 0, 0));
    }
}
