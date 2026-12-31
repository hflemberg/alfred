using System.Net;

// Every request to Aula or a week plan, redirects included, passes this list. Nothing else leaves: exact hosts, exact
// paths and on Aula's API only methods that read. No thread can be opened, so nothing is marked as read.
public sealed class AulaGuard(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    public const string Login = "login.aula.dk", Api = "www.aula.dk",
        EasyIq = "api.easyiqcloud.dk", Portal = "skoleportal.easyiqcloud.dk";
    public const string TokenPath = "/simplesaml/module.php/oidc/token.php";

    static readonly string[] AulaGet =
    [
        "profiles.getProfilesByLogin", "profiles.getProfileContext", "presence.getClosedDays",
        "posts.getAllPosts", "messaging.getThreads", "aulaToken.getAulaToken"
    ];
    // A query with a body. It changes nothing.
    const string AulaPost = "calendar.getEventsByProfileIdsAndResourceIds";

    public static bool Allows(HttpMethod method, Uri url)
    {
        if (url.Scheme != "https" || !url.IsDefaultPort || url.UserInfo.Length > 0) return false;
        var get = method == HttpMethod.Get;
        var post = method == HttpMethod.Post;
        var path = url.AbsolutePath;
        return url.Host switch
        {
            Login => post && path == TokenPath && url.Query.Length == 0,
            Api => IsApiPath(path) && Methods(url.Query) is [var call]
                && (get ? AulaGet.Contains(call) : post && call == AulaPost),
            EasyIq => post && path == "/api/aula/weekplaninfo",
            Portal => (post && path is "/Aula/AuthenticateAulaUser" or "/Aula/SwitchChild")
                || (get && path is "/Aula/GetChildren" or "/Calendar/CalendarGetWeekplanEvents"),
            _ => false
        };
    }

    // /api/v25 and later versions, nothing else.
    static bool IsApiPath(string path) => path.StartsWith("/api/v", StringComparison.Ordinal)
        && path.Length is > 6 and <= 9 && path.AsSpan(6).IndexOfAnyExceptInRange('0', '9') < 0;

    static List<string> Methods(string query) => query.TrimStart('?').Split('&')
        .Select(part => part.Split('=', 2))
        .Where(part => Uri.UnescapeDataString(part[0]).Equals("method", StringComparison.OrdinalIgnoreCase))
        .Select(part => part.Length == 2 ? Uri.UnescapeDataString(part[1]) : "").ToList();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        for (var hop = 0; ; hop++)
        {
            if (request.RequestUri is not { } url || !Allows(request.Method, url))
                throw new AulaBlockedException();
            var response = await base.SendAsync(request, ct);
            // Only a read follows a redirect, and only to an address on the list.
            if (hop >= 5 || request.Method != HttpMethod.Get || response.Headers.Location is not { } location
                || response.StatusCode is not (HttpStatusCode.Moved or HttpStatusCode.Found
                    or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
                return response;
            var next = new HttpRequestMessage(HttpMethod.Get, new Uri(url, location));
            foreach (var header in request.Headers) next.Headers.TryAddWithoutValidation(header.Key, header.Value);
            // A widget token is for the host it was sent to.
            if (next.RequestUri!.Host != url.Host) next.Headers.Authorization = null;
            response.Dispose();
            request = next;
        }
    }
}

// The message holds no address: Aula's addresses can carry a token.
public sealed class AulaBlockedException() : Exception("A request outside the read-only list was stopped.");
