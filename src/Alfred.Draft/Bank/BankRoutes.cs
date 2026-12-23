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
    static IResult Page(string body, int status = 200, string tool = "") => Shell.Page(Area.Finance, body, status, tool);

    public static BankViews MapBankRoutes(this WebApplication app, HttpMessageHandler? testHandler = null)
    {
        // With a database the consent and imports persist. Without one the in-memory preview remains.
        var store = app.Services.GetService<BankStore>();
        var factory = app.Services.GetService<IDbContextFactory<AlfredDb>>();
        var api = app.Services.GetService<EnableBanking>() ?? new EnableBanking(app.Configuration, testHandler);
        var cache = new MemoryCache(new MemoryCacheOptions {SizeLimit=128});
        app.Lifetime.ApplicationStopped.Register(() => { cache.Dispose(); api.Dispose(); });
        var gate = new object();
        var configured = api.Configured;
        Task<JsonNode> Call(string path, CancellationToken ct, object? data = null) => api.Call(path, ct, data);

        async Task<Dictionary<string,int>> Directory(CancellationToken ct)
        {
            var banks=(await Call("aspsps?country=DK",ct))["aspsps"]!.AsArray();
            var names=banks.GroupBy(a=>a!["name"]!.ToString()).OrderBy(g=>g.Key)
                .ToDictionary(g=>g.Key,g=>int.TryParse(g.First()!["maximum_consent_validity"]?.ToString(),out var seconds) ? seconds : 0);
            cache.Set("directory",names,new MemoryCacheEntryOptions().SetSize(1).SetAbsoluteExpiration(TimeSpan.FromMinutes(30)));
            return names;
        }
        static string ConnectForm(IEnumerable<string> names, string intro) {
            var options=string.Concat(names.Select(n=>$"<option>{H(n)}</option>"));
            return $"<div class=source id=bank-connection><h2>Tilslut din bank</h2><p>{intro}</p>"+
                $"<form method=post action='/konti/connect'><label for=bank>Bank</label><select required name=bank id=bank><option value=''>Vælg bank</option>{options}</select><button>Forbind via Enable Banking</button></form></div>";
        }
        const string Unavailable="<p class=notice role=status>Bankoversigten kunne ikke hentes lige nu.</p>";
        const string SavedIntro="Kun læseadgang til konti, saldi og posteringer. Godkend hos banken. Alfred gemmer forbindelsen krypteret og opdaterer hver 24. time.";
        const string PreviewIntro="Kun læseadgang til konti, saldi og posteringer. Godkend hos banken. Alfred gemmer kun forbindelsen i hukommelsen i 30 minutter.";

        async Task<IEnumerable<string>> Banks(CancellationToken ct) =>
            (cache.TryGetValue("directory",out Dictionary<string,int>? known) && known!=null ? known : await Directory(ct)).Keys;
        // The list without accounts keeps the design's frame.
        static string Empty(string below) => SavedBankPages.Overview("",[("Konti","","",null)],false,below);

        static string Amount(JsonNode? value, bool debit=false)
        {
            if(!decimal.TryParse(value?["amount"]?.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var amount)) return "—";
            return Shell.Money(debit ? -Math.Abs(amount) : amount, value?["currency"]?.ToString());
        }

        var log=app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory);
        var routes=app.MapGroup("");
        routes.AddEndpointFilter(async (ctx,next) => {
            // Without a configured bank the accounts keep their layout and have nothing to show.
            if(!configured) return HttpMethods.IsGet(ctx.HttpContext.Request.Method) && ctx.HttpContext.Request.Path==Home
                ? Page(Empty(""),tool:Shell.Refresh)
                : Page("<p class=notice>Banken er ikke tilsluttet. Konfigurér Enable Banking for at hente dine konti.</p><a class=button href='/konti'>← Alle konti</a>",404);
            try { return await next(ctx); }
            catch(Exception e) {
                // Never log messages or URLs: they can carry codes, identifiers or financial text.
                log.LogWarning("Bank request error {Type} {Status} {Code}",
                    e.GetType().Name, (e as BankApiException)?.Status, (e as BankApiException)?.Code);
                return Page("<p class=notice role=alert>Kunne ikke hente bankdata. Kontrollér forbindelsen og dit samtykke.</p><a class=button href='/konti'>Prøv igen</a>",502);
            }
        });
        static string Key(HttpContext c) => c.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"]+"|"+c.Request.Cookies[Cookie];
        static void SetCookie(HttpContext c,string value) => c.Response.Cookies.Append(Cookie,value,new CookieOptions {
            HttpOnly=true, Secure=c.Request.IsHttps || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME")),
            SameSite=SameSiteMode.Lax, Path="/", MaxAge=TimeSpan.FromMinutes(30)
        });
        const string retry="<p class=notice role=alert>Forbindelsen er udløbet eller annulleret.</p><a class=button href='/konti'>Prøv igen</a>";
        routes.MapGet(Home,async (HttpContext c) => {
            if(store!=null)
            {
                var connections=await store.Connections(c.RequestAborted);
                // The connection lives in the settings. The list offers it only when the owner has to act.
                var form="";
                if(connections.Count==0 || connections.Any(x=>BankStore.NeedsRenewal(x,DateTime.UtcNow)))
                {
                    try { form=ConnectForm(await Banks(c.RequestAborted),SavedIntro); }
                    catch(Exception) when (!c.RequestAborted.IsCancellationRequested) { form=Unavailable; }
                }
                return Page(await SavedBankPages.Accounts(factory!,connections,form,c.RequestAborted),tool:Shell.Refresh);
            }
            if(cache.TryGetValue(Key(c),out JsonArray? accounts) && accounts!=null)
            {
                var html=new StringBuilder();
                for(int i=0;i<accounts.Count;i++)
                {
                    var account=accounts[i]!;
                    var name=account["name"]?.ToString() ?? $"Konto {i+1}";
                    var path="accounts/"+Uri.EscapeDataString(account["uid"]!.ToString());
                    var balance="—";
                    try {
                        var rows=(await Call(path+"/balances",c.RequestAborted))["balances"]!.AsArray();
                        var booked=rows.FirstOrDefault(b=>b?["balance_type"]?.ToString() is "CLBD" or "ITBD");
                        balance=Amount((booked ?? rows.FirstOrDefault())?["balance_amount"]);
                    } catch(HttpRequestException) { /* allow other accounts to load */ }
                    html.Append($"<form method=post action='/konti/transactions/{i}'><button>{SavedBankPages.Icon(name)}{H(name)}<span>{balance}</span></button></form>");
                }
                var note="<p class=source>Visning i 30 minutter · Kun læseadgang</p>"+(accounts.Count==0 ? "<p>Ingen konti blev delt.</p>" : "");
                return Page(SavedBankPages.Overview("",[("Konti",html.ToString(),"",null)],false,
                    note+"<form method=post action='/konti/close'><button>Luk visning</button></form>"),tool:Shell.Refresh);
            }
            var names=(await Banks(c.RequestAborted)).ToList();
            return Page(Empty(names.Count==0 ? "<p class=notice>Ingen danske banker fundet.</p>" : ConnectForm(names,PreviewIntro)),tool:Shell.Refresh);
        });
        if(store!=null) routes.MapPost("/konti/raekkefoelge",async (HttpContext c) => {
            var form=c.Request.HasFormContentType ? await c.Request.ReadFormAsync(c.RequestAborted) : FormCollection.Empty;
            // One request orders either the accounts of a group or the groups themselves.
            var groups=form.ContainsKey("group");
            var order=form[groups ? "group" : "order"].Select(v=>long.TryParse(v,out var id) ? id : 0).ToList();
            var saved=groups ? await AccountOrganisation.ReorderGroups(factory!,order,c.RequestAborted)
                : await SavedBankPages.Reorder(factory!,order,c.RequestAborted);
            return saved ? Results.Ok() : Results.BadRequest();
        });
        const string Edit="/konti/rediger";
        // A block body: an expression body would bind as a plain request delegate and drop the page.
        if(store!=null) routes.MapGet(Edit,async (HttpContext c) => {
            var saved=c.Request.Query.ContainsKey("gemt") ? "Gemt." : "";
            return Page(await AccountOrganisation.Editor(factory!,null,saved,null,c.RequestAborted));
        });
        if(store!=null) routes.MapPost(Edit,async (HttpContext c) => {
            var form=c.Request.HasFormContentType ? await c.Request.ReadFormAsync(c.RequestAborted) : FormCollection.Empty;
            var error=await AccountOrganisation.Save(factory!,form,c.RequestAborted);
            return error==null ? Results.Redirect(Edit+"?gemt=1")
                : Page(await AccountOrganisation.Editor(factory!,form,"",error,c.RequestAborted),400);
        });
        routes.MapPost("/konti/connect",async (HttpContext c) => {
            var name=(await c.Request.ReadFormAsync())["bank"].ToString();
            var directory=cache.Get<Dictionary<string,int>>("directory");
            // A renewal can start from the saved view, before the directory was listed.
            if(directory==null && store!=null) directory=await Directory(c.RequestAborted);
            if(directory==null || !directory.TryGetValue(name,out var maximum)) return Page(retry,400);
            var state=Id();
            // Saved connections ask for the longest consent the bank supports, at most 180 days.
            var lifetime = store==null ? TimeSpan.FromDays(1)
                : TimeSpan.FromSeconds(maximum>3600 ? Math.Min(maximum,180*86400)-600 : 86400);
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
            if(store!=null)
            {
                var connection=await store.SaveConsent(pending.Bank,session,pending.ValidUntil,app.Lifetime.ApplicationStopping);
                // A first import of years of history can outlast the request. It carries on after the redirect.
                var sync=Task.Run(()=>store.Sync(connection,app.Lifetime.ApplicationStopping));
                _=sync.ContinueWith(t=>log.LogWarning("Bank synchronization error {Type}",t.Exception!.InnerException!.GetType().Name),
                    TaskContinuationOptions.OnlyOnFaulted);
                var wait=TimeSpan.FromSeconds(app.Configuration.GetValue("Bank:CallbackWaitSeconds",20));
                if(await Task.WhenAny(sync,Task.Delay(wait))==sync) await sync;
                return Results.Redirect(Home);
            }
            var id=Id();
            cache.Set(c.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"]+"|"+id,session["accounts"]!.AsArray(),
                new MemoryCacheEntryOptions().SetSize(1).SetAbsoluteExpiration(TimeSpan.FromMinutes(30)));
            SetCookie(c,id);
            return Results.Redirect(Home);
        });
        if(store!=null) routes.MapGet("/konti/{id:long}",async (HttpContext c,long id) => {
            var (html,status)=await SavedBankPages.Postings(factory!,id,c.Request.Query,c.RequestAborted);
            return Page(html,status);
        });
        routes.MapPost("/konti/transactions/{index:int}",async (HttpContext c,int index) => {
            if(!cache.TryGetValue(Key(c),out JsonArray? accounts)||accounts==null||index<0||index>=accounts.Count) return Page(retry,400);
            var uid=Uri.EscapeDataString(accounts[index]!["uid"]!.ToString());
            var name=accounts[index]!["name"]?.ToString() ?? $"Konto {index+1}";
            var result=await Call($"accounts/{uid}/transactions?date_from={DateTime.UtcNow.AddDays(-30):yyyy-MM-dd}",c.RequestAborted);
            var rows=result["transactions"]!.AsArray();
            var html=new StringBuilder(SavedBankPages.Total(name,"—"))
                .Append("<div class=ledger><div class=row><h2>Seneste posteringer</h2><small>Seneste 30 dage · første side</small></div><div id=entries>");
            if(rows.Count==0) html.Append("Ingen posteringer");
            foreach(var item in rows) {
                if(!DateOnly.TryParseExact(item!["booking_date"]?.ToString(),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)
                    || !decimal.TryParse(item["transaction_amount"]?["amount"]?.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var amount)) continue;
                var text=item["remittance_information"]?.AsArray().FirstOrDefault()?.ToString() ?? item["creditor"]?["name"]?.ToString() ?? "—";
                if(item["credit_debit_indicator"]?.ToString()=="DBIT") amount=-Math.Abs(amount);
                html.Append(SavedBankPages.Entry(text,date,name,amount,item["transaction_amount"]?["currency"]?.ToString(),null));
            }
            return Page(html.Append("</div></div>").ToString());
        });
        routes.MapPost("/konti/close",(HttpContext c) => {
            cache.Remove(Key(c));
            c.Response.Cookies.Delete(Cookie,new CookieOptions {Path="/"});
            return Results.Redirect("/konti");
        });

        return new BankViews(ct => SavedBankPages.HomeNotice(store,ct), async c => {
            const string open="<div class=settings id=bank-settings><h2>Bankforbindelse</h2>";
            if(!configured) return open+"<p>Banken er ikke tilsluttet.</p></div>";
            try
            {
                var connections=store==null ? [] : await store.Connections(c.RequestAborted);
                var form="";
                try { form=ConnectForm(await Banks(c.RequestAborted),store==null ? PreviewIntro : SavedIntro); }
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
