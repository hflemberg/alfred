using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

// The Aula page, its connection under Indstillinger and the one-time hand-over from the login tool on the owner's PC.
public static class AulaRoutes
{
    const string SettingsPath = "/indstillinger#aula-settings";

    sealed record Handover(string Ticket, string Key, string Iv, string Data);
    sealed record Delivered(
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_at")] double? ExpiresAt,
        [property: JsonPropertyName("cookies")] Dictionary<string, string>? Cookies);

    public static void MapAula(this WebApplication app)
    {
        var store = new AulaStore(app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>(),
            app.Services.GetRequiredService<IDataProtectionProvider>(), Shell.Clock);
        // The private half of each hand-over travels as a ticket only this app can open.
        var tickets = app.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("Aula.connect.v1").ToTimeLimitedDataProtector();
        var signal = app.Services.GetService<AulaSignal>();

        app.MapGet("/aula", () => Shell.Page(Area.Aula, Page));
        app.MapGet("/aula/data", async (CancellationToken ct) =>
            Results.Json(View(await store.Connection(ct), await store.Cached(ct))));

        app.MapGet("/aula/tilslut", (int? port) =>
        {
            if (port is not >= 1024 or > 65535) return Shell.Page(Area.Aula, Connect);
            using var rsa = RSA.Create(2048);
            var ticket = tickets.Protect(Convert.ToBase64String(rsa.ExportPkcs8PrivateKey()), TimeSpan.FromMinutes(15));
            // Always this PC: the port is the only thing the caller chooses, and only the public key is sent.
            return Results.Redirect($"http://127.0.0.1:{port}/?key={Base64Url.EncodeToString(rsa.ExportSubjectPublicKeyInfo())}&ticket={ticket}");
        });

        app.MapPost("/aula/tilslut", async (HttpContext context, CancellationToken ct) =>
        {
            if (await Read(context, ct) is not { } session) return Results.Json(new
            {
                error = "Forbindelsen kunne ikke gemmes. Start Tilslut Aula på din pc igen."
            }, statusCode: 400);
            await store.Connect(session, ct);
            signal?.Set();
            return Results.Json(new { connected = true });
        });

        app.MapPost("/aula/afbryd", async (CancellationToken ct) =>
        {
            await store.Disconnect(ct);
            return Results.Redirect(SettingsPath);
        });

        async Task<AulaSession?> Read(HttpContext context, CancellationToken ct)
        {
            if (context.Request.ContentLength is not (> 0 and <= 65536)) return null;
            try
            {
                if (await context.Request.ReadFromJsonAsync<Handover>(ct) is not
                    { Ticket: { } ticket, Key: { } wrapped, Iv: { } iv, Data: { } data }) return null;
                using var rsa = RSA.Create();
                rsa.ImportPkcs8PrivateKey(Convert.FromBase64String(tickets.Unprotect(ticket)), out _);
                var sealedData = Base64Url.DecodeFromChars(data);
                var plain = new byte[sealedData.Length - 16];
                using (var aes = new AesGcm(rsa.Decrypt(Base64Url.DecodeFromChars(wrapped), RSAEncryptionPadding.OaepSHA256), 16))
                    aes.Decrypt(Base64Url.DecodeFromChars(iv), sealedData.AsSpan(0, plain.Length), sealedData.AsSpan(plain.Length), plain);
                var delivered = JsonSerializer.Deserialize<Delivered>(Encoding.UTF8.GetString(plain));
                if (delivered is not { RefreshToken.Length: > 0, AccessToken.Length: > 0 }) return null;
                var expires = delivered.ExpiresAt is { } seconds and > 0 and < 1e11
                    ? DateTimeOffset.FromUnixTimeSeconds((long)seconds) : DateTimeOffset.UnixEpoch;
                return new(delivered.RefreshToken, delivered.AccessToken, expires, delivered.Cookies ?? []);
            }
            catch (Exception e) when (e is CryptographicException or FormatException or JsonException
                or ArgumentException or OverflowException or InvalidOperationException)
            {
                return null;
            }
        }
    }

