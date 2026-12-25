using System.Net;
using System.Text.Json.Nodes;

// Stands in for the public endpoints of clever.dk. Every location here is made up.
sealed class FakeClever : HttpMessageHandler
{
    public readonly List<(string Path, string Agent, DateTime At)> Requests = [];
    public bool Fail;
    // The number of Clever locations besides the fixed ones.
    public int Extra = 10;
    public bool WithPartners = true;
    // The large list as the source has served it: one record in the middle of it spliced from two versions.
    public string? Damage;
    public string Name = "Eksempel Clever, blandet";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        await Task.Yield();
        ct.ThrowIfCancellationRequested();
        var path = request.RequestUri!.ToString().Replace("https://clever.dk/api/v2/chargers/", "");
        Requests.Add((path, request.Headers.UserAgent.ToString(), DateTime.UtcNow));
        if (Fail && path == "clusters") return new(HttpStatusCode.ServiceUnavailable);
        JsonNode answer = path switch
        {
            "roaming-agreements" => new JsonArray(new JsonObject { ["referenceId"] = "EWI", ["displayName"] = "EWII" }),
            "locations" => Locations(),
            "clusters" => new JsonArray(
                // Norway: outside the tiles over Denmark, found only through the overview.
                Cluster("Partner", "ukq", "edf"), Cluster("Clever", "u4p", "cle"), Cluster("Partner", "gcp", "zzz")),
            _ => Tile(path["locations-by-area/".Length..])
        };
        var body = answer.ToJsonString();
        if (Damage != null && path == "locations")
        {
            var at = body.IndexOf("\"evses\"", body.IndexOf("\"own3\":{", StringComparison.Ordinal), StringComparison.Ordinal);
            // Either no JSON any more, or still JSON with a part of the record lost.
            body = Damage == "broken" ? body[..at] + "\"ev{\"" + body[(at + 12)..] : body[..at] + "\"lost\"" + body[(at + 7)..];
        }
        return new(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
    }

    static JsonObject Cluster(string type, string geohash, string code) => new()
    {
        ["clusterType"] = type, ["geohash"] = geohash,
        ["evseBreakdown"] = new JsonArray(new JsonObject { ["operator"] = code, ["count"] = 2 })
    };

    static JsonObject At(double lat, double lng) => new() { ["lat"] = lat, ["lng"] = lng };

    static JsonObject Connector(string speed, string plug, double? power) =>
        new() { ["speed"] = speed, ["plugType"] = plug, ["maxPowerKw"] = power };

    static JsonObject Own(string id, string name, string state, params JsonObject[] connectors)
    {
        var evses = new JsonObject();
        for (var i = 0; i < connectors.Length; i++)
            evses["evse" + i] = new JsonObject { ["connectors"] = new JsonObject { ["1"] = connectors[i] } };
        return new()
        {
            ["locationId"] = id, ["name"] = name, ["coordinates"] = At(55.9, 8.9), ["state"] = state,
            ["address"] = new JsonObject { ["address"] = "Eksempelvej 1", ["postalCode"] = "7000", ["city"] = "Eksempelby", ["countryCode"] = "DK" },
            ["evses"] = evses
        };
    }

    JsonObject Locations()
    {
        var all = new JsonObject
        {
            ["blend"] = Own("blend", Name, "Operational", Connector("Rapid", "CCS", 300), Connector("Standard", "Type2", 22),
                Connector("Standard", "Type2", null), Connector("Rapid", "CHAdeMO", 50)),
            ["planned"] = Own("planned", "Eksempel planlagt", "Planned", Connector("Fast", "CCS", 50))
        };
        for (var i = 0; i < Extra; i++) all["own" + i] = Own("own" + i, "Eksempel " + i, "Operational", Connector("Fast", "CCS", 50));
        return all;
    }

    static JsonObject Partner(string id, string code, string origin = "Roaming", string state = "Operational") => new()
    {
        ["locationId"] = id, ["name"] = "Eksempel partner " + id, ["coordinates"] = At(55.9, 9.1),
        ["origin"] = origin, ["operator"] = code, ["state"] = state,
        ["evseBreakdown"] = new JsonArray(new JsonObject { ["speed"] = "Fast", ["plugType"] = "CCS", ["count"] = 4 })
    };

    static JsonObject TileOwn(string id) => new()
    {
        ["locationId"] = id, ["name"] = "Fra flisen " + id, ["coordinates"] = At(56.2, 10.2), ["origin"] = "Clever", ["state"] = "Active",
        ["evseBreakdown"] = new JsonArray(new JsonObject { ["speed"] = "fast", ["plugType"] = "ccs", ["operator"] = "", ["count"] = 3 })
    };

    JsonArray Tile(string tile)
    {
        if (!WithPartners) return [];
        // The same location comes back in two neighbouring tiles.
        if (tile is "u1z" or "u4p")
        {
            var found = new JsonArray(Partner("near", "EWI"), Partner("other", "XXX"), Partner("soon", "EWI", state: "Planned"));
            // A tile lists Clever's own locations too, in lower case and without address or power.
            if (Damage == null) found.Add(Partner("own", "EWI", origin: "Clever"));
            else { found.Add(TileOwn("own3")); found.Add(TileOwn("own4")); }
            return found;
        }
        if (tile == "ukq") return new(Partner("far", "EDF"));
        return [];
    }
}
