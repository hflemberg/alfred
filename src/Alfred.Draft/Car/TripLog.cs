using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

// The car's log and the known places. Addresses and positions are the owner's own: none of it is ever logged.

public class Trip
{
    public long TripId { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public decimal Km { get; set; }
}

// One end of a trip: where the car actually was, and what is recorded, which is a known place when it was inside one.
public class TripEnd
{
    public long TripId { get; set; }
    public bool Arrival { get; set; }
    public string? Address { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    // The address was looked up and no place has it. It is not asked for again.
    public bool NotFound { get; set; }
    public string? RecordedName { get; set; }
    public string? RecordedAddress { get; set; }
    public double? RecordedLatitude { get; set; }
    public double? RecordedLongitude { get; set; }
    // While a position waits: the places there were when the trip was made, and when to look it up again.
    public string? PlacesJson { get; set; }
    public int Attempts { get; set; }
    public DateTime? NextLookupUtc { get; set; }
}

public class KnownPlace
{
    public long KnownPlaceId { get; set; }
    public string Name { get; set; } = "";
    public string Street { get; set; } = "";
    public string Number { get; set; } = "";
    public string Zip { get; set; } = "";
    public string City { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public int Diameter { get; set; }
}

// An answer from the lookup service, so the same address or position is asked for once.
public class GeocodeEntry
{
    public string Key { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string Name { get; set; } = "";
    public string Street { get; set; } = "";
    public string Number { get; set; } = "";
    public string Zip { get; set; } = "";
    public string City { get; set; } = "";
    public DateTime FoundUtc { get; set; }
}

public sealed record NewTrip(string? From, string? Start, string? To, string? End, decimal? Km);
public sealed record PlaceInput(long? Id, string? Name, string? Street, string? Number, string? Zip, string? City, int? Diameter, double? Lat, double? Lng);
public sealed record KnownView(string Name, string Address, double Lat, double Lng);
public sealed record EndView(string? Address, double? Lat, double? Lng, bool NotFound, KnownView? Known);
public sealed record TripView(long Id, string Start, string End, int Minutes, decimal Km, EndView From, EndView To);
public sealed record PlaceView(long Id, string Name, string Street, string Number, string Zip, string City, double Lat, double Lng, int Diameter);
public sealed record TripResult(string? Error, long Id = 0);
public sealed record PlaceResult(string? Error, long Id = 0)
{
    public const string NotFound = "Adressen blev ikke fundet. Ret den, eller placér stedet på kortet.";
    public const string Unavailable = "Adressen kan ikke slås op lige nu. Prøv igen, eller placér stedet på kortet.";
}

public static class TripLog
{
    public static void Configure(ModelBuilder model)
    {
        model.Entity<Trip>(e => { e.ToTable("Trip"); e.HasKey(x => x.TripId); e.HasIndex(x => x.StartUtc); });
        model.Entity<TripEnd>(e =>
        {
            e.ToTable("TripEnd");
            e.HasKey(x => new { x.TripId, x.Arrival });
            e.HasOne<Trip>().WithMany().HasForeignKey(x => x.TripId);
            e.Property(x => x.PlacesJson).HasColumnType("nvarchar(max)");
        });
        model.Entity<KnownPlace>(e => { e.ToTable("KnownPlace"); e.HasKey(x => x.KnownPlaceId); });
        model.Entity<GeocodeEntry>(e => { e.ToTable("GeocodeCache"); e.HasKey(x => x.Key); });
    }

    public static string Address(string? street, string? number, string? zip, string? city) =>
        string.Join(", ", new[] { Words(street, number), Words(zip, city) }.Where(x => x.Length > 0));
    static string Words(params string?[] parts) => string.Join(" ", parts.Where(p => !string.IsNullOrEmpty(p)));

    // Metres between two positions.
    public static double Metres(double lat1, double lng1, double lat2, double lng2)
    {
        const double rad = Math.PI / 180;
        var x = Math.Pow(Math.Sin((lat2 - lat1) * rad / 2), 2)
            + Math.Cos(lat1 * rad) * Math.Cos(lat2 * rad) * Math.Pow(Math.Sin((lng2 - lng1) * rad / 2), 2);
        return 12742000 * Math.Asin(Math.Sqrt(x));
    }

