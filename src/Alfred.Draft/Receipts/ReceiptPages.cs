using System.Globalization;
using System.Net;
using System.Text;

public sealed record ReadingState(bool Enabled, int Used, int Limit);

// Pages over imported receipts, as in the mockup. Viewing never sends an image anywhere. Every action is a plain form.
public static class ReceiptPages
{
    static string H(string text) => WebUtility.HtmlEncode(text);
    static string Money(decimal? value, string? currency = null) => value is { } amount ? $"{Shell.Amount(amount)} {H(Shell.Unit(currency))}" : "—";
    static (string Kind, string Text) State(string status, bool review = false) => status switch
    {
        ReceiptPipeline.Read => review ? ("review", "Tjek beløb") : ("done", "Behandlet"),
        ReceiptPipeline.Processing => ("review", "Behandles"),
        ReceiptPipeline.Failed => ("review", "Mislykkedes"),
        ReceiptPipeline.Unsupported => ("review", "Kan ikke aflæses"),
        _ => ("wait", "Ikke påbegyndt")
    };
    static string Badge(string status, bool review = false)
    {
        var (kind, text) = State(status, review);
        return $"<span class=\"state {kind}\">{text}</span>";
    }
    public static string Notice(string text, bool alert = false) => $"<p class=notice role={(alert ? "alert" : "status")}>{H(text)}</p>";

    // Why a file is not yet part of a receipt.
    static string Reason(ReceiptRow row)
    {
        var text = row.Hold switch
        {
            ReceiptGrouping.Incomplete => "Butik, dato eller total mangler.",
            ReceiptGrouping.Uncertain => "Aflæsningen er usikker.",
            ReceiptGrouping.Sum => "Varelinjerne summer ikke til totalen.",
            ReceiptGrouping.Conflict => "Billederne har modstridende oplysninger.",
            ReceiptGrouping.Ambiguous => "Kan høre sammen med flere billeder.",
            ReceiptGrouping.Duplicate => "Muligt dublet af en anden kvittering.",
            ReceiptGrouping.Truncated => "Kun de første 2 sider er aflæst.",
            ReceiptPipeline.Split => "Taget fra hinanden af dig.",
            ReceiptPipeline.Replaced => "Et billede er udskiftet på Drev.",
            _ => null
        };
        if (text == null) return "";
        return row.With is { Length: > 0 } with ? $"{text} Muligvis sammen med {string.Join(", ", with)}." : text;
    }

    // The receipts are a part of Økonomi, under the heading of their own tab.
    public static string Frame(string body, bool images = false) =>
        Shell.Render(Area.Finance, body, heading: images ? "Uidentificerede billeder" : "Kvitteringer");
    static string Page(string body) => Frame("<div id=\"receipts\">" + body + "</div>");
    static string Form(string action, string content) => $"<form method=post action='{action}'>{content}</form>";
    static string Hidden(string name, object value) => $"<input type=hidden name={name} value='{H(Convert.ToString(value, CultureInfo.InvariantCulture)!)}'>";

    // A rendition of the file, under an address that changes when the file does.
    static string Source(ReceiptRow file, string size) => $"/kvitteringer/billeder/{file.Id}?size={size}&amp;v={file.Picture}";

    static string Picture(ReceiptRow file, string size) => file.Document
        ? "<span class=document>PDF</span>"
        : $"<img loading=lazy src='{Source(file, size)}' alt='{H(file.FileName)}'>";

    // A PDF stands on the page. The script draws every page of it into the box, also on a phone.
    public static string Pdf(ReceiptRow file) => $"<div><div class=\"pdf\" data-pdf=\"/kvitteringer/billeder/{file.Id}\" data-name=\"{H(file.FileName)}\"></div>"
        + $"<a class=\"document-link\" href=\"/kvitteringer/billeder/{file.Id}\">Åbn PDF</a></div>";

    static string Truncation(ReceiptRow file) => file.Document && file.Pages > PhotoPreparer.PagesRead
        ? Notice($"PDF'en har {file.Pages} sider. Kun de første {PhotoPreparer.PagesRead} aflæses.") : "";

