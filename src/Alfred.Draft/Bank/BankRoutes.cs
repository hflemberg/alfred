using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

public static class BankRoutes
{
    sealed record Pending(string State, string Bank, DateTime ValidUntil);
    public const string LogCategory = "Alfred.Bank";
    const string Home = "/live/bank";
    const string Cookie = "alfred-bank";
    static string H(string? text) => WebUtility.HtmlEncode(text ?? "—");
    static string Id() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    static IResult Page(string body, int status = 200) => Results.Content("""
        <!doctype html><html lang="da"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
        <title>Konti · Alfred</title>
        <style>
        body{max-width:740px;margin:5vh auto;padding:0 16px;font:16px/1.5 system-ui;color:#172e50;background:#f4f8ff;overflow-wrap:anywhere}
        section{background:white;border:1px solid #d6e3f6;border-radius:8px;margin:14px 0;padding:16px}
        button,select{font:inherit;padding:10px;border-radius:6px;max-width:100%;margin:8px 0;display:block}
        button{background:#1457b3;color:white;border:0;cursor:pointer}a{color:#1457b3}h2{font-size:19px;margin:0}
        </style><main><a href="/live">← Alfred</a><h1>Konti</h1>
        """ + body + "</main></html>", "text/html; charset=utf-8", statusCode:status);

