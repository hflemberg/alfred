using System.Globalization;
using System.Net;
using System.Text;

public sealed record ReadingState(bool Enabled, int Used, int Limit);

// Pages over imported receipts. Viewing never sends an image anywhere. Every action is a plain form.
public static class ReceiptPages
{
    static readonly CultureInfo Danish = CultureInfo.GetCultureInfo("da-DK");
    static string H(string text) => WebUtility.HtmlEncode(text);
    static string Money(decimal? value, string? currency = null) =>
        value is { } amount ? H(amount.ToString("N2", Danish) + (currency == null ? "" : " " + currency)) : "—";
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
    public static string Notice(string text, bool alert = false) => $"<p role={(alert ? "alert" : "status")}>{H(text)}</p>";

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

    static string Page(string body, string? heading = null) => LivePage.Render(LivePage.Receipts, body, heading);
    static string Form(string action, string content) => $"<form method=post action='{action}'>{content}</form>";
    static string Hidden(string name, long value) => $"<input type=hidden name={name} value={value}>";

    static string Picture(ReceiptRow file) => file.Document
        ? "<span class=document aria-hidden=true>PDF</span>"
        : $"<img loading=lazy src='/live/receipts/images/{file.Id}' alt=''>";

    static string Truncation(ReceiptRow file) => file.Document && file.Pages > PhotoPreparer.PagesRead
        ? Notice($"PDF'en har {file.Pages} sider. Kun de første {PhotoPreparer.PagesRead} aflæses.") : "";

    // The two tables of the design, with the reading status and the import above them.
    static StringBuilder Frame(bool receipts, int unidentified, ReadingState state, string? notice)
    {
        var html = new StringBuilder("<nav class=tabs aria-label='Visning'>")
            .Append($"<a href='/live/receipts'{(receipts ? " aria-current=page" : "")}>Kvitteringer</a>")
            .Append($"<a href='/live/receipts/unidentified'{(receipts ? "" : " aria-current=page")}>Uidentificerede billeder <span class=count>{unidentified}</span></a></nav>")
            .Append(notice)
            .Append("<div class=source><p>")
            .Append(state.Enabled
                ? $"Automatisk aflæsning er slået til: billeder og PDF'er fra mappen sendes til Azure. Brugt i denne måned: {state.Used} af {state.Limit} sider."
                : "Aflæsning er slået fra. Ingen billeder eller PDF'er sendes til Azure.")
            .Append("</p><div class=actions>")
            .Append(Form("/live/receipts/import", "<button class=primary>Hent billedliste fra Drev</button>"))
            .Append("<a href='/live/receipts/drive'>Se mappen på Drev</a></div></div>");
        return html;
    }

    // Narrow screens show each row as labelled lines. The explicit roles keep it a table there.
    static string Cell(string label, string value, string? css = null) =>
        $"<td role=cell data-label='{label}'{(css == null ? "" : $" class={css}")}><span>{value}</span></td>";

    public static string List(IReadOnlyList<ReceiptSummary> rows, int unidentified, ReadingState state, string? notice)
    {
        var html = Frame(true, unidentified, state, notice);
        if (rows.Count == 0) return Page(html.Append("<p class=panel>Ingen kvitteringer endnu.</p>").ToString());
        html.Append("<div class='table receipts' role=region aria-label='Kvitteringer'><table role=table><thead role=rowgroup><tr role=row>")
            .Append("<th role=columnheader>Filnavn<th role=columnheader>Billeder<th role=columnheader>Status<th role=columnheader>Dato")
            .Append("<th role=columnheader>Butiksnavn<th role=columnheader class=num>Totalbeløb<th role=columnheader>Bank</tr></thead><tbody role=rowgroup>");
        foreach (var r in rows)
            html.Append("<tr role=row>")
                .Append(Cell("Filnavn", $"<a href='/live/receipts/r/{r.Id}'>{H(r.FileName)}</a>"))
                .Append(Cell("Billeder", r.Images == 1 ? "1 billede" : r.Images + " billeder"))
                .Append(Cell("Status", Badge(r.Status)))
                .Append(Cell("Dato", Day(r.Date), "date"))
                .Append(Cell("Butiksnavn", Text(r.Merchant)))
                .Append(Cell("Totalbeløb", Money(r.Total, r.Currency), "num"))
                .Append(Cell("Bank", r.Matched ? "Matchet" : "Ikke matchet"))
                .Append("</tr>");
        return Page(html.Append("</tbody></table></div>").ToString());
    }

