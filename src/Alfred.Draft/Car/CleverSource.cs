using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// The public endpoints the map on https://clever.dk/ladekort/ calls itself, without login or key.
// The same selection as tools/clever-chargers/clever_chargers.py. See docs/charge-points.md.
public sealed class CleverSource(HttpClient http, TimeSpan pause)
{
    const string Api = "https://clever.dk/api/v2/chargers/";
    // The partner networks selected in the map's address. Clever itself is always shown.
    static readonly string[] Partners = ["ALL", "APC", "BYH", "EDF", "EVI", "EWI", "IOY", "PGO", "STE", "UFC"];

    // Without gzip the large location list has arrived corrupted.
    public static CleverSource Create() => new(new HttpClient(new HttpClientHandler
        { AutomaticDecompression = DecompressionMethods.GZip }) { Timeout = TimeSpan.FromMinutes(2) }, TimeSpan.FromSeconds(1));

    public async Task<List<ChargePoint>> Fetch(CancellationToken ct)
    {
        var names = new Dictionary<string, string>();
        using (var agreements = await Get("roaming-agreements", ct))
            foreach (var a in agreements.RootElement.EnumerateArray())
                if (Text(a, "referenceId") is { } code && Text(a, "displayName") is { } name) names[code] = name;

        var points = new Dictionary<string, ChargePoint>();
        var (list, damaged) = Locations(await Bytes("locations", ct));
        foreach (var location in list)
        {
            // A spliced record can still be JSON with parts missing.
            if (!location.TryGetProperty("evses", out var evses))
            {
                damaged = true;
                continue;
            }
            var connectors = evses.EnumerateObject()
                .SelectMany(e => e.Value.GetProperty("connectors").EnumerateObject()).Select(c => c.Value).ToList();
            var point = Point(location, ChargePoint.OwnProvider, "Clever",
                connectors.Select(c => (Text(c, "speed"), Text(c, "plugType"), 1)));
            if (point == null) continue;
            point.Address = Address(location);
            point.MaxPowerKw = connectors.Max(c => c.TryGetProperty("maxPowerKw", out var kw)
                && kw.ValueKind == JsonValueKind.Number ? kw.GetDouble() : (double?)null);
            points[point.LocationId] = point;
        }
        ListDamaged = damaged;
        var inList = points.Keys.ToHashSet();

        // Partner locations are served per map tile (a three-character geohash). Every tile over Denmark is asked,
        // plus any other where the overview places a selected partner. The overview alone misses Danish tiles.
        var tiles = new SortedSet<string>(StringComparer.Ordinal);
        for (var a = 0; a < 8; a++)
            for (var o = 0; o < 16; o++) tiles.Add(Geohash(54.4 + a * 0.5, 7.9 + o * 0.5));
        using (var clusters = await Get("clusters", ct))
            foreach (var cluster in clusters.RootElement.EnumerateArray())
                if (Text(cluster, "clusterType") == "Partner" && Text(cluster, "geohash") is { Length: >= 3 } hash
                    && cluster.GetProperty("evseBreakdown").EnumerateArray()
                        .Any(p => Partners.Contains(Text(p, "operator")?.ToUpperInvariant())))
                    tiles.Add(hash[..3]);
        foreach (var tile in tiles)
        {
            using var found = await Get("locations-by-area/" + tile, ct);
            foreach (var location in found.RootElement.EnumerateArray())
            {
                var code = Text(location, "operator");
                // A tile also lists Clever's own. They are only needed for what a damaged list has lost.
                var own = Text(location, "origin") == "Clever";
                if (own ? !damaged || inList.Contains(Text(location, "locationId") ?? "") : code == null || !Partners.Contains(code)) continue;
                var point = Point(location, own ? ChargePoint.OwnProvider : code!, own ? "Clever" : names.GetValueOrDefault(code!, code!),
                    location.GetProperty("evseBreakdown").EnumerateArray().Select(p =>
                        (Text(p, "speed"), Text(p, "plugType"), p.GetProperty("count").GetInt32())));
                if (point != null) points[point.LocationId] = point;
            }
        }
        return [.. points.Values];
    }

