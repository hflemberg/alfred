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
    public static string Notice(string text, bool alert = false) => $"<p role={(alert ? "alert" : "status")}>{H(text)}</p>";

    static string Page(string body) => """
        <!doctype html><html lang="da"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Kvitteringer · Alfred</title><style>
        body{max-width:1080px;margin:auto;padding:24px;background:#f4f7fc;color:#153253;font:16px/1.5 system-ui;overflow-wrap:anywhere}
        a{color:#1454a0}.table{overflow-x:auto;background:white;border:1px solid #d5e0ef;border-radius:9px}
        table{border-collapse:collapse;width:100%}th,td{text-align:left;padding:10px 14px;border-bottom:1px solid #e3ebf6;overflow-wrap:normal}
        button{font:inherit;padding:10px 16px;border:0;border-radius:6px;background:#1457b3;color:white;cursor:pointer;margin:10px 0}
        label{display:flex;gap:10px;align-items:start}input{width:20px;height:20px;flex:none;margin:2px 0}
        img{display:block;max-width:100%;max-height:420px;object-fit:contain;background:#edf3fa;border:1px solid #d5e0ef;border-radius:9px;min-width:160px;min-height:160px}
        [role=alert],[role=status]{background:#fff4da;border:1px solid #d99a1b;border-radius:8px;padding:12px 16px}
        dl{display:grid;grid-template-columns:max-content 1fr;gap:4px 16px}dt{color:#465f79}dd{margin:0}
        </style><main>
        """ + body + "</main></html>";

    public static string List(IReadOnlyList<ReceiptRow> rows, string? notice)
    {
        var html = new StringBuilder("<a href='/live'>← Tilbage til Alfred</a><h1>Kvitteringer</h1>").Append(notice)
            .Append("<p>Gemte billedreferencer fra Google Drev. Billederne sendes ikke nogen steder, før du vælger det for hvert billede.</p>")
            .Append("<form method=post action='/live/receipts/import'><button>Hent billedliste fra Drev</button></form>")
            .Append("<p><a href='/live/receipts/drive'>Se mappen på Drev</a></p>");
        if (rows.Count == 0) return Page(html.Append("<p>Ingen billeder er hentet endnu.</p>").ToString());
        html.Append("<div class=table tabindex=0 role=region aria-label='Hentede billeder'><table><thead><tr><th>Filnavn<th>Status<th>Dato<th>Butiksnavn<th>Totalbeløb</tr></thead><tbody>");
        foreach (var r in rows)
            html.Append($"<tr><td><a href='/live/receipts/{r.Id}'>{H(r.FileName)}</a></td><td>{Status(r.Status)}</td>")
                .Append($"<td>{Day(r.Date)}</td><td>{Text(r.Merchant)}</td><td>{Money(r.Total, r.Currency)}{(r.Total == null ? "" : "<br><small>Ikke bekræftet</small>")}</td></tr>");
        return Page(html.Append("</tbody></table></div>").ToString());
    }

    public static string Detail(ReceiptDetail detail, bool analysisEnabled, string? notice)
    {
        var r = detail.Row;
        var html = new StringBuilder($"<a href='/live/receipts'>← Alle kvitteringer</a><h1>{H(r.FileName)}</h1>").Append(notice)
            .Append($"<p>Status: <strong>{Status(r.Status)}</strong></p>")
            .Append($"<img src='/live/receipts/images/{r.Id}' alt='{H(r.FileName)}'>");
        if (r.Status == ReceiptPipeline.Read)
        {
            html.Append("<h2>Aflæsning</h2><p>Ikke bekræftet: sammenlign med billedet. Beløbet bruges ikke i opgørelser eller match.</p>")
                .Append($"<dl><dt>Butik<dd>{Text(r.Merchant)}<dt>Dato<dd>{Day(r.Date)}<dt>Total<dd>{Money(r.Total, r.Currency)}</dl>");
            if (r.Total is { } total && detail.Lines.Count > 0 &&
                (detail.Lines.Any(l => l.Amount == null) || Math.Abs(total - detail.Lines.Sum(l => l.Amount ?? 0)) >= 0.01m))
                html.Append(Notice("Tjek beløb: varelinjerne summer ikke til totalen."));
            if (detail.Lines.Count == 0) html.Append("<p>Ingen varelinjer blev aflæst.</p>");
            else
            {
                html.Append("<div class=table tabindex=0 role=region aria-label='Varelinjer'><table><thead><tr><th>Vare<th>Antal<th>Beløb</tr></thead><tbody>");
                foreach (var line in detail.Lines)
                    html.Append($"<tr><td>{H(line.Text)}</td><td>{(line.Quantity is { } q ? q.ToString("0.###", Danish) : "—")}</td><td>{Money(line.Amount)}</td></tr>");
                html.Append("</tbody></table></div>");
            }
        }
        else if (r.Status is ReceiptPipeline.Pending or ReceiptPipeline.Failed)
        {
            if (!analysisEnabled) html.Append("<p>Aflæsning er slået fra. Ingen billeder sendes til Azure.</p>");
            else html.Append($"<form method=post action='/live/receipts/{r.Id}/analyze'>")
                .Append("<label><input type=checkbox name=confirm value=yes required>Jeg vil sende dette billede til Azure til aflæsning</label>")
                .Append("<button>Send og aflæs</button></form>");
        }
        else if (r.Status == ReceiptPipeline.Unsupported)
            html.Append("<p>Kun JPEG og PNG på højst 4 MB kan aflæses.</p>");
        return Page(html.ToString());
    }
}
