global using System.Net.Http.Json;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

if (args.Length==0) { Checks.Run(); return; }
if (args.Length!=2 || args[0]!="--one-photo" || !Regex.IsMatch(args[1],@"^https://[a-z0-9-]+\.cognitiveservices\.azure\.com/$")) return;
await Trial.Run(args[1]);

static class Trial
{
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect=false,UseCookies=false })
    { Timeout=TimeSpan.FromSeconds(25), MaxResponseContentBufferSize=4_000_000 };
    static string Env(string key)=>Environment.GetEnvironmentVariable(key)??throw new InvalidOperationException();
    static async Task<HttpResponseMessage> Send(string url,string token,HttpMethod? method=null,HttpContent? data=null)
    {
        using var req=new HttpRequestMessage(method??HttpMethod.Get,url){Content=data};
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer",token);
        var result=await Http.SendAsync(req);
        if(result.IsSuccessStatusCode) return result;
        result.Dispose();
        throw new HttpRequestException(null,null,result.StatusCode);
    }
    static async Task<JsonNode> Json(HttpResponseMessage r)=> (await r.Content.ReadFromJsonAsync<JsonNode>())!;
    static decimal? Price(JsonNode? n)=>(decimal?)(n?["valueCurrency"]?["amount"] ?? n?["valueNumber"]);
    public static string Assess(JsonElement raw)
    {
        var fields=JsonNode.Parse(raw.GetRawText())!;
        var store=!string.IsNullOrWhiteSpace((string?)fields["MerchantName"]?["valueString"]);
        var date=DateOnly.TryParse((string?)fields["TransactionDate"]?["valueDate"],out _);
        var total=Price(fields["Total"]);
        var items=fields["Items"]?["valueArray"]?.AsArray()??new JsonArray();
        var rows=items.Select(i=>i?["valueObject"]).ToArray();
        bool descriptions=rows.Length>0 && rows.All(r=>!string.IsNullOrWhiteSpace((string?)r?["Description"]?["valueString"]));
        var values=rows.Select(r=>Price(r?["TotalPrice"])).ToArray();
        bool priced=values.Length>0 && values.All(v=>v.HasValue);
        bool match=priced && total.HasValue && Math.Abs(total.Value-values.Sum()!.Value)<0.01m;
        bool quality=new[]{"MerchantName","TransactionDate","Total"}.All(k=>(double?)fields[k]?["confidence"]>=0.8);
        return $"complete={store && date && total.HasValue} merchant={store} date={date} total={total.HasValue} confident={quality} lines={rows.Length>0} described={descriptions} priced={priced} matches={match}";
    }
    public static async Task Run(string endpoint)
    {
        string stage="start", status="failed";
        bool submitted=false,deleted=false;
        try {
            using var guard=new FileStream("trial.lock",FileMode.CreateNew,FileAccess.Write);
            stage="identity";
            string? ai=null;
            for(int attempt=0;attempt<5;attempt++) {
              try {
            using var req=new HttpRequestMessage(HttpMethod.Get,Env("IDENTITY_ENDPOINT")+"?api-version=2019-08-01&resource=https%3A%2F%2Fcognitiveservices.azure.com%2F");
            req.Headers.Add("X-IDENTITY-HEADER",Env("IDENTITY_HEADER"));
            using var mi=await Http.SendAsync(req);
            ai=(string)(await Json(mi.EnsureSuccessStatusCode()))["access_token"]!; break;
              } catch(Exception) when(attempt<4) { await Task.Delay(10000); }
            }
            if(string.IsNullOrEmpty(ai)) throw new InvalidDataException();
            stage="model";
            var root=endpoint+"documentintelligence/documentModels/prebuilt-receipt";
            const string version="?api-version=2024-11-30";
            using var model=await Send(root+version,ai);
            stage="federation";
            var drive=await DriveFederation.FromEnvironment(Http).Token(default);
            stage="metadata";
            const string files="https://www.googleapis.com/drive/v3/files";
            var folder=Env("ALFRED_DRIVE_FOLDER");
            if(!Regex.IsMatch(folder,"^[a-zA-Z0-9_-]+$"))throw new InvalidDataException();
            var q=Uri.EscapeDataString($"'{folder}' in parents and trashed=false and (mimeType='image/jpeg' or mimeType='image/png')");
            using var list=await Send(files+"?pageSize=100&orderBy=createdTime%20desc&fields=files(id,size,imageMediaMetadata(width,height))&q="+q,drive);
            var photo=(await Json(list))["files"]!.AsArray().First(x=>long.TryParse((string?)x?["size"],out var size) && size is >0 and <=4000000
                && x?["imageMediaMetadata"] is {} meta && (int?)meta["height"] is >=600 and <=10000 && (int?)meta["width"] is >=400 and <=10000);
            var id=Uri.EscapeDataString((string)photo!["id"]!);
            stage="download";
            using var image=await Send(files+"/"+id+"?alt=media",drive);
            var bytes=await image.Content.ReadAsByteArrayAsync();
            try {
                stage="submit";
                using var body=new ByteArrayContent(bytes);
                body.Headers.ContentType=new MediaTypeHeaderValue("application/octet-stream");
                using var submit=await Send(root+":analyze"+version,ai,HttpMethod.Post,body);
                submitted=true;
                var op=submit.Headers.GetValues("Operation-Location").Single();
                if(!op.StartsWith(root+"/analyzeResults/",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
                try {
                    stage="poll";
                    for(var i=0;i<30;i++){
                        await Task.Delay(3500);
                        using var poll=await Send(op,ai);
                        var result=await Json(poll);
                        if((string?)result["status"]=="failed")throw new InvalidDataException();
                        if((string?)result["status"]!="succeeded")continue;
                        stage="validate";
                        var docs=result["analyzeResult"]!["documents"]!.AsArray();
                        if(docs.Count!=1)throw new InvalidDataException();
                        status=Assess(JsonSerializer.SerializeToElement(docs[0]!["fields"]));
                        break;
                    }
                } finally {
                    for(int i=0;i<3 && !deleted;i++) {
                        await Task.Delay(3500);
                        try { using var del=await Send(op,ai,HttpMethod.Delete); deleted=true; }
                        catch(HttpRequestException) when(i<2) {}
                    }
                }
            } finally { Array.Clear(bytes); }
        } catch(IOException) when(stage=="start") { return; } catch(HttpRequestException e) {status+=" http="+(int?)e.StatusCode;}
          catch(Exception e) {status+=" "+e.GetType().Name;}
        await File.WriteAllTextAsync("trial.status",$"{stage} {status} submitted={submitted} deleted={deleted}");
    }
}
