using System.Net;
using System.Net.Http.Json;
using Alfred.Calendar;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using static CalendarChecks;

if (args is ["--example", var state])
{
    Shell.Clock = new FixedClock();
    Console.Write(Shell.Render(Area.Calendar, CalendarRoutes.Board(state == "connected")));
    return;
}

const string Address = "http://127.0.0.1:53264";
var browser = args.Contains("--browser");
CalendarChecks.Fields();
var builder = WebApplication.CreateBuilder();
builder.Logging.AddFilter(AlfredLogging.Allows);
builder.Logging.AddFilter("Microsoft.AspNetCore.Server.Kestrel", LogLevel.Error);
builder.Configuration["Alfred:Database"] = $@"Server=(localdb)\MSSQLLocalDB;Database=AlfredCalendarTest_{Guid.NewGuid():N};Integrated Security=true";
builder.Services.AddAlfredData(builder.Configuration, cloud: false);
using var google = new FakeGoogle();
using var transport = new HttpClient(google);
var credentials = new CalendarCredentials("synthetic-client", "synthetic-secret", Address + CalendarCredentials.Callback);
builder.Services.AddSingleton(sp => new CalendarConnection(credentials, sp.GetRequiredService<IDbContextFactory<AlfredDb>>(),
    sp.GetRequiredService<IDataProtectionProvider>(), transport));
