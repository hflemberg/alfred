using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Caching.Memory;

public static class ReceiptRoutes
{
    public static void AddReceiptServices(this IServiceCollection services)
    {
        services.AddSingleton(_ => ReceiptDrive.Configure());
    }

    public static void MapReceiptRoutes(this WebApplication app)
    {
        app.MapGet("/live/receipts", async (ReceiptDrive drive, string? cursor, CancellationToken ct) =>
        {
            try { return Results.Content(await drive.List(cursor, ct), "text/html; charset=utf-8"); }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                return Results.Content(ReceiptDrive.Shell("<p>Google Drev kunne ikke åbnes. Kontrollér adgangen til mappen.</p><a href='/live/receipts'>Prøv igen</a>"), "text/html; charset=utf-8", statusCode:502);
            }
        });
        app.MapGet("/live/receipts/photo/{key}", async (ReceiptDrive drive, string key, CancellationToken ct) =>
        {
            try { return await drive.Photo(key,ct) ?? Results.NotFound(); }
            catch (Exception) when (!ct.IsCancellationRequested) { return Results.StatusCode(502); }
        });
    }
}

public sealed class ReceiptDrive(HttpClient client, string folder, Func<CancellationToken,Task<string>> token) : IDisposable
{
    const string Files = "https://www.googleapis.com/drive/v3/files";
    readonly MemoryCache handles = new(new MemoryCacheOptions { SizeLimit = 2000 });
    static readonly string[] Types = ["image/jpeg","image/png","image/webp","image/gif"];
    static bool Valid(string? id) => id != null && Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,256}\z");
    public static ReceiptDrive Configure()
    {
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false })
        { MaxResponseContentBufferSize = 16*1024*1024, Timeout = TimeSpan.FromSeconds(25) };
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Alfred","Drive");
            var cloud = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME"));
            var id = cloud ? Environment.GetEnvironmentVariable("ALFRED_DRIVE_FOLDER") : File.ReadAllText(Path.Combine(dir,"folder.txt")).Trim();
            if (!Valid(id)) throw new InvalidDataException();
            if (cloud) return new ReceiptDrive(http,id!,DriveFederation.FromEnvironment(http).Token);
            var bytes = File.ReadAllBytes(Path.Combine(dir,"service-account.json"));
            using var json = JsonDocument.Parse(bytes);
            var data = json.RootElement;
            if (data.GetProperty("type").GetString() != "service_account") throw new InvalidDataException();
            var email = data.GetProperty("client_email").GetString()!;
            if (!email.EndsWith(".iam.gserviceaccount.com",StringComparison.Ordinal)) throw new InvalidDataException();
            var credential = new ServiceAccountCredential(new ServiceAccountCredential.Initializer(email)
            { Scopes = ["https://www.googleapis.com/auth/drive.readonly"] }.FromPrivateKey(data.GetProperty("private_key").GetString()));
            return new ReceiptDrive(http,id!,ct => credential.GetAccessTokenForRequestAsync(null,ct));
        }
        catch { return new ReceiptDrive(http,"",_ => throw new InvalidOperationException()); }
    }

    string Ticket(string type,string value)
    {
        var key = Guid.NewGuid().ToString("N");
        handles.Set(type+key,value,new MemoryCacheEntryOptions().SetSize(1).SetAbsoluteExpiration(TimeSpan.FromMinutes(30)));
        return key;
    }

    async Task<HttpResponseMessage> Get(string path,CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Files+path);
        request.Headers.Authorization = new("Bearer",await token(ct));
        var response = await client.SendAsync(request,ct);
        if (response.IsSuccessStatusCode) return response;
        response.Dispose();
        throw new HttpRequestException();
    }

    public async Task<string> List(string? cursor,CancellationToken ct)
    {
        if (!Valid(folder)) return Shell("<p>Google Drev er ikke tilsluttet. Kontrollér tjenestekontoen og den valgte mappe.</p>");
        var query = $"'{folder}' in parents and trashed = false and mimeType contains 'image/'";
        var path = $"?q={Uri.EscapeDataString(query)}&pageSize=24&orderBy=createdTime%20desc&fields=nextPageToken,files(id,name,mimeType)";
        if (cursor != null && handles.Get<string>("cursor"+cursor) is string next)
            path += "&pageToken="+Uri.EscapeDataString(next);
        using var response = await Get(path,ct);
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct),cancellationToken:ct);
        var photos = new List<(string Name,string? Key)>();
        foreach(var file in doc.RootElement.GetProperty("files").EnumerateArray())
        {
            var id = file.GetProperty("id").GetString();
            if (!Valid(id)) continue;
            photos.Add((file.GetProperty("name").GetString()!,Types.Contains(file.GetProperty("mimeType").GetString()) ? Ticket("file",id!) : null));
        }
        return Render(photos,doc.RootElement.TryGetProperty("nextPageToken",out var page) ? Ticket("cursor",page.GetString()!) : null);
    }

    public Task<IResult?> Photo(string key,CancellationToken ct) =>
        handles.Get<string>("file"+key) is string id ? Read(id,ct) : Task.FromResult<IResult?>(null);

    public async Task<IResult?> Read(string id,CancellationToken ct)
    {
        if (!Valid(id)) return null;
        using var metadata = await Get($"/{id}?fields=parents,mimeType,trashed",ct);
        using var doc = await JsonDocument.ParseAsync(await metadata.Content.ReadAsStreamAsync(ct),cancellationToken:ct);
        var data = doc.RootElement;
        var type = data.GetProperty("mimeType").GetString();
        if (!Types.Contains(type) || data.GetProperty("trashed").GetBoolean() ||
            !data.GetProperty("parents").EnumerateArray().Any(p=>p.GetString()==folder)) return null;
        using var image = await Get($"/{id}?alt=media",ct);
        if (image.Content.Headers.ContentType?.MediaType != type) return null;
        return Results.Bytes(await image.Content.ReadAsByteArrayAsync(ct),type);
    }

    public static string Render(IEnumerable<(string Name,string? Key)> photos,string? next)
    {
        var cards = string.Concat(photos.Select(photo => {
            var name = WebUtility.HtmlEncode(photo.Name);
            return photo.Key is null ? $"<article>{name}<p>Ingen forhåndsvisning</p></article>" :
                $"<a href='/live/receipts/photo/{photo.Key}'><img loading='lazy' src='/live/receipts/photo/{photo.Key}' alt=''>{name}</a>";
        }));
        return Shell($"<p>Google Drev · Nyeste først · Kun læsning</p><section>{cards}</section>" +
            (cards.Length==0 ? "<p>Ingen billeder i mappen.</p>" : "") +
            (next!=null ? $"<a href='?cursor={next}'>Næste side →</a>" : ""));
    }

    public static string Shell(string body) => """
        <!doctype html><html lang="da"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Kvitteringer · Alfred</title><style>
        body{max-width:1080px;margin:auto;padding:24px;background:#f4f7fc;color:#153253;font:16px/1.5 system-ui}
        a{color:#1454a0}section{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(210px,100%),1fr));gap:16px;margin-bottom:24px}
        section>*{padding:14px;background:white;border:1px solid #d5e0ef;border-radius:9px;overflow-wrap:anywhere}
        img{display:block;width:100%;height:280px;object-fit:contain;background:#edf3fa;margin-bottom:10px}
        </style><main><a href="/live">← Tilbage til Alfred</a><h1>Kvitteringer</h1>
        """ + body + "</main></html>";
    public void Dispose() { handles.Dispose(); client.Dispose(); }
}
