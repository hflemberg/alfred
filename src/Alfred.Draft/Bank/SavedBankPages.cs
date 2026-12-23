using System.Globalization;
using System.Text;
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

    public static string Renew(SourceConnection c) =>
        $"<form method=post action='/konti/connect'><input type=hidden name=bank value='{H(c.Name)}'><button>Forny samtykke</button></form>";

    static string Notice(SourceConnection c, DateTime now)
    {
        if (BankStore.NeedsRenewal(c, now))
            return $"<div class=notice role=alert>{H(c.Name)}: Samtykket er udløbet. Gemte data vises, men opdateres ikke.{Renew(c)}</div>";
        var text = "";
        if (BankStore.ExpiresSoon(c, now))
            text += $"<div class=notice role=status>{H(c.Name)}: Samtykket udløber {Day(c.ConsentUntilUtc!.Value)}.{Renew(c)}</div>";
        if (c.LeaseUntilUtc > now)
            text += $"<div class=notice role=status>{H(c.Name)}: Posteringer hentes. Opdatér siden om lidt.</div>";
        if (c.Status == BankStore.Failed)
            text += $"<div class=notice role=status>{H(c.Name)}: Seneste opdatering mislykkedes. Viser gemte data.</div>";
        return text;
    }

    // The list of the design: the sort control, one box per group and one row per account.
    public static string Overview(string notices, IEnumerable<(string Name, string Rows, string Total, long? Id)> groups, bool sortable,
        string connect, bool editable = false)
    {
        var html = new StringBuilder(notices)
            .Append($"<div id=\"tools\"><button id=\"sort\" aria-pressed=\"false\"{(sortable ? "" : " disabled")}>Ændr rækkefølge</button>")
            .Append(editable ? "<a class=\"button\" id=\"edit\" href=\"/konti/rediger\">Navne og grupper</a>" : "")
            .Append("<small id=\"notice\" role=\"status\"></small></div>")
            .Append("<div id=\"accounts\" role=\"group\" aria-label=\"Kontosaldi i danske kroner\">");
        var number = 0;
        foreach (var (name, rows, total, id) in groups)
            html.Append($"<h2{(id == null ? "" : $" data-group=\"{id}\"")}><span id=\"group-{++number}\">{H(name)}</span>{(total.Length == 0 ? "" : $"<small>{total}</small>")}</h2>")
                .Append($"<div class=\"account-group\" role=\"group\" aria-labelledby=\"group-{number}\" data-name=\"{H(name)}\">{rows}</div>");
        return html.Append("</div>").Append(connect).Append("<a class=\"button\" id=\"home\" href=\"/\">← Tilbage til i dag</a>").ToString();
    }

    public static async Task<string> Accounts(IDbContextFactory<AlfredDb> factory, List<SourceConnection> connections,
        string connect, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var accounts = await db.Accounts.AsNoTracking().OrderBy(a => a.Position).ThenBy(a => a.AccountId).ToListAsync(ct);
        var groups = await db.AccountGroups.AsNoTracking().OrderBy(g => g.Position).ThenBy(g => g.AccountGroupId).ToListAsync(ct);
        var now = DateTime.UtcNow;
        string Row(Account a)
        {
            var balance = a.Balance is { } value ? Shell.Money(value, a.Currency) : "—";
            // Only a booked balance goes unmarked.
            var kind = a.Balance != null && a.BalanceType is not ("CLBD" or "ITBD")
                ? $" title=\"Saldotype {H(a.BalanceType)}, ikke bogført saldo\"" : "";
            return $"<a href=\"/konti/{a.AccountId}\" data-id=\"{a.AccountId}\" data-name=\"{H(a.DisplayName)}\">{Icon(a.DisplayName)}{H(a.DisplayName)}<span{kind}>{balance}</span></a>";
        }
        // Empty groups are only shown while editing, except the default one of a list without accounts.
        var rows = groups.Where(g => accounts.Count == 0 ? g.AccountGroupId == AccountGroup.DefaultId : accounts.Any(a => a.AccountGroupId == g.AccountGroupId))
            .Select(g => (Group: g, Members: accounts.Where(a => a.AccountGroupId == g.AccountGroupId).ToList()))
            .Select(g => (g.Group.Name, string.Concat(g.Members.Select(Row)), Sum(g.Members), (long?)g.Group.AccountGroupId));
        return Overview(string.Concat(connections.Select(c => Notice(c, now))), rows, accounts.Count > 1, connect, accounts.Count > 0);
    }

    // What the group holds, per currency. A balance that is not known leaves the sum unknown, never smaller.
    static string Sum(List<Account> accounts) => string.Join(" · ", accounts.GroupBy(a => a.Currency)
        .Select(g => g.Any(a => a.Balance == null) ? "—" : Shell.Money(g.Sum(a => a.Balance!.Value), g.Key)));

    // The new order of one group. Every other account keeps its place.
    public static async Task<bool> Reorder(IDbContextFactory<AlfredDb> factory, IReadOnlyList<long> order, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var accounts = await db.Accounts.OrderBy(a => a.Position).ThenBy(a => a.AccountId).ToListAsync(ct);
        var moved = order.Select(id => accounts.SingleOrDefault(a => a.AccountId == id)).ToList();
        if (moved.Count == 0 || order.Distinct().Count() != order.Count || moved.Any(a => a == null)
            || moved.Select(a => a!.AccountGroupId).Distinct().Count() != 1) return false;
        var next = 0;
        var result = accounts.Select(a => moved.Contains(a) ? moved[next++]! : a).ToList();
        for (var i = 0; i < result.Count; i++) result[i].Position = i;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public static string Entry(string name, DateOnly date, string account, decimal amount, string? currency, string? method)
    {
        var shown = date.ToString(date.Year == Shell.Now.Year ? "d. MMM" : "d. MMM yyyy", Shell.Danish);
        var code = currency is null or "DKK" ? "" : " " + H(currency);
        return $"<details{(amount > 0 ? " class=\"credit\"" : "")}><summary><span>{H(name)}<small>{shown} · {H(account)}</small></span>"
            + $"<div class=\"amount\">{(amount > 0 ? "+" : "")}{Shell.Number(amount)}{code}</div></summary>"
            + $"<p>{H(account)}{(method == null ? "" : " · " + H(method))} · Bogført {date.ToString("d. MMM yyyy", Shell.Danish)}</p></details>";
    }

    public static string Total(string name, string balance) =>
        $"<a class=\"button\" id=\"back\" href=\"/konti\">← Alle konti</a><div id=\"total\">{H(name)}<strong>{balance}</strong></div>";

    public static async Task<(string Html, int Status)> Postings(IDbContextFactory<AlfredDb> factory, long accountId,
        IQueryCollection query, CancellationToken ct)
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

        var html = new StringBuilder(Total(account.DisplayName, account.Balance is { } balance ? Shell.Money(balance, account.Currency) : "—"));
        if (connection != null && BankStore.NeedsRenewal(connection, DateTime.UtcNow))
            html.Append("<div class=notice role=status>Samtykket er udløbet. Posteringerne opdateres ikke.</div>");
        var missing = new List<string>();
        if (account.HistoryShort) missing.Add("Historikken kan være ufuldstændig.");
        if (account.SkippedRows > 0) missing.Add($"Mindst {account.SkippedRows} {(account.SkippedRows == 1 ? "postering" : "posteringer")} kunne ikke læses og mangler i listen.");
        if (missing.Count > 0) html.Append($"<div class=notice role=status>{string.Join(" ", missing)} Forny samtykke for at hente posteringerne igen.")
            .Append(connection == null ? "" : Renew(connection)).Append("</div>");

        string Field(string id, string name, string label, string attributes) =>
            $"<label>{label}<input id=\"{id}\" name=\"{name}\" value=\"{H(Value(name))}\" {attributes} autocomplete=\"off\"></label>";
        string Option(string value, string label) => $"<option value=\"{value}\"{(type == value ? " selected" : "")}>{label}</option>";
        const string day = "type=\"text\" placeholder=\"dd-mm-åååå\" maxlength=\"10\"";
        html.Append($"<div class=\"ledger\"><div class=\"row\"><h2>Seneste posteringer</h2><small>{(account.Currency == "DKK" ? "kr." : H(account.Currency))}</small></div>")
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
            .Append($"<a class=\"button\" id=\"reset\" href=\"{path}\">Nulstil filtre</a></form><div id=\"results\">")
            .Append($"<p id=\"errors\" role=\"alert\">{string.Join(" ", errors.Distinct())}</p><div id=\"entries\" aria-live=\"polite\">");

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
            foreach (var p in items)
                html.Append(Entry(p.Description, p.BookingDate, account.DisplayName, p.Amount, account.Currency, p.PaymentMethod));
        }
        html.Append("</div>");
        if (pages > 1)
        {
            string Link(int page, string label) => $"<a href=\"{path}{H(QueryString.Create(query.Where(q => q.Key != "page")
                .SelectMany(q => q.Value.Select(v => new KeyValuePair<string,string?>(q.Key, v)))).Add("page", page.ToString()).Value)}\">{label}</a>";
            html.Append("<div class=\"pager\">").Append(number > 1 ? Link(number - 1, "← Forrige side") : "<span></span>")
                .Append($"<span>Side {number} af {pages}</span>").Append(number < pages ? Link(number + 1, "Næste side →") : "<span></span>").Append("</div>");
        }
        html.Append("</div></div><a class=\"button\" id=\"home\" href=\"/\">← Tilbage til i dag</a>");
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
                BankStore.NeedsRenewal(c, now) ? $"<p class=notice role=alert>{H(c.Name)}: Samtykket er udløbet. <a href='/konti'>Forny samtykke</a></p>"
                : BankStore.ExpiresSoon(c, now) ? $"<p class=notice role=status>{H(c.Name)}: Samtykket udløber snart. <a href='/konti'>Forny samtykke</a></p>" : ""));
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return "<p class=notice role=status>Bankstatus kunne ikke hentes.</p>";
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
