using System.Net;
using Microsoft.EntityFrameworkCore;

// Synthetic only. Default: LocalDB checks. --browser hosts the pages for Playwright. --example prints one page.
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
builder.Services.AddSingleton(_ => new ReceiptDrive(new HttpClient(drive), "folder", _ => Task.FromResult("synthetic")));
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(provider => new DocumentAnalyzer(new HttpClient(azure), new Uri(FakeAnalyzer.Endpoint),
    _ => Task.FromResult("synthetic-ai"), TimeSpan.Zero, provider.GetRequiredService<ILogger<ReceiptPipeline>>()));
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
}
// The production guard, so a browser form that loses its Origin header fails here too.
app.UseOwnerGuard(azure: false, local: true, owner: null);
app.MapReceiptRoutes();

if (browser)
{
    await Reset();
    app.MapPost("/test/reset", async () => { await Reset(); return Results.Ok(); });
    app.MapPost("/test/analysis/{on:bool}", (bool on) => { options.Enabled = on; return Results.Ok(); });
    app.MapPost("/test/fail", () => { azure.FailNext = 1; return Results.Ok(); });
    app.Run("http://127.0.0.1:53219");
    return;
}

try
{
    await MigrationCheck.Run();
    await Reset();
    app.Urls.Add("http://127.0.0.1:0");
    await app.StartAsync();
    using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
    client.DefaultRequestHeaders.Add("Origin", app.Urls.First());
    await Checks.Run(client, factory, pipeline, app.Services.GetRequiredService<DocumentAnalyzer>(), options, drive, azure, logs, Reset);
    await app.StopAsync();
    Console.WriteLine("Receipt import, reading and safety checks passed.");
}
finally
{
    await using var db = Db();
    await db.Database.EnsureDeletedAsync();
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
