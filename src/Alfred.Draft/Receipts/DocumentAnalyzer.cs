using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

public sealed class AnalyzerException(AnalyzerFailure failure) : Exception
{
    public AnalyzerFailure Failure { get; } = failure;
}
public enum AnalyzerFailure { Failed, Throttled, Refused }

// Azure Document Intelligence, prebuilt receipt model. One image at a time, paced for the free tier.
public sealed class DocumentAnalyzer(HttpClient http, Uri endpoint, Func<CancellationToken,Task<string>> token, TimeSpan pace, ILogger log)
{
    const string Version = "?api-version=2024-11-30";
    readonly string model = endpoint.AbsoluteUri + "documentintelligence/documentModels/prebuilt-receipt";
    readonly SemaphoreSlim gate = new(1, 1);
    DateTimeOffset notBefore;

    // Set after the service asks for a pause.
    public bool CoolingDown => notBefore > DateTimeOffset.UtcNow;
    public void Resume() => notBefore = default;

    public static bool ValidEndpoint(string? value) =>
        value != null && Regex.IsMatch(value, @"\Ahttps://[a-z0-9-]+\.cognitiveservices\.azure\.com/\z");

    async Task<HttpResponseMessage> Send(HttpMethod method, string url, CancellationToken ct, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await token(ct));
        return await http.SendAsync(request, ct);
    }

    static TimeSpan Wait(HttpResponseMessage response) =>
        response.Headers.RetryAfter?.Delta ?? (response.Headers.RetryAfter?.Date - DateTimeOffset.UtcNow) ?? TimeSpan.FromSeconds(10);

    // Returns the analyzeResult JSON. The service's own copy is deleted afterwards.
    public async Task<string> Analyze(byte[] image, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (CoolingDown) throw new AnalyzerException(AnalyzerFailure.Throttled);
            await Task.Delay(pace, ct);
            using var body = new ByteArrayContent(image);
            body.Headers.ContentType = new("application/octet-stream");
            using var submit = await Send(HttpMethod.Post, model + ":analyze" + Version, ct, body);
            if (submit.StatusCode == HttpStatusCode.TooManyRequests)
            {
                notBefore = DateTimeOffset.UtcNow + Wait(submit);
                throw new AnalyzerException(AnalyzerFailure.Throttled);
            }
            // 403 covers both a used-up free quota and a missing role assignment.
            if (submit.StatusCode == HttpStatusCode.Forbidden) throw new AnalyzerException(AnalyzerFailure.Refused);
            // The token is only ever sent back to the configured resource.
            if (submit.StatusCode != HttpStatusCode.Accepted
                || !submit.Headers.TryGetValues("Operation-Location", out var locations)
                || locations.FirstOrDefault() is not { } operation
                || !operation.StartsWith(model + "/analyzeResults/", StringComparison.OrdinalIgnoreCase))
                throw new AnalyzerException(AnalyzerFailure.Failed);
            try { return await Poll(operation, ct); }
            finally { await Delete(operation); }
        }
        finally { gate.Release(); }
    }

    async Task<string> Poll(string operation, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            await Task.Delay(pace, ct);
            using var response = await Send(HttpMethod.Get, operation, ct);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var wait = Wait(response);
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(wait.TotalSeconds, 0, 30)), ct);
                continue;
            }
            if (!response.IsSuccessStatusCode) break;
            var result = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct));
            var status = result?["status"]?.ToString();
            if (status == "succeeded" && result!["analyzeResult"] is { } analyzed) return analyzed.ToJsonString();
            if (status is not ("running" or "notStarted")) break;
        }
        throw new AnalyzerException(AnalyzerFailure.Failed);
    }

    // Best effort: the service removes results after 24 hours anyway. A failure is logged without the result address.
    async Task Delete(string operation)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            var status = HttpStatusCode.TooManyRequests;
            for (var attempt = 0; attempt < 3 && status == HttpStatusCode.TooManyRequests; attempt++)
            {
                await Task.Delay(pace, limit.Token);
                using var response = await Send(HttpMethod.Delete, operation, limit.Token);
                if (response.IsSuccessStatusCode) return;
                status = response.StatusCode;
            }
            log.LogWarning("Receipt result deletion failed {Status}", (int)status);
        }
        catch (Exception e) { log.LogWarning("Receipt result deletion failed {Type}", e.GetType().Name); }
    }
}