    // The known place a position is inside, the one with the nearest centre if several. The edge counts.
    public static KnownPlace? Match(double lat, double lng, IEnumerable<KnownPlace> places) => places
        .Select(p => (Place: p, Far: Metres(lat, lng, p.Latitude, p.Longitude)))
        .Where(x => x.Far <= x.Place.Diameter / 2.0).OrderBy(x => x.Far).Select(x => x.Place).FirstOrDefault();

    // What an end is recorded as, against these places. A copy, so later changes of a place rewrite nothing.
    public static void Record(TripEnd end, IEnumerable<KnownPlace> places)
    {
        var known = end.Latitude is { } lat && end.Longitude is { } lng ? Match(lat, lng, places) : null;
        end.RecordedName = known?.Name;
        end.RecordedAddress = known != null ? Address(known.Street, known.Number, known.Zip, known.City) : end.Address;
        end.RecordedLatitude = known?.Latitude ?? end.Latitude;
        end.RecordedLongitude = known?.Longitude ?? end.Longitude;
    }
}

public sealed record Place(double Lat, double Lng, string Name, string Street, string Number, string Zip, string City);
public enum Lookup { Found, NotFound, Failed }

// Addresses to positions and back, through the same service and rate limit as the map's search.
public sealed class Geocoder(IDbContextFactory<AlfredDb> factory, PlaceSearch search, TimeProvider clock)
{
    static readonly TimeSpan Kept = TimeSpan.FromDays(30);

    public Task<(Lookup Outcome, Place? Place)> Forward(string address, CancellationToken ct) =>
        Ask("q:" + address.Trim().ToLowerInvariant(), () => search.Ask(new PlaceQuery(address.Trim(), null, null, null, null, null, 1), ct), ct);

    // Positions are rounded to about eleven metres, so home and work are asked for once.
    public Task<(Lookup Outcome, Place? Place)> Reverse(double lat, double lng, CancellationToken ct) =>
        Ask(string.Create(CultureInfo.InvariantCulture, $"r:{lat:F4},{lng:F4}"), () => search.Reverse(lat, lng, ct), ct);

