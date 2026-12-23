using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;

// The app on the owner's own PC: the pages and logic of Alfred.Draft, a LocalDB database with synthetic data, and
// stand-ins instead of the bank, Google Drive and Document Intelligence. --reset starts the data over.

// The owner is not asked to sign in here, so this must never answer anyone but this PC.
if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME")))
{
    Console.Error.WriteLine("Alfred.Local only runs on a developer's own PC, never in App Service.");
    return 1;
}
const string Address = "https://localhost:7443";
var reset = args.Contains("--reset");

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
builder.Logging.AddFilter(AlfredLogging.Allows);
using var key = RSA.Create(2048);
// Set here so that nothing from the environment can point the local app at real services or data.
builder.Configuration["Alfred:Database"] = @"Server=(localdb)\MSSQLLocalDB;Database=AlfredLocal;Integrated Security=true";
builder.Configuration["Alfred:DataProtectionKey"] = "";
builder.Configuration["Bank:PrivateKey"] = key.ExportPkcs8PrivateKeyPem();
builder.Configuration["Bank:PrivateKeyPath"] = "";
builder.Configuration["Bank:ApplicationId"] = Guid.NewGuid().ToString();
builder.Configuration["Bank:RedirectUri"] = Address + "/live/bank/callback";

var drive = new FakeDrive { PageSize = 100 };
var analyzer = new FakeAnalyzer();
drive.Files = SyntheticFiles();
builder.Services.AddAlfredData(builder.Configuration, cloud: false);
builder.Services.AddSingleton(_ => new EnableBanking(builder.Configuration, new FakeBank()));
builder.Services.AddSingleton<BankStore>();
builder.Services.AddSingleton(_ => new ReceiptDrive(new HttpClient(new NamedFolder(drive)), "folder", _ => Task.FromResult("synthetic")));
builder.Services.AddSingleton(new ReceiptOptions { Enabled = true });
builder.Services.AddSingleton(services => new DocumentAnalyzer(new HttpClient(new PlainMerchant(analyzer)), new Uri(FakeAnalyzer.Endpoint),
    _ => Task.FromResult("synthetic-ai"), TimeSpan.Zero, services.GetRequiredService<ILogger<ReceiptPipeline>>()));
builder.Services.AddSingleton<ReceiptPipeline>();
builder.WebHost.UseUrls(Address);
var app = builder.Build();

await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync())
{
    if (reset) await db.Database.EnsureDeletedAsync();
    await db.Database.MigrateAsync();
    if (!await db.SourceConnections.AnyAsync()) await Seed();
}

// Only this PC, and writes must come from these pages: the guard the deployed app uses in its local mode.
app.UseOwnerGuard(azure: false, local: true, owner: null);
// There is no bank to authorize with, so connecting goes straight back to the accounts.
app.Use((context, next) =>
{
    if (context.Request.Path != "/konti/connect") return next();
    context.Response.Redirect("/konti");
    return Task.CompletedTask;
});
var receipts = app.MapReceiptRoutes();
var bank = app.MapBankRoutes();
app.MapSections(bank.Notice, receipts, bank.Settings);
Console.WriteLine($"Alfred runs on {Address} with synthetic data.");
await app.RunAsync();
return 0;

// Accounts and postings first, so the receipts find their postings. One file is left unread for the owner to try.
async Task Seed()
{
    var store = app.Services.GetRequiredService<BankStore>();
    await store.Sync(await store.SaveConsent("Testbank", FakeBank.Consent(), DateTime.UtcNow.AddDays(180), default), default);
    var pipeline = app.Services.GetRequiredService<ReceiptPipeline>();
    var unread = drive.Files[^1];
    drive.Files.Remove(unread);
    await pipeline.Import(default);
    await pipeline.RunAutomatic(default);
    drive.Files.Add(unread);
    await pipeline.Import(default);
}

// The files must be the same on every start, so pictures can still be shown after a restart.
static List<FakeFile> SyntheticFiles() =>
[
    FakeDrive.Image("a", "Købmand.png"), FakeDrive.Image("b", "Bager.png"),
    FakeDrive.Image("top", "Lang bon 1.png"), FakeDrive.Image("bottom", "Lang bon 2.png"),
    FakeDrive.Image("c", "Utydelig bon.png"),
    FakeDrive.Raw("new", "Ny kvittering.png", "image/png", FakeDrive.Image("a", "").Bytes)
];

// Answers the one question the test stand-in does not: the name of the folder.
sealed class NamedFolder(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        request.RequestUri!.AbsolutePath.EndsWith("/files/folder", StringComparison.Ordinal)
            ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { name = "Syntetisk mappe" }) })
            : base.SendAsync(request, ct);
}

// One synthetic shop name carries markup for the tests of encoding. It would look like a fault here.
sealed class PlainMerchant(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var response = await base.SendAsync(request, ct);
        if (response.Content.Headers.ContentType?.MediaType == "application/json")
            response.Content = new StringContent((await response.Content.ReadAsStringAsync(ct)).Replace(" \\u003Cb\\u003E", ""),
                System.Text.Encoding.UTF8, "application/json");
        return response;
    }
}