    // The functions of the receipt folder on the settings page.
    public static string FolderFunctions(ReadingState state) => "<p>"
        + (state.Enabled
            ? $"Automatisk aflæsning er slået til: billeder og PDF'er fra mappen sendes til Azure. Brugt i denne måned: {state.Used} af {state.Limit} sider."
            : "Aflæsning er slået fra. Ingen billeder eller PDF'er sendes til Azure.")
        + "</p>" + Form("/kvitteringer/import", "<p><button data-op>Hent billedliste fra Drev</button></p>");

    // The tabs without their content, when the receipts cannot be fetched.
    public static string Unavailable(bool receipts, string message) => "<div id=\"receipts\"><div id=\"receipt-tables\">" + TabList(receipts, null)
        + Notice(message, true) + "</div></div>";

    static string TabList(bool receipts, int? count) => AnalysisRoutes.Tabs(receipts ? 4 : 5, count, count != null);

    // The two tabs of the design. Both panels are on the page, as in the mockup, and the address decides which shows.
    public static string Tabs(IReadOnlyList<ReceiptSummary> rows, IReadOnlyList<List<ReceiptRow>> loose, bool receipts, string? notice)
    {
        var count = loose.Sum(g => g.Count);
        var html = new StringBuilder("<div id=\"receipts\"><div id=\"receipt-tables\">").Append(TabList(receipts, count))
            .Append($"<span id=\"count-status\">{count} {(count == 1 ? "billede" : "billeder")}</span>")
            .Append(notice)
            .Append($"<div role=\"tabpanel\" id=\"records\" aria-labelledby=\"records-tab\"{(receipts ? "" : " hidden")}>");
        Records(html, rows);
        html.Append($"</div><div role=\"tabpanel\" id=\"images-panel\" aria-labelledby=\"images-tab\"{(receipts ? " hidden" : "")}>");
        Inbox(html, loose);
        return html.Append("</div></div></div>").ToString();
    }