    async Task<(Lookup, Place?)> Ask(string key, Func<Task<(byte[]? Answer, int Status)>> service, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await factory.CreateDbContextAsync(ct);
        var known = await db.GeocodeCache.FindAsync([key], ct);
        if (known != null && now - known.FoundUtc < Kept)
            return (Lookup.Found, new(known.Latitude, known.Longitude, known.Name, known.Street, known.Number, known.Zip, known.City));
        var (answer, _) = await service();
        if (answer == null) return (Lookup.Failed, null);
        Place place;
        try
        {
            using var json = JsonDocument.Parse(answer);
            var features = json.RootElement.GetProperty("features");
            if (features.GetArrayLength() == 0) return (Lookup.NotFound, null);
            var position = features[0].GetProperty("geometry").GetProperty("coordinates");
            var properties = features[0].GetProperty("properties");
            string Text(string name, int length) => properties.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() is { } text ? text[..Math.Min(text.Length, length)] : "" : "";
            var street = Text("street", 100);
            var number = Text("housenumber", 10);
            // A road as a whole carries its name as its own name.
            if (street.Length == 0 && number.Length == 0 && Text("osm_key", 20) == "highway") street = Text("name", 100);
            place = new(position[1].GetDouble(), position[0].GetDouble(), Text("name", 100), street, number, Text("postcode", 10), Text("city", 60));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            return (Lookup.Failed, null);
        }
        if (known == null) db.GeocodeCache.Add(known = new GeocodeEntry { Key = key });
        (known.Latitude, known.Longitude, known.Name, known.Street, known.Number, known.Zip, known.City, known.FoundUtc) =
            (place.Lat, place.Lng, place.Name, place.Street, place.Number, place.Zip, place.City, now);
        // Another request may have saved the same answer meanwhile, which is just as good.
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { }
        return (Lookup.Found, place);
    }
}

public sealed class TripStore(IDbContextFactory<AlfredDb> factory, Geocoder geocoder, TimeProvider clock, ILogger<TripStore> log)
{
    static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");
    const string Minute = "yyyy-MM-ddTHH:mm";
    // How long a request waits for the service before the trip is left to the queue.
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    static DateTime? Utc(string? local)
    {
        if (!DateTime.TryParseExact(local, Minute, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            || time.Year is < 2000 or > 2100) return null;
        // The hour the clocks skip in spring does not exist, so it is read as the hour after.
        if (Zone.IsInvalidTime(time)) time = time.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(time, Zone);
    }

    static EndView View(TripEnd? end) => end == null ? new(null, null, null, false, null)
        : new(end.Address, end.Latitude, end.Longitude, end.NotFound, end.RecordedName == null ? null
            : new(end.RecordedName, end.RecordedAddress ?? "", end.RecordedLatitude ?? 0, end.RecordedLongitude ?? 0));

    public async Task<List<TripView>> Trips(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var trips = await db.Trips.AsNoTracking().OrderByDescending(t => t.StartUtc).ThenByDescending(t => t.TripId).ToListAsync(ct);
        var ends = await db.TripEnds.AsNoTracking().ToDictionaryAsync(e => (e.TripId, e.Arrival), ct);
        string Local(DateTime utc) => Shell.Local(utc).ToString(Minute, CultureInfo.InvariantCulture);
        return [.. trips.Select(t => new TripView(t.TripId, Local(t.StartUtc), Local(t.EndUtc),
            (int)Math.Round((t.EndUtc - t.StartUtc).TotalMinutes), t.Km,
            View(ends.GetValueOrDefault((t.TripId, false))), View(ends.GetValueOrDefault((t.TripId, true)))))];
    }

    public async Task<TripResult> Add(NewTrip input, CancellationToken ct)
    {
        string from = input.From?.Trim() ?? "", to = input.To?.Trim() ?? "";
        DateTime? start = Utc(input.Start), end = Utc(input.End);
        var error = from.Length is 0 or > 200 ? "Skriv fra sted." : start == null ? "Vælg fra tidspunkt."
            : to.Length is 0 or > 200 ? "Skriv til sted." : end == null ? "Vælg til tidspunkt."
            : end <= start ? "Til tidspunkt skal være efter fra tidspunkt."
            : input.Km is not (> 0 and <= 3000) ? "Skriv afstanden i km." : null;
        if (error != null) return new(error);

        long id;
        await using (var db = await factory.CreateDbContextAsync(ct))
        {
            var places = JsonSerializer.Serialize(await db.KnownPlaces.AsNoTracking().ToListAsync(ct));
            var trip = new Trip { StartUtc = start!.Value, EndUtc = end!.Value, Km = input.Km!.Value };
            // One save inside one transaction: the trip and both its ends, or nothing.
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                trip.TripId = 0;
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                db.Trips.Add(trip);
                await db.SaveChangesAsync(ct);
                foreach (var (address, arrival) in new[] { (from, false), (to, true) })
                {
                    var made = new TripEnd { TripId = trip.TripId, Arrival = arrival, Address = address, PlacesJson = places };
                    TripLog.Record(made, []);
                    db.TripEnds.Add(made);
                }
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            });
            id = trip.TripId;
        }

        // The trip is saved. What the service cannot answer now waits in the queue.
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
        patience.CancelAfter(Patience);
        var answering = true;
        foreach (var arrival in new[] { false, true })
        {
            if (answering)
            {
                try { answering = await LookUp(id, arrival, patience.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    answering = false;
                    await Postpone(id, arrival, failed: true, ct);
                }
            }
            else await Postpone(id, arrival, failed: false, ct);
        }
        return new(null, id);
    }

    public async Task<bool> Remove(long id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var trip = await db.Trips.FindAsync([id], ct);
        if (trip == null) return false;
        db.TripEnds.RemoveRange(await db.TripEnds.Where(e => e.TripId == id).ToListAsync(ct));
        db.Trips.Remove(trip);
        await db.SaveChangesAsync(ct);
        return true;
    }

