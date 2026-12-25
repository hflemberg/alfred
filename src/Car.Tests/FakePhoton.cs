using System.Net;
using System.Text.Json;
using System.Web;

// Stands in for Photon. Every place here is made up, the same ones as in design/tests/car.spec.js.
sealed class FakePhoton : HttpMessageHandler
{
    public readonly List<(Uri Url, string Agent)> Requests = [];
    public bool Fail;
    // Set to answer with something that is not the service's JSON.
    public string? Body;

    static object Place(string? name, string key, string value, double lng, double lat, Dictionary<string, object>? more = null)
    {
        var properties = new Dictionary<string, object>(more ?? []) { ["osm_key"] = key, ["osm_value"] = value, ["countrycode"] = "DK" };
        if (name != null) properties["name"] = name;
        return new { type = "Feature", geometry = new { type = "Point", coordinates = new[] { lng, lat } }, properties };
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add((request.RequestUri!, request.Headers.UserAgent.ToString()));
        if (Fail) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var query = HttpUtility.ParseQueryString(request.RequestUri!.Query);
        var q = (query["q"] ?? "").ToLowerInvariant();
        var found = new List<(double Lng, double Lat, object Feature)>();
        void Add(string? name, string key, string value, double lng, double lat, Dictionary<string, object>? more = null) =>
            found.Add((lng, lat, Place(name, key, value, lng, lat, more)));
        if (query["include"] == "osm.amenity.pharmacy") Add("Eksempel Apotek", "amenity", "pharmacy", 11.0, 55.9);
        else if (q.StartsWith("eksempelvej"))
            Add(null, "place", "house", 11.296, 55.507,
                new() { ["street"] = "Eksempelvej", ["housenumber"] = "5", ["postcode"] = "4270", ["city"] = "Eksempelby" });
        else if (q.StartsWith("eksempelbutik"))
            foreach (var (street, lng, lat) in new[] { ("Eksempelgade 1", 10.2, 56.15), ("Eksempelgade 2", 10.4, 55.4), ("Eksempelgade 3", 12.5, 55.68) })
                Add("Eksempelbutik", "shop", "electronics", lng, lat, new() { ["street"] = street, ["postcode"] = "1000", ["city"] = "Eksempelby" });
        else if (q.StartsWith("eksempelby"))
            Add("Eksempelby", "place", "town", 11.29, 55.5, new() { ["extent"] = new[] { 11.25, 55.53, 11.33, 55.48 } });
        if (query["bbox"] is { } bbox)
        {
            var b = bbox.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            found.RemoveAll(f => f.Lng < b[0] || f.Lng > b[2] || f.Lat < b[1] || f.Lat > b[3]);
        }
        var json = Body ?? JsonSerializer.Serialize(new { type = "FeatureCollection", features = found.Select(f => f.Feature) });
        return Task.FromResult(new HttpResponseMessage { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") });
    }
}
