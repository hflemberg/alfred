using Microsoft.Extensions.Primitives;
using Alfred.Calendar;

// The mockup's sections without a feature behind them yet, the settings page and the addresses that moved.
public static class Sections
{
    // Each panel comes from the feature that owns it. Without the feature the mockup's control simply has no data.
    public static void MapSections(this WebApplication app, Func<CancellationToken, Task<string>>? notice = null,
        Func<CancellationToken, Task<string>>? drive = null, Func<HttpContext, Task<string>>? bank = null)
    {
        app.MapAssets();
        app.MapAnalysis();
        app.MapBudget();
        app.MapAssistant();
        app.MapGet("/", async (CancellationToken ct) =>
            Shell.Page(Area.Today, (notice == null ? "" : await notice(ct)) + Cards(), heading: "Godmorgen, Hildur"));
        app.MapCalendar();
        app.MapAula();
        app.MapTraining();
        app.MapCar();
        app.MapGet("/indstillinger", async (HttpContext context) =>
        {
            var receipts = drive == null ? Folder([], null, "", "") : await drive(context.RequestAborted);
            return Shell.Page(Area.Settings, SettingsPage.Render(await SettingsPage.Saved(context), receipts
                + await CalendarRoutes.Settings(context) + (bank == null ? "" : await bank(context)) + await AulaRoutes.Settings(context)
                + "<div id=\"general-settings\">" + BudgetRoutes.Settings + SettingsPage.MenuOrder + "</div>"));
        });
        app.MapPost("/indstillinger/menu", SettingsPage.Save);
        MapMoved(app);
    }

    // The receipt folder: a choice among the folders the service account can see, saved as soon as it is made.
    public static string Folder(IReadOnlyList<DriveFolder> folders, string? current, string name, string functions)
    {
        var options = string.Concat(folders.Select(f =>
            $"<option value=\"{Shell.H(f.Id)}\"{(f.Id == current ? " selected" : "")}>{Shell.H(f.Name)}</option>"));
        if (folders.Count == 0) options = $"<option>{(name.Length == 0 ? "" : Shell.H(name))}</option>";
        // A chosen folder that is no longer shared is still the one in use.
        else if (folders.All(f => f.Id != current)) options = $"<option value=\"\" selected>Mappen kan ikke findes</option>" + options;
        var lost = folders.Count > 0 && folders.All(f => f.Id != current);
        return "<div id=\"settings\"><h2>Google Drev</h2>" + Shell.Expiry("google-drev-expiry", lost ? "alert" : "", "Ingen udløbsdato",
                lost ? "Alfred kan ikke åbne mappen. Del mappen med Alfreds tjenestekonto igen i Google Drev."
                    : "Alfred læser mappen med en tjenestekonto. Der er intet Google-login, der skal fornyes.")
            + "<label for=\"folder\">Mappe med kvitteringer</label>"
            + $"<select id=\"folder\"{(folders.Count == 0 ? " disabled" : "")}>{options}</select>"
            + "<p>Nye billeder hentes fra den valgte mappe. Billeder, der allerede er hentet, bliver stående under Kvitteringer.</p>"
            + "<small id=\"folder-status\" role=\"status\">Valget gemmes automatisk.</small>"
            + $"<a class=\"button\" href=\"/kvitteringer\">Vis kvitteringer →</a><div id=\"reading-functions\">{functions}</div></div>";
    }

    // The mockup's four cards of I dag, without data.
    static string Cards()
    {
        var now = Shell.Now;
        var month = now.ToString("MMMM", Shell.Danish);
        var short_ = now.ToString("MMM", Shell.Danish).TrimEnd('.');
        string Card(string title, string section, string path, string content, string summary) =>
            $"<article><div class=\"row\"><h2>{title}</h2><a class=\"button\" href=\"{path}\">{section} ↗</a></div>" + content
            + $"<details><summary aria-disabled=\"true\" tabindex=\"-1\">{summary}</summary></details></article>";

        const string appointment = "<div class=\"item\"><small></small><p><br><small></small></p></div>";
        return "<section>"
            + Card("Dagens aftaler", "Kalender", "/kalender", appointment + appointment + appointment, "I morgen")
            + Card("Forbrug i " + month, "Økonomi", "/konti",
                "<strong>— <em>af — kr.</em></strong><small>— kr. tilbage i denne måned</small>"
                + "<svg viewBox=\"0 0 300 86\" preserveAspectRatio=\"none\" role=\"img\" aria-label=\"Ingen data\"></svg>"
                + $"<div class=\"row\"><small>1. {short_}.</small><small>–– Budget pr. dag</small><small>{now.Day}. {short_}.</small></div>",
                "Forbrug efter kategori")
            + Card("Bænkpres", "Træning", "/traening",
                "<strong>— kg <em>— sæt × — gentagelser</em></strong><small>+— kg på — træningspas</small>"
                + "<div class=\"bars\" role=\"img\" aria-label=\"Ingen data\"></div><div class=\"row\"><small>—</small><small>—</small></div>",
                "Seneste træning")
            + Card("Seneste køretur", "Bil", "/bil",
                "<strong>— km <em>— min</em></strong><small>—</small>"
                + "<svg viewBox=\"0 0 300 86\" preserveAspectRatio=\"none\" role=\"img\" aria-label=\"Ingen data\"><defs><pattern id=\"grid\" width=\"38\" height=\"28\" patternUnits=\"userSpaceOnUse\" patternTransform=\"rotate(-20)\"><rect width=\"38\" height=\"28\" fill=\"#eef0e9\" stroke=\"white\" stroke-width=\"3\"/></pattern></defs><rect width=\"300\" height=\"86\" rx=\"5\" fill=\"url(#grid)\"/></svg>"
                + "<div class=\"row\"><small>—</small><small>—</small></div>",
                "Denne uge")
            + "</section>";
    }

    // Addresses of the earlier separate pages. The bank callback under /live stays where the provider knows it.
    static void MapMoved(WebApplication app)
    {
        static IResult To(string path, HttpRequest request) => Results.Redirect(path + request.QueryString);
        app.MapGet("/index.html", (HttpRequest request) => To("/", request));
        app.MapGet("/live", (HttpRequest request) => To("/", request));
        app.MapGet("/live/bank", (HttpRequest request) => To("/konti", request));
        app.MapGet("/live/bank/accounts/{id:long}", (long id, HttpRequest request) => To($"/konti/{id}", request));
        app.MapGet("/live/receipts", (HttpRequest request) => To("/kvitteringer", request));
        app.MapGet("/live/receipts/unidentified", (HttpRequest request) => To("/kvitteringer/uidentificerede", request));
        app.MapGet("/live/receipts/drive", (HttpRequest request) => To("/kvitteringer/drev", request));
        app.MapGet("/live/receipts/{id:long}", (long id, HttpRequest request) => To($"/kvitteringer/{id}", request));
        app.MapGet("/live/receipts/r/{id:long}", (long id, HttpRequest request) => To($"/kvitteringer/r/{id}", request));
        app.MapGet("/live/receipts/images/{id:long}", (long id, HttpRequest request) => To($"/kvitteringer/billeder/{id}", request));
    }
}
