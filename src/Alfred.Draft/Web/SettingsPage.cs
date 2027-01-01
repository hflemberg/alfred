using System.Text.Json;
using Microsoft.EntityFrameworkCore;

// Indstillinger as in the mockup: a menu of its own with one panel at a time. The script arranges the menu and shows the panel.
public static class SettingsPage
{
    static readonly string[] Sections = ["general", "integrations"];
    static readonly string[] Items = ["generelt", "aula", "bank", "google-drev", "google-kalender"];

    public sealed record Order(string? Mode, List<string>? Sections, Dictionary<string, List<string>>? Items);

    static string Link(string item, string name, string icon) =>
        $"<a href=\"#indstillinger-{item}\"><svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"{(item == "generelt" ? " data-icon=\"gear\"" : "")}>{icon}</svg>{name}</a>";

    static string Group(string id, string name, string links) =>
        $"<div role=\"group\" data-section=\"{id}\" aria-labelledby=\"settings-{id}\"><h2 id=\"settings-{id}\">{name}</h2>{links}</div>";

    public static string Render(string saved, string panels) =>
        "<div id=\"settings-page\"><div id=\"settings-layout\"><nav id=\"settings-menu\" aria-label=\"Indstillinger\" data-saved=\"" + Shell.H(saved) + "\">"
        + Group("general", "Generelt", Link("generelt", "Generelt", "<path d=\"M10 3H14L14.6 5.6 16.5 6.7 19 6 21 9.4 19.1 11V13L21 14.6 19 18 16.5 17.3 14.6 18.4 14 21H10L9.4 18.4 7.5 17.3 5 18 3 14.6 4.9 13V11L3 9.4 5 6 7.5 6.7 9.4 5.6Z\"/><circle cx=\"12\" cy=\"12\" r=\"3\"/>"))
        + Group("integrations", "Integrationer",
            Link("aula", "Aula", "<path d=\"M6 21V11Q6 6 12 6T18 11V21ZM9 6V4Q9 3 12 3T15 4V6M9 21V15H15V21M9 11H15\"/>")
            + Link("bank", "Bank", "<path d=\"M2 9L12 3 22 9ZM5 12V18M12 12V18M19 12V18M3 21H21\"/>")
            + Link("google-drev", "Google Drev", "<path d=\"M3 5H9L11 8H21V19H3Z\"/>")
            + Link("google-kalender", "Google Kalender", "<path d=\"M3 6H21V21H3ZM3 11H21M8 3V8M16 3V8\"/>"))
        + "</nav><div id=\"settings-content\">" + panels + "</div></div></div>";

    public const string MenuOrder = "<div id=\"menu-order\"><h2>Menuen i Indstillinger</h2><fieldset><legend>Rækkefølge</legend>"
        + "<label><input type=\"radio\" name=\"menu-order\" value=\"alphabetical\">Alfabetisk, med Generelt øverst</label>"
        + "<label><input type=\"radio\" name=\"menu-order\" value=\"custom\">Egen rækkefølge</label></fieldset>"
        + "<div id=\"menu-arrange\" hidden></div><span id=\"menu-moved\" class=\"sr-only\" role=\"status\"></span></div>";

    public static async Task<string> Saved(HttpContext context)
    {
        var factory = context.RequestServices.GetService<IDbContextFactory<AlfredDb>>();
        if (factory == null) return "";
        await using var db = await factory.CreateDbContextAsync(context.RequestAborted);
        return await db.SettingsMenus.Select(x => x.Order).SingleOrDefaultAsync(context.RequestAborted) ?? "";
    }

    // Only the menu's own names are kept.
    public static async Task<IResult> Save(Order order, IDbContextFactory<AlfredDb> factory, CancellationToken ct)
    {
        static bool Known(List<string>? list, string[] all) => list != null && list.Count <= all.Length
            && list.Distinct().Count() == list.Count && list.All(all.Contains);
        if (order.Mode is not ("alphabetical" or "custom") || !Known(order.Sections, Sections) || order.Items == null
            || order.Items.Count > Sections.Length || order.Items.Any(x => !Sections.Contains(x.Key) || !Known(x.Value, Items)))
            return Results.BadRequest();
        var json = JsonSerializer.Serialize(order, JsonSerializerOptions.Web);
        await using var db = await factory.CreateDbContextAsync(ct);
        var row = await db.SettingsMenus.SingleOrDefaultAsync(ct);
        if (row == null) db.SettingsMenus.Add(row = new SettingsMenu { Id = 1 });
        row.Order = json;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
