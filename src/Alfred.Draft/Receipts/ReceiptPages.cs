using System.Globalization;
using System.Net;
using System.Text;

// Pages over imported receipts. Viewing never sends an image anywhere.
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

    static string Page(string body, string? heading = null) => LivePage.Render(LivePage.Receipts, body, heading);

    public static string List(IReadOnlyList<ReceiptRow> rows, string? notice)
    {
        var html = new StringBuilder(notice)
            .Append("<div class=source><p>Gemte billedreferencer fra Google Drev. Billederne sendes ikke nogen steder, før du vælger det for hvert billede.</p>")
            .Append("<div class=actions><form method=post action='/live/receipts/import'><button class=primary>Hent billedliste fra Drev</button></form>")
            .Append("<a href='/live/receipts/drive'>Se mappen på Drev</a></div></div>");
        if (rows.Count == 0) return Page(html.Append("<p class=panel>Ingen billeder er hentet endnu.</p>").ToString());
        // Narrow screens show each row as labelled lines. The explicit roles keep it a table there.
        static string Cell(string label, string value, string? css = null) =>
            $"<td role=cell data-label='{label}'{(css == null ? "" : $" class={css}")}><span>{value}</span></td>";
        html.Append("<div class='table receipts' role=region aria-label='Hentede billeder'><table role=table><thead role=rowgroup><tr role=row>")
            .Append("<th role=columnheader>Filnavn<th role=columnheader>Status<th role=columnheader>Dato<th role=columnheader>Butiksnavn<th role=columnheader class=num>Totalbeløb</tr></thead><tbody role=rowgroup>");
        foreach (var r in rows)
            html.Append("<tr role=row>")
                .Append(Cell("Filnavn", $"<a href='/live/receipts/{r.Id}'>{H(r.FileName)}</a>"))
                .Append(Cell("Status", Badge(r.Status)))
                .Append(Cell("Dato", Day(r.Date), "date"))
                .Append(Cell("Butiksnavn", Text(r.Merchant)))
                .Append(Cell("Totalbeløb", Money(r.Total, r.Currency) + (r.Total == null ? "" : "<br><small>Ikke bekræftet</small>"), "num"))
                .Append("</tr>");
        return Page(html.Append("</tbody></table></div>").ToString());
    }

    public static string Detail(ReceiptDetail detail, bool analysisEnabled, string? notice)
    {
        var r = detail.Row;
        var read = r.Status == ReceiptPipeline.Read;
        var photo = $"<div class=photo><img src='/live/receipts/images/{r.Id}' alt='{H(r.FileName)}'></div>";
        var html = new StringBuilder("<a class=back href='/live/receipts'>← Alle kvitteringer</a>").Append(notice)
            .Append($"<div class='detail{(read ? " read" : "")}'>");
        // With a reading the total comes first, so it is on screen on a phone. Without one the image does.
        if (!read) html.Append(photo);
        html.Append($"<div><div class=panel><p>Status: {Badge(r.Status)}</p>");
        if (read)
        {
            html.Append("<h2>Aflæsning</h2><p>Ikke bekræftet: sammenlign med billedet. Beløbet bruges ikke i opgørelser eller match.</p>")
                .Append($"<dl><dt>Butik<dd>{Text(r.Merchant)}<dt>Dato<dd>{Day(r.Date)}<dt>Total<dd class=total>{Money(r.Total, r.Currency)}</dl></div>");
            if (r.Total is { } total && detail.Lines.Count > 0 &&
                (detail.Lines.Any(l => l.Amount == null) || Math.Abs(total - detail.Lines.Sum(l => l.Amount ?? 0)) >= 0.01m))
                html.Append(Notice("Tjek beløb: varelinjerne summer ikke til totalen."));
            if (detail.Lines.Count == 0) html.Append("<p class=panel>Ingen varelinjer blev aflæst.</p>");
            else
            {
                html.Append("<div class=table role=region aria-label='Varelinjer'><table><thead><tr><th>Vare<th class=num>Antal<th class=num>Beløb</tr></thead><tbody>");
                foreach (var line in detail.Lines)
                    html.Append($"<tr><td>{H(line.Text)}</td><td class=num>{(line.Quantity is { } q ? q.ToString("0.###", Danish) : "—")}</td><td class=num>{Money(line.Amount)}</td></tr>");
                html.Append("</tbody></table></div>");
            }
        }
        else if (r.Status is ReceiptPipeline.Pending or ReceiptPipeline.Failed)
        {
            if (!analysisEnabled) html.Append("<p>Aflæsning er slået fra. Ingen billeder sendes til Azure.</p></div>");
            else html.Append($"<form method=post action='/live/receipts/{r.Id}/analyze'>")
                .Append("<label class=check><input type=checkbox name=confirm value=yes required>Jeg vil sende dette billede til Azure til aflæsning</label>")
                .Append("<button class=primary>Send og aflæs</button></form></div>");
        }
        else if (r.Status == ReceiptPipeline.Unsupported)
            html.Append("<p>Kun JPEG og PNG på højst 4 MB kan aflæses.</p></div>");
        else html.Append("</div>");
        html.Append("</div>");
        if (read) html.Append(photo);
        html.Append("</div>");
        return Page(html.ToString(), r.FileName);
    }
}
