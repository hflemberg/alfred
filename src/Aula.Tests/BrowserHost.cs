using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

// The app over a throwaway LocalDB database and the stand-in for Aula.
static class BrowserHost
{
    public static async Task Run(string connection, TestClock clock, string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.ClearProviders();
        builder.Configuration["Alfred:Database"] = connection;
        builder.Services.AddAlfredData(builder.Configuration, cloud: false);
        var aula = new FakeAula();
        builder.Services.AddSingleton(sp => new AulaSync(new AulaStore(sp.GetRequiredService<IDbContextFactory<AlfredDb>>(),
            sp.GetRequiredService<IDataProtectionProvider>(), clock), clock, sp.GetRequiredService<ILogger<AulaSync>>(), _ => aula.Handler()));
        var app = builder.Build();
        app.UseOwnerGuard(azure: false, local: true, owner: null);
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync())
        {
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync();
        }
        var bank = app.MapBankRoutes();
        app.MapSections(bank.Notice, null, bank.Settings);
        var store = new AulaStore(app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>(),
            app.Services.GetRequiredService<IDataProtectionProvider>(), clock);
        var sync = app.Services.GetRequiredService<AulaSync>();
        // Only here: the states a browser test starts from.
        app.MapPost("/test/{state}", async (string state, CancellationToken ct) =>
        {
            if (state == "reset")
            {
                await store.Disconnect(ct);
                (aula.Broken, aula.TokenFault, aula.Unauthorized, aula.NoPlanWidget) = (null, null, false, false);
                return Results.Ok();
            }
            if (state is "connected" or "partial" or "expired")
            {
                if (state == "partial") aula.Broken = "posts.getAllPosts";
                await store.Connect(aula.Session(clock.GetUtcNow()), ct);
                await sync.Run(ct);
                if (state == "expired")
                {
                    aula.TokenFault = "400";
                    clock.Advance(TimeSpan.FromHours(2));
                    await sync.Run(ct);
                    clock.Advance(TimeSpan.FromHours(-2));
                }
                return Results.Ok();
            }
            if (state == "waiting") { await store.Connect(aula.Session(clock.GetUtcNow()), ct); return Results.Ok(); }
            return Results.NotFound();
        });
        await app.RunAsync("http://127.0.0.1:53281");
    }
}

// Thursday 17 December 2026 at 10 in Denmark.
sealed class TestClock : TimeProvider
{
    DateTimeOffset now = new(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(TimeSpan time) => now += time;
    public void Set(DateTimeOffset value) => now = value;
}
