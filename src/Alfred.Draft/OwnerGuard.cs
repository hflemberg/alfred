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
            var path = context.Request.Path;
            context.Response.Headers["Referrer-Policy"] =
                (path.StartsWithSegments("/live/bank") && !path.StartsWithSegments("/live/bank/callback"))
                || path.StartsWithSegments("/live/receipts") ? "strict-origin" : "no-referrer";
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
    }
}
