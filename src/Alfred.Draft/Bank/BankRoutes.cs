using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

// What the bank connection shows outside its own pages.
public sealed record BankViews(Func<CancellationToken,Task<string>> Notice, Func<HttpContext,Task<string>> Settings);

public static class BankRoutes
{
    sealed record Pending(string State, string Bank, DateTime ValidUntil);
    public const string LogCategory = "Alfred.Bank";
    const string Home = "/konti";
    // The address registered with Enable Banking. It does not move with the pages.
    const string Callback = "/live/bank/callback";
    const string Cookie = "alfred-bank";
    static string H(string? text) => WebUtility.HtmlEncode(text ?? "—");
    static string Id() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    static IResult Page(string body, int status = 200, string tool = "") => Shell.Page(Area.Finance, "<div id=\"bank\">"+body+"</div>", status, tool);
    // The account list shares its page with the analysis, each under a tab.
    static IResult Overview(string body, int? pictures, string tool = Shell.Refresh) => Shell.Page(Area.Finance, AnalysisRoutes.Tabs(0,pictures)+"<div id=\"bank\">"+body+"</div>"+AnalysisRoutes.Panel+BudgetRoutes.Panels, tool: tool);

    // Only codes travel in the address; the page writes the words.
    static Dictionary<long,Refreshed>? Outcomes(string text) => text.Length == 0 ? null : text.Split(',')
        .Select(part => part.Split('.'))
        .Where(part => part.Length == 2 && long.TryParse(part[0], out _) && Enum.TryParse<Refreshed>(part[1], out var r) && Enum.IsDefined(r))
        .GroupBy(part => long.Parse(part[0]))
        .ToDictionary(g => g.Key, g => Enum.Parse<Refreshed>(g.First()[1]));

    // What tells the bank that the owner is there, taken from the owner's own request. Without a public address
    // nothing is sent: the bank wants all of it or none.
    static Dictionary<string,string>? PresentHeaders(HttpContext c)
    {
        // App Service adds the caller last, as address and port.
        var address = c.Request.Headers["X-Forwarded-For"].ToString().Split(',', StringSplitOptions.TrimEntries).Reverse()
            .Select(part => IPEndPoint.TryParse(part, out var end) ? end.Address : null)
            .Append(c.Connection.RemoteIpAddress).FirstOrDefault(a => a != null && IsPublic(a));
        if (address == null) return null;
        var headers = new Dictionary<string,string> {["Psu-Ip-Address"] = address.ToString()};
        foreach (var (psu, own) in new[] {("Psu-User-Agent","User-Agent"), ("Psu-Accept","Accept"),
            ("Psu-Accept-Encoding","Accept-Encoding"), ("Psu-Accept-Language","Accept-Language")})
            if (c.Request.Headers[own].ToString() is { Length: > 0 } value) headers[psu] = value;
        return headers;
    }

    const string RawAnswer = "<div class=source id=bank-raw><h2>Råt svar fra banken</h2><p>Midlertidigt. Henter saldi og posteringer for de sidste 30 dage, også reserverede, og lægger bankens svar uændret i en fil på din enhed. Alfred gemmer og importerer intet. Et tryk koster mindst fire forespørgsler til banken pr. konto.</p><button type=button data-raw-answer>Hent råt svar fra banken</button></div>";

