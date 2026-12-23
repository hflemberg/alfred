using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

// Synthetic browser host. --saved adds a throwaway LocalDB database; the default is the in-memory preview.
var saved = args.Contains("--saved");
var port = saved ? 53218 : 53217;
var builder = WebApplication.CreateBuilder(args.Where(a => a != "--saved").ToArray());
builder.Logging.ClearProviders();
using var key = RSA.Create(2048);
builder.Configuration["Bank:PrivateKey"] = key.ExportPkcs8PrivateKeyPem();
builder.Configuration["Bank:ApplicationId"] = Guid.NewGuid().ToString();
builder.Configuration["Bank:RedirectUri"] = $"http://127.0.0.1:{port}/live/bank/callback";
var provider = new FakeProvider();
if (saved)
{
    builder.Configuration["Alfred:Database"] = @"Server=(localdb)\MSSQLLocalDB;Database=AlfredBankBrowser;Integrated Security=true";
    builder.Services.AddAlfredData(builder.Configuration, cloud: false);
    builder.Services.AddSingleton(_ => new EnableBanking(builder.Configuration, provider));
    builder.Services.AddSingleton<BankStore>();
}
var app = builder.Build();
if (saved)
{
    await using var db = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync();
    await db.Database.EnsureDeletedAsync();
    await db.Database.MigrateAsync();
    var store = app.Services.GetRequiredService<BankStore>();
    var hub = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "live.html"), Encoding.UTF8);
    app.MapGet("/live", async (CancellationToken ct) => Results.Content(
        hub.Replace("<!--notice-->", await SavedBankPages.HubNotice(store, ct)), "text/html; charset=utf-8"));
    app.MapPost("/test/expire", async (CancellationToken ct) =>
    {
        provider.Expired = true;
        await using var context = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync(ct);
        await context.SourceConnections.ExecuteUpdateAsync(u => u.SetProperty(c => c.NextDueUtc, DateTime.UtcNow.AddMinutes(-1)), ct);
        await store.SyncDue(ct);
        return Results.Ok();
    });
    // A run after a long pause where the bank returns less than asked for.
    app.MapPost("/test/partial/{on:bool}", async (bool on, CancellationToken ct) =>
    {
        provider.Partial = on;
        if (!on) return Results.Ok();
        await using var context = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync(ct);
        await context.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.SyncedUtc, DateTime.UtcNow.AddDays(-200)), ct);
        await context.SourceConnections.ExecuteUpdateAsync(u => u.SetProperty(c => c.NextDueUtc, DateTime.UtcNow.AddMinutes(-1)), ct);
        await store.SyncDue(ct);
        return Results.Ok();
    });
}
app.MapBankRoutes(provider);
app.Run($"http://127.0.0.1:{port}");
