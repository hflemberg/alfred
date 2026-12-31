using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Web;

// A stand-in for Aula, its token server and EasyIQ. Every name and word is made up.
sealed class FakeAula
{
    // Every request that reached the network, as "METHOD host path [method]".
    public readonly List<string> Calls = [];
    public string Refresh = "refresh-0";
    public int Refreshes, Version = 25;
    // What the token server does next: a status code, "lost" (no answer), "offline" (never sent) or nothing.
    public string? TokenFault;
    public string? Broken;
    public bool Unauthorized, PortalOnly, NoPlanWidget;
    public Func<Task>? DuringToken;

    public HttpMessageHandler Handler() => new Wire(this);

    public AulaSession Session(DateTimeOffset expires) => new(Refresh, "access-" + Refreshes, expires,
        new() { ["Csrfp-Token"] = "csrf-synthetic" });

    sealed class Wire(FakeAula aula) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => aula.Answer(request);
    }

    static HttpResponseMessage Json(JsonNode body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
    static HttpResponseMessage Data(JsonNode? data) => Json(new JsonObject
    {
        ["status"] = new JsonObject { ["code"] = 0, ["message"] = "OK" }, ["data"] = data
    });

    async Task<HttpResponseMessage> Answer(HttpRequestMessage request)
    {
        var url = request.RequestUri!;
        var query = HttpUtility.ParseQueryString(url.Query);
        var method = query["method"];
        lock (Calls) Calls.Add($"{request.Method} {url.Host} {url.AbsolutePath}{(method == null ? "" : " " + method)}");
        if (Broken != null && (method == Broken || url.AbsolutePath == Broken)) return new(HttpStatusCode.InternalServerError);
        if (url.Host == AulaGuard.Login)
        {
            var form = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync());
            if (DuringToken != null) await DuringToken();
            switch (TokenFault)
            {
                case "offline": throw new HttpRequestException(HttpRequestError.ConnectionError, "offline");
                case "lost": Refresh = "spent"; throw new HttpRequestException(HttpRequestError.ResponseEnded, "lost");
                case { } code: return new((HttpStatusCode)int.Parse(code));
            }
            if (form["refresh_token"] != Refresh) return Json(new JsonObject { ["error"] = "invalid_grant" }, HttpStatusCode.BadRequest);
            Refresh = "refresh-" + ++Refreshes;
            return Json(new JsonObject { ["access_token"] = "access-" + Refreshes, ["refresh_token"] = Refresh, ["expires_in"] = 3600 });
        }
        if (url.Host == AulaGuard.EasyIq)
            return PortalOnly ? new(HttpStatusCode.NotFound) : Data0(Appointments(JsonNode.Parse(await request.Content!.ReadAsStringAsync())!["currentWeekNr"]!.ToString()));
        if (url.Host == AulaGuard.Portal) return url.AbsolutePath switch
        {
            "/Aula/AuthenticateAulaUser" => Json(new JsonObject { ["loginId"] = "parent-1", ["child"] = "testbarn" }),
            "/Aula/GetChildren" => Json(new JsonObject { ["Children"] = new JsonArray(new JsonObject { ["Id"] = "77", ["Login"] = "testbarn" }) }),
            "/Aula/SwitchChild" => new(HttpStatusCode.OK),
            _ when !PortalOnly => Json(new JsonArray()),
            _ => Json(new JsonArray(
                new JsonObject { ["itemType"] = 9, ["coursesDisplay"] = "Dansk", ["startTimeIso"] = query["date"]![..10] + "T08:00:00", ["description"] = "<p>Portalplan: l&aelig;s en side.</p>" },
                new JsonObject { ["itemType"] = 7, ["coursesDisplay"] = "Skematime", ["startTimeIso"] = query["date"]![..10] + "T09:00:00", ["description"] = "Ikke en ugeplan" }))
        };
        if (Unauthorized) return new(HttpStatusCode.Unauthorized);
        // Gone until the client has moved on to the version in use.
        if (url.AbsolutePath != "/api/v" + Version) return new(HttpStatusCode.Gone);
        return method switch
        {
            "profiles.getProfilesByLogin" => Data(new JsonObject { ["profiles"] = new JsonArray(new JsonObject
            {
                ["children"] = new JsonArray(new JsonObject
                {
                    ["id"] = 11, ["profileId"] = 12, ["name"] = "Testbarn Hemmeligt", ["userId"] = "testbarn",
                    ["institutionProfile"] = new JsonObject { ["institutionCode"] = "T001", ["institutionName"] = "Hemmelig Testskole" }
                }),
                ["institutionProfiles"] = new JsonArray(new JsonObject { ["id"] = 21 })
            }) }),
            "profiles.getProfileContext" => Data(new JsonObject
            {
                ["userId"] = "guardian-test", ["institutions"] = new JsonArray(),
                ["pageConfiguration"] = new JsonObject { ["widgetConfigurations"] = NoPlanWidget ? new JsonArray() : new JsonArray(
                    new JsonObject { ["aggregatedDisplayMode"] = "Shown", ["widget"] = new JsonObject { ["widgetId"] = "0128" } }) }
            }),
            "calendar.getEventsByProfileIdsAndResourceIds" => Data(Events(JsonNode.Parse(await request.Content!.ReadAsStringAsync())!)),
            "presence.getClosedDays" => Data(new JsonObject { ["institutionClosedDays"] = new JsonArray(new JsonObject
            {
                ["institutionCode"] = "T001", ["closedDaysOverview"] = new JsonObject { ["closedDays"] = new JsonArray(
                    new JsonObject { ["name"] = "Juleferie", ["startDate"] = "2026-12-23", ["endDate"] = "2027-01-01" }) }
            }) }),
            "posts.getAllPosts" => Data(new JsonObject { ["posts"] = new JsonArray(
                Post("Husk skiftetøj", "Fritidsordningen", "2026-12-15T08:00:00+01:00", "<p>Læg skiftetøj i garderoben.</p>"),
                Post("Julehygge fredag", "Kontaktlæreren", "2026-12-17T07:00:00+01:00", "<div>Vi slutter ugen med julehygge.</div><p><b>Tag</b> gerne en kop med &amp; et tæppe.</p><script>alert(1)</script>")) }),
            "messaging.getThreads" => Data(new JsonObject { ["threads"] = new JsonArray(new JsonObject
            {
                ["id"] = 3001, ["subject"] = "Tur i <b>januar</b>", ["creator"] = new JsonObject { ["fullName"] = "Kontaktlæreren" },
                ["latestMessage"] = new JsonObject
                {
                    ["sendDateTime"] = "2026-12-16T13:00:00+01:00", ["text"] = new JsonObject { ["html"] = "Hemmelig beskedtekst" }
                }
            }) }),
            "aulaToken.getAulaToken" => Data(JsonValue.Create("widget-token-synthetic")),
            _ => new(HttpStatusCode.NotFound)
        };
    }

    static HttpResponseMessage Data0(JsonArray appointments) =>
        Json(new JsonObject { ["data"] = new JsonObject { ["appointments"] = appointments } });

    static JsonObject Post(string title, string from, string at, string html) => new()
    {
        ["id"] = title.Length, ["title"] = title, ["publishAt"] = at, ["ownerProfile"] = new JsonObject { ["fullName"] = from },
        ["content"] = new JsonObject { ["html"] = html }
    };

    // Lessons on school days until 22 December, two adults on the first one, one cancelled.
    static JsonArray Events(JsonNode asked)
    {
        var from = DateOnly.Parse(asked["start"]!.ToString()[..10]);
        var to = DateOnly.Parse(asked["end"]!.ToString()[..10]);
        var events = new JsonArray();
        string[] subjects = ["Dansk", "Matematik", "Engelsk"];
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || day < new DateOnly(2026, 12, 7) || day > new DateOnly(2026, 12, 22)) continue;
            for (var i = 0; i < subjects.Length; i++)
            {
                var lesson = new JsonObject
                {
                    ["type"] = "lesson", ["title"] = subjects[i], ["startDateTime"] = $"{day:yyyy-MM-dd}T{8 + i:00}:00:00+01:00",
                    ["endDateTime"] = $"{day:yyyy-MM-dd}T{8 + i:00}:45:00+01:00",
                    ["lesson"] = new JsonObject { ["lessonStatus"] = day == new DateOnly(2026, 12, 18) && i == 2 ? "cancelled" : "normal" }
                };
                events.Add(lesson);
                if (i == 0) events.Add(lesson.DeepClone());
            }
        }
        events.Add(new JsonObject { ["type"] = "event", ["title"] = "Forældremøde", ["startDateTime"] = $"{from:yyyy-MM-dd}T17:00:00+01:00", ["endDateTime"] = $"{from:yyyy-MM-dd}T18:00:00+01:00" });
        return events;
    }

    static JsonArray Appointments(string week) => week == "2026-W51" ? new JsonArray(
        new JsonObject { ["title"] = "Dansk", ["start"] = "2026/12/14 08:00", ["description"] = "<p>Læs 15 minutter.</p>", ["itemType"] = 9 },
        new JsonObject { ["title"] = "Klassens tid", ["start"] = "2026-12-18T10:00:00", ["description"] = "Julehygge. Tag et tæppe med.", ["itemType"] = 9 }) : [];
}
