using Microsoft.EntityFrameworkCore;

// Categorisation and the figures behind the Analyse tab, over throwaway LocalDB databases with made-up data.
// --browser serves the pages for design/tests/analyse.live.js.
Shell.Clock = new FixedClock(new DateTimeOffset(2026, 12, 15, 23, 30, 0, TimeSpan.Zero));
var browser = args.Contains("--browser");
var database = browser ? "AlfredAnalysisBrowser" : "AlfredAnalysis_" + Guid.NewGuid().ToString("N");
var builder = WebApplication.CreateBuilder(args.Where(a => a != "--browser").ToArray());
builder.Logging.ClearProviders();
builder.Configuration["Alfred:Database"] = $@"Server=(localdb)\MSSQLLocalDB;Database={database};Integrated Security=true";
builder.Services.AddAlfredData(builder.Configuration, cloud: false);
builder.Services.AddSingleton(_ => new ReceiptDrive(new HttpClient(), SyntheticSpending.Folder, _ => throw new InvalidOperationException()));
builder.Services.AddSingleton(new ReceiptOptions());
builder.Services.AddSingleton<ReceiptPipeline>();
if (browser)
{
    // A configured bank that answers nothing, so the account list is the real one.
    using var key = System.Security.Cryptography.RSA.Create(2048);
    builder.Configuration["Bank:PrivateKey"] = key.ExportPkcs8PrivateKeyPem();
    builder.Configuration["Bank:ApplicationId"] = Guid.NewGuid().ToString();
    builder.Configuration["Bank:RedirectUri"] = "http://127.0.0.1:53241/live/bank/callback";
    var bankApi = new EnableBanking(builder.Configuration, new Offline());
    builder.Services.AddSingleton(bankApi);
    builder.Services.AddSingleton<BankStore>();
}
var app = builder.Build();
var factory = app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>();
var pipeline = app.Services.GetRequiredService<ReceiptPipeline>();
await using (var db = await factory.CreateDbContextAsync())
{
    await db.Database.EnsureDeletedAsync();
    await db.Database.MigrateAsync();
    await SyntheticSpending.Seed(db);
}

if (browser)
{
    app.UseOwnerGuard(azure: false, local: true, owner: null);
    app.MapPost("/test/reset", async () =>
    {
        await using var db = await factory.CreateDbContextAsync();
        await SyntheticSpending.Clear(db);
        await SyntheticSpending.Seed(db);
        return Results.Ok();
    });
    var bank = app.MapBankRoutes();
    app.MapSections(bank.Notice, app.MapReceiptRoutes(), bank.Settings);
    await app.RunAsync("http://127.0.0.1:53241");
    return;
}

try
{
    await AnalysisChecks.Run(factory, pipeline);
    Console.WriteLine("Analysis checks passed.");
}
finally
{
    await using var db = await factory.CreateDbContextAsync();
    await db.Database.EnsureDeletedAsync();
}

sealed class Offline : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
        throw new HttpRequestException("There is no bank in this test.");
}

sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
