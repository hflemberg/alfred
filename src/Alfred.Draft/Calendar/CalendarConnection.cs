using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Alfred.Calendar;

public sealed record CalendarCredentials(string ClientId, string ClientSecret, string Redirect)
{
    public const string Callback = "/kalender/google/callback";
    public const string LocalRedirect = "https://localhost:7443" + Callback;
    public const string Scopes = "https://www.googleapis.com/auth/calendar.calendarlist.readonly https://www.googleapis.com/auth/calendar.events";
    public static string LocalFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Alfred", "Calendar", "oauth.bin");

    public static void Register(IServiceCollection services, IConfiguration configuration, bool localFile = false)
    {
        var id = configuration["Alfred:Calendar:ClientId"];
        var secret = configuration["Alfred:Calendar:ClientSecret"];
        var redirect = configuration["Alfred:Calendar:RedirectUri"] ?? LocalRedirect;
        if (localFile && OperatingSystem.IsWindows() && File.Exists(LocalFile))
        {
            try
            {
                var json = JsonNode.Parse(ProtectedData.Unprotect(File.ReadAllBytes(LocalFile), null, DataProtectionScope.CurrentUser));
                id = json.Text("client_id");
                secret = json.Text("client_secret");
                redirect = LocalRedirect;
            }
            catch (Exception e) when (e is IOException or CryptographicException or JsonException or UnauthorizedAccessException)
            {
                return;
            }
        }
        if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(secret)
            && Uri.TryCreate(redirect, UriKind.Absolute, out var uri) && uri.Scheme == "https"
            && uri.AbsolutePath == Callback && uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.UserInfo.Length == 0)
        {
            services.AddSingleton(new CalendarCredentials(id, secret, redirect));
            services.AddHttpClient("GoogleCalendar", http => http.Timeout = TimeSpan.FromSeconds(20))
                .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
            services.AddSingleton(sp => new CalendarConnection(sp.GetRequiredService<CalendarCredentials>(),
                sp.GetRequiredService<IDbContextFactory<AlfredDb>>(), sp.GetRequiredService<IDataProtectionProvider>(),
                sp.GetRequiredService<IHttpClientFactory>().CreateClient("GoogleCalendar")));
        }
    }
}

public sealed class CalendarGoogleException(HttpStatusCode status, bool reconnect = false) : Exception
{
    public HttpStatusCode Status { get; } = status;
    public bool Reconnect { get; } = reconnect;
}