    static void Records(StringBuilder html, IReadOnlyList<ReceiptSummary> rows)
    {
        static string Field(string id, string label, string attributes) => $"<label>{label}<input id=\"{id}\" {attributes}></label>";
        // A date is typed, or picked in the calendar beside the field.
        static string Day(string id, string label, string calendar) => $"<label>{label}<span class=\"date-field\"><input id=\"{id}\" type=\"text\" placeholder=\"dd-mm-åååå\" maxlength=\"10\">"
            + "<span class=\"pick\"><svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"M4 5H20V21H4ZM4 10H20M8 3V7M16 3V7\"/></svg>"
            + $"<input type=\"date\" class=\"native-date\" aria-label=\"Vælg {calendar}-dato i kalender\"></span></span></label>";
        html.Append("<div id=\"receipt-filters\"><div class=\"filter-head\"><h2><button type=\"button\" id=\"receipt-toggle\" class=\"filter-toggle\" aria-expanded=\"false\" aria-controls=\"receipt-filter-body\">Søg og filtrér</button></h2>")
            .Append("<small id=\"receipt-summary\" class=\"filter-summary\" role=\"status\" hidden></small></div><p id=\"receipt-error\" role=\"alert\"></p><small id=\"receipt-result\" role=\"status\"></small>")
            .Append("<div id=\"receipt-filter-body\" class=\"filter-body\" hidden><input id=\"receipt-term\" type=\"search\" aria-label=\"Søg på filnavn eller butik\" placeholder=\"Søg på filnavn eller butik\"><div class=\"ranges\">")
            .Append(Day("receipt-fromDate", "Fra og med", "fra")).Append(Day("receipt-toDate", "Til og med", "til"))
            .Append(Field("receipt-minimum", "Min. beløb", "inputmode=\"decimal\" placeholder=\"0,00\""))
            .Append(Field("receipt-maximum", "Maks. beløb", "inputmode=\"decimal\" placeholder=\"1.000,00\""))
            .Append(SavedBankPages.Currency("receipt-currency", "combo", null))
            .Append("</div><div class=\"ticks\"><label><input type=\"checkbox\" id=\"receipt-unmatched\">Kun uden match</label>")
            .Append("<label><input type=\"checkbox\" id=\"receipt-unprocessed\">Kun ikke behandlede</label></div>")
            .Append("<button id=\"receipt-reset\" type=\"button\">Nulstil filtre</button></div></div>")
            .Append("<div id=\"receipt-list\" class=\"ledger listbox\" role=\"region\" aria-label=\"Kvitteringer fra Google Drive\"><table>")
            .Append("<thead><tr><th scope=\"col\">Dato</th><th scope=\"col\">Butiksnavn</th><th scope=\"col\">Filtype</th><th scope=\"col\">Billeder og bank</th><th scope=\"col\">Status</th><th scope=\"col\">Totalbeløb</th></tr></thead><tbody>");
        foreach (var r in rows)
        {
            var date = r.Date is { } d ? Shell.Full(d) : "Uden dato";
            var store = r.Merchant ?? "—";
            var sum = Money(r.ShownTotal, r.Currency);
            var iso = r.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            // Processed means the green status; every other one is not.
            var done = State(r.Status, r.Review).Kind == "done";
            html.Append($"<tr class=\"listrow\"{(r.Matched ? " data-matched" : "")}{(done ? " data-done" : "")} data-day=\"{iso}\" data-id=\"{r.Id}\" data-store=\"{H(r.Merchant ?? "")}\" data-text=\"{H((r.FileNames + " " + r.Merchant).Trim())}\" data-date=\"{iso}\" data-amount=\"{r.ShownTotal?.ToString(CultureInfo.InvariantCulture)}\" data-currency=\"{H(r.Currency ?? "DKK")}\">")
                .Append($"<td class=\"date\">{date}</td><td class=\"name\"><a class=\"open\" href=\"/kvitteringer/r/{r.Id}\" aria-label=\"Åbn kvittering {H(r.FileName)}, {date}, {H(store)}, {sum}\">{H(store)}</a></td>")
                .Append($"<td class=\"filetype\">{r.FileType}</td>")
                .Append($"<td class=\"meta pictures\"><span>{r.Images} {(r.Images == 1 ? "billede" : "billeder")}</span><span>{(r.Matched ? "✓ Bank" : "")}</span></td>")
                .Append($"<td class=\"status\">{Badge(r.Status, r.Review)}</td><td class=\"amount\">{sum}</td></tr>");
        }
        html.Append("</tbody></table></div><form id=\"store-rename\" method=\"post\" action=\"/kvitteringer/omdoeb\" hidden>")
            .Append("<label>Butik, der skal omdøbes<select id=\"store-from\"></select></label><label>Nyt butiksnavn<input id=\"store-to\" autocomplete=\"off\" maxlength=\"400\"></label>")
            .Append("<button type=\"button\" id=\"store-update\" disabled>Opdater</button></form><dialog id=\"picture-dialog\" aria-labelledby=\"picture-title\"></dialog><small class=\"list-note\">— betyder, at feltet ikke er udlæst eller skal kontrolleres. ✓ Bank betyder matchet med en postering. Farven skifter, når datoen skifter. Tryk på en række for detaljer.</small>");
    }

    // One card for each receipt in the making: the most recently taken picture first, those without a capture date
    // last, by when they reached Drive.
    static void Inbox(StringBuilder html, IReadOnlyList<List<ReceiptRow>> pictures)
    {
        if (pictures.Count == 0) { html.Append("<p id=\"inbox-empty\">Ingen uidentificerede billeder.</p>"); return; }
        static string Known(DateTime? time) => time is { } moment ? Shell.Full(DateOnly.FromDateTime(Shell.Local(moment))) : "ukendt";
        html.Append("<div id=\"inbox\"><small>Nyeste billeder vises først. Billeder uden optagelsesdato står sidst. Tryk på et billede for at rette og godkende det.</small>")
            .Append("<div id=\"inbox-list\"><ul class=\"cards\" role=\"list\" aria-label=\"Uidentificerede billeder, nyeste først\">");
        foreach (var group in pictures.OrderByDescending(g => g[0].Captured != null).ThenByDescending(g => g[0].Captured ?? g[0].Uploaded)
            .ThenByDescending(g => g[0].Id))
        {
            var file = group[0];
            var name = H(file.FileName);
            var shop = H(file.Merchant ?? "Ukendt butik");
            var sum = Money(file.Total, file.Currency);
            var page = $"/kvitteringer/u/{file.Id}";
            html.Append($"<li data-files=\"{string.Join(" ", group.Select(f => f.Id))}\"><a class=\"preview-photo\" href=\"{page}\" aria-label=\"Vis {name}\">{Picture(file, "thumb")}</a>")
                .Append($"<div class=\"reading\"><a class=\"open store\" href=\"{page}\" aria-label=\"Detaljer for {name}, {shop}, {sum}\">{shop}</a><span class=\"sum\">{sum}</span></div>")
                .Append($"<small class=\"meta\">Ikke bekræftet{(group.Count > 1 ? $" · {group.Count} billeder" : "")}</small><div class=\"file\"><span class=\"name\">{name}</span>")
                .Append($"<dl class=\"dates\"><dt>{(file.Captured != null ? "Optaget" : "Uploadet")}</dt><dd>{Known(file.Captured ?? file.Uploaded)}</dd>")
                .Append($"<dt>Bon dateret</dt><dd>{(file.Date is { } date ? Shell.Full(date) : "ukendt")}</dd></dl></div></li>");
        }
        html.Append("</ul></div></div>");
    }

