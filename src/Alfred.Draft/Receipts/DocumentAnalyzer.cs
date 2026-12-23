using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

public sealed class AnalyzerException(AnalyzerFailure failure, bool accepted = false, Exception? cause = null) : Exception(null, cause)
{
    public AnalyzerFailure Failure { get; } = failure;
    // Only an accepted request (202) is read, and billed, by the service.
    public bool Accepted { get; } = accepted;
}
// Rejected concerns one file, and Failed one request that may or may not be the file's fault.
// The others concern the service and would hit every file.
public enum AnalyzerFailure { Failed, Rejected, Throttled, Refused, Unavailable }

// Azure Document Intelligence, prebuilt receipt model. One image at a time, paced for the free tier.
public sealed class DocumentAnalyzer(HttpClient http, Uri endpoint, Func<CancellationToken,Task<string>> token, TimeSpan pace, ILogger log)
{
    const string Version = "?api-version=2024-11-30";
    readonly string model = endpoint.AbsoluteUri + "documentintelligence/documentModels/prebuilt-receipt";
    readonly SemaphoreSlim gate = new(1, 1);
    DateTimeOffset notBefore, retryAt;
    int failures;

    // Set after the service asks for a pause.
    public bool CoolingDown => notBefore > DateTimeOffset.UtcNow;
    // Set after the service could not be used. Background rounds wait; the owner can still try a file.
    public bool BackingOff => CoolingDown || retryAt > DateTimeOffset.UtcNow;
    public void Resume() => (notBefore, retryAt, failures) = (default, default, 0);

    // 30 minutes, doubling up to six hours while it keeps failing.
    public void BackOff() => retryAt = DateTimeOffset.UtcNow + TimeSpan.FromMinutes(Math.Min(360, 30 << Math.Min(failures++, 4)));

    public static bool ValidEndpoint(string? value) =>
        value != null && Regex.IsMatch(value, @"\Ahttps://[a-z0-9-]+\.cognitiveservices\.azure\.com/\z");

    async Task<HttpResponseMessage> Send(HttpMethod method, string url, CancellationToken ct, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        try
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await token(ct));
            return await http.SendAsync(request, ct);
        }
        // No sign-in, no network or a timeout.
        catch (Exception e) when (!ct.IsCancellationRequested) { throw new AnalyzerException(AnalyzerFailure.Unavailable, cause: e); }
    }

    // The error codes the service uses when the file itself is the problem.
    static bool AboutFile(string? code) =>
        code != null && (code.StartsWith("InvalidContent", StringComparison.Ordinal) || code == "UnsupportedContent");
    static async Task<bool> UnreadableFile(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge) return true;
        if (response.StatusCode != HttpStatusCode.BadRequest) return false;
        try
        {
            var code = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))?["error"]?["innererror"]?["code"]?.ToString();
            return AboutFile(code);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return false; }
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
            try { return await Submit(image, ct); }
            catch (AnalyzerException e) when (e.Failure is AnalyzerFailure.Refused or AnalyzerFailure.Unavailable)
            {
                BackOff();
                throw;
            }
        }
        finally { gate.Release(); }
    }

    async Task<string> Submit(byte[] image, CancellationToken ct)
    {
        using var body = new ByteArrayContent(image);
        body.Headers.ContentType = new("application/octet-stream");
        using var submit = await Send(HttpMethod.Post, model + ":analyze" + Version, ct, body);
        if (submit.StatusCode == HttpStatusCode.TooManyRequests)
        {
            notBefore = DateTimeOffset.UtcNow + Wait(submit);
            throw new AnalyzerException(AnalyzerFailure.Throttled);
        }
        if (submit.StatusCode != HttpStatusCode.Accepted)
            throw new AnalyzerException(await UnreadableFile(submit, ct) ? AnalyzerFailure.Rejected
                // 403 covers both a used-up free quota and a missing role assignment.
                : submit.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ? AnalyzerFailure.Refused
                // A 400 with an unknown code is most likely about this file.
                : submit.StatusCode == HttpStatusCode.BadRequest ? AnalyzerFailure.Failed
                : AnalyzerFailure.Unavailable);
        // The token is only ever sent back to the configured resource.
        if (!submit.Headers.TryGetValues("Operation-Location", out var locations)
            || locations.FirstOrDefault() is not { } operation
            || !operation.StartsWith(model + "/analyzeResults/", StringComparison.OrdinalIgnoreCase))
            throw new AnalyzerException(AnalyzerFailure.Failed, accepted: true);
        try
        {
            var result = await Poll(operation, ct);
            failures = 0;
            retryAt = default;
            return result;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            throw new AnalyzerException((e as AnalyzerException)?.Failure ?? AnalyzerFailure.Failed, accepted: true);
        }
        finally { await Delete(operation); }
    }

    async Task<string> Poll(string operation, CancellationToken ct)
    {
        // The free tier can be slow: up to five minutes. The request is already paid for.
        var waited = System.Diagnostics.Stopwatch.StartNew();
        for (var attempt = 0; attempt < 150 && waited.Elapsed < TimeSpan.FromMinutes(5); attempt++)
        {
            await Task.Delay(pace, ct);
            using var response = await Send(HttpMethod.Get, operation, ct);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var wait = Wait(response);
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(wait.TotalSeconds, 0, 30)), ct);
                continue;
            }
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new AnalyzerException(AnalyzerFailure.Refused);
            if ((int)response.StatusCode >= 500) throw new AnalyzerException(AnalyzerFailure.Unavailable);
            if (!response.IsSuccessStatusCode) break;
            var result = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct));
            var status = result?["status"]?.ToString();
            if (status == "succeeded" && result!["analyzeResult"] is { } analyzed) return analyzed.ToJsonString();
            if (status == "failed" && AboutFile(result?["error"]?["innererror"]?["code"]?.ToString()))
                throw new AnalyzerException(AnalyzerFailure.Rejected);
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
        catch (Exception e) { log.LogWarning("Receipt result deletion failed {Type}", (e.InnerException ?? e).GetType().Name); }
    }
}
