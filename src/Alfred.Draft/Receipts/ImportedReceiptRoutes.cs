using System.Globalization;
using Microsoft.EntityFrameworkCore;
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
                var path = context.HttpContext.Request.Path.Value;
                return Html(ReceiptPages.Frame(ReceiptPages.Unavailable(
                    path != "/kvitteringer/uidentificerede",
                    access?.Message ?? "Kvitteringerne kunne ikke hentes. Kontrollér adgangen og prøv igen."),
                    path == "/kvitteringer/uidentificerede"), 502);
            }
        });
        static IResult Html(string page, int status = 200) => Results.Content(page, "text/html; charset=utf-8", statusCode: status);

        async Task<IResult> Tables(bool receipts, string? notice, int status, CancellationToken ct) =>
            Html(ReceiptPages.Frame(ReceiptPages.Tabs(await pipeline.Receipts(ct), await pipeline.Pictures(ct), receipts, notice), !receipts), status);

        routes.MapGet("", (CancellationToken ct) => Tables(true, null, 200, ct));
        // "Opdater" under the list, after its popup: the store's new name on the receipts shown. Answers with the list.
        routes.MapPost("/omdoeb", async (HttpContext context, CancellationToken ct) =>
        {
            var form = await Form(context);
            var (from, to) = (form["from"].ToString(), form["to"].ToString().ReplaceLineEndings(" ").Trim());
            if (from.Length == 0 || to.Length == 0 || to.Length > 400)
                return Results.Text("Skriv et butiksnavn på højst 400 tegn.", "text/plain; charset=utf-8", statusCode: 400);
            await pipeline.Rename(form["id"].Select(v => long.TryParse(v, out var id) ? id : 0).ToList(), from, to, ct);
            return await Tables(true, null, 200, ct);
        });
        routes.MapGet("/uidentificerede", (string? done, CancellationToken ct) =>
            Tables(false, done == "dissolved" ? Shell.Announce("Kvitteringen er opløst.") : null, 200, ct));
        routes.MapPost("/import", async (CancellationToken ct) =>
        {
            var result = await pipeline.Import(ct);
            var text = $"Billedlisten er hentet: {result.Added} nye, {result.Replaced} erstattede.";
            return await Tables(false, ReceiptPages.Notice(text), 200, ct);
        });
        // The owner's choice of folder. Only one from the list in the settings is taken.
        routes.MapPost("/folder", async (HttpContext context, CancellationToken ct) =>
            await pipeline.ChooseFolder((await Form(context))["folder"].ToString(), ct) ? Results.Ok()
                : Results.Text("Mappen kan ikke vælges.", "text/plain; charset=utf-8", statusCode: 400));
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
        // The page of one receipt, with the pictures that can be added to it.
        async Task<IResult?> ReceiptPage(long id, string? notice, int status, CancellationToken ct) =>
            await pipeline.View(id, ct) is { } view
                ? Html(ReceiptPages.Receipt(view, await pipeline.Unidentified(ct), notice), status) : null;
        async Task<IResult> Shown(long id, string text, int status, CancellationToken ct)
        {
            var notice = status == 200 ? Shell.Announce(text) : ReceiptPages.Notice(text, true);
            return await ReceiptPage(id, notice, status, ct) ?? await Tables(false, notice, status, ct);
        }
        async Task<IResult> After(long id, EditOutcome outcome, string done, CancellationToken ct)
        {
            var (status, text) = outcome == EditOutcome.Done ? (200, done) : Refusal(outcome);
            return await Shown(id, text, status, ct);
        }

        // The page of pictures that are not approved yet. Once approved, the address leads to the receipt.
        async Task<IResult> Draft(long image, string? notice, int status, CancellationToken ct)
        {
            if (await pipeline.Draft(image, ct) is { } view)
                return Html(ReceiptPages.Receipt(view, (await pipeline.Unidentified(ct))
                    .Where(r => view.Files.All(f => f.Id != r.Id)).ToList(), notice, draft: true), status);
            return await pipeline.Detail(image, ct) is { Row.ReceiptId: { } receipt }
                ? Results.Redirect($"/kvitteringer/r/{receipt}") : Results.NotFound();
        }
        // A change to the pictures answers with the page of one that is still there.
        async Task<IResult> Pictured(long image, EditOutcome outcome, string done, CancellationToken ct)
        {
            var (status, text) = outcome == EditOutcome.Done ? (200, done) : Refusal(outcome);
            return await Draft(image, status == 200 ? Shell.Announce(text) : ReceiptPages.Notice(text, true), status, ct);
        }
        routes.MapGet("/u/{id:long}", (long id, CancellationToken ct) => Draft(id, null, 200, ct));
        routes.MapPost("/u/{id:long}/add", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var form = await Form(context);
            var images = form["image"].Select(v => long.TryParse(v, out var image) ? image : 0).ToList();
            var outcome = await pipeline.Gather(id, (int)Number(form, "revision"), images, ct);
            return await Pictured(id, outcome, images.Count == 1 ? "Billedet er tilføjet." : "Billederne er tilføjet.", ct);
        });
        routes.MapPost("/u/{id:long}/remove", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var form = await Form(context);
            var taken = Number(form, "image");
            var other = (await pipeline.Draft(id, ct))?.Files.Select(f => f.Id).FirstOrDefault(f => f != taken) ?? 0;
            var outcome = await pipeline.Take(id, (int)Number(form, "revision"), taken, ct);
            return await Pictured(outcome == EditOutcome.Done ? other : id, outcome, "Billedet er taget ud.", ct);
        });
        routes.MapPost("/u/{id:long}/move", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var form = await Form(context);
            var outcome = await pipeline.Turn(id, (int)Number(form, "revision"), Number(form, "image"), (int)Number(form, "step"), ct);
            return await Pictured(id, outcome, "Rækkefølgen er ændret.", ct);
        });
        // "Slet kvittering". A refusal is plain text, shown on the page.
        routes.MapPost("/u/{id:long}/delete", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var several = (await pipeline.Draft(id, ct))?.Files.Count > 1;
            var outcome = await pipeline.Delete(id, (int)Number(await Form(context), "revision"), ct);
            if (outcome == EditOutcome.Done) return Results.Ok();
            var (status, text) = outcome == EditOutcome.NotMoved
                ? (502, $"Kvitteringen blev ikke slettet. {(several ? "Billederne" : "Billedet")} kunne ikke flyttes til mappen \"{ReceiptDrive.Removed}\" i Google Drev. Kontrollér, at mappen findes, og at Alfreds tjenestekonto er redaktør på kvitteringsmappen.")
                : Refusal(outcome);
            return Results.Text(text, "text/plain; charset=utf-8", statusCode: status);
        });
        // "Gem og godkend kvittering". A refusal is plain text, as for Gem.
        routes.MapPost("/u/{id:long}/approve", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var form = await Form(context);
            var edit = Edit(form);
            var outcome = edit == null ? EditOutcome.Invalid : await pipeline.Approve(id, (int)Number(form, "revision"), edit, ct);
            if (outcome == EditOutcome.Done) return Results.Ok();
            var (status, text) = Refusal(outcome);
            return Results.Text(text, "text/plain; charset=utf-8", statusCode: status);
        });
        routes.MapGet("/r/{id:long}", async (long id, CancellationToken ct) =>
            await ReceiptPage(id, null, 200, ct) ?? Results.NotFound());
        routes.MapPost("/r/{id:long}/dissolve", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var outcome = await pipeline.Dissolve(id, (int)Number(await Form(context), "revision"), ct);
            if (outcome != EditOutcome.Done) return await After(id, outcome, "", ct);
            return await Tables(false, Shell.Announce("Kvitteringen er opløst."), 200, ct);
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
        routes.MapPost("/r/{id:long}/add", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var form = await Form(context);
            var images = form["image"].Select(v => long.TryParse(v, out var image) ? image : 0).ToList();
            var outcome = await pipeline.Add(id, (int)Number(form, "revision"), images, ct);
            return await After(id, outcome, images.Count == 1 ? "Billedet er tilføjet." : "Billederne er tilføjet.", ct);
        });
        // Gem on the receipt page. A refusal is plain text, so the page keeps what was typed and shows why.
        routes.MapPost("/r/{id:long}/save", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var form = await Form(context);
            var edit = Edit(form);
            var outcome = edit == null ? EditOutcome.Invalid : await pipeline.Save(id, (int)Number(form, "revision"), edit, ct);
            if (outcome == EditOutcome.Done) return await Shown(id, "Gemt", 200, ct);
            var (status, text) = Refusal(outcome);
            return Results.Text(text, "text/plain; charset=utf-8", statusCode: status);
        });
        // What a receipt that nothing fits can be matched to by hand.
        routes.MapGet("/r/{id:long}/postings", async (long id, long? account, string? type, string? q, string? min, string? max, long? current, string? from, string? to, CancellationToken ct) =>
            await pipeline.Free(id, ct) is { } free ? Html(ReceiptPages.FreeList(free, account, type, q, min, max, current, from, to)) : Results.NotFound());
        // The design's dialogs about one posting: which receipt it has, or can be given.
        var postings = app.MapGroup("/konti/postings/{id:long}");
        postings.MapGet("/match", async (long id, string? type, string? q, string? min, string? max, string? currency, CancellationToken ct) =>
            await pipeline.Match(id, ct) is { } match ? Html(SavedBankPages.MatchDialog(match, id, type, q, min, max, currency)) : Results.NotFound());
        // Where a posting is listed: its account, on the page that holds it.
        postings.MapGet("", async (HttpContext context, long id, string? tag, IDbContextFactory<AlfredDb> factory, CancellationToken ct) =>
            await SavedBankPages.Address(factory, id, tag == "link" ? "link" : "tx", ct, SavedBankPages.Size(context.Request)) is { } address
                ? Results.Redirect(address) : Results.NotFound());
        // The comment and the link of one posting.
        static IResult Noted(EditOutcome outcome) => outcome switch
        {
            EditOutcome.Done => Results.Ok(),
            EditOutcome.NotFound => Results.Text("Posteringen findes ikke længere.", "text/plain; charset=utf-8", statusCode: 404),
            EditOutcome.Taken => Results.Text("Posteringen har fået en kvittering eller et link imens. Genindlæs siden.", "text/plain; charset=utf-8", statusCode: 409),
            EditOutcome.Stale => Results.Text("Kvitteringen er ændret imens. Genindlæs siden.", "text/plain; charset=utf-8", statusCode: 409),
            _ => Results.Text("Teksten eller valget kunne ikke bruges. Intet blev ændret.", "text/plain; charset=utf-8", statusCode: 400)
        };
        postings.MapPost("/comment", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var form = await Form(context);
            var receipt = Number(form, "receipt");
            return Noted(await pipeline.Comment(id, form["comment"].ToString(), ct, receipt == 0 ? null : receipt, (int)Number(form, "revision")));
        });
        postings.MapGet("/link", async (long id, long? account, string? type, string? q, IDbContextFactory<AlfredDb> factory, CancellationToken ct) =>
            await SavedBankPages.LinkDialog(factory, id, account, type, q, ct) is { } dialog ? Html(dialog) : Results.NotFound());
        postings.MapPost("/link", async (HttpContext context, long id, CancellationToken ct) =>
            Noted(await pipeline.Pair(id, Number(await Form(context), "other"), ct)));
        // The category of one posting: a choice of the owner's, none, or what the rules give.
        postings.MapGet("/category", async (long id, IDbContextFactory<AlfredDb> factory, CancellationToken ct) =>
            await SavedBankPages.CategoryDialog(factory, id, ct) is { } dialog ? Html(dialog) : Results.NotFound());
        postings.MapPost("/category", async (HttpContext context, long id, IDbContextFactory<AlfredDb> factory, CancellationToken ct) =>
        {
            var text = (await Form(context))["category"].ToString();
            var done = text == "auto" ? await Analysis.Automatic(factory, id, ct)
                : text.Length == 0 ? await Analysis.Change(factory, pipeline, new(id, null, null, false), ct)
                : long.TryParse(text, out var category) && await Analysis.Change(factory, pipeline, new(id, null, category, false), ct);
            return Noted(done ? EditOutcome.Done : EditOutcome.Invalid);
        });
        postings.MapPost("/unlink", async (long id, CancellationToken ct) => Noted(await pipeline.Unpair(id, ct)));
        static IResult Answer(EditOutcome outcome)
        {
            if (outcome == EditOutcome.Done) return Results.Ok();
            var (status, text) = Refusal(outcome);
            return Results.Text(text, "text/plain; charset=utf-8", statusCode: status);
        }
        postings.MapPost("/match", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var form = await Form(context);
            var replaces = Number(form, "replaces");
            return Answer(await pipeline.Link(Number(form, "receipt"), (int)Number(form, "revision"), id, ct, replaces == 0 ? null : replaces));
        });
        postings.MapPost("/unmatch", async (HttpContext context, long id, CancellationToken ct) =>
        {
            var form = await Form(context);
            var receipt = Number(form, "receipt");
            // Only the receipt that has this posting can be taken from it.
            if (await pipeline.View(receipt, ct) is not { Linked.Id: var linked } || linked != id) return Answer(EditOutcome.Stale);
            return Answer(await pipeline.Unlink(receipt, (int)Number(form, "revision"), ct));
        });
    }

    // Danish amounts, negative allowed: 1.250,50 or -10. A point before one or two digits is read as a decimal comma.
    static bool Amount(string text, out decimal? value)
    {
        value = null;
        text = text.Trim().Replace('−', '-');
        if (text.Length == 0) return true;
        if (Regex.IsMatch(text, @"\A-?\d+\.\d{1,2}\z")) text = text.Replace('.', ',');
        if (!Regex.IsMatch(text, @"\A-?(\d{1,12}|\d{1,3}(\.\d{3}){1,3})(,\d{1,2})?\z")) return false;
        value = decimal.Parse(text.Replace(".", "").Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        return true;
    }

    // Above zero with up to three decimals, as weighed goods have. Empty is not stated.
    static bool Quantity(string text, out decimal? value)
    {
        value = null;
        text = text.Trim();
        if (text.Length == 0) return true;
        if (!Regex.IsMatch(text, @"\A\d{1,9}(,\d{1,3})?\z")) return false;
        var parsed = decimal.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture);
        value = parsed;
        return parsed > 0;
    }

    static ReceiptEdit? Edit(IFormCollection form)
    {
        string Value(string name) => form[name].ToString().Trim();
        DateOnly? date = null;
        if (Value("date").Length > 0)
        {
            if (!DateOnly.TryParseExact(Value("date"), "dd-MM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) || day.Year < 1900) return null;
            date = day;
        }
        if (!Amount(Value("total"), out var total)) return null;
        var (index, texts, notes, amounts) = (form["line"], form["text"], form["note"], form["amount"]);
        if (index.Count != texts.Count || index.Count != notes.Count || index.Count != amounts.Count) return null;
        // A page from before the two columns sends neither.
        var (quantities, prices) = (form["quantity"], form["price"]);
        var units = quantities.Count > 0 || prices.Count > 0;
        if (units && (quantities.Count != index.Count || prices.Count != index.Count)) return null;
        var lines = new List<EditLine>();
        for (var i = 0; i < index.Count; i++)
        {
            // A line left completely empty is not a line.
            if (string.IsNullOrWhiteSpace(texts[i]) && string.IsNullOrWhiteSpace(notes[i]) && string.IsNullOrWhiteSpace(amounts[i])
                && (!units || string.IsNullOrWhiteSpace(quantities[i]) && string.IsNullOrWhiteSpace(prices[i]))) continue;
            if (!Amount(amounts[i] ?? "", out var amount) || !int.TryParse(index[i], out var at)) return null;
            decimal? quantity = null, price = null;
            if (units && (!Quantity(quantities[i] ?? "", out quantity) || !Amount(prices[i] ?? "", out price))) return null;
            lines.Add(new(at, texts[i] ?? "", notes[i], amount, quantity, price, units));
        }
        var changed = form["match"] != form["saved-match"];
        long? posting = long.TryParse(form["match"], out var chosen) ? chosen : null;
        return new(Value("merchant"), date, total, Value("currency"), form["comment"].ToString(), lines, changed, posting);
    }
}
