using System.Text.Json;
using Microsoft.EntityFrameworkCore;

// The Budget and Budget status tabs of Økonomi. The page holds no figures itself: its script asks for them.
public static class BudgetRoutes
{
    const string Home = "/konti/budget";

    public const string Panels = "<div id=\"budget\" role=\"tabpanel\" aria-labelledby=\"econ-budget\" hidden></div>"
        + "<div id=\"budget-status\" role=\"tabpanel\" aria-labelledby=\"econ-status\" hidden></div>";

    // The card under Indstillinger.
    public const string Settings = "<div id=\"budget-settings\"><h2>Budget</h2><label for=\"budget-account\">Budgetkonto</label>"
        + "<select id=\"budget-account\" disabled></select><small role=\"status\">Budgettets udgifter findes på denne konto.</small></div>";

    sealed record Choice(long Account);
    sealed record LockChoice(int Year, int Month, bool Locked);
    const int Largest = 2_000_000;

    static async Task<T?> Read<T>(HttpContext context) where T : class
    {
        try { return await context.Request.ReadFromJsonAsync<T>(context.RequestAborted); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    static IResult Answer(BudgetResult result) => result.Error == null
        ? Results.Json(new { revision = result.Revision })
        : Results.Json(new { error = result.Error }, statusCode: result.Status);

    public static void MapBudget(this WebApplication app)
    {
        var store = new BudgetStore(app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>());
        app.MapGet(Home + "/data", async (CancellationToken ct) => Results.Json(await store.View(ct)));
        app.MapPost(Home + "/years/{year:int}", async Task<IResult> (int year, HttpContext c) =>
            await Read<YearInput>(c) is { } input ? Answer(await store.Save(year, input, c.RequestAborted)) : Results.BadRequest());
        app.MapPost(Home + "/years/{year:int}/delete", async (int year, CancellationToken ct) => Answer(await store.Remove(year, ct)));
        app.MapPost(Home + "/links", async Task<IResult> (HttpContext c) =>
            await Read<LinkInput>(c) is { } input ? Answer(await store.Link(input, c.RequestAborted)) : Results.BadRequest());
        app.MapPost(Home + "/links/{posting:long}/delete", async (long posting, CancellationToken ct) => Answer(await store.Unlink(posting, ct)));
        app.MapPost(Home + "/suppressed/{posting:long}", async (long posting, CancellationToken ct) => Answer(await store.Suppress(posting, true, ct)));
        app.MapPost(Home + "/suppressed/{posting:long}/delete", async (long posting, CancellationToken ct) => Answer(await store.Suppress(posting, false, ct)));
        app.MapPost(Home + "/locks", async Task<IResult> (HttpContext c) =>
            await Read<LockChoice>(c) is { } input ? Answer(await store.Lock(input.Year, input.Month, input.Locked, c.RequestAborted)) : Results.BadRequest());
        // The year as the page shows it, unsaved changes too. Opening is what is carried into its first month.
        app.MapPost(Home + "/years/{year:int}/export", async Task<IResult> (int year, HttpContext c) =>
            await Read<YearInput>(c) is { } input && BudgetStore.IsWhole(year, input)
                ? Results.File(BudgetWorkbook.Write(year, input), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"budget-{year}.xlsx")
                : Results.BadRequest());
        // A workbook is only read; the page holds the result until Gem. Neither the file nor its text is logged.
        app.MapPost(Home + "/import", async Task<IResult> (HttpContext c) =>
        {
            var file = new MemoryStream();
            var buffer = new byte[81920];
            for (int read; (read = await c.Request.Body.ReadAsync(buffer, c.RequestAborted)) > 0;)
            {
                if (file.Length + read > Largest) return Results.Json(new { error = "Filen er for stor." }, statusCode: 413);
                file.Write(buffer, 0, read);
            }
            file.Position = 0;
            return BudgetWorkbook.Read(file) is { } year ? Results.Json(year)
                : Results.Json(new { error = "Filen har ikke samme opbygning som budgetarket. Intet er ændret." }, statusCode: 400);
        });
        app.MapPost(Home + "/account", async Task<IResult> (HttpContext c) =>
            await Read<Choice>(c) is { } input ? Answer(await store.Choose(input.Account, c.RequestAborted)) : Results.BadRequest());
    }
}
