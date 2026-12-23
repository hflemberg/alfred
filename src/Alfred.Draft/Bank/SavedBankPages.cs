using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

// Views over imported data. They read the database only, so no provider call is made on page load.
public static class SavedBankPages
{
    static readonly CultureInfo Danish = CultureInfo.GetCultureInfo("da-DK");
    static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");
    const int PageSize = 50;
    static string H(string? text) => WebUtility.HtmlEncode(text ?? "—");
    static string Money(decimal value, string currency) => value.ToString("N2", Danish) + " " + H(currency);
    static string Day(DateTime utc) => Time(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone), "dd-MM-yyyy");
    static string Moment(DateTime utc) => Time(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone), "dd-MM-yyyy 'kl.' HH.mm");
    static string Time(DateTime value, string format) => $"<time datetime='{value:yyyy-MM-ddTHH:mm}'>{value.ToString(format, CultureInfo.InvariantCulture)}</time>";

    public const string Icon = "<svg viewBox='0 0 24 24' aria-hidden=true><path d='M3 7H21V20H3ZM8 7V4H16V7M3 12H21M10 12V14H14V12'/></svg>";
    public const string TableStart = "<div class=table role=region aria-label='Posteringer'><table><thead><tr><th>Dato<th>Tekst<th class=num>Beløb</tr></thead><tbody>";

    static string Renew(SourceConnection c) =>
        $"<form method=post action='/live/bank/connect'><input type=hidden name=bank value='{H(c.Name)}'><button>Forny samtykke</button></form>";

    static string Notice(SourceConnection c, DateTime now)
    {
        if (BankStore.NeedsRenewal(c, now))
            return $"<div role=alert><strong>{H(c.Name)}: Samtykket er udløbet.</strong> Gemte data vises, men opdateres ikke.{Renew(c)}</div>";
        var text = "";
        if (BankStore.ExpiresSoon(c, now))
            text += $"<div role=status>{H(c.Name)}: Samtykket udløber {Day(c.ConsentUntilUtc!.Value)}.{Renew(c)}</div>";
        if (c.LeaseUntilUtc > now)
            text += $"<div role=status>{H(c.Name)}: Posteringer hentes. Opdatér siden om lidt.</div>";
        if (c.Status == BankStore.Failed)
            text += $"<div role=status>{H(c.Name)}: Seneste opdatering mislykkedes. Viser gemte data.</div>";
        return text;
    }

    public static async Task<string> Accounts(IDbContextFactory<AlfredDb> factory, List<SourceConnection> connections, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().OrderBy(a => a.Position).ThenBy(a => a.AccountId).ToListAsync(ct);
        var now = DateTime.UtcNow;
        var html = new StringBuilder("<p class=lead>Gemte data · Opdateres hver 24. time · Kun læseadgang</p>");
        foreach (var c in connections)
        {
            html.Append(Notice(c, now));
            html.Append($"<h2>{H(c.Name)}</h2><p><small>");
            html.Append(c.LastSuccessUtc is { } last ? $"Senest opdateret {Moment(last)}." : "Endnu ikke opdateret.");
            if (!BankStore.NeedsRenewal(c, now) && c.ConsentUntilUtc is { } until) html.Append($" Samtykke til {Day(until)}.");
            html.Append("</small></p>");
            var owned = accounts.Where(a => a.ConnectionId == c.ConnectionId).ToList();
            if (owned.Count == 0) html.Append("<p class=panel>Ingen konti blev delt.</p>");
            else html.Append("<ul class=accounts>");
            foreach (var a in owned)
            {
                var label = a.BalanceType is "CLBD" or "ITBD" ? "Bogført saldo" : "Saldo (" + H(a.BalanceType) + ")";
                var balance = a.Balance is { } value ? label + " · " + Money(value, a.Currency) : "Saldo ikke tilgængelig";
                html.Append($"<li><a class=account href='/live/bank/accounts/{a.AccountId}'>{Icon}<span>{H(a.Name)}</span><span class=balance>{balance}</span></a></li>");
            }
            if (owned.Count > 0) html.Append("</ul>");
        }
        return html.ToString();
    }

    public static async Task<(string Html, int Status)> Postings(IDbContextFactory<AlfredDb> factory, long accountId,
        IQueryCollection query, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.AccountId == accountId, ct);
        if (account == null) return ("<p class=panel>Kontoen findes ikke.</p><a class=back href='/live/bank'>Alle konti</a>", 404);
        var connection = await db.SourceConnections.AsNoTracking().SingleOrDefaultAsync(c => c.ConnectionId == account.ConnectionId, ct);

        var errors = new List<string>();
        string Value(string key) => query[key].ToString().Trim();
        DateOnly? Date(string key)
        {
            if (Value(key).Length == 0) return null;
            if (DateOnly.TryParseExact(Value(key), "dd-MM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date;
            errors.Add("Skriv datoer som dd-mm-åååå.");
            return null;
        }
        decimal? Amount(string key)
        {
            if (Value(key).Length == 0) return null;
            var text = Value(key);
            // One or two digits after a lone point cannot be a thousands group, so read it as a decimal.
            if (Regex.IsMatch(text, @"^\d+\.\d{1,2}$")) text = text.Replace('.', ',');
            // Any other misplaced point is rejected rather than silently dropped.
            if (Regex.IsMatch(text, @"^(\d{1,3}(\.\d{3})+|\d*)(,\d*)?$")
                && decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, Danish, out var amount)) return amount;
            errors.Add("Skriv beløb uden fortegn, for eksempel 125,50.");
            return null;
        }
        DateOnly? from = Date("from"), to = Date("to");
        decimal? min = Amount("min"), max = Amount("max");
        if (from > to) errors.Add("Fra dato skal ligge før til dato.");
        if (min > max) errors.Add("Minimumsbeløbet er større end maksimumsbeløbet.");
        var type = Value("type");
        var search = Value("q");
        var path = $"/live/bank/accounts/{account.AccountId}";

        var html = new StringBuilder("<a class=back href='/live/bank'>Alle konti</a>");
        if (connection != null) html.Append(BankStore.NeedsRenewal(connection, DateTime.UtcNow)
            ? "<div role=status>Samtykket er udløbet. Posteringerne opdateres ikke.</div>" : "");
        html.Append($"<h2>{H(account.Name)}</h2>");
        var missing = new List<string>();
        if (account.HistoryShort) missing.Add("Historikken kan være ufuldstændig.");
        if (account.SkippedRows > 0) missing.Add($"Mindst {account.SkippedRows} {(account.SkippedRows == 1 ? "postering" : "posteringer")} kunne ikke læses og mangler i listen.");
        if (missing.Count > 0) html.Append($"<div role=status>{string.Join(" ", missing)} Forny samtykke for at hente posteringerne igen.")
            .Append(connection == null ? "" : Renew(connection)).Append("</div>");
        string Field(string name, string label, string hint) =>
            $"<label>{label}<input name={name} value='{H(Value(name))}' placeholder='{hint}' autocomplete=off></label>";
        string Option(string value, string label) => $"<option value='{value}'{(type == value ? " selected" : "")}>{label}</option>";
        html.Append($"<section class=panel><form method=get action='{path}'><div class='fields one'>")
            .Append(Field("q", "Søg i tekst", "")).Append("</div><div class=fields><label>Type<select name=type>")
            .Append(Option("", "Alle")).Append(Option("in", "Indbetalinger")).Append(Option("out", "Udbetalinger"))
            .Append("</select></label>").Append(Field("from", "Fra dato", "dd-mm-åååå")).Append(Field("to", "Til dato", "dd-mm-åååå"))
            .Append(Field("min", "Minimumsbeløb", "0,00")).Append(Field("max", "Maksimumsbeløb", "0,00"))
            .Append($"</div><div class=actions><button class=primary>Søg</button><a href='{path}'>Nulstil</a></div></form></section>");
        if (errors.Count > 0) return (html.Append($"<div role=alert>{string.Join(" ", errors.Distinct())}</div>").ToString(), 200);

        var rows = db.Postings.AsNoTracking().Where(p => p.AccountId == account.AccountId);
        if (from != null) rows = rows.Where(p => p.BookingDate >= from);
        if (to != null) rows = rows.Where(p => p.BookingDate <= to);
        if (min != null) rows = rows.Where(p => Math.Abs(p.Amount) >= min);
        if (max != null) rows = rows.Where(p => Math.Abs(p.Amount) <= max);
        if (type == "in") rows = rows.Where(p => p.Amount > 0);
        if (type == "out") rows = rows.Where(p => p.Amount < 0);
        if (search.Length > 0) rows = rows.Where(p => p.Description.Contains(search));
        var count = await rows.CountAsync(ct);
        var pages = Math.Max(1, (count + PageSize - 1) / PageSize);
        var number = int.TryParse(Value("page"), out var requested) ? Math.Clamp(requested, 1, pages) : 1;
        var items = await rows.OrderByDescending(p => p.BookingDate).ThenByDescending(p => p.PostingId)
            .Skip((number - 1) * PageSize).Take(PageSize).ToListAsync(ct);
        if (count == 0) html.Append("<p class=panel>Ingen posteringer matcher.</p>");
        else
        {
            html.Append(TableStart);
            foreach (var p in items)
                html.Append($"<tr><td class=date>{Time(p.BookingDate.ToDateTime(default), "dd-MM-yyyy")}</td><td>{H(p.Description)}")
                    .Append(p.PaymentMethod == null ? "" : $"<br><small>{H(p.PaymentMethod)}</small>")
                    .Append($"</td><td class=num>{Money(p.Amount, account.Currency)}</td></tr>");
            html.Append("</tbody></table></div>");
        }
        if (pages > 1)
        {
            string Link(int page, string label) => $"<a href='{path}{H(QueryString.Create(query.Where(q => q.Key != "page")
                .SelectMany(q => q.Value.Select(v => new KeyValuePair<string,string?>(q.Key, v)))).Add("page", page.ToString()).Value)}'>{label}</a>";
            html.Append($"<p>Side {number} af {pages}</p>");
            if (number > 1) html.Append(Link(number - 1, "← Forrige side") + " ");
            if (number < pages) html.Append(Link(number + 1, "Næste side →"));
        }
        return (html.ToString(), 200);
    }

    // Shown on the owner hub so an expiring consent is noticed without opening the bank page.
    public static async Task<string> HubNotice(BankStore? store, CancellationToken ct)
    {
        if (store == null) return "";
        try
        {
            var now = DateTime.UtcNow;
            return string.Concat((await store.Connections(ct)).Select(c =>
                BankStore.NeedsRenewal(c, now) ? $"<p role=alert>{H(c.Name)}: Samtykket er udløbet. <a href='/live/bank'>Forny samtykke</a></p>"
                : BankStore.ExpiresSoon(c, now) ? $"<p role=status>{H(c.Name)}: Samtykket udløber snart. <a href='/live/bank'>Forny samtykke</a></p>" : ""));
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return "<p role=status>Bankstatus kunne ikke hentes.</p>";
        }
    }
}