    // The mockup's frame. Its script fills it.
    const string Page = """
        <div id="aula">
         <p id="aula-status" class="aula-status" role="status"></p>
         <div class="aula-card" role="region" aria-label="Ugen">
          <div id="aula-week-head">
           <div><h2 id="aula-week-title"></h2><small id="aula-week-range" role="status"></small></div>
           <div id="aula-week-nav">
            <button id="aula-now" type="button" hidden>Denne uge</button>
            <button id="aula-previous" type="button" aria-label="Forrige uge" title="Forrige uge">‹</button>
            <button id="aula-next" type="button" aria-label="Næste uge" title="Næste uge">›</button>
           </div>
          </div>
          <p id="aula-week-note" class="aula-note" hidden></p>
          <div id="aula-days" class="aula-days"></div>
         </div>
         <div class="aula-lower">
          <div class="aula-card" role="region" aria-labelledby="aula-posts-title">
           <h2 id="aula-posts-title">Opslag</h2>
           <ul id="aula-posts"></ul>
          </div>
          <div class="aula-card" role="region" aria-labelledby="aula-mail-title">
           <h2 id="aula-mail-title">Beskeder</h2>
           <small>Tråden åbnes i Aula. Alfred åbner den ikke, så intet bliver markeret som læst her.</small>
           <ul id="aula-mail"></ul>
          </div>
         </div>
        </div>
        """;

    const string Connect = """
        <div id="aula">
         <div class="aula-card" id="aula-connect">
          <h2>Tilslut Aula</h2>
          <p id="aula-connect-text">Dobbeltklik på «Tilslut Aula» på din pc. Du logger ind med MitID dér.</p>
          <button id="aula-save" class="button" type="button" hidden>Gem Aula-forbindelsen</button>
          <p id="aula-connect-result" role="status"></p>
         </div>
        </div>
        """;

    static string When(DateTime utc) => Shell.Local(utc).ToString("d. MMMM 'kl.' HH:mm", Shell.Danish);

    static (string Text, bool Alert) Status(AulaConnection? connection)
    {
        if (connection == null) return ("Aula er ikke tilsluttet.", false);
        var fetched = connection.LastSuccessUtc is { } at ? When(at) : null;
        if (connection.Status == AulaConnection.Expired)
            return ("Aula-login er udløbet. " + (fetched == null ? "Der er ikke hentet noget endnu." : $"Oplysningerne er fra {fetched}."), true);
        if (fetched == null) return (connection.Incomplete ? "Der kunne ikke hentes fra Aula. Alfred prøver igen."
            : "Aula er tilsluttet. Der hentes for første gang.", connection.Incomplete);
        return ($"Hentet fra Aula {fetched}." + (connection.Incomplete ? " Noget kunne ikke hentes sidst." : ""), connection.Incomplete);
    }

    // Aula names no end date. Alfred renews the login itself, and says when it last could.
    static (string Text, string Expiry) Renewal(AulaConnection? connection)
    {
        if (connection == null) return ("Aula er ikke tilsluttet.", "");
        const string id = "aula-expiry";
        const string login = "Log ind igen med «Tilslut Aula» på din pc";
        var fetched = connection.LastSuccessUtc is { } at ? Shell.Moment(at) : null;
        if (connection.Status == AulaConnection.Expired)
            return ("Aula-login er udløbet. " + (fetched == null ? "Der er ikke hentet noget endnu." : $"Oplysningerne er fra {fetched}."),
                Shell.Expiry(id, "alert", "Udløbet", login + " og MitID."));
        var text = fetched != null ? $"Senest hentet fra Aula {fetched}." + (connection.Incomplete ? " Noget kunne ikke hentes sidst." : "")
            : connection.Incomplete ? "Der kunne ikke hentes fra Aula. Alfred prøver igen." : "Aula er tilsluttet. Der hentes for første gang.";
        return (text, connection.LastSuccessUtc < Shell.Clock.GetUtcNow().UtcDateTime.AddDays(-14)
            ? Shell.Expiry(id, "status", "Kan udløbe snart", $"Der er ikke hentet fra Aula siden {fetched}. Forbindelsen udløber efter cirka to måneder uden fornyelse. "
                + login + ", hvis den ikke kommer i gang igen.")
            : Shell.Expiry(id, "", "Ingen fast dato", "Alfred fornyer selv forbindelsen. Udløber den, logger du ind igen med «Tilslut Aula» på din pc."));
    }

