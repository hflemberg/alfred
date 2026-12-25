using System.Text.Json;
using Microsoft.EntityFrameworkCore;

// The McDonald's job against LocalDB with stand-ins for its three sources.
static class RestaurantChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Restaurant check failed: " + check); }

    public static async Task Run(IDbContextFactory<AlfredDb> factory, Clock clock, ILogger<RestaurantStore> log)
    {
        Require(OpeningHours.Danish("Mo-Th 07:00-23:00; PH off") == "Man–tor 07:00–23:00, helligdage lukket");
        Require(OpeningHours.Danish("Su-Th 08:00-01:00, Fr,Sa 08:00-02:00") == "Søn–tor 08:00–01:00, fre, lør 08:00–02:00");
        Require(OpeningHours.Danish("24/7") == "Døgnåbent");
        Require(OpeningHours.Danish("PH,Mo-Su 07:00-01:00") == "Helligdage, man–søn 07:00–01:00");
        Require(OpeningHours.Danish(null) == "" && OpeningHours.Danish("08:00-01:00") == "08:00–01:00");

        var fake = new FakeMcDonalds();
        RestaurantStore Store(TimeSpan pause = default) => new(factory, new McDonaldsSource(new HttpClient(fake, false), pause), clock, log);
        async Task<List<Restaurant>> Rows()
        { await using var db = factory.CreateDbContext(); return await db.Restaurants.AsNoTracking().OrderBy(r => r.SmileyId).ToListAsync(); }
        int Geocoded() => fake.Requests.Count(r => r.Host == "nominatim.openstreetmap.org");

        fake.Fail = true;
        Require(await Store().RefreshDue(default) == TimeSpan.FromHours(1) && (await Rows()).Count == 0);
        var asked = fake.Requests.Count;
        Require(await Store().RefreshDue(default) == TimeSpan.FromHours(1) && fake.Requests.Count == asked);

        clock.Add(TimeSpan.FromHours(1));
        fake.Fail = false;
        fake.Requests.Clear();
        Require(await Store(TimeSpan.FromMilliseconds(30)).RefreshDue(default) == TimeSpan.FromDays(7));
        var rows = await Rows();
        Require(rows.Count == 14 && rows.All(r => r.SmileyId is not ("chain" or "other")));
        var full = rows.Single(r => r.SmileyId == "full");
        Require(full is { Latitude: 55.9, Longitude: 8.9, Phone: "00 00 00 00", Address: "Eksempelvej 1, 7000 Eksempelby",
            OpeningHours: "Mo-Th 07:00-23:00; PH off", PositionSource: Restaurant.FromMap });
        Require(full.Services == "McDrive,Takeaway,Wifi,Indendørs pladser,Udendørs pladser,Delvis kørestolsadgang");
        Require(rows.Single(r => r.SmileyId == "pnr") is { Latitude: 55.8, Longitude: 9.0 });
        Require(rows.Single(r => r.SmileyId == "lost") is { Latitude: 55.71, Longitude: 9.21, PositionSource: Restaurant.FromAddress });
        Require(rows.Single(r => r.SmileyId == "nowhere") is { Latitude: null, Longitude: null });
        // One lookup for each restaurant the map lacks, a pause between them, and a name that names no one.
        Require(Geocoded() == 2 && fake.Requests.All(r => r.Agent == "alfred-restaurants/1.0"));
        var lookups = fake.Requests.Where(r => r.Host == "nominatim.openstreetmap.org").ToList();
        Require(lookups[1].At - lookups[0].At >= TimeSpan.FromMilliseconds(25));
        Require(lookups.All(r => r.Query.Contains("country=Denmark") && r.Query.Contains("postalcode=7000")));

        fake.Requests.Clear();
        clock.Add(TimeSpan.FromDays(6));
        Require(await Store().RefreshDue(default) == TimeSpan.FromDays(1) && fake.Requests.Count == 0);

        // The next run asks Nominatim nothing: both answers are remembered, also the empty one.
        clock.Add(TimeSpan.FromDays(1));
        fake.Name = "McDonald's Omdøbt " + new string('x', 500);
        Require(await Store().RefreshDue(default) == TimeSpan.FromDays(7) && Geocoded() == 0);
        rows = await Rows();
        Require(rows.Single(r => r.SmileyId == "full").Name.Length == 400);
        Require(rows.Single(r => r.SmileyId == "lost").Latitude == 55.71);

        async Task Kept(Action spoil, Action restore)
        {
            var before = JsonSerializer.Serialize(await Rows());
            clock.Add(TimeSpan.FromDays(7));
            spoil();
            fake.Requests.Clear();
            Require(await Store().RefreshDue(default) == TimeSpan.FromHours(6));
            Require(JsonSerializer.Serialize(await Rows()) == before);
            Require(Geocoded() == 0);
            restore();
            clock.Add(TimeSpan.FromHours(6));
            Require(await Store().RefreshDue(default) == TimeSpan.FromDays(7));
        }
        await Kept(() => fake.Fail = true, () => fake.Fail = false);
        await Kept(() => fake.Truncated = true, () => fake.Truncated = false);
        await Kept(() => fake.Extra = 3, () => fake.Extra = 10);
        // Overpass answers with part of the data, or says it ran out of time.
        await Kept(() => fake.OnMap = 2, () => fake.OnMap = null);
        await Kept(() => fake.Remark = "runtime error: Query timed out", () => fake.Remark = null);
    }
}
