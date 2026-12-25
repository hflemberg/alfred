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
    static IResult Overview(string body) => Shell.Page(Area.Finance, AnalysisRoutes.Tabs+"<div id=\"bank\">"+body+"</div>"+AnalysisRoutes.Panel, tool: Shell.Refresh);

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
        var routes=app.MapGroup("");
        routes.AddEndpointFilter(async (ctx,next) => {
            // Without a configured bank the accounts keep their layout and have nothing to show.
            // The list without accounts keeps the design's frame.
            if(store==null) return HttpMethods.IsGet(ctx.HttpContext.Request.Method) && ctx.HttpContext.Request.Path==Home
                ? Overview(SavedBankPages.Overview("",[("Konti","")],null,SavedBankPages.ConnectLink))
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
        routes.MapGet(Home,async Task<IResult> (HttpContext c) =>
            Overview(await SavedBankPages.Accounts(factory,await store!.Connections(c.RequestAborted),c.RequestAborted)));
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
            var (html,status)=await SavedBankPages.Postings(factory,id,c.Request.Query,c.RequestAborted,app.Services.GetRequiredService<ReceiptPipeline>());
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
                return open+SavedBankPages.Connections(connections)+form+"</div>";
            }
            catch(Exception e) when (!c.RequestAborted.IsCancellationRequested)
            {
                log.LogWarning("Bank request error {Type}",e.GetType().Name);
                return open+Unavailable+"</div>";
            }
        });
    }
}