    // The large list is over 8 MB, where the source's delivery network stops compressing and fetches it in pieces of
    // 8 MiB, sometimes from two versions. The record on the boundary is then broken and the whole answer no JSON.
    static (List<JsonElement> Locations, bool Damaged) Locations(byte[] body)
    {
        try
        {
            using var whole = JsonDocument.Parse(body);
            return (whole.RootElement.EnumerateObject().Select(e => e.Value.Clone()).ToList(), false);
        }
        catch (JsonException)
        {
            // Read record by record: a member whose value names the member as its locationId. Latin-1 keeps
            // one character per byte, so the positions are those of the bytes.
            var found = new Dictionary<string, JsonElement>();
            foreach (Match member in Regex.Matches(Encoding.Latin1.GetString(body), "\"([^\"\\\\]{1,200})\":(?=\\{\")"))
                try
                {
                    var reader = new Utf8JsonReader(body.AsSpan(member.Index + member.Length), isFinalBlock: true, state: default);
                    using var value = JsonDocument.ParseValue(ref reader);
                    if (Text(value.RootElement, "locationId") == member.Groups[1].Value)
                        found[member.Groups[1].Value] = value.RootElement.Clone();
                }
                catch (JsonException) { }
            return ([.. found.Values], true);
        }
    }

    // Whether the last list could only be read in part.
    public bool ListDamaged { get; private set; }

    async Task<JsonDocument> Get(string path, CancellationToken ct) => JsonDocument.Parse(await Bytes(path, ct));

    async Task<byte[]> Bytes(string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Api + path);
        request.Headers.UserAgent.ParseAdd("charger-export");
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var answer = await response.Content.ReadAsByteArrayAsync(ct);
        // One request at a time with a pause between them.
        await Task.Delay(pause, ct);
        return answer;
    }

    static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    static string Cut(string text, int length) => text.Length <= length ? text : text[..length];

    // A planned location is left out, as the map hides it. One without an identity or a position cannot be shown.
    static ChargePoint? Point(JsonElement location, string code, string provider,
        IEnumerable<(string? Speed, string? Plug, int Count)> connectors)
    {
        if (Text(location, "state") == "Planned" || Text(location, "locationId") is not { Length: > 0 and <= 200 } id
            || !location.TryGetProperty("coordinates", out var at) || at.ValueKind != JsonValueKind.Object) return null;
        var all = connectors.ToList();
        int Count(string speed) => all.Where(c => string.Equals(c.Speed, speed, StringComparison.OrdinalIgnoreCase)).Sum(c => c.Count);
        return new()
        {
            LocationId = id,
            Name = Cut(Text(location, "name") ?? "", 400),
            Latitude = at.GetProperty("lat").GetDouble(),
            Longitude = at.GetProperty("lng").GetDouble(),
            ProviderCode = Cut(code, 10),
            Provider = Cut(provider, 400),
            StandardConnectors = Count("Standard"),
            FastConnectors = Count("Fast"),
            RapidConnectors = Count("Rapid"),
            Plugs = string.Join(",", new[] { "Type2", "CCS", "CHAdeMO" }
                .Where(plug => all.Any(c => string.Equals(c.Plug, plug, StringComparison.OrdinalIgnoreCase))))
        };
    }

    static string? Address(JsonElement location)
    {
        if (!location.TryGetProperty("address", out var a) || a.ValueKind != JsonValueKind.Object) return null;
        var town = string.Join(" ", new[] { Text(a, "postalCode"), Text(a, "city") }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var address = string.Join(", ", new[] { Text(a, "address"), town }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return address.Length == 0 ? null : Cut(address, 400);
    }

    static string Geohash(double lat, double lng)
    {
        double[][] spans = [[-180, 180], [-90, 90]];
        double[] value = [lng, lat];
        var hash = new char[3];
        for (var i = 0; i < 15; i++)
        {
            var span = spans[i % 2];
            var middle = (span[0] + span[1]) / 2;
            var upper = value[i % 2] >= middle;
            span[upper ? 0 : 1] = middle;
            hash[i / 5] = (char)(hash[i / 5] * 2 + (upper ? 1 : 0));
        }
        return string.Concat(hash.Select(c => "0123456789bcdefghjkmnpqrstuvwxyz"[c]));
    }
}
