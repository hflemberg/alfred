using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

// The account list and postings of the design over imported data. They read the database only,
// so no provider call is made on page load.
public static class SavedBankPages
{
    const int PageSize = 50;
    static string H(string? text) => Shell.H(text);
    static string Day(DateTime utc) => Shell.Local(utc).ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
    static string Moment(DateTime utc) => Shell.Local(utc).ToString("dd-MM-yyyy 'kl.' HH.mm", CultureInfo.InvariantCulture);

    // The mockup's icons, chosen by the words in the account's name. Anything else gets the first account's icon.
    static readonly (string Words, string Path)[] Icons =
    [
        (@"budget", "M5 2H19V22H5ZM8 6H16M8 11H9M12 11H13M16 11H16.1M8 15H9M12 15H13M16 15V18M8 18H9M12 18H13"),
        (@"løn|nemkonto", "M3 7H21V20H3ZM8 7V4H16V7M3 12H21M10 12V14H14V12"),
        (@"ferie|rejse", "M2 14L10 9V3Q12 0 14 3V9L22 14V16L14 14V19L17 22H7L10 19V14L2 16Z"),
        (@"\bbil", "M3 11L6 5H18L21 11V18H3ZM3 11H21M6 14H8M16 14H18M5 18V21M19 18V21"),
        (@"opsparing", "M3 8Q3 2 12 2T21 8V17Q21 22 12 22T3 17ZM3 8Q12 16 21 8M3 13Q12 21 21 13"),
        (@"udlej|bolig", "M2 11L12 3 22 11M5 9V21H19V9M10 21V14H14V21"),
        (@"mad|hushold", "M2 4H5L8 16H19L22 8H6M10 20A1 1 0 1 1 8 20A1 1 0 1 1 10 20M19 20A1 1 0 1 1 17 20A1 1 0 1 1 19 20"),
        (@"diverse", "M3 3H10V10H3ZM14 3H21V10H14ZM3 14H10V21H3ZM14 14H21V21H14Z"),
        (@"anskaf", "M3 7L12 2 21 7V17L12 22 3 17ZM3 7L12 12 21 7M12 12V22M8 5L17 10"),
        (@"period", "M3 10A9 9 0 0 1 19 6L21 9M21 4V9H16M21 14A9 9 0 0 1 5 18L3 15M3 20V15H8"),
        (@"\blån", "M15 7A4 4 0 1 1 7 7A4 4 0 1 1 15 7M3 21Q3 14 11 14M13 18H22M18 14L22 18 18 22")
    ];
    public static string Icon(string name)
    {
        var match = Icons.FirstOrDefault(i => Regex.IsMatch(name, i.Words, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
        return $"<svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"{match.Path ?? Icons[0].Path}\"/></svg>";
    }

    // Connecting and renewing are in the settings. Elsewhere there is a link to them.
    const string Settings = "/indstillinger#bank-settings";
    const string RenewLink = $"<a href='{Settings}'>Forny samtykke i Indstillinger</a>";
    public const string ConnectAnchor = $"<a href='{Settings}'>Tilslut din bank i Indstillinger</a>";
    public const string ConnectLink = $"<p>{ConnectAnchor}</p>";

    static string Renew(SourceConnection c) =>
        $"<form method=post action='/konti/connect'><input type=hidden name=bank value='{H(c.Name)}'><p><button data-op>Forny samtykke</button></p></form>";

    static string Notice(SourceConnection c, DateTime now)
    {
        if (BankStore.NeedsRenewal(c, now))
            return $"<div class=notice role=alert>{H(c.Name)}: Samtykket er udløbet. Gemte data vises, men opdateres ikke. {RenewLink}</div>";
        var text = "";
        if (BankStore.ExpiresSoon(c, now))
            text += $"<div class=notice role=status>{H(c.Name)}: Samtykket udløber {Day(c.ConsentUntilUtc!.Value)}. {RenewLink}</div>";
        if (c.LeaseUntilUtc > now)
            text += $"<div class=notice role=status>{H(c.Name)}: Posteringer hentes. Opdatér siden om lidt.</div>";
        if (c.Status == BankStore.Failed)
            text += $"<div class=notice role=status>{H(c.Name)}: Seneste opdatering mislykkedes. Viser gemte data.</div>";
        return text;
    }

    // The list of the design: one box per group, one row per account, the editor the script fills from the data on
    // the form, and the button that opens it. Without editor data the button keeps its place and does nothing.
    public static string Overview(string notices, IEnumerable<(string Name, string Rows)> groups, string? editor, string connect)
    {
        var html = new StringBuilder(notices)
            .Append("<div id=\"accounts\" role=\"group\" aria-label=\"Kontosaldi i danske kroner\">");
        var number = 0;
        foreach (var (name, rows) in groups)
            html.Append($"<h2 id=\"group-{++number}\">{H(name)}</h2>")
                .Append($"<div class=\"account-group\" role=\"group\" aria-labelledby=\"group-{number}\">{rows}</div>");
        html.Append("</div><form id=\"group-editor\" aria-label=\"Rediger grupper og konti\" novalidate hidden")
            .Append(editor == null ? "" : $" data-state=\"{H(editor)}\"")
            .Append("></form><div id=\"tools\"><small id=\"notice\" role=\"status\"></small>")
            .Append($"<button id=\"group-button\" type=\"button\"{(editor == null ? " disabled" : "")}>Gruppér</button>")
            .Append("<button id=\"cancel-groups\" type=\"button\" hidden>Annuller</button>")
            .Append("<button id=\"save-groups\" data-op type=\"submit\" form=\"group-editor\" hidden>Gem</button></div>");
        return html.Append(connect).Append("<a class=\"button\" id=\"home\" href=\"/\">← Tilbage til i dag</a>").ToString();
    }

    public static async Task<string> Accounts(IDbContextFactory<AlfredDb> factory, List<SourceConnection> connections,
        CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().OrderBy(a => a.Position).ThenBy(a => a.AccountId).ToListAsync(ct);
        var groups = await db.AccountGroups.AsNoTracking().OrderBy(g => g.Position).ThenBy(g => g.AccountGroupId).ToListAsync(ct);
        var now = DateTime.UtcNow;
        static string Balance(Account a) => a.Balance is { } value ? Shell.Money(value, a.Currency) : "—";
        static string NumberLine(Account a) => a.Number == null ? "" : $"<small>{H(a.Number)}</small>";
        string Row(Account a)
        {
            // Only a booked balance goes unmarked.
            var kind = a.Balance != null && a.BalanceType is not ("CLBD" or "ITBD")
                ? $" title=\"Saldotype {H(a.BalanceType)}, ikke bogført saldo\"" : "";
            return $"<a href=\"/konti/{a.AccountId}\">{Icon(a.DisplayName)}<i class=\"account-name\">{H(a.DisplayName)}{NumberLine(a)}</i><span{kind}>{Balance(a)}</span></a>";
        }
        List<Account> Members(AccountGroup g) => accounts.Where(a => a.AccountGroupId == g.AccountGroupId).ToList();
        // Empty groups are only shown while editing, except the default one of a list without accounts.
        var rows = groups.Where(g => accounts.Count == 0 ? g.AccountGroupId == AccountGroup.DefaultId : Members(g).Count > 0)
            .Select(g => (g.Name, string.Concat(Members(g).Select(Row))));
        var editor = accounts.Count == 0 ? null : JsonSerializer.Serialize(new
        {
            groups = groups.Select(g => new { id = g.AccountGroupId, name = g.Name,
                fallback = g.AccountGroupId == AccountGroup.DefaultId, ids = Members(g).Select(a => a.AccountId) }),
            accounts = accounts.ToDictionary(a => a.AccountId.ToString(),
                a => new { bank = a.Name, name = a.DisplayName, number = a.Number, balance = WebUtility.HtmlDecode(Balance(a)) })
        });
        return Overview(string.Concat(connections.Select(c => Notice(c, now))), rows, editor, connections.Count == 0 ? ConnectLink : "");
    }

    // One line of the postings box.
    static string Entry(string name, DateOnly date, decimal amount, string? currency, string category, long posting,
        ReceiptSummary? receipt, bool band)
    {
        var code = currency?.Trim() is null or "DKK" ? "" : " " + H(currency);
        var text = $"{name} {Shell.Short(date)} {Shell.Signed(amount)} {Shell.Unit(currency)}";
        var button = $"<button type=\"button\" class=\"state {(receipt == null ? "none" : "matched")}\" data-tx=\"{posting}\" aria-haspopup=\"dialog\" aria-label=\""
              + H((receipt == null ? "Tilknyt kvittering til " : $"Matchet med kvittering {receipt.FileName}: ") + text)
              + $"\">{(receipt == null ? "+" : "✓")} Kvittering</button>";
        return $"<li class=\"tx listrow{(band ? " band" : "")}\" id=\"tx-{posting}\"><span class=\"date\">{Shell.Short(date)}</span>"
            + $"<span class=\"name\">{H(name)}</span><span class=\"meta\">{(category.Length == 0 ? "" : H(category))}</span><span class=\"status\">{button}</span>"
            + $"<span class=\"amount {(amount > 0 ? "pos" : "neg")}\">{Shell.Signed(amount)}{code}</span></li>";
    }

    public static string Total(string name, string? number, decimal? balance, string? currency) =>
        $"<a class=\"button\" id=\"back\" href=\"/konti\">← Alle konti</a><div id=\"total\"><div>{H(name)}"
        + (number == null ? "" : $"<small class=\"number\">{H(number)}</small>")
        + $"</div><strong>{(balance is { } value ? $"{H(Shell.Unit(currency))} {Shell.Amount(value)}" : "—")}</strong></div>";

    // The account page, at the page of the list that holds this posting.
    public static async Task<string?> Address(IDbContextFactory<AlfredDb> factory, long postingId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var posting = await db.Postings.AsNoTracking().SingleOrDefaultAsync(p => p.PostingId == postingId, ct);
        if (posting == null) return null;
        var before = await db.Postings.CountAsync(p => p.AccountId == posting.AccountId && (p.BookingDate > posting.BookingDate
            || p.BookingDate == posting.BookingDate && p.PostingId > postingId), ct);
        var page = before / PageSize + 1;
        return $"/konti/{posting.AccountId}" + (page > 1 ? $"?page={page}" : "") + $"#show-tx-{postingId}";
    }

    // "Store 17. dec. 120,00 kr. (file)", or the file alone for a receipt without a date.
    static string ReceiptText(ReceiptChoice r) => r.Date is not { } date ? r.FileName
        : $"{r.Merchant ?? "Ukendt butik"} {Shell.Short(date)} {(r.Total is { } total ? Shell.Amount(total) + " kr. " : "")}({r.FileName})";
    static string Text(PostingChoice p) => $"{p.Description} {Shell.Short(p.Date)} {Shell.Signed(p.Amount)} {Shell.Unit(p.Currency)}";

    // The design's dialog for one posting: its receipt, or the receipts that fit it.
    public static string MatchDialog(PostingMatch match)
    {
        var p = match.Posting;
        var html = new StringBuilder("<div class=\"row\"><h2 id=\"match-title\">Kvittering til posteringen</h2><button type=\"button\" class=\"close\" autofocus>Luk</button></div>")
            .Append($"<p class=\"subject\"><span>{H(p.Description)}</span> · {p.Date.ToString("d. MMM yyyy", Shell.Danish)} · <span class=\"{(p.Amount > 0 ? "pos" : "neg")}\">{Shell.Signed(p.Amount)} {H(Shell.Unit(p.Currency))}</span>")
            .Append($"<small class=\"number\">{H(p.Account)}{(p.Number == null ? "" : " · " + H(p.Number))}</small></p>");
        if (match.Linked is { } linked)
            return html.Append($"<p>Matchet med {H(ReceiptText(linked))}</p><div class=\"row\"><button type=\"button\" class=\"open-receipt\" data-receipt=\"{linked.Id}\">Åbn kvittering</button>")
                .Append($"<button type=\"button\" class=\"unlink\" data-op data-receipt=\"{linked.Id}\" data-revision=\"{linked.Revision}\">Fjern match</button></div>").ToString();
        html.Append(match.Choices.Count > 0 ? "<p>Kvitteringer med præcis samme beløb, købt samme dag eller højst 7 dage før bogføringen:</p>"
            : "<p>Ingen kvitteringer passer. Beløbet skal være præcis det samme, købet skal være gjort samme dag som bogføringen eller højst 7 dage før, og kvitteringen skal have aflæst dato og total.</p>")
            .Append("<ul class=\"choices\">");
        foreach (var c in match.Choices)
        {
            var taken = c.Holds;
            html.Append($"<li{(taken == null ? "" : " class=\"taken\"")}><div><strong>{H(c.Merchant ?? "Ukendt butik")} · {(c.Total is { } total ? Shell.Amount(total) : "—")} kr.</strong>")
                .Append($"<small>{(c.Date is { } date ? Shell.Full(date) : "Uden dato")} · {H(c.FileName)}</small>")
                .Append(taken == null ? "" : $"<small class=\"warn\">Allerede matchet med {H(Text(taken))}</small>")
                .Append($"</div><div class=\"actions\"><button type=\"button\" data-receipt=\"{c.Id}\" data-revision=\"{c.Revision}\"")
                .Append(taken == null ? " data-op" : $" data-consequence=\"{H($"Posteringen {Text(taken)} mister sin kvittering og bliver ikke matchet automatisk igen.")}\"")
                .Append($" aria-label=\"{(taken == null ? "Match med " : "Flyt matchet til ")}{H(c.FileName)}\">{(taken == null ? "Match" : "Flyt hertil")}</button></div></li>");
        }
        return html.Append("</ul>").ToString();
    }

    public static async Task<(string Html, int Status)> Postings(IDbContextFactory<AlfredDb> factory, long accountId,
        IQueryCollection query, CancellationToken ct, ReceiptPipeline pipeline)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(a => a.AccountId == accountId, ct);
        if (account == null) return ("<p class=notice>Kontoen findes ikke.</p><a class=button href='/konti'>← Alle konti</a>", 404);
        var connection = await db.SourceConnections.AsNoTracking().SingleOrDefaultAsync(c => c.ConnectionId == account.ConnectionId, ct);

        var errors = new List<string>();
        string Value(string key) => query[key].ToString().Trim();
        DateOnly? Date(string key)
        {
            if (Value(key).Length == 0) return null;
            if (DateOnly.TryParseExact(Value(key), "dd-MM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date;
            errors.Add("Angiv en gyldig dato, fx 19-12-2026.");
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
                && decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, Shell.Danish, out var amount)) return amount;
            errors.Add("Brug beløb uden fortegn, fx 1.250,50.");
            return null;
        }
        DateOnly? from = Date("from"), to = Date("to");
        decimal? min = Amount("min"), max = Amount("max");
        if (from > to) errors.Add("Fra-datoen må ikke ligge efter til-datoen.");
        if (min > max) errors.Add("Minimumsbeløbet må ikke overstige maksimumsbeløbet.");
        var type = Value("type");
        var search = Value("q");
        var path = $"/konti/{account.AccountId}";

        var html = new StringBuilder(Total(account.DisplayName, account.Number, account.Balance, account.Currency));
        if (connection != null && BankStore.NeedsRenewal(connection, DateTime.UtcNow))
            html.Append($"<div class=notice role=status>Samtykket er udløbet. Posteringerne opdateres ikke. {RenewLink}</div>");
        var missing = new List<string>();
        if (account.HistoryShort) missing.Add("Historikken kan være ufuldstændig.");
        if (account.SkippedRows > 0) missing.Add($"Mindst {account.SkippedRows} {(account.SkippedRows == 1 ? "postering" : "posteringer")} kunne ikke læses og mangler i listen.");
        if (missing.Count > 0) html.Append($"<div class=notice role=status>{string.Join(" ", missing)} Forny samtykke for at hente posteringerne igen. ")
            .Append(connection == null ? "" : RenewLink).Append("</div>");

        string Field(string id, string name, string label, string attributes) =>
            $"<label>{label}<input id=\"{id}\" name=\"{name}\" value=\"{H(Value(name))}\" {attributes} autocomplete=\"off\"></label>";
        string Option(string value, string label) => $"<option value=\"{value}\"{(type == value ? " selected" : "")}>{label}</option>";
        const string day = "type=\"text\" placeholder=\"dd-mm-åååå\" maxlength=\"10\"";
        // What narrows the list is named while the box is closed.
        var active = new[]
        {
            search.Length > 0 ? $"”{search}”" : "", type == "in" ? "Indbetalinger" : type == "out" ? "Udbetalinger" : "",
            Value("from").Length > 0 ? "fra " + Value("from") : "", Value("to").Length > 0 ? "til " + Value("to") : "",
            Value("min").Length > 0 ? $"min. {Value("min")} kr." : "", Value("max").Length > 0 ? $"maks. {Value("max")} kr." : ""
        }.Where(text => text.Length > 0).ToList();
        html.Append("<div class=\"ledger\" id=\"filter-box\"><div class=\"filter-head\"><h2><button type=\"button\" id=\"filter-toggle\" class=\"filter-toggle\" aria-expanded=\"false\" aria-controls=\"filter-body\">Søg og filtrér</button></h2>")
            .Append($"<small id=\"filter-summary\" class=\"filter-summary\" role=\"status\"{(active.Count == 0 ? " hidden" : "")}>{(active.Count == 0 ? "" : H("Filtre aktive: " + string.Join(" · ", active)))}</small></div>")
            .Append($"<p id=\"errors\" role=\"alert\">{string.Join(" ", errors.Distinct())}</p><div id=\"filter-body\" class=\"filter-body\" hidden>")
            .Append($"<form id=\"filters\" method=\"get\" action=\"{path}\"><div class=\"filters\">")
            .Append($"<input id=\"query\" name=\"q\" type=\"search\" value=\"{H(search)}\" aria-label=\"Søg i posteringer\" placeholder=\"Søg på navn eller kategori\">")
            .Append("<select id=\"flow\" name=\"type\" aria-label=\"Betalingsretning\">")
            .Append(Option("", "Alle posteringer")).Append(Option("in", "Indbetalinger")).Append(Option("out", "Udbetalinger"))
            .Append("</select></div><div class=\"ranges\">")
            .Append(Field("fromDate", "from", "Fra og med", day)).Append(Field("toDate", "to", "Til og med", day))
            .Append(Field("minimum", "min", "Min. beløb (kr.)", "inputmode=\"decimal\" placeholder=\"0,00\" aria-describedby=\"filter-note\""))
            .Append(Field("maximum", "max", "Maks. beløb (kr.)", "inputmode=\"decimal\" placeholder=\"1.000,00\" aria-describedby=\"filter-note\""))
            .Append("</div><small id=\"filter-note\">Angiv beløb uden fortegn. En udgift på −250 kr. tæller som 250 kr. Begge grænser er med.</small>")
            // Lets Enter send the form when the script does not run.
            .Append("<button class=\"sr-only\" tabindex=\"-1\">Søg</button>")
            .Append($"<a class=\"button\" id=\"reset\" href=\"{path}\">Nulstil filtre</a></form></div></div>")
            .Append("<div class=\"ledger listbox\" id=\"list-box\"><h2>Posteringer</h2><div id=\"results\"><div id=\"entries\" aria-live=\"polite\">");

        var pages = 1;
        var number = 1;
        if (errors.Count == 0)
        {
            var rows = db.Postings.AsNoTracking().Where(p => p.AccountId == account.AccountId);
            if (from != null) rows = rows.Where(p => p.BookingDate >= from);
            if (to != null) rows = rows.Where(p => p.BookingDate <= to);
            if (min != null) rows = rows.Where(p => Math.Abs(p.Amount) >= min);
            if (max != null) rows = rows.Where(p => Math.Abs(p.Amount) <= max);
            if (type == "in") rows = rows.Where(p => p.Amount > 0);
            if (type == "out") rows = rows.Where(p => p.Amount < 0);
            if (search.Length > 0) rows = rows.Where(p => p.Description.Contains(search));
            var count = await rows.CountAsync(ct);
            pages = Math.Max(1, (count + PageSize - 1) / PageSize);
            number = int.TryParse(Value("page"), out var requested) ? Math.Clamp(requested, 1, pages) : 1;
            var items = await rows.OrderByDescending(p => p.BookingDate).ThenByDescending(p => p.PostingId)
                .Skip((number - 1) * PageSize).Take(PageSize).ToListAsync(ct);
            if (count == 0) html.Append("Ingen matchende posteringer. Prøv en anden konto eller et andet filter.");
            else
            {
                var used = items.Where(p => p.CategoryId != null).Select(p => p.CategoryId!.Value).Distinct().ToList();
                var categories = await db.Categories.AsNoTracking().Where(c => used.Contains(c.CategoryId))
                    .ToDictionaryAsync(c => c.CategoryId, c => c.Name, ct);
                var receipts = await pipeline.Matched(items.Select(p => p.PostingId).ToList(), ct);
                html.Append("<ul>");
                for (var i = 0; i < items.Count; i++)
                {
                    var p = items[i];
                    // The colour changes at every second line, whatever the dates are.
                    html.Append(Entry(p.Description, p.BookingDate, p.Amount, account.Currency,
                        p.CategoryId is { } c ? categories.GetValueOrDefault(c, "") : "", p.PostingId, receipts.GetValueOrDefault(p.PostingId), i % 2 == 0));
                }
                html.Append("</ul>");
            }
        }
        html.Append("</div>");
        if (pages > 1)
        {
            string Link(int page, string label) => $"<a href=\"{path}{H(QueryString.Create(query.Where(q => q.Key != "page")
                .SelectMany(q => q.Value.Select(v => new KeyValuePair<string,string?>(q.Key, v)))).Add("page", page.ToString()).Value)}#list-box\">{label}</a>";
            html.Append("<div class=\"pager\">").Append(number > 1 ? Link(number - 1, "← Forrige side") : "<span></span>")
                .Append($"<span>Side {number} af {pages}</span>").Append(number < pages ? Link(number + 1, "Næste side →") : "<span></span>").Append("</div>");
        }
        html.Append("</div></div><dialog id=\"match-dialog\" aria-labelledby=\"match-title\"></dialog><a class=\"button\" id=\"home\" href=\"/\">← Tilbage til i dag</a>");
        return (html.ToString(), 200);
    }

    // Shown on the start page so an expiring consent is noticed without opening the accounts.
    public static async Task<string> HomeNotice(BankStore? store, CancellationToken ct)
    {
        if (store == null) return "";
        try
        {
            var now = DateTime.UtcNow;
            return string.Concat((await store.Connections(ct)).Select(c =>
                BankStore.NeedsRenewal(c, now) ? $"<div class=notice role=alert id=home-notice>{H(c.Name)}: Samtykket er udløbet. {RenewLink}</div>"
                : BankStore.ExpiresSoon(c, now) ? $"<div class=notice role=status id=home-notice>{H(c.Name)}: Samtykket udløber snart. {RenewLink}</div>" : ""));
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return "<div class=notice role=status>Bankstatus kunne ikke hentes.</div>";
        }
    }

    // The bank connection on the settings page.
    public static string Connections(IEnumerable<SourceConnection> connections)
    {
        var now = DateTime.UtcNow;
        return string.Concat(connections.Select(c =>
            $"<p>{H(c.Name)} · " + (c.LastSuccessUtc is { } last ? $"Senest opdateret {Moment(last)}." : "Endnu ikke opdateret.")
            + (!BankStore.NeedsRenewal(c, now) && c.ConsentUntilUtc is { } until ? $" Samtykke til {Day(until)}." : "")
            + (BankStore.NeedsRenewal(c, now) ? " Samtykket er udløbet." : "") + "</p>" + Renew(c)));
    }
}
