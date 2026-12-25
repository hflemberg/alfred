using Microsoft.EntityFrameworkCore;

// Keeps the restaurant table up to date. A run that fails or looks incomplete leaves the table as it was.
public sealed class RestaurantStore(IDbContextFactory<AlfredDb> factory, McDonaldsSource source, TimeProvider clock,
    ILogger<RestaurantStore> log)
{
    static readonly TimeSpan Between = TimeSpan.FromDays(7);
    // After a failure: soon while there is nothing to show, otherwise later.
    static readonly TimeSpan RetryEmpty = TimeSpan.FromHours(1), Retry = TimeSpan.FromHours(6);
    // The map knows nearly all. More lookups than this in one run means something is wrong with its answer.
    const int Lookups = 20;

    // Fetches when it is time to, and says how long it is until the next time.
    public async Task<TimeSpan> RefreshDue(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await factory.CreateDbContextAsync(ct);
        var state = await db.RestaurantImports.SingleOrDefaultAsync(ct);
        if (state == null) db.RestaurantImports.Add(state = new());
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
            var listed = await source.Fetch(ct);
            var old = await db.Restaurants.AsNoTracking().ToDictionaryAsync(r => r.SmileyId, ct);
            var onMap = listed.Count(l => l.Restaurant.Latitude != null);
            var hadOnMap = old.Values.Count(r => r.Latitude != null && r.PositionSource == Restaurant.FromMap);
            // Positions already looked up for the same address are used again, also the answer that there is none.
            var unknown = new List<McDonaldsSource.Listed>();
            foreach (var item in listed.Where(l => l.Restaurant.Latitude == null))
            {
                var restaurant = item.Restaurant;
                restaurant.PositionSource = Restaurant.FromAddress;
                if (old.TryGetValue(restaurant.SmileyId, out var was) && was.Address == restaurant.Address
                    && was.PositionSource == Restaurant.FromAddress)
                    (restaurant.Latitude, restaurant.Longitude) = (was.Latitude, was.Longitude);
                else unknown.Add(item);
            }
            if (onMap == 0 || listed.Count < old.Count * 0.8 || onMap < hadOnMap * 0.8 || unknown.Count > Lookups)
            {
                log.LogWarning("Restaurant run rejected: {Count} listed and {OnMap} on the map where there were {Had} and {HadOnMap}",
                    listed.Count, onMap, old.Count, hadOnMap);
                return retry;
            }
            foreach (var item in unknown)
                if (await source.Geocode(item.Street, item.PostalCode, ct) is var (latitude, longitude))
                    (item.Restaurant.Latitude, item.Restaurant.Longitude) = (latitude, longitude);
            await Replace([.. listed.Select(l => l.Restaurant)], now, ct);
            log.LogInformation("Restaurants refreshed: {Count}, {OnMap} from the map", listed.Count, onMap);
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
            log.LogWarning("Restaurant run failed {Type}", e.GetType().Name);
            return retry;
        }
    }

    // One transaction, so a reader sees the old rows or the new ones, never a mix.
    async Task Replace(List<Restaurant> restaurants, DateTime now, CancellationToken ct)
    {
        await using var strategyContext = await factory.CreateDbContextAsync(ct);
        await strategyContext.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.Restaurants.ExecuteDeleteAsync(ct);
            db.Restaurants.AddRange(restaurants);
            await db.SaveChangesAsync(ct);
            await db.RestaurantImports.ExecuteUpdateAsync(u => u.SetProperty(i => i.SucceededUtc, now), ct);
            await transaction.CommitAsync(ct);
        });
    }
}

// Runs at start and then when the next fetch is due, so an idle database is not woken in between.
public sealed class RestaurantWorker(RestaurantStore store, ILogger<RestaurantStore> log) : BackgroundService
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
                log.LogWarning("Restaurant schedule check failed {Type}", e.GetType().Name);
            }
            catch (OperationCanceledException) { return; }
            try { await Task.Delay(wait < TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : wait, stoppingToken); }
            catch (OperationCanceledException) { }
        }
    }
}
