using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

// The Aula connection against SQL Server LocalDB and a stand-in for Aula. Synthetic data only.
// --browser serves the app over the same stand-in for design/tests/aula.live.js.
static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
{ if (!result) throw new Exception("Aula check failed: " + check); }

var browser = args.Contains("--browser");
var name = browser ? "AlfredAulaBrowser" : "AlfredAula_" + Guid.NewGuid().ToString("N");
var connection = $@"Server=(localdb)\MSSQLLocalDB;Database={name};Integrated Security=true";
var clock = new TestClock();
Shell.Clock = clock;

if (browser)
{
    await BrowserHost.Run(connection, clock, [.. args.Where(a => a != "--browser")]);
    return;
}

// The read-only list.
var api = "https://www.aula.dk/api/v25?method=";
foreach (var (method, url) in new (HttpMethod, string)[]
{
    (HttpMethod.Get, api + "messaging.getThreads&page=0"), (HttpMethod.Get, api + "posts.getAllPosts"),
    (HttpMethod.Post, api + "calendar.getEventsByProfileIdsAndResourceIds"),
    (HttpMethod.Post, "https://login.aula.dk/simplesaml/module.php/oidc/token.php"),
    (HttpMethod.Get, "https://skoleportal.easyiqcloud.dk/Calendar/CalendarGetWeekplanEvents?date=x")
}) Require(AulaGuard.Allows(method, new(url)));
foreach (var (method, url) in new (HttpMethod, string)[]
{
    (HttpMethod.Get, api + "messaging.getMessagesForThread&threadId=1"), (HttpMethod.Post, api + "messaging.setLastReadMessage"),
    (HttpMethod.Post, api + "messaging.getThreads"), (HttpMethod.Get, api + "messaging.getThreads&method=messaging.getMessagesForThread"),
    (HttpMethod.Get, "https://www.aula.dk/api/v25"), (HttpMethod.Get, "https://www.aula.dk/portal/"),
    (HttpMethod.Delete, api + "messaging.getThreads"), (HttpMethod.Get, "http://www.aula.dk/api/v25?method=posts.getAllPosts"),
    (HttpMethod.Get, "https://aula.dk.example.invalid/api/v25?method=posts.getAllPosts"),
    (HttpMethod.Get, "https://evil.www.aula.dk/api/v25?method=posts.getAllPosts"),
    (HttpMethod.Get, "https://www.aula.dk:8443/api/v25?method=posts.getAllPosts"),
    (HttpMethod.Get, "https://login.aula.dk/simplesaml/module.php/oidc/token.php"),
    (HttpMethod.Post, "https://skoleportal.easyiqcloud.dk/Calendar/Delete")
}) Require(!AulaGuard.Allows(method, new(url)));
// A redirect is checked like any request.
var away = new Redirect("https://example.invalid/collect");
using (var http = new HttpClient(new AulaGuard(away)))
{
    try { await http.GetAsync(api + "posts.getAllPosts"); Require(false); }
    catch (AulaBlockedException) { }
    Require(away.Sent == 1);
}

Require(AulaText.Plain("<div>Et&nbsp;&amp;   to</div><p>tre<br>fire</p><style>p{}</style><img src=x>") == "Et & to\ntre\nfire");

var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Alfred:Database"] = connection }).Build();
var services = new ServiceCollection();
services.AddLogging();
services.AddAlfredData(settings, cloud: false);
await using var provider = services.BuildServiceProvider();
var factory = provider.GetRequiredService<IDbContextFactory<AlfredDb>>();
var protection = provider.GetRequiredService<IDataProtectionProvider>();
var log = provider.GetRequiredService<ILogger<AulaSync>>();
var aula = new FakeAula();
var store = new AulaStore(factory, protection, clock);
var sync = new AulaSync(store, clock, log, _ => aula.Handler());
var none = CancellationToken.None;

async Task<AulaConnection> Row() => (await store.Connection(none))!;
int Tokens() => aula.Calls.Count(c => c.Contains("token.php"));
// A fresh login whose access token has run out, so the next run renews it.
async Task Login()
{
    aula.Refresh = "refresh-" + aula.Refreshes;
    await store.Connect(aula.Session(clock.GetUtcNow().AddMinutes(-1)), none);
}

