using Microsoft.EntityFrameworkCore;

// Keeps the charge point table up to date. A run that fails or returns far fewer leaves the table as it was.
public sealed class ChargePointStore(IDbContextFactory<AlfredDb> factory, CleverSource source, TimeProvider clock,
    ILogger<ChargePointStore> log)
{
    static readonly TimeSpan Between = TimeSpan.FromDays(3);
    // After a failure: soon while there is nothing to show, otherwise later.
    static readonly TimeSpan RetryEmpty = TimeSpan.FromHours(1), Retry = TimeSpan.FromHours(6);

    // Fetches when it is time to, and says how long it is until the next time.
    public async Task<TimeSpan> RefreshDue(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await factory.CreateDbContextAsync(ct);
        var state = await db.ChargePointImports.SingleOrDefaultAsync(ct);
        if (state == null) db.ChargePointImports.Add(state = new());
        var retry = state.SucceededUtc == null ? RetryEmpty : Retry;
        var failed = state.AttemptedUtc > (state.SucceededUtc ?? DateTime.MinValue);
        var due = failed ? state.AttemptedUtc + retry : state.SucceededUtc + Between;
        if (due > now) return due.Value - now;

        // Written before asking, so restarts during a failing run do not ask again and again.
        var before = state.AttemptedUtc;
        state.AttemptedUtc = now;
        await db.SaveChangesAsync(ct);
        try
        {
            var points = await source.Fetch(ct);
            if (source.ListDamaged) log.LogWarning("Charge point list arrived damaged; read record by record");
            var old = await db.ChargePoints.GroupBy(p => p.ProviderCode == ChargePoint.OwnProvider)
                .Select(g => new { Own = g.Key, Count = g.Count() }).ToListAsync(ct);
            foreach (var own in new[] { true, false })
            {
                var had = old.SingleOrDefault(o => o.Own == own)?.Count ?? 0;
                var got = points.Count(p => p.ProviderCode == ChargePoint.OwnProvider == own);
                if (got > 0 && got >= had * 0.8) continue;
                log.LogWarning("Charge point run rejected: {Got} {Kind} locations where there were {Had}",
                    got, own ? "Clever" : "partner", had);
                return retry;
            }
            await Replace(points, now, ct);
            log.LogInformation("Charge points refreshed: {Count} locations", points.Count);
            return Between;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stopped, not failed: the next start fetches without waiting.
            state.AttemptedUtc = before;
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (Exception e)
        {
            log.LogWarning("Charge point run failed {Type}", e.GetType().Name);
            return retry;
        }
    }

    // One transaction, so a reader sees the old rows or the new ones, never a mix.
    async Task Replace(List<ChargePoint> points, DateTime now, CancellationToken ct)
    {
        await using var strategyContext = await factory.CreateDbContextAsync(ct);
        await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.ChargePoints.ExecuteDeleteAsync(ct);
            db.ChargePoints.AddRange(points);
            await db.SaveChangesAsync(ct);
            await db.ChargePointImports.ExecuteUpdateAsync(u => u.SetProperty(i => i.SucceededUtc, now), ct);
            await transaction.CommitAsync(ct);
        });
    }
}

// Runs at start and then when the next fetch is due, so an idle database is not woken in between.
public sealed class ChargePointWorker(ChargePointStore store, ILogger<ChargePointStore> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = TimeSpan.FromMinutes(5);
            try
            {
                wait = await store.RefreshDue(stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                // Typically the database, before the migration has run.
                log.LogWarning("Charge point schedule check failed {Type}", e.GetType().Name);
            }
            catch (OperationCanceledException) { return; }
            try { await Task.Delay(wait < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : wait, stoppingToken); }
            catch (OperationCanceledException) { }
        }
    }
}
