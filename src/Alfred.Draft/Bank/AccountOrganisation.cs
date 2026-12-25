using Microsoft.EntityFrameworkCore;

// Saves the owner's account groups, own names and order as the Gruppér mode sends them. Nothing here deletes an account.
public static class AccountOrganisation
{
    const int GroupLimit = 60, AccountLimit = 100;

    // The form is the whole arrangement: "group" per group in order, "group-{key}-name", "members-{key}" per account
    // in order, "account-{id}-name" and "deleted". A new group's key starts with "new".
    // Applies everything, or nothing, and returns why it was refused.
    public static async Task<string?> Save(IDbContextFactory<AlfredDb> factory, IFormCollection form, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var groups = await db.AccountGroups.ToListAsync(ct);
        var accounts = await db.Accounts.ToListAsync(ct);
        const string tooLong = "Navnet er for langt eller indeholder tegn, der ikke kan vises.";
        const string gone = "Listen har ændret sig. Genindlæs siden, og prøv igen.";
        static bool Fits(string name, int limit) => name.Length <= limit && !name.Any(char.IsControl);

        var keys = form["group"].Select(k => k ?? "").ToList();
        var deleted = form["deleted"].Select(k => k ?? "").ToList();
        if (deleted.Contains(AccountGroup.DefaultId.ToString())) return "Standardgruppen kan ikke slettes.";
        var stored = groups.ToDictionary(g => g.AccountGroupId.ToString());
        static bool New(string key) => key.Length is > 3 and < 12 && key.StartsWith("new", StringComparison.Ordinal)
            && key[3..].All(char.IsAsciiDigit);

        // A list that is not exactly what is stored means the page is out of date, so nothing is taken from it.
        var listed = keys.Where(k => !New(k)).Concat(deleted).ToList();
        if (keys.Distinct().Count() != keys.Count || listed.Count != stored.Count || listed.Distinct().Count() != listed.Count
            || !listed.All(stored.ContainsKey)) return gone;
        var members = keys.SelectMany(k => form["members-" + k].Select(id => (Key: k, Id: id ?? ""))).ToList();
        var byId = accounts.ToDictionary(a => a.AccountId.ToString());
        if (members.Count != byId.Count || members.Select(m => m.Id).Distinct().Count() != members.Count
            || !members.All(m => byId.ContainsKey(m.Id))) return gone;
        var expected = keys.SelectMany(k => new[] { $"group-{k}-name", "members-" + k })
            .Concat(byId.Keys.Select(id => $"account-{id}-name")).Append("group").Append("deleted").ToHashSet();
        if (!form.Keys.All(expected.Contains) || keys.Any(k => !form.ContainsKey($"group-{k}-name"))
            || byId.Keys.Any(id => !form.ContainsKey($"account-{id}-name"))) return gone;

        var names = new List<string>();
        foreach (var key in keys)
        {
            var name = form[$"group-{key}-name"].ToString().Trim();
            if (name.Length == 0 && key == AccountGroup.DefaultId.ToString()) name = AccountGroup.DefaultName;
            if (name.Length == 0) return "Giv gruppen et navn, eller slet den.";
            if (!Fits(name, GroupLimit)) return tooLong;
            if (names.Any(n => n.ToLower(Shell.Danish) == name.ToLower(Shell.Danish)))
                return $"To grupper kan ikke begge hedde {name}.";
            names.Add(name);
        }
        foreach (var (id, account) in byId)
        {
            var name = form[$"account-{id}-name"].ToString().Trim();
            if (!Fits(name, AccountLimit)) return tooLong;
            account.CustomName = name.Length == 0 || name == account.Name ? null : name;
        }

        var target = new Dictionary<string, long>();
        for (var i = 0; i < keys.Count; i++)
        {
            var group = New(keys[i]) ? db.Add(new AccountGroup()).Entity : stored[keys[i]];
            (group.Name, group.Position) = (names[i], i);
            // A new group has a temporary ID here, which the save replaces in its accounts too.
            target[keys[i]] = db.Entry(group).Property(g => g.AccountGroupId).CurrentValue;
        }
        for (var i = 0; i < members.Count; i++)
        {
            var account = byId[members[i].Id];
            account.Position = i;
            db.Entry(account).Property(a => a.AccountGroupId).CurrentValue = target[members[i].Key];
        }
        db.RemoveRange(deleted.Select(k => stored[k]));
        // One save is one transaction. A synchronization that wrote an account meanwhile refuses it.
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return "Kontiene blev opdateret imens. Prøv igen."; }
        return null;
    }
}
