using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

// The stored connection and what was fetched with it.
public sealed class AulaStore(IDbContextFactory<AlfredDb> factory, IDataProtectionProvider protection, TimeProvider clock)
{
    public const int KeptWeeks = 8;
    readonly IDataProtector sessions = protection.CreateProtector("Aula.session.v1");
    DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<AulaConnection?> Connection(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.AulaConnections.AsNoTracking().SingleOrDefaultAsync(ct);
    }

    public async Task<Dictionary<string, string>> Cached(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.AulaParts.AsNoTracking().ToDictionaryAsync(x => x.Key, x => x.Json, ct);
    }

    string Protect(AulaSession session) => sessions.Protect(JsonSerializer.Serialize(session));

    public AulaSession? Open(AulaConnection connection)
    {
        if (connection.ProtectedSession == null) return null;
        try { return JsonSerializer.Deserialize<AulaSession>(sessions.Unprotect(connection.ProtectedSession)); }
        catch (Exception e) when (e is CryptographicException or JsonException) { return null; }
    }

    // A new login takes the place of the old one. What was fetched earlier stays.
    public async Task Connect(AulaSession session, CancellationToken ct)
    {
        var stored = Protect(session);
        var generation = Guid.NewGuid();
        await using var db = await factory.CreateDbContextAsync(ct);
        if (await db.AulaConnections.ExecuteUpdateAsync(set => set
                .SetProperty(x => x.Generation, generation).SetProperty(x => x.ProtectedSession, stored)
                .SetProperty(x => x.Status, AulaConnection.Connected).SetProperty(x => x.Refreshing, false)
                .SetProperty(x => x.LastAttemptUtc, (DateTime?)null).SetProperty(x => x.Incomplete, false)
                .SetProperty(x => x.LeaseId, (Guid?)null).SetProperty(x => x.LeaseUntilUtc, (DateTime?)null), ct) > 0) return;
        db.AulaConnections.Add(new() { Id = 1, Generation = generation, ProtectedSession = stored });
        await db.SaveChangesAsync(ct);
    }

    // The session and everything fetched.
    public async Task Disconnect(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.AulaConnections.ExecuteDeleteAsync(ct);
            await db.AulaParts.ExecuteDeleteAsync(ct);
            await transaction.CommitAsync(ct);
        });
    }

    // One run at a time, also while an old and a new instance of the app both live during a deployment.
    public async Task<AulaConnection?> Lease(Guid lease, CancellationToken ct)
    {
        var now = Now;
        var until = now.AddMinutes(10);
        await using var db = await factory.CreateDbContextAsync(ct);
        var taken = await db.AulaConnections
            .Where(x => x.Status == AulaConnection.Connected && (x.LeaseUntilUtc == null || x.LeaseUntilUtc < now))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.LeaseId, lease).SetProperty(x => x.LeaseUntilUtc, until), ct);
        return taken == 0 ? null : await db.AulaConnections.AsNoTracking().SingleAsync(ct);
    }

    public async Task Release(Guid lease)
    {
        await using var db = await factory.CreateDbContextAsync(CancellationToken.None);
        await db.AulaConnections.Where(x => x.LeaseId == lease).ExecuteUpdateAsync(set => set
            .SetProperty(x => x.LeaseId, (Guid?)null).SetProperty(x => x.LeaseUntilUtc, (DateTime?)null));
    }

    async Task<bool> Update(Guid generation, System.Linq.Expressions.Expression<Func<AulaConnection, bool>>? also,
        Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<AulaConnection>> set)
    {
        await using var db = await factory.CreateDbContextAsync(CancellationToken.None);
        var rows = db.AulaConnections.Where(x => x.Generation == generation);
        if (also != null) rows = rows.Where(also);
        return await rows.ExecuteUpdateAsync(set) > 0;
    }

    public Task<bool> Attempted(Guid generation)
    {
        var now = Now;
        return Update(generation, null, set => set.SetProperty(x => x.LastAttemptUtc, now));
    }

    public Task<bool> Refreshing(Guid generation, bool value) =>
        Update(generation, null, set => set.SetProperty(x => x.Refreshing, value));

    // The new token is the only valid one, so saving it is tried again and never cancelled.
    public async Task<bool> Renewed(Guid generation, AulaSession session)
    {
        var stored = Protect(session);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await Update(generation, null, set => set.SetProperty(x => x.ProtectedSession, stored)
                    .SetProperty(x => x.Refreshing, false).SetProperty(x => x.Status, AulaConnection.Connected));
            }
            catch (Exception) when (attempt < 6)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2));
            }
        }
    }

    // The login is over. The data stays.
    public Task<bool> Expire(Guid generation) => Update(generation, null, set => set
        .SetProperty(x => x.Status, AulaConnection.Expired).SetProperty(x => x.ProtectedSession, (string?)null)
        .SetProperty(x => x.Refreshing, false));

    public Task<bool> Failed(Guid generation) => Update(generation, null, set => set.SetProperty(x => x.Incomplete, true));

    public async Task Save(Guid generation, AulaHarvest harvest, DateOnly today, CancellationToken ct)
    {
        var now = Now;
        var oldest = AulaText.Monday(today).AddDays(-7 * KeptWeeks);
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            // The row is locked first: after a disconnect or a new login nothing from this run is written.
            var current = db.AulaConnections.Where(x => x.Generation == generation);
            var found = harvest.Empty
                ? await current.ExecuteUpdateAsync(set => set.SetProperty(x => x.Incomplete, true), ct)
                : await current.ExecuteUpdateAsync(set => set.SetProperty(x => x.Incomplete, harvest.Incomplete)
                    .SetProperty(x => x.LastSuccessUtc, now), ct);
            if (found == 0) return;
            var rows = await db.AulaParts.ToDictionaryAsync(x => x.Key, ct);
            void Put<T>(string key, T value)
            {
                var json = JsonSerializer.Serialize(value);
                if (rows.TryGetValue(key, out var row)) row.Json = json;
                else db.AulaParts.Add(rows[key] = new() { Key = key, Json = json });
            }
            foreach (var (monday, days) in harvest.Lessons ?? new Dictionary<DateOnly, IReadOnlyDictionary<DateOnly, List<AulaLesson>>>())
                Put("lessons:" + monday.ToString("yyyy-MM-dd"), days);
            foreach (var (monday, days) in harvest.Plans) Put("plan:" + monday.ToString("yyyy-MM-dd"), days);
            if (harvest.Closed != null)
            {
                // Aula may drop periods that are over, and they still mark the weeks that are kept.
                var earlier = rows.TryGetValue("closed", out var row)
                    ? JsonSerializer.Deserialize<List<AulaClosed>>(row.Json)! : [];
                Put("closed", harvest.Closed.Concat(earlier.Where(p => p.To < today && p.To >= oldest)).Distinct().ToList());
            }
            if (harvest.Posts != null) Put("posts", harvest.Posts);
            if (harvest.Mail != null) Put("mail", harvest.Mail);
            var first = oldest.ToString("yyyy-MM-dd");
            db.AulaParts.RemoveRange(rows.Values.Where(r => r.Key.IndexOf(':') is var colon and > 0
                && string.CompareOrdinal(r.Key[(colon + 1)..], first) < 0));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        });
    }
}
