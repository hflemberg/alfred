using System.Net;
using System.Reflection;

var builder = WebApplication.CreateBuilder(args);
var local = builder.Configuration.GetValue<bool>("local-draft");
var azure = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME"));
var hasOwner = Guid.TryParse(Environment.GetEnvironmentVariable("ALFRED_OWNER_ID"), out var owner)
    && owner != Guid.Empty;
var page = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "index.html"));
var revision = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
var app = builder.Build();

app.Use(async (context, next) =>
{
    var remote = context.Connection.RemoteIpAddress;
    // App Service Easy Auth must require sign-in and strip caller-provided identity headers.
    var headers = context.Request.Headers;
    bool allowed = azure
        ? hasOwner && headers["X-MS-CLIENT-PRINCIPAL-IDP"] == "aad"
            && Guid.TryParse(headers["X-MS-CLIENT-PRINCIPAL-ID"], out var id) && id == owner
        : local && remote != null && IPAddress.IsLoopback(remote);

    context.Response.Headers.CacheControl = "no-store";
    if (!allowed)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    await next();
});

app.MapGet("/", () => Results.Bytes(page, "text/html; charset=utf-8"));
app.MapGet("/health", () => Results.Ok(new { status = "ready", revision }));
app.Run();