    // The queue: one position or address at a time, until the service stops answering.
    public async Task LookUpDue(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        List<(long Trip, bool Arrival)> due;
        await using (var db = await factory.CreateDbContextAsync(ct))
            due = (await db.TripEnds.AsNoTracking()
                    .Where(e => (e.Latitude == null && !e.NotFound || e.Address == null && e.Latitude != null)
                        && (e.NextLookupUtc == null || e.NextLookupUtc <= now))
                    .OrderBy(e => e.NextLookupUtc).ThenBy(e => e.TripId).ThenBy(e => e.Arrival)
                    .Select(e => new { e.TripId, e.Arrival }).ToListAsync(ct))
                .Select(e => (e.TripId, e.Arrival)).ToList();
        foreach (var (trip, arrival) in due)
            if (!await LookUp(trip, arrival, ct)) break;
    }

    // False when the service did not answer.
    async Task<bool> LookUp(long trip, bool arrival, CancellationToken ct)
    {
        TripEnd? end;
        await using (var db = await factory.CreateDbContextAsync(ct))
            end = await db.TripEnds.AsNoTracking().SingleOrDefaultAsync(e => e.TripId == trip && e.Arrival == arrival, ct);
        if (end == null) return true;
        var forward = end.Latitude == null;
        if (forward ? end.NotFound || end.Address == null : end.Address != null) return true;
        var (outcome, place) = forward ? await geocoder.Forward(end.Address!, ct)
            : await geocoder.Reverse(end.Latitude!.Value, end.Longitude!.Value, ct);
        if (outcome == Lookup.Failed)
        {
            await Postpone(trip, arrival, failed: true, ct);
            return false;
        }

        // Read again: the trip may have been deleted, or the places applied, while the service answered.
        await using var write = await factory.CreateDbContextAsync(ct);
        end = await write.TripEnds.SingleOrDefaultAsync(e => e.TripId == trip && e.Arrival == arrival, ct);
        if (end == null) return true;
        var places = end.PlacesJson != null ? JsonSerializer.Deserialize<List<KnownPlace>>(end.PlacesJson)!
            : await write.KnownPlaces.AsNoTracking().ToListAsync(ct);
        if (forward)
        {
            if (place == null) end.NotFound = true;
            else (end.Latitude, end.Longitude) = (place.Lat, place.Lng);
            TripLog.Record(end, places);
        }
        else
        {
            var found = place == null ? "" : TripLog.Address(place.Street, place.Number, place.Zip, place.City);
            end.Address = found.Length > 0 ? found : place is { Name.Length: > 0 } ? place.Name : "Ukendt adresse";
            // A position matched before keeps its recorded place. Only the actual address was missing.
            if (end.RecordedLatitude == null) TripLog.Record(end, places);
            else if (end.RecordedName == null) end.RecordedAddress = end.Address;
        }
        (end.PlacesJson, end.Attempts, end.NextLookupUtc) = (null, 0, null);
        await write.SaveChangesAsync(ct);
        return true;
    }

    async Task Postpone(long trip, bool arrival, bool failed, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var end = await db.TripEnds.SingleOrDefaultAsync(e => e.TripId == trip && e.Arrival == arrival, ct);
        if (end == null) return;
        if (failed) end.Attempts++;
        // A minute, then five, 25, two hours and so on, at most twelve hours.
        end.NextLookupUtc = clock.GetUtcNow().UtcDateTime.AddMinutes(Math.Min(Math.Pow(5, Math.Max(end.Attempts, 1) - 1), 720));
        await db.SaveChangesAsync(ct);
        if (failed) log.LogInformation("An address lookup failed and waits.");
    }

    public async Task<List<PlaceView>> Places(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return [.. (await db.KnownPlaces.AsNoTracking().OrderBy(p => p.KnownPlaceId).ToListAsync(ct)).Select(p =>
            new PlaceView(p.KnownPlaceId, p.Name, p.Street, p.Number, p.Zip, p.City, p.Latitude, p.Longitude, p.Diameter))];
    }

