using System.Globalization;
using System.Net;
using System.Reflection;

public enum Area { Today, Alfred, Calendar, Aula, Finance, Training, Car, Receipts, Settings }

// The frame of every page, as in design/index.html: menu rail, heading and footer.
// The content security policy allows only the app's own style sheet and script.
public static class Shell
{
    public static readonly CultureInfo Danish = CultureInfo.GetCultureInfo("da-DK");
    static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");
    // Test hosts set a fixed clock, so dates on screenshots stay the same.
    public static TimeProvider Clock = TimeProvider.System;

    static readonly (Area Area, string Name, string Path, string Icon)[] Rail =
    [
        (Area.Today, "I dag", "/", "<path d=\"M3 10L12 3 21 10V21H15V14H9V21H3Z\"/>"),
        (Area.Alfred, "Alfred", "/alfred", "<path d=\"M3 4H21V17H10L5 21V17H3ZM8 10.5H8.1M12 10.5H12.1M16 10.5H16.1\"/>"),
        (Area.Calendar, "Kalender", "/kalender", "<path d=\"M3 6H21V21H3ZM3 11H21M8 3V8M16 3V8\"/>"),
        (Area.Aula, "Aula", "/aula", "<path d=\"M6 21V11Q6 6 12 6T18 11V21ZM9 6V4Q9 3 12 3T15 4V6M9 21V15H15V21M9 11H15\"/>"),
        (Area.Finance, "Økonomi", "/konti", "<path d=\"M2 9L12 3 22 9ZM5 12V18M12 12V18M19 12V18M3 21H21\"/>"),
        (Area.Training, "Træning", "/traening", "<path d=\"M2 12H22M5 6V18M8 8V16M19 6V18M16 8V16\"/>"),
        (Area.Car, "Bil", "/bil", "<path d=\"M3 11L6 5H18L21 11V18H3ZM3 11H21M6 14H8M16 14H18M5 18V21M19 18V21\"/>"),
        (Area.Receipts, "Kvitteringer", "/kvitteringer", "<path d=\"M5 2L8 4 12 2 16 4 19 2V22L16 20 12 22 8 20 5 22ZM8 8H16M8 12H16M8 16H13\"/>"),
        (Area.Settings, "Indstillinger", "/indstillinger", "<path d=\"M3 6H8M12 6H21M3 12H14M18 12H21M3 18H6M10 18H21\"/><circle cx=\"10\" cy=\"6\" r=\"2\"/><circle cx=\"16\" cy=\"12\" r=\"2\"/><circle cx=\"8\" cy=\"18\" r=\"2\"/>")
    ];

