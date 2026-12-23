public static class ImportedReceiptRoutes
{
    public static void MapImportedReceipts(this WebApplication app, ReceiptPipeline pipeline)
    {
        var log = app.Services.GetRequiredService<ILogger<ReceiptPipeline>>();
        var routes = app.MapGroup("/live/receipts");
        routes.AddEndpointFilter(async (context, next) =>
        {
            try { return await next(context); }
            catch (Exception e) when (!context.HttpContext.RequestAborted.IsCancellationRequested)
            {
                log.LogWarning("Receipt request failed {Type}", e.GetType().Name);
                return Html(ReceiptPages.List([], ReceiptPages.Notice("Kvitteringerne kunne ikke hentes. Kontrollér adgangen og prøv igen.", true)), 502);
            }
        });
        static IResult Html(string page, int status = 200) => Results.Content(page, "text/html; charset=utf-8", statusCode: status);

        routes.MapGet("", async (CancellationToken ct) => Html(ReceiptPages.List(await pipeline.Rows(ct), null)));
        routes.MapPost("/import", async (CancellationToken ct) =>
        {
            var result = await pipeline.Import(ct);
            var text = $"Billedlisten er hentet: {result.Added} nye, {result.Replaced} erstattede.";
            return Html(ReceiptPages.List(await pipeline.Rows(ct), ReceiptPages.Notice(text)));
        });
        routes.MapGet("/{id:long}", async (long id, CancellationToken ct) =>
            await pipeline.Detail(id, ct) is { } detail
                ? Html(ReceiptPages.Detail(detail, pipeline.AnalysisEnabled, null)) : Results.NotFound());
        routes.MapGet("/images/{id:long}", async (long id, CancellationToken ct) => await pipeline.Image(id, ct) ?? Results.NotFound());
        routes.MapPost("/{id:long}/analyze", async (HttpContext context, long id) =>
        {
            var confirmed = context.Request.HasFormContentType
                && (await context.Request.ReadFormAsync(context.RequestAborted))["confirm"] == "yes";
            // Finish and store a paid-for reading even if the browser disconnects.
            var ct = app.Lifetime.ApplicationStopping;
            var (status, text) = !confirmed ? (400, "Bekræft, at billedet må sendes.")
                : await pipeline.Analyze(id, ct) switch
                {
                    AnalyzeOutcome.Done => (200, "Billedet er aflæst."),
                    AnalyzeOutcome.Disabled => (409, "Aflæsning er slået fra. Intet blev sendt."),
                    AnalyzeOutcome.NotFound => (404, "Billedet findes ikke."),
                    AnalyzeOutcome.NotEligible => (409, "Billedet er allerede behandlet eller erstattet. Intet blev sendt."),
                    AnalyzeOutcome.Changed => (409, "Billedet er ændret eller fjernet på Drev. Hent billedlisten igen. Intet blev sendt."),
                    AnalyzeOutcome.Unsupported => (422, "Filtypen kan ikke aflæses. Intet blev sendt."),
                    AnalyzeOutcome.TooLarge => (422, "Billedet er større end 4 MB. Intet blev sendt."),
                    AnalyzeOutcome.QuotaReached => (429, "Månedens grænse for aflæsninger er nået."),
                    AnalyzeOutcome.Refused => (502, "Azure afviste kaldet. Den gratis kvote kan være brugt op, eller appen mangler adgang."),
                    AnalyzeOutcome.Throttled => (429, "Azure begrænser antallet af kald. Vent lidt og prøv igen."),
                    _ => (502, "Aflæsningen mislykkedes. Prøv igen.")
                };
            var notice = ReceiptPages.Notice(text, status != 200);
            return await pipeline.Detail(id, ct) is { } detail
                ? Html(ReceiptPages.Detail(detail, pipeline.AnalysisEnabled, notice), status)
                : Html(ReceiptPages.List(await pipeline.Rows(ct), notice), status);
        });
    }
}
