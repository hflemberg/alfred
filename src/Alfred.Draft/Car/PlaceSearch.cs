using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;

// What the page asks: a text or a kind of place, what the map shows, and how many answers.
public sealed record PlaceQuery(string? Q, string? Include, double? Lat, double? Lon, int? Zoom, string? Bbox, int? Limit);

// Searches go through the app, so the search service sees neither the owner's address nor the browser. The service is
// Photon or one that answers like it. No text is logged. See docs/place-search.md.
public sealed class PlaceSearch(HttpClient http, Uri service, Uri? reverse = null)
{
    // The service answers positions beside its search: /api/ and /reverse.
    readonly Uri reverse = reverse ?? new Uri(service, "../reverse");
    const int Remembered = 200, LargestAnswer = 2_000_000;
    static readonly TimeSpan Kept = TimeSpan.FromHours(1);
    // Fair use of the public service: at most two questions a second over time, with room for a short burst.
    readonly TokenBucketRateLimiter limiter = new(new()
    {
        TokenLimit = 10, TokensPerPeriod = 2, ReplenishmentPeriod = TimeSpan.FromSeconds(1), QueueLimit = 10,
        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
    });
    readonly Dictionary<string, (DateTime At, byte[] Answer)> answers = [];

    public static PlaceSearch Create(IConfiguration config) => new(new HttpClient
        { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = LargestAnswer },
        new Uri(config["Search:Url"] is { Length: > 0 } url ? url : "https://photon.komoot.io/api/"),
        config["Search:ReverseUrl"] is { Length: > 0 } other ? new Uri(other) : null);

    public static bool Valid(PlaceQuery query)
    {
        var text = !string.IsNullOrWhiteSpace(query.Q) && query.Q.Length <= 200;
        var kind = query.Include != null && Regex.IsMatch(query.Include, @"\Aosm\.[a-z_]{1,40}\.[a-z_]{1,40}\z");
        if ((query.Q != null && !text) || (query.Include != null && !kind) || !(text || kind)) return false;
        if (query.Lat is < -90 or > 90 || query.Lon is < -180 or > 180 || query.Zoom is < 0 or > 22 || query.Limit is < 1 or > 50)
            return false;
        return query.Bbox == null || query.Bbox.Split(',') is { Length: 4 } sides && sides.All(side =>
            double.TryParse(side, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && Math.Abs(value) <= 540);
    }

    // The service's answer, or the status to give the page instead.
    public Task<(byte[]? Answer, int Status)> Ask(PlaceQuery query, CancellationToken ct)
    {
        var parameters = new (string Name, object? Value)[]
        {
            ("q", query.Q), ("include", query.Include), ("lat", query.Lat), ("lon", query.Lon), ("zoom", query.Zoom),
            ("bbox", query.Bbox), ("limit", query.Limit), ("lang", "default"),
        };
        var asked = string.Join("&", parameters.Where(p => p.Value != null)
            .Select(p => p.Name + "=" + Uri.EscapeDataString(Convert.ToString(p.Value, CultureInfo.InvariantCulture)!)));
        return Fetch(new UriBuilder(service) { Query = asked }.Uri, ct);
    }

    // What stands at a position.
    public Task<(byte[]? Answer, int Status)> Reverse(double lat, double lon, CancellationToken ct) =>
        Fetch(new UriBuilder(reverse) { Query = string.Create(CultureInfo.InvariantCulture, $"lat={lat:F6}&lon={lon:F6}&lang=default") }.Uri, ct);

    async Task<(byte[]? Answer, int Status)> Fetch(Uri address, CancellationToken ct)
    {
        var asked = address.AbsoluteUri;
        lock (answers)
            if (answers.TryGetValue(asked, out var known) && DateTime.UtcNow - known.At < Kept) return (known.Answer, 200);

        using var lease = await limiter.AcquireAsync(1, ct);
        if (!lease.IsAcquired) return (null, StatusCodes.Status429TooManyRequests);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.UserAgent.ParseAdd("alfred-search/1.0");
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return (null, StatusCodes.Status502BadGateway);
            var answer = await response.Content.ReadAsByteArrayAsync(ct);
            using (var json = JsonDocument.Parse(answer))
                if (!json.RootElement.TryGetProperty("features", out _)) return (null, StatusCodes.Status502BadGateway);
            lock (answers)
            {
                if (answers.Count >= Remembered) answers.Remove(answers.MinBy(a => a.Value.At).Key);
                answers[asked] = (DateTime.UtcNow, answer);
            }
            return (answer, 200);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or InvalidOperationException
            || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            // The message would hold the address, and with it the search text.
            return (null, StatusCodes.Status502BadGateway);
        }
    }
}
