using System.Net;
using Microsoft.EntityFrameworkCore;

// The owner chooses the folder new pictures come from. What is already imported stays.
public static class FolderChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string check = "")
    { if (!result) throw new Exception("Folder check failed: " + check); }

    public static async Task Run(HttpClient client, IDbContextFactory<AlfredDb> factory, ReceiptPipeline pipeline, ReceiptOptions options,
        FakeDrive drive, Func<Task> reset)
    {
        await reset();
        async Task<HttpStatusCode> Choose(string folder) =>
            (await client.PostAsync("/kvitteringer/folder", new FormUrlEncodedContent([new("folder", folder)]))).StatusCode;
        async Task<string> Chosen()
        {
            await using var db = await factory.CreateDbContextAsync();
            return await db.ReceiptSettings.Select(s => s.FolderId).SingleOrDefaultAsync() ?? "";
        }
        async Task<ReceiptImage> Stored(string file)
        {
            await using var db = await factory.CreateDbContextAsync();
            return await db.ReceiptImages.AsNoTracking().SingleAsync(i => i.FileId == file);
        }
        async Task<HttpStatusCode> Picture(long id) => (await client.GetAsync($"/kvitteringer/billeder/{id}")).StatusCode;

        // The settings offer the folders the service account can see, the configured one in use.
        var settings = await client.GetStringAsync("/indstillinger");
        Require(settings.Contains("<option value=\"folder\" selected>Testmappen</option>"));
        Require(settings.Contains("<option value=\"trip\">Testmappen › Rejser</option>") && !settings.Contains("id=\"folder\" disabled"));

        drive.Files.Add(FakeDrive.Image("b", "Rejsebilag.png") with { Id = "secret-file-trip", Folder = "trip" });
        await pipeline.Import(default);
        var home = await Stored("secret-file-a");
        Require(home.FolderId == "folder" && await Picture(home.ReceiptImageId) == HttpStatusCode.OK);
        await using (var db = await factory.CreateDbContextAsync()) Require(await db.ReceiptImages.CountAsync() == 3);

        // Only a folder from the list is taken, and only from these pages.
        foreach (var other in new[] { "somewhere-else", "", "not/a/folder", "trip' or '1'='1" })
            Require(await Choose(other) == HttpStatusCode.BadRequest && await Chosen() == "");

        Require(await Choose("trip") == HttpStatusCode.OK && await Chosen() == "trip" && await pipeline.Folder(default) == "trip");
        drive.Requests.Clear();
        Require((await pipeline.Import(default)).Added == 1);
        var trip = await Stored("secret-file-trip");
        Require(trip.FolderId == "trip" && drive.Requests.All(r => !r.Contains("'folder' in parents")));
        // What was imported before stays, with its own folder, and is still served and read.
        Require((await Stored("secret-file-a")).IsCurrent && (await Stored("secret-file-a")).FolderId == "folder");
        Require(await Picture(home.ReceiptImageId) == HttpStatusCode.OK && await Picture(trip.ReceiptImageId) == HttpStatusCode.OK);
        options.Enabled = true;
        await pipeline.RunAutomatic(default);
        Require((await Stored("secret-file-a")).Status == ReceiptPipeline.Read && (await Stored("secret-file-trip")).Status == ReceiptPipeline.Read);

        // The folder view shows the chosen folder.
        var view = await client.GetStringAsync("/kvitteringer/drev");
        Require(view.Contains("Rejsebilag.png") && !view.Contains("Syntetisk 01.png"));

        // A file moved out of the folder it came from is not served, also when the other folder is the chosen one.
        drive.Files = drive.Files.Select(f => f.Id == "secret-file-a" ? f with { Folder = "trip" } : f).ToList();
        Require(await Picture(home.ReceiptImageId) == HttpStatusCode.NotFound);
        // Once an import has listed it there, it belongs to that folder.
        await pipeline.Import(default);
        Require((await Stored("secret-file-a")).FolderId == "trip" && await Picture(home.ReceiptImageId) == HttpStatusCode.OK);

        // Back to the configured folder, which is stored as no choice.
        Require(await Choose("folder") == HttpStatusCode.OK && await Chosen() == "" && await pipeline.Folder(default) == "folder");
        options.Enabled = false;
    }
}