    public static void MapBankRoutes(this WebApplication app, HttpMessageHandler? testHandler = null)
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
            return $"<section><h2>Tilslut din bank</h2><p>{intro}</p>"+
                $"<form method=post action='/live/bank/connect'><label for='bank'>Bank</label><select required name='bank' id='bank'><option value=''>Vælg bank</option>{options}</select><button>Forbind via Enable Banking</button></form></section>";
        }

        static string Amount(JsonNode? value, bool debit=false)
        {
            if(!decimal.TryParse(value?["amount"]?.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var amount)) return "—";
            return (debit ? -Math.Abs(amount) : amount).ToString("N2",CultureInfo.GetCultureInfo("da-DK"))+" "+H(value?["currency"]?.ToString());
        }

        var log=app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(LogCategory);
        var routes=app.MapGroup(Home);
        routes.AddEndpointFilter(async (ctx,next) => {
            if(!configured) return Page("<section><h2>Banken er ikke tilsluttet</h2>Konfigurér Enable Banking for at hente dine konti.</section>");
            try { return await next(ctx); }
            catch(Exception e) {
                // Never log messages or URLs: they can carry codes, identifiers or financial text.
                log.LogWarning("Bank request error {Type} {Status} {Code}",
                    e.GetType().Name, (e as BankApiException)?.Status, (e as BankApiException)?.Code);
                return Page("<section>Kunne ikke hente bankdata. Kontrollér forbindelsen og dit samtykke.</section><a href='/live/bank'>Prøv igen</a>",502);
            }
        });
        static string Key(HttpContext c) => c.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"]+"|"+c.Request.Cookies[Cookie];
        static void SetCookie(HttpContext c,string value) => c.Response.Cookies.Append(Cookie,value,new CookieOptions {
            HttpOnly=true, Secure=c.Request.IsHttps || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME")),
            SameSite=SameSiteMode.Lax, Path=Home, MaxAge=TimeSpan.FromMinutes(30)
        });
        const string retry="<p>Forbindelsen er udløbet eller annulleret.</p><a href='/live/bank'>Prøv igen</a>";
        routes.MapGet("",async (HttpContext c) => {
            if(store!=null)
            {
                var connections=await store.Connections(c.RequestAborted);
                var saved=connections.Count==0 ? "" : await SavedBankPages.Accounts(factory!,connections,c.RequestAborted);
                string form;
                try {
                    form=ConnectForm((await Directory(c.RequestAborted)).Keys,"Kun læseadgang til konti, saldi og posteringer. Godkend hos banken. Alfred gemmer forbindelsen krypteret og opdaterer hver 24. time.");
                } catch(Exception) when (connections.Count>0 && !c.RequestAborted.IsCancellationRequested) {
                    form="<p>Bankoversigten kunne ikke hentes lige nu.</p>";
                }
                return Page(saved+form);
            }
            if(cache.TryGetValue(Key(c),out JsonArray? accounts) && accounts!=null)
            {
                var html=new StringBuilder("<p>Visning i 30 minutter · Kun læseadgang</p>");
                if(accounts.Count==0) html.Append("<p>Ingen konti blev delt.</p>");
                for(int i=0;i<accounts.Count;i++)
                {
                    var account=accounts[i]!;
                    var name=H(account["name"]?.ToString() ?? $"Konto {i+1}");
                    var path="accounts/"+Uri.EscapeDataString(account["uid"]!.ToString());
                    var balance="Saldo ikke tilgængelig";
                    try {
                        var rows=(await Call(path+"/balances",c.RequestAborted))["balances"]!.AsArray();
                        var booked=rows.FirstOrDefault(b=>b?["balance_type"]?.ToString() is "CLBD" or "ITBD");
                        if(booked!=null) balance="Bogført saldo · "+Amount(booked["balance_amount"]);
                        else if(rows.FirstOrDefault() is {} first) balance=H(first["balance_type"]?.ToString())+" · "+Amount(first["balance_amount"]);
                    } catch(HttpRequestException) { /* allow other accounts to load */ }
                    html.Append($"<section><h2>{name}</h2><p>{balance}</p><form method=post action='/live/bank/transactions/{i}'><button>Vis posteringer</button></form></section>");
                }
                return Page(html+"<form method=post action='/live/bank/close'><button>Luk visning</button></form>");
            }
            var names=(await Directory(c.RequestAborted)).Keys;
            if(names.Count==0) return Page("<p>Ingen danske banker fundet.</p>");
            return Page(ConnectForm(names,"Kun læseadgang til konti, saldi og posteringer. Godkend hos banken. Alfred gemmer kun forbindelsen i hukommelsen i 30 minutter."));
        });
        routes.MapPost("/connect",async (HttpContext c) => {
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
        routes.MapGet("/callback",async (HttpContext c) => {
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
        if(store!=null) routes.MapGet("/accounts/{id:long}",async (HttpContext c,long id) => {
            var (html,status)=await SavedBankPages.Postings(factory!,id,c.Request.Query,c.RequestAborted);
            return Page(html,status);
        });
        routes.MapPost("/transactions/{index:int}",async (HttpContext c,int index) => {
            if(!cache.TryGetValue(Key(c),out JsonArray? accounts)||accounts==null||index<0||index>=accounts.Count) return Page(retry,400);
            var uid=Uri.EscapeDataString(accounts[index]!["uid"]!.ToString());
            var result=await Call($"accounts/{uid}/transactions?date_from={DateTime.UtcNow.AddDays(-30):yyyy-MM-dd}",c.RequestAborted);
            var rows=result["transactions"]!.AsArray();
            var html=new StringBuilder("<a href='/live/bank'>Alle konti</a><h2>Seneste 30 dage · første side</h2>");
            if(rows.Count==0) html.Append("<p>Ingen posteringer</p>");
            foreach(var item in rows) {
                var date=H(item!["booking_date"]?.ToString());
                var text=H(item["remittance_information"]?.AsArray().FirstOrDefault()?.ToString() ?? item["creditor"]?["name"]?.ToString());
                var amount=Amount(item["transaction_amount"],item["credit_debit_indicator"]?.ToString()=="DBIT");
                html.Append($"<section>{date}<h2>{text}</h2><strong>{amount}</strong></section>");
            }
            return Page(html.ToString());
        });
        routes.MapPost("/close",(HttpContext c) => {
            cache.Remove(Key(c));
            c.Response.Cookies.Delete(Cookie,new CookieOptions {Path=Home});
            return Results.Redirect("/live");
        });
    }
}
