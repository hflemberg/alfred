using System.Globalization;
using System.Text.Json;
using Alfred.Calendar;
using Microsoft.EntityFrameworkCore;

// The Alfred page, as in design/index.html, and the requests its script makes.
public static class AssistantRoutes
{
    sealed record Question(long? Chat, string? Text);

    static string Icon(string path) => "<svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"" + path + "\"/></svg>";

    static string Page(bool configured) =>
        "<link rel=\"stylesheet\" href=\"/alfred.css\"><script src=\"/alfred.js\" defer></script>"
        + $"<div id=\"alfred\" data-configured=\"{(configured ? "true" : "false")}\">"
        + "<nav id=\"chat-list\" aria-label=\"Tidligere chats\" hidden><h2>Tidligere chats</h2><div></div></nav>"
        + "<div id=\"chat-main\"><div id=\"chat-top\">"
        + "<button type=\"button\" id=\"chat-toggle\" aria-label=\"Tidligere chats\" aria-controls=\"chat-list\" aria-expanded=\"false\">" + Icon("M4 5H20V19H4ZM10 5V19") + "</button>"
        + "<h1>Alfred</h1>"
        + "<button type=\"button\" id=\"chat-new\" aria-label=\"Ny chat\">" + Icon("M12 5V19M5 12H19") + "<span>Ny chat</span></button></div>"
        + "<div id=\"chat-log\" role=\"log\" aria-label=\"Samtale\" aria-live=\"off\" data-busy=\"false\" tabindex=\"0\"></div>"
        + "<form id=\"chat-form\"><div class=\"composer\">"
        + "<textarea id=\"chat-input\" rows=\"1\" maxlength=\"" + AssistantService.MaxQuestion + "\" aria-label=\"Besked til Alfred\" placeholder=\"Spørg Alfred\"></textarea>"
        + "<button type=\"submit\" id=\"chat-send\" aria-label=\"Send\" disabled>" + Icon("M12 19V5M6 11L12 5 18 11") + "</button></div>"
        + "<small id=\"chat-note\" role=\"alert\"></small></form>"
        + "<p class=\"sr-only\" id=\"chat-said\" role=\"status\"></p></div>"
        + "<dialog id=\"chat-delete\" aria-labelledby=\"chat-delete-title\"><h2 id=\"chat-delete-title\">Vil du slette chatten?</h2><p></p>"
        + "<div class=\"row\"><button type=\"button\" autofocus>Annuller</button><button type=\"button\">Slet</button></div></dialog></div>";

    static string Day(DateTime utc) => Shell.Local(utc).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static void MapAssistant(this WebApplication app)
    {
        var factory = app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>();
        // Test hosts give their own model. Without settings there is none, and the page says so.
        var model = app.Services.GetService<IAssistantModel>() ?? new NoModel();
        var tools = new AssistantTools(factory, app.Services.GetService<ReceiptPipeline>(), app.Services.GetService<CalendarConnection>());
        var service = new AssistantService(factory, model, tools, app.Services.GetRequiredService<ILogger<AssistantService>>());

        app.MapGet("/alfred", () => Shell.Page(Area.Alfred, Page(service.Configured)));
        app.MapGet("/alfred/chats", async (CancellationToken ct) =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            var chats = await db.ChatThreads.OrderByDescending(c => c.UpdatedUtc).ThenByDescending(c => c.ChatId).Take(200)
                .Select(c => new { c.ChatId, c.Title, c.UpdatedUtc }).ToListAsync(ct);
            return Results.Json(new
            {
                today = Day(Shell.Clock.GetUtcNow().UtcDateTime),
                chats = chats.Select(c => new { id = c.ChatId, c.Title, day = Day(c.UpdatedUtc), busy = service.Busy(c.ChatId) })
            });
        });
        app.MapGet("/alfred/chats/{id:long}", async Task<IResult> (long id, CancellationToken ct) =>
        {
            // Read before the messages, so an answer finishing now is not missed.
            var busy = service.Busy(id);
            await using var db = await factory.CreateDbContextAsync(ct);
            if (!await db.ChatThreads.AnyAsync(c => c.ChatId == id, ct)) return Results.NotFound();
            var messages = await db.ChatMessages.AsNoTracking().Where(m => m.ChatId == id).OrderBy(m => m.MessageId)
                .Select(m => new { from = m.Role == ChatMessage.User ? "user" : "alfred", m.Text }).ToListAsync(ct);
            return Results.Json(new { id, busy, messages });
        });
        app.MapPost("/alfred/chats/{id:long}/delete", async (long id, CancellationToken ct) =>
            await service.Delete(id, ct) ? Results.Ok() : Results.NotFound());

        app.MapPost("/alfred/send", async (HttpContext context) =>
        {
            var ct = context.RequestAborted;
            Question? input = null;
            try { input = await context.Request.ReadFromJsonAsync<Question>(ct); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or BadHttpRequestException) { }
            var text = input?.Text?.Trim() ?? "";
            async Task Refuse(int status, string error)
            {
                context.Response.StatusCode = status;
                await context.Response.WriteAsJsonAsync(new { error }, ct);
            }
            if (!service.Configured) { await Refuse(503, "Alfred er ikke sat op endnu."); return; }
            if (input == null || text.Length is 0 or > AssistantService.MaxQuestion) { await Refuse(400, "Beskeden er tom eller for lang."); return; }
            // One answer at a time in a chat.
            if (input.Chat is { } asked && !service.Claim(asked)) { await Refuse(409, "Alfred svarer stadig."); return; }
            var claimed = input.Chat;
            try
            {
                var chat = await service.Ask(input.Chat, text, ct);
                if (chat == null) { await Refuse(404, "Chatten findes ikke længere."); return; }
                if (claimed == null) service.Claim((claimed = chat.ChatId).Value);

                context.Response.ContentType = "application/x-ndjson; charset=utf-8";
                // The answer is finished and saved even when the owner leaves the page meanwhile.
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(app.Lifetime.ApplicationStopping);
                limit.CancelAfter(TimeSpan.FromMinutes(3));
                var listening = true;
                async Task Write(object line)
                {
                    if (!listening || ct.IsCancellationRequested) return;
                    try
                    {
                        await context.Response.WriteAsync(JsonSerializer.Serialize(line, JsonSerializerOptions.Web) + "\n", ct);
                        await context.Response.Body.FlushAsync(ct);
                    }
                    catch (Exception e) when (e is IOException or OperationCanceledException) { listening = false; }
                }
                await Write(new { chat = chat.ChatId });
                try
                {
                    await service.Answer(chat.ChatId, delta => Write(new { delta }), limit.Token);
                    await service.Summarise(chat.ChatId, limit.Token);
                    // Free before the page hears it, so the next question is not refused.
                    service.Release(chat.ChatId);
                    claimed = null;
                    await Write(new { done = true });
                }
                catch (Exception e) when (e is ModelException or OperationCanceledException)
                {
                    var status = (int?)(e as ModelException)?.Status;
                    app.Services.GetRequiredService<ILogger<AssistantService>>().LogWarning("Assistant answer failed with status {Status}", status);
                    await Write(new { error = status == 429 ? "Alfred har for travlt lige nu. Prøv igen om lidt." : "Alfred kunne ikke svare. Prøv igen." });
                }
            }
            finally { if (claimed is { } id) service.Release(id); }
        });
    }
}