    public static async Task<string> Settings(HttpContext context)
    {
        var services = context.RequestServices;
        var store = new AulaStore(services.GetRequiredService<IDbContextFactory<AlfredDb>>(),
            services.GetRequiredService<IDataProtectionProvider>(), Shell.Clock);
        var connection = await store.Connection(context.RequestAborted);
        var (text, expiry) = Renewal(connection);
        var stored = connection != null || (await store.Cached(context.RequestAborted)).Count > 0;
        return "<article id=\"aula-settings\"><h2>Aula</h2>" + expiry + $"<p id=\"aula-connection\">{Shell.H(text)}</p>"
            + (connection is { Status: AulaConnection.Connected } ? ""
                : "<p>Dobbeltklik på «Tilslut Aula» på din pc for at logge ind med MitID.</p>")
            + (stored ? "<button id=\"aula-remove\" class=\"button\" type=\"button\">Afbryd og slet Aula-data</button>"
                + "<dialog id=\"aula-remove-dialog\" aria-labelledby=\"aula-remove-title\"><form method=\"post\" action=\"/aula/afbryd\">"
                + "<h2 id=\"aula-remove-title\">Afbryd Aula?</h2><p>Loginet og alt, der er hentet fra Aula, slettes fra Alfred.</p>"
                + "<div class=\"row\"><button class=\"button\" type=\"button\" value=\"cancel\" autofocus>Annuller</button>"
                + "<button class=\"button\" data-op>Slet</button></div></form></dialog>" : "")
            + "</article>";
    }

    sealed record Day(string? Closed, List<AulaLesson> Lessons, List<AulaPlan> Plan);

    static object View(AulaConnection? connection, Dictionary<string, string> cache)
    {
        var today = DateOnly.FromDateTime(Shell.Now);
        T? Stored<T>(string key) where T : class => cache.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json) : null;
        var closed = Stored<List<AulaClosed>>("closed") ?? [];
        string? Shut(DateOnly day) => closed.FirstOrDefault(p => p.From <= day && day <= p.To) is { } period
            ? period.Name.Length > 0 ? period.Name : "Lukket" : null;

        var oldest = AulaText.Monday(today).AddDays(-7 * AulaStore.KeptWeeks);
        var newest = AulaText.Monday(today).AddDays(7 * 52);
        var mondays = cache.Keys.Where(k => k.Contains(':'))
            .Select(k => DateOnly.ParseExact(k[(k.IndexOf(':') + 1)..], "yyyy-MM-dd", CultureInfo.InvariantCulture)).ToHashSet();
        var fetched = mondays.ToHashSet();
        foreach (var period in closed)
            for (var monday = AulaText.Monday(period.From < oldest ? oldest : period.From);
                 monday <= period.To && monday <= newest; monday = monday.AddDays(7))
                mondays.Add(monday);

        var weeks = new Dictionary<string, object>();
        foreach (var monday in mondays)
        {
            var key = monday.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            // A week only partly closed says nothing about the other days.
            if (!fetched.Contains(monday) && !Enumerable.Range(0, 5).All(i => Shut(monday.AddDays(i)) != null)) continue;
            var lessons = Stored<Dictionary<DateOnly, List<AulaLesson>>>("lessons:" + key);
            var plan = Stored<Dictionary<DateOnly, List<AulaPlan>>>("plan:" + key);
            weeks[key] = Enumerable.Range(0, 5).Select(i =>
            {
                var day = monday.AddDays(i);
                var own = lessons?.GetValueOrDefault(day) ?? [];
                // Lessons on a day marked closed are shown: the timetable says there is school.
                return new Day(own.Count > 0 ? null : Shut(day), own, plan?.GetValueOrDefault(day) ?? []);
            }).ToList();
        }

        var (text, alert) = Status(connection);
        string Date(DateOnly? day) => day is not { } d ? ""
            : d.ToString(d.Year == today.Year ? "d. MMMM" : "d. MMMM yyyy", Shell.Danish);
        return new
        {
            today = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            status = text,
            alert,
            connected = connection is { Status: AulaConnection.Connected },
            fetching = connection is { Status: AulaConnection.Connected, LastSuccessUtc: null, Incomplete: false },
            weeks,
            posts = (Stored<List<AulaPost>>("posts") ?? []).Select(p => new { p.Title, p.From, date = Date(p.Date), p.Text }),
            mail = (Stored<List<AulaMail>>("mail") ?? []).Select(m => new { m.Subject, m.From, date = Date(m.Date), m.Url })
        };
    }
}
