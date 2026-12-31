using System.Net;
using Microsoft.EntityFrameworkCore;

// One round: renew the session when needed, fetch and store. Logs carry only type names and status codes.
public sealed class AulaSync(AulaStore store, TimeProvider clock, ILogger<AulaSync> log,
    Func<CookieContainer, HttpMessageHandler>? network = null)
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(45);
    static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");
    readonly Func<CookieContainer, HttpMessageHandler> network = network ?? AulaClient.Network;
    readonly SemaphoreSlim gate = new(1, 1);

    DateTime Local => TimeZoneInfo.ConvertTimeFromUtc(clock.GetUtcNow().UtcDateTime, Zone);

    // Between 06 and 21 Danish time, about every 45 minutes. A new login is fetched at once.
    public async Task<bool> RunDue(CancellationToken ct)
    {
        var connection = await store.Connection(ct);
        if (connection is not { Status: AulaConnection.Connected }) return false;
        if (connection.LastAttemptUtc is { } last
            && (Local.Hour is < 6 or >= 21 || clock.GetUtcNow().UtcDateTime - last < Interval)) return false;
        return await Run(ct);
    }

    public async Task<bool> Run(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var lease = Guid.NewGuid();
            if (await store.Lease(lease, ct) is not { } connection) return false;
            try { await Fetch(connection, ct); }
            finally { await store.Release(lease); }
            return true;
        }
        finally { gate.Release(); }
    }

    async Task Fetch(AulaConnection connection, CancellationToken ct)
    {
        var generation = connection.Generation;
        if (!await store.Attempted(generation)) return;
        if (store.Open(connection) is not { } session)
        {
            log.LogWarning("The stored Aula session cannot be read. A new login is needed.");
            await store.Expire(generation);
            return;
        }
        var renewed = false;
        while (true)
        {
            if (session.AccessExpires - clock.GetUtcNow() < TimeSpan.FromMinutes(5))
            {
                // Left over from a run that never learned what happened to the token.
                if (connection.Refreshing)
                {
                    log.LogWarning("An earlier renewal of the Aula session has no known outcome. A new login is needed.");
                    await store.Expire(generation);
                    return;
                }
                if (await Renew(generation, session) is not { } next) return;
                session = next;
                renewed = true;
            }
            var today = DateOnly.FromDateTime(Local);
            try
            {
                using var client = new AulaClient(session, network);
                var harvest = await client.Harvest(today, ct);
                await store.Save(generation, harvest, today, ct);
                if (harvest.Incomplete) log.LogWarning("Part of what Aula holds could not be fetched.");
                return;
            }
            catch (AulaUnauthorizedException) when (!renewed)
            {
                session = session with { AccessExpires = DateTimeOffset.MinValue };
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                log.LogWarning("Aula could not be fetched: {Error} {Status}", e.GetType().Name,
                    e is AulaAnswerException answer ? answer.Status : 0);
                await store.Failed(generation);
                return;
            }
        }
    }

    async Task<AulaSession?> Renew(Guid generation, AulaSession session)
    {
        if (!await store.Refreshing(generation, true)) return null;
        using var handler = network(new CookieContainer());
        var (outcome, next) = await AulaTokens.Refresh(handler, session, clock);
        switch (outcome)
        {
            case AulaRefresh.Renewed:
                return await store.Renewed(generation, next!) ? next : null;
            case AulaRefresh.Later:
                await store.Refreshing(generation, false);
                await store.Failed(generation);
                log.LogWarning("Aula's token server is not answering. It is tried again later.");
                return null;
            default:
                await store.Expire(generation);
                log.LogWarning("The Aula session cannot be renewed ({Outcome}). A new login is needed.", outcome);
                return null;
        }
    }
}

// Runs inside the web app, which App Service keeps loaded with Always On.
public sealed class AulaWorker(AulaSync sync, AulaSignal signal, IConfiguration configuration, ILogger<AulaSync> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Aula:Refresh", true)) return;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try { await sync.RunDue(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                {
                    log.LogWarning("The Aula job failed: {Error}", e.GetType().Name);
                }
                // A new login wakes the job.
                await signal.Wait(TimeSpan.FromMinutes(5), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}

public sealed class AulaSignal
{
    readonly SemaphoreSlim wake = new(0, 1);
    public void Set()
    {
        try { wake.Release(); }
        catch (SemaphoreFullException) { }
    }
    public Task Wait(TimeSpan time, CancellationToken ct) => wake.WaitAsync(time, ct);
}