    static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address) || address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal) return false;
        var b = address.GetAddressBytes();
        return b.Length != 4 || !(b[0] is 0 or 10 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] is >= 64 and < 128));
    }

    public static BankViews MapBankRoutes(this WebApplication app, HttpMessageHandler? testHandler = null)
    {
        // There is no store when no bank is configured.
        var store = app.Services.GetService<BankStore>();
        var factory = app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>();
        var api = app.Services.GetService<EnableBanking>() ?? new EnableBanking(app.Configuration, testHandler);
        var cache = new MemoryCache(new MemoryCacheOptions {SizeLimit=128});
        app.Lifetime.ApplicationStopped.Register(() => { cache.Dispose(); api.Dispose(); });
        var gate = new object();
        Task<JsonNode> Call(string path, CancellationToken ct, object? data = null) => api.Call(path, ct, data);

        async Task<Dictionary<string,int>> Directory(CancellationToken ct)
        {
            var banks=(await Call("aspsps?country=DK",ct))["aspsps"]!.AsArray();
            var names=banks.GroupBy(a=>a!["name"]!.ToString()).OrderBy(g=>g.Key)
                .ToDictionary(g=>g.Key,g=>int.TryParse(g.First()!["maximum_consent_validity"]?.ToString(),out var seconds) ? seconds : 0);
            cache.Set("directory",names,new MemoryCacheEntryOptions().SetSize(1).SetAbsoluteExpiration(TimeSpan.FromMinutes(30)));
            return names;
        }
        static string ConnectForm(IEnumerable<string> names) {
            var options=string.Concat(names.Select(n=>$"<option>{H(n)}</option>"));
            return "<div class=source id=bank-connection><h2>Tilslut din bank</h2><p>Kun læseadgang til konti, saldi og posteringer. Godkend hos banken. Alfred gemmer forbindelsen krypteret og opdaterer hver 24. time.</p>"+
                $"<form method=post action='/konti/connect'><label for=bank-name>Bank</label><select required name=bank id=bank-name><option value=''>Vælg bank</option>{options}</select><button data-op>Forbind via Enable Banking</button></form></div>";
        }
        const string Unavailable="<p class=notice role=status>Bankoversigten kunne ikke hentes lige nu.</p>";
        const string Again="<div class=source><a class=button href='/konti'>Prøv igen</a></div>";

        async Task<IEnumerable<string>> Banks(CancellationToken ct) =>
            (cache.TryGetValue("directory",out Dictionary<string,int>? known) && known!=null ? known : await Directory(ct)).Keys;

        var log=app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory);
        // The tab of the unidentified pictures carries their number. The accounts are shown without it if that fails.
        async Task<int?> Pictures(CancellationToken ct) {
            var pipeline=app.Services.GetService<ReceiptPipeline>();
            if(pipeline==null) return null;
            try { return (await pipeline.Pictures(ct)).Sum(g=>g.Count); }
            catch(Exception e) when(!ct.IsCancellationRequested) { log.LogWarning("Picture count error {Type}",e.GetType().Name); return null; }
        }
        var routes=app.MapGroup("");
        routes.AddEndpointFilter(async (ctx,next) => {
            // Without a configured bank the accounts keep their layout and have nothing to show.
            // The list without accounts keeps the design's frame.
            if(store==null) return HttpMethods.IsGet(ctx.HttpContext.Request.Method) && ctx.HttpContext.Request.Path==Home
                ? Overview(SavedBankPages.Overview("",[("Konti","")],null,SavedBankPages.ConnectLink), await Pictures(ctx.HttpContext.RequestAborted), Shell.NoRefresh)
                : Page("<p class=notice>Banken er ikke tilsluttet. Konfigurér Enable Banking for at hente dine konti.</p><a class=button href='/konti'>← Alle konti</a>",404);
            try { return await next(ctx); }
            catch(Exception e) {
                // Never log messages or URLs: they can carry codes, identifiers or financial text.
                log.LogWarning("Bank request error {Type} {Status} {Code}",
                    e.GetType().Name, (e as BankApiException)?.Status, (e as BankApiException)?.Code);
                return Page("<p class=notice role=alert>Kunne ikke hente bankdata. Kontrollér forbindelsen og dit samtykke.</p>"+Again,502);
            }
        });
        static string Key(HttpContext c) => c.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"]+"|"+c.Request.Cookies[Cookie];
        static void SetCookie(HttpContext c,string value) => c.Response.Cookies.Append(Cookie,value,new CookieOptions {
            HttpOnly=true, Secure=c.Request.IsHttps || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME")),
            SameSite=SameSiteMode.Lax, Path="/", MaxAge=TimeSpan.FromMinutes(30)
        });
        const string retry="<p class=notice role=alert>Forbindelsen er udløbet eller annulleret.</p>"+Again+"<p>"+SavedBankPages.ConnectAnchor+"</p>";
        // The return type is stated, or the result would be taken for a plain request delegate and dropped.
        routes.MapGet(Home,async Task<IResult> (HttpContext c) => {
            var connections=await store!.Connections(c.RequestAborted);
            var page=await SavedBankPages.Accounts(factory,connections,c.RequestAborted,Outcomes(c.Request.Query["opdatering"].ToString()));
            return Overview(page,await Pictures(c.RequestAborted),connections.Count==0 ? Shell.NoRefresh : Shell.Refresh);
        });
        // "Opdater": new data now. A slow bank carries on after the answer.
        routes.MapPost("/konti/opdater",async (HttpContext c) => {
            var present=PresentHeaders(c);
            var asked=(await store!.Connections(c.RequestAborted))
                .Select(x => (x.ConnectionId, Run: Task.Run(() => store.Refresh(x.ConnectionId,present,app.Lifetime.ApplicationStopping))))
                .ToList();
            var all=Task.WhenAll(asked.Select(a => a.Run));
            _=all.ContinueWith(t=>log.LogWarning("Bank synchronization error {Type}",t.Exception!.InnerException!.GetType().Name),
                TaskContinuationOptions.OnlyOnFaulted);
            await Task.WhenAny(all,Task.Delay(TimeSpan.FromSeconds(app.Configuration.GetValue("Bank:RefreshWaitSeconds",60)),c.RequestAborted));
            var outcomes=string.Join(",",asked.Select(a => a.ConnectionId+"."+
                (a.Run.IsCompletedSuccessfully ? a.Run.Result : a.Run.IsFaulted ? Refreshed.Failed : Refreshed.Running)));
            return Results.Redirect(outcomes.Length==0 ? Home : Home+"?opdatering="+outcomes);
        });
        // Temporary: the bank's own answers as one file, for the owner only. See BankRaw.cs.
        routes.MapPost("/konti/raa",async (HttpContext c) => {
            static IResult Say(string text, int status) => Results.Text(text,"text/plain; charset=utf-8",statusCode:status);
            if((await store!.Connections(c.RequestAborted)).All(x => x.ProtectedSession==null))
                return Say("Der er ingen bank tilsluttet med et samtykke. Tilslut banken ovenfor, og prøv igen.",409);
            try
            {
                var answer=await store.Raw(PresentHeaders(c),c.RequestAborted);
                if(answer.File!=null)
                    return Results.File(answer.File,"application/json",$"bank-raasvar-{DateTime.UtcNow:yyyy-MM-dd-HHmm}.json");
                return answer.Problem switch {
                    Refreshed.Limited => Say("Banken tillader ikke flere forespørgsler lige nu. Prøv igen senere.",429),
                    Refreshed.Expired => Say("Samtykket hos banken er udløbet. Vælg Forny samtykke, og prøv igen.",409),
                    _ => Say("Banken kunne ikke give et svar. Prøv igen senere.",502)
                };
            }
            catch(Exception e) when (!c.RequestAborted.IsCancellationRequested)
            {
                log.LogWarning("Bank request error {Type}",e.GetType().Name);
                return Say("Banken kunne ikke give et svar. Prøv igen senere.",502);
            }
        });
        const string Organise="/konti/grupper";
        routes.MapPost(Organise,async (HttpContext c) => {
            var form=c.Request.HasFormContentType ? await c.Request.ReadFormAsync(c.RequestAborted) : FormCollection.Empty;
            var error=await AccountOrganisation.Save(factory,form,c.RequestAborted);
            return error==null ? Results.Ok() : Results.Text(error,"text/plain; charset=utf-8",statusCode:400);
        });
        routes.MapPost("/konti/connect",async (HttpContext c) => {
            var name=(await c.Request.ReadFormAsync())["bank"].ToString();
            var directory=cache.Get<Dictionary<string,int>>("directory");
            // A renewal can start before the directory was listed.
            if(directory==null) directory=await Directory(c.RequestAborted);
            if(!directory.TryGetValue(name,out var maximum)) return Page(retry,400);
            var state=Id();
            // The longest consent the bank supports, at most 180 days.
            var lifetime = TimeSpan.FromSeconds(maximum>3600 ? Math.Min(maximum,180*86400)-600 : 86400);
            var validUntil=DateTime.UtcNow+lifetime;
            var auth=await Call("auth",c.RequestAborted,new {
                access=new {valid_until=validUntil.ToString("yyyy-MM-ddTHH:mm:ssZ")},
                aspsp=new {name,country="DK"},state,redirect_url=api.RedirectUri,psu_type="personal"
            });
            var url=new Uri(auth["url"]!.ToString());
            if(url.Scheme!="https" || !(url.Host=="enablebanking.com" || url.Host.EndsWith(".enablebanking.com",StringComparison.Ordinal)))
                return Page(retry,502);
            var id=Id();
            cache.Set(c.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"]+"|"+id,new Pending(state,name,validUntil),new MemoryCacheEntryOptions().SetSize(1).SetAbsoluteExpiration(TimeSpan.FromMinutes(10)));
            SetCookie(c,id);
            return Results.Redirect(url.AbsoluteUri);
        });
        routes.MapGet(Callback,async (HttpContext c) => {
            var key=Key(c);
            Pending pending;
            lock(gate) {
                if(!cache.TryGetValue(key,out object? saved) || saved is not Pending found || found.State!=c.Request.Query["state"].ToString()) return Page(retry,400);
                pending=found;
                cache.Remove(key);
            }
            var code=c.Request.Query["code"].ToString();
            if(string.IsNullOrEmpty(code)) return Page(retry,400);
            // The code is single use: finish saving even if the browser disconnects.
            var session=await Call("sessions",app.Lifetime.ApplicationStopping,new {code});
            var connection=await store!.SaveConsent(pending.Bank,session,pending.ValidUntil,app.Lifetime.ApplicationStopping);
            // A first import of years of history can outlast the request. It carries on after the redirect.
            var sync=Task.Run(()=>store.Sync(connection,app.Lifetime.ApplicationStopping));
            _=sync.ContinueWith(t=>log.LogWarning("Bank synchronization error {Type}",t.Exception!.InnerException!.GetType().Name),
                TaskContinuationOptions.OnlyOnFaulted);
            var wait=TimeSpan.FromSeconds(app.Configuration.GetValue("Bank:CallbackWaitSeconds",20));
            if(await Task.WhenAny(sync,Task.Delay(wait))==sync) await sync;
            return Results.Redirect(Home);
        });
        routes.MapGet("/konti/{id:long}",async (HttpContext c,long id) => {
            var (html,status)=await SavedBankPages.Postings(factory,id,c.Request.Query,c.RequestAborted,app.Services.GetRequiredService<ReceiptPipeline>(),SavedBankPages.Size(c.Request));
            return Page(html,status);
        });

        return new BankViews(ct => SavedBankPages.HomeNotice(store,ct), async c => {
            const string open="<div id=bank-settings><h2>Bankforbindelse</h2>";
            if(store==null) return open+"<p>Banken er ikke tilsluttet.</p></div>";
            try
            {
                var connections=await store.Connections(c.RequestAborted);
                var form="";
                try { form=ConnectForm(await Banks(c.RequestAborted)); }
                catch(Exception) when (!c.RequestAborted.IsCancellationRequested) { form=Unavailable; }
                return open+SavedBankPages.Connections(connections)+(connections.Count==0 ? "" : RawAnswer)+form+"</div>";
            }
            catch(Exception e) when (!c.RequestAborted.IsCancellationRequested)
            {
                log.LogWarning("Bank request error {Type}",e.GetType().Name);
                return open+Unavailable+"</div>";
            }
        });
    }
}