builder.WebHost.UseUrls(Address);
await using var app = builder.Build();
Shell.Clock = new FixedClock();
var factory = app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>();
await using var db = await factory.CreateDbContextAsync();
try
{
    await db.Database.MigrateAsync();
    app.UseOwnerGuard(azure: false, local: true, owner: null);
    app.MapSections();
    await app.StartAsync();
    using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(Address) };
    HttpRequestMessage Post(string path, object? body = null, string origin = Address)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, path);
        message.Headers.Add("Origin", origin);
        if (body is not null) message.Content = JsonContent.Create(body);
        return message;
    }

    Check((await client.GetStringAsync("/kalender")).Contains("data-connected=\"false\""), "Disconnected shell.");
    using var wrong = await client.GetAsync(CalendarCredentials.Callback + "?state=forged&code=synthetic-code");
    Check(wrong.Headers.Location?.OriginalString.Contains("kalender=failed") == true && google.AuthExchanges == 0, "Forged callback.");
    using var begin = await client.SendAsync(Post("/kalender/google/connect"));
    var authorization = begin.Headers.Location!;
    var query = QueryHelpers.ParseQuery(authorization.Query);
    Check(authorization.Host == "accounts.google.com" && query["code_challenge_method"] == "S256"
        && query["scope"] == CalendarCredentials.Scopes, "Offline OAuth request with PKCE and narrow scopes.");
    using var callback = await client.GetAsync(CalendarCredentials.Callback + "?code=synthetic-code&state=" + query["state"]);
    Check(callback.Headers.Location?.OriginalString == "/indstillinger#calendar-settings" && google.AuthExchanges == 1, "Valid callback.");
    var stored = await db.SourceConnections.AsNoTracking().SingleAsync();
    Check(stored.ProtectedSession is { Length: > 0 } && !stored.ProtectedSession.Contains("synthetic-refresh"), "Refresh token protected.");
    // Google named seven days, so the settings say when, in Danish time across the change to summer time.
    var settings = await client.GetStringAsync("/indstillinger");
    Check(settings.Contains("id=\"google-kalender-expiry\"") && settings.Contains("</span>02-04-2026 13:00</p>"), "Calendar expiry is shown.");
    // A connection from before the consent time was kept says that it does not know.
    await db.SourceConnections.ExecuteUpdateAsync(set => set.SetProperty(x => x.ConsentedUtc, (DateTime?)null)
        .SetProperty(x => x.ConsentUntilUtc, (DateTime?)null));
    settings = await client.GetStringAsync("/indstillinger");
    Check(settings.Contains("</span>Ukendt</p>") && settings.Contains("gemmer ikke") && !settings.Contains("02-04-2026"),
        "No date is made up.");

    // The menu's order is kept in the database, and only with the menu's own names.
    var order = new { mode = "custom", sections = new[] { "integrations", "general" },
        items = new Dictionary<string, string[]> { ["integrations"] = ["bank", "aula"] } };
    Check((await client.SendAsync(Post("/indstillinger/menu", order))).StatusCode == HttpStatusCode.NoContent
        && (await client.SendAsync(Post("/indstillinger/menu", order with { mode = "other" }))).StatusCode == HttpStatusCode.BadRequest
        && (await client.SendAsync(Post("/indstillinger/menu", order with { sections = ["<script>"] }))).StatusCode == HttpStatusCode.BadRequest,
        "Menu order is validated.");
    Check((await client.GetStringAsync("/indstillinger")).Contains("&quot;sections&quot;:[&quot;integrations&quot;,&quot;general&quot;]"),
        "Menu order comes back from the database.");
    using var replay = await client.GetAsync(CalendarCredentials.Callback + "?code=synthetic-code&state=" + query["state"]);
    Check(replay.Headers.Location?.OriginalString.Contains("kalender=failed") == true && google.AuthExchanges == 1, "Callback cookie consumed.");
    if (browser)
    {
        await app.WaitForShutdownAsync();
        return;
    }

    var view = await client.GetStringAsync("/kalender/data?start=2026-03-26&end=2026-03-31");
    Check(view.Contains("Mærkedage") || view.Contains("M\\u00E6rkedage"), "Second calendar-list page is read.");
    Check(google.LastRange == ("2026-03-26T00:00:00+01:00", "2026-03-31T00:00:00+02:00"), "API range follows Copenhagen DST.");
    Check(google.Refreshes == 1, "A cached access token handles the view.");
    var simple = new CalendarChange("own", "meeting", "\"etag-meeting\"", "one", null,
        new CalendarForm { Calendar = "own", Title = "Ny titel", Start = "2026-03-26", End = "2026-03-26", Guests = "guest@example.test" });
    Check((await client.SendAsync(Post("/kalender/gem", simple, "https://other.invalid"))).StatusCode == HttpStatusCode.Forbidden,
        "Cross-origin mutation blocked.");
    Check((await client.SendAsync(Post("/kalender/slet", simple with { Calendar = "holidays", Id = "holiday" }))).StatusCode
        == HttpStatusCode.BadRequest, "Read-only mutation blocked.");
    Check((await client.SendAsync(Post("/kalender/gem", simple))).StatusCode == HttpStatusCode.UnprocessableEntity,
        "Invitation choice required.");
    Check((await client.SendAsync(Post("/kalender/gem", simple with { Send = false }))).StatusCode == HttpStatusCode.NoContent,
        "Update succeeds.");
    Check(google.Writes.Last() is { Method: "PATCH", Send: "none", Etag: "\"etag-meeting\"" } write
        && write.Body?.Count == 1 && write.Body.Text("summary") == "Ny titel", "Mutation keeps provider-only fields and is conditional.");
    Check((await client.SendAsync(Post("/kalender/gem", simple with { Send = false }))).StatusCode == HttpStatusCode.Conflict,
        "A stale editor is refused.");
    var create = simple with { Id = null, Etag = null, Send = false, RequestId = Guid.NewGuid() };
    Check((await client.SendAsync(Post("/kalender/gem", create))).StatusCode == HttpStatusCode.NoContent
        && (await client.SendAsync(Post("/kalender/gem", create))).StatusCode == HttpStatusCode.BadRequest,
        "A repeated creation uses the same provider ID and creates no duplicate.");

    var repeat = new CalendarChange("own", "series_20260402", "\"etag-series_20260402\"", "one", true,
        new CalendarForm { Calendar = "own", Title = "En forekomst", Start = "2026-04-02", End = "2026-04-02", Repeat = "weekly" });
    Check((await client.SendAsync(Post("/kalender/gem", repeat))).StatusCode == HttpStatusCode.NoContent, "One occurrence.");
    Check(google.Writes.Last().Path.EndsWith("/series_20260402") && google.Writes.Last().Body?["recurrence"] is null,
        "Only the selected occurrence is edited.");
    var remaining = repeat with { Etag = google.Etag("own", "series_20260402"), Scope = "following",
        SeriesEtag = google.Etag("own", "series") };
    var all = remaining with { Scope = "all", Event = repeat.Event! with { Title = "Hele serien" } };
    Check((await client.SendAsync(Post("/kalender/gem", all with { Event = all.Event! with { StartTime = "08:00" } }))).StatusCode
        == HttpStatusCode.BadRequest, "A series schedule change must preserve exceptions.");
    Check((await client.SendAsync(Post("/kalender/gem", all))).StatusCode == HttpStatusCode.NoContent, "Edit all succeeds.");
    Check(google.Writes.Last().Path.EndsWith("/series") && google.Writes.Last().Body?.Count == 1, "All targets the parent.");
    Check((await client.SendAsync(Post("/kalender/gem", remaining))).StatusCode == HttpStatusCode.Conflict,
        "A changed parent is refused even when the occurrence is unchanged.");
    remaining = remaining with { SeriesEtag = google.Etag("own", "series") };
    Check((await client.SendAsync(Post("/kalender/gem", remaining))).StatusCode == HttpStatusCode.BadRequest,
        "A split with a later cancelled exception is refused.");
    google.Remove("own", "series_20260409");
    Check((await client.SendAsync(Post("/kalender/gem", remaining))).StatusCode == HttpStatusCode.BadRequest,
        "A split with an exception on the chosen occurrence is refused.");
    google.RestoreOccurrence("own", "series_20260402");
    Check((await client.SendAsync(Post("/kalender/gem", remaining))).StatusCode == HttpStatusCode.NoContent, "Following split succeeds.");
    var split = google.Writes.TakeLast(2).ToArray();
    Check(split[0].Body?["recurrence"]?[0]?.GetValue<string>() == "RRULE:FREQ=WEEKLY;COUNT=3", "COUNT is split correctly.");
    Check(split[1].Body?["recurrence"]?[0]?.GetValue<string>() == "RRULE:FREQ=WEEKLY;UNTIL=20260402T065959Z",
        "Parent ends just before the original instance in Copenhagen summer time.");
    Check((await client.SendAsync(Post("/kalender/slet", all with { SeriesEtag = google.Etag("own", "series") }))).StatusCode == HttpStatusCode.NoContent
        && google.Writes.Last() is { Method: "DELETE", Send: "all" }, "Delete all sends requested cancellation.");
    Console.WriteLine("Calendar checks passed.");
}
finally
{
    await app.StopAsync();
    await db.Database.EnsureDeletedAsync();
}

sealed class FixedClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.Parse("2026-03-26T11:00:00Z");
}
