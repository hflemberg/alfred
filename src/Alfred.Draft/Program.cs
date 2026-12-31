using System.Reflection;
using Alfred.Calendar;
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
CalendarCredentials.Register(builder.Services, builder.Configuration);
builder.Services.AddReceiptPipeline(builder.Configuration, azure);
builder.Services.AddChargePoints(builder.Configuration);
builder.Services.AddTripLog(builder.Configuration);
// Read-only, and idle until the owner has logged in. The same clock as the pages.
builder.Services.AddSingleton(sp => new AulaSync(new AulaStore(sp.GetRequiredService<IDbContextFactory<AlfredDb>>(),
    sp.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(), TimeProvider.System),
    TimeProvider.System, sp.GetRequiredService<ILogger<AulaSync>>()));
builder.Services.AddSingleton<AulaSignal>();
builder.Services.AddHostedService<AulaWorker>();
// Alfred's model is only there when the settings name one. The app identity signs in without a key.
var assistant = ModelSettings.From(builder.Configuration);
if (assistant.Valid) builder.Services.AddSingleton<IAssistantModel>(_ => FoundryModel.Create(assistant, azure));
if (new EnableBanking(builder.Configuration).Configured)
{
    builder.Services.AddSingleton<EnableBanking>(_ => new EnableBanking(builder.Configuration));
    builder.Services.AddSingleton<BankStore>();
    builder.Services.AddHostedService<BankSyncWorker>();
}
var revision = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
var app = builder.Build();
app.UseExceptionHandler(error => error.Run(context =>
{
    context.Response.StatusCode = 500;
    context.Response.Headers.CacheControl = "no-store";
    return context.Response.WriteAsync("Tjenesten kunne ikke svare. Prøv igen senere.");
}));

app.UseOwnerGuard(azure, local, hasOwner ? owner : null);

var drive = app.MapReceiptRoutes();
var bank = app.MapBankRoutes();
app.MapSections(bank.Notice, drive, bank.Settings);
app.MapGet("/health", async (IDbContextFactory<AlfredDb> factory, CancellationToken ct) =>
{
    await using var db = await factory.CreateDbContextAsync(ct);
    // A pending-migration query also proves that the app identity can sign in and read.
    var ready = await db.Database.CanConnectAsync(ct) && !(await db.Database.GetPendingMigrationsAsync(ct)).Any();
    return Results.Json(new { status = ready ? "ready" : "degraded", revision, database = ready ? "ready" : "unavailable" },
        statusCode: ready ? 200 : 503);
});
app.Run();