    public static string Unidentified(IReadOnlyList<ReceiptRow> files, ReadingState state, string? notice)
    {
        var html = Frame(false, files.Count, state, notice);
        if (files.Count == 0) return Page(html.Append("<p class=panel>Ingen uidentificerede billeder.</p>").ToString());
        html.Append("<form method=post action='/live/receipts/combine'><p><small>Markér de billeder, der hører til samme kvittering, og saml dem. ")
            .Append("Rækkefølgen kan ændres bagefter.</small></p><ul class=photos aria-label='Uidentificerede billeder'>");
        // Oldest first, which is also the order a combined receipt starts with.
        foreach (var file in files.OrderBy(f => f.Id))
        {
            html.Append($"<li><a href='/live/receipts/{file.Id}' aria-label='Vis {H(file.FileName)}'>{Picture(file)}</a>")
                .Append($"<label class=check><input type=checkbox name=image value={file.Id} aria-label='Vælg {H(file.FileName)}'>{H(file.FileName)}</label>")
                .Append($"<p>{Badge(file.Status)}</p>");
            if (file.Status == ReceiptPipeline.Read)
                html.Append($"<p><small>{Text(file.Merchant)} · {Day(file.Date)} · {Money(file.Total, file.Currency)}<br>Ikke bekræftet</small></p>");
            if (Reason(file) is { Length: > 0 } reason) html.Append($"<p><small>{H(reason)}</small></p>");
            html.Append("</li>");
        }
        return Page(html.Append("</ul><button class=primary>Saml til kvittering</button></form>").ToString());
    }