public sealed class CalendarConnection(CalendarCredentials credentials, IDbContextFactory<AlfredDb> factory,
    IDataProtectionProvider protection, HttpClient http)
{
    const string Provider = "GoogleCalendar";
    const string Owner = "owner";
    const string TokenUrl = "https://oauth2.googleapis.com/token";
    const string Api = "https://www.googleapis.com/calendar/v3/";
    const string Cookie = "alfred.calendar.oauth";
    readonly ITimeLimitedDataProtector stateProtection = protection.CreateProtector("GoogleCalendar.oauth.v1").ToTimeLimitedDataProtector();
    readonly IDataProtector sessions = protection.CreateProtector("GoogleCalendar.refresh.v1", credentials.ClientId, credentials.Redirect);
    readonly SemaphoreSlim tokenGate = new(1, 1);
    string? accessToken;
    DateTimeOffset expires;
    bool refused;

    public bool Refused => Volatile.Read(ref refused);

    public async Task<SourceConnection?> Stored(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.SourceConnections.AsNoTracking().SingleOrDefaultAsync(x => x.Provider == Provider && x.ExternalId == Owner
            && x.ProtectedSession != null, ct);
    }

    public async Task<bool> Connected(CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.SourceConnections.AnyAsync(x => x.Provider == Provider && x.ExternalId == Owner
            && x.ProtectedSession != null, ct);
    }

    static CookieOptions StateCookie(bool secure) => new()
    {
        Path = CalendarCredentials.Callback, Secure = secure, HttpOnly = true, SameSite = SameSiteMode.Lax,
        MaxAge = TimeSpan.FromMinutes(10), IsEssential = true
    };

    public IResult Begin(HttpContext context)
    {
        if (!Uri.TryCreate(credentials.Redirect, UriKind.Absolute, out var redirect)
            || !string.Equals(context.Request.Host.Value, redirect.Authority, StringComparison.OrdinalIgnoreCase))
            return Results.Redirect("/indstillinger?kalender=failed#calendar-settings");
        var secure = redirect.Scheme == "https";
        var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        context.Response.Cookies.Append(Cookie, stateProtection.Protect(state + "." + verifier, TimeSpan.FromMinutes(10)), StateCookie(secure));
        var url = QueryHelpers.AddQueryString("https://accounts.google.com/o/oauth2/v2/auth", new Dictionary<string, string?>
        {
            ["client_id"] = credentials.ClientId, ["redirect_uri"] = credentials.Redirect, ["response_type"] = "code",
            ["scope"] = CalendarCredentials.Scopes, ["access_type"] = "offline", ["prompt"] = "consent", ["state"] = state,
            ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256"
        });
        return Results.Redirect(url);
    }

    public async Task<IResult> Callback(HttpContext context, CancellationToken ct)
    {
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Cookies.Delete(Cookie, StateCookie(credentials.Redirect.StartsWith("https:", StringComparison.Ordinal)));
        const string failed = "/indstillinger?kalender=failed#calendar-settings";
        if (!context.Request.Cookies.TryGetValue(Cookie, out var cookie)
            || !context.Request.Query.TryGetValue("state", out var state)
            || !context.Request.Query.TryGetValue("code", out var code)) return Results.Redirect(failed);
        try
        {
            var parts = stateProtection.Unprotect(cookie).Split('.');
            if (parts.Length != 2 || !CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(parts[0]), Encoding.ASCII.GetBytes(state.ToString()))) return Results.Redirect(failed);
            await tokenGate.WaitAsync(ct);
            try
            {
                var token = await Token(new()
                {
                    ["grant_type"] = "authorization_code", ["code"] = code.ToString(), ["code_verifier"] = parts[1],
                    ["redirect_uri"] = credentials.Redirect
                }, ct);
                var refresh = token.Text("refresh_token");
                var scopes = token.Text("scope").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (refresh.Length == 0 || !CalendarCredentials.Scopes.Split(' ').All(scopes.Contains)) return Results.Redirect(failed);
                // Google names a lifetime only for access that ends by itself. Without one no date is known.
                var now = Shell.Clock.GetUtcNow().UtcDateTime;
                var lifetime = token["refresh_token_expires_in"]?.GetValue<long>();
                await Save(sessions.Protect(refresh), now, lifetime is > 0 and < 315_360_000 ? now.AddSeconds(lifetime.Value) : null, ct);
                accessToken = null;
                Volatile.Write(ref refused, false);
            }
            finally { tokenGate.Release(); }
            return Results.Redirect("/indstillinger#calendar-settings");
        }
        catch (Exception e) when (e is CryptographicException or CalendarGoogleException or HttpRequestException
            or DbUpdateException or JsonException || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            return Results.Redirect(failed);
        }
    }

    async Task Save(string protectedToken, DateTime consented, DateTime? until, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var changed = await db.SourceConnections.Where(r => r.Provider == Provider && r.ExternalId == Owner)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.ProtectedSession, protectedToken)
                .SetProperty(r => r.ConsentedUtc, consented).SetProperty(r => r.ConsentUntilUtc, until), ct);
        if (changed != 0) return;
        db.SourceConnections.Add(new SourceConnection
        {
            Provider = Provider, ExternalId = Owner, Name = "Google Kalender", Status = "Connected", ProtectedSession = protectedToken,
            ConsentedUtc = consented, ConsentUntilUtc = until
        });
        await db.SaveChangesAsync(ct);
    }

    async Task<JsonObject> Token(Dictionary<string, string> values, CancellationToken ct)
    {
        values["client_id"] = credentials.ClientId;
        values["client_secret"] = credentials.ClientSecret;
        using var form = new FormUrlEncodedContent(values);
        using var response = await http.PostAsync(TokenUrl, form, ct);
        var json = (await JsonNode.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct))?.AsObject() ?? [];
        if (!response.IsSuccessStatusCode)
            throw new CalendarGoogleException(response.StatusCode, json.Text("error") is "invalid_grant" or "invalid_client");
        return json;
    }

    public async Task<string> Access(CancellationToken ct)
    {
        await tokenGate.WaitAsync(ct);
        try
        {
            var now = DateTimeOffset.UtcNow;
            if (accessToken is not null && expires > now) return accessToken;
            if (Refused) throw new CalendarGoogleException(HttpStatusCode.Unauthorized, reconnect: true);
            await using var db = await factory.CreateDbContextAsync(ct);
            var stored = await db.SourceConnections.Where(x => x.Provider == Provider && x.ExternalId == Owner)
                .Select(x => x.ProtectedSession).SingleOrDefaultAsync(ct);
            if (stored is null) throw new CalendarGoogleException(HttpStatusCode.Unauthorized, reconnect: true);
            var refresh = sessions.Unprotect(stored);
            var result = await Token(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }, ct);
            if (result.Text("access_token") is not { Length: > 0 } access)
                throw new CalendarGoogleException(HttpStatusCode.BadGateway);
            if (result.Text("refresh_token") is { Length: > 0 } rotated && rotated != refresh)
                await db.SourceConnections.Where(r => r.Provider == Provider && r.ExternalId == Owner && r.ProtectedSession == stored)
                    .ExecuteUpdateAsync(set => set.SetProperty(r => r.ProtectedSession, sessions.Protect(rotated)), ct);
            expires = now.AddSeconds(Math.Clamp((result["expires_in"]?.GetValue<int>() ?? 0) - 60, 0, 3600));
            return accessToken = access;
        }
        catch (CalendarGoogleException e) when (e.Reconnect)
        {
            Volatile.Write(ref refused, true);
            throw;
        }
        catch (CryptographicException)
        {
            Volatile.Write(ref refused, true);
            throw new CalendarGoogleException(HttpStatusCode.Unauthorized, reconnect: true);
        }
        finally { tokenGate.Release(); }
    }

    public async Task<JsonObject> Request(HttpMethod method, string path, string token, CancellationToken ct,
        JsonObject? content = null, string? etag = null)
    {
        using var message = new HttpRequestMessage(method, Api + path);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (!string.IsNullOrEmpty(etag)) message.Headers.TryAddWithoutValidation("If-Match", etag);
        if (content is not null) message.Content = JsonContent.Create(content);
        using var response = await http.SendAsync(message, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await tokenGate.WaitAsync(ct);
            try { if (accessToken == token) accessToken = null; }
            finally { tokenGate.Release(); }
        }
        if (!response.IsSuccessStatusCode) throw new CalendarGoogleException(response.StatusCode);
        if (response.StatusCode == HttpStatusCode.NoContent) return [];
        return (await JsonNode.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct))?.AsObject() ?? [];
    }
}
