using System.Net;
using Microsoft.EntityFrameworkCore;

// Synthetic only. Default: LocalDB checks. --browser hosts the pages for Playwright. --example prints one page.
// Dates on screenshots stay the same.
Shell.Clock = new FixedClock();
if (args is ["--example", var state]) { Console.OutputEncoding = System.Text.Encoding.UTF8; Console.Write(Examples.Page(state)); return; }

var browser = args.Contains("--browser");
var database = browser ? "AlfredReceiptBrowser" : "AlfredReceiptChecks_" + Guid.NewGuid().ToString("N");
var drive = new FakeDrive();
var azure = new FakeAnalyzer();
drive.Reset();
var logs = new Logs();
var options = new ReceiptOptions();

var builder = WebApplication.CreateBuilder();
builder.Logging.ClearProviders();
builder.Logging.AddProvider(logs);
builder.Logging.AddFilter(AlfredLogging.Allows);
builder.Configuration["Alfred:Database"] = $@"Server=(localdb)\MSSQLLocalDB;Database={database};Integrated Security=true";
builder.Services.AddAlfredData(builder.Configuration, cloud: false);
builder.Services.AddSingleton(_ => new ReceiptDrive(new HttpClient(drive), "folder", _ => Task.FromResult("synthetic"),
    _ => Task.FromResult("synthetic-write")));
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(provider => new DocumentAnalyzer(new HttpClient(azure), new Uri(FakeAnalyzer.Endpoint),
    _ => azure.TokenFails ? throw new InvalidOperationException("secret-detail") : Task.FromResult("synthetic-ai"), TimeSpan.Zero, provider.GetRequiredService<ILogger<ReceiptPipeline>>()));
builder.Services.AddSingleton<ReceiptPipeline>();
await using var app = builder.Build();
var factory = app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>();
var pipeline = app.Services.GetRequiredService<ReceiptPipeline>();
AlfredDb Db() => factory.CreateDbContext();
async Task Reset()
{
    await using var db = Db();
    await db.Database.EnsureDeletedAsync();
    await db.Database.MigrateAsync();
    drive.Reset(); azure.Reset(); drive.Requests.Clear(); options.Enabled = false; options.MonthlyLimit = 450;
    app.Services.GetRequiredService<DocumentAnalyzer>().Resume();
    pipeline.Resume();
}
// The production guard, so a browser form that loses its Origin header fails here too.
app.UseOwnerGuard(azure: false, local: true, owner: null);
app.MapSections(drive: app.MapReceiptRoutes());