    // One file and its own reading.
    public static string Detail(ReceiptDetail detail, bool analysisEnabled, string? notice)
    {
        var r = detail.Row;
        var read = r.Status == ReceiptPipeline.Read;
        var photo = r.Document
            ? Pdf(r)
            : $"<a class=\"picture\" href='/kvitteringer/billeder/{r.Id}' data-name=\"{H(r.FileName)}\" data-src=\"{Source(r, "view")}\" aria-label=\"Vis {H(r.FileName)} stort\"><img src='{Source(r, "view")}' alt='{H(r.FileName)}'></a>";
        var html = new StringBuilder("<div id=receipt-view>").Append(r.Accepted
                ? "<a class=button id=receipt-back href='/kvitteringer#tilbage'>← Alle kvitteringer</a>"
                : $"<a class=button id=receipt-back href='/kvitteringer/u/{r.Id}'>← Tilbage</a>")
            .Append(notice).Append(Truncation(r))
            .Append($"<div class=receipt-detail>{photo}<div>")
            .Append(Badge(r.Status))
            .Append($"<h2>{H(r.Merchant ?? "Ukendt butik")} · {H(r.FileName)}</h2><small>{(r.Date is { } day ? Shell.Full(day) : "Uden dato")}</small>");
        if (read)
        {
            foreach (var line in detail.Lines)
                html.Append($"<p>{(line.Quantity is { } q && q != 1 ? q.ToString("0.###", Shell.Danish) + " × " : "")}{H(line.Text)} {(line.Amount is { } a ? Shell.Amount(a) : "—")}</p>");
            if (detail.Lines.Count == 0) html.Append("<p>Ingen varelinjer blev aflæst.</p>");
            if (r.Total is { } total) html.Append($"<p>I alt {Money(total, r.Currency)}</p>");
        }
        else if (r.Status == ReceiptPipeline.Unsupported)
            html.Append("<p>Filen kan ikke aflæses. PDF'er må højst fylde 4 MB.</p>");
        else if (r.Status is ReceiptPipeline.Pending or ReceiptPipeline.Failed)
        {
            if (!analysisEnabled) html.Append("<p>Aflæsning er slået fra. Ingen billeder sendes til Azure.</p>");
            else html.Append($"<form method=post action='/kvitteringer/{r.Id}/analyze'>")
                // The button is the confirmation: without it the server sends nothing.
                .Append(Hidden("confirm", "yes")).Append("<button class=\"send\" data-op>Send og aflæs</button></form>");
        }
        if (r.Accepted) html.Append($"<p><a href='/kvitteringer/r/{r.ReceiptId}'>Del af kvittering →</a></p>");
        else html.Append($"<p><a href='/kvitteringer/u/{r.Id}'>Til kvitteringen →</a></p>");
        return Page(html.Append("</div></div></div>").Append(Shell.Viewer).ToString());
    }

    // One physical receipt: its pictures, and what the owner can correct, comment and match, saved together.
    // Pictures not yet approved have the same page, keyed by one of them, without matching and status.
    public static string Receipt(ReceiptView view, IReadOnlyList<ReceiptRow> loose, string? notice, bool draft = false)
    {
        var s = view.Summary;
        var home = draft ? $"/kvitteringer/u/{s.FirstImageId}" : $"/kvitteringer/r/{s.Id}";
        var action = home + "/";
        var revision = Hidden("revision", view.Revision);
        var many = view.Files.Count > 1;
        var html = new StringBuilder($"<div id=receipt-view data-home=\"{home}\"{(draft ? " data-draft" : "")}>")
            .Append(draft ? "<a class=button id=receipt-back href='/kvitteringer/uidentificerede#tilbage'>← Uidentificerede billeder</a>"
                : "<a class=button id=receipt-back href='/kvitteringer#tilbage'>← Alle kvitteringer</a>")
            .Append(notice);
        if (draft && view.Files.Any(f => f.Status == ReceiptPipeline.Unsupported))
            html.Append(Notice("Filen kan ikke aflæses. PDF'er må højst fylde 4 MB."));
        html.Append($"<div class=\"receipt-detail stacked\"><div class=\"photo\" data-revision=\"{view.Revision}\">");
        foreach (var file in view.Files) html.Append(Truncation(file));
        html.Append("<h2 class=\"file\">")
            .Append(many ? $"Én kvittering · {view.Files.Count} billeder" : H(s.FileName)).Append("</h2>");
        string Shot(ReceiptRow file) => file.Document
            ? Pdf(file)
            : $"<button type=\"button\" class=\"picture\" data-name=\"{H(file.FileName)}\" data-src=\"{Source(file, "view")}\" aria-label=\"Vis {H(file.FileName)} stort\">{Picture(file, "view")}</button>";
        // Of several pictures one shows, turned by the arrows under it. Name and buttons stand above the picture.
        if (many)
        {
            html.Append("<div class=\"shots\">");
            for (var i = 0; i < view.Files.Count; i++)
            {
                var file = view.Files[i];
                string Move(int step, string text) => Form(action + "move", revision + Hidden("image", file.Id) + Hidden("step", step)
                    + $"<button data-op data-focus=\"{file.Id}:{step}\" aria-label=\"{text}: {H(file.FileName)}\">{text}</button>");
                html.Append($"<figure data-file=\"{file.Id}\"{(i == 0 ? "" : " hidden")}><figcaption>{i + 1}. {H(file.FileName)}</figcaption><div class=\"picture-actions\">");
                if (i > 0) html.Append(Move(-1, "Flyt tidligere"));
                if (i < view.Files.Count - 1) html.Append(Move(1, "Flyt senere"));
                html.Append($"<button type=\"button\" class=\"danger\" data-take=\"{file.Id}\" data-name=\"{H(file.FileName)}\" aria-label=\"Tag ud: {H(file.FileName)}\">Tag ud</button></div>")
                    .Append($"<div class=\"picture-frame\">{Shot(file)}</div></figure>");
            }
            html.Append("</div><div class=\"shot-nav\"><button type=\"button\" data-turn=\"-1\" aria-label=\"Forrige billede\">‹</button>")
                .Append($"<span aria-live=\"polite\">1 af {view.Files.Count}</span><button type=\"button\" data-turn=\"1\" aria-label=\"Næste billede\">›</button></div>");
        }
        else html.Append($"<div class=\"picture-frame\">{Shot(view.Files[0])}</div>");
        if (!draft) html.Append($"<p class=\"processed\">{Badge(s.Status, s.Review)}</p>");
        // A file that has not been read can still be sent from its own page.
        foreach (var file in view.Files.Where(f => f.Status is ReceiptPipeline.Pending or ReceiptPipeline.Failed))
            html.Append($"<p><a href='/kvitteringer/{file.Id}' aria-label=\"Aflæsning af {H(file.FileName)}\">Aflæsning →</a></p>");
        html.Append("<div class=\"picture-actions picture-tools\"><button type=\"button\" class=\"add-picture\" data-focus=\"add\">+ Tilføj billede</button>")
            .Append(draft ? "<button type=\"button\" class=\"danger\" data-delete>Slet kvittering</button>"
                : "<button type=\"button\" class=\"danger\" data-dissolve>Opløs kvitteringen</button>").Append("</div></div>");

        // Pictures not yet approved can be filled in also when nothing was read.
        var waiting = view.Files.All(f => f.Status is ReceiptPipeline.Pending or ReceiptPipeline.Processing);
        if (draft || view.Read || !waiting) Information(html, view, draft);
        html.Append("</div>");

        // What the dialogs show. Their buttons send these forms.
        html.Append("<template id=\"take-form\">").Append(Form(action + "remove", revision + Hidden("image", 0))).Append("</template>")
            .Append(draft ? $"<template id=\"delete-form\">{Form(action + "delete", revision)}</template>" : "")
            .Append("<template id=\"dissolve-form\">").Append(Form(action + "dissolve", revision)).Append("</template>")
            .Append("<template id=\"add-form\"><form method=post action='").Append(action).Append("add'>").Append(revision)
            .Append(loose.Count == 0 ? "<p>Der er ingen uidentificerede billeder.</p><ul></ul>"
                : "<p>Markér billederne i læserækkefølge. " + (view.Edited ? "Oplysningerne på kvitteringen ændres ikke." : "") + "</p><ul>");
        foreach (var file in loose.OrderBy(f => f.Id))
            html.Append($"<li>{Picture(file, "thumb")}<label><input type=checkbox value=\"{file.Id}\">{H(file.FileName)}</label></li>");
        if (loose.Count > 0) html.Append("</ul>");
        html.Append("</form></template>");
        return Page(html.Append("</div><dialog id=\"match-dialog\" aria-labelledby=\"match-title\"></dialog>")
            .Append($"<dialog id=\"picture-dialog\" aria-labelledby=\"picture-title\" data-edited=\"{(view.Edited ? "yes" : "no")}\"></dialog>")
            .Append("<dialog id=\"unsaved\" aria-labelledby=\"unsaved-title\"><h2 id=\"unsaved-title\">Du har ændringer, der ikke er gemt</h2>")
            // Pictures are only saved by approving, so leaving them offers no saving.
            .Append("<div class=\"row\"><button type=\"button\" autofocus>Bliv her</button><button type=\"button\">Kassér</button>")
            .Append(draft ? "" : "<button type=\"button\" data-op>Gem og fortsæt</button>").Append("</div></dialog>")
            .Append(Shell.Viewer).ToString());
    }

    static void Information(StringBuilder html, ReceiptView view, bool draft)
    {
        var s = view.Summary;
        var unit = H(Shell.Unit(s.Currency));
        var total = s.Total is { } t ? Shell.Number(t) : "";
        static string Field(string label, string name, string value, string extra = "") =>
            $"<label>{label}<input name=\"{name}\" value=\"{H(value)}\" autocomplete=\"off\" {extra}></label>";
        html.Append($"<div><h2 class=\"title-line\">{H(s.Merchant ?? "Ukendt butik")} {(s.Date is { } day ? Shell.Full(day) : "uden dato")}</h2>")
            .Append($"<form id=\"receipt-form\" method=\"post\" action=\"{(draft ? $"/kvitteringer/u/{s.FirstImageId}/approve" : $"/kvitteringer/r/{s.Id}/save")}\" novalidate>")
            .Append(Hidden("revision", view.Revision)).Append(Hidden("match", view.Linked?.Id.ToString(CultureInfo.InvariantCulture) ?? ""))
            .Append(Hidden("saved-match", view.Linked?.Id.ToString(CultureInfo.InvariantCulture) ?? ""))
            .Append("<div><div class=\"values\">")
            .Append(Field("Butik", "merchant", s.Merchant ?? ""))
            .Append("<label class=\"choose-account\">Dato<span class=\"date-field\"><input name=\"date\" autocomplete=\"off\" placeholder=\"dd-mm-åååå\" maxlength=\"10\" value=\"")
            .Append(s.Date is { } date ? Shell.Full(date) : "")
            .Append("\"><span class=\"pick\"><svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"M4 5H20V21H4ZM4 10H20M8 3V7M16 3V7\"/></svg>")
            .Append("<input type=\"date\" class=\"native-date\" aria-label=\"Vælg kvitterings-dato i kalender\"></span></span></label>")
            .Append(Field("Total", "total", total, "inputmode=\"text\""))
            .Append(Field("Valuta", "currency", s.Currency ?? "DKK", "maxlength=\"3\""))
            .Append("</div><p class=\"line-error\" role=\"alert\"></p></div>")
            .Append("<label>Kommentar til kvitteringen<textarea name=\"comment\" maxlength=\"10000\" placeholder=\"Fx: Jeg handlede ind til gæster på lørdag\">\n")
            .Append(H(view.Comment ?? "")).Append("</textarea></label><h2>Varelinjer</h2><div class=\"lines-box\">")
            .Append("<table class=\"lines\"><thead><tr><th class=\"line-item\">Vare</th><th class=\"note\">Kommentar</th><th class=\"quantity\">Antal</th><th class=\"price\">Stk. pris</th><th class=\"amount\">Beløb</th><td class=\"del\"></td></tr></thead><tbody>");
        for (var i = 0; i < view.Lines.Count; i++) Line(html, view.Lines[i], i);
        var sum = view.Lines.Sum(l => l.Amount ?? 0);
        html.Append($"</tbody><tfoot><tr><td class=\"line-item\">I alt</td><td class=\"note\"></td><td class=\"quantity\"></td><td class=\"price\"></td><td class=\"amount\" data-unit=\"{unit}\">{Shell.Number(sum)} {unit}</td><td class=\"del\"></td></tr></tfoot></table>")
            .Append("<template id=\"new-line\"><table><tbody>");
        Line(html, new("", null, null), -1);
        html.Append("</tbody></table></template><button type=\"button\" class=\"add-line\">+ Tilføj linje</button><p class=\"line-error\" role=\"alert\"></p></div>");
        if (s.Review) html.Append("<p>Kontrollér summen på billedet, før beløbet bruges i statistik.</p>");
        // Nothing is matched before approval.
        if (draft)
        {
            html.Append("<div class=\"save-row\"><p class=\"needed\" role=\"status\"></p><button class=\"save\" data-op>Gem og godkend kvittering</button></div></form></div>");
            return;
        }

        const string tag = "<svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"M3 3H11L21 13 13 21 3 11Z\"/><circle cx=\"7.5\" cy=\"7.5\" r=\"1.5\"/></svg>";
        // A receipt in another currency shows what the bank booked beside its match.
        var foreign = (s.Currency ?? "DKK") != "DKK";
        string Booked(PostingChoice p) => $"{Shell.Signed(p.Amount)} {Shell.Unit(p.Currency)}";
        html.Append("<div class=\"tags\">").Append(view.Linked is { } linked
                ? $"<button type=\"button\" class=\"tag matched\" aria-haspopup=\"dialog\" aria-label=\"Match med en postering på {H(linked.Account)}. Skift eller fjern\">{tag}{H(linked.Account)}</button>"
                    + (foreign && linked.Currency.Trim() != s.Currency ? $"<span class=\"booked\">Bogført {H(Booked(linked))}</span>" : "")
                    + $"<a href=\"/konti/postings/{linked.Id}\">Gå til posteringen</a>"
                : $"<button type=\"button\" class=\"tag\" aria-haspopup=\"dialog\" aria-label=\"Tilføj match med en bankpostering\">{tag}+ Match</button>")
            .Append("</div><div class=\"save-row\"><button class=\"save\" data-op>Gem</button></div></form>");

        // The popup's list comes from the server. The page holds the row of the posting it is matched with.
        html.Append("<template id=\"choose\">")
            .Append(PostingTable(view.Linked is { } own ? [own] : [], s.Currency ?? "DKK"))
            .Append("</template></div>");
    }

    // Postings to choose between. The row carries what the page shows once it is chosen.
    static string PostingTable(IReadOnlyList<PostingChoice> postings, string currency)
    {
        var foreign = currency != "DKK";
        var html = new StringBuilder("<table class=\"choose\"><thead><tr><th scope=\"col\">Dato</th><th scope=\"col\">Tekst</th><th scope=\"col\">Konto</th>")
            .Append($"<th scope=\"col\" class=\"amount\">{(foreign ? "Beløb (kr.)" : "Beløb")}</th></tr></thead><tbody>");
        foreach (var c in postings)
        {
            // What the bank booked, for the page to show when the receipt's currency field names another one.
            var booked = $" data-bank-unit=\"{H(Shell.Unit(c.Currency))}\" data-booked=\"{H($"{Shell.Signed(c.Amount)} {Shell.Unit(c.Currency)}")}\"";
            html.Append($"<tr data-posting=\"{c.Id}\" data-account=\"{H(c.Account)}\"{booked} data-label=\"{Shell.Weekday(c.Date)}, {H(c.Description)}, {H(c.Account)}, {Shell.Signed(c.Amount)} {H(Shell.Unit(c.Currency))}\">")
                .Append($"<td class=\"date\"><button type=\"button\">{Shell.Weekday(c.Date)}</button></td><td class=\"what\">{H(c.Description)}</td>")
                .Append($"<td class=\"account\">{H(c.Account)}</td><td class=\"amount {(c.Amount > 0 ? "pos" : "neg")}\">{Shell.Signed(c.Amount)}</td></tr>");
        }
        return html.Append("</tbody></table>").ToString();
    }

    const int FreeLimit = 200;

    // Every free posting, newest first, for the receipt's popup. The chosen one stays on top whatever the filters say.
    public static string FreeList(FreePostings free, long? account, string? type, string? q, string? min, string? max, long? current,
        string? from = null, string? to = null)
    {
        var days = SavedBankPages.Days(from, to);
        var chosen = free.Accounts.Any(a => a.Id == account) ? account : null;
        var range = SavedBankPages.Amounts(min, max);
        var top = free.Postings.Where(p => p.Id == current).ToList();
        var found = free.Postings.Where(p => p.Id != current && (chosen == null || p.AccountId == chosen) && days.Holds(p.Date) && (type != "in" || p.Amount > 0)
            && (type != "out" || p.Amount < 0) && range.Holds(p.Amount) && SavedBankPages.Found(q, p.Description)).ToList();
        return SavedBankPages.Browse(
            SavedBankPages.Picker("Konto", "account", free.Accounts.Select(a => (a.Id.ToString(CultureInfo.InvariantCulture), a.Name)).Prepend(("", "Alle konti")),
                chosen?.ToString(CultureInfo.InvariantCulture))
                + SavedBankPages.Flow("Alle posteringer", type)
                + SavedBankPages.DateField("Fra og med", "from", from, "fra") + SavedBankPages.DateField("Til og med", "to", to, "til")
                + range.Fields(" (kr.)") + SavedBankPages.Search("Tekst", "Søg i bankens tekst", q)
                + (current is { } id ? $"<input type=\"hidden\" name=\"current\" value=\"{id}\">" : ""),
            days.Error.Length + range.Error.Length > 0 ? $"<p class=\"line-error\">{(days.Error.Length > 0 ? days.Error : range.Error)}</p>"
                : (top.Count + found.Count > 0 ? PostingTable(top.Concat(found.Take(FreeLimit)).ToList(), free.Currency) : "")
                    + (found.Count == 0 ? "<p>Ingen ledige posteringer matcher søgningen.</p>" : "")
                    + (found.Count > FreeLimit ? $"<p>Viser de {FreeLimit} nyeste. Brug filtrene for at finde flere.</p>" : ""),
            pairs: true);
    }

    static void Line(StringBuilder html, ReceiptLineRow line, int index)
    {
        var text = H(line.Text.ReplaceLineEndings(" "));
        var item = index < 0 ? "ny linje" : text;
        // A new line shows the quantity it will get; the price follows the amount when saved.
        var units = index < 0 ? default : LineUnits.Of(line.Amount, line.Quantity, line.UnitPrice);
        var quantity = index < 0 ? "" : units.Quantity.ToString("0.###", CultureInfo.GetCultureInfo("da-DK"));
        var price = units.UnitPrice is { } each ? Shell.Number(each) : "";
        html.Append($"<tr><td class=\"line-item\"><input type=\"hidden\" name=\"line\" value=\"{index}\"><input name=\"text\" value=\"{text}\" maxlength=\"1000\" aria-label=\"Vare: {item}\"></td>")
            .Append($"<td class=\"note\"><textarea name=\"note\" rows=\"1\" maxlength=\"1000\" placeholder=\"Kommentar\" aria-label=\"Kommentar til {item}\">\n{H(line.Comment ?? "")}</textarea></td>")
            .Append($"<td class=\"quantity\"><input name=\"quantity\" inputmode=\"decimal\" placeholder=\"1\" value=\"{quantity}\" aria-label=\"Antal for {item}\"></td>")
            .Append($"<td class=\"price\"><input name=\"price\" class=\"money\" value=\"{price}\" aria-label=\"Stk. pris for {item}\"></td>")
            .Append($"<td class=\"amount\"><input name=\"amount\" class=\"money\" value=\"{(line.Amount is { } a ? Shell.Number(a) : "")}\" aria-label=\"Beløb for {item}\"{(index >= 0 && line.Amount == null ? " data-unread" : "")}></td>")
            .Append($"<td class=\"del\"><button type=\"button\" class=\"remove\" aria-label=\"Fjern linjen {item}\">×</button></td></tr>");
    }
}
