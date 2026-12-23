using System.Text;
using Microsoft.EntityFrameworkCore;

// The owner's account groups and own names, and the view where they are edited. The mockup has no such view, so it
// reuses the mockup's headings, boxes and fields. Nothing here deletes an account.
public static class AccountOrganisation
{
    const int GroupLimit = 60, AccountLimit = 100;
    static string H(string? text) => Shell.H(text);

    static Task<List<AccountGroup>> Groups(AlfredDb db, CancellationToken ct) =>
        db.AccountGroups.OrderBy(g => g.Position).ThenBy(g => g.AccountGroupId).ToListAsync(ct);
    static Task<List<Account>> Accounts(AlfredDb db, CancellationToken ct) =>
        db.Accounts.OrderBy(a => a.Position).ThenBy(a => a.AccountId).ToListAsync(ct);

    // Applies every field that was sent, or nothing. Returns why it was refused.
    public static async Task<string?> Save(IDbContextFactory<AlfredDb> factory, IFormCollection form, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var groups = await Groups(db, ct);
        var accounts = await Accounts(db, ct);
        string? Field(string name) => form.TryGetValue(name, out var value) ? value.ToString().Trim() : null;
        static bool Fits(string name, int limit) => name.Length <= limit && !name.Any(char.IsControl);
        const string tooLong = "Navnet er for langt eller indeholder tegn, der ikke kan vises.";
        const string gone = "Listen har ændret sig. Genindlæs siden, og prøv igen.";
        var action = Field("do") ?? "save";

        // A field for something that does not exist means the page is out of date, so nothing is taken from it.
        foreach (var key in form.Keys)
        {
            var parts = key.Split('-');
            if (parts.Length != 3 || parts[0] is not ("account" or "group")) continue;
            if (!long.TryParse(parts[1], out var id) || (parts[0] == "account"
                    ? accounts.All(a => a.AccountId != id) : groups.All(g => g.AccountGroupId != id))) return gone;
        }

        AccountGroup? deleted = null;
        if (action.StartsWith("delete-", StringComparison.Ordinal))
        {
            deleted = groups.SingleOrDefault(g => g.AccountGroupId.ToString() == action["delete-".Length..]);
            if (deleted == null) return gone;
            if (deleted.AccountGroupId == AccountGroup.DefaultId) return "Standardgruppen kan ikke slettes.";
        }

        foreach (var group in groups.Where(g => g != deleted))
        {
            if (Field($"group-{group.AccountGroupId}-name") is not { } name) continue;
            if (name.Length == 0 && group.AccountGroupId == AccountGroup.DefaultId) name = AccountGroup.DefaultName;
            if (name.Length == 0) return "En gruppe skal have et navn.";
            if (!Fits(name, GroupLimit)) return tooLong;
            group.Name = name;
        }
        var added = Field("new-group") ?? "";
        if (added.Length == 0 && action == "create") return "En gruppe skal have et navn.";
        if (added.Length > 0)
        {
            if (!Fits(added, GroupLimit)) return tooLong;
            var group = new AccountGroup { Name = added, Position = groups.Max(g => g.Position) + 1 };
            db.Add(group);
            groups.Add(group);
        }
        if (groups.Where(g => g != deleted).GroupBy(g => g.Name, StringComparer.Create(Shell.Danish, ignoreCase: true)).Any(g => g.Count() > 1))
            return "Der findes allerede en gruppe med det navn.";

        foreach (var account in accounts)
        {
            if (Field($"account-{account.AccountId}-name") is { } name)
            {
                if (!Fits(name, AccountLimit)) return tooLong;
                account.CustomName = name.Length == 0 || name == account.Name ? null : name;
            }
            if (Field($"account-{account.AccountId}-group") is { } chosen)
            {
                var group = groups.SingleOrDefault(g => g.AccountGroupId > 0 && g.AccountGroupId.ToString() == chosen);
                if (group == null) return gone;
                account.AccountGroupId = group.AccountGroupId;
            }
        }
        if (deleted != null)
        {
            foreach (var account in accounts.Where(a => a.AccountGroupId == deleted.AccountGroupId))
                account.AccountGroupId = AccountGroup.DefaultId;
            db.Remove(deleted);
        }
        // One save is one transaction. A synchronization that wrote an account meanwhile refuses it.
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return "Kontiene blev opdateret imens. Prøv igen."; }
        return null;
    }

    // The new order of the listed groups. Every other group keeps its place.
    public static async Task<bool> ReorderGroups(IDbContextFactory<AlfredDb> factory, IReadOnlyList<long> order, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var groups = await Groups(db, ct);
        var moved = order.Select(id => groups.SingleOrDefault(g => g.AccountGroupId == id)).ToList();
        if (moved.Count == 0 || order.Distinct().Count() != order.Count || moved.Any(g => g == null)) return false;
        var next = 0;
        var result = groups.Select(g => moved.Contains(g) ? moved[next++]! : g).ToList();
        for (var i = 0; i < result.Count; i++) result[i].Position = i;
        await db.SaveChangesAsync(ct);
        return true;
    }

    // The fields show what was sent when it was refused, and otherwise what is stored.
    public static async Task<string> Editor(IDbContextFactory<AlfredDb> factory, IFormCollection? sent, string status, string? error,
        CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var groups = await Groups(db, ct);
        var accounts = await Accounts(db, ct);
        string Value(string field, string stored) => sent != null && sent.TryGetValue(field, out var value) ? value.ToString() : stored;

        var html = new StringBuilder("<a class=\"button\" id=\"back\" href=\"/konti\">← Alle konti</a>");
        if (error != null) html.Append($"<p class=\"notice\" role=\"alert\">{H(error)}</p>");
        html.Append($"<small role=\"status\">{H(status)}</small><form id=\"organise\" method=\"post\" action=\"/konti/rediger\" autocomplete=\"off\">")
            // First in the form, so Enter in a field saves instead of pressing a button in the list.
            .Append("<div class=\"save\"><button name=\"do\" value=\"save\">Gem</button></div>");
        foreach (var group in groups)
        {
            var fixedGroup = group.AccountGroupId == AccountGroup.DefaultId;
            var field = $"group-{group.AccountGroupId}-name";
            var stored = fixedGroup && group.Name == AccountGroup.DefaultName ? "" : group.Name;
            html.Append($"<section class=\"edit-group\" aria-label=\"{H(group.Name)}\"><div class=\"group-name\"><label>{(fixedGroup ? "Standardgruppe" : "Gruppenavn")}")
                .Append($"<input name=\"{field}\" value=\"{H(Value(field, stored))}\" maxlength=\"{GroupLimit}\"{(fixedGroup ? $" placeholder=\"{AccountGroup.DefaultName}\"" : "")}></label>")
                .Append(fixedGroup ? "" : $"<button name=\"do\" value=\"delete-{group.AccountGroupId}\" aria-label=\"Slet gruppen {H(group.Name)}\">Slet gruppe</button>")
                .Append("</div><div class=\"account-group\">");
            var members = accounts.Where(a => a.AccountGroupId == group.AccountGroupId).ToList();
            if (members.Count == 0) html.Append("<p>Ingen konti i gruppen.</p>");
            foreach (var account in members)
            {
                var name = $"account-{account.AccountId}-name";
                var choice = $"account-{account.AccountId}-group";
                var chosen = Value(choice, account.AccountGroupId.ToString());
                var balance = account.Balance is { } amount ? Shell.Money(amount, account.Currency) : "—";
                html.Append($"<fieldset><legend>{SavedBankPages.Icon(account.DisplayName)}Banken: {H(account.Name)} · {balance}</legend>")
                    .Append($"<label>Navn<input name=\"{name}\" value=\"{H(Value(name, account.CustomName ?? ""))}\" maxlength=\"{AccountLimit}\" placeholder=\"{H(account.Name)}\"></label>")
                    .Append($"<label>Gruppe<select name=\"{choice}\">");
                foreach (var option in groups)
                    html.Append($"<option value=\"{option.AccountGroupId}\"{(chosen == option.AccountGroupId.ToString() ? " selected" : "")}>{H(option.Name)}</option>");
                html.Append("</select></label></fieldset>");
            }
            html.Append("</div></section>");
        }
        return html.Append($"<div class=\"new-group\"><label>Ny gruppe<input name=\"new-group\" value=\"{H(Value("new-group", ""))}\" maxlength=\"{GroupLimit}\"></label>")
            .Append("<button name=\"do\" value=\"create\">Opret gruppe</button></div>")
            .Append("<div class=\"save\"><button name=\"do\" value=\"save\">Gem</button></div></form>").ToString();
    }
}
