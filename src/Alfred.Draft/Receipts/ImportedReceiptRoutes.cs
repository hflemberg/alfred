using System.Globalization;
using System.Text.RegularExpressions;

public static class ImportedReceiptRoutes
{
    public static void MapImportedReceipts(this WebApplication app, ReceiptPipeline pipeline)
    {
        var log = app.Services.GetRequiredService<ILogger<ReceiptPipeline>>();
        var routes = app.MapGroup("/kvitteringer");
        routes.AddEndpointFilter(async (context, next) =>
        {
            try { return await next(context); }
            catch (Exception e) when (!context.HttpContext.RequestAborted.IsCancellationRequested)
            {
                var access = e as DriveAccessException;
                log.LogWarning("Receipt request failed {Type} {Code}", e.GetType().Name, access?.Code);
                return Html(Shell.Render(Area.Receipts,
                    ReceiptPages.Notice(access?.Message ?? "Kvitteringerne kunne ikke hentes. Kontrollér adgangen og prøv igen.", true)), 502);
            }
        });
        static IResult Html(string page, int status = 200) => Results.Content(page, "text/html; charset=utf-8", statusCode: status);

        async Task<IResult> Tables(bool receipts, string? notice, int status, CancellationToken ct) =>
            Html(Shell.Render(Area.Receipts, ReceiptPages.Tabs(await pipeline.Receipts(ct), await pipeline.Unidentified(ct), receipts, notice)), status);

        routes.MapGet("", (CancellationToken ct) => Tables(true, null, 200, ct));
        routes.MapGet("/uidentificerede", (CancellationToken ct) => Tables(false, null, 200, ct));
        routes.MapPost("/import", async (CancellationToken ct) =>
        {
            var result = await pipeline.Import(ct);
            var text = $"Billedlisten er hentet: {result.Added} nye, {result.Replaced} erstattede.";
            return await Tables(false, ReceiptPages.Notice(text), 200, ct);
        });
        routes.MapGet("/{id:long}", async (long id, CancellationToken ct) =>
            await pipeline.Detail(id, ct) is { } detail
                ? Html(ReceiptPages.Detail(detail, pipeline.AnalysisEnabled, null)) : Results.NotFound());
        routes.MapGet("/billeder/{id:long}", async (HttpContext context, long id, string? size, string? v, CancellationToken ct) =>
        {
            if (await pipeline.Image(id, PictureSize.Side(size), ct) is not { } picture) return Results.NotFound();
            // Only the owner's own browser may keep a picture, and only under an address that changes with the file.
            if (size != null && v == picture.Version) context.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.Bytes(picture.Bytes, picture.Type);
        });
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
                    AnalyzeOutcome.TooLarge => (422, "PDF'en er større end 4 MB. Intet blev sendt."),
                    AnalyzeOutcome.QuotaReached => (429, "Månedens grænse for aflæsninger er nået."),
                    AnalyzeOutcome.Refused => (502, "Azure afviste kaldet. Den gratis kvote kan være brugt op, eller appen mangler adgang."),
                    AnalyzeOutcome.Throttled => (429, "Azure begrænser antallet af kald. Vent lidt og prøv igen."),
                    AnalyzeOutcome.Unavailable => (502, "Azure eller Drev kunne ikke nås. Intet tæller med i månedens forbrug. Prøv igen senere."),
                    AnalyzeOutcome.Skipped => (502, "Filen kunne ikke hentes eller sendes. Intet tæller med i månedens forbrug. Prøv igen senere."),
                    _ => (502, "Aflæsningen mislykkedes. Prøv igen.")
                };
            var notice = ReceiptPages.Notice(text, status != 200);
            return await pipeline.Detail(id, ct) is { } detail
                ? Html(ReceiptPages.Detail(detail, pipeline.AnalysisEnabled, notice), status)
                : await Tables(false, notice, status, ct);
        });

        static async Task<IFormCollection> Form(HttpContext context) => context.Request.HasFormContentType
            ? await context.Request.ReadFormAsync(context.RequestAborted) : FormCollection.Empty;
        static long Number(IFormCollection form, string name) =>
            long.TryParse(form[name], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) ? value : 0;

        static (int Status, string Text) Refusal(EditOutcome outcome) => outcome switch
        {
            EditOutcome.Stale => (409, "Kvitteringen er ændret siden siden blev hentet. Intet blev ændret."),
            EditOutcome.Taken => (409, "Posteringen har allerede en kvittering. Intet blev ændret."),
            EditOutcome.NotFound => (404, "Kvitteringen eller billedet findes ikke længere."),
            _ => (400, "Værdierne kunne ikke bruges. Intet blev ændret.")
        };
        async Task<IResult> Shown(long id, string text, int status, CancellationToken ct)
        {
            var notice = ReceiptPages.Notice(text, status != 200);
            return await pipeline.View(id, ct) is { } view
                ? Html(ReceiptPages.Receipt(view, notice), status) : await Tables(false, notice, status, ct);
        }
        async Task<IResult> After(long id, EditOutcome outcome, string done, CancellationToken ct)
        {
            var (status, text) = outcome == EditOutcome.Done ? (200, done) : Refusal(outcome);
            return await Shown(id, text, status, ct);
        }

        routes.MapPost("/combine", async (HttpContext context, CancellationToken ct) =>
        {
            var values = (await Form(context))["image"];
            var images = values.Select(v => long.TryParse(v, out var id) ? id : 0).ToList();
            var (outcome, receipt) = await pipeline.Combine(images, ct);
            if (outcome == EditOutcome.Done) return await Shown(receipt, "Kvitteringen er oprettet.", 200, ct);
            var (status, text) = images.Count == 0 ? (400, "Vælg mindst ét billede.") : Refusal(outcome);
            return await Tables(false, ReceiptPages.Notice(text, true), status, ct);
        });
        routes.MapGet("/r/{id:long}", async (long id, CancellationToken ct) =>
            await pipeline.View(id, ct) is { } view ? Html(ReceiptPages.Receipt(view, null)) : Results.NotFound());
        routes.MapPost("/r/{id:long}/dissolve", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var outcome = await pipeline.Dissolve(id, (int)Number(await Form(context), "revision"), ct);
            if (outcome != EditOutcome.Done) return await After(id, outcome, "", ct);
            return await Tables(false, ReceiptPages.Notice("Kvitteringen er opløst."), 200, ct);
        });
        routes.MapPost("/r/{id:long}/remove", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var form = await Form(context);
            var outcome = await pipeline.Remove(id, (int)Number(form, "revision"), Number(form, "image"), ct);
            return await After(id, outcome, "Billedet er taget ud.", ct);
        });
        routes.MapPost("/r/{id:long}/move", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var form = await Form(context);
            var outcome = await pipeline.Move(id, (int)Number(form, "revision"), Number(form, "image"), (int)Number(form, "step"), ct);
            return await After(id, outcome, "Rækkefølgen er ændret.", ct);
        });
        routes.MapPost("/r/{id:long}/link", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var form = await Form(context);
            var outcome = await pipeline.Link(id, (int)Number(form, "revision"), Number(form, "posting"), ct);
            return await After(id, outcome, "Posteringen er matchet.", ct);
        });
        routes.MapPost("/r/{id:long}/unlink", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var outcome = await pipeline.Unlink(id, (int)Number(await Form(context), "revision"), ct);
            return await After(id, outcome, "Matchet er fjernet.", ct);
        });
        routes.MapPost("/r/{id:long}/correct", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var form = await Form(context);
            string Value(string name) => form[name].ToString().Trim();
            DateOnly? date = null;
            decimal? total = null;
            var valid = true;
            if (Value("date").Length > 0)
            {
                if (DateOnly.TryParseExact(Value("date"), "dd-MM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) date = day;
                else valid = false;
            }
            if (Value("total").Length > 0)
            {
                // Comma or point before the decimals; no thousand separators to misread.
                if (Regex.IsMatch(Value("total"), @"\A-?\d{1,12}([.,]\d{1,2})?\z"))
                    total = decimal.Parse(Value("total").Replace(',', '.'), CultureInfo.InvariantCulture);
                else valid = false;
            }
            var outcome = valid
                ? await pipeline.Correct(id, (int)Number(form, "revision"), Value("merchant"), date, total, Value("currency"), ct)
                : EditOutcome.Invalid;
            return await After(id, outcome, "Rettelserne er gemt.", ct);
        });
    }
}
