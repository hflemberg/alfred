using Microsoft.EntityFrameworkCore;

// The Analyse tab beside the account list, and the requests its script makes.
public static class AnalysisRoutes
{
    const string Home = "/konti/analyse";

    public const string Tabs = "<div id=\"econ-tabs\" role=\"tablist\" aria-label=\"Økonomi\">"
        + "<button type=\"button\" role=\"tab\" id=\"econ-accounts\" aria-controls=\"bank\" aria-selected=\"true\">Konti</button>"
        + "<button type=\"button\" role=\"tab\" id=\"econ-analysis\" aria-controls=\"analysis\" aria-selected=\"false\" tabindex=\"-1\">Analyse</button>"
        + "<button type=\"button\" role=\"tab\" id=\"econ-budget\" aria-controls=\"budget\" aria-selected=\"false\" tabindex=\"-1\">Budget</button>"
        + "<button type=\"button\" role=\"tab\" id=\"econ-status\" aria-controls=\"budget-status\" aria-selected=\"false\" tabindex=\"-1\">Budget status</button></div>";

    public const string Panel = "<div id=\"analysis\" role=\"tabpanel\" aria-labelledby=\"econ-analysis\" hidden>"
        + "<div class=\"periods\" role=\"group\" aria-label=\"Periode\"></div>"
        + "<div class=\"custom\" hidden><label>Fra og med<input type=\"text\" id=\"analysis-from\" placeholder=\"dd-mm-åååå\" maxlength=\"10\"></label>"
        + "<label>Til og med<input type=\"text\" id=\"analysis-to\" placeholder=\"dd-mm-åååå\" maxlength=\"10\"></label></div>"
        + "<p role=\"alert\"></p><div id=\"analysis-result\" aria-busy=\"false\"></div>"
        + "<small class=\"note\">Overførsler mellem egne konti, opsparing og indkomst tæller ikke med. Refusioner trækkes fra i deres kategori.</small>"
        + "<details class=\"rules\"><summary>Dine regler</summary><div class=\"box\"></div></details>"
        + "<dialog id=\"analysis-dialog\" aria-labelledby=\"analysis-dialog-title\"></dialog></div>";

    public static void MapAnalysis(this WebApplication app)
    {
        IDbContextFactory<AlfredDb> Factory() => app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>();
        // The return type is stated, or the result would be taken for a plain request delegate and dropped.
        app.MapGet(Home + "/data", async Task<IResult> (HttpContext c) =>
            Results.Json(await Analysis.View(Factory(), app.Services.GetService<ReceiptPipeline>(), c.RequestAborted)));
        app.MapPost(Home + "/category", async Task<IResult> (HttpContext c) =>
        {
            var form = c.Request.HasFormContentType ? await c.Request.ReadFormAsync(c.RequestAborted) : FormCollection.Empty;
            // An empty value means none; anything else must be a number.
            bool Number(string key, out long? value)
            {
                var text = form[key].ToString();
                value = long.TryParse(text, out var number) ? number : null;
                return text.Length == 0 || value != null;
            }
            if (!Number("posting", out var posting) || posting == null || !Number("line", out var line) || !Number("category", out var category))
                return Results.BadRequest();
            var change = new CategoryChange(posting.Value, line, category, form["rule"] == "1");
            return await Analysis.Change(Factory(), app.Services.GetService<ReceiptPipeline>(), change, c.RequestAborted)
                ? Results.Ok() : Results.BadRequest();
        });
        app.MapPost(Home + "/rules/{id:long}/remove", async (long id, CancellationToken ct) =>
            await Analysis.RemoveRule(Factory(), id, ct) ? Results.Ok() : Results.NotFound());
    }
}
