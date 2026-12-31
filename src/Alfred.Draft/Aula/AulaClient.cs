using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// The credentials of one login: what the token server gave, and the cookies the login left on aula.dk.
public sealed record AulaSession(string RefreshToken, string AccessToken, DateTimeOffset AccessExpires,
    Dictionary<string, string> Cookies);

public enum AulaRefresh
{
    Renewed,
    // The token server says no. The token is finished.
    Refused,
    // Sent or not, rotated or not: nobody knows. It is never sent again.
    Unknown,
    // Never sent, or turned away without being used. Try again later.
    Later
}

public static class AulaTokens
{
    // The OAuth client of Aula's own mobile app, which the login tool signs in as.
    const string ClientId = "_99949a54b8b65423862aac1bf629599ed64231607a";

    public static async Task<(AulaRefresh Outcome, AulaSession? Session)> Refresh(HttpMessageHandler handler,
        AulaSession session, TimeProvider clock)
    {
        using var http = new HttpClient(new AulaGuard(handler), disposeHandler: false) { Timeout = TimeSpan.FromSeconds(20) };
        using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{AulaGuard.Login}{AulaGuard.TokenPath}")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token", ["client_id"] = ClientId, ["refresh_token"] = session.RefreshToken
            })
        };
        request.Headers.UserAgent.ParseAdd(AulaClient.UserAgent);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        try
        {
            // Not cancelled when the app stops: an answer that is thrown away loses the only valid token.
            using var response = await http.SendAsync(request, CancellationToken.None);
            var status = (int)response.StatusCode;
            if (status is 408 or 429 or >= 500 or >= 300 and < 400) return (AulaRefresh.Later, null);
            if (status is >= 400) return (AulaRefresh.Refused, null);
            var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(CancellationToken.None));
            if (body?["access_token"]?.GetValue<string>() is not { Length: > 0 } access) return (AulaRefresh.Unknown, null);
            var next = body["refresh_token"]?.GetValue<string>() is { Length: > 0 } rotated ? rotated : session.RefreshToken;
            var seconds = body["expires_in"] is JsonValue value && int.TryParse(value.ToString(), out var left) ? left : 3600;
            return (AulaRefresh.Renewed, session with
            {
                RefreshToken = next, AccessToken = access, AccessExpires = clock.GetUtcNow().AddSeconds(seconds)
            });
        }
        catch (HttpRequestException e) when (e.HttpRequestError is HttpRequestError.NameResolutionError
            or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError)
        {
            return (AulaRefresh.Later, null);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException
            or InvalidOperationException or IOException)
        {
            return (AulaRefresh.Unknown, null);
        }
    }
}

// Aula refused the access token.
public sealed class AulaUnauthorizedException() : Exception("Aula refused the session.");
public sealed class AulaAnswerException(int status) : Exception("Aula did not answer as expected.")
{
    public int Status { get; } = status;
}

// Reads what the page shows. One instance is one run with its own cookies.
public sealed class AulaClient : IDisposable
{
    public const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/135.0.0.0 Safari/537.36";
    const string CsrfCookie = "Csrfp-Token";
    static readonly Uri Root = new($"https://{AulaGuard.Api}/");
    static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");

    readonly CookieContainer cookies;
    readonly HttpClient http;
    readonly AulaSession session;
    int version = 25;
    // Sent only while the server-side session is being made.
    bool starting = true;

