using Microsoft.EntityFrameworkCore;

// "Gem" is the owner's approval: nothing asks to be checked afterwards, what was saved stays, and no reading brings the
// warning back or replaces it. A receipt nobody saved keeps its warning.
public static class ApprovalChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string check = "")
    { if (!result) throw new Exception("Approval check failed: " + check); }

    public static async Task Run(IDbContextFactory<AlfredDb> factory, ReceiptPipeline pipeline, ReceiptOptions options,
        FakeDrive drive, FakeAnalyzer azure, Func<Task> reset)
    {
        AlfredDb Db() => factory.CreateDbContext();
        // "b" reads as Prøvebageren, 3 January, total 100 with lines adding up to 40.
        async Task Start(params FakeFile[] files)
        {
            await reset(); options.Enabled = true;
            drive.Files = files.Length > 0 ? [.. files] : [FakeDrive.Image("b", "Bon B.png")];
            await pipeline.RunAutomatic(default);
        }
        async Task<ReceiptView> Only()
        {
            await using var db = Db();
            var id = await db.Receipts.Where(r => r.GroupingState == "Auto" || r.GroupingState == "Manual").Select(r => r.ReceiptId).SingleAsync();
            return (await pipeline.View(id, default))!;
        }
        static ReceiptEdit Same(ReceiptView v) => new(v.Summary.Merchant, v.Summary.Date, v.Summary.Total, v.Summary.Currency ?? "DKK",
            v.Comment, v.Lines.Select((l, i) => new EditLine(i, l.Text, l.Comment, l.Amount)).ToList());
        async Task Save(ReceiptView v) => Require(await pipeline.Save(v.Summary.Id, v.Revision, Same(v), default) == EditOutcome.Done);
        // Accepted before, its lines not adding up, and not saved since: it still asks to be checked.
        async Task AsAccepted()
        {
            await using var db = Db();
            var old = await db.Receipts.SingleAsync();
            old.GroupingState = "Auto";
            old.CurrentExtractionId = await db.ReceiptExtractions.Where(e => e.ReceiptId == old.ReceiptId).MaxAsync(e => e.ExtractionId);
            await db.SaveChangesAsync();
        }
        static bool Approved(ReceiptView v) => v.Summary is { Review: false, ShownTotal: 100m, Total: 100m } && v.Lines.Sum(l => l.Amount) == 40m;

        // Approving a picture with nothing changed asks for nothing afterwards.
        await Start();
        var file = (await pipeline.Unidentified(default)).Single();
        var draft = (await pipeline.Draft(file.Id, default))!;
        Require(await pipeline.Approve(file.Id, draft.Revision, Same(draft), default) == EditOutcome.Done);
        Require(Approved(await Only()));

        // A warning stays until the owner saves.
        await Start();
        await AsAccepted();
        await pipeline.RunAutomatic(default);
        var view = await Only();
        Require(view.Summary is { Review: true, ShownTotal: null });

        // Saving with nothing changed approves, and the list's amount is the saved one.
        await Save(view);
        view = await Only();
        Require(Approved(view));
        await pipeline.RunAutomatic(default);
        Require(Approved(await Only()));
        // Saving again writes nothing more.
        var revision = view.Revision;
        await Save(view);
        Require((await Only()).Revision == revision);

        // The same file replaced on Drive and read again changes neither the values nor the lines.
        var sent = azure.Submitted;
        drive.Files = [FakeDrive.Image("b", "Bon B.png", "2")];
        await pipeline.RunAutomatic(default);
        await pipeline.RunAutomatic(default);
        Require(azure.Submitted > sent && Approved(await Only()));
        // The saved lines are the receipt's own from then on.
        await using (var db = Db())
            Require((await db.ReceiptExtractions.AsNoTracking().OrderByDescending(e => e.ExtractionId).Select(e => e.MergedJson).FirstAsync())
                .Contains("\"Checked\":true"));

        // Another picture added to it brings no warning back either.
        drive.Files.Add(FakeDrive.Image("a", "Bon A.png"));
        options.Enabled = false;
        await pipeline.Import(default);
        view = await Only();
        var other = (await pipeline.Unidentified(default)).Single();
        Require(await pipeline.Add(view.Summary.Id, view.Revision, [other.Id], default) == EditOutcome.Done);
        view = await Only();
        Require(view.Files.Count == 2 && Approved(view));

        // A file that could not be read no longer says so once the owner has saved the receipt.
        await reset(); options.Enabled = true; drive.Files = [FakeDrive.Image("b", "Bon B.png")];
        azure.FailNext = 1000;
        await pipeline.RunAutomatic(default);
        file = (await pipeline.Unidentified(default)).Single();
        Require(file.Status == ReceiptPipeline.Failed);
        draft = (await pipeline.Draft(file.Id, default))!;
        Require(await pipeline.Approve(file.Id, draft.Revision, new ReceiptEdit("Prøvebageren", new(2026, 1, 3), 100m, "DKK", null, null), default)
            == EditOutcome.Done);
        Require((await Only()).Summary is { Status: ReceiptPipeline.Read, Review: false, ShownTotal: 100m });
        // Reading it again, and failing again, does not bring it back.
        drive.Files = [FakeDrive.Image("b", "Bon B.png", "2")];
        await pipeline.RunAutomatic(default);
        await pipeline.RunAutomatic(default);
        Require((await Only()).Summary is { Status: ReceiptPipeline.Read, ShownTotal: 100m });
        azure.FailNext = 0;

        // Nor does a file that cannot be read at all; a receipt not saved since still says so.
        await Start();
        await AsAccepted();
        await using (var db = Db())
        {
            (await db.ReceiptImages.SingleAsync()).Status = ReceiptPipeline.Unsupported;
            await db.SaveChangesAsync();
        }
        view = await Only();
        Require(view.Summary.Status == ReceiptPipeline.Unsupported);
        await Save(view);
        Require((await Only()).Summary is { Status: ReceiptPipeline.Read, Review: false });

        // A match made by itself is kept when the receipt is saved unchanged.
        await Start();
        await using (var db = Db())
        {
            var account = new Account { Name = "Syntetisk konto" };
            db.Add(account);
            await db.SaveChangesAsync();
            db.Add(new Posting { AccountId = account.AccountId, Amount = -100m, BookingDate = new(2026, 1, 4), Description = "PROEVEBAGEREN TESTBY" });
            await db.SaveChangesAsync();
        }
        await AsAccepted();
        await using (var db = Db())
        {
            var old = await db.Receipts.SingleAsync();
            old.Evidence = "{\"Hold\":\"Bank\",\"With\":null,\"Total\":100}";
            await db.SaveChangesAsync();
        }
        await pipeline.RunAutomatic(default);
        view = await Only();
        Require(view.Summary is { Review: true, Matched: true });
        await Save(view);
        view = await Only();
        Require(Approved(view) && view.Summary.Matched);
        await using (var db = Db()) Require((await db.Receipts.SingleAsync()).MatchState == "Auto");
    }
}