    static void Lines(StringBuilder html, IReadOnlyList<ReceiptLineRow> lines, decimal? total)
    {
        if (total is { } sum && lines.Count > 0 &&
            (lines.Any(l => l.Amount == null) || Math.Abs(sum - lines.Sum(l => l.Amount ?? 0)) >= 0.01m))
            html.Append(Notice("Tjek beløb: varelinjerne summer ikke til totalen."));
        if (lines.Count == 0) { html.Append("<p class=panel>Ingen varelinjer blev aflæst.</p>"); return; }
        html.Append("<div class=table role=region aria-label='Varelinjer'><table><thead><tr><th>Vare<th class=num>Antal<th class=num>Beløb</tr></thead><tbody>");
        foreach (var line in lines)
            html.Append($"<tr><td>{H(line.Text)}</td><td class=num>{(line.Quantity is { } q ? q.ToString("0.###", Danish) : "—")}</td><td class=num>{Money(line.Amount)}</td></tr>");
        html.Append("</tbody></table></div>");
    }

    // One file and its own reading.
    public static string Detail(ReceiptDetail detail, bool analysisEnabled, string? notice)
    {
        var r = detail.Row;
        var read = r.Status == ReceiptPipeline.Read;
        var photo = r.Document
            ? $"<div class=photo><p class=panel><a href='/live/receipts/images/{r.Id}'>Åbn PDF</a></p></div>"
            : $"<div class=photo><img src='/live/receipts/images/{r.Id}' alt='{H(r.FileName)}'></div>";
        var html = new StringBuilder(r.Accepted
                ? "<a class=back href='/live/receipts'>← Alle kvitteringer</a>"
                : "<a class=back href='/live/receipts/unidentified'>← Uidentificerede billeder</a>")
            .Append(notice).Append(Truncation(r))
            .Append($"<div class='detail{(read ? " read" : "")}'>");
        // With a reading the total comes first, so it is on screen on a phone. Without one the image does.
        if (!read) html.Append(photo);
        html.Append($"<div><div class=panel><p>Status: {Badge(r.Status)}</p>");
        var approve = Form("/live/receipts/combine", Hidden("image", r.Id) + "<button>Godkend som kvittering</button>");
        if (read)
        {
            html.Append("<h2>Aflæsning</h2>")
                .Append(r.Accepted ? "" : "<p>Ikke bekræftet: sammenlign med billedet. Beløbet bruges ikke i opgørelser eller match.</p>")
                .Append($"<dl><dt>Butik<dd>{Text(r.Merchant)}<dt>Dato<dd>{Day(r.Date)}<dt>Total<dd class=total>{Money(r.Total, r.Currency)}</dl>");
            if (Reason(r) is { Length: > 0 } reason && !r.Accepted) html.Append($"<p>{H(reason)}</p>");
            html.Append(r.Accepted ? $"<a href='/live/receipts/r/{r.ReceiptId}'>Del af kvittering →</a>" : approve).Append("</div>");
            Lines(html, detail.Lines, r.Total);
        }
        else
        {
            if (r.Status == ReceiptPipeline.Unsupported)
                html.Append("<p>Filen kan ikke aflæses. PDF'er må højst fylde 4 MB.</p>");
            else if (r.Status is ReceiptPipeline.Pending or ReceiptPipeline.Failed)
            {
                if (!analysisEnabled) html.Append("<p>Aflæsning er slået fra. Ingen billeder sendes til Azure.</p>");
                else html.Append($"<form method=post action='/live/receipts/{r.Id}/analyze'>")
                    .Append("<label class=check><input type=checkbox name=confirm value=yes required>Jeg vil sende dette billede til Azure til aflæsning</label>")
                    .Append("<button class=primary>Send og aflæs</button></form>");
            }
            html.Append(r.Accepted ? $"<a href='/live/receipts/r/{r.ReceiptId}'>Del af kvittering →</a>" : "").Append("</div>");
        }
        html.Append("</div>");
        if (read) html.Append(photo);
        html.Append("</div>");
        return Page(html.ToString(), r.FileName);
    }

    // One physical receipt: its files in order, its values, its bank posting and the owner's corrections.
    public static string Receipt(ReceiptView view, string? notice)
    {
        var s = view.Summary;
        var action = $"/live/receipts/r/{s.Id}/";
        var revision = Hidden("revision", view.Revision);
        var html = new StringBuilder("<a class=back href='/live/receipts'>← Alle kvitteringer</a>").Append(notice);
        foreach (var file in view.Files) html.Append(Truncation(file));
        html.Append($"<div class=panel><p>{(s.ByOwner ? "Godkendt af dig" : "Godkendt automatisk")} · {Badge(s.Status)}</p>")
            .Append($"<dl><dt>Butik<dd>{Text(s.Merchant)}<dt>Dato<dd>{Day(s.Date)}<dt>Total<dd class=total>{Money(s.Total, s.Currency)}</dl></div>");

        html.Append("<section class=panel aria-label='Bank'><h2>Bank</h2>");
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
        html.Append("</section>");

        html.Append("<h2>Billeder i læserækkefølge</h2><ol class=photos aria-label='Billeder i læserækkefølge'>");
        for (var i = 0; i < view.Files.Count; i++)
        {
            var file = view.Files[i];
            var image = revision + Hidden("image", file.Id);
            string Button(string route, string text, string? extra = null) =>
                Form(action + route, image + extra + $"<button aria-label='{text}: {H(file.FileName)}'>{text}</button>");
            html.Append($"<li><a href='/live/receipts/{file.Id}' aria-label='Vis {H(file.FileName)}'>{Picture(file)}</a>")
                .Append($"<p>{i + 1}. {H(file.FileName)}</p><div class=actions>");
            if (i > 0) html.Append(Button("move", "Flyt tidligere", "<input type=hidden name=step value=-1>"));
            if (i < view.Files.Count - 1) html.Append(Button("move", "Flyt senere", "<input type=hidden name=step value=1>"));
            if (view.Files.Count > 1) html.Append(Button("remove", "Tag ud"));
            html.Append("</div></li>");
        }
        html.Append("</ol>").Append(Form(action + "dissolve", revision + "<button>Opløs kvitteringen</button>"));

        string Field(string label, string name, string value) => $"<label>{label}<input name={name} value='{H(value)}'></label>";
        html.Append("<details class=panel><summary>Ret oplysninger</summary>")
            .Append(Form(action + "correct", revision + "<div class=fields>"
                + Field("Butik", "merchant", s.Merchant ?? "")
                + Field("Dato (dd-mm-åååå)", "date", s.Date == null ? "" : Day(s.Date))
                + Field("Total (negativ ved penge retur)", "total", s.Total?.ToString("0.00", Danish) ?? "")
                + Field("Valuta", "currency", s.Currency ?? "")
                + "</div><button class=primary>Gem rettelser</button>"))
            .Append("</details>");
        Lines(html, view.Lines, s.Total);
        return Page(html.ToString(), s.Merchant ?? s.FileName);
    }
}
