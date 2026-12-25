using System.Net;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Web;

// Stands in for Fødevarestyrelsen's smiley file, Overpass and Nominatim. Every restaurant here is made up.
sealed class FakeMcDonalds : HttpMessageHandler
{
    public readonly List<(string Host, string Agent, DateTime At, string Query)> Requests = [];
    public bool Fail;
    // Restaurants in the register besides the fixed ones, all of them on the map.
    public int Extra = 10;
    // How many of the extra ones the map knows.
    public int? OnMap;
    public bool Truncated;
    public string? Remark;
    public string Name = "McDonald's Eksempelby";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        await Task.Yield();
        ct.ThrowIfCancellationRequested();
        var url = request.RequestUri!;
        var query = request.Content == null ? url.Query : await request.Content.ReadAsStringAsync(ct);
        Requests.Add((url.Host, request.Headers.UserAgent.ToString(), DateTime.UtcNow, HttpUtility.UrlDecode(query)));
        if (Fail && url.Host == "overpass-api.de") return new(HttpStatusCode.TooManyRequests);
        var (body, type) = url.Host switch
        {
            "pub.fvst.dk" => (Register(), "text/xml"),
            "overpass-api.de" => (Map(), "application/json"),
            "nominatim.openstreetmap.org" => (query.Contains("Ukendt") ? "[]" : """[{"lat":"55.71","lon":"9.21"}]""", "application/json"),
            _ => throw new InvalidOperationException("Unexpected request to " + url.Host)
        };
        return new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, type) };
    }

    static string Row(string id, string name, string address, string pNumber = "", string trade = "Restauranter, kantiner") =>
        $"<Row><ID_nummer>{id}</ID_nummer><P_nummer>{pNumber}</P_nummer><Smileybranche>{SecurityElement.Escape(trade)}</Smileybranche>"
        + $"<Virksomhed>{SecurityElement.Escape(name)}</Virksomhed><Adresse>{address}</Adresse><Postnummer>7000</Postnummer><By>Eksempelby</By></Row>";

    string Register()
    {
        var rows = new StringBuilder("﻿<?xml version=\"1.0\" encoding=\"utf-8\"?><Root>");
        rows.Append(Row("full", Name, "Eksempelvej 1"));
        rows.Append(Row("pnr", "MC DONALD'S Eksempelby Syd", "Eksempelvej 2", "900"));
        rows.Append(Row("lost", "Mcdonalds uden kortpunkt", "Eksempelvej 3"));
        rows.Append(Row("nowhere", "McDonald's Ukendt", "Ukendt Vej 4"));
        for (var i = 0; i < Extra; i++) rows.Append(Row("r" + i, "McDonald's " + i, "Eksempelvej " + (10 + i)));
        rows.Append(Row("chain", "McDonald's Danmark", "Hovedkontoret 1", trade: "Kædekontrol"));
        rows.Append(Row("other", "Eksempelburger", "Eksempelvej 99"));
        rows.Append("</Root>");
        return Truncated ? rows.ToString()[..(rows.Length / 2)] : rows.ToString();
    }

    string Map()
    {
        var elements = new List<object>
        {
            new { type = "node", id = 1, lat = 55.9, lon = 8.9, tags = new Dictionary<string, string> {
                ["fvst:navnelbnr"] = "full", ["phone"] = "+45 00 00 00 00", ["opening_hours"] = "Mo-Th 07:00-23:00; PH off",
                ["drive_through"] = "yes", ["takeaway"] = "only", ["delivery"] = "no", ["internet_access"] = "wlan",
                ["indoor_seating"] = "yes", ["outdoor_seating"] = "yes", ["wheelchair"] = "limited" } },
            // A way has its position in "center". Its P-number points at one restaurant.
            new { type = "way", id = 2, center = new { lat = 55.8, lon = 9.0 }, tags = new Dictionary<string, string> { ["ref:DK:cvr:pnummer"] = "900" } },
            // On the map but not in the register.
            new { type = "node", id = 3, lat = 55.0, lon = 9.0, tags = new Dictionary<string, string>() },
        };
        for (var i = 0; i < (OnMap ?? Extra); i++)
            elements.Add(new { type = "node", id = 100 + i, lat = 56.0, lon = 10.0 + i * .001,
                tags = new Dictionary<string, string> { ["fvst:navnelbnr"] = "r" + i } });
        return JsonSerializer.Serialize(Remark == null ? new { elements } : (object)new { elements, remark = Remark });
    }
}