if (browser)
{
    await Reset();
    app.MapPost("/test/reset", async () => { await Reset(); return Results.Ok(); });
    app.MapPost("/test/analysis/{on:bool}", (bool on) => { options.Enabled = on; return Results.Ok(); });
    // A picture in another folder the service account has been given.
    app.MapPost("/test/trip", () =>
    {
        drive.Files.Add(FakeDrive.Image("b", "Rejsebilag.png", "trip") with { Id = "secret-file-trip", Folder = "trip" });
        return Results.Ok();
    });
    // A posting that names the shop of picture "b", whose lines do not add up.
    app.MapPost("/test/shop-posting/{amount:int}/{day:int}", async (int amount, int day) =>
    {
        await using var db = Db();
        var account = await db.Accounts.FirstOrDefaultAsync();
        if (account == null) db.Add(account = new Account { Name = "Syntetisk konto" });
        await db.SaveChangesAsync();
        db.Add(new Posting
        { AccountId = account.AccountId, Amount = amount, BookingDate = new(2026, 1, day), Description = "PROEVEBAGEREN TESTBY" });
        await db.SaveChangesAsync();
        return Results.Ok();
    });
    // A synthetic PDF of three pages, written here, to see it drawn on the page.
    app.MapPost("/test/pdf", () =>
    {
        drive.Files = [FakeDrive.Raw("sheets", "Syntetisk faktura.pdf", "application/pdf", SyntheticPdf(3))];
        return Results.Ok();
    });
    app.MapPost("/test/fail", () => { azure.FailNext = 1; return Results.Ok(); });
    // No folder "Slettet", so a picture cannot be moved.
    app.MapPost("/test/no-removed", () => { drive.Folders.RemoveAll(f => f.Id == "removed"); return Results.Ok(); });
    // A long receipt in two overlapping halves beside a complete one.
    // A receipt in another currency.
    app.MapPost("/test/foreign", () => { drive.Files = [FakeDrive.Image("foreign", "Rejse.png")]; return Results.Ok(); });
    app.MapPost("/test/overlap", () =>
    {
        drive.Files = [FakeDrive.Image("a", "Syntetisk 01.png"), FakeDrive.Image("top", "Lang bon 1.png"),
            FakeDrive.Image("bottom", "Lang bon 2.png")];
        return Results.Ok();
    });
    // The owner puts the two parts of the long receipt together and approves them, as on the review page.
    app.MapPost("/test/combine", async (CancellationToken ct) =>
    {
        var parts = (await pipeline.Unidentified(ct)).Where(r => r.FileName.StartsWith("Lang bon", StringComparison.Ordinal))
            .OrderBy(r => r.FileName).Select(r => r.Id).ToList();
        var page = (await pipeline.Draft(parts[0], ct))!;
        await pipeline.Gather(parts[0], page.Revision, [parts[1]], ct);
        page = (await pipeline.Draft(parts[0], ct))!;
        var outcome = await pipeline.Approve(parts[0], page.Revision,
            new(page.Summary.Merchant, page.Summary.Date, page.Summary.Total, "DKK", null, null), ct);
        return outcome == EditOutcome.Done ? Results.Ok() : Results.Conflict();
    });
    // As an earlier version left one: accepted with lines that do not add up, and not saved since.
    app.MapPost("/test/unchecked", async () =>
    {
        await using var db = await factory.CreateDbContextAsync();
        var version = await db.ReceiptExtractions.Where(e => e.Merchant!.StartsWith("Prøvebageren")).OrderByDescending(e => e.ExtractionId).FirstAsync();
        var receipt = await db.Receipts.SingleAsync(r => r.ReceiptId == version.ReceiptId);
        (receipt.GroupingState, receipt.CurrentExtractionId) = ("Auto", version.ExtractionId);
        await db.SaveChangesAsync();
        return Results.Ok();
    });
    app.MapPost("/test/posting/{amount:int}/{day:int}", async (int amount, int day) =>
    {
        await using var db = Db();
        var account = await db.Accounts.FirstOrDefaultAsync();
        if (account == null) db.Add(account = new Account { Name = "Syntetisk konto" });
        await db.SaveChangesAsync();
        db.Add(new Posting
        { AccountId = account.AccountId, Amount = amount, BookingDate = new(2026, 1, day), Description = "Syntetisk kortkøb" });
        await db.SaveChangesAsync();
        return Results.Ok();
    });
    // A posting on a second account, to link across.
    app.MapPost("/test/other/{amount:int}/{day:int}", async (int amount, int day) =>
    {
        await using var db = Db();
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.Name == "Syntetisk opsparing");
        if (account == null) db.Add(account = new Account { Name = "Syntetisk opsparing", Position = 1 });
        await db.SaveChangesAsync();
        db.Add(new Posting
        { AccountId = account.AccountId, Amount = amount, BookingDate = new(2026, 1, day), Description = "Syntetisk overførsel" });
        await db.SaveChangesAsync();
        return Results.Ok();
    });
    // The account page of the saved bank data, for matching from the posting's side.
    app.MapGet("/konti/{id:long}", async (HttpContext context, long id) =>
    {
        var (html, status) = await SavedBankPages.Postings(factory, id, context.Request.Query, context.RequestAborted, pipeline, SavedBankPages.Size(context.Request));
        return Shell.Page(Area.Finance, "<div id=\"bank\">" + html + "</div>", status);
    });
    app.MapPost("/test/round", async (CancellationToken ct) => { await pipeline.RunAutomatic(ct); return Results.Ok(); });
    app.Run("http://127.0.0.1:53219");
    return;
}