try
{
    await using (var db = factory.CreateDbContext()) await db.Database.MigrateAsync();

    // Nothing is asked before the owner has logged in.
    Require(!await sync.RunDue(none) && aula.Calls.Count == 0);

    await Login();
    Require(await sync.RunDue(none));
    var row = await Row();
    Require(row is { Status: "Connected", Refreshing: false, Incomplete: false, LeaseId: null } && row.LastSuccessUtc != null);
    // The new token is saved, encrypted.
    Require(store.Open(row)!.RefreshToken == "refresh-1" && !row.ProtectedSession!.Contains("refresh-1"));
    var cache = await store.Cached(none);
    var all = string.Join("\n", cache.Values);
    // Only what the page shows: no names of child or school, no message text, no login.
    foreach (var secret in new[] { "Hemmelig", "testbarn", "T001", "Hemmelig beskedtekst", "token", "access-", "refresh-", "Forældremøde", "alert(1)", "Skematime" })
        Require(!all.Contains(secret, StringComparison.OrdinalIgnoreCase));
    var lessons = System.Text.Json.JsonSerializer.Deserialize<Dictionary<DateOnly, List<AulaLesson>>>(cache["lessons:2026-12-14"])!;
    // Two adults on a lesson make one lesson.
    Require(lessons[new(2026, 12, 14)] is { Count: 3 } monday && monday[0] == new AulaLesson("08:00", "08:45", "Dansk", false));
    Require(lessons[new(2026, 12, 18)][2].Cancelled);
    Require(cache.ContainsKey("lessons:2026-12-07") && cache.ContainsKey("lessons:2027-01-11"));
    var plan = System.Text.Json.JsonSerializer.Deserialize<Dictionary<DateOnly, List<AulaPlan>>>(cache["plan:2026-12-14"])!;
    Require(plan[new(2026, 12, 14)].Single() == new AulaPlan("Dansk", "Læs 15 minutter."));
    var posts = System.Text.Json.JsonSerializer.Deserialize<List<AulaPost>>(cache["posts"])!;
    Require(posts[0] is { Title: "Julehygge fredag", From: "Kontaktlæreren" } && posts[0].Text == "Vi slutter ugen med julehygge.\nTag gerne en kop med & et tæppe.");
    var mail = System.Text.Json.JsonSerializer.Deserialize<List<AulaMail>>(cache["mail"])!.Single();
    Require(mail == new AulaMail("Tur i <b>januar</b>", "Kontaktlæreren", new(2026, 12, 16), "https://www.aula.dk/portal/#/beskeder/3001"));
    // Read-only, and no thread is opened.
    Require(aula.Calls.All(c => !c.Contains("getMessagesForThread") && !c.Contains("setLastRead")));

    // About every 45 minutes, and only in the daytime.
    var calls = aula.Calls.Count;
    clock.Advance(TimeSpan.FromMinutes(30));
    Require(!await sync.RunDue(none) && aula.Calls.Count == calls);
    clock.Advance(TimeSpan.FromMinutes(20));
    Require(await sync.RunDue(none) && aula.Calls.Count > calls);
    clock.Set(new(2026, 12, 17, 22, 0, 0, TimeSpan.Zero));
    Require(!await sync.RunDue(none));
    clock.Set(new(2026, 12, 17, 4, 0, 0, TimeSpan.Zero));
    Require(!await sync.RunDue(none));
    clock.Set(new(2026, 12, 18, 6, 0, 0, TimeSpan.Zero));
    Require(await sync.RunDue(none));

    // An access token that still works is not renewed.
    var renewals = Tokens();
    Require(await sync.Run(none) && Tokens() == renewals);
    // One Aula refuses is renewed once.
    aula.Unauthorized = true;
    Require(await sync.Run(none) && Tokens() == renewals + 1);
    Require((await Row()) is { Status: "Connected", Incomplete: true });
    aula.Unauthorized = false;

    // A failing source keeps what was fetched before.
    aula.Broken = "posts.getAllPosts";
    Require(await sync.Run(none));
    Require((await Row()).Incomplete && (await store.Cached(none))["posts"] == cache["posts"]);
    aula.Broken = "/api/aula/weekplaninfo";
    Require(await sync.Run(none));
    Require((await store.Cached(none))["plan:2026-12-14"].Length > 2);
    aula.Broken = null;

    // Some schools only answer on the portal: the child is chosen, confirmed, then read.
    aula.PortalOnly = true;
    aula.Calls.Clear();
    Require(await sync.Run(none));
    Require((await store.Cached(none))["plan:2026-12-14"].Contains("Portalplan") && !(await store.Cached(none))["plan:2026-12-14"].Contains("Ikke en ugeplan"));
    Require(aula.Calls.Any(c => c.EndsWith("/Aula/SwitchChild")));
    aula.PortalOnly = false;

    // A newer API version is found.
    aula.Version = 26;
    Require(await sync.Run(none) && !(await Row()).Incomplete);
    aula.Version = 25;

    // A server in maintenance, or a request that never left, is tried again with the same token.
    foreach (var fault in new[] { "503", "429", "302", "offline" })
    {
        await Login();
        aula.TokenFault = fault;
        var before = aula.Refresh;
        await sync.Run(none);
        row = await Row();
        Require(row is { Status: "Connected", Refreshing: false, Incomplete: true } && store.Open(row)!.RefreshToken == before);
        aula.TokenFault = null;
        await sync.Run(none);
        Require(store.Open(await Row())!.RefreshToken == aula.Refresh && !(await Row()).Incomplete);
    }

    // A refused token and an answer that never came end the login. Nothing is sent again, and the data stays.
    foreach (var fault in new[] { "400", "lost" })
    {
        await Login();
        aula.TokenFault = fault;
        renewals = Tokens();
        await sync.Run(none);
        aula.TokenFault = null;
        Require((await Row()) is { Status: "Expired", ProtectedSession: null, Refreshing: false });
        clock.Advance(TimeSpan.FromHours(1));
        Require(!await sync.RunDue(none) && !await sync.Run(none) && Tokens() == renewals + 1);
        Require((await store.Cached(none)).ContainsKey("posts"));
    }

    // A renewal cut off by a restart left its mark, so the token is not sent again.
    await Login();
    Require(await store.Refreshing((await Row()).Generation, true));
    renewals = Tokens();
    await sync.Run(none);
    Require((await Row()).Status == "Expired" && Tokens() == renewals);

    // A second instance keeps away while the first one holds the connection.
    await Login();
    var other = new AulaSync(new AulaStore(factory, protection, clock), clock, log, _ => aula.Handler());
    var held = new TaskCompletionSource();
    var release = new TaskCompletionSource();
    aula.DuringToken = async () => { held.TrySetResult(); await release.Task; };
    renewals = Tokens();
    var first = sync.Run(none);
    await held.Task;
    Require(!await other.Run(none) && Tokens() == renewals + 1);
    release.SetResult();
    Require(await first);
    aula.DuringToken = null;
    Require((await Row()).Status == "Connected" && store.Open(await Row())!.RefreshToken == aula.Refresh);

    // Disconnected while a run is under way: nothing comes back.
    await Login();
    aula.DuringToken = () => store.Disconnect(none);
    await sync.Run(none);
    aula.DuringToken = null;
    Require(await store.Connection(none) == null && (await store.Cached(none)).Count == 0);

    // Old weeks are removed.
    await Login();
    await sync.Run(none);
    clock.Advance(TimeSpan.FromDays(100));
    await Login();
    await sync.Run(none);
    Require(!(await store.Cached(none)).ContainsKey("lessons:2026-12-14") && !(await store.Cached(none)).ContainsKey("plan:2026-12-14"));

    Console.WriteLine("Aula checks passed.");
}
finally
{
    await using var db = factory.CreateDbContext();
    await db.Database.EnsureDeletedAsync();
}

sealed class Redirect(string to) : HttpMessageHandler
{
    public int Sent;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Sent++;
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.Location = new(to);
        return Task.FromResult(response);
    }
}