    // The test hosts hand in a stand-in for the network.
    public static HttpMessageHandler Network(CookieContainer cookies) => new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = true, CookieContainer = cookies,
        AutomaticDecompression = DecompressionMethods.All, ConnectTimeout = TimeSpan.FromSeconds(15)
    };

    public AulaClient(AulaSession session, Func<CookieContainer, HttpMessageHandler> network)
    {
        this.session = session;
        cookies = new CookieContainer();
        foreach (var (name, value) in session.Cookies)
        {
            try { cookies.Add(new Cookie(name, value, "/", ".aula.dk") { Secure = true }); }
            catch (CookieException) { }
        }
        http = new HttpClient(new AulaGuard(network(cookies)))
        {
            Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 20_000_000
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
    }

    public void Dispose() => http.Dispose();

    async Task<HttpResponseMessage> Send(HttpMethod method, string url, HttpContent? content, CancellationToken ct,
        Action<HttpRequestHeaders>? headers = null)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        headers?.Invoke(request.Headers);
        return await http.SendAsync(request, ct);
    }

    static async Task<JsonNode?> Json(HttpResponseMessage response, CancellationToken ct)
    {
        try { return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)); }
        catch (JsonException) { return null; }
    }

    async Task<JsonNode> Call(string method, CancellationToken ct, string query = "", JsonNode? body = null)
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            var url = $"https://{AulaGuard.Api}/api/v{version}?method={method}{query}"
                + (starting ? "&access_token=" + Uri.EscapeDataString(session.AccessToken) : "");
            var post = body != null;
            var csrf = cookies.GetCookies(Root)[CsrfCookie]?.Value;
            using var response = await Send(post ? HttpMethod.Post : HttpMethod.Get, url,
                post ? new StringContent(body!.ToJsonString(), Encoding.UTF8, "application/json") : null, ct,
                headers => { if (post && csrf != null) headers.TryAddWithoutValidation("csrfp-token", csrf); });
            // An API version that is gone answers 410.
            if (response.StatusCode == HttpStatusCode.Gone) { version++; continue; }
            var json = await Json(response, ct);
            var status = json?["status"] as JsonObject;
            if (response.StatusCode == HttpStatusCode.Unauthorized || Number(status?["subCode"]) is 9 or 23)
                throw new AulaUnauthorizedException();
            if (!response.IsSuccessStatusCode || json == null || Number(status?["code"]) is not (null or 0))
                throw new AulaAnswerException((int)response.StatusCode);
            return json;
        }
        throw new AulaAnswerException(410);
    }

    static long? Number(JsonNode? node) => node is JsonValue value
        && long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;
    static string Text(JsonNode? node) => node is JsonValue value ? value.ToString() : "";
    static IEnumerable<JsonObject> Objects(JsonNode? node) => node is JsonArray array ? array.OfType<JsonObject>() : [];
    static JsonNode? At(JsonNode? node, params string[] path)
    {
        foreach (var name in path) node = (node as JsonObject)?[name];
        return node;
    }
    static string Repeat(string name, IEnumerable<string> values) =>
        string.Concat(values.Select(v => $"&{Uri.EscapeDataString(name + "[]")}={Uri.EscapeDataString(v)}"));
    static DateOnly? Day(JsonNode? node) => Moment(node) is { } moment
        ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, Zone).DateTime) : null;
    // A time without an offset is Danish time.
    static DateTimeOffset? Moment(JsonNode? node)
    {
        var text = Text(node);
        if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)) return null;
        if (time.Kind == DateTimeKind.Unspecified) return new(time, Zone.GetUtcOffset(time));
        return DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);
    }

    sealed record Child(long Id, string Login, string Institution);

    static void Add(List<Child> children, JsonObject child, string institution)
    {
        if (Number(child["id"]) is { } id && children.All(c => c.Id != id))
            children.Add(new(id, Text(child["userId"]), institution));
    }

    // Everything the page shows, from the week before this one to four weeks ahead.
    public async Task<AulaHarvest> Harvest(DateOnly today, CancellationToken ct)
    {
        var profiles = await Call("profiles.getProfilesByLogin", ct);
        var context = await Call("profiles.getProfileContext", ct, "&portalrole=guardian&deviceId=alfred");
        starting = false;

        var profile = Objects(At(profiles, "data", "profiles")).FirstOrDefault() ?? throw new AulaAnswerException(200);
        var children = new List<Child>();
        foreach (var child in Objects(profile["children"]))
            Add(children, child, Text(At(child, "institutionProfile", "institutionCode")));
        // Extended access is only named in the context.
        foreach (var institution in Objects(At(context, "data", "institutions")))
            foreach (var child in Objects(institution["children"]))
                Add(children, child, Text(child["institutionCode"]));
        if (children.Count == 0) throw new AulaAnswerException(200);

        var incomplete = false;
        async Task<T?> Part<T>(Func<Task<T>> read) where T : class
        {
            try { return await read(); }
            catch (Exception e) when (e is AulaAnswerException or HttpRequestException or InvalidOperationException
                or FormatException || e is OperationCanceledException && !ct.IsCancellationRequested)
            {
                incomplete = true;
                return null;
            }
        }

        var first = AulaText.Monday(today).AddDays(-7);
        var lessons = await Part(() => Lessons(children, first, 6, ct));
        var codes = children.Select(c => c.Institution).Where(c => c.Length > 0).Distinct().ToList();
        var closed = await Part(() => Closed(codes, ct));
        var posters = Objects(profile["institutionProfiles"]).Select(p => Number(p["id"])).OfType<long>()
            .Concat(children.Select(c => c.Id)).Select(id => id.ToString(CultureInfo.InvariantCulture)).ToList();
        var posts = await Part(() => Posts(posters, ct));
        var mail = await Part(() => Mail(ct));
        var plans = new Dictionary<DateOnly, IReadOnlyDictionary<DateOnly, List<AulaPlan>>>();
        var widget = Objects(At(context, "data", "pageConfiguration", "widgetConfigurations"))
            .Where(w => Text(w["aggregatedDisplayMode"]) is "Shown" or "")
            .Select(w => Text(At(w, "widget", "widgetId"))).ToHashSet();
        if (new[] { "0128", "0001", "0142" }.FirstOrDefault(widget.Contains) is { } planWidget)
        {
            var easy = new EasyIq(this, planWidget, context, children);
            for (var week = 0; week < 4; week++)
            {
                var monday = first.AddDays(week * 7);
                if (await Part(() => easy.Week(monday, ct)) is { } plan) plans[monday] = plan;
            }
        }
        return new(lessons, plans, closed, posts, mail, incomplete);
    }

    async Task<IReadOnlyDictionary<DateOnly, IReadOnlyDictionary<DateOnly, List<AulaLesson>>>> Lessons(
        List<Child> children, DateOnly first, int weeks, CancellationToken ct)
    {
        var seen = new HashSet<(DateOnly, string, string, string)>();
        var found = new List<(DateOnly Day, AulaLesson Lesson)>();
        var ids = new JsonArray([.. children.Select(c => (JsonNode)JsonValue.Create(c.Id))]);
        // Aula is asked two weeks at a time.
        for (var week = 0; week < weeks; week += 2)
        {
            var from = first.AddDays(week * 7);
            var to = from.AddDays(13);
            var answer = await Call("calendar.getEventsByProfileIdsAndResourceIds", ct, body: new JsonObject
            {
                ["instProfileIds"] = ids.DeepClone(), ["resourceIds"] = new JsonArray(),
                ["start"] = Bound(from, TimeOnly.MinValue), ["end"] = Bound(to, new(23, 59, 59))
            });
            if (answer["data"] is not JsonArray events) throw new AulaAnswerException(200);
            foreach (var item in events.OfType<JsonObject>())
            {
                if (Text(item["type"]) != "lesson" || Moment(item["startDateTime"]) is not { } begin
                    || Moment(item["endDateTime"]) is not { } end) continue;
                var start = TimeZoneInfo.ConvertTime(begin, Zone);
                var day = DateOnly.FromDateTime(start.DateTime);
                var lesson = new AulaLesson(start.ToString("HH:mm", CultureInfo.InvariantCulture),
                    TimeZoneInfo.ConvertTime(end, Zone).ToString("HH:mm", CultureInfo.InvariantCulture),
                    AulaText.Cut(Text(item["title"]), 100),
                    Text(At(item, "lesson", "lessonStatus")).Equals("cancelled", StringComparison.OrdinalIgnoreCase));
                // Aula repeats a lesson once for each adult on it.
                var key = (day, lesson.Start, lesson.End, lesson.Subject);
                if (seen.Add(key)) found.Add((day, lesson));
                else if (!lesson.Cancelled)
                {
                    var at = found.FindIndex(f => (f.Day, f.Lesson.Start, f.Lesson.End, f.Lesson.Subject) == key);
                    found[at] = (day, lesson);
                }
            }
        }
        // Every week asked about is answered, also an empty one.
        return Enumerable.Range(0, weeks).Select(w => first.AddDays(w * 7)).ToDictionary(monday => monday,
            monday => (IReadOnlyDictionary<DateOnly, List<AulaLesson>>)found
                .Where(f => AulaText.Monday(f.Day) == monday).GroupBy(f => f.Day).ToDictionary(g => g.Key,
                    g => g.Select(f => f.Lesson).OrderBy(l => l.Start, StringComparer.Ordinal).ToList()));
    }

    static string Bound(DateOnly day, TimeOnly time)
    {
        var offset = Zone.GetUtcOffset(day.ToDateTime(new(12, 0)));
        return $"{day:yyyy-MM-dd} {time:HH:mm:ss}.0000{(offset < TimeSpan.Zero ? "-" : "+")}{offset:hhmm}";
    }

    async Task<List<AulaClosed>> Closed(List<string> codes, CancellationToken ct)
    {
        if (codes.Count == 0) return [];
        var answer = await Call("presence.getClosedDays", ct, Repeat("institutionCodes", codes));
        if (At(answer, "data", "institutionClosedDays") is not JsonArray institutions) throw new AulaAnswerException(200);
        var found = new List<AulaClosed>();
        foreach (var institution in institutions.OfType<JsonObject>())
            foreach (var period in Objects(At(institution, "closedDaysOverview", "closedDays")))
                if (Date(period["startDate"]) is { } from && Date(period["endDate"]) is { } to)
                    found.Add(new(from, to, AulaText.Cut(Text(period["name"]), 100)));
        return found.Distinct().ToList();

        static DateOnly? Date(JsonNode? node) => DateOnly.TryParseExact(Text(node) is { Length: >= 10 } text ? text[..10] : "",
            "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
    }

    async Task<List<AulaPost>> Posts(List<string> profiles, CancellationToken ct)
    {
        var answer = await Call("posts.getAllPosts", ct, "&parent=profile&index=0&limit=20" + Repeat("institutionProfileIds", profiles));
        if (At(answer, "data", "posts") is not JsonArray posts) throw new AulaAnswerException(200);
        return posts.OfType<JsonObject>().Select(p => (At: Moment(p["publishAt"]) ?? Moment(p["timestamp"]), Post: p))
            .OrderByDescending(p => p.At)
            .Select(p => new AulaPost(AulaText.Cut(Text(p.Post["title"]), 200),
                AulaText.Cut(Text(At(p.Post, "ownerProfile", "fullName")), 100),
                p.At is { } moment ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, Zone).DateTime) : null,
                AulaText.Plain(Text(At(p.Post, "content", "html"))))).ToList();
    }

    // The list of threads only: subject, who and when. No thread is opened, and no message text is kept.
    async Task<List<AulaMail>> Mail(CancellationToken ct)
    {
        var answer = await Call("messaging.getThreads", ct, "&sortOn=date&orderDirection=desc&page=0");
        if (At(answer, "data", "threads") is not JsonArray threads) throw new AulaAnswerException(200);
        return threads.OfType<JsonObject>().Take(20).Select(t =>
        {
            var id = Text(t["id"]);
            var from = Text(At(t, "latestMessage", "sender", "fullName"));
            if (from.Length == 0) from = Text(At(t, "creator", "fullName"));
            return new AulaMail(AulaText.Cut(Text(t["subject"]), 200), AulaText.Cut(from, 100),
                Day(At(t, "latestMessage", "sendDateTime")),
                "https://www.aula.dk/portal/#/beskeder" + (id.Length > 0 && id.All(char.IsAsciiLetterOrDigit) ? "/" + id : ""));
        }).ToList();
    }

    // EasyIQ's week plan. Its service is asked first; some schools only answer on the school portal, where the child is
    // chosen in the portal's session before each read.
    sealed class EasyIq(AulaClient aula, string widget, JsonNode context, List<Child> children)
    {
        string? token, parentLogin;
        Dictionary<string, (string Id, string Login)>? portal;

        string Guardian => Text(At(context, "data", "userId"));
        List<string> Institutions => children.Select(c => c.Institution).Where(c => c.Length > 0).Distinct().ToList();

        async Task<string> Token(CancellationToken ct) => token ??=
            Text((await aula.Call("aulaToken.getAulaToken", ct, "&widgetId=" + widget))["data"]) is { Length: > 0 } value
                ? value : throw new AulaAnswerException(200);

        public async Task<IReadOnlyDictionary<DateOnly, List<AulaPlan>>> Week(DateOnly monday, CancellationToken ct)
        {
            var found = new List<(DateOnly Day, AulaPlan Plan)>();
            var failed = false;
            var read = false;
            foreach (var child in children.Where(c => c.Login.Length > 0))
            {
                try
                {
                    var (items, down) = await Service(child, monday, ct);
                    if (items.Count == 0) items = await Portal(child, monday, ct) ?? [];
                    // Nothing from the portal does not mean an empty week while the service is out of order.
                    if (items.Count == 0 && down) throw new AulaAnswerException(503);
                    read = true;
                    foreach (var item in items)
                        if (Entry(item) is { } entry && AulaText.Monday(entry.Day) == monday) found.Add(entry);
                }
                catch (Exception e) when (e is AulaAnswerException or HttpRequestException or InvalidOperationException)
                {
                    failed = true;
                }
            }
            // A plan that was only half read would look complete, so the stored one is kept.
            if (failed || !read) throw new AulaAnswerException(200);
            return found.Distinct().GroupBy(f => f.Day).ToDictionary(g => g.Key, g => g.Select(f => f.Plan).ToList());
        }

        // Keys differ in case between EasyIQ's two sources.
        static string Field(JsonObject item, params string[] names)
        {
            foreach (var name in names)
                foreach (var (key, value) in item)
                    if (key.Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        var text = value is JsonArray list ? string.Join(", ", list.Select(Text)) : Text(value);
                        if (!string.IsNullOrWhiteSpace(text)) return WebUtility.HtmlDecode(text).Trim();
                    }
            return "";
        }

        static (DateOnly Day, AulaPlan Plan)? Entry(JsonObject item)
        {
            var start = Field(item, "startTimeIso", "startDate", "start", "startDateTime", "startTime", "from");
            string[] formats = ["yyyy/MM/dd HH:mm:ss", "yyyy/MM/dd HH:mm"];
            if (!DateTime.TryParseExact(start, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
                && !DateTime.TryParse(start, CultureInfo.InvariantCulture, DateTimeStyles.None, out at)) return null;
            var subject = Field(item, "coursesDisplay", "courses", "course", "subject", "title", "name", "activitiesDisplay");
            var text = AulaText.Plain(Field(item, "description", "details", "note", "content"), 2000);
            if (text.Length == 0) return null;
            return (DateOnly.FromDateTime(at), new(AulaText.Cut(subject.Length == 0 ? "Fælles" : subject, 100), text));
        }

        async Task<(List<JsonObject> Items, bool Down)> Service(Child child, DateOnly monday, CancellationToken ct)
        {
            var bearer = await Token(ct);
            var week = $"{ISOWeek.GetYear(monday.ToDateTime(default))}-W{ISOWeek.GetWeekOfYear(monday.ToDateTime(default))}";
            var institutions = child.Institution.Length > 0 ? [child.Institution] : Institutions;
            var body = new JsonObject
            {
                ["sessionId"] = Guardian, ["currentWeekNr"] = week, ["userProfile"] = "guardian",
                ["institutionFilter"] = new JsonArray([.. institutions.Select(i => (JsonNode)JsonValue.Create(i)!)]),
                ["childFilter"] = new JsonArray(child.Login)
            };
            using var response = await aula.Send(HttpMethod.Post, $"https://{AulaGuard.EasyIq}/api/aula/weekplaninfo",
                JsonContent.Create(body), ct, headers =>
                {
                    headers.Authorization = new("Bearer", bearer);
                    headers.TryAddWithoutValidation("x-aula-institutionfilter", string.Join(",", institutions));
                });
            if (!response.IsSuccessStatusCode)
                return ([], (int)response.StatusCode is 408 or 429 or >= 500);
            return (Objects(At(await Json(response, ct), "data", "appointments")).ToList(), false);
        }

        async Task<JsonNode?> Ask(HttpMethod method, string path, Child child, string childHeader, CancellationToken ct)
        {
            var bearer = await Token(ct);
            var institutions = child.Institution.Length > 0 ? [child.Institution] : Institutions;
            using var response = await aula.Send(method, $"https://{AulaGuard.Portal}{path}", null, ct, headers =>
            {
                headers.Authorization = new("Bearer", bearer);
                headers.Accept.ParseAdd("application/json");
                headers.TryAddWithoutValidation("x-institutionfilter", string.Join(",", institutions));
                headers.TryAddWithoutValidation("x-userprofile", "guardian");
                headers.TryAddWithoutValidation("x-login", Guardian);
                headers.TryAddWithoutValidation("x-child", childHeader);
                headers.TryAddWithoutValidation("x-childfilter", string.Join(",", children.Select(c => c.Login).Where(l => l.Length > 0)));
                headers.TryAddWithoutValidation("x-requested-with", "XMLHttpRequest");
                headers.Referrer = new($"https://{AulaGuard.Portal}/UgeplanWidget");
            });
            if (!response.IsSuccessStatusCode) throw new AulaAnswerException((int)response.StatusCode);
            return await Json(response, ct);
        }

        static string Insensitive(JsonNode? node, string name) => node is JsonObject item ? Field(item, name) : "";

        // Null when the portal does not know the child: then there is no plan to show.
        async Task<List<JsonObject>?> Portal(Child child, DateOnly monday, CancellationToken ct)
        {
            if (portal == null)
            {
                var signedIn = await Ask(HttpMethod.Post, "/Aula/AuthenticateAulaUser", child, child.Login, ct);
                parentLogin = Insensitive(signedIn, "loginId");
                var listed = await Ask(HttpMethod.Get, "/Aula/GetChildren", child, child.Login, ct);
                portal = new(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in Objects(At(listed, "Children")))
                    if (Field(entry, "login") is { Length: > 0 } login && Field(entry, "id") is { Length: > 0 } id)
                        portal[login] = (id, login);
            }
            if (!portal.TryGetValue(child.Login, out var known))
                return portal.Count > 0 ? null : throw new AulaAnswerException(200);
            await Ask(HttpMethod.Post, "/Aula/SwitchChild?loginId=" + Uri.EscapeDataString(known.Id), child, child.Login, ct);
            var on = Insensitive(await Ask(HttpMethod.Post, "/Aula/AuthenticateAulaUser", child, child.Login, ct), "child");
            // Reading on the wrong child would show someone else's week.
            if (on.Length > 0 && !on.Equals(known.Login, StringComparison.OrdinalIgnoreCase)) throw new AulaAnswerException(200);
            var path = $"/Calendar/CalendarGetWeekplanEvents?date={monday:yyyy-MM-dd}T00%3A00%3A00Z&activityFilter=-1&courseFilter=-1"
                + $"&textFilter=&ownWeekPlan=false&loginId={Uri.EscapeDataString(parentLogin is { Length: > 0 } ? parentLogin : known.Id)}";
            var answer = await Ask(HttpMethod.Get, path, child, known.Login, ct);
            var events = Events(answer) ?? throw new AulaAnswerException(200);
            // 8 is important information and 9 the week plan. The rest is the timetable, which Aula already gives.
            return events.Where(e => Field(e, "itemType", "itemTypeId", "type") is "8" or "9").ToList();
        }

        static List<JsonObject>? Events(JsonNode? node)
        {
            if (node is JsonArray list) return list.OfType<JsonObject>().ToList();
            if (node is not JsonObject body) return null;
            foreach (var name in new[] { "events", "calendarevents", "weekplan", "items", "data", "result" })
                foreach (var (key, value) in body)
                    if (key.Equals(name, StringComparison.OrdinalIgnoreCase) && value is JsonArray or JsonObject
                        && Events(value) is { } found) return found;
            return null;
        }
    }
}
