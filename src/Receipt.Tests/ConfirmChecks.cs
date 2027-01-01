using Microsoft.EntityFrameworkCore;

// The bank's total no longer approves a receipt. Those it approved before stay, with their matches.
public static class ConfirmChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string check = "")
    { if (!result) throw new Exception("Confirmation check failed: " + check); }

    public static void Names()
    {
        static bool? Shop(string? shop, string text) => ReceiptMatching.NamesShop(shop, text);
        static bool Same(string? shop, string text) => Shop(shop, text) == true;
        static bool Other(string? shop, string text) => Shop(shop, text) == false;
        Require(Same("Prøvebageren", "PROEVEBAGEREN 123 TESTBY"));
        Require(Same("Testmarkedet A/S", "Dankort-nota TESTMARKEDET 4567"));
        // Danish letters are written in more than one way.
        Require(Same("TESTKØB", "testkoeb testby") && Same("Testkøb", "TESTKOB") && Same("Blåbær Huset", "BLABAR"));
        // Bank texts are cut off, and names are written as one word or two.
        Require(Same("Havnekiosken", "HAVNEK"));
        Require(Same("Super Testbrugsen", "TESTBRUGSEN 12"));
        Require(Same("Test Brugsen", "TESTBRUGSEN"));
        Require(Same("Nordlys Café", "NORD"));
        Require(Same("Q8 Testvej", "Q8 4321"));
        // A chain may shorten its name and add the branch, also with the apostrophe or a letter misread.
        Require(Same("Testburger's Nordby", "TSB NORDBY") == false);
        Require(Same("Testburger's Nordby", "Debitkort DK TESNORDBY") && Same("Testburgers Nordby,", "Forretning: TESDK#NORDBY"));
        Require(Same("Testburgers Nørre", "TESNORRE2") && Same("Testbu's Nordby", "TESNORDBY"));
        Require(Other("Testburgers Nordby", "TESSYDBY") && Other("Testburgers Nordby", "NORDBY SLAGTEREN"));
        Require(Other("Testburgers", "TESNORDBY") && Other("Testburgers Nordby", "TES"));
        // A terminal or payment provider may stand before or after the name.
        Require(Same("Prøvebageren", "SUMUP *PROEVEBAGEREN") && Same("Prøvebageren", "Zettle_*Proevebager"));
        Require(Same("Prøvebageren", "NETS PROEVEBAGEREN VIPPS"));
        // With nothing but the provider, the text neither confirms nor contradicts.
        Require(Shop("Prøvebageren", "SumUp 12345") == null && Shop("Prøvebageren", "Dankort-nota Nets 0042") == null);
        Require(Shop("Prøvebageren", "IZETTLE") == null && Shop("Prøvebageren", "") == null);
        // Another shop's name contradicts, also behind a provider. A shared town or general word does not help.
        Require(Other("Prøvebageren", "SUMUP *SLAGTEREN"));
        Require(Other("Bageriet Testby", "SLAGTEREN TESTBY"));
        Require(Other("Café Solsikken", "CAFE MAANEN"));
        Require(Other("Nordlys ApS", "Sydlys ApS"));
        Require(Other("Testmarkedet", "Syntetisk kortkøb"));
        Require(Other("Is", "ISHUSET"));
        Require(Other(null, "PROEVEBAGEREN"));
    }

    public static async Task Run(IDbContextFactory<AlfredDb> factory, ReceiptPipeline pipeline, ReceiptOptions options,
        FakeDrive drive, FakeAnalyzer azure, Func<Task> reset)
    {
        AlfredDb Db() => factory.CreateDbContext();
        // "b" reads as Prøvebageren, 3 January, total 100 with lines adding up to 40.
        async Task Start(params FakeFile[] files)
        {
            await reset(); options.Enabled = true;
            drive.Files = files.Length > 0 ? [.. files] : [FakeDrive.Image("b", "Bon B.png")];
        }
        async Task<long> Posting(string text, int day = 4, decimal amount = -100m)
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
        async Task<Receipt> Of(string file = "secret-file-b")
        {
            await using var db = Db();
            var image = await db.ReceiptImages.SingleAsync(i => i.FileId == file && i.IsCurrent);
            return await db.Receipts.SingleAsync(r => r.ReceiptId == image.ReceiptId);
        }
        async Task Held(string file = "secret-file-b")
        {
            var r = await Of(file);
            Require(r is { GroupingState: "Pending", PostingId: null });
            Require((await pipeline.Unidentified(default)).Any(u => u.ReceiptId == r.ReceiptId && u.Hold == ReceiptGrouping.Sum));
        }
        const string shop = "PROEVEBAGEREN TESTBY";

        // A posting with the shop's name and the exact total approves and matches nothing.
        await Start();
        var posting = await Posting(shop);
        await pipeline.RunAutomatic(default);
        await Held();

        // As an earlier version left such a receipt: accepted on the bank's word, its lines not adding up.
        await using (var db = Db())
        {
            var old = await db.Receipts.SingleAsync();
            old.GroupingState = "Auto";
            old.CurrentExtractionId = await db.ReceiptExtractions.Where(e => e.ReceiptId == old.ReceiptId).MaxAsync(e => e.ExtractionId);
            old.Evidence = "{\"Hold\":\"Bank\",\"With\":null,\"Total\":100}";
            await db.SaveChangesAsync();
        }
        await pipeline.RunAutomatic(default);
        var receipt = await Of();
        Require(receipt is { GroupingState: "Auto", MatchState: "Auto" } && receipt.PostingId == posting);
        var view = (await pipeline.View(receipt.ReceiptId, default))!;
        Require(view.Summary is { Review: true, ShownTotal: 100m, Matched: true });
        Require((await pipeline.Unidentified(default)).Count == 0);
        var sent = azure.Submitted;
        await pipeline.RunAutomatic(default);
        Require(azure.Submitted == sent && (await Of()).PostingId == posting && (await Of()).GroupingRevision == receipt.GroupingRevision);

        // A removed match is never made again; the total stays and can be matched by hand.
        Require(await pipeline.Unlink(receipt.ReceiptId, receipt.GroupingRevision, default) == EditOutcome.Done);
        await pipeline.RunAutomatic(default);
        view = (await pipeline.View(receipt.ReceiptId, default))!;
        Require(view.Linked == null && view.Summary.ShownTotal == 100m && view.Choices.Single().Id == posting);
        Require(await pipeline.Link(receipt.ReceiptId, view.Revision, posting, default) == EditOutcome.Done);
        Require((await Of()) is { MatchState: "Manual" });

        // Give the following checks an old bank-approved receipt again.
        await Start(); posting = await Posting(shop); await pipeline.RunAutomatic(default);
        await using (var db = Db())
        {
            var old = await db.Receipts.SingleAsync();
            old.GroupingState = "Auto";
            old.CurrentExtractionId = await db.ReceiptExtractions.Where(e => e.ReceiptId == old.ReceiptId).MaxAsync(e => e.ExtractionId);
            old.Evidence = "{\"Hold\":\"Bank\",\"With\":null,\"Total\":100}";
            await db.SaveChangesAsync();
        }
        await pipeline.RunAutomatic(default);

        // A second equal posting makes the automatic link ambiguous. The receipt and its total stay.
        var second = await Posting("ANDEN BUTIK");
        await pipeline.RunAutomatic(default);
        view = (await pipeline.View((await Of()).ReceiptId, default))!;
        Require(view.Linked == null && view.Summary is { Review: true, ShownTotal: 100m });
        await using (var db = Db()) await db.Postings.Where(p => p.PostingId == second).ExecuteDeleteAsync();
        await pipeline.RunAutomatic(default);
        Require((await Of()).PostingId == posting);

        // Lines that add up after the owner's correction clear the mark and keep the match.
        view = (await pipeline.View((await Of()).ReceiptId, default))!;
        Require(await pipeline.Save(view.Summary.Id, view.Revision, new ReceiptEdit(view.Summary.Merchant, view.Summary.Date, 100m, "DKK", null,
            [new(0, "Kage", null, 40m), new(-1, "Brød", null, 60m)]), default) == EditOutcome.Done);
        view = (await pipeline.View(view.Summary.Id, default))!;
        Require(view.Summary is { Review: false, ShownTotal: 100m, Matched: true });

        // A dissolved receipt is not accepted again by itself.
        Require(await pipeline.Dissolve(view.Summary.Id, view.Revision, default) == EditOutcome.Done);
        await pipeline.RunAutomatic(default);
        await pipeline.RunAutomatic(default);
        Require((await Of()) is { GroupingState: "Pending", PostingId: null });
    }
}
