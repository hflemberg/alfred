using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

// Short-lived tokens are cached only inside this owner-only host process.
public sealed class DriveFederation
{
    readonly HttpClient http;
    readonly Uri managedIdentity;
    readonly string header, audience, account;
    readonly SemaphoreSlim refresh = new(1,1);
    DateTimeOffset expires;
    string? cached;

    public static DriveFederation FromEnvironment(HttpClient client)
    {
        static string Read(string name) => Environment.GetEnvironmentVariable(name) is {Length:>0} value
            ? value : throw new InvalidDataException();
        return new(client, Read("IDENTITY_ENDPOINT"), Read("IDENTITY_HEADER"),
            Read("ALFRED_DRIVE_AZURE_RESOURCE"), Read("ALFRED_DRIVE_WIF_AUDIENCE"),
            Read("ALFRED_DRIVE_SERVICE_ACCOUNT"));
    }

    public DriveFederation(HttpClient client,string endpoint,string identityHeader,string resource,string provider,string email)
    {
        if(!Regex.IsMatch(provider,@"\A//iam\.googleapis\.com/projects/[0-9]+/locations/global/workloadIdentityPools/[a-z0-9-]+/providers/[a-z0-9-]+\z") ||
           !Regex.IsMatch(email,@"\A[a-z0-9-]+@[a-z0-9-]+\.iam\.gserviceaccount\.com\z"))
            throw new InvalidDataException();
        http=client;
        managedIdentity=new Uri(endpoint+"?api-version=2019-08-01&resource="+Uri.EscapeDataString(resource));
        header=identityHeader;
        audience=provider;
        account=email;
    }

    async Task<JsonElement> Send(HttpRequestMessage req,CancellationToken ct)
    {
        using var res=await http.SendAsync(req,ct);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    public async Task<string> Token(CancellationToken ct)
    {
        await refresh.WaitAsync(ct);
        try
        {
            if(cached!=null && expires>DateTimeOffset.UtcNow.AddMinutes(2)) return cached;
            var made=await Mint("https://www.googleapis.com/auth/drive.readonly",ct);
            expires=made.Expires;
            return cached=made.Token;
        }
        finally { refresh.Release(); }
    }

    // Only for moving a deleted picture. It is asked for each time and never kept, so reading stays read-only.
    public async Task<string> WriteToken(CancellationToken ct) =>
        (await Mint("https://www.googleapis.com/auth/drive",ct)).Token;

    async Task<(string Token,DateTimeOffset Expires)> Mint(string scope,CancellationToken ct)
    {
            using var azure = new HttpRequestMessage(HttpMethod.Get,managedIdentity);
            azure.Headers.Add("X-IDENTITY-HEADER",header);
            var assertion=(await Send(azure,ct)).GetProperty("access_token").GetString();
            using var exchange = new HttpRequestMessage(HttpMethod.Post,"https://sts.googleapis.com/v1/token");
            exchange.Content=JsonContent.Create(new {
                audience, grantType="urn:ietf:params:oauth:grant-type:token-exchange",
                requestedTokenType="urn:ietf:params:oauth:token-type:access_token",
                subjectTokenType="urn:ietf:params:oauth:token-type:jwt", subjectToken=assertion,
                scope="https://www.googleapis.com/auth/cloud-platform"
            });
            var federated=(await Send(exchange,ct)).GetProperty("access_token").GetString();
            using var generate=new HttpRequestMessage(HttpMethod.Post,
                $"https://iamcredentials.googleapis.com/v1/projects/-/serviceAccounts/{account}:generateAccessToken");
            generate.Headers.Authorization=new AuthenticationHeaderValue("Bearer",federated);
            generate.Content=JsonContent.Create(new {
                scope=new[]{scope}, lifetime="3600s"
            });
            var result=await Send(generate,ct);
            var token=result.GetProperty("accessToken").GetString();
            if(string.IsNullOrEmpty(token)) throw new InvalidDataException();
            return (token,result.GetProperty("expireTime").GetDateTimeOffset());
    }
}