try
{
    GroupingChecks.Run();
    ConfirmChecks.Names();
    SecondPassChecks.Pure();
    PhotoChecks.Run();
    await MigrationCheck.Run();
    await Reset();
    app.Urls.Add("http://127.0.0.1:0");
    await app.StartAsync();
    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    client.DefaultRequestHeaders.Add("Origin", app.Urls.First());
    await Checks.Run(client, factory, pipeline, app.Services.GetRequiredService<DocumentAnalyzer>(), options, drive, azure, logs, Reset);
    await BookChecks.Run(client, factory, pipeline, app.Services.GetRequiredService<DocumentAnalyzer>(), options, drive, azure, Reset);
    await SafetyChecks.Run(client, factory, pipeline, app.Services.GetRequiredService<DocumentAnalyzer>(), options, drive, azure, Reset);
    await ResilienceChecks.Run(client, factory, pipeline, app.Services.GetRequiredService<DocumentAnalyzer>(), options, drive, azure, Reset);
    await PictureChecks.Run(client, factory, pipeline, drive, logs.Lines, Reset);
    await DeleteChecks.Run(client, factory, pipeline, options, drive, logs.Lines, Reset);
    await LineChecks.Run(client, factory, pipeline, options, drive, Reset);
    await FolderChecks.Run(client, factory, pipeline, options, drive, Reset);
    await ConfirmChecks.Run(factory, pipeline, options, drive, azure, Reset);
    await SecondPassChecks.Run(factory, pipeline, options, drive, azure, Reset);
    await ApprovalChecks.Run(factory, pipeline, options, drive, azure, Reset);
    await NoteChecks.Run(client, factory, pipeline, options, drive, Reset);
    await app.StopAsync();
    Console.WriteLine("Receipt import, reading, grouping, matching and safety checks passed.");
}
finally
{
    await using var db = Db();
    await db.Database.EnsureDeletedAsync();
}

static byte[] SyntheticPdf(int sheets)
{
    var objects = new List<string> { "<</Type/Catalog/Pages 2 0 R>>",
        $"<</Type/Pages/Kids[{string.Join(' ', Enumerable.Range(0, sheets).Select(i => $"{4 + 2 * i} 0 R"))}]/Count {sheets}>>",
        "<</Type/Font/Subtype/Type1/BaseFont/Helvetica/Encoding/WinAnsiEncoding>>" };
    for (var i = 0; i < sheets; i++)
    {
        var content = $"BT /F 14 Tf 30 380 Td (Fiktiv faktura) Tj 0 -24 Td (Side {i + 1}) Tj ET";
        objects.Add($"<</Type/Page/Parent 2 0 R/MediaBox[0 0 300 424]/Contents {5 + 2 * i} 0 R/Resources<</Font<</F 3 0 R>>>>>>");
        objects.Add($"<</Length {content.Length}>>stream\n{content}\nendstream");
    }
    var pdf = new System.Text.StringBuilder("%PDF-1.4\n");
    var offsets = objects.Select((body, i) => { var at = pdf.Length; pdf.Append($"{i + 1} 0 obj{body}endobj\n"); return at; }).ToList();
    var table = pdf.Length;
    pdf.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n" + string.Concat(offsets.Select(at => $"{at:D10} 00000 n \n"))
        + $"trailer<</Size {objects.Count + 1}/Root 1 0 R>>\nstartxref\n{table}\n%%EOF\n%|pdf");
    return System.Text.Encoding.ASCII.GetBytes(pdf.ToString());
}

sealed class Logs : ILoggerProvider, ILogger
{
    public System.Collections.Concurrent.ConcurrentQueue<string> Lines = new();
    public ILogger CreateLogger(string category) => this;
    public IDisposable? BeginScope<T>(T state) where T : notnull => null;
    public bool IsEnabled(LogLevel level) => true;
    public void Log<T>(LogLevel level, EventId id, T state, Exception? e, Func<T, Exception?, string> format) =>
        Lines.Enqueue(format(state, e) + e);
    public void Dispose() { }
}

sealed class FixedClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 1, 5, 9, 0, 0, TimeSpan.Zero);
}
