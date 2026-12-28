using System.Net;
using ImageMagick;
using Microsoft.EntityFrameworkCore;

// Failures that must not use up quota or files, owner decisions that must survive, and bounded image work.
static class SafetyChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Receipt safety check failed: " + check); }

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
        async Task<ReceiptView> View(long receipt) => (await pipeline.View(receipt, default))!;
        async Task<(int Rows, int Pages, int Waiting)> Sent()
        {
            await using var db = Db();
            return (await db.ReceiptSubmissions.CountAsync(), await db.ReceiptSubmissions.SumAsync(s => s.Pages),
                await db.ReceiptImages.CountAsync(i => i.Status == "Pending"));
        }

        // A failure that is not about one file uses no quota and no attempts, ends the round and backs off.
        foreach (var (name, fail) in new (string, Action)[]
        {
            ("token", () => azure.TokenFails = true), ("network", () => azure.SubmitThrows = true),
            ("401", () => azure.SubmitStatus = HttpStatusCode.Unauthorized), ("403", () => azure.SubmitStatus = HttpStatusCode.Forbidden),
            ("429", () => azure.ThrottleNext = 99), ("500", () => azure.SubmitStatus = HttpStatusCode.InternalServerError),
            ("503", () => azure.SubmitStatus = HttpStatusCode.ServiceUnavailable), ("404", () => azure.SubmitStatus = HttpStatusCode.NotFound)
        })
        {
            await reset(); options.Enabled = true;
            fail();
            for (var round = 0; round < 4; round++)
            {
                var before = azure.Submitted;
                await pipeline.RunAutomatic(default);
                Require(azure.Submitted <= before + 1 && name != null);
                analyzer.Resume();
            }
            Require(await Sent() == (0, 0, 3) && name != null);
            // It recovers by itself once the cause is gone.
            var keep = azure.Requests.Count;
            azure.TokenFails = azure.SubmitThrows = false; azure.SubmitStatus = null; azure.ThrottleNext = 0;
            await pipeline.RunAutomatic(default);
            Require(await Sent() == (3, 3, 0) && azure.Requests.Count > keep && name != null);
        }
        await reset(); options.Enabled = true;
        azure.SubmitStatus = HttpStatusCode.Forbidden;
        await pipeline.RunAutomatic(default);
        azure.SubmitStatus = null;
        var calls = azure.Submitted;
        await pipeline.RunAutomatic(default);
        Require(azure.Submitted == calls);
        // The owner can still try one file while the background rounds wait.
        Require(await pipeline.Analyze(await Image("a"), default) == AnalyzeOutcome.Done);
        analyzer.Resume();
        // The page says that the service could not be reached, and that nothing was counted.
        await reset(); options.Enabled = true;
        await pipeline.Import(default);
        azure.SubmitStatus = HttpStatusCode.ServiceUnavailable;
        var page = await client.PostAsync($"/kvitteringer/{await Image("b")}/analyze",
            new FormUrlEncodedContent([new("confirm", "yes")]));
        Require(page.StatusCode == HttpStatusCode.BadGateway
            && WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync()).Contains("Intet tæller med") && (await Sent()).Rows == 0);
        azure.SubmitStatus = null;
        analyzer.Resume();

        // A file the service cannot read costs no quota, does not hold up the others and is given up.
        await reset(); options.Enabled = true;
        azure.Unreadable = "a";
        for (var round = 0; round < 5; round++) await pipeline.RunAutomatic(default);
        Require(azure.Submitted == 5 && await Sent() == (5, 2, 0));

        // Once a request is accepted it counts, and a broken service still ends the round.
        await reset(); options.Enabled = true;
        azure.PollStatus = HttpStatusCode.ServiceUnavailable;
        await pipeline.RunAutomatic(default);
        Require(azure.Submitted == 1 && await Sent() == (1, 1, 2));
        analyzer.Resume();

        // A match made before all was known is withdrawn when it becomes ambiguous: a second posting.
        await reset(); options.Enabled = true;
        drive.Files = [FakeDrive.Image("a", "Bon A.png")];
        var first = await Posting(-37.50m, 2);
        await pipeline.RunAutomatic(default);
        Require((await Of("a")) is { MatchState: "Auto" } linked && linked.PostingId == first);
        var second = await Posting(-37.50m, 3);
        await pipeline.RunAutomatic(default);
        Require((await Of("a")) is { PostingId: null, MatchState: null });
        // The owner's own link stays.
        var id = (await Of("a")).ReceiptId;
        Require(await pipeline.Link(id, (await View(id)).Revision, second, default) == EditOutcome.Done);
        await pipeline.RunAutomatic(default);
        Require((await Of("a")) is { MatchState: "Manual" } manual && manual.PostingId == second);

        // And a second receipt that was not read yet.
        await reset(); options.Enabled = true; options.MonthlyLimit = 1;
        drive.Files = [FakeDrive.Image("a", "Bon A.png"),
            FakeDrive.Image("a", "Bon A igen.png") with { Id = "secret-file-copy", Revision = "secret-rev-copy" }];
        await Posting(-37.50m, 2);
        await pipeline.RunAutomatic(default);
        Require((await Of("a")).PostingId != null);
        options.MonthlyLimit = 450;
        await pipeline.RunAutomatic(default);
        Require((await Of("a")) is { PostingId: null, MatchState: null });

        // Values typed before the files are read are kept when they are.
        await reset();
        drive.Files = [FakeDrive.Image("top", "Lang bon 1.png"), FakeDrive.Image("bottom", "Lang bon 2.png")];
        await pipeline.Import(default);
        var top = await Image("top");
        var bottom = await Image("bottom");
        id = (await pipeline.Combine([top, bottom], default)).ReceiptId;
        Require(await pipeline.Correct(id, (await View(id)).Revision, "Rettet butik", null, 70m, null, default) == EditOutcome.Done);
        options.Enabled = true;
        await pipeline.RunAutomatic(default);
        var view = await View(id);
        Require(view.Summary is { Merchant: "Rettet butik", Total: 70m, Currency: "DKK" } && view.Summary.Date == new DateOnly(2026, 1, 5));
        Require(view.Lines.Count == 4);
        // A value the owner emptied stays empty, and reordering keeps all of it.
        Require(await pipeline.Correct(id, view.Revision, "Rettet butik", view.Summary.Date, 70m, null, default) == EditOutcome.Done);
        view = await View(id);
        Require(await pipeline.Move(id, view.Revision, bottom, -1, default) == EditOutcome.Done);
        view = await View(id);
        Require(view.Summary is { Merchant: "Rettet butik", Total: 70m, Currency: null });

        // The owner's link survives reordering, correcting and taking a file out.
        var posting = await Posting(-70m, 6);
        Require(await pipeline.Link(id, view.Revision, posting, default) == EditOutcome.Done);
        view = await View(id);
        Require(await pipeline.Move(id, view.Revision, bottom, 1, default) == EditOutcome.Done);
        view = await View(id);
        Require(view.Linked?.Id == posting);
        Require(await pipeline.Correct(id, view.Revision, "Ny butik", view.Summary.Date, 70m, "DKK", default) == EditOutcome.Done);
        view = await View(id);
        Require(view.Linked?.Id == posting);

        // Suggested are postings of the same amount from the purchase day to a week after. By hand the owner may take any free one.
        var late = await Posting(-70m, 12);
        var tooLate = await Posting(-70m, 13);
        var early = await Posting(-70m, 4);
        view = await View(id);
        Require(view.Choices.Select(c => c.Id).SequenceEqual([posting, late]));
        var free = (await pipeline.Free(id, default))!.Postings.Select(p => p.Id).ToList();
        Require(new[] { posting, late, tooLate, early }.All(free.Contains) && (await pipeline.Match(tooLate, default))!.Free.Count == 0);
        Require(await pipeline.Link(id, view.Revision, early, default) == EditOutcome.Done);
        view = await View(id);
        Require(view.LinkedOutside && view.Linked?.Id == early);
        Require(await pipeline.Link(id, view.Revision, late, default) == EditOutcome.Done);
        Require(!(await View(id)).LinkedOutside);
        Require(await pipeline.Link(id, (await View(id)).Revision, posting, default) == EditOutcome.Done);

        // Dissolving discards the values, the comment, the match and the readings of the pictures.
        view = await View(id);
        Require(await pipeline.Save(id, view.Revision, new("Ny butik", view.Summary.Date, 70m, "DKK", "Til gæster", null), default) == EditOutcome.Done);
        var dissolved = id;
        Require(await pipeline.Dissolve(id, (await View(id)).Revision, default) == EditOutcome.Done);
        await using (var db = Db())
            Require(!await db.Receipts.AnyAsync(r => r.ReceiptId == dissolved) && !await db.ReceiptExtractions.AnyAsync(e => e.ReceiptId == dissolved)
                && !await db.ImageExtractions.AnyAsync() && !await db.Postings.AnyAsync(p => p.BlockedReceiptId != null));
        // The same pictures are read again and matched like new ones: on the total that is read, not the one typed before.
        var sixtyFive = await Posting(-65m, 6);
        var sent = azure.Submitted;
        await pipeline.RunAutomatic(default);
        Require(azure.Submitted == sent + 2);
        id = (await pipeline.Combine([top, bottom], default)).ReceiptId;
        view = await View(id);
        Require(view.Summary is { Merchant: "Testmarkedet", Total: 65m } && view is { Comment: null, Edited: false });
        Require(view.Linked?.Id == sixtyFive && (await Of("top")).MatchState == "Auto");
        // A removed match is forgotten with the receipt it was on.
        Require(await pipeline.Unlink(id, view.Revision, default) == EditOutcome.Done);
        Require(await pipeline.Dissolve(id, (await View(id)).Revision, default) == EditOutcome.Done);
        await pipeline.RunAutomatic(default);
        id = (await pipeline.Combine([top, bottom], default)).ReceiptId;
        Require((await Of("top")) is { MatchState: "Auto" } again && again.PostingId == sixtyFive);

        // What the owner wrote stays when a picture is taken out, added again or changed on Drive.
        view = await View(id);
        Require(await pipeline.Save(id, view.Revision, new("Egen butik", view.Summary.Date, view.Summary.Total, "DKK", "Gæster",
            [new(0, "Egen vare", "Note", 65m), new(-1, "Ekstra", null, 0m)], true, sixtyFive), default) == EditOutcome.Done);
        async Task Kept()
        {
            var shown = await View(id);
            Require(shown.Summary is { Merchant: "Egen butik", Total: 65m } && shown.Comment == "Gæster" && shown.Linked?.Id == sixtyFive);
            Require(shown.Lines.Select(l => (l.Text, l.Comment, l.Amount)).SequenceEqual([("Egen vare", "Note", 65m), ("Ekstra", null, 0m)]));
        }
        await Kept();
        Require(await pipeline.Remove(id, (await View(id)).Revision, bottom, default) == EditOutcome.Done);
        await Kept();
        Require(await pipeline.Add(id, (await View(id)).Revision, [bottom], default) == EditOutcome.Done);
        await Kept();
        Require((await View(id)).Files.Count == 2);
        drive.Files[0] = FakeDrive.Image("top", "Lang bon 1.png", "2");
        await pipeline.RunAutomatic(default);
        await Kept();
        Require((await Of("top")).ReceiptId == id && (await View(id)).Files.Count == 2);
        // Taking the only picture out dissolves the receipt.
        top = await Image("top");
        Require(await pipeline.Remove(id, (await View(id)).Revision, bottom, default) == EditOutcome.Done);
        Require(await pipeline.Remove(id, (await View(id)).Revision, top, default) == EditOutcome.Done);
        Require(await pipeline.View(id, default) == null);

        // A posting another receipt has can be given only after its match is removed, and that receipt takes no other.
        await reset(); options.Enabled = true;
        drive.Files = [FakeDrive.Image("a", "Bon A.png"),
            FakeDrive.Image("a", "Bon A igen.png") with { Id = "secret-file-copy", Revision = "secret-rev-copy" }];
        await pipeline.RunAutomatic(default);
        var only = await Posting(-37.50m, 2);
        // Two pictures of the same text wait for the owner, so each is approved as its own receipt.
        async Task<long> Approved(string key)
        {
            var found = await Of(key);
            return found.GroupingState is "Auto" or "Manual" ? found.ReceiptId : (await pipeline.Combine([await Image(key)], default)).ReceiptId;
        }
        var one = await Approved("a");
        var other = await Approved("copy");
        await pipeline.RunAutomatic(default);
        Require(await pipeline.Link(one, (await View(one)).Revision, only, default) == EditOutcome.Done);
        Require(await pipeline.Link(other, (await View(other)).Revision, only, default) == EditOutcome.Taken);
        var offered = (await pipeline.Match(only, default))!;
        Require(offered.Linked?.Id == one && offered.Choices.Count == 0);
        Require(await pipeline.Unlink(one, (await View(one)).Revision, default) == EditOutcome.Done);
        Require(await pipeline.Link(other, (await View(other)).Revision, only, default) == EditOutcome.Done);
        await pipeline.RunAutomatic(default);
        Require((await Of("copy")).PostingId == only && (await Of("a")) is { PostingId: null, MatchState: "Rejected" });
        // Choosing over a matched receipt replaces it, but only the one the owner saw.
        Require(await pipeline.Link(one, (await View(one)).Revision, only, default, other + 1000) == EditOutcome.Stale);
        Require((await Of("copy")).PostingId == only && (await Of("a")).PostingId == null);
        Require(await pipeline.Link(one, (await View(one)).Revision, only, default, other) == EditOutcome.Done);
        Require((await Of("a")).PostingId == only && (await Of("copy")) is { PostingId: null, MatchState: "Rejected" });
        Require(await pipeline.Link(other, (await View(other)).Revision, only, default, one) == EditOutcome.Done);
        Require((await Of("copy")).PostingId == only);

        // Converted pictures are made once, one at a time and no larger than a screen needs.
        await reset();
        byte[] Picture(MagickFormat format, uint width, uint height)
        {
            using var image = new MagickImage(MagickColors.White, width, height);
            return image.ToByteArray(format);
        }
        drive.Files = [FakeDrive.Raw("t1", "En.tiff", "image/tiff", Picture(MagickFormat.Tiff, 2400, 1800)),
            FakeDrive.Raw("t2", "To.tiff", "image/tiff", Picture(MagickFormat.Tiff, 100, 100)),
            FakeDrive.Raw("h", "Tre.heic", "image/heic", PhotoChecks.Heic()),
            FakeDrive.Raw("m", "Fire.bmp", "image/bmp", Picture(MagickFormat.Bmp, 100, 100))];
        await pipeline.Import(default);
        var urls = new List<string>();
        foreach (var key in new[] { "t1", "t2", "h", "m" }) urls.Add("/kvitteringer/billeder/" + await Image(key));
        drive.Requests.Clear(); drive.Delay = TimeSpan.FromMilliseconds(100);
        var shown = await Task.WhenAll(urls.Concat(urls).Select(u => client.GetAsync(u)));
        drive.Delay = TimeSpan.Zero;
        Require(shown.All(r => r.StatusCode == HttpStatusCode.OK && r.Content.Headers.ContentType?.MediaType == "image/jpeg"));
        Require(drive.MostRunning == 1 && drive.Downloads == 4);
        var large = new MagickImageInfo(await client.GetByteArrayAsync(urls[0]));
        Require(large is { Width: 1600, Height: 1200 } && drive.Downloads == 4);
        // A picture that left the folder is not served from the cache.
        drive.Files.RemoveAt(0);
        Require((await client.GetAsync(urls[0])).StatusCode != HttpStatusCode.OK);
    }
}
