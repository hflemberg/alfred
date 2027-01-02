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
    static readonly int[] PageSizes = [10, 25, 50, 100];
    public const string SizeCookie = "alfred-page-size";
    // How many postings the owner wants on a page, remembered in the browser.
    public static int Size(HttpRequest request) =>
        int.TryParse(request.Cookies[SizeCookie], out var size) && PageSizes.Contains(size) ? size : PageSize;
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

    // What the owner's "Opdater" came to, for one bank.
    static string Outcome(SourceConnection c, Refreshed outcome)
    {
        var (role, text) = outcome switch
        {
            Refreshed.Done => ("status", "Opdateret med de nyeste data fra banken."),
            Refreshed.Recent => ("status", "Blev opdateret for under et minut siden. Vent lidt, før du prøver igen."),
            Refreshed.Running => ("status", "Posteringer hentes stadig. Opdatér siden om lidt."),
            Refreshed.Limited => ("alert", "Banken tillader ikke flere opdateringer lige nu. Prøv igen senere. Viser gemte data."),
            Refreshed.Refused => ("alert", "Banken afviste opdateringen. Prøv igen senere. Viser gemte data."),
            Refreshed.Expired => ("alert", "Samtykket er udløbet. Forny det for at hente nye data."),
            _ => ("alert", "Opdateringen mislykkedes. Prøv igen om lidt. Viser gemte data.")
        };
        return $"<div class=notice role={role}>{H(c.Name)}: {text}{(outcome == Refreshed.Expired ? Renew(c) : "")}</div>";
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
        CancellationToken ct, Dictionary<long,Refreshed>? outcomes = null)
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
        // An answer to "Opdater" replaces what the list would say about that bank anyway, except after success.
        var notices = string.Concat(connections.Select(c => outcomes == null || !outcomes.TryGetValue(c.ConnectionId, out var outcome)
            ? Notice(c, now) : Outcome(c, outcome) + (outcome == Refreshed.Done ? Notice(c, now) : "")));
        return Overview(notices, rows, editor, connections.Count == 0 ? ConnectLink : "");
    }

    static string PostingText(Posting p, string? currency) =>
        $"{p.Description} {Shell.Short(p.BookingDate)} {Shell.Signed(p.Amount)} {Shell.Unit(currency)}";

    // The facts of what is set show beside the tag while the pointer or the keyboard is on it.
    static string Tag(string kind, long posting, bool set, string label, string name, (string Name, string Value)[]? facts = null) =>
        $"<button type=\"button\" class=\"state {(set ? "matched" : "none")}\" data-{kind}=\"{posting}\""
        + (facts == null ? "" : $" data-facts=\"{H(JsonSerializer.Serialize(facts.Select(f => new[] { f.Name, f.Value })))}\"")
        + $" aria-haspopup=\"dialog\" aria-label=\"{H(label)}\">{(set ? "✓" : "+")} {name}</button>";

    static string CategoryTag(Posting p, string category, string text)
    {
        var label = category.Length > 0 ? $"Kategori {category}{(p.ManualCategory ? ", valgt af dig" : "")}. Skift for {text}"
            : p.ManualCategory ? $"Ingen kategori, valgt af dig. Skift for {text}" : $"Vælg kategori for {text}";
        return $"<button type=\"button\" class=\"state {(category.Length > 0 ? "matched" : "none")} category{(p.ManualCategory ? " manual" : "")}\" data-category=\"{p.PostingId}\" aria-haspopup=\"dialog\" aria-label=\"{H(label)}\">{(category.Length > 0 ? H(category) : "+ Kategori")}</button>";
    }

    // The posting a line is linked to, with its account.
    sealed record Linked(Posting Posting, string? Currency, string Account);

    // One line of the postings box. With a receipt the comment is the receipt's, stored once.
    static string Entry(Posting p, string? currency, string category, ReceiptSummary? receipt, Linked? other, bool band)
    {
        var code = currency?.Trim() is null or "DKK" ? "" : " " + H(currency);
        var text = PostingText(p, currency);
        var linked = other == null ? null : PostingText(other.Posting, other.Currency);
        var link = Tag("link", p.PostingId, linked != null,
            linked == null ? $"Link posteringen {text}" : $"Linket med {linked}. Vis linket fra {text}", "Link",
            other == null ? null : [("Dato", Shell.Full(other.Posting.BookingDate)), ("Tekst", other.Posting.Description), ("Konto", other.Account)]);
        var button = Tag("tx", p.PostingId, receipt != null,
            (receipt == null ? "Tilknyt kvittering til " : $"Matchet med kvittering {receipt.FileName}: ") + text, "Kvittering",
            receipt == null ? null : [("Butik", receipt.Merchant ?? "—"), ("Dato", receipt.Date is { } day ? Shell.Full(day) : "Uden dato"),
                ("Beløb", receipt.ShownTotal is { } total ? Money(total, receipt.Currency) : "—")]);
        var comment = receipt == null ? p.Comment : receipt.Comment;
        var note = $"<span class=\"note\"><button type=\"button\" data-note=\"{p.PostingId}\""
            + (receipt == null ? "" : $" data-receipt=\"{receipt.Id}\" data-revision=\"{receipt.Revision}\"")
            + (comment == null ? "" : $" class=\"filled\" data-comment=\"{H(comment)}\"")
            + $" aria-haspopup=\"dialog\" aria-expanded=\"false\" aria-label=\"{H((comment == null ? "Tilføj kommentar til " : "Kommentar til ") + text)}\" data-text=\"{H(text)}\">"
            + "<svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"M4 4H20V16H10L5 20V16H4Z\"/></svg></button></span>";
        return $"<li class=\"tx listrow{(band ? " band" : "")}\" id=\"tx-{p.PostingId}\">"
            + $"<span class=\"name\">{H(p.Description)}</span><span class=\"meta\">{CategoryTag(p, category, text)}</span>"
            + $"<span class=\"status\">{link}{button}</span>{note}"
            + $"<span class=\"amount {(p.Amount > 0 ? "pos" : "neg")}\">{Shell.Signed(p.Amount)}{code}</span></li>";
    }

    public static string Total(string name, string? number, decimal? balance, string? currency) =>
        $"<a class=\"button\" id=\"back\" href=\"/konti\">← Alle konti</a><div id=\"total\"><div>{H(name)}"
        + (number == null ? "" : $"<small class=\"number\">{H(number)}</small>")
        + $"</div><strong>{(balance is { } value ? $"{H(Shell.Unit(currency))} {Shell.Amount(value)}" : "—")}</strong></div>";

    // The account page, at the page of the list that holds this posting.
    public static async Task<string?> Address(IDbContextFactory<AlfredDb> factory, long postingId, string tag, CancellationToken ct,
        int size = PageSize)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var posting = await db.Postings.AsNoTracking().SingleOrDefaultAsync(p => p.PostingId == postingId, ct);
        if (posting == null) return null;
        var before = await db.Postings.CountAsync(p => p.AccountId == posting.AccountId && (p.BookingDate > posting.BookingDate
            || p.BookingDate == posting.BookingDate && p.PostingId > postingId), ct);
        var page = before / size + 1;
        return $"/konti/{posting.AccountId}" + (page > 1 ? $"?page={page}" : "") + $"#show-{tag}-{postingId}";
    }

    static string Money(decimal? total, string? currency) => (total is { } t ? Shell.Amount(t) : "—") + " " + Shell.Unit(currency);

    // One receipt in the popup's table. The row is chosen as a whole.
    static string Choice(ReceiptChoice r)
    {
        var name = r.Merchant ?? "Ukendt butik";
        var date = r.Date is { } day ? Shell.Weekday(day) : "Uden dato";
        var amount = r.Total is not { } total ? "—" : (r.Currency ?? "DKK") == "DKK" ? Shell.Amount(total) : Money(total, r.Currency);
        var label = $"Vælg {date}, {name}, {(r.Total == null ? "" : Money(r.Total, r.Currency))}, {r.FileName}";
        return $"<tr><td class=\"date\"><button type=\"button\" aria-label=\"{H(label)}\" data-op data-receipt=\"{r.Id}\" data-revision=\"{r.Revision}\">{H(date)}</button></td>"
            + $"<td class=\"what\">{H(name)}</td><td class=\"amount\">{H(amount)}</td></tr>";
    }

    static string Choices(IEnumerable<ReceiptChoice> receipts) =>
        "<table class=\"choose\"><thead><tr><th scope=\"col\">Dato</th><th scope=\"col\">Butik</th><th scope=\"col\" class=\"amount\">Beløb</th></tr></thead><tbody>"
        + string.Concat(receipts.Select(Choice)) + "</tbody></table>";

    static string DialogHead(string title) =>
        $"<div class=\"row\"><h2 id=\"match-title\">{title}</h2><button type=\"button\" class=\"close\" autofocus>Luk</button></div>";

    // The filters of a popup's list, over the part that scrolls and is read again when one of them changes.
    public static string Browse(string filters, string found, bool pairs = false) =>
        $"<div class=\"choose-filters{(pairs ? " pairs" : "")}\">{filters}<button type=\"button\" class=\"filter-reset\">Nulstil filtre</button></div>"
        + $"<div class=\"found\" id=\"found\">{found}</div>";

    // An amount interval as a popup sends it. Either end may be left empty, and the sign does not count.
    public sealed record Range(string Min, string Max, string Error, decimal? From, decimal? To)
    {
        public bool Set => From != null || To != null;
        public bool Holds(decimal amount) => (From == null || Math.Abs(amount) >= From) && (To == null || Math.Abs(amount) <= To);
        public string Fields(string unit = "") => Amount("Min. beløb" + unit, "min", Min, "0,00") + Amount("Maks. beløb" + unit, "max", Max, "1.000,00");
        static string Amount(string label, string name, string value, string placeholder) =>
            $"<label class=\"choose-account\">{label}<input name=\"{name}\" value=\"{H(value)}\" inputmode=\"decimal\" placeholder=\"{placeholder}\" autocomplete=\"off\"></label>";
    }

    const string BadAmount = "Brug beløb uden fortegn, fx 1.250,50.", BadRange = "Minimumsbeløbet må ikke overstige maksimumsbeløbet.";

    public static Range Amounts(string? min, string? max)
    {
        var fine = Unsigned(min, out var from);
        fine &= Unsigned(max, out var to);
        return new(min ?? "", max ?? "", !fine ? BadAmount : from > to ? BadRange : "", from, to);
    }

    static bool Unsigned(string? raw, out decimal? amount)
    {
        amount = null;
        var text = raw?.Trim() ?? "";
        if (text.Length == 0) return true;
        // One or two digits after a lone point cannot be a thousands group, so read it as a decimal.
        if (Regex.IsMatch(text, @"^\d+\.\d{1,2}$")) text = text.Replace('.', ',');
        // Any other misplaced point is rejected rather than silently dropped.
        if (!Regex.IsMatch(text, @"^(\d{1,3}(\.\d{3})+|\d*)(,\d*)?$")
            || !decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands, Shell.Danish, out var value)) return false;
        amount = value;
        return true;
    }

    const string CalendarIcon = "<svg viewBox=\"0 0 24 24\" aria-hidden=\"true\"><path d=\"M4 5H20V21H4ZM4 10H20M8 3V7M16 3V7\"/></svg>";

    // A date is typed, or picked in the calendar beside the field.
    public static string DateInput(string attributes, string calendar) => $"<span class=\"date-field\"><input {attributes} type=\"text\" placeholder=\"dd-mm-åååå\" maxlength=\"10\" autocomplete=\"off\">"
        + $"<span class=\"pick\">{CalendarIcon}<input type=\"date\" class=\"native-date\" aria-label=\"Vælg {calendar}-dato i kalender\"></span></span>";

    public static string DateField(string label, string name, string? value, string calendar) =>
        $"<label class=\"choose-account\">{label}{DateInput($"name=\"{name}\" value=\"{H(value ?? "")}\"", calendar)}</label>";

    // A date interval as a popup sends it. Either end may be left empty.
    public sealed record Span(string Error, DateOnly? From, DateOnly? To)
    {
        public bool Holds(DateOnly day) => (From == null || day >= From) && (To == null || day <= To);
    }

    public static Span Days(string? from, string? to)
    {
        var bad = false;
        DateOnly? Read(string? raw)
        {
            var text = raw?.Trim() ?? "";
            if (text.Length == 0) return null;
            if (DateOnly.TryParseExact(text, "dd-MM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return day;
            bad = true;
            return null;
        }
        var (start, end) = (Read(from), Read(to));
        return new(bad ? "Angiv en gyldig dato, fx 19-12-2026." : start > end ? "Fra-datoen må ikke ligge efter til-datoen." : "", start, end);
    }

    // The field that finds a currency by its code or name. The script fills the list; the hidden input holds the code.
    public static string Currency(string id, string kind, string? name) =>
        $"<div class=\"{kind}\"><label for=\"{id}\">Valuta</label><input id=\"{id}\" role=\"combobox\" aria-autocomplete=\"list\" aria-expanded=\"false\" aria-controls=\"{id}-list\" autocomplete=\"off\" value=\"Alle\">"
        + $"<ul id=\"{id}-list\" role=\"listbox\" aria-label=\"Valuta\" hidden></ul>"
        + (name == null ? "" : $"<input type=\"hidden\" name=\"{name}\">") + "</div>";

    public static string Picker(string label, string name, IEnumerable<(string Value, string Label)> options, string? chosen) =>
        $"<label class=\"choose-account\">{label}<select name=\"{name}\">"
        + string.Concat(options.Select(o => $"<option value=\"{o.Value}\"{(o.Value == (chosen ?? "") ? " selected" : "")}>{H(o.Label)}</option>"))
        + "</select></label>";

    public static string Flow(string all, string? type) =>
        Picker("Vis", "type", [("", all), ("in", "Indbetalinger"), ("out", "Udbetalinger")], type is "in" or "out" ? type : "");

    public static string Search(string label, string placeholder, string? q) =>
        $"<label class=\"choose-account\">{label}<input type=\"search\" name=\"q\" placeholder=\"{placeholder}\" value=\"{H(q ?? "")}\" autocomplete=\"off\"></label>";

    public static bool Found(string? q, params string[] texts) =>
        string.IsNullOrWhiteSpace(q) || Shell.Danish.CompareInfo.IndexOf(string.Join(' ', texts), q.Trim(), CompareOptions.IgnoreCase) >= 0;

    // The design's dialog for one posting's link: the other posting, or the ones of an account that can be linked.
    public static async Task<string?> LinkDialog(IDbContextFactory<AlfredDb> factory, long postingId, long? accountId, string? type,
        string? q, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var posting = await db.Postings.AsNoTracking().SingleOrDefaultAsync(p => p.PostingId == postingId, ct);
        if (posting == null) return null;
        var accounts = await db.Accounts.AsNoTracking().OrderBy(a => a.Position).ThenBy(a => a.AccountId).ToListAsync(ct);

        // With an account named, the rows show the linked posting. Without, they are choices.
        string Table(IEnumerable<Posting> rows, Account? shown)
        {
            var html = new StringBuilder($"<table class=\"choose{(shown == null ? " single" : "")}\"><thead><tr><th scope=\"col\">Dato</th><th scope=\"col\">Tekst</th>")
                .Append(shown == null ? "" : "<th scope=\"col\">Konto</th>").Append("<th scope=\"col\" class=\"amount\">Beløb</th></tr></thead><tbody>");
            foreach (var row in rows)
            {
                var account = accounts.First(a => a.AccountId == row.AccountId);
                var day = Shell.Weekday(row.BookingDate);
                var label = $"{(shown == null ? "Vælg " : "Valgt: ")}{day}, {row.Description}, {account.DisplayName}, {Shell.Signed(row.Amount)} {Shell.Unit(account.Currency)}";
                var code = account.Currency?.Trim() is null or "DKK" ? "" : " " + account.Currency;
                html.Append($"<tr{(shown == null ? "" : " class=\"current\" aria-current=\"true\"")}><td class=\"date\"><button type=\"button\" aria-label=\"{H(label)}\"")
                    .Append(shown == null ? $" data-op data-other=\"{row.PostingId}\"" : "")
                    .Append($">{H(day)}</button></td><td class=\"what\">{H(row.Description)}</td>")
                    .Append(shown == null ? "" : $"<td class=\"account\">{H(shown.DisplayName)}<small>✓ Valgt</small></td>")
                    .Append($"<td class=\"amount {(row.Amount > 0 ? "pos" : "neg")}\">{H(Shell.Signed(row.Amount) + code)}</td></tr>");
            }
            return html.Append("</tbody></table>").ToString();
        }

        if (posting.LinkedPostingId is { } linkedId)
        {
            var other = await db.Postings.AsNoTracking().SingleAsync(p => p.PostingId == linkedId, ct);
            return DialogHead("Linket postering") + Table([other], accounts.First(a => a.AccountId == other.AccountId))
                + $"<p class=\"matched-actions\"><a href=\"/konti/postings/{linkedId}?tag=link\" data-go=\"{linkedId}\">Gå til posteringen</a>"
                + "<button type=\"button\" class=\"unlink\" data-op>Fjern link</button></p>";
        }

        var chosen = accounts.Any(a => a.AccountId == accountId) ? accountId!.Value : posting.AccountId;
        var free = db.Postings.AsNoTracking().Where(p => p.AccountId == chosen && p.PostingId != postingId && p.LinkedPostingId == null);
        if (type == "in") free = free.Where(p => p.Amount > 0);
        if (type == "out") free = free.Where(p => p.Amount < 0);
        var items = await free.OrderByDescending(p => p.BookingDate).ThenByDescending(p => p.PostingId).ToListAsync(ct);
        items = items.Where(p => Found(q, Shell.Weekday(p.BookingDate), p.Description, Shell.Signed(p.Amount),
            Shell.Amount(Math.Abs(p.Amount)))).ToList();
        return DialogHead("Tilknyt postering") + Browse(
            Picker("Konto", "account", accounts.Select(a => (a.AccountId.ToString(), a.DisplayName)), chosen.ToString())
                + Flow("Alle posteringer", type) + Search("Søg", "Tekst eller beløb", q),
            items.Count > 0 ? Table(items, null)
                : "<p>" + (!string.IsNullOrWhiteSpace(q) ? "Ingen ledige posteringer matcher søgningen."
                    : type == "in" ? "Ingen indbetalinger at vælge på kontoen." : type == "out" ? "Ingen udbetalinger at vælge på kontoen."
                    : "Ingen ledige posteringer på kontoen.") + "</p>");
    }

    // The attached receipt is all the popup shows: its pictures, one at a time, and the way to remove it.
    static string Attached(ReceiptChoice linked, IReadOnlyList<ReceiptRow> files)
    {
        var many = files.Count > 1;
        var html = new StringBuilder(DialogHead("Kvittering til posteringen")).Append("<div class=\"attached\">");
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            html.Append($"<figure{(i == 0 ? "" : " hidden")}>").Append(many ? $"<figcaption>{i + 1}. {H(file.FileName)}</figcaption>" : "")
                .Append("<div class=\"picture-frame\">").Append(file.Document ? ReceiptPages.Pdf(file)
                    : $"<img src=\"/kvitteringer/billeder/{file.Id}?size=view&amp;v={file.Picture}\" alt=\"{H(file.FileName)}\">")
                .Append("</div></figure>");
        }
        if (many) html.Append("<div class=\"shot-nav\"><button type=\"button\" data-turn=\"-1\" aria-label=\"Forrige billede\">‹</button>")
            .Append($"<span aria-live=\"polite\">1 af {files.Count}</span><button type=\"button\" data-turn=\"1\" aria-label=\"Næste billede\">›</button></div>");
        return html.Append($"</div><p class=\"matched-actions together\"><a class=\"button\" href=\"/kvitteringer/r/{linked.Id}?fra=konti\" data-open>Åbn kvittering</a><button type=\"button\" class=\"unlink\" data-op data-receipt=\"{linked.Id}\" data-revision=\"{linked.Revision}\">Fjern match</button></p>").ToString();
    }

    // The design's dialog for one posting: the receipt it has, or every receipt that is free.
    public static string MatchDialog(PostingMatch match, long postingId, string? type, string? q, string? min, string? max, string? currency)
    {
        if (match.Linked is { } linked) return Attached(linked, match.Files);
        var range = Amounts(min, max);
        var code = currency?.Trim().ToUpperInvariant() ?? "";
        // A receipt has no account. A total below zero is money back.
        var free = match.Free.Where(r => (type != "in" || r.Total < 0) && (type != "out" || r.Total > 0)
            && (!range.Set || (r.Total is { } total && range.Holds(total)))
            && (code.Length == 0 || (r.Currency?.Trim() ?? "DKK") == code)
            && Found(q, r.Merchant ?? "Ukendt butik", r.Date is { } day ? Shell.Weekday(day) : "Uden dato", r.Text)).ToList();
        var found = range.Error.Length > 0 ? $"<p class=\"line-error\">{range.Error}</p>"
            : (free.Count > 0 ? Choices(free)
                : "<p>" + (match.Free.Count > 0 ? "Ingen ledige kvitteringer matcher søgningen." : "Der er ingen ledige kvitteringer.") + "</p>");
        return DialogHead("Kvittering til posteringen")
            + Browse(Flow("Alle kvitteringer", type) + Search("Tekst", "Butik eller vare", q) + range.Fields()
                + Currency("popup-currency", "choose-account combo", "currency"), found, pairs: true);
    }

    // The design's dialog for one posting's category. Removing leaves it without one; automatic gives it to the rules.
    public static async Task<string?> CategoryDialog(IDbContextFactory<AlfredDb> factory, long postingId, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var posting = await db.Postings.AsNoTracking().SingleOrDefaultAsync(p => p.PostingId == postingId, ct);
        if (posting == null) return null;
        var account = await db.Accounts.AsNoTracking().SingleAsync(a => a.AccountId == posting.AccountId, ct);
        var names = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.CategoryId, c => c.Name, ct);
        var current = posting.CategoryId;
        var listed = SpendingCategories.Groups.Any(g => g.Items.Any(i => i.Id == current));
        var html = new StringBuilder($"<h2 id=\"match-title\">Kategori</h2><p>{H(PostingText(posting, account.Currency))}</p><form>")
            .Append($"<label class=\"choose-category\">Kategori<select name=\"category\" data-current=\"{current}\">");
        if (!listed) html.Append($"<option value=\"\" disabled selected>{H(current is { } other ? names.GetValueOrDefault(other, "") : "Vælg kategori")}</option>");
        foreach (var group in SpendingCategories.Groups)
            html.Append($"<optgroup label=\"{H(group.Name)}\">")
                .Append(string.Concat(group.Items.Select(i => $"<option value=\"{i.Id}\"{(i.Id == current ? " selected" : "")}>{H(i.Name)}</option>")))
                .Append("</optgroup>");
        html.Append("</select></label><p>Gælder kun denne postering. Dit valg bliver ikke overskrevet automatisk.</p>");
        var others = current == null ? "" : "<button type=\"button\" class=\"danger\" data-op data-set=\"\">Fjern kategori</button>";
        if (posting.ManualCategory)
        {
            var automatic = await Categorizer.Suggest(db, posting, ct) is { } id ? names.GetValueOrDefault(id, "ingen") : "ingen";
            others += $"<button type=\"button\" data-op data-set=\"auto\">Tilbage til automatisk ({H(automatic)})</button>";
        }
        if (others.Length > 0) html.Append($"<div class=\"other-actions\">{others}</div>");
        return html.Append("<div class=\"save-row\"><button type=\"button\" data-cancel autofocus>Annuller</button><button type=\"submit\" data-op>Gem</button></div></form>").ToString();
    }

    public static async Task<(string Html, int Status)> Postings(IDbContextFactory<AlfredDb> factory, long accountId,
        IQueryCollection query, CancellationToken ct, ReceiptPipeline pipeline, int size = PageSize)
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
        DateOnly? from = Date("from"), to = Date("to");
        var range = Amounts(Value("min"), Value("max"));
        decimal? min = range.From, max = range.To;
        if (from > to) errors.Add("Fra-datoen må ikke ligge efter til-datoen.");
        if (range.Error.Length > 0) errors.Add(range.Error);
        var type = Value("type");
        var search = Value("q");
        // Ticks come in pairs: without and with a receipt, a category, a link and a comment.
        (string Id, string Name, string Label)[] choices =
        [
            ("with-none", "without", "Kun uden kvittering"), ("with-receipt", "with", "Kun med kvittering"),
            ("without-category", "nocategory", "Kun uden kategori"), ("with-category", "category", "Kun med kategori"),
            ("without-link", "nolink", "Kun uden link"), ("with-link", "link", "Kun med link"),
            ("without-comment", "nocomment", "Kun uden kommentar"), ("with-comment", "comment", "Kun med kommentar")
        ];
        var ticked = choices.ToDictionary(c => c.Name, c => Value(c.Name) == "1");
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
        string Day(string id, string name, string label, string calendar) =>
            $"<label>{label}{DateInput($"id=\"{id}\" name=\"{name}\" value=\"{H(Value(name))}\"", calendar)}</label>";
        // What narrows the list is named while the box is closed.
        var active = new[]
        {
            search.Length > 0 ? $"”{search}”" : "", type == "in" ? "Indbetalinger" : type == "out" ? "Udbetalinger" : "",
            Value("from").Length > 0 ? "fra " + Value("from") : "", Value("to").Length > 0 ? "til " + Value("to") : "",
            Value("min").Length > 0 ? $"min. {Value("min")} kr." : "", Value("max").Length > 0 ? $"maks. {Value("max")} kr." : ""
        }.Concat(choices.Where(c => ticked[c.Name]).Select(c => c.Label)).Where(text => text.Length > 0).ToList();
        html.Append("<div class=\"ledger\" id=\"filter-box\"><div class=\"filter-head\"><h2><button type=\"button\" id=\"filter-toggle\" class=\"filter-toggle\" aria-expanded=\"false\" aria-controls=\"filter-body\">Søg og filtrér</button></h2>")
            .Append($"<small id=\"filter-summary\" class=\"filter-summary\" role=\"status\"{(active.Count == 0 ? " hidden" : "")}>{(active.Count == 0 ? "" : H("Filtre aktive: " + string.Join(" · ", active)))}</small></div>")
            .Append($"<p id=\"errors\" role=\"alert\">{string.Join(" ", errors.Distinct())}</p><div id=\"filter-body\" class=\"filter-body\" hidden>")
            .Append($"<form id=\"filters\" method=\"get\" action=\"{path}\"><div class=\"filters\">")
            .Append($"<input id=\"query\" name=\"q\" type=\"search\" value=\"{H(search)}\" aria-label=\"Søg i posteringer\" placeholder=\"Søg på navn eller kategori\">")
            .Append("<select id=\"flow\" name=\"type\" aria-label=\"Betalingsretning\">")
            .Append(Option("", "Alle posteringer")).Append(Option("in", "Indbetalinger")).Append(Option("out", "Udbetalinger"))
            .Append("</select></div><div class=\"ranges\">")
            .Append(Day("fromDate", "from", "Fra og med", "fra")).Append(Day("toDate", "to", "Til og med", "til"))
            .Append(Field("minimum", "min", "Min. beløb (kr.)", "inputmode=\"decimal\" placeholder=\"0,00\" aria-describedby=\"filter-note\""))
            .Append(Field("maximum", "max", "Maks. beløb (kr.)", "inputmode=\"decimal\" placeholder=\"1.000,00\" aria-describedby=\"filter-note\""))
            .Append("</div><small id=\"filter-note\">Angiv beløb uden fortegn. En udgift på −250 kr. tæller som 250 kr. Begge grænser er med.</small>")
            .Append("<div class=\"ticks\">")
            .Append(string.Concat(choices.Chunk(2).Zip(["Kvittering", "Kategori", "Link", "Kommentar"], (pair, topic) => $"<div role=\"group\" aria-label=\"{topic}\">"
                + string.Concat(pair.Select(c => $"<label><input type=\"checkbox\" id=\"{c.Id}\" name=\"{c.Name}\" value=\"1\"{(ticked[c.Name] ? " checked" : "")}>{c.Label}</label>")) + "</div>")))
            .Append("</div>")
            // Lets Enter send the form when the script does not run.
            .Append("<button class=\"sr-only\" tabindex=\"-1\">Søg</button>")
            .Append($"<a class=\"button\" id=\"reset\" href=\"{path}\">Nulstil filtre</a></form></div></div>")
            .Append("<div id=\"list-box\"><div id=\"results\"><div id=\"entries\" aria-live=\"polite\">");

        var pages = 1;
        var number = 1;
        var total = 0;
        if (errors.Count == 0)
        {
            var rows = db.Postings.AsNoTracking().Where(p => p.AccountId == account.AccountId);
            if (from != null) rows = rows.Where(p => p.BookingDate >= from);
            if (to != null) rows = rows.Where(p => p.BookingDate <= to);
            if (min != null) rows = rows.Where(p => Math.Abs(p.Amount) >= min);
            if (max != null) rows = rows.Where(p => Math.Abs(p.Amount) <= max);
            if (type == "in") rows = rows.Where(p => p.Amount > 0);
            if (type == "out") rows = rows.Where(p => p.Amount < 0);
            if (search.Length > 0)
            {
                var named = await db.Categories.AsNoTracking().Where(c => c.Name.Contains(search)).Select(c => c.CategoryId).ToListAsync(ct);
                rows = rows.Where(p => p.Description.Contains(search) || p.CategoryId != null && named.Contains(p.CategoryId.Value));
            }
            if (ticked["without"] || ticked["with"])
            {
                var matched = await pipeline.MatchedPostings(ct);
                if (ticked["without"]) rows = rows.Where(p => !matched.Contains(p.PostingId));
                if (ticked["with"]) rows = rows.Where(p => matched.Contains(p.PostingId));
            }
            if (ticked["nocategory"]) rows = rows.Where(p => p.CategoryId == null);
            if (ticked["category"]) rows = rows.Where(p => p.CategoryId != null);
            if (ticked["nolink"]) rows = rows.Where(p => p.LinkedPostingId == null);
            if (ticked["link"]) rows = rows.Where(p => p.LinkedPostingId != null);
            if (ticked["nocomment"] || ticked["comment"])
            {
                // A posting with a receipt has the receipt's comment.
                var commented = await pipeline.CommentedPostings(ct);
                if (ticked["nocomment"]) rows = rows.Where(p => p.Comment == null && !commented.Contains(p.PostingId));
                if (ticked["comment"]) rows = rows.Where(p => p.Comment != null || commented.Contains(p.PostingId));
            }
            var count = total = await rows.CountAsync(ct);
            pages = Math.Max(1, (count + size - 1) / size);
            number = int.TryParse(Value("page"), out var requested) ? Math.Clamp(requested, 1, pages) : 1;
            var items = await rows.OrderByDescending(p => p.BookingDate).ThenByDescending(p => p.PostingId)
                .Skip((number - 1) * size).Take(size).ToListAsync(ct);
            if (count == 0) html.Append("<div class=\"ledger listbox\"><p>Ingen matchende posteringer. Prøv en anden konto eller et andet filter.</p></div>");
            else
            {
                var used = items.Where(p => p.CategoryId != null).Select(p => p.CategoryId!.Value).Distinct().ToList();
                var categories = await db.Categories.AsNoTracking().Where(c => used.Contains(c.CategoryId))
                    .ToDictionaryAsync(c => c.CategoryId, c => c.Name, ct);
                var receipts = await pipeline.Matched(items.Select(p => p.PostingId).ToList(), ct);
                var others = items.Where(p => p.LinkedPostingId != null).Select(p => p.LinkedPostingId!.Value).ToList();
                var links = await (from p in db.Postings.AsNoTracking()
                    join a in db.Accounts on p.AccountId equals a.AccountId
                    where others.Contains(p.PostingId)
                    select new { Posting = p, Account = a }).ToDictionaryAsync(o => o.Posting.PostingId,
                        o => new Linked(o.Posting, o.Account.Currency, o.Account.DisplayName), ct);
                // One box per date. A date that runs over two pages heads both.
                foreach (var booked in items.GroupBy(p => p.BookingDate))
                {
                    var title = Shell.Weekday(booked.Key);
                    html.Append($"<div class=\"day\"><h2>{H(char.ToUpper(title[0], Shell.Danish) + title[1..])}</h2><div class=\"ledger listbox\"><ul>");
                    var lines = booked.ToList();
                    for (var i = 0; i < lines.Count; i++)
                    {
                        var p = lines[i];
                        // The colour changes at every second line and starts over under each date. A line alone is white.
                        var other = p.LinkedPostingId is { } l ? links.GetValueOrDefault(l) : null;
                        html.Append(Entry(p, account.Currency, p.CategoryId is { } c ? categories.GetValueOrDefault(c, "") : "",
                            receipts.GetValueOrDefault(p.PostingId), other,
                            lines.Count > 1 && i % 2 == 0));
                    }
                    html.Append("</ul></div></div>");
                }
            }
        }
        html.Append("</div>");
        // A list longer than the shortest page can be paged, and its page size changed.
        if (pages > 1 || total > PageSizes[0]) Pager(html, number, pages, size);
        html.Append("</div></div><dialog id=\"match-dialog\" aria-labelledby=\"match-title\"></dialog><a class=\"button\" id=\"home\" href=\"/\">← Tilbage til i dag</a>");
        return (html.ToString(), 200);
    }

    static void Pager(StringBuilder html, int number, int pages, int size)
    {
        string Turn(int to, string sign, string label) =>
            $"<button type=\"button\" data-page=\"{to}\" aria-label=\"{label}\"{(to < 1 || to > pages ? " disabled" : "")}>{sign}</button>";
        html.Append($"<div class=\"pager\" id=\"pager\" data-pages=\"{pages}\"><div class=\"turns\">{Turn(number - 1, "‹", "Forrige side")}")
            .Append($"<span class=\"jump\">Side<input value=\"{number}\" data-number=\"{number}\" inputmode=\"numeric\" autocomplete=\"off\" enterkeyhint=\"go\" aria-label=\"Gå til side\">af {pages}</span>")
            .Append($"{Turn(number + 1, "›", "Næste side")}</div><div class=\"sizes\" role=\"group\" aria-label=\"Posteringer pr. side\"><span>Pr. side</span>")
            .Append(string.Concat(PageSizes.Select(each => $"<button type=\"button\" data-size=\"{each}\" aria-pressed=\"{(each == size ? "true" : "false")}\">{each}</button>")))
            .Append("</div></div>");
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
            + "</p>" + Expiry(c, now) + Renew(c)));
    }

    // The end of the consent as the bank gave it.
    static string Expiry(SourceConnection c, DateTime now)
    {
        const string id = "bank-expiry";
        const string renew = "Fornyes her med «Forny samtykke».";
        if (BankStore.NeedsRenewal(c, now)) return Shell.Expiry(id, "alert",
            c.ConsentUntilUtc <= now ? "Udløbet " + Shell.Moment(c.ConsentUntilUtc.Value) : "Udløbet",
            "Samtykket er udløbet. Gemte data vises, men opdateres ikke. Forny her med «Forny samtykke».");
        if (c.ConsentUntilUtc is not { } until) return Shell.Expiry(id, "", "Ukendt", renew);
        return BankStore.ExpiresSoon(c, now) ? Shell.Expiry(id, "status", Shell.Moment(until) + " – udløber snart", renew)
            : Shell.Expiry(id, "", Shell.Moment(until), renew);
    }
}
