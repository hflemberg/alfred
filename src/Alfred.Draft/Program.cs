using System.Reflection;
using System.Text;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddFilter(AlfredLogging.Allows);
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
builder.Services.AddReceiptPipeline(builder.Configuration, azure);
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

app.UseOwnerGuard(azure, local, hasOwner ? owner : null);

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