    // Coordinates are given when the place was put on the map. Otherwise the address is looked up.
    public async Task<PlaceResult> Save(PlaceInput input, CancellationToken ct)
    {
        string name = input.Name?.Trim() ?? "", street = input.Street?.Trim() ?? "", number = input.Number?.Trim() ?? "",
            zip = input.Zip?.Trim() ?? "", city = input.City?.Trim() ?? "";
        if (name.Length is 0 or > 60) return new("Skriv et vist navn.");
        if (input.Diameter is not (>= 10 and <= 5000)) return new("Diameteren skal være et helt tal fra 10 til 5000 m.");
        if (street.Length > 100 || number.Length > 10 || zip.Length > 10 || city.Length > 60) return new("Adressen er for lang.");
        await using var db = await factory.CreateDbContextAsync(ct);
        var place = input.Id is { } id ? await db.KnownPlaces.FindAsync([id], ct) : new KnownPlace();
        if (place == null) return new("Stedet findes ikke længere.");

        double lat, lng;
        if (input.Lat is { } givenLat && input.Lng is { } givenLng)
        {
            if (!(Math.Abs(givenLat) <= 90 && Math.Abs(givenLng) <= 180)) return new("Tryk på kortet for at vælge midten.");
            (lat, lng) = (givenLat, givenLng);
        }
        else if (input.Id != null && (street, number, zip, city) == (place.Street, place.Number, place.Zip, place.City))
            (lat, lng) = (place.Latitude, place.Longitude);
        else
        {
            if (street.Length == 0 || number.Length == 0 || zip.Length == 0 || city.Length == 0) return new("Skriv vej, husnummer, postnummer og by.");
            var (outcome, hit) = await geocoder.Forward(TripLog.Address(street, number, zip, city), ct);
            if (outcome == Lookup.Failed) return new(PlaceResult.Unavailable);
            // Only the very house counts: a road or a neighbour is what the known places are there to avoid.
            if (hit == null || !hit.Number.Equals(number, StringComparison.OrdinalIgnoreCase) || hit.Zip.Length > 0 && hit.Zip != zip)
                return new(PlaceResult.NotFound);
            (lat, lng) = (hit.Lat, hit.Lng);
        }
        (place.Name, place.Street, place.Number, place.Zip, place.City, place.Latitude, place.Longitude, place.Diameter) =
            (name, street, number, zip, city, lat, lng, input.Diameter.Value);
        if (input.Id == null) db.KnownPlaces.Add(place);
        await db.SaveChangesAsync(ct);
        return new(null, place.KnownPlaceId);
    }

    public async Task<bool> RemovePlace(long id, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.KnownPlaces.Where(p => p.KnownPlaceId == id).ExecuteDeleteAsync(ct) > 0;
    }

    // Matches every trip against the places as they are now, and says how many trips that changes. Only what is
    // recorded changes, never where the car was. Ends that wait for a position get these places instead of their own.
    public async Task<int> Apply(bool save, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var places = await db.KnownPlaces.AsNoTracking().ToListAsync(ct);
        var snapshot = JsonSerializer.Serialize(places);
        var changed = new HashSet<long>();
        foreach (var end in await db.TripEnds.ToListAsync(ct))
        {
            if (end.Latitude == null)
            {
                if (!end.NotFound) end.PlacesJson = snapshot;
                continue;
            }
            var before = (end.RecordedName, end.RecordedAddress, end.RecordedLatitude, end.RecordedLongitude);
            TripLog.Record(end, places);
            end.PlacesJson = null;
            if (before != (end.RecordedName, end.RecordedAddress, end.RecordedLatitude, end.RecordedLongitude)) changed.Add(end.TripId);
        }
        if (save) await db.SaveChangesAsync(ct);
        return changed.Count;
    }
}

public sealed class TripLookupWorker(TripStore store, ILogger<TripStore> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await store.LookUpDue(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            // Only the type: the message could hold an address.
            catch (Exception e) { log.LogWarning("The address queue failed ({Type}).", e.GetType().Name); }
            try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }
}
