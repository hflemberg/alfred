using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

// The Træning page of design/index.html. The page holds no data itself: the script asks for it, and every change
// answers with the whole state again, which for one person's training is small.
public static class TrainingRoutes
{
    const string Page = """
        <link rel="stylesheet" href="/training.css">
        <div id="training">
         <div id="tr-tabs" role="tablist" aria-label="Træning"></div>
         <div id="tr-panel" role="tabpanel"></div>
         <p class="busy-note" id="tr-status" role="status"></p>
         <dialog id="tr-dialog" aria-labelledby="tr-dialog-title"></dialog>
        </div>
        <script src="/training.js" defer></script>
        """;

    static async Task<T?> Read<T>(HttpContext context) where T : class
    {
        try { return await context.Request.ReadFromJsonAsync<T>(context.RequestAborted); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    public static void MapTraining(this WebApplication app)
    {
        var store = new TrainingStore(app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>());

        async Task<IResult> Answer(TrainingResult result, CancellationToken ct) => result.Error == null
            ? Results.Json(new { id = result.Id, state = await store.State(ct) })
            : Results.Json(new { error = result.Error }, statusCode: result.Status);
        async Task<IResult> Change<T>(HttpContext c, Func<T, CancellationToken, Task<TrainingResult>> change) where T : class =>
            await Read<T>(c) is { } input ? await Answer(await change(input, c.RequestAborted), c.RequestAborted) : Results.BadRequest();

        app.MapGet("/traening", () => Shell.Page(Area.Training, Page));
        app.MapGet("/traening/data", async (CancellationToken ct) => Results.Json(await store.State(ct)));
        app.MapPost("/traening/skabeloner", (HttpContext c, CancellationToken _) => Change<TemplateInput>(c, store.SaveTemplate));
        app.MapPost("/traening/skabeloner/{id:long}/slet", async (long id, CancellationToken ct) => await Answer(await store.RemoveTemplate(id, ct), ct));
        app.MapPost("/traening/pas", (HttpContext c, CancellationToken _) => Change<SessionInput>(c, store.AddSession));
        app.MapPost("/traening/pas/{id:long}/slet", async (long id, CancellationToken ct) => await Answer(await store.RemoveSession(id, ct), ct));
        app.MapPost("/traening/pas/{id:long}/oevelser/{exercise:long}", (long id, long exercise, HttpContext c) =>
            Change<EntryInput>(c, (input, ct) => store.Record(id, exercise, input, ct)));
        app.MapPost("/traening/pas/{id:long}/oevelser/{exercise:long}/maal", (long id, long exercise, HttpContext c) =>
            Change<TargetInput>(c, (input, ct) => store.SetTarget(id, exercise, input, ct)));
        app.MapPost("/traening/oevelser", (HttpContext c, CancellationToken _) => Change<ExerciseInput>(c, store.SaveExercise));
        app.MapPost("/traening/oevelser/{id:long}/slet", async (long id, CancellationToken ct) => await Answer(await store.RemoveExercise(id, ct), ct));
        File(app, "/training.js", "training.js", "text/javascript");
        File(app, "/training.css", "training.css", "text/css");
    }

    static void File(WebApplication app, string path, string name, string type)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Alfred.Web." + name)!;
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd();
        app.MapGet(path, () => Results.Content(text, type + "; charset=utf-8"));
    }
}
