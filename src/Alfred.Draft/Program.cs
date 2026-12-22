using System.Net;
using System.Reflection;
using System.Text;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
// URLs can contain provider authorization codes. Only log host lifecycle events.
// Alfred's own messages carry only status codes, never data.
builder.Logging.AddFilter((category, level) => category == "Microsoft.Hosting.Lifetime"
    || (category == typeof(BankStore).FullName && level >= LogLevel.Information));
builder.Services.AddReceiptServices();
var local = builder.Configuration.GetValue<bool>("local-draft");
var azure = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME"));
var hasOwner = Guid.TryParse(Environment.GetEnvironmentVariable("ALFRED_OWNER_ID"), out var owner)
    && owner != Guid.Empty;
if (builder.Configuration.GetValue<bool>("migrate"))
{
    await DataSetup.Migrate(builder.Configuration);
    return;
}
builder.Services.AddAlfredData(builder.Configuration, azure);
if (!string.IsNullOrWhiteSpace(builder.Configuration["Alfred:Database"])
    && new EnableBanking(builder.Configuration).Configured)
{
    builder.Services.AddSingleton<EnableBanking>(_ => new EnableBanking(builder.Configuration));
    builder.Services.AddSingleton<BankStore>();
    builder.Services.AddHostedService<BankSyncWorker>();
}
var page = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "index.html"));
var hub = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "live.html"));
var revision = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
var app = builder.Build();
app.UseExceptionHandler(error => error.Run(context =>
{
    context.Response.StatusCode = 500;
    context.Response.Headers.CacheControl = "no-store";
    return context.Response.WriteAsync("Tjenesten kunne ikke svare. Prøv igen senere.");
}));

app.Use(async (context, next) =>
{
    var remote = context.Connection.RemoteIpAddress;
    // App Service Easy Auth must require sign-in and strip caller-provided identity headers.
    var headers = context.Request.Headers;
    bool allowed = azure
        ? hasOwner && headers["X-MS-CLIENT-PRINCIPAL-IDP"] == "aad"
            && Guid.TryParse(headers["X-MS-CLIENT-PRINCIPAL-ID"], out var id) && id == owner
        : local && remote != null && IPAddress.IsLoopback(remote)
            && context.Request.Host.Host is "127.0.0.1" or "localhost" or "[::1]";

    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers["Referrer-Policy"] =
        context.Request.Path.StartsWithSegments("/live/bank") && !context.Request.QueryString.HasValue
            ? "same-origin" : "no-referrer";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    if (context.Request.Path.StartsWithSegments("/live"))
    {
        context.Response.Headers.ContentSecurityPolicy =
            "default-src 'none'; style-src 'unsafe-inline'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'none'";
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            var origin = (azure ? "https" : context.Request.Scheme) + "://" + context.Request.Host.Value;
            allowed &= headers.Origin == origin && headers["Sec-Fetch-Site"] != "cross-site";
        }
    }
    if (!allowed)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    await next();
});

app.MapGet("/", () => Results.Bytes(page, "text/html; charset=utf-8"));
app.MapGet("/live", async (IServiceProvider services, CancellationToken ct) => Results.Content(Encoding.UTF8.GetString(hub)
    .Replace("<!--notice-->", await SavedBankPages.HubNotice(services.GetService<BankStore>(), ct)),
    "text/html; charset=utf-8"));
app.MapReceiptRoutes();
app.MapBankRoutes();
app.MapGet("/health", async (IServiceProvider services, CancellationToken ct) =>
{
    var factory = services.GetService<IDbContextFactory<AlfredDb>>();
    if (factory == null) return Results.Ok(new { status = "ready", revision, database = "off" });
    await using var db = await factory.CreateDbContextAsync(ct);
    // A pending-migration query also proves that the app identity can sign in and read.
    var ready = await db.Database.CanConnectAsync(ct) && !(await db.Database.GetPendingMigrationsAsync(ct)).Any();
    return Results.Json(new { status = ready ? "ready" : "degraded", revision, database = ready ? "ready" : "unavailable" },
        statusCode: ready ? 200 : 503);
});
app.Run();
