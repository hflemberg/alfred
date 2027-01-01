using System.Net;
using System.Text.Json;
using System.Globalization;

namespace Alfred.Calendar;

public static class CalendarRoutes
{
    const string SettingsPath = "/indstillinger#calendar-settings";

    public static void MapCalendar(this WebApplication app)
    {
        var connection = app.Services.GetService<CalendarConnection>();
        app.MapGet("/kalender", async (CancellationToken ct) =>
        {
            var connected = connection is not null && await connection.Connected(ct);
            return Shell.Page(Area.Calendar, Board(connected));
        });
        app.MapGet("/kalender/calendar.css", () => Asset("calendar.css", "text/css"));
        app.MapGet("/kalender/calendar.js", () => Asset("calendar.js", "text/javascript"));
        if (connection is null) return;

        app.MapPost("/kalender/google/connect", connection.Begin);
        app.MapGet(CalendarCredentials.Callback, connection.Callback);
        app.MapGet("/kalender/data", (string start, string end, CancellationToken ct) => Run(connection, ct,
            async google => Results.Json(await google.View(EventFields.Date(start), EventFields.Date(end)))));
        app.MapGet("/kalender/aftale", (string calendar, string id, CancellationToken ct) => Run(connection, ct,
            async google => Results.Json(await google.Details(calendar, id))));
        app.MapPost("/kalender/gem", (CalendarChange change, CancellationToken ct) => Run(connection, ct, async google =>
        {
            await google.Change(change, delete: false);
            return Results.NoContent();
        }));
        app.MapPost("/kalender/slet", (CalendarChange change, CancellationToken ct) => Run(connection, ct, async google =>
        {
            await google.Change(change with { Event = null }, delete: true);
            return Results.NoContent();
        }));
    }

    static async Task<IResult> Run(CalendarConnection connection, CancellationToken ct, Func<GoogleCalendar, Task<IResult>> work)
    {
        static IResult Error(string message, int status, bool reconnect = false, bool guests = false) =>
            Results.Json(new { message, reconnect, guests }, statusCode: status);
        try { return await work(new GoogleCalendar(connection, await connection.Access(ct), ct)); }
        catch (CalendarInviteException) { return Error("Vælg, om gæsterne skal have besked.", 422, guests: true); }
        catch (CalendarInputException e) { return Error(e.Message, 400); }
        catch (CalendarGoogleException e) when (e.Reconnect) { return Error("Forbind Google Kalender igen i Indstillinger.", 401, reconnect: true); }
        catch (CalendarGoogleException e) when (e.Status is HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict)
        {
            return Error("Aftalen er ændret i Google Kalender. Åbn den igen før du gemmer.", 409);
        }
        catch (CalendarGoogleException e) when (e.Status == HttpStatusCode.Forbidden)
        {
            return Error("Google Kalender tillader ikke denne handling.", 403);
        }
        catch (CalendarGoogleException e) when (e.Status is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            return Error("Aftalen findes ikke længere i Google Kalender.", 404);
        }
        catch (Exception e) when (e is CalendarGoogleException or HttpRequestException or JsonException
            || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return Error("Google Kalender kunne ikke svare. Prøv igen.", 502);
        }
    }

    public static async Task<string> Settings(HttpContext context)
    {
        var connection = context.RequestServices.GetService<CalendarConnection>();
        var stored = connection is null ? null : await connection.Stored(context.RequestAborted);
        var expired = stored is not null && (connection!.Refused || stored.ConsentUntilUtc <= Shell.Clock.GetUtcNow().UtcDateTime);
        var notice = context.Request.Query["kalender"] == "failed"
            ? "<p role=\"alert\">Forbindelsen blev ikke oprettet. Prøv igen.</p>" : "";
        var content = connection is null ? "<p>Tilføj OAuth-oplysninger for at forbinde Google Kalender.</p>"
            : "<form action=\"/kalender/google/connect\" method=\"post\">"
                + (stored is not null && !expired ? "<p>Google Kalender er forbundet.</p>" : "")
                + "<button class=\"button\" type=\"submit\">" + (stored is not null ? "Forny Google-forbindelse" : "Forbind Google Kalender")
                + "</button></form>";
        return "<article id=\"calendar-settings\"><h2>Google Kalender</h2>" + notice
            + (stored is null ? "" : Expiry(stored, expired)) + content + "</article>";
    }

    // Only a date Google has given is shown.
    static string Expiry(SourceConnection stored, bool expired)
    {
        const string id = "google-kalender-expiry";
        const string renew = "Forny her med «Forny Google-forbindelse».";
        var now = Shell.Clock.GetUtcNow().UtcDateTime;
        var until = stored.ConsentUntilUtc;
        if (expired) return Shell.Expiry(id, "alert", until <= now ? "Udløbet " + Shell.Moment(until.Value) : "Udløbet",
            "Google har afvist forbindelsen. Kalenderen kan hverken vises eller ændres. " + renew);
        if (until is null) return Shell.Expiry(id, "", "Ukendt", stored.ConsentedUtc is { } given
            ? $"Du gav adgang {Shell.Moment(given)}. Google har ikke oplyst nogen udløbsdato. " + renew
            : "Alfred gemmer ikke, hvornår du gav adgang, og ved det først, når Google afviser forbindelsen. " + renew);
        return until <= now.AddDays(3)
            ? Shell.Expiry(id, "status", Shell.Moment(until.Value) + " – udløber snart", renew)
            : Shell.Expiry(id, "", Shell.Moment(until.Value), renew);
    }

    static IResult Asset(string name, string mime)
    {
        using var stream = typeof(CalendarRoutes).Assembly.GetManifestResourceStream("Alfred.Calendar." + name)!;
        using var reader = new StreamReader(stream);
        return Results.Content(reader.ReadToEnd(), mime + "; charset=utf-8");
    }

    public static string Board(bool connected)
    {
        var disabled = connected ? "" : " disabled";
        var setup = connected ? "" : $"""<p><a href="{SettingsPath}">Forbind Google Kalender i Indstillinger</a></p>""";
        var today = Shell.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $$"""
            <link rel="stylesheet" href="/kalender/calendar.css">
            <script src="/kalender/calendar.js" defer></script>
            <div id="kalender" aria-label="Kalender" data-connected="{{(connected ? "true" : "false")}}" data-today="{{today}}">
              <div class="cal-toolbar">
                <h2 id="cal-period" aria-live="polite"></h2>
                <div class="cal-controls">
                  <button type="button" aria-label="Forrige periode" id="cal-prev"{{disabled}}>‹</button>
                  <button type="button" aria-label="Næste periode" id="cal-next"{{disabled}}>›</button>
                  <button type="button" id="cal-today"{{disabled}}>I dag</button>
                  <select aria-label="Visning" id="cal-view"{{disabled}}>
                    <option value="day">Dag</option><option value="work">Arbejdsuge</option>
                    <option value="week" selected>Uge</option><option value="month">Måned</option><option value="year">År</option>
                  </select>
                  <button type="button" class="cal-primary" id="cal-add" disabled>Ny aftale</button>
                </div>
              </div>
              <div class="cal-layout">
                <details id="cal-list" class="cal-surface cal-list">
                  <summary>Kalenderliste</summary>
                  <div id="cal-calendars" role="group" aria-label="Kalenderliste"></div>
                </details>
                <div id="cal-board" class="cal-surface"></div>
              </div>
              <p id="cal-status" role="status"></p>
              <p id="cal-error" role="alert" hidden></p>
              {{setup}}
              <dialog id="cal-dialog" aria-labelledby="cal-dialog-title"></dialog>
            </div>
            """;
    }
}
