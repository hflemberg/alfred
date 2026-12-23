using System.Globalization;
using System.Net;
using System.Text;

public sealed record ReadingState(bool Enabled, int Used, int Limit);

// Pages over imported receipts. Viewing never sends an image anywhere. Every action is a plain form.
public static class ReceiptPages
{
    static string H(string text) => WebUtility.HtmlEncode(text);
    static string Money(decimal? value, string? currency = null) => value is { } amount ? Shell.Money(amount, currency) : "—";
    static string Day(DateOnly? date) => date is { } day ? day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) : "—";
    static string Text(string? text) => text == null ? "—" : H(text);
    static string Status(string status) => status switch
    {
        ReceiptPipeline.Processing => "Behandles",
        ReceiptPipeline.Read => "Behandlet",
        ReceiptPipeline.Failed => "Mislykkedes",
        ReceiptPipeline.Unsupported => "Kan ikke aflæses",
        _ => "Ikke påbegyndt"
    };
    static string Badge(string status) => $"<span class='state{status switch
    {
        ReceiptPipeline.Read => "",
        ReceiptPipeline.Pending => " wait",
        _ => " review"
    }}'>{Status(status)}</span>";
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

    static string Page(string body) => Shell.Render(Area.Receipts, body);
    static string Form(string action, string content) => $"<form method=post action='{action}'>{content}</form>";
    static string Hidden(string name, long value) => $"<input type=hidden name={name} value={value}>";

    // A rendition of the file, under an address that changes when the file does.
    static string Source(ReceiptRow file, string size) => $"/kvitteringer/billeder/{file.Id}?size={size}&amp;v={file.Picture}";

    static string Picture(ReceiptRow file, string size) => file.Document
        ? "<span class=document>PDF</span>"
        : $"<img loading=lazy src='{Source(file, size)}' alt=''>";

    static string Truncation(ReceiptRow file) => file.Document && file.Pages > PhotoPreparer.PagesRead
        ? Notice($"PDF'en har {file.Pages} sider. Kun de første {PhotoPreparer.PagesRead} aflæses.") : "";

    // The functions of the receipt folder on the settings page.
    public static string FolderFunctions(ReadingState state) => "<p>"
        + (state.Enabled
            ? $"Automatisk aflæsning er slået til: billeder og PDF'er fra mappen sendes til Azure. Brugt i denne måned: {state.Used} af {state.Limit} sider."
            : "Aflæsning er slået fra. Ingen billeder eller PDF'er sendes til Azure.")
        + "</p>" + Form("/kvitteringer/import", "<button>Hent billedliste fra Drev</button>");

    // The two tabs of the design. Both panels are on the page, as in the mockup, and the address decides which shows.
    public static string Tabs(IReadOnlyList<ReceiptSummary> rows, IReadOnlyList<ReceiptRow> loose, bool receipts, string? notice)
    {
        var count = loose.Count;
        var html = new StringBuilder("<div id=\"receipt-tables\"><div id=\"receipt-tabs\" role=\"tablist\" aria-label=\"Kvitteringer og billeder\">")
            .Append($"<a id=\"records-tab\" role=\"tab\" aria-controls=\"records\" aria-selected=\"{(receipts ? "true" : "false")}\" href=\"/kvitteringer\">Kvitteringer</a>")
            .Append($"<a id=\"images-tab\" role=\"tab\" aria-controls=\"images-panel\" aria-selected=\"{(receipts ? "false" : "true")}\" aria-describedby=\"count-status\" href=\"/kvitteringer/uidentificerede\">Uidentificerede billeder<span id=\"image-count\" aria-hidden=\"true\">{count}</span></a></div>")
            .Append($"<span id=\"count-status\" class=\"sr-only\">{count} {(count == 1 ? "billede" : "billeder")} i mappen</span>")
            .Append(notice)
            .Append($"<div role=\"tabpanel\" id=\"records\" aria-labelledby=\"records-tab\"{(receipts ? "" : " hidden")}>");
        Records(html, rows);
        html.Append($"</div><div role=\"tabpanel\" id=\"images-panel\" aria-labelledby=\"images-tab\"{(receipts ? " hidden" : "")}>");
        Inbox(html, loose);
        return html.Append("</div></div>").ToString();
    }

    static void Records(StringBuilder html, IReadOnlyList<ReceiptSummary> rows)
    {
        static string Field(string id, string label, string attributes) => $"<label>{label}<input id=\"{id}\" {attributes}></label>";
        const string day = "type=\"text\" placeholder=\"dd-mm-åååå\" maxlength=\"10\"";
        html.Append("<div id=\"receipt-filters\"><input id=\"receipt-term\" type=\"search\" aria-label=\"Søg på filnavn eller butik\" placeholder=\"Søg på filnavn eller butik\"><div class=\"ranges\">")
            .Append(Field("receipt-fromDate", "Fra og med", day)).Append(Field("receipt-toDate", "Til og med", day))
            .Append(Field("receipt-minimum", "Min. beløb (kr.)", "inputmode=\"decimal\" placeholder=\"0,00\""))
            .Append(Field("receipt-maximum", "Maks. beløb (kr.)", "inputmode=\"decimal\" placeholder=\"1.000,00\""))
            .Append("</div><button id=\"receipt-reset\" type=\"button\">Nulstil filtre</button><p id=\"receipt-error\" role=\"alert\"></p><small id=\"receipt-result\" role=\"status\"></small></div>")
            .Append("<small class=\"scroll-hint\">Rul til højre for at se alle kolonner →</small>")
            .Append("<div id=\"receipt-list\" role=\"region\" aria-label=\"Kvitteringer fra Google Drive\" tabindex=\"0\"><table><caption>— betyder, at feltet ikke er udlæst eller skal kontrolleres.</caption>")
            .Append("<thead><tr><th scope=\"col\">Filnavn</th><th scope=\"col\">Billeder</th><th scope=\"col\">Status</th><th scope=\"col\">Dato</th><th scope=\"col\">Butiksnavn</th><th scope=\"col\">Totalbeløb</th></tr></thead><tbody>");
        foreach (var r in rows)
            html.Append($"<tr data-text=\"{H((r.FileName + " " + r.Merchant).Trim())}\" data-date=\"{r.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}\" data-amount=\"{r.Total?.ToString(CultureInfo.InvariantCulture)}\">")
                .Append($"<td><a href=\"/kvitteringer/r/{r.Id}\" aria-label=\"Åbn kvittering {H(r.FileName)}\">{H(r.FileName)}</a></td>")
                .Append(r.Images == 1 ? "<td>1 billede</td>" : $"<td class=\"multi\">{r.Images} billeder</td>")
                .Append($"<td>{Badge(r.Status)}</td><td>{Day(r.Date)}</td><td>{Text(r.Merchant)}</td><td>{Money(r.Total, r.Currency)}</td></tr>");
        html.Append("</tbody></table></div>");
    }

    static void Inbox(StringBuilder html, IReadOnlyList<ReceiptRow> files)
    {
        if (files.Count == 0) { html.Append("<p id=\"inbox-empty\">Ingen uidentificerede billeder.</p>"); return; }
        html.Append("<form id=\"inbox\" method=\"post\" action=\"/kvitteringer/combine\"><small>Markér billederne i læserækkefølge. Fjern en markering og vælg igen for at flytte billedet sidst. Tryk på billedet for at se det i fuld størrelse.</small>")
            .Append("<ul role=\"list\" aria-label=\"Uidentificerede billeder\">");
        // Oldest first, which is also the order the files arrived in.
        foreach (var file in files.OrderBy(f => f.Id))
        {
            var name = H(file.FileName);
            // A picture opens in the viewer, a PDF on its own page.
            var view = file.Document ? "" : $" data-name=\"{name}\" data-src=\"{Source(file, "view")}\"";
            html.Append($"<li><a class=\"preview-photo\" href=\"/kvitteringer/{file.Id}\" aria-label=\"Vis {name}\"{view}>{Picture(file, "thumb")}</a>")
                .Append($"<span class=\"rank\" aria-hidden=\"true\"></span><label><input type=\"checkbox\" name=\"image\" value=\"{file.Id}\" aria-label=\"Vælg {name}\">{name}</label>")
                .Append($"<div class=\"meta\">{Badge(file.Status)}");
            if (file.Status == ReceiptPipeline.Read)
                html.Append($"<small>{Text(file.Merchant)} · {Day(file.Date)} · {Money(file.Total, file.Currency)}<br>Ikke bekræftet</small>");
            if (Reason(file) is { Length: > 0 } reason) html.Append($"<small>{H(reason)}</small>");
            html.Append($"<small><a href=\"/kvitteringer/{file.Id}\" aria-label=\"Detaljer for {name}\">Detaljer</a></small></div></li>");
        }
        html.Append("</ul><button id=\"collect\">Opret kvittering</button></form>")
            .Append("<dialog id=\"creation\" aria-labelledby=\"create-question\"><h2 id=\"create-question\">Er du sikker på, at du vil oprette kvitteringen?</h2>")
            .Append("<div class=\"row\"><button id=\"cancel-receipt\" type=\"button\" autofocus>Annuller</button><button id=\"submit-receipt\" type=\"button\">Opret kvittering</button></div></dialog>")
            .Append("<dialog id=\"viewer\" aria-labelledby=\"viewer-name\"><div class=\"row\"><h2 id=\"viewer-name\"></h2><button type=\"button\" autofocus>Luk</button></div>")
            .Append("<div class=\"canvas\" tabindex=\"0\"><img alt=\"\"></div><p><a>Detaljer</a></p></dialog>");
    }

    // The lines of a reading, as rows that keep their table roles.
    static void Lines(StringBuilder html, IReadOnlyList<ReceiptLineRow> lines, decimal? total, string? currency)
    {
        if (total is { } sum && lines.Count > 0 &&
            (lines.Any(l => l.Amount == null) || Math.Abs(sum - lines.Sum(l => l.Amount ?? 0)) >= 0.01m))
            html.Append(Notice("Tjek beløb: varelinjerne summer ikke til totalen."));
        if (lines.Count == 0) { html.Append("<p>Ingen varelinjer blev aflæst.</p>"); return; }
        html.Append("<div role=table aria-label='Varelinjer'>");
        foreach (var line in lines)
            html.Append($"<div class=row role=row><span role=cell>{(line.Quantity is { } q && q != 1 ? q.ToString("0.###", Shell.Danish) + " × " : "")}{H(line.Text)}</span><span role=cell>{Money(line.Amount, currency)}</span></div>");
        html.Append($"<div class=row role=row><span role=cell>I alt</span><span role=cell>{Money(total, currency)}</span></div></div>");
    }

    // One file and its own reading.
    public static string Detail(ReceiptDetail detail, bool analysisEnabled, string? notice)
    {
        var r = detail.Row;
        var read = r.Status == ReceiptPipeline.Read;
        var photo = r.Document
            ? $"<span class=document>PDF</span><a class=document-link href='/kvitteringer/billeder/{r.Id}'>Åbn PDF</a>"
            : $"<a href='/kvitteringer/billeder/{r.Id}' aria-label='Åbn originalen af {H(r.FileName)}'><img src='{Source(r, "view")}' alt='{H(r.FileName)}'></a>";
        var html = new StringBuilder("<div id=receipt-view>").Append(r.Accepted
                ? "<a class=button id=receipt-back href='/kvitteringer'>← Alle kvitteringer</a>"
                : "<a class=button id=receipt-back href='/kvitteringer/uidentificerede'>← Uidentificerede billeder</a>")
            .Append(notice).Append(Truncation(r))
            .Append($"<div class=receipt-detail><div>{photo}</div><div>{Badge(r.Status)}<h2>{H(r.FileName)}</h2>");
        var part = r.Accepted ? $"<p><a href='/kvitteringer/r/{r.ReceiptId}'>Del af kvittering →</a></p>" : "";
        if (read)
        {
            html.Append($"<small>{Day(r.Date)}</small><h2>{Text(r.Merchant)} · Varelinjer</h2>")
                .Append(r.Accepted ? "" : "<p>Ikke bekræftet: sammenlign med billedet. Beløbet bruges ikke i opgørelser eller match.</p>");
            Lines(html, detail.Lines, r.Total, r.Currency);
            if (Reason(r) is { Length: > 0 } reason && !r.Accepted) html.Append($"<p>{H(reason)}</p>");
            html.Append(r.Accepted ? part : Form("/kvitteringer/combine", Hidden("image", r.Id) + "<button>Godkend som kvittering</button>"));
        }
        else
        {
            if (r.Status == ReceiptPipeline.Unsupported)
                html.Append("<p>Filen kan ikke aflæses. PDF'er må højst fylde 4 MB.</p>");
            else if (r.Status is ReceiptPipeline.Pending or ReceiptPipeline.Failed)
            {
                if (!analysisEnabled) html.Append("<p>Aflæsning er slået fra. Ingen billeder sendes til Azure.</p>");
                else html.Append($"<form method=post action='/kvitteringer/{r.Id}/analyze'>")
                    .Append("<label class=check><input type=checkbox name=confirm value=yes required>Jeg vil sende dette billede til Azure til aflæsning</label>")
                    .Append("<button>Send og aflæs</button></form>");
            }
            html.Append(part);
        }
        return Page(html.Append("</div></div></div>").ToString());
    }

    // One physical receipt: its files in order, its values, its bank posting and the owner's corrections.
    public static string Receipt(ReceiptView view, string? notice)
    {
        var s = view.Summary;
        var action = $"/kvitteringer/r/{s.Id}/";
        var revision = Hidden("revision", view.Revision);
        var html = new StringBuilder("<div id=receipt-view><a class=button id=receipt-back href='/kvitteringer'>← Alle kvitteringer</a>").Append(notice);
        foreach (var file in view.Files) html.Append(Truncation(file));

        html.Append("<div class=receipt-detail><div><ol class=group-images aria-label='Billeder i læserækkefølge'>");
        for (var i = 0; i < view.Files.Count; i++)
        {
            var file = view.Files[i];
            var image = revision + Hidden("image", file.Id);
            string Button(string route, string text, string? extra = null) =>
                Form(action + route, image + extra + $"<button aria-label='{text}: {H(file.FileName)}'>{text}</button>");
            html.Append($"<li><a href='/kvitteringer/{file.Id}' aria-label='Vis {H(file.FileName)}'>{Picture(file, "view")}</a>{i + 1}. {H(file.FileName)}<div>");
            if (i > 0) html.Append(Button("move", "Flyt tidligere", "<input type=hidden name=step value=-1>"));
            if (i < view.Files.Count - 1) html.Append(Button("move", "Flyt senere", "<input type=hidden name=step value=1>"));
            if (view.Files.Count > 1) html.Append(Button("remove", "Tag ud"));
            html.Append("</div></li>");
        }
        html.Append($"</ol></div><div><span class=state>{(s.ByOwner ? "Godkendt af dig" : "Godkendt automatisk")}</span>{Badge(s.Status)}")
            .Append($"<h2>{H(s.FileName)}</h2><small>{Day(s.Date)}</small><h2>{Text(s.Merchant)} · Varelinjer</h2>");
        Lines(html, view.Lines, s.Total, s.Currency);

        html.Append("<div role=region aria-label='Bank'><h2>Bank</h2>");
        if (view.Linked is { } linked)
            html.Append($"<p>{Day(linked.Date)} · {H(linked.Description)} · {Money(linked.Amount, linked.Currency)} · {H(linked.Account)}</p>")
                .Append(Form(action + "unlink", revision + "<button>Fjern match</button>"));
        else
        {
            html.Append("<p>Ikke matchet med en bankpostering.</p>");
            if (s.Total == null || s.Date == null) html.Append("<p>Udfyld dato og total for at finde posteringer.</p>");
            else if (view.Choices.Count == 0) html.Append("<p>Ingen ledige posteringer med samme beløb omkring datoen.</p>");
            else
            {
                html.Append("<ul class=choices>");
                foreach (var c in view.Choices)
                    html.Append("<li>").Append(Form(action + "link", revision + Hidden("posting", c.Id)
                        + $"<button aria-label='Match med {H(c.Description)} {Day(c.Date)}'>Match</button> {Day(c.Date)} · {H(c.Description)} · {Money(c.Amount, c.Currency)} · {H(c.Account)}"))
                        .Append("</li>");
                html.Append("</ul>");
            }
        }
        html.Append("</div>");

        static string Field(string label, string name, string value) => $"<label>{label}<input name={name} value='{H(value)}'></label>";
        html.Append("<details><summary>Ret oplysninger</summary>")
            .Append(Form(action + "correct", revision
                + Field("Butik", "merchant", s.Merchant ?? "")
                + Field("Dato (dd-mm-åååå)", "date", s.Date == null ? "" : Day(s.Date))
                + Field("Total (negativ ved penge retur)", "total", s.Total?.ToString("0.00", Shell.Danish) ?? "")
                + Field("Valuta", "currency", s.Currency ?? "")
                + "<button>Gem rettelser</button>"))
            .Append("</details>")
            .Append(Form(action + "dissolve", revision + "<button>Opløs kvitteringen</button>"));
        return Page(html.Append("</div></div></div>").ToString());
    }
}
