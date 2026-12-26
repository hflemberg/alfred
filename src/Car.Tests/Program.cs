using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

// Charge point checks against SQL Server LocalDB and a stand-in for clever.dk. Synthetic data only.
// --browser serves the Bil page with synthetic points for design/tests/car.live.js.
static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
{ if (!result) throw new Exception("Car check failed: " + check); }

var browser = args.Contains("--browser");
var name = browser ? "AlfredCarBrowser" : "AlfredCar_" + Guid.NewGuid().ToString("N");
var connection = $@"Server=(localdb)\MSSQLLocalDB;Database={name};Integrated Security=true";
var clock = new Clock();
var clever = new FakeClever();

if (browser)
{
    await BrowserHost.Run(connection, [.. args.Where(a => a != "--browser")]);
    return;
}

var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Alfred:Database"] = connection }).Build();
var services = new ServiceCollection();
services.AddLogging();
services.AddAlfredData(settings, cloud: false);
await using var provider = services.BuildServiceProvider();
var factory = provider.GetRequiredService<IDbContextFactory<AlfredDb>>();
AlfredDb Db() => factory.CreateDbContext();
// A new store stands in for a restart or redeployment.
ChargePointStore Store(TimeSpan pause = default) => new(factory, new CleverSource(new HttpClient(clever, false), pause),
    clock, provider.GetRequiredService<ILogger<ChargePointStore>>());
async Task<List<ChargePoint>> Rows() { await using var db = Db(); return await db.ChargePoints.AsNoTracking().OrderBy(p => p.LocationId).ToListAsync(); }