    public static string H(string? text) => WebUtility.HtmlEncode(text ?? "—");
    public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(Clock.GetUtcNow().UtcDateTime, Zone);
    public static DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);
    // A Danish clock time as UTC. A time the spring change skips counts as the hour after.
    public static DateTime Utc(DateTime local)
    {
        var time = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(Zone.IsInvalidTime(time) ? time.AddHours(1) : time, Zone);
    }
    // A moment as Danish date and time.
    public static string Moment(DateTime utc) => Local(utc).ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture);
    // When a connection expires. level: "" for plain text, "status" for a warning ahead, "alert" once it no longer works.
    public static string Expiry(string id, string level, string when, string how) =>
        $"<div id=\"{id}\" class=\"expiry{(level.Length == 0 ? "\"" : $" notice\" role=\"{level}\"")}>"
        + $"<p><span class=\"expiry-label\">Udløb: </span>{H(when)}</p><p>{H(how)}</p></div>";
    public static string Number(decimal value) => value.ToString("N2", Danish);
    // Danish kroner read "kr." as in the mockup. Another currency keeps its code, an unknown one adds nothing.
    public static string Money(decimal value, string? currency) =>
        Number(value) + (currency == "DKK" ? " kr." : currency == null ? "" : " " + WebUtility.HtmlEncode(currency));

    // As the mockup's lists write amounts: a true minus sign, and "kr." for Danish kroner.
    public static string Amount(decimal value) => (value < 0 ? "−" : "") + Number(Math.Abs(value));
    public static string Signed(decimal value) => (value > 0 ? "+" : "") + Amount(value);
    public static string Unit(string? currency) => currency?.Trim() is null or "" or "DKK" ? "kr." : currency.Trim();
    // The year is only written when it is not this one.
    public static string Short(DateOnly date) => date.ToString(date.Year == Now.Year ? "d. MMM" : "d. MMM yyyy", Danish);
    static readonly string[] Weekdays = ["søn", "man", "tirs", "ons", "tors", "fre", "lør"];
    public static string Weekday(DateOnly date) => Weekdays[(int)date.DayOfWeek] + " " + Short(date);
    public static string Full(DateOnly date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
    // Said to a screen reader only: the page itself already shows the result.
    public static string Announce(string text) => $"<p class=sr-only role=status>{WebUtility.HtmlEncode(text)}</p>";
    public const string Viewer = "<dialog id=\"viewer\" aria-labelledby=\"viewer-name\"><div class=\"row\"><h2 id=\"viewer-name\"></h2><button type=\"button\" autofocus>Luk</button></div>"
        + "<div class=\"canvas\" tabindex=\"0\"><img alt=\"\"></div></dialog>";

    const string RefreshIcon = "<svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"M3 10A9 9 0 0 1 19 6L21 9M21 4V9H16M21 14A9 9 0 0 1 5 18L3 15M3 20V15H8\"/></svg>";
    public const string Refresh = "<form id=\"refresh\" method=\"post\" action=\"/konti/opdater\"><button id=\"sync\" data-op aria-label=\"Opdater konti fra banken\" title=\"Opdater konti fra banken\">" + RefreshIcon + "</button></form>";
    public const string NoRefresh = "<button id=\"sync\" disabled aria-label=\"Opdater konti fra banken (ingen bank tilsluttet)\" title=\"Banken er ikke tilsluttet\">" + RefreshIcon + "</button>";

    // The body is markup. The tool is the control some headings carry.
    public static string Render(Area area, string body, string tool = "", string? heading = null)
    {
        var entry = Rail.First(r => r.Area == area);
        var title = heading ?? (area == Area.Finance ? "Konti" : entry.Name);
        var links = string.Concat(Rail.Select(r =>
            $"<a href=\"{r.Path}\" aria-label=\"{r.Name}\"{(r.Area == area ? " aria-current=\"page\"" : "")}>"
            + $"<svg viewBox=\"0 0 24 24\" aria-hidden=\"true\">{r.Icon}</svg><span>{r.Name}</span></a>"));
        var date = Now.ToString("dddd · d. MMMM yyyy", Danish).ToUpper(Danish);
        // The mockup's city comes from data the app does not have, so its place stays empty.
        var city = area is Area.Aula or Area.Finance or Area.Receipts or Area.Settings ? "" : "<small id=\"city\"></small>";
        return "<!doctype html><html lang=\"da\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
            + $"<title>Alfred · {entry.Name}</title><link rel=\"stylesheet\" href=\"/app.css\"><script src=\"/app.js\" defer></script>"
            + "<aside><button id=\"menu\" aria-label=\"Vis eller skjul menu\" aria-expanded=\"false\">☰ <span>Alfred</span></button>"
            + $"<nav aria-label=\"Hovedmenu\">{links}</nav>"
            + "<button id=\"pin\" aria-label=\"Fastgør menu\" aria-pressed=\"false\"><svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"M7 3H17L15 5V11L19 15H5L9 11V5ZM12 15V22\"/></svg></button></aside>"
            // The chat fills the window and has its own heading.
            + (area == Area.Alfred ? $"<main class=\"chatting\">{body}</main></html>"
                : $"<main><div class=\"title\"><div><small>{date}</small><h1>{H(title)}</h1></div>{city}{tool}</div>{body}<footer></footer></main></html>");
    }

    public static IResult Page(Area area, string body, int status = 200, string tool = "", string? heading = null) =>
        Results.Content(Render(area, body, tool, heading), "text/html; charset=utf-8", statusCode: status);

    static string Asset(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Alfred.Web." + name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static void MapAssets(this WebApplication app)
    {
        var style = Asset("mockup.css") + Asset("app.css") + Asset("budget.css") + Asset("aula.css");
        var script = Asset("app.js") + Asset("analysis.js") + Asset("budget.js") + Asset("aula.js");
        app.MapGet("/app.css", () => Results.Content(style, "text/css; charset=utf-8"));
        app.MapGet("/app.js", () => Results.Content(script, "text/javascript; charset=utf-8"));
        // PDF.js, under its version so the browser may keep it.
        app.MapGet("/pdfjs/6.5.438/{name}", (HttpContext c, string name) =>
        {
            var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Alfred.Pdf." + name);
            if (stream == null) return Results.NotFound();
            c.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            return Results.Stream(stream, name.EndsWith("js", StringComparison.Ordinal) ? "text/javascript; charset=utf-8" : "application/octet-stream");
        });
        var chatStyle = Asset("alfred.css");
        var chatScript = Asset("alfred.js");
        app.MapGet("/alfred.css", () => Results.Content(chatStyle, "text/css; charset=utf-8"));
        app.MapGet("/alfred.js", () => Results.Content(chatScript, "text/javascript; charset=utf-8"));
    }
}
