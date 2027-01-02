using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

sealed class FederationChecks : HttpMessageHandler
{
    const string Audience="//iam.googleapis.com/projects/123456789/locations/global/workloadIdentityPools/alfred/providers/test";
    int calls;
    bool deny;

    public static async Task Run()
    {
        var handler = new FederationChecks();
        using var http = new HttpClient(handler);
        DriveFederation Create() => new(http,"http://127.0.0.1:4141/msi/token","platform",
            "api://sample",Audience,"sample@demo.iam.gserviceaccount.com");
        var auth = Create();
        var answers = await Task.WhenAll(Enumerable.Range(0,8).Select(_=>auth.Token(default)));
        if(answers.Any(a=>a!="readonly") || handler.calls!=3) throw new Exception("Cache failure");
        // Writing is asked for by itself, and never answered from the reading token.
        if(await auth.WriteToken(default)!="write" || await auth.Token(default)!="readonly" || handler.calls!=6)
            throw new Exception("Write scope failure");
        handler.calls=3;
        handler.deny=true;
        try { await Create().Token(default); throw new Exception("Denied exchange accepted"); }
        catch(HttpRequestException) { if(handler.calls!=5) throw new Exception("Unexpected API call"); }
        Console.WriteLine("Federated identity and scope checks passed.");
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
    {
        calls++;
        var uri=req.RequestUri!;
        bool platform=req.Headers.Contains("X-IDENTITY-HEADER");
        string bearer=req.Headers.Authorization?.Parameter ?? "";
        if(uri.Host=="127.0.0.1" && req.Method==HttpMethod.Get && platform && bearer=="" &&
            uri.Query.Contains("resource=api%3A%2F%2Fsample") && uri.Query.Contains("2019-08-01"))
            return Reply(new {access_token="assertion"});
        var payload=await req.Content!.ReadFromJsonAsync<JsonElement>(ct);
        if(uri.AbsoluteUri=="https://sts.googleapis.com/v1/token" && !platform && bearer=="" &&
            payload.GetProperty("audience").GetString()==Audience && payload.GetProperty("subjectToken").GetString()=="assertion")
            return deny ? new HttpResponseMessage(HttpStatusCode.Forbidden) : Reply(new {access_token="federated"});
        if(uri.AbsoluteUri=="https://iamcredentials.googleapis.com/v1/projects/-/serviceAccounts/sample@demo.iam.gserviceaccount.com:generateAccessToken"
            && !platform && bearer=="federated" && payload.GetProperty("scope").GetArrayLength()==1)
        {
            var scope=payload.GetProperty("scope")[0].GetString();
            if(scope is "https://www.googleapis.com/auth/drive.readonly" or "https://www.googleapis.com/auth/drive")
                return Reply(new {accessToken=scope.EndsWith(".readonly") ? "readonly" : "write",expireTime=DateTimeOffset.UtcNow.AddMinutes(50)});
        }
        throw new Exception("Unexpected token exchange");
    }
    static HttpResponseMessage Reply(object data) => new(HttpStatusCode.OK) {Content=JsonContent.Create(data)};
}
