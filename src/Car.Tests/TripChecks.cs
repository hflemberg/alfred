using Microsoft.EntityFrameworkCore;

// Trips, known places and their lookups, against LocalDB and a stand-in for Photon. Everything here is made up.
static class TripChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Trip check failed: " + check); }

    public static async Task Run(IDbContextFactory<AlfredDb> factory, Clock clock, ILogger<TripStore> log)
    {
        var photon = new FakePhoton();
        // A new one of each stands in for a restart, so only the database can remember anything.
        TripStore Store() => new(factory, new Geocoder(factory, new PlaceSearch(new HttpClient(photon, false),
            new Uri("https://photon.example/api/")), clock), clock, log);
        async Task Clear()
        {
            await using var db = await factory.CreateDbContextAsync();
            await db.TripEnds.ExecuteDeleteAsync();
            await db.Trips.ExecuteDeleteAsync();
            await db.KnownPlaces.ExecuteDeleteAsync();
            await db.GeocodeCache.ExecuteDeleteAsync();
        }
        async Task<TripView> Only() => (await Store().Trips(default)).Single();
        const string Home = "Eksempelvej 12, 4270 Eksempelby", Work = "Prøvegade 4, 4270 Eksempelby",
            Neighbour = "Prøvebakken 5, 4270 Eksempelby";
        static NewTrip Typed(string from, string to, string start = "2026-01-04T08:00", string end = "2026-01-04T08:30") =>
            new(from, start, to, end, 12.5m);
        static PlaceInput Drawn(string name, double lat, double lng, int diameter, long? id = null) =>
            new(id, name, "Kortvej", "1", "4270", "Eksempelby", diameter, lat, lng);
        await Clear();

        // What is missing or wrong is said, and nothing is stored.
        foreach (var (bad, says) in new[]
        {
            (Typed(" ", Work), "Skriv fra sted."), (Typed(Home, ""), "Skriv til sted."),
            (Typed(Home, Work, start: "x"), "Vælg fra tidspunkt."), (Typed(Home, Work, end: ""), "Vælg til tidspunkt."),
            (Typed(Home, Work, end: "2026-01-04T08:00"), "Til tidspunkt skal være efter fra tidspunkt."),
            (Typed(Home, Work) with { Km = 0 }, "Skriv afstanden i km."), (Typed(Home, Work) with { Km = 3001 }, "Skriv afstanden i km."),
        })
            Require((await Store().Add(bad, default)).Error == says);
        Require((await Store().Trips(default)).Count == 0);
        Require((await Store().Save(Drawn(" ", 55.5, 11.3, 100), default)).Error == "Skriv et vist navn.");
        Require((await Store().Save(Drawn("Hjem", 55.5, 11.3, 9), default)).Error == "Diameteren skal være et helt tal fra 10 til 5000 m.");

        // The nearest centre wins where circles overlap. Outside every circle the actual place is the recorded one.
        await Store().Save(Drawn("Hjem", 55.52, 11.3, 100), default);
        await Store().Save(Drawn("Stor", 55.5202, 11.3, 1000), default);
        await Store().Add(Typed(Home, Work), default);
        var trip = await Only();
        Require(trip.From is { Address: Home, Lat: 55.52, Lng: 11.3, Known.Name: "Hjem", Known.Lat: 55.52 });
        Require(trip.To is { Address: Work, Lat: 55.5235, Known: null });
        Require(trip is { Start: "2026-01-04T08:00", End: "2026-01-04T08:30", Minutes: 30, Km: 12.5m });

        // The recorded location is stored with its own coordinates, also where it equals the actual one.
        await using (var db = await factory.CreateDbContextAsync())
        {
            var ends = await db.TripEnds.OrderBy(e => e.Arrival).ToListAsync();
            Require(ends[0] is { RecordedName: "Hjem", RecordedLatitude: 55.52, Latitude: 55.52 });
            Require(ends[1] is { RecordedName: null, RecordedAddress: Work, RecordedLatitude: 55.5235, RecordedLongitude: 11.311 });
            var stored = await db.Trips.SingleAsync();
            Require(stored.StartUtc == new DateTime(2026, 1, 4, 7, 0, 0));
        }

        // Changing or removing a place rewrites no trip. Applying does, after saying how many, and never the actual place.
        var home = (await Store().Places(default)).Single(p => p.Name == "Hjem");
        await Store().Save(Drawn("Vores hus", 55.52, 11.3, 100, home.Id), default);
        Require((await Only()).From.Known!.Name == "Hjem");
        Require(await Store().Apply(false, default) == 1);
        Require((await Only()).From.Known!.Name == "Hjem");
        Require(await Store().Apply(true, default) == 1);
        Require((await Only()).From is { Known.Name: "Vores hus", Lat: 55.52 });
        Require(await Store().Apply(false, default) == 0);
        foreach (var place in await Store().Places(default)) await Store().RemovePlace(place.Id, default);
        Require((await Only()).From.Known!.Name == "Vores hus");
        Require(await Store().Apply(true, default) == 1);
        Require((await Only()).From is { Known: null, Address: Home, Lat: 55.52 });

        // The edge of the circle counts: the neighbour is about 44 m from this centre.
        await Clear();
        await Store().Save(Drawn("Nabo", 55.5153 + 0.00040, 11.3122, 90), default);
        await Store().Add(Typed(Neighbour, Work), default);
        Require((await Only()).From.Known!.Name == "Nabo");

        // A trip is saved when the service fails. It waits, is retried with growing pauses, and is then matched against
        // the places there were when it was made.
        await Clear();
        photon.Fail = true;
        await Store().Save(Drawn("Hjem", 55.52, 11.3, 100), default);
        Require((await Store().Add(Typed(Home, Work), default)).Error == null);
        trip = await Only();
        Require(trip.From is { Address: Home, Lat: null, NotFound: false, Known: null });
        await Store().Save(Drawn("Nyere", 55.5235, 11.311, 100), default);
        photon.Requests.Clear();
        await Store().LookUpDue(default);
        Require(photon.Requests.Count == 0);
        clock.Add(TimeSpan.FromMinutes(2));
        await Store().LookUpDue(default);
        Require(photon.Requests.Count == 1);
        clock.Add(TimeSpan.FromMinutes(2));
        await Store().LookUpDue(default);
        // The end that failed twice now waits longer than the other.
        var asked = photon.Requests.Count;
        clock.Add(TimeSpan.FromSeconds(30));
        await Store().LookUpDue(default);
        Require(photon.Requests.Count == asked);
        photon.Fail = false;
        clock.Add(TimeSpan.FromDays(1));
        await Store().LookUpDue(default);
        trip = await Only();
        Require(trip.From.Known!.Name == "Hjem" && trip.To is { Lat: 55.5235, Known: null });

        // Applying gives a waiting trip the places of now instead.
        await Clear();
        photon.Fail = true;
        await Store().Add(Typed(Home, Work), default);
        await Store().Save(Drawn("Hjem", 55.52, 11.3, 100), default);
        Require(await Store().Apply(true, default) == 0);
        photon.Fail = false;
        clock.Add(TimeSpan.FromDays(1));
        await Store().LookUpDue(default);
        Require((await Only()).From.Known!.Name == "Hjem");

        // An address that is not found says so and is not asked for again. A found one is asked for only once.
        await Clear();
        photon.Requests.Clear();
        await Store().Add(Typed("Findesikke 1", Home), default);
        Require((await Only()).From is { NotFound: true, Lat: null });
        await Store().Add(Typed(Home, Home, "2026-01-03T08:00", "2026-01-03T09:00"), default);
        clock.Add(TimeSpan.FromDays(1));
        await Store().LookUpDue(default);
        Require(photon.Requests.Count == 2);

        // A position without an address, as the car will send, gets one by reverse lookup.
        await Clear();
        await using (var db = await factory.CreateDbContextAsync())
        {
            var made = new Trip { StartUtc = new(2026, 1, 4, 7, 0, 0), EndUtc = new(2026, 1, 4, 8, 0, 0), Km = 1 };
            db.Trips.Add(made);
            await db.SaveChangesAsync();
            db.TripEnds.Add(new TripEnd { TripId = made.TripId, Latitude = 55.601, Longitude = 11.4 });
            db.TripEnds.Add(new TripEnd { TripId = made.TripId, Arrival = true, Latitude = 55.601, Longitude = 11.4 });
            await db.SaveChangesAsync();
        }
        photon.Requests.Clear();
        await Store().LookUpDue(default);
        await Store().LookUpDue(default);
        trip = await Only();
        Require(trip.From.Address == "Prøvevej 9, 4270 Eksempelby" && trip.To.Address == trip.From.Address);
        Require(photon.Requests is [{ Url.AbsolutePath: "/reverse" }]);

        // A place by its address needs the very house. Editing asks again only when the address changes.
        await Clear();
        photon.Requests.Clear();
        static PlaceInput ByAddress(string street, string number, long? id = null, string name = "Arbejde") =>
            new(id, name, street, number, "4270", "Eksempelby", 200, null, null);
        Require((await Store().Save(ByAddress("Prøvegade", "8"), default)).Error == PlaceResult.NotFound);
        Require((await Store().Save(ByAddress("Prøvegade", ""), default)).Error == "Skriv vej, husnummer, postnummer og by.");
        photon.Fail = true;
        Require((await Store().Save(ByAddress("Prøvegade", "4"), default)).Error == PlaceResult.Unavailable);
        photon.Fail = false;
        var saved = await Store().Save(ByAddress("Prøvegade", "4"), default);
        Require(saved.Error == null);
        Require((await Store().Places(default)).Single() is { Lat: 55.5235, Lng: 11.311 });
        photon.Requests.Clear();
        await Store().Save(ByAddress("Prøvegade", "4", saved.Id, "Kontoret"), default);
        Require(photon.Requests.Count == 0 && (await Store().Places(default)).Single().Name == "Kontoret");

        // A deleted trip leaves nothing behind.
        await Store().Add(Typed(Home, Work), default);
        Require(await Store().Remove((await Only()).Id, default));
        await using (var db = await factory.CreateDbContextAsync()) Require(!await db.TripEnds.AnyAsync());
        await Clear();
    }
}
