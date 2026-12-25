using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

// Fødevarestyrelsen's smiley data lists the restaurants, OpenStreetMap says where they are and what they offer.
// The same selection and matching as tools/mcdonalds-restaurants/mcdonalds_dk.py. McDonald's own site is never used.
public sealed class McDonaldsSource(HttpClient http, TimeSpan pause)
{
    const string Smiley = "https://pub.fvst.dk/publikationer/Smileydata.xml";
    const string Overpass = "https://overpass-api.de/api/interpreter";
    const string Nominatim = "https://nominatim.openstreetmap.org/search";
    const string Query = "[out:json][timeout:120];area[\"ISO3166-1\"=\"DK\"][admin_level=2]->.dk;"
        + "nwr[\"brand:wikidata\"=\"Q38076\"][\"amenity\"=\"fast_food\"](area.dk);out center tags;";
    // OSM element id -> smiley ID, for entries whose OSM reference tags are missing or wrong (checked 2026-12-25).
    static readonly Dictionary<long, string> Manual = new() { [1203063878] = "1358283", [14501215280] = "1603402" };

    // Nominatim's policy: at most one request a second.
    public static McDonaldsSource Create() => new(new HttpClient(new HttpClientHandler
        { AutomaticDecompression = DecompressionMethods.GZip }) { Timeout = TimeSpan.FromMinutes(5) }, TimeSpan.FromSeconds(1.1));

    public sealed record Listed(Restaurant Restaurant, string Street, string PostalCode);

    // The restaurants of the register, with a position and details where the map has them.
    public async Task<List<Listed>> Fetch(CancellationToken ct)
    {
        var register = await Register(ct);
        using var answer = await Map(ct);
        // Overpass answers 200 with a remark and part of the data when a query runs out of time or memory.
        if (answer.RootElement.TryGetProperty("remark", out _)) throw new InvalidDataException("Overpass answered in part");
        var elements = answer.RootElement.GetProperty("elements").EnumerateArray()
            .Select(e => (Element: e, Id: e.GetProperty("id").GetInt64(),
                Tags: e.TryGetProperty("tags", out var t) ? t : default)).ToList();
        var found = new Dictionary<string, (JsonElement Element, long Id, JsonElement Tags)>();
        var taken = new HashSet<long>();
        void Assign(string? id, (JsonElement Element, long Id, JsonElement Tags) e)
        {
            if (id != null && register.ContainsKey(id) && !found.ContainsKey(id) && taken.Add(e.Id)) found[id] = e;
        }
        foreach (var e in elements)
            if (Manual.TryGetValue(e.Id, out var id)) Assign(id, e);
        foreach (var e in elements) Assign(Tag(e.Tags, "fvst:navnelbnr"), e);
        var byNumber = register.Where(r => r.Value.PNumber.Length > 0).ToLookup(r => r.Value.PNumber, r => r.Key);
        foreach (var e in elements)
            if (Tag(e.Tags, "ref:DK:cvr:pnummer") is { } number && byNumber[number].Count() == 1) Assign(byNumber[number].Single(), e);

        foreach (var (id, (element, _, tags)) in found)
        {
            var restaurant = register[id].Restaurant;
            var at = element.TryGetProperty("center", out var center) ? center : element;
            restaurant.Latitude = at.GetProperty("lat").GetDouble();
            restaurant.Longitude = at.GetProperty("lon").GetDouble();
            restaurant.PositionSource = Restaurant.FromMap;
            restaurant.OpeningHours = Cut(Tag(tags, "opening_hours"), 400);
            restaurant.Phone = Phone(Tag(tags, "phone") ?? Tag(tags, "contact:phone"));
            restaurant.Services = Services(tags);
        }
        return [.. register.Values.Select(r => new Listed(r.Restaurant, r.Street, r.PostalCode))];
    }

    // Where an address is, for the few restaurants the map lacks.
    public async Task<(double Latitude, double Longitude)?> Geocode(string street, string postalCode, CancellationToken ct)
    {
        var url = $"{Nominatim}?street={Uri.EscapeDataString(street)}&postalcode={Uri.EscapeDataString(postalCode)}"
            + "&country=Denmark&format=json&limit=1";
        using var request = Request(HttpMethod.Get, url);
        await Task.Delay(pause, ct);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var hits = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        if (hits.RootElement.GetArrayLength() == 0) return null;
        var hit = hits.RootElement[0];
        return (double.Parse(hit.GetProperty("lat").GetString()!, CultureInfo.InvariantCulture),
            double.Parse(hit.GetProperty("lon").GetString()!, CultureInfo.InvariantCulture));
    }

