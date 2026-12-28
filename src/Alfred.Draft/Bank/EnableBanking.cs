using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;

public sealed class BankApiException(int status, string? code) : HttpRequestException("Provider request failed")
{
    public int Status => status;
    public string? Code => code;
    public bool NeedsConsent => code is "EXPIRED_SESSION" or "CLOSED_SESSION" or "REVOKED_SESSION"
        or "SESSION_DOES_NOT_EXIST" or "WRONG_SESSION_STATUS";
}

// Read-only account information calls, signed with the application's private key.
public sealed class EnableBanking : IDisposable
{
    readonly IConfigurationSection config;
    readonly HttpClient api;

    public EnableBanking(IConfiguration configuration, HttpMessageHandler? handler = null)
    {
        config = configuration.GetSection("Bank");
        api = new HttpClient(handler ?? new HttpClientHandler {AllowAutoRedirect=false, UseCookies=false})
        {
            BaseAddress = new Uri("https://api.enablebanking.com/"), Timeout = TimeSpan.FromMinutes(5)
        };
    }

    public string RedirectUri => config["RedirectUri"] ?? "";

    public bool Configured => Guid.TryParse(config["ApplicationId"], out _)
        && (!string.IsNullOrWhiteSpace(config["PrivateKey"]) || File.Exists(config["PrivateKeyPath"]))
        && Uri.TryCreate(config["RedirectUri"], UriKind.Absolute, out var callback)
        && callback.AbsolutePath == "/live/bank/callback" && (callback.Scheme=="https" ||
            (callback.Scheme=="http" && callback.IsLoopback && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME"))));

    // The browser headers of an owner who asked for the data just now. With them the bank does not count the call
    // against the few it allows when nobody is present. Background work sends none.
    public AsyncLocal<IReadOnlyDictionary<string,string>?> Present { get; } = new();

    public Task<JsonNode> Call(string path, CancellationToken ct, object? data = null, TimeSpan? timeout = null) =>
        Send(path, ct, data, timeout, data == null && path.StartsWith("accounts/", StringComparison.Ordinal) ? Present.Value : null);

    // A data call answered as it came: the status and the untouched body, refusals too.
    public async Task<(int Status, string Body)> Raw(string path, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        var present = Present.Value;
        using var res = await Request(path, limit.Token, null, present);
        var body = await res.Content.ReadAsStringAsync(limit.Token);
        // As for the other calls: a bank that wants a header a browser does not give takes the call as unattended.
        if (present != null && !res.IsSuccessStatusCode && (body.Contains("\"PSU_HEADER_NOT_PROVIDED\"") || body.Contains("\"PSU_HEADER_INVALID\"")))
        {
            using var again = await Request(path, limit.Token, null, null);
            return ((int)again.StatusCode, await again.Content.ReadAsStringAsync(limit.Token));
        }
        return ((int)res.StatusCode, body);
    }

    async Task<HttpResponseMessage> Request(string path, CancellationToken ct, object? data, IReadOnlyDictionary<string,string>? present)
    {
        static string Encode(object part) => WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(part));
        long iat = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var unsigned = Encode(new {typ="JWT",alg="RS256",kid=Guid.Parse(config["ApplicationId"]!)})+"."+
            Encode(new {iss="enablebanking.com",aud="api.enablebanking.com",iat, exp=iat+300});
        using var rsa = RSA.Create();
        rsa.ImportFromPem(config["PrivateKey"] ?? await File.ReadAllTextAsync(config["PrivateKeyPath"]!,ct));
        var sig = rsa.SignData(Encoding.ASCII.GetBytes(unsigned),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        using var req = new HttpRequestMessage(data==null ? HttpMethod.Get : HttpMethod.Post,path);
        req.Headers.Authorization = new("Bearer",unsigned+"."+WebEncoders.Base64UrlEncode(sig));
        if(data!=null) req.Content=JsonContent.Create(data);
        foreach(var (name,value) in present ?? new Dictionary<string,string>()) req.Headers.TryAddWithoutValidation(name,value);
        return await api.SendAsync(req,ct);
    }

    async Task<JsonNode> Send(string path, CancellationToken ct, object? data, TimeSpan? timeout, IReadOnlyDictionary<string,string>? present)
    {
        // Long history pages may take longer than the other calls.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(30));
        ct = limit.Token;
        using var res = await Request(path, ct, data, present);
        if(!res.IsSuccessStatusCode)
        {
            // Keep only the machine-readable error code. Bodies can contain account data.
            string? code = null;
            try { code = (await res.Content.ReadFromJsonAsync<JsonNode>(ct))?["error"]?.ToString(); }
            catch(Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException) { }
            // A bank that wants a header a browser does not give takes the call as an unattended one instead.
            if(present != null && code is "PSU_HEADER_NOT_PROVIDED" or "PSU_HEADER_INVALID")
                return await Send(path, ct, data, timeout, null);
            throw new BankApiException((int)res.StatusCode, code);
        }
        return (await res.Content.ReadFromJsonAsync<JsonNode>(ct))!;
    }

    public void Dispose() => api.Dispose();
}
