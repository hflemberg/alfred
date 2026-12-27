using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;

// Synthetic browser host over a throwaway LocalDB database. The default is the app with nothing in it yet; --saved
// adds what the bank tests need to change the data.
var saved = args.Contains("--saved");
var port = saved ? 53218 : 53217;
Shell.Clock = new FixedClock();
var builder = WebApplication.CreateBuilder(args.Where(a => a != "--saved").ToArray());
builder.Logging.ClearProviders();
using var key = RSA.Create(2048);
builder.Configuration["Bank:PrivateKey"] = key.ExportPkcs8PrivateKeyPem();
builder.Configuration["Bank:ApplicationId"] = Guid.NewGuid().ToString();
builder.Configuration["Bank:RedirectUri"] = $"http://127.0.0.1:{port}/live/bank/callback";
var provider = new FakeProvider();
var clock = new Clock();
builder.Configuration["Alfred:Database"] = $@"Server=(localdb)\MSSQLLocalDB;Database={(saved ? "AlfredBankBrowser" : "AlfredAppBrowser")};Integrated Security=true";
builder.Services.AddAlfredData(builder.Configuration, cloud: false);
builder.Services.AddSingleton<TimeProvider>(clock);
builder.Services.AddSingleton(_ => new EnableBanking(builder.Configuration, provider));
builder.Services.AddSingleton<BankStore>();
// A receipt folder that is not connected, so nothing outside this process is read.
builder.Services.AddSingleton(_ => new ReceiptDrive(new HttpClient(), "", _ => throw new InvalidOperationException()));
builder.Services.AddSingleton(new ReceiptOptions());
builder.Services.AddSingleton<ReceiptPipeline>();
var app = builder.Build();
// The same headers and origin check as the application, so forms behave as they do there.
app.UseOwnerGuard(azure: false, local: true, owner: null);
await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync())
{
    await db.Database.EnsureDeletedAsync();
    await db.Database.MigrateAsync();
}
if (saved)
{
    var store = app.Services.GetRequiredService<BankStore>();
    app.MapPost("/test/expire", async (CancellationToken ct) =>
    {
        provider.Expired = true;
        await using var context = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync(ct);
        await context.SourceConnections.ExecuteUpdateAsync(u => u.SetProperty(c => c.NextDueUtc, DateTime.UtcNow.AddMinutes(-1)), ct);
        await store.SyncDue(ct);
        return Results.Ok();
    });
    // What the bank does next, and a last fetch long enough ago that "Opdater" asks it again.
    app.MapPost("/test/bank/{mode}", async (string mode, CancellationToken ct) =>
    {
        provider.Refusal = mode == "limit" ? 429 : mode == "refuse" ? 400 : 0;
        provider.Expired = mode == "expired";
        provider.Newer = mode == "newer";
        await using var context = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync(ct);
        if (mode != "recent") await context.SourceConnections.ExecuteUpdateAsync(u => u.SetProperty(c => c.LastSuccessUtc, DateTime.UtcNow.AddHours(-1)), ct);
        else await context.SourceConnections.ExecuteUpdateAsync(u => u.SetProperty(c => c.LastSuccessUtc, DateTime.UtcNow), ct);
        await context.SourceConnections.ExecuteUpdateAsync(u => u.SetProperty(c => c.LeaseUntilUtc, mode == "running" ? DateTime.UtcNow.AddMinutes(5) : null), ct);
        // Both viewports share the database: take away what this left behind.
        if (mode == "clean")
        {
            await context.Postings.Where(p => p.Description == "Ny butik").ExecuteDeleteAsync(ct);
            await context.Postings.ExecuteUpdateAsync(u => u.SetProperty(p => p.Comment, (string?)null), ct);
        }
        return Results.Ok();
    });
    app.MapGet("/test/present", () => provider.Present);
    // A second synthetic account, so there is an order to change.
    app.MapPost("/test/second", async (CancellationToken ct) =>
    {
        await using var context = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync(ct);
        var first = await context.Accounts.OrderBy(a => a.Position).FirstAsync(ct);
        if (!await context.Accounts.AnyAsync(a => a.ExternalAccountId == "extra", ct))
            context.Add(new Account { ConnectionId = first.ConnectionId, ExternalAccountId = "extra", Name = "Opsparing (ferie)", Number = "0000 0000000002",
                Balance = 2500, BalanceType = "CLBD", Position = 1 });
        await context.SaveChangesAsync(ct);
        return Results.Ok();
    });
    // Both viewports share the database: put groups and own names back.
    app.MapPost("/test/plain", async (CancellationToken ct) =>
    {
        await using var context = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync(ct);
        await context.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.AccountGroupId, 1L).SetProperty(a => a.CustomName, (string?)null), ct);
        await context.AccountGroups.Where(g => g.AccountGroupId != 1).ExecuteDeleteAsync(ct);
        await context.AccountGroups.ExecuteUpdateAsync(u => u.SetProperty(g => g.Name, "Konti").SetProperty(g => g.Position, 0), ct);
        return Results.Ok();
    });
    // Fixed values for screenshots. Consent stays far ahead, so no expiry notice appears.
    app.MapPost("/test/times", async (CancellationToken ct) =>
    {
        await using var context = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync(ct);
        await context.SourceConnections.ExecuteUpdateAsync(u => u
            .SetProperty(c => c.LastSuccessUtc, new DateTime(2026, 1, 5, 8, 30, 0, DateTimeKind.Utc))
            .SetProperty(c => c.ConsentUntilUtc, new DateTime(2099, 6, 30, 10, 0, 0, DateTimeKind.Utc)), ct);
        return Results.Ok();
    });
    // A run long after consent and after a long pause, where the bank may have returned less than it holds.
    app.MapPost("/test/partial/{on:bool}", async (bool on, CancellationToken ct) =>
    {
        provider.Partial = on;
        if (!on) return Results.Ok();
        clock.Offset = TimeSpan.FromHours(3);
        await using var context = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync(ct);
        await context.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.SyncedUtc, DateTime.UtcNow.AddDays(-200)), ct);
        await context.SourceConnections.ExecuteUpdateAsync(u => u.SetProperty(c => c.NextDueUtc, DateTime.UtcNow.AddMinutes(-1)), ct);
        await store.SyncDue(ct);
        clock.Offset = TimeSpan.Zero;
        // The simulated run must not appear to be newer than the next consent.
        await context.Accounts.ExecuteUpdateAsync(u => u.SetProperty(a => a.SyncedUtc, DateTime.UtcNow), ct);
        return Results.Ok();
    });
}
var bank = app.MapBankRoutes(provider);
app.MapSections(bank.Notice, app.MapReceiptRoutes(), bank.Settings);
app.Run($"http://127.0.0.1:{port}");

sealed class Clock : TimeProvider
{
    public TimeSpan Offset;
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
}

sealed class FixedClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 1, 5, 9, 0, 0, TimeSpan.Zero);
}