    sealed record Entry(Restaurant Restaurant, string Street, string PostalCode, string PNumber);

    // The file is some 60 MB, so it is read row by row as it arrives and only the matching rows are kept.
    async Task<Dictionary<string, Entry>> Register(CancellationToken ct)
    {
        using var request = Request(HttpMethod.Get, Smiley);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { Async = true, IgnoreWhitespace = true });
        var found = new Dictionary<string, Entry>();
        await reader.MoveToContentAsync();
        await reader.ReadAsync();
        // A file cut off anywhere is not well formed, so reading it to the end also shows that it is whole.
        while (!reader.EOF)
        {
            if (reader.NodeType != XmlNodeType.Element) { await reader.ReadAsync(); continue; }
            var row = (XElement)await XNode.ReadFromAsync(reader, ct);
            string Value(string name) => row.Element(name)?.Value.Trim() ?? "";
            var (id, name) = (Value("ID_nummer"), Value("Virksomhed"));
            if (id.Length is 0 or > 20 || !Regex.IsMatch(name, @"\Amc ?donald", RegexOptions.IgnoreCase)
                || Value("Smileybranche").StartsWith("Kædekontrol", StringComparison.Ordinal)) continue;
            var (street, code) = (Value("Adresse"), Value("Postnummer"));
            var town = string.Join(" ", new[] { code, Value("By") }.Where(x => x.Length > 0));
            found[id] = new(new Restaurant
            {
                SmileyId = id,
                Name = Cut(name, 400)!,
                Address = Cut(string.Join(", ", new[] { street, town }.Where(x => x.Length > 0)), 400)!,
            }, street, code, Value("P_nummer"));
        }
        return found;
    }

    async Task<JsonDocument> Map(CancellationToken ct)
    {
        using var request = Request(HttpMethod.Post, Overpass);
        request.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["data"] = Query });
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
    }

    // A name that says what is asking without naming anyone.
    static HttpRequestMessage Request(HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.UserAgent.ParseAdd("alfred-restaurants/1.0");
        return request;
    }

    static string? Tag(JsonElement tags, string name) =>
        tags.ValueKind == JsonValueKind.Object && tags.TryGetProperty(name, out var value) ? value.GetString() : null;

    static string? Cut(string? text, int length) => text == null || text.Length <= length ? text : text[..length];

    // The last eight digits of the first number, in pairs.
    static string? Phone(string? text)
    {
        var digits = Regex.Replace(text?.Split(';')[0] ?? "", "[^0-9]", "");
        if (digits.Length < 8) return null;
        digits = digits[^8..];
        return string.Join(" ", Enumerable.Range(0, 4).Select(i => digits.Substring(i * 2, 2)));
    }

    static string Services(JsonElement tags)
    {
        bool Yes(string name) => Tag(tags, name) is "yes" or "only";
        return string.Join(",", new[]
        {
            (Yes("drive_through"), "McDrive"), (Yes("takeaway"), "Takeaway"), (Yes("delivery"), "Levering"),
            (Tag(tags, "internet_access") == "wlan", "Wifi"), (Yes("indoor_seating"), "Indendørs pladser"),
            (Yes("outdoor_seating"), "Udendørs pladser"), (Yes("wheelchair"), "Kørestolsadgang"),
            (Tag(tags, "wheelchair") == "limited", "Delvis kørestolsadgang"),
        }.Where(s => s.Item1).Select(s => s.Item2));
    }
}

// OpenStreetMap's way of writing opening hours, in Danish. Anything unusual is left as it is written.
public static class OpeningHours
{
    static readonly Dictionary<string, string> Words = new()
    {
        ["Mo"] = "man", ["Tu"] = "tir", ["We"] = "ons", ["Th"] = "tor", ["Fr"] = "fre", ["Sa"] = "lør", ["Su"] = "søn",
        ["PH"] = "helligdage", ["SH"] = "skoleferier", ["off"] = "lukket", ["closed"] = "lukket",
    };

    public static string Danish(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        if (text.Trim() == "24/7") return "Døgnåbent";
        var hours = Regex.Replace(text.Trim(), @"\b(Mo|Tu|We|Th|Fr|Sa|Su|PH|SH|off|closed)\b", m => Words[m.Value]);
        hours = Regex.Replace(hours.Replace('-', '–'), @"\s*[;,]\s*", ", ");
        return char.ToUpper(hours[0]) + hours[1..];
    }
}
