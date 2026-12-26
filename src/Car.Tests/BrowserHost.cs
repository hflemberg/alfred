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
        var photon = new FakePhoton();
        builder.Services.AddSingleton(new PlaceSearch(new HttpClient(photon), new Uri("https://photon.example/api/")));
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
        // Only here: each browser test starts from the same trips and places, and can make the service fail.
        app.MapPost("/test/reset", async (IDbContextFactory<AlfredDb> factory, CancellationToken ct) =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await db.TripEnds.ExecuteDeleteAsync(ct);
            await db.Trips.ExecuteDeleteAsync(ct);
            await db.KnownPlaces.ExecuteDeleteAsync(ct);
            await db.GeocodeCache.ExecuteDeleteAsync(ct);
            photon.Fail = false;
            await Seed(factory, photon, ct);
        });
        app.MapPost("/test/fail", () => { photon.Fail = true; });
        app.MapPost("/test/empty", async (IDbContextFactory<AlfredDb> factory, CancellationToken ct) =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await db.TripEnds.ExecuteDeleteAsync(ct);
            await db.Trips.ExecuteDeleteAsync(ct);
            await db.KnownPlaces.ExecuteDeleteAsync(ct);
        });
        await app.RunAsync("http://127.0.0.1:53231");
    }

    // Made-up places and trips. The app's day in these tests is 5 January 2026.
    static async Task Seed(IDbContextFactory<AlfredDb> factory, FakePhoton photon, CancellationToken ct)
    {
        var clock = new FixedClock();
        var store = new TripStore(factory, new Geocoder(factory, new PlaceSearch(new HttpClient(photon, false),
            new Uri("https://photon.example/api/")), clock), clock, Microsoft.Extensions.Logging.Abstractions.NullLogger<TripStore>.Instance);
        foreach (var (name, street, number, lat, lng, diameter) in new[]
        {
            ("Hjem", "Eksempelvej", "12", 55.52, 11.3, 100), ("Arbejde", "Prøvegade", "4", 55.5235, 11.311, 200),
            ("Fars hus", "Prøvebakken", "3", 55.515, 11.312, 100),
        })
            await store.Save(new(null, name, street, number, "4270", "Eksempelby", diameter, lat, lng), ct);
        const string home = "Eksempelvej 12, 4270 Eksempelby", work = "Prøvegade 4, 4270 Eksempelby", neighbour = "Prøvebakken 5, 4270 Eksempelby";
        foreach (var (from, start, to, end, km) in new[]
        {
            (home, "2025-11-12T07:05", work, "2025-11-12T07:39", 31.4m), (home, "2025-12-31T07:02", work, "2025-12-31T07:36", 31.2m),
            (home, "2026-01-04T17:20", neighbour, "2026-01-04T17:58", 30.8m), (neighbour, "2026-01-04T23:40", home, "2026-01-05T00:25", 31.9m),
            (home, "2026-01-05T07:00", home, "2026-01-05T07:12", 4.3m),
        })
            await store.Add(new(from, start, to, end, km), ct);
    }
}

sealed class FixedClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 1, 5, 8, 0, 0, TimeSpan.Zero);
}
