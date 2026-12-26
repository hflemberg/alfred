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
            builder.Logging.AddFilter(AlfredLogging.Allows);
            builder.Configuration["Alfred:Database"] = connection;
            builder.Configuration["ChargePoints:Refresh"] = refresh.ToString();
            builder.Services.AddAlfredData(builder.Configuration, cloud: false);
            builder.Services.AddChargePoints(builder.Configuration);
            return builder;
        }

        // Switched off, nothing fetches: tests of other parts must not reach clever.dk.
        Require(Builder(false).Services.All(s => s.ImplementationType != typeof(ChargePointWorker) && s.ImplementationType != typeof(RestaurantWorker)));

        var builder = Builder(true);
        builder.Services.AddSingleton(new CleverSource(new HttpClient(clever, false), TimeSpan.Zero));
        var mcdonalds = new FakeMcDonalds();
        builder.Services.AddSingleton(new McDonaldsSource(new HttpClient(mcdonalds, false), TimeSpan.Zero));
        var photon = new FakePhoton();
        builder.Services.AddSingleton(new PlaceSearch(new HttpClient(photon), new Uri("https://photon.example/api/")));
        var logged = new Logged();
        builder.Logging.AddProvider(logged).SetMinimumLevel(LogLevel.Trace);
        var picture = Path.Combine(Path.GetTempPath(), "alfred-car-" + Guid.NewGuid().ToString("N") + ".png");
        builder.Configuration["Car:Image"] = picture;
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
            await db.Restaurants.ExecuteDeleteAsync();
            await db.RestaurantImports.ExecuteDeleteAsync();
        }
        await app.StartAsync();
        for (var i = 0; ; i++)
        {
            await using var db = await factory.CreateDbContextAsync();
            if (await db.ChargePoints.AnyAsync() && await db.Restaurants.AnyAsync()) break;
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
        Require(page.Contains(">Kort</button>") && page.Contains("Kørebog") && page.Contains("Kendte steder") && !page.Contains("Lokationer") && page.Contains("Clever ladepunkter"));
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
        foreach (var path in new[] { "/car.js", "/car-log.js", "/car.css" }) Require(page.Contains(path) && (await client.GetAsync(path)).IsSuccessStatusCode);

        response = await client.GetAsync("/bil/punkter");
        Require(response.Headers.CacheControl!.NoStore);
        using var points = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Require(points.RootElement.GetArrayLength() > 0);
        var blend = points.RootElement.EnumerateArray().Single(p => p.GetProperty("name").GetString() == "Eksempel Clever, blandet");
        Require(blend.GetRawText() == """{"name":"Eksempel Clever, blandet","lat":55.9,"lng":8.9,"provider":"Clever","address":"Eksempelvej 1, 7000 Eksempelby","types":[["Standard",2],["Rapid",2]],"plugs":["Type 2","CCS","CHAdeMO"],"power":300}""");

        Require(page.Contains("McDonald’s") && page.Contains("Søg på kortet") && page.Contains("Søg i dette område"));
        response = await client.GetAsync("/bil/restauranter");
        using (var restaurants = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
        {
            // The one without a position cannot be shown.
            Require(restaurants.RootElement.GetArrayLength() == 13);
            var full = restaurants.RootElement.EnumerateArray().Single(p => p.GetProperty("lng").GetDouble() == 8.9);
            Require(full.GetProperty("hours").GetString() == "Man–tor 07:00–23:00, helligdage lukket");
            Require(full.GetProperty("services")[0].GetString() == "McDrive" && full.GetProperty("phone").GetString() == "00 00 00 00");
        }

        // Searches go through the app, so the service never sees the browser.
        async Task<HttpResponseMessage> Search(string json, string? origin = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/bil/soeg")
            { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
            request.Headers.Add("Origin", origin ?? app.Urls.First());
            return await client.SendAsync(request);
        }
        Require((await Search("""{"q":"Eksempelby"}""", "https://elsewhere.example")).StatusCode == System.Net.HttpStatusCode.Forbidden);
        response = await Search("""{"q":"Eksempelvej 5 Hemmelig","limit":10,"lat":55.5,"lon":11.3,"zoom":9}""");
        Require(response.IsSuccessStatusCode && response.Headers.CacheControl!.NoStore);
        Require((await response.Content.ReadAsStringAsync()).Contains("Eksempelby"));
        var sent = photon.Requests.Single();
        Require(sent.Agent == "alfred-search/1.0" && sent.Url.Host == "photon.example");
        Require(sent.Url.Query == "?q=Eksempelvej%205%20Hemmelig&lat=55.5&lon=11.3&zoom=9&limit=10&lang=default");
        // The same question is answered from memory.
        Require((await Search("""{"q":"Eksempelvej 5 Hemmelig","limit":10,"lat":55.5,"lon":11.3,"zoom":9}""")).IsSuccessStatusCode && photon.Requests.Count == 1);
        Require((await Search("""{"include":"osm.amenity.pharmacy","bbox":"10,55,12,57","limit":50}""")).IsSuccessStatusCode);
        foreach (var bad in new[] { "{}", """{"q":""}""", "{\"q\":\"" + new string('a', 201) + "\"}", """{"include":"osm.amenity.pharmacy&x=1"}""",
            """{"q":"a","limit":51}""", """{"q":"a","bbox":"1,2,3"}""", """{"q":"a","lat":91,"lon":0}""", "not json" })
            Require((await Search(bad)).StatusCode == System.Net.HttpStatusCode.BadRequest);
        photon.Fail = true;
        Require((await Search("""{"q":"Hemmelig fejl"}""")).StatusCode == System.Net.HttpStatusCode.BadGateway);
        photon.Fail = false;
        photon.Body = "<html>";
        Require((await Search("""{"q":"Hemmelig side"}""")).StatusCode == System.Net.HttpStatusCode.BadGateway);
        photon.Body = null;
        // Many questions at once wait their turn, and past the queue they are turned away.
        var before = photon.Requests.Count;
        var burst = await Task.WhenAll(Enumerable.Range(0, 40).Select(i => Search("{\"q\":\"mange " + i + "\"}")));
        Require(burst.Any(r => r.StatusCode == System.Net.HttpStatusCode.TooManyRequests));
        Require(photon.Requests.Count - before < 30);
        // The log and the known places. Writes need the app's own origin, and nothing of them is logged.
        async Task<(System.Net.HttpStatusCode Status, string Body)> Send(string path, object body, string? origin = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = System.Net.Http.Json.JsonContent.Create(body) };
            request.Headers.Add("Origin", origin ?? app.Urls.First());
            using var answer = await client.SendAsync(request);
            return (answer.StatusCode, await answer.Content.ReadAsStringAsync());
        }
        var place = new { name = "Hemmeligt hus", street = "Hemmelighed", number = "1", zip = "4270", city = "Eksempelby", diameter = 100, lat = 55.52, lng = 11.3 };
        var trip = new { from = "Eksempelvej 12, 4270 Eksempelby", start = "2026-01-04T08:00", to = "Hemmeligvej 1", end = "2026-01-04T09:00", km = 3.5 };
        Require((await Send("/bil/ture", trip, "https://elsewhere.example")).Status == System.Net.HttpStatusCode.Forbidden);
        Require((await Send("/bil/steder", place, "https://elsewhere.example")).Status == System.Net.HttpStatusCode.Forbidden);
        photon.Requests.Clear();
        var made = await Send("/bil/steder", place);
        Require(made.Status == System.Net.HttpStatusCode.OK);
        Require((await Send("/bil/ture", trip)).Status == System.Net.HttpStatusCode.OK);
        response = await client.GetAsync("/bil/ture");
        Require(response.Headers.CacheControl!.NoStore);
        using (var log = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
        {
            var row = log.RootElement.GetProperty("trips").EnumerateArray().Single();
            Require(row.GetProperty("from").GetProperty("known").GetProperty("name").GetString() == "Hemmeligt hus");
            Require(row.GetProperty("to").GetProperty("notFound").GetBoolean() && row.GetProperty("minutes").GetInt32() == 60);
            Require(log.RootElement.GetProperty("today").GetString()!.Length == 10);
            var id = row.GetProperty("id").GetInt64();
            Require((await Send("/bil/steder/anvend", new { apply = false })).Body == """{"changed":0}""");
            Require((await Send($"/bil/ture/{id}/slet", new { })).Status == System.Net.HttpStatusCode.OK);
            Require((await Send($"/bil/ture/{id}/slet", new { })).Status == System.Net.HttpStatusCode.NotFound);
        }
        Require((await Send("/bil/ture", new { from = "", km = 1 })).Body == """{"error":"Skriv fra sted."}""");
        Require((await Send("/bil/ture", "not an object")).Status == System.Net.HttpStatusCode.BadRequest);
        Require((await Send("/bil/steder", new { name = "Hemmelig", street = "Findesikke", number = "1", zip = "4270", city = "Eksempelby", diameter = 100 })).Status
            == System.Net.HttpStatusCode.UnprocessableEntity);
        photon.Fail = true;
        Require((await Send("/bil/steder", new { name = "Hemmelig", street = "Hemmeligvej", number = "2", zip = "4270", city = "Eksempelby", diameter = 100 })).Status
            == System.Net.HttpStatusCode.ServiceUnavailable);
        Require((await Send("/bil/adresse", new { lat = 55.111, lng = 11.222 })).Status == System.Net.HttpStatusCode.BadGateway);
        photon.Fail = false;
        Require((await Send("/bil/adresse", new { lat = 55.111, lng = 11.222 })).Body == """{"street":"Prøvevej","number":"9","zip":"4270","city":"Eksempelby"}""");
        Require((await Send("/bil/adresse", new { lat = 95, lng = 0 })).Status == System.Net.HttpStatusCode.BadRequest);
        using (var places = JsonDocument.Parse(await client.GetStringAsync("/bil/steder")))
            Require((await Send($"/bil/steder/{places.RootElement.GetProperty("places")[0].GetProperty("id").GetInt64()}/slet", new { })).Status
                == System.Net.HttpStatusCode.OK);

        // The car picture comes from a file outside the app's source, and is simply missing without one.
        Require((await client.GetAsync("/bil/bil.png")).StatusCode == System.Net.HttpStatusCode.NotFound);
        await File.WriteAllBytesAsync(picture, [1, 2, 3]);
        response = await client.GetAsync("/bil/bil.png");
        Require(response.Content.Headers.ContentType!.MediaType == "image/png" && (await response.Content.ReadAsByteArrayAsync()).Length == 3);

        Require(!logged.Lines.IsEmpty && !logged.Lines.Any(l => l.Contains("Hemmelig") || l.Contains("Eksempelvej") || l.Contains("55.111")));
        await app.StopAsync();
        File.Delete(picture);
    }
}

// Everything the app writes to its log, through the app's own filter.
sealed class Logged : ILoggerProvider, ILogger
{
    public readonly System.Collections.Concurrent.ConcurrentQueue<string> Lines = new();
    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Lines.Enqueue(formatter(state, exception) + exception);
    public void Dispose() { }
}
