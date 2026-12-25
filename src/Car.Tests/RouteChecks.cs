using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

// The page, its files and the points over real HTTP, and the background job inside a running host.
static class RouteChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Route check failed: " + check); }

    public static async Task Run(string connection, FakeClever clever)
    {
        WebApplicationBuilder Builder(bool refresh)
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.Configuration["Alfred:Database"] = connection;
            builder.Configuration["ChargePoints:Refresh"] = refresh.ToString();
            builder.Services.AddAlfredData(builder.Configuration, cloud: false);
            builder.Services.AddChargePoints(builder.Configuration);
            return builder;
        }

        // Switched off, nothing fetches: tests of other parts must not reach clever.dk.
        Require(Builder(false).Services.All(s => s.ImplementationType != typeof(ChargePointWorker)));

        var builder = Builder(true);
        builder.Services.AddSingleton(new CleverSource(new HttpClient(clever, false), TimeSpan.Zero));
        await using var app = builder.Build();
        app.UseOwnerGuard(azure: false, local: true, owner: null);
        app.MapSections();
        app.Urls.Add("http://127.0.0.1:0");

        // A fresh database is filled when the app starts, without waiting for a schedule.
        var factory = app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>();
        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.ChargePoints.ExecuteDeleteAsync();
            await db.ChargePointImports.ExecuteDeleteAsync();
        }
        await app.StartAsync();
        for (var i = 0; ; i++)
        {
            await using var db = await factory.CreateDbContextAsync();
            if (await db.ChargePoints.AnyAsync()) break;
            Require(i < 100);
            await Task.Delay(100);
        }

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        var response = await client.GetAsync("/bil");
        var page = await response.Content.ReadAsStringAsync();
        var policy = response.Headers.GetValues("Content-Security-Policy").Single();
        Require(policy.Contains("img-src 'self' data: https://tile.openstreetmap.org;") && !policy.Contains("unsafe") && !policy.Contains("unpkg"));
        // Tile requests carry the site's address, as OpenStreetMap requires.
        Require(response.Headers.GetValues("Referrer-Policy").Single() == "strict-origin");
        Require(page.Contains("Lokationer") && page.Contains("Kørebog") && page.Contains("Clever ladepunkter"));
        Require(!page.Contains("unpkg") && !page.Contains("style=") && !page.Contains("Fiktive"));
        Require((await client.GetAsync("/kalender")).Headers.GetValues("Content-Security-Policy").Single().Contains("img-src 'self' data:;"));

        // Leaflet comes from the app, byte for byte what the design pins.
        foreach (var (path, hash) in new[] {
            ("/vendor/leaflet-1.9.4/leaflet.css", "sHL9NAb7lN7rfvG5lfHpm643Xkcjzp4jFvuavGOndn6pjVqS6ny56CAt3nsEVT4H"),
            ("/vendor/leaflet.markercluster-1.5.3/MarkerCluster.css", "pmjIAcz2bAn0xukfxADbZIb3t8oRT9Sv0rvO+BR5Csr6Dhqq+nZs59P0pPKQJkEV"),
            ("/vendor/leaflet-1.9.4/leaflet.js", "cxOPjt7s7Iz04uaHJceBmS+qpjv2JkIHNVcuOrM+YHwZOmJGBXI00mdUXEq65HTH"),
            ("/vendor/leaflet.markercluster-1.5.3/leaflet.markercluster.js", "eXVCORTRlv4FUUgS/xmOyr66XBVraen8ATNLMESp92FKXLAMiKkerixTiBvXriZr") })
        {
            Require(page.Contains(path));
            Require(Convert.ToBase64String(SHA384.HashData(await client.GetByteArrayAsync(path))) == hash);
        }
        foreach (var path in new[] { "/car.js", "/car.css" }) Require(page.Contains(path) && (await client.GetAsync(path)).IsSuccessStatusCode);

        response = await client.GetAsync("/bil/punkter");
        Require(response.Headers.CacheControl!.NoStore);
        using var points = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Require(points.RootElement.GetArrayLength() > 0);
        var blend = points.RootElement.EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Eksempel Clever, blandet");
        Require(blend.GetRawText() == """{"name":"Eksempel Clever, blandet","lat":55.9,"lng":8.9,"provider":"Clever","address":"Eksempelvej 1, 7000 Eksempelby","types":[["Standard",2],["Rapid",2]],"plugs":["Type 2","CCS","CHAdeMO"],"power":300}""");
        await app.StopAsync();
    }
}
