using System.Net;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

// The one-way copy and the local app over it, with synthetic data only. The source is a LocalDB database standing in
// for Azure, Drive is the tests' stand-in and nothing leaves the PC.
static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
{ if (!result) throw new Exception("Local check failed: " + check); }

var suffix = Guid.NewGuid().ToString("N")[..12];
string sourceName = "AlfredSource_" + suffix, copyName = "AlfredCopy_" + suffix, seedName = "AlfredSeed_" + suffix;
var sourceConnection = $@"Server=(localdb)\MSSQLLocalDB;Database={sourceName};Integrated Security=true";
AlfredDb Db(string connection) => new(new DbContextOptionsBuilder<AlfredDb>().UseSqlServer(connection).Options);
AlfredDb Source() => Db(sourceConnection);
AlfredDb Copy() => Db(RealCopy.LocalDatabase(copyName));

var drive = new FakeDrive { PageSize = 100 };
drive.Reset();
var analyzer = new FakeAnalyzer();
ReceiptDrive Drive() => new(new HttpClient(drive, disposeHandler: false), "folder", _ => Task.FromResult("synthetic"));

try
{
    // A source as the deployed app would have it: read receipts, a bank session, keys and a sign-in.
    var builder = WebApplication.CreateBuilder();
    builder.Logging.ClearProviders();
    builder.Configuration["Alfred:Database"] = sourceConnection;
    builder.Services.AddAlfredData(builder.Configuration, cloud: false);
    builder.Services.AddSingleton(_ => Drive());
    builder.Services.AddSingleton(new ReceiptOptions { Enabled = true });
    builder.Services.AddSingleton(services => new DocumentAnalyzer(new HttpClient(analyzer), new Uri(FakeAnalyzer.Endpoint),
        _ => Task.FromResult("synthetic-ai"), TimeSpan.Zero, services.GetRequiredService<ILogger<ReceiptPipeline>>()));
    builder.Services.AddSingleton<ReceiptPipeline>();
    await using (var seed = builder.Build())
    {
        await using var db = Source();
        await db.Database.MigrateAsync();
#pragma warning disable EF1002 // The name is made above from a GUID.
        await db.Database.ExecuteSqlRawAsync($"ALTER DATABASE [{sourceName}] SET ALLOW_SNAPSHOT_ISOLATION ON");
#pragma warning restore EF1002
        var bank = new SourceConnection { Provider = BankStore.Provider, ExternalId = "DK/Testbank", Name = "Testbank",
            ProtectedSession = "synthetic-session", Status = BankStore.Connected, NextDueUtc = DateTime.UtcNow.AddHours(-1),
            LeaseId = Guid.NewGuid(), LeaseUntilUtc = DateTime.UtcNow, ConsentUntilUtc = DateTime.UtcNow.AddDays(90) };
        db.Add(bank);
        db.Add(new AppUser { Role = "Owner" });
        await db.SaveChangesAsync();
        var account = new Account { ConnectionId = bank.ConnectionId, ExternalAccountId = "synthetic", Name = "Testkonto", Balance = 100, BalanceType = "CLBD" };
        db.Add(account);
        db.Add(new Microsoft.AspNetCore.DataProtection.EntityFrameworkCore.DataProtectionKey { FriendlyName = "synthetic", Xml = "<key/>" });
        db.AulaConnections.Add(new() { Id = 1, ProtectedSession = "synthetic-aula-session" });
        db.AulaParts.Add(new() { Key = "posts", Json = "[]" });
        await db.SaveChangesAsync();
        db.Add(new Posting { AccountId = account.AccountId, ExternalPostingId = "p1", BookingDate = new(2026, 1, 2), Amount = -37.50m, Description = "Testkøbmanden" });
        await db.SaveChangesAsync();
        var pipeline = seed.Services.GetRequiredService<ReceiptPipeline>();
        await pipeline.Import(default);
        await pipeline.RunAutomatic(default);
    }

    static async Task<Dictionary<string, int>> Counts(AlfredDb db) => new()
    {
        ["connections"] = await db.SourceConnections.CountAsync(), ["accounts"] = await db.Accounts.CountAsync(),
        ["postings"] = await db.Postings.CountAsync(), ["receipts"] = await db.Receipts.CountAsync(),
        ["images"] = await db.ReceiptImages.CountAsync(), ["readings"] = await db.ImageExtractions.CountAsync(),
        ["merged"] = await db.ReceiptExtractions.CountAsync(), ["lines"] = await db.ReceiptLines.CountAsync(),
        ["inputs"] = await db.ExtractionInputs.CountAsync(), ["submissions"] = await db.ReceiptSubmissions.CountAsync()
    };
    Dictionary<string, int> expected;
    await using (var db = Source()) expected = await Counts(db);
    Require(expected["images"] == 3 && expected["merged"] > 0 && expected["lines"] > 0);

    // The copy holds every row and none of the secrets, and the source is as before.
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy())
    {
        Require((await Counts(db)).SequenceEqual(expected));
        var bank = await db.SourceConnections.SingleAsync(c => c.Provider == BankStore.Provider);
        Require(bank is { ProtectedSession: null, LeaseId: null, LeaseUntilUtc: null, NextDueUtc: null });
        Require(!await db.DataProtectionKeys.AnyAsync() && !await db.AppUsers.AnyAsync());
        // What was fetched from Aula is shown; the login stays in Azure, the only place that may renew it.
        Require(!await db.AulaConnections.AnyAsync() && await db.AulaParts.CountAsync() == 1);
    }
    await using (var db = Source())
    {
        Require((await Counts(db)).SequenceEqual(expected));
        Require((await db.SourceConnections.SingleAsync(c => c.Provider == BankStore.Provider)).ProtectedSession == "synthetic-session");
        Require(await db.DataProtectionKeys.CountAsync() == 1);
        Require((await db.AulaConnections.SingleAsync()).ProtectedSession == "synthetic-aula-session");
    }

    // A new copy overwrites what was changed locally. A new receipt gets an ID of its own.
    await using (var db = Copy()) await db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.Name, "Rettet lokalt"));
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy())
    {
        Require((await db.Accounts.SingleAsync()).Name == "Testkonto" && (await Counts(db)).SequenceEqual(expected));
        var added = new Receipt();
        db.Add(added);
        await db.SaveChangesAsync();
        Require(await db.Receipts.CountAsync(r => r.ReceiptId == added.ReceiptId) == 1);
        db.Remove(added);
        await db.SaveChangesAsync();
    }
    // A copy never organised locally takes the source's groups and names.
    await using (var db = Source())
    {
        var group = db.Add(new AccountGroup { Name = "Fra kilden", Position = 1 }).Entity;
        await db.SaveChangesAsync();
        await db.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.AccountGroupId, group.AccountGroupId).SetProperty(a => a.CustomName, "Kildens navn"));
    }
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy())
        Require((await db.Accounts.SingleAsync()).CustomName == "Kildens navn" && await db.AccountGroups.AnyAsync(g => g.Name == "Fra kilden"));
    foreach (var name in new[] { "AlfredLocal", "Other", "Alfred;Server=tcp:x" })
    {
        try { RealCopy.LocalDatabase(name); Require(false); }
        catch (ArgumentException) { }
    }

    // The app over the copy: pictures through the Drive code, and nothing else reaching out.
    drive.Requests.Clear();
    var sent = analyzer.Requests.Count;
    await using (var app = await CopiedData.Build(copyName, Drive(), "http://127.0.0.1:0"))
    {
        await app.StartAsync();
        Require(app.Services.GetService<DocumentAnalyzer>() == null && !app.Services.GetRequiredService<ReceiptPipeline>().AnalysisEnabled);
        Require(!app.Services.GetServices<IHostedService>().Any(s => s is BankSyncWorker or ReceiptWorker or ChargePointWorker));
        // The owner's start asks for the public charge points. These checks do not, so they never reach clever.dk.
        await using (var withPoints = await CopiedData.Build(copyName, Drive(), "http://127.0.0.1:0", chargePoints: true))
            Require(withPoints.Services.GetServices<IHostedService>().Any(s => s is ChargePointWorker));
        try { await app.Services.GetRequiredService<EnableBanking>().Call("aspsps?country=DK", default); Require(false); }
        catch (HttpRequestException) { }

        var address = app.Urls.First();
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new(address) };
        async Task<HttpStatusCode> Post(string path, params (string, string)[] form)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path)
            { Content = new FormUrlEncodedContent(form.Select(f => KeyValuePair.Create(f.Item1, f.Item2))) };
            request.Headers.Add("Origin", address);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }
        long accountId, imageId;
        await using (var db = Copy())
        {
            accountId = (await db.Accounts.SingleAsync()).AccountId;
            imageId = (await db.ReceiptImages.OrderBy(i => i.ReceiptImageId).FirstAsync()).ReceiptImageId;
        }
        foreach (var path in new[] { "/", "/konti", $"/konti/{accountId}", "/kvitteringer", "/kvitteringer/uidentificerede", "/indstillinger" })
            Require((await client.GetAsync(path)).StatusCode == HttpStatusCode.OK);
        var picture = await client.GetAsync($"/kvitteringer/billeder/{imageId}");
        Require(picture.StatusCode == HttpStatusCode.OK && picture.Content.Headers.ContentType!.MediaType == "image/png");
        Require(drive.Downloads == 1);

        // Groups, names and order saved in the local copy are marked, so a refresh keeps them. A new group goes
        // first here and the default one is renamed.
        long source;
        await using (var db = Copy()) source = (await db.AccountGroups.SingleAsync(g => g.Name == "Fra kilden")).AccountGroupId;
        Require(await Post("/konti/grupper", ("group", "new1"), ("group-new1-name", "Lokal gruppe"), ("members-new1", accountId.ToString()),
            ("group", "1"), ("group-1-name", "Resten"), ("deleted", source.ToString()), ($"account-{accountId}-name", "Mit navn")) == HttpStatusCode.OK);

        Require(await Post("/konti/connect", ("bank", "Testbank")) == HttpStatusCode.Conflict);
        Require((await client.GetAsync("/live/bank/callback?code=synthetic&state=x")).StatusCode == HttpStatusCode.Conflict);
        Require(await Post("/konti/raa") == HttpStatusCode.Conflict);
        await using (var db = Copy()) await db.ReceiptImages.Where(i => i.ReceiptImageId == imageId)
            .ExecuteUpdateAsync(u => u.SetProperty(i => i.Status, ReceiptPipeline.Pending));
        Require(await Post($"/kvitteringer/{imageId}/analyze", ("confirm", "yes")) == HttpStatusCode.Conflict);
        // Listing the folder is read-only and works as in Azure. It reads and sends nothing.
        Require(await Post("/kvitteringer/import") == HttpStatusCode.OK);
        await using (var db = Copy()) Require(await db.ReceiptSubmissions.CountAsync() == expected["submissions"]);
        Require(analyzer.Requests.Count == sent);
        await app.StopAsync();
    }

    // The refresh keeps them, also when the source has another organisation and a new account.
    await using (var db = Source())
    {
        var bank = await db.SourceConnections.SingleAsync(c => c.Provider == BankStore.Provider);
        db.Add(new AccountGroup { Name = "Senere i kilden", Position = 2 });
        db.Add(new Account { ConnectionId = bank.ConnectionId, ExternalAccountId = "later", Name = "Ny konto", Position = 7,
            AccountGroupId = (await db.AccountGroups.SingleAsync(g => g.Name == "Fra kilden")).AccountGroupId });
        await db.SaveChangesAsync();
    }
    for (var run = 0; run < 2; run++)
    {
        await RealCopy.Run(sourceConnection, null, copyName);
        await using var db = Copy();
        var kept = await db.Accounts.SingleAsync(a => a.ExternalAccountId == "synthetic");
        var group = await db.AccountGroups.SingleAsync(g => g.AccountGroupId == kept.AccountGroupId);
        Require(kept.CustomName == "Mit navn" && group.Name == "Lokal gruppe" && kept.Balance == 100);
        Require(!await db.AccountGroups.AnyAsync(g => g.Name == "Senere i kilden"));
        Require((await db.AccountGroups.OrderBy(g => g.Position).Select(g => g.Name).ToListAsync()).SequenceEqual(["Lokal gruppe", "Resten"]));
        // An account the source added since has no local choices and starts in the default group.
        Require((await db.Accounts.SingleAsync(a => a.ExternalAccountId == "later")).AccountGroupId == 1);
    }

    // Category choices and rules made in the copy survive a refresh.
    long line;
    await using (var db = Copy())
    {
        line = (await db.ReceiptLines.OrderBy(l => l.ReceiptLineId).FirstAsync()).ReceiptLineId;
        db.Add(new CategoryRule { Source = CategoryRule.Private, CategoryId = 101, Pattern = "testkøb", Priority = 10000 });
        db.Add(new LineClassification { ReceiptLineId = line, CategoryId = 102, Source = CategoryRule.Owner });
        await db.SaveChangesAsync();
        await db.Postings.Where(p => p.ExternalPostingId == "p1").ExecuteUpdateAsync(u => u
            .SetProperty(p => p.CategoryId, 103L).SetProperty(p => p.ManualCategory, true));
    }
    for (var run = 0; run < 2; run++)
    {
        await RealCopy.Run(sourceConnection, null, copyName);
        await using var db = Copy();
        Require(await db.CategoryRules.AnyAsync(r => r.Source == CategoryRule.Private && r.Pattern == "testkøb"));
        Require(await db.Postings.AnyAsync(p => p.ExternalPostingId == "p1" && p.ManualCategory && p.CategoryId == 103));
        Require(await db.LineClassifications.AnyAsync(c => c.ReceiptLineId == line && c.CategoryId == 102));
    }
    // A source without categories, an older version, leaves the app's own in the copy.
    await using (var db = Copy())
    {
        await db.LineClassifications.ExecuteDeleteAsync();
        await db.CategoryRules.Where(r => r.Source != CategoryRule.Builtin).ExecuteDeleteAsync();
        await db.Postings.ExecuteUpdateAsync(u => u.SetProperty(p => p.ManualCategory, false).SetProperty(p => p.CategoryId, (long?)null));
    }
    await using (var db = Source())
    {
        await db.CategoryRules.ExecuteDeleteAsync();
        await db.Categories.Where(c => c.ParentCategoryId != null).ExecuteDeleteAsync();
        await db.Categories.ExecuteDeleteAsync();
    }
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy()) Require(await db.Categories.CountAsync() > 30 && await db.CategoryRules.AnyAsync());

    // Trips and known places typed in the copy are kept by a refresh. A copy without any takes the source's.
    await using (var db = Source())
    {
        db.Add(new KnownPlace { Name = "Fra kilden", Latitude = 55.5, Longitude = 11.3, Diameter = 100 });
        await db.SaveChangesAsync();
    }
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy())
    {
        Require((await db.KnownPlaces.SingleAsync()).Name == "Fra kilden");
        await db.KnownPlaces.ExecuteUpdateAsync(u => u.SetProperty(p => p.Name, "Lokalt sted"));
        var trip = db.Add(new Trip { StartUtc = new(2026, 1, 4, 7, 0, 0), EndUtc = new(2026, 1, 4, 8, 0, 0), Km = 5 }).Entity;
        await db.SaveChangesAsync();
        db.Add(new TripEnd { TripId = trip.TripId, Address = "Eksempelvej 1" });
        await db.SaveChangesAsync();
    }
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy())
        Require((await db.KnownPlaces.SingleAsync()).Name == "Lokalt sted" && await db.Trips.CountAsync() == 1 && await db.TripEnds.CountAsync() == 1);

    // A built-in exercise edited here is training typed here too.
    await using (var db = Copy()) await db.Exercises.Where(e => e.ExerciseId == 3).ExecuteUpdateAsync(u => u.SetProperty(e => e.Name, "Mit bænkpres"));
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy())
    {
        Require((await db.Exercises.SingleAsync(e => e.ExerciseId == 3)).Name == "Mit bænkpres");
        await db.Exercises.Where(e => e.ExerciseId == 3).ExecuteUpdateAsync(u => u.SetProperty(e => e.Name, "Bænkpres").SetProperty(e => e.Deleted, true));
    }
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy())
    {
        Require((await db.Exercises.SingleAsync(e => e.ExerciseId == 3)).Deleted);
        await db.Exercises.Where(e => e.ExerciseId == 3).ExecuteUpdateAsync(u => u.SetProperty(e => e.Deleted, false));
    }

    // Training is kept in the same way.
    await using (var db = Source())
    {
        db.Add(new WorkoutTemplate { Name = "Fra kilden" });
        await db.SaveChangesAsync();
    }
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy())
    {
        Require((await db.WorkoutTemplates.SingleAsync()).Name == "Fra kilden" && await db.Exercises.CountAsync() == 11);
        await db.WorkoutTemplates.ExecuteUpdateAsync(u => u.SetProperty(t => t.Name, "Lokal skabelon"));
    }
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy()) Require((await db.WorkoutTemplates.SingleAsync()).Name == "Lokal skabelon");

    // Chats with Alfred made in the copy are kept by a refresh.
    await using (var db = Copy())
    {
        var chat = db.Add(new ChatThread { Title = "Lokal chat", CreatedUtc = new(2026, 1, 5), UpdatedUtc = new(2026, 1, 5) }).Entity;
        await db.SaveChangesAsync();
        db.Add(new ChatMessage { ChatId = chat.ChatId, Role = ChatMessage.User, Text = "Lokalt spørgsmål", CreatedUtc = new(2026, 1, 5) });
        await db.SaveChangesAsync();
    }
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy())
    {
        Require((await db.ChatThreads.SingleAsync()).Title == "Lokal chat" && (await db.ChatMessages.SingleAsync()).Text == "Lokalt spørgsmål");
    }

    // Comments and links written in the copy are kept by a refresh, while the source's own still arrive.
    long noted;
    await using (var db = Source())
    {
        noted = (await db.Accounts.OrderBy(a => a.AccountId).FirstAsync()).AccountId;
        foreach (var key in new[] { "note-a", "note-b", "note-c" })
            db.Add(new Posting { AccountId = noted, ExternalPostingId = key, Amount = -10, BookingDate = new(2026, 1, 5), Description = key });
        await db.SaveChangesAsync();
        (await db.Postings.SingleAsync(p => p.ExternalPostingId == "note-c")).Comment = "Fra kilden";
        await db.SaveChangesAsync();
    }
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy())
    {
        var a = await db.Postings.SingleAsync(p => p.ExternalPostingId == "note-a");
        var b = await db.Postings.SingleAsync(p => p.ExternalPostingId == "note-b");
        Require((await db.Postings.SingleAsync(p => p.ExternalPostingId == "note-c")).Comment == "Fra kilden");
        a.Comment = "Skrevet lokalt";
        var written = await db.Receipts.FirstAsync(r => db.ReceiptImages.Any(i => i.ReceiptId == r.ReceiptId));
        written.Comment = "Bon skrevet lokalt";
        await db.SaveChangesAsync();
        (a.LinkedPostingId, b.LinkedPostingId) = (b.PostingId, a.PostingId);
        await db.SaveChangesAsync();
    }
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy())
    {
        var a = await db.Postings.SingleAsync(p => p.ExternalPostingId == "note-a");
        var b = await db.Postings.SingleAsync(p => p.ExternalPostingId == "note-b");
        Require(a.Comment == "Skrevet lokalt" && a.LinkedPostingId == b.PostingId && b.LinkedPostingId == a.PostingId);
        Require(await db.Receipts.CountAsync(r => r.Comment == "Bon skrevet lokalt") == 1);
        Require((await db.Postings.SingleAsync(p => p.ExternalPostingId == "note-c")).Comment == "Fra kilden");
    }

    // A copy without a budget takes the source's. One with a budget keeps it, with its links and account.
    var costId = Guid.NewGuid();
    await using (var db = Source())
    {
        db.Add(new BudgetYear { Year = 2026, Opening = 10, Revision = 3 });
        var section = db.Add(new BudgetSection { BudgetSectionId = Guid.NewGuid(), Year = 2026, Name = "Fra kilden" }).Entity;
        db.Add(new BudgetCost { BudgetCostId = costId, BudgetSectionId = section.BudgetSectionId, Name = "Husleje" });
        db.Add(new BudgetAmount { BudgetCostId = costId, Month = 1, Amount = -10 });
        await db.SaveChangesAsync();
    }
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy())
    {
        Require((await db.Set<BudgetSection>().SingleAsync()).Name == "Fra kilden" && (await db.Set<BudgetYear>().SingleAsync()).Revision == 3);
        await db.Set<BudgetSection>().ExecuteUpdateAsync(u => u.SetProperty(x => x.Name, "Lokal sektion"));
        var a = await db.Postings.SingleAsync(p => p.ExternalPostingId == "note-a");
        db.Add(new BudgetLink { PostingId = a.PostingId, Year = 2026, Month = 1, BudgetCostId = costId });
        db.Add(new BudgetSetting { AccountId = a.AccountId });
        await db.SaveChangesAsync();
    }
    await RealCopy.Run(sourceConnection, null, copyName);
    await using (var db = Copy())
    {
        var a = await db.Postings.SingleAsync(p => p.ExternalPostingId == "note-a");
        Require((await db.Set<BudgetSection>().SingleAsync()).Name == "Lokal sektion");
        Require(await db.Set<BudgetLink>().CountAsync(x => x.PostingId == a.PostingId && x.BudgetCostId == costId) == 1);
        Require((await db.Set<BudgetSetting>().SingleAsync()).AccountId == a.AccountId);
    }

    // The synthetic data of a fresh local database shows the mockup's groups.
    var synthetic = WebApplication.CreateBuilder();
    synthetic.Logging.ClearProviders();
    synthetic.Configuration["Alfred:Database"] = $@"Server=(localdb)\MSSQLLocalDB;Database={seedName};Integrated Security=true";
    using (var key = System.Security.Cryptography.RSA.Create(2048))
    {
        synthetic.Configuration["Bank:PrivateKey"] = key.ExportPkcs8PrivateKeyPem();
        synthetic.Configuration["Bank:ApplicationId"] = Guid.NewGuid().ToString();
        synthetic.Configuration["Bank:RedirectUri"] = "https://localhost:7443/live/bank/callback";
        synthetic.Services.AddAlfredData(synthetic.Configuration, cloud: false);
        SyntheticBank.Add(synthetic.Services, synthetic.Configuration);
        await using var app = synthetic.Build();
        await using var db = Db(synthetic.Configuration["Alfred:Database"]!);
        await db.Database.MigrateAsync();
        await SyntheticBank.Seed(app.Services, default);
        var groups = await db.AccountGroups.OrderBy(g => g.Position).ToListAsync();
        var accounts = await db.Accounts.OrderBy(a => a.Position).ToListAsync();
        Require(groups.Where(g => accounts.Any(a => a.AccountGroupId == g.AccountGroupId)).Select(g => g.Name)
            .SequenceEqual(["Nemkonto", "Hverdagsforbrug", "Opsparing", "Lån"]));
        Require(accounts.Count == 11 && accounts.All(a => a.AccountGroupId != 1 && a.Balance != null));
    }

    // Without saved settings or a Google sign-in there are no pictures and no call is made.
    using var none = CopiedData.LocalDrive(Path.Combine(AppContext.BaseDirectory, "no-such-settings.json"));
    Require(none.Folder == null && await none.FolderName("folder", default) == "");

    // Every way the Google sign-in can fail names its own reason. A later sign-in works without a restart.
    var files = Directory.CreateTempSubdirectory("alfred-local-");
    try
    {
        var settings = Path.Combine(files.FullName, "drive.json");
        var signIn = Path.Combine(files.FullName, "adc.json");
        File.WriteAllText(settings, """{"folder":"folder","account":"sample@demo.iam.gserviceaccount.com"}""");
        var google = new FakeGoogle();
        using var local = CopiedData.LocalDrive(settings, signIn, google);
        async Task<DriveAccessException?> Refused()
        {
            // Every case here stops at the sign-in, so Drive itself is never asked.
            try { await local.Images("folder", default); }
            catch (DriveAccessException e) { return e; }
            return null;
        }
        var missing = await Refused();
        Require(missing is { Code: "no-sign-in" } && missing.Message.Contains("application-default login") && google.Calls == 0);

        File.WriteAllText(signIn, """{"type":"authorized_user","client_id":"synthetic","client_secret":"synthetic","refresh_token":"synthetic"}""");
        var written = DateTime.UtcNow.AddMinutes(-10);
        foreach (var (code, step, status, body) in new (string, string, int, string)[]
        {
            ("sign-in-expired", "token", 400, """{"error":"invalid_grant","error_description":"Token has been expired or revoked."}"""),
            ("missing-scope", "impersonate", 403, """{"error":{"code":403,"status":"PERMISSION_DENIED","message":"Request had insufficient authentication scopes.","details":[{"reason":"ACCESS_TOKEN_SCOPE_INSUFFICIENT"}]}}"""),
            ("api-disabled", "impersonate", 403, """{"error":{"code":403,"status":"PERMISSION_DENIED","message":"IAM Service Account Credentials API has not been used in project 1 before or it is disabled.","details":[{"reason":"SERVICE_DISABLED"}]}}"""),
            ("not-permitted", "impersonate", 403, """{"error":{"code":403,"status":"PERMISSION_DENIED","message":"Permission 'iam.serviceAccounts.getAccessToken' denied on resource."}}""")
        })
        {
            google.Fail(step, status, body);
            // A new sign-in rewrites the file, and the app reads it again.
            File.SetLastWriteTimeUtc(signIn, written = written.AddSeconds(1));
            var refused = await Refused();
            Require(refused?.Code == code);
            Require(!refused!.Message.Contains("synthetic") && !refused.Message.Contains("sample@"));
        }
    }
    finally { files.Delete(true); }

    Console.WriteLine("Local copy checks passed.");
}
finally
{
    SqlConnection.ClearAllPools();
    foreach (var name in new[] { sourceName, copyName, seedName })
    {
        await using var db = Db($@"Server=(localdb)\MSSQLLocalDB;Database={name};Integrated Security=true");
        await db.Database.EnsureDeletedAsync();
    }
}

// Google's sign-in and impersonation endpoints, synthetic.
sealed class FakeGoogle : Google.Apis.Http.HttpClientFactory
{
    string step = "", body = "";
    int status;
    public int Calls;
    public void Fail(string at, int with, string answer) => (step, status, body) = (at, with, answer);
    protected override HttpMessageHandler CreateHandler(Google.Apis.Http.CreateHttpClientArgs args) => new Handler(this);
    sealed class Handler(FakeGoogle google) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            google.Calls++;
            var at = request.RequestUri!.Host.StartsWith("iamcredentials", StringComparison.Ordinal) ? "impersonate" : "token";
            var (code, answer) = at == google.step ? (google.status, google.body) : (200, at == "token"
                ? """{"access_token":"synthetic","expires_in":3600,"token_type":"Bearer"}"""
                : """{"accessToken":"synthetic","expireTime":"2099-01-01T00:00:00Z"}""");
            return Task.FromResult(new HttpResponseMessage((HttpStatusCode)code)
            { Content = new StringContent(answer, System.Text.Encoding.UTF8, "application/json") });
        }
    }
}