try
{
    await using (var db = Db()) await db.Database.MigrateAsync();

    // A first run that fails leaves nothing and is tried again within the hour, also after a restart.
    clever.Fail = true;
    var wait = await Store().RefreshDue(default);
    Require((await Rows()).Count == 0);
    Require(wait == TimeSpan.FromHours(1));
    var asked = clever.Requests.Count;
    Require(await Store().RefreshDue(default) == TimeSpan.FromHours(1) && clever.Requests.Count == asked);

    // The first good run takes everything the export script takes.
    clock.Add(TimeSpan.FromHours(1));
    clever.Fail = false;
    clever.Requests.Clear();
    wait = await Store(TimeSpan.FromMilliseconds(5)).RefreshDue(default);
    var rows = await Rows();
    Require(wait == TimeSpan.FromDays(3));
    Require(rows.Count == 13);
    Require(rows.All(r => r.LocationId != "planned" && r.LocationId != "soon" && r.LocationId != "other" && r.LocationId != "own"));
    var blend = rows.Single(r => r.LocationId == "blend");
    Require(blend is { Provider: "Clever", ProviderCode: "CLE", Address: "Eksempelvej 1, 7000 Eksempelby", MaxPowerKw: 300 });
    Require(blend is { StandardConnectors: 2, FastConnectors: 0, RapidConnectors: 2, Plugs: "Type2,CCS,CHAdeMO" });
    var near = rows.Single(r => r.LocationId == "near");
    Require(near is { Provider: "EWII", Address: null, MaxPowerKw: null, FastConnectors: 4, Latitude: 55.9, Longitude: 9.1 });
    Require(rows.Single(r => r.LocationId == "far").Provider == "EDF");

    // One request at a time with a pause, and a name that says what is asking without naming anyone.
    Require(clever.Requests.Select(r => r.Path).Distinct().Count() == clever.Requests.Count);
    Require(clever.Requests.Count is >= 10 and <= 30);
    Require(clever.Requests.Zip(clever.Requests.Skip(1)).All(p => p.Second.At - p.First.At >= TimeSpan.FromMilliseconds(4)));
    Require(clever.Requests.All(r => r.Agent == "charger-export"));

    // Nothing more is asked before three days have passed, also after a restart.
    clever.Requests.Clear();
    clock.Add(TimeSpan.FromDays(2));
    Require(await Store().RefreshDue(default) == TimeSpan.FromDays(1) && clever.Requests.Count == 0);

    // A due run replaces the rows: new names are taken and locations that are gone disappear.
    clock.Add(TimeSpan.FromDays(1));
    clever.Extra = 9;
    clever.Name = "Eksempel omdøbt " + new string('x', 500);
    Require(await Store().RefreshDue(default) == TimeSpan.FromDays(3));
    rows = await Rows();
    Require(rows.Count == 12 && rows.All(r => r.LocationId != "own9"));
    Require(rows.Single(r => r.LocationId == "blend").Name.StartsWith("Eksempel omdøbt") && rows.Single(r => r.LocationId == "blend").Name.Length == 400);

    async Task Kept(Action spoil, Action restore)
    {
        var before = JsonSerializer.Serialize(await Rows());
        clock.Add(TimeSpan.FromDays(3));
        spoil();
        Require(await Store().RefreshDue(default) == TimeSpan.FromHours(6));
        Require(JsonSerializer.Serialize(await Rows()) == before);
        // The failed attempt is remembered, so a restart does not ask again at once.
        var count = clever.Requests.Count;
        Require(await Store().RefreshDue(default) == TimeSpan.FromHours(6) && clever.Requests.Count == count);
        restore();
        clock.Add(TimeSpan.FromHours(6));
        Require(await Store().RefreshDue(default) == TimeSpan.FromDays(3));
    }
    await Kept(() => clever.Fail = true, () => clever.Fail = false);
    // Far fewer locations, in all or from one of the two kinds, are not believed.
    await Kept(() => clever.Extra = 2, () => clever.Extra = 9);
    await Kept(() => clever.WithPartners = false, () => clever.WithPartners = true);

    // A large list damaged in one place loses nothing: the other records are read one by one, and the damaged
    // location comes from its map tile. Only that one is without address.
    foreach (var damage in new[] { "broken", "incomplete" })
    {
        clever.Damage = damage;
        clock.Add(TimeSpan.FromDays(3));
        Require(await Store().RefreshDue(default) == TimeSpan.FromDays(3));
        rows = await Rows();
        Require(rows.Count == 12);
        Require(rows.Single(r => r.LocationId == "own3") is { Provider: "Clever", ProviderCode: "CLE", Name: "Fra flisen own3", Address: null, FastConnectors: 3, Plugs: "CCS" });
        Require(rows.Single(r => r.LocationId == "own4") is { Name: "Eksempel 4", Address: not null });
        Require(rows.Single(r => r.LocationId == "blend").Address == "Eksempelvej 1, 7000 Eksempelby");
    }
    clever.Damage = null;

    // A run that fails while it is writing leaves the old rows whole.
    await using (var db = Db()) await db.Database.ExecuteSqlRawAsync(
        "CREATE TRIGGER Refuse ON ChargePoint AFTER INSERT AS IF EXISTS (SELECT 1 FROM inserted WHERE Name = N'boom') THROW 50000, 'refused', 1;");
    await Kept(() => clever.Name = "boom", () => clever.Name = "Eksempel Clever, blandet");

    // A run cut off by a shutdown is not counted, so the next start fetches at once.
    clock.Add(TimeSpan.FromDays(3));
    using (var stopping = new CancellationTokenSource())
    {
        stopping.Cancel();
        try { await Store().RefreshDue(stopping.Token); Require(false); } catch (OperationCanceledException) { }
    }
    clever.Requests.Clear();
    await Store().RefreshDue(default);
    Require(clever.Requests.Count > 0);

    await RestaurantChecks.Run(factory, clock, provider.GetRequiredService<ILogger<RestaurantStore>>());
    await TripChecks.Run(factory, clock, provider.GetRequiredService<ILogger<TripStore>>());
    await RouteChecks.Run(connection, clever);
    Console.WriteLine("Car checks passed.");
}
finally
{
    await using var db = Db();
    await db.Database.EnsureDeletedAsync();
}

sealed class Clock : TimeProvider
{
    DateTimeOffset now = new(2026, 1, 5, 8, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => now;
    public void Add(TimeSpan time) => now += time;
}
