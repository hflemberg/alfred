using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Alfred.Calendar;
using Microsoft.AspNetCore.WebUtilities;

public sealed class FakeGoogle : HttpMessageHandler
{
    public sealed record Write(string Method, string Path, string Send, string Etag, JsonObject? Body);
    readonly Dictionary<(string Calendar, string Id), JsonObject> events = [];
    readonly HashSet<(string Calendar, string Id)> exceptions = [];
    int number;
    public int AuthExchanges { get; private set; }
    public int Refreshes { get; private set; }
    public List<Write> Writes { get; } = [];
    public (string Min, string Max) LastRange { get; private set; }

    public FakeGoogle()
    {
        var holiday = new JsonObject
        {
            ["summary"] = "Syntetisk mærkedag", ["start"] = new JsonObject { ["date"] = "2026-03-27" },
            ["end"] = new JsonObject { ["date"] = "2026-03-28" }
        };
        Seed("holidays", "holiday", holiday);
        var meeting = Sample("Syntetisk møde", "2026-03-26", "+01:00");
        meeting["attendees"] = new JsonArray(new JsonObject { ["email"] = "guest@example.test", ["responseStatus"] = "accepted" });
        meeting["conferenceData"] = new JsonObject { ["conferenceId"] = "synthetic" };
        meeting["attachments"] = new JsonArray(new JsonObject { ["fileUrl"] = "https://example.test/attachment" });
        Seed("own", "meeting", meeting);
        var master = Sample("Syntetisk serie", "2026-03-26", "+01:00");
        master["recurrence"] = new JsonArray("RRULE:FREQ=WEEKLY;COUNT=4");
        Seed("own", "series", master);
        foreach (var date in new[] { "2026-03-26", "2026-04-02", "2026-04-09" })
        {
            var instance = Sample("Syntetisk serie", date, date.Contains("-03-") ? "+01:00" : "+02:00");
            instance["recurringEventId"] = "series";
            instance["originalStartTime"] = instance["start"]!.DeepClone();
            if (date == "2026-04-09") instance["status"] = "cancelled";
            Seed("own", "series_" + date.Replace("-", ""), instance);
        }
    }

    static JsonObject Sample(string title, string day, string offset) => new()
    {
        ["summary"] = title,
        ["start"] = new JsonObject { ["dateTime"] = day + "T09:00:00" + offset, ["timeZone"] = "Europe/Copenhagen" },
        ["end"] = new JsonObject { ["dateTime"] = day + "T10:00:00" + offset, ["timeZone"] = "Europe/Copenhagen" }
    };

    void Seed(string calendar, string id, JsonObject item)
    {
        item["id"] = id;
        item["etag"] = $"\"etag-{id}\"";
        events[(calendar, id)] = item;
    }

    public string Etag(string calendar, string id) => events[(calendar, id)].Text("etag");
    public void Remove(string calendar, string id) => events.Remove((calendar, id));
    public void RestoreOccurrence(string calendar, string id) => exceptions.Remove((calendar, id));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        lock (events) return Reply(request, body);
    }

    HttpResponseMessage Reply(HttpRequestMessage request, string? content)
    {
        var uri = request.RequestUri!;
        if (uri.Host == "oauth2.googleapis.com")
        {
            var post = QueryHelpers.ParseQuery(content);
            CalendarChecks.Check(post["client_secret"] == "synthetic-secret", "Only the fake may see synthetic client credentials.");
            if (post["grant_type"] == "authorization_code")
            {
                AuthExchanges++;
                CalendarChecks.Check(post["code"] == "synthetic-code" && post["code_verifier"].ToString().Length >= 43, "PKCE verifier.");
                return Json(new { access_token = "synthetic-access", expires_in = 3600, refresh_token = "synthetic-refresh", refresh_token_expires_in = 604800,
                    scope = CalendarCredentials.Scopes });
            }
            Refreshes++;
            CalendarChecks.Check(post["refresh_token"] == "synthetic-refresh", "Protected refresh token round-trips.");
            return Json(new { access_token = "synthetic-access", expires_in = 3600 });
        }
        CalendarChecks.Check(uri.Host == "www.googleapis.com" && request.Headers.Authorization?.Parameter == "synthetic-access",
            "The fake accepts only Calendar API requests with the fake token.");
        var query = QueryHelpers.ParseQuery(uri.Query);
        var parts = uri.AbsolutePath.Split('/').Select(Uri.UnescapeDataString).ToArray();
        if (parts[3] == "users")
        {
            if (query.GetValueOrDefault("pageToken") == "next")
                return Json(new { items = new[] { new { id = "holidays", summary = "Mærkedage", accessRole = "reader", backgroundColor = "#33b679" } } });
            return Json(new { items = new[] { new { id = "own", summary = "Syntetisk kalender", accessRole = "owner", primary = true } },
                nextPageToken = "next" });
        }
        var calendar = parts[4];
        var id = parts.Length > 6 ? parts[6] : "";
        var method = request.Method.Method;
        if (method == "GET")
        {
            if (parts.Length > 7 && parts[7] == "instances")
            {
                return Json(new { items = events.Where(pair => pair.Key.Calendar == calendar && pair.Value.Text("recurringEventId") == id)
                    .Select(pair => pair.Value).ToArray() });
            }
            if (id.Length > 0)
                return events.TryGetValue((calendar, id), out var item) ? Json(item) : new HttpResponseMessage(HttpStatusCode.NotFound);
            var items = events.Where(pair => pair.Key.Calendar == calendar);
            if (query.GetValueOrDefault("singleEvents") == "true")
            {
                if (calendar == "own") LastRange = (query["timeMin"]!, query["timeMax"]!);
                items = items.Where(pair => pair.Value["recurrence"] is not JsonArray { Count: > 0 } && pair.Value.Text("status") != "cancelled");
            }
            else items = items.Where(pair => exceptions.Contains(pair.Key) || pair.Value.Text("status") == "cancelled"
                || pair.Value.Text("recurringEventId").Length == 0);
            return Json(new { items = items.Select(pair => pair.Value).ToArray() });
        }
        var payload = content is null ? null : JsonNode.Parse(content)!.AsObject();
        var etag = request.Headers.TryGetValues("If-Match", out var matches) ? matches.Single() : "";
        if (id.Length > 0 && !events.TryGetValue((calendar, id), out _)) return new HttpResponseMessage(HttpStatusCode.NotFound);
        if (etag.Length > 0 && etag != Etag(calendar, id)) return new HttpResponseMessage(HttpStatusCode.PreconditionFailed);
        Writes.Add(new Write(method, uri.AbsolutePath, query["sendUpdates"]!, etag, payload));
        if (method == "DELETE")
        {
            Remove(calendar, id);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
        if (method == "PATCH")
        {
            var item = events[(calendar, id)];
            if (item.Text("recurringEventId").Length > 0) exceptions.Add((calendar, id));
            foreach (var (key, value) in payload!) item[key] = value?.DeepClone();
            item["etag"] = $"\"revision-{++number}\"";
            return Json(item);
        }
        id = payload.Text("id") is { Length: > 0 } proposed ? proposed : "new" + ++number;
        if (events.ContainsKey((calendar, id))) return new HttpResponseMessage(HttpStatusCode.Conflict);
        var added = payload!.DeepClone().AsObject();
        Seed(calendar, id, added);
        return Json(added);
    }

    static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
}
