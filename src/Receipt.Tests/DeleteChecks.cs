using System.Net;
using Microsoft.EntityFrameworkCore;

// Deleting pictures that are not approved yet: they are moved to the folder "Slettet", never removed from Drive.
public static class DeleteChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Delete check failed: " + check); }

    public static async Task Run(HttpClient client, IDbContextFactory<AlfredDb> factory, ReceiptPipeline pipeline,
        ReceiptOptions options, FakeDrive drive, IEnumerable<string> lines, Func<Task> reset)
    {
        async Task<long> Id(string name)
        {
            await using var db = await factory.CreateDbContextAsync();
            return (await db.ReceiptImages.SingleAsync(i => i.FileName == name)).ReceiptImageId;
        }
        async Task<(int Receipts, int Versions, int Lines, int Readings, int Current)> Counts()
        {
            await using var db = await factory.CreateDbContextAsync();
            return (await db.Receipts.CountAsync(), await db.ReceiptExtractions.CountAsync(), await db.ReceiptLines.CountAsync(),
                await db.ImageExtractions.CountAsync(), await db.ReceiptImages.CountAsync(i => i.IsCurrent));
        }
        string Folder(string key) => drive.Files.Single(f => f.Id == "secret-file-" + key).Folder;
        int Moves() => drive.Requests.Count(r => r.StartsWith("PATCH ", StringComparison.Ordinal));
        async Task<(HttpStatusCode Status, string Text)> Post(long image, int revision)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/kvitteringer/u/{image}/delete")
            { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["revision"] = revision.ToString() }) };
            request.Headers.Add("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
            using var response = await client.SendAsync(request);
            return (response.StatusCode, await response.Content.ReadAsStringAsync());
        }

        // The chooser never offers the folder of deleted pictures.
        await reset();
        Require((await new ReceiptDrive(new HttpClient(drive, false), "folder", _ => Task.FromResult("synthetic")).Folders(default))
            .All(f => f.Id != "removed"));

        // A picture that was never read.
        await pipeline.Import(default);
        var a = await Id("Syntetisk 01.png");
        var page = await client.GetStringAsync($"/kvitteringer/u/{a}");
        Require(page.Contains("data-delete") && page.Contains("Slet kvittering") && page.Contains("id=\"delete-form\""));
        drive.Requests.Clear();
        Require((await Post(a, 0)).Status == HttpStatusCode.OK && Folder("a") == "removed" && Moves() == 1);
        Require((await pipeline.Pictures(default)).Count == 2 && await pipeline.Draft(a, default) == null);
        Require((await client.GetAsync($"/kvitteringer/billeder/{a}")).StatusCode == HttpStatusCode.NotFound);
        await using (var db = await factory.CreateDbContextAsync())
        {
            var gone = await db.ReceiptImages.SingleAsync(i => i.ReceiptImageId == a);
            Require(gone.DeletedUtc != null && !gone.IsCurrent && gone.FileName == "" && gone.ContentHash == null && gone.ReceiptId == null);
        }
        // Also moved back, it is not imported again.
        var at = drive.Files.FindIndex(f => f.Id == "secret-file-a");
        drive.Files[at] = drive.Files[at] with { Folder = "folder" };
        Require((await pipeline.Import(default)).Added == 0 && (await pipeline.Pictures(default)).Count == 2);
        drive.Files[at] = drive.Files[at] with { Revision = "secret-rev-new" };
        Require((await pipeline.Import(default)).Added == 0 && (await pipeline.Pictures(default)).Count == 2);

        // Two read pictures put together go as one, with everything read and written.
        await reset(); options.Enabled = true;
        await pipeline.Import(default);
        var (first, second) = (await Id("Syntetisk 01.png"), await Id("Syntetisk 02.png"));
        // Put together before they are read, so that nothing approves them by itself.
        var draft = (await pipeline.Draft(first, default))!;
        Require(await pipeline.Gather(first, draft.Revision, [second], default) == EditOutcome.Done);
        await pipeline.RunAutomatic(default);
        draft = (await pipeline.Draft(first, default))!;
        var before = await Counts();

        // No folder "Slettet": nothing is moved and nothing is lost.
        drive.Folders.RemoveAll(f => f.Id == "removed");
        drive.Requests.Clear();
        var refused = await Post(first, draft.Revision);
        Require(refused.Status == HttpStatusCode.BadGateway && refused.Text == "Kvitteringen blev ikke slettet. Billederne kunne ikke flyttes til mappen \"Slettet\" i Google Drev. Kontrollér, at mappen findes, og at Alfreds tjenestekonto er redaktør på kvitteringsmappen.");
        Require(Moves() == 0 && await Counts() == before);
        drive.Folders.Add(("removed", "Slettet", "folder"));

        // The second picture cannot be moved, so the first is put back.
        drive.Immovable.Add("secret-file-b");
        drive.Requests.Clear();
        Require((await Post(first, draft.Revision)).Status == HttpStatusCode.BadGateway);
        Require(Folder("a") == "folder" && Folder("b") == "folder" && await Counts() == before);
        drive.Immovable.Clear();

        // A page that is out of date deletes nothing.
        drive.Requests.Clear();
        Require((await Post(first, draft.Revision - 1)).Status == HttpStatusCode.Conflict && Moves() == 0);

        Require((await Post(first, draft.Revision)).Status == HttpStatusCode.OK);
        var after = await Counts();
        Require(Folder("a") == "removed" && Folder("b") == "removed" && Folder("c") == "folder");
        Require(after.Receipts == before.Receipts - 1 && after.Readings == before.Readings - 2 && after.Current == 1);
        await using (var db = await factory.CreateDbContextAsync())
        {
            Require(await db.ReceiptExtractions.AllAsync(e => db.Receipts.Any(r => r.ReceiptId == e.ReceiptId)));
            Require(await db.ReceiptImages.CountAsync(i => i.DeletedUtc != null) == 2);
        }

        // An approved receipt cannot be deleted.
        var third = await Id("Syntetisk 03.png");
        var rest = (await pipeline.Draft(third, default))!;
        Require(await pipeline.Approve(third, rest.Revision, new ReceiptEdit("Butik", new(2026, 1, 2), 10, "DKK", null, []), default) == EditOutcome.Done);
        drive.Requests.Clear();
        await using (var db = await factory.CreateDbContextAsync())
        {
            var revision = (await db.Receipts.SingleAsync()).GroupingRevision;
            Require((await Post(third, revision)).Status == HttpStatusCode.Conflict && Moves() == 0 && Folder("c") == "folder");
        }
        Require(lines.All(l => !l.Contains("secret-")));
        Console.WriteLine("Deletion and Slettet folder checks passed.");
    }
}
