using Microsoft.EntityFrameworkCore;

// The Bil page over a throwaway LocalDB database with the synthetic points of the local app.
static class BrowserHost
{
    public static async Task Run(string connection, string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.Logging.ClearProviders();
        Shell.Clock = new FixedClock();
        builder.Configuration["Alfred:Database"] = connection;
        builder.Services.AddAlfredData(builder.Configuration, cloud: false);
        builder.Services.AddSingleton(new PlaceSearch(new HttpClient(new FakePhoton()), new Uri("https://photon.example/api/")));
        var app = builder.Build();
        app.UseOwnerGuard(azure: false, local: true, owner: null);
        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync())
        {
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync();
            db.ChargePoints.AddRange(SyntheticChargePoints.Make());
            db.Restaurants.AddRange(SyntheticRestaurants.Make());
            await db.SaveChangesAsync();
        }
        app.MapSections();
        await app.RunAsync("http://127.0.0.1:53231");
    }
}

sealed class FixedClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 1, 5, 8, 0, 0, TimeSpan.Zero);
}
