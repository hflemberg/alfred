using System.Net;

// Who may call, which headers answers carry, and the same-origin check on writes. The browser test host uses it too.
public static class OwnerGuard
{
    public static void UseOwnerGuard(this WebApplication app, bool azure, bool local, Guid? owner)
    {
        app.Use(async (context, next) =>
        {
            var remote = context.Connection.RemoteIpAddress;
            // App Service Easy Auth must require sign-in and strip caller-provided identity headers.
            var headers = context.Request.Headers;
            bool allowed = azure
                ? owner != null && headers["X-MS-CLIENT-PRINCIPAL-IDP"] == "aad"
                    && Guid.TryParse(headers["X-MS-CLIENT-PRINCIPAL-ID"], out var id) && id == owner
                : local && remote != null && IPAddress.IsLoopback(remote)
                    && context.Request.Host.Host is "127.0.0.1" or "localhost" or "[::1]";

            context.Response.Headers.CacheControl = "no-store";
            // Bank and receipt forms need a real Origin header. strict-origin keeps paths and filters out of the referrer,
            // and the callback address with its code sends none at all.
            context.Response.Headers["Referrer-Policy"] =
                context.Request.Path.StartsWithSegments("/live/bank/callback") ? "no-referrer" : "strict-origin";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["X-Frame-Options"] = "DENY";
            context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; script-src 'self'; style-src 'self'; "
                // Only the Bil page shows a map, so only it may load OpenStreetMap's tiles.
                + "img-src 'self' data:" + (context.Request.Path.StartsWithSegments("/bil") ? " https://tile.openstreetmap.org" : "")
                + "; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'";
            if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
            {
                var origin = (azure ? "https" : context.Request.Scheme) + "://" + context.Request.Host.Value;
                allowed &= headers.Origin == origin && headers["Sec-Fetch-Site"] != "cross-site";
            }
            if (!allowed)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            await next();
        });
    }
}
