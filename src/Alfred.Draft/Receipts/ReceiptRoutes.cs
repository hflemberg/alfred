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

    // Returns the settings panel about the receipt folder.
    public static Func<CancellationToken,Task<string>> MapReceiptRoutes(this WebApplication app)
    {
        // Without a database there are no imported receipts, so the section has its layout and no rows.
        var pipeline = app.Services.GetService<ReceiptPipeline>();
        if (pipeline != null) app.MapImportedReceipts(pipeline);
        else
        {
            app.MapGet("/kvitteringer", () => Shell.Page(Area.Receipts, ReceiptPages.Tabs([], [], true, null)));
            app.MapGet("/kvitteringer/uidentificerede", () => Shell.Page(Area.Receipts, ReceiptPages.Tabs([], [], false, null)));
        }
        app.MapGet("/kvitteringer/drev", async (ReceiptDrive drive, string? cursor, CancellationToken ct) =>
        {
            try { return Results.Content(await drive.List(cursor, ct), "text/html; charset=utf-8"); }
            catch (DriveAccessException e) { return Shell.Page(Area.Receipts, ReceiptPages.Notice(e.Message, true) + "<a class=button href='/kvitteringer/drev'>Prøv igen</a>", 502); }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                return Shell.Page(Area.Receipts, "<p class=notice>Google Drev kunne ikke åbnes. Kontrollér adgangen til mappen.</p><a class=button href='/kvitteringer/drev'>Prøv igen</a>", 502);
            }
        });
        app.MapGet("/kvitteringer/drev/foto/{key}", async (ReceiptDrive drive, string key, string? size, CancellationToken ct) =>
        {
            try { return await drive.Photo(key,PictureSize.Side(size),ct) ?? Results.NotFound(); }
            catch (DriveAccessException e) { return Shell.Page(Area.Receipts, ReceiptPages.Notice(e.Message, true), 502); }
            catch (Exception) when (!ct.IsCancellationRequested) { return Results.StatusCode(502); }
        });
        return async ct =>
        {
            var drive = app.Services.GetRequiredService<ReceiptDrive>();
            var functions = drive.Folder == null ? "" : "<p><a href='/kvitteringer/drev'>Se mappen på Drev</a></p>";
            if (pipeline != null)
            {
                try
                {
                    var (used, limit) = await pipeline.Quota(ct);
                    functions = ReceiptPages.FolderFunctions(new(pipeline.AnalysisEnabled, used, limit)) + functions;
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                { functions += "<p class=notice role=status>Status for aflæsning kunne ikke hentes.</p>"; }
            }
            return Sections.Folder(await drive.FolderName(ct), functions);
        };
    }
}

// Signing in to Drive failed. The message is shown to the owner and holds no data; the code is what gets logged.
public sealed class DriveAccessException(string code, string message, Exception? inner = null) : Exception(message, inner)
{
    public string Code => code;
}

public sealed record DriveFile(string Type, string? Thumbnail);

// How large a picture is shown. Without a size the file is served as it is.
public static class PictureSize
{
    public static int Side(string? size) => size switch { "thumb" => 600, "view" => 1600, _ => 0 };
}

public sealed record DriveImage(string Id, string Name, string MimeType, string Revision, string? Md5);

public sealed class ReceiptDrive(HttpClient client, string folder, Func<CancellationToken,Task<string>> token) : IDisposable
{
    const string Files = "https://www.googleapis.com/drive/v3/files";
    readonly MemoryCache handles = new(new MemoryCacheOptions { SizeLimit = 2000 });
    static readonly string[] Types = ["image/jpeg","image/png","image/webp","image/gif"];
    // Files that can be imported and read. The direct folder view previews only the types above.
    static readonly string[] Readable = [..Types,"image/heic","image/heif","image/tiff","image/bmp","application/pdf"];
    // Photos of any realistic size are fetched whole and shrunk for reading.
    const int MaximumDownload = 100*1024*1024;
    static bool Valid(string? id) => id != null && Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,256}\z");
    // The HTTP settings every way of signing in shares.
    public static HttpClient Client() => new(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false })
    { MaxResponseContentBufferSize = MaximumDownload, Timeout = TimeSpan.FromSeconds(100) };

    public static ReceiptDrive Configure()
    {
        var http = Client();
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
        var status = response.StatusCode;
        response.Dispose();
        throw new HttpRequestException(null,null,status);
    }

    public async Task<string> List(string? cursor,CancellationToken ct)
    {
        if (!Valid(folder)) return Page("<p class=notice>Google Drev er ikke tilsluttet. Kontrollér tjenestekontoen og den valgte mappe.</p>");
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

    public async Task<IResult?> Photo(string key,int side,CancellationToken ct)
    {
        if (handles.Get<string>("file"+key) is not string id) return null;
        if (side > 0 && await Find(id,ct) is { } file && await Thumbnail(file,side,ct) is var (bytes,type))
            return Results.Bytes(bytes,type);
        return await Read(id,ct);
    }

    public string? Folder => Valid(folder) ? folder : null;

    // Shown in the settings. Empty when the folder cannot be asked.
    public async Task<string> FolderName(CancellationToken ct)
    {
        if (!Valid(folder)) return "";
        try
        {
            using var response = await Get($"/{folder}?fields=name",ct);
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct),cancellationToken:ct);
            return doc.RootElement.TryGetProperty("name",out var name) ? name.GetString() ?? "" : "";
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return ""; }
    }

    // References only: names, types and revisions for every image directly in the folder.
    public async Task<List<DriveImage>> Images(CancellationToken ct)
    {
        if (!Valid(folder)) throw new InvalidOperationException();
        var query = $"'{folder}' in parents and trashed = false and (mimeType contains 'image/' or mimeType = 'application/pdf')";
        var path = $"?q={Uri.EscapeDataString(query)}&pageSize=100&orderBy=createdTime&fields=nextPageToken,files(id,name,mimeType,headRevisionId,md5Checksum)";
        var images = new List<DriveImage>();
        string? next = null;
        for (var pages = 0; pages < 100; pages++)
        {
            using var response = await Get(next == null ? path : path+"&pageToken="+Uri.EscapeDataString(next),ct);
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct),cancellationToken:ct);
            static string? Text(JsonElement file,string name) => file.TryGetProperty(name,out var value) ? value.GetString() : null;
            foreach (var file in doc.RootElement.GetProperty("files").EnumerateArray())
            {
                var id = Text(file,"id");
                var md5 = Text(file,"md5Checksum");
                var revision = Text(file,"headRevisionId") ?? md5;
                if (!Valid(id) || revision is not { Length: > 0 and <= 128 }) continue;
                var name = Text(file,"name") ?? "";
                images.Add(new(id!, name.Length > 400 ? name[..400] : name, Text(file,"mimeType") ?? "", revision, md5));
            }
            next = Text(doc.RootElement,"nextPageToken");
            if (next == null) return images;
        }
        throw new InvalidDataException("Folder paging did not finish");
    }

    public async Task<IResult?> Read(string id,CancellationToken ct) =>
        await Content(id,ct) is var (bytes, type) ? Results.Bytes(bytes,type) : null;

    // The file's type, or null when it may not be read. Folder membership is checked before every download.
    public async Task<string?> Listed(string id,CancellationToken ct) => (await Find(id,ct))?.Type;

    // The same check, with the address of Drive's own rendition of the file when it has one.
    public async Task<DriveFile?> Find(string id,CancellationToken ct)
    {
        if (!Valid(id)) return null;
        using var metadata = await Get($"/{id}?fields=parents,mimeType,trashed,thumbnailLink",ct);
        using var doc = await JsonDocument.ParseAsync(await metadata.Content.ReadAsStreamAsync(ct),cancellationToken:ct);
        var data = doc.RootElement;
        var type = data.GetProperty("mimeType").GetString();
        if (!Readable.Contains(type) || data.GetProperty("trashed").GetBoolean() ||
            !data.GetProperty("parents").EnumerateArray().Any(p=>p.GetString()==folder)) return null;
        return new(type!,data.TryGetProperty("thumbnailLink",out var link) ? link.GetString() : null);
    }

    public async Task<(byte[] Bytes,string Type)?> Content(string id,CancellationToken ct)
    {
        return await Listed(id,ct) is { } type ? await Download(id,type,ct) : null;
    }

    // Only after Find has shown that the file may be read.
    public async Task<(byte[] Bytes,string Type)?> Download(string id,string type,CancellationToken ct)
    {
        using var image = await Get($"/{id}?alt=media",ct);
        if (image.Content.Headers.ContentType?.MediaType != type) return null;
        return (await image.Content.ReadAsByteArrayAsync(ct),type);
    }

    // Drive's rendition of a picture, so large originals need not be fetched to be shown. The link lives a short while
    // and stays on the server, with the token. Null whenever it cannot be used; the original is then fetched instead.
    public async Task<(byte[] Bytes,string Type)?> Thumbnail(DriveFile file,int side,CancellationToken ct)
    {
        // The link ends in the size. The token is only ever sent to Google's content hosts.
        if (file.Thumbnail is not { } link || !Regex.IsMatch(link,@"=s[0-9]+\z")
            || !Uri.TryCreate(Regex.Replace(link,@"=s[0-9]+\z",$"=s{side}"),UriKind.Absolute,out var address)
            || address.Scheme != Uri.UriSchemeHttps || !address.IsDefaultPort || address.UserInfo.Length > 0
            || !address.Host.EndsWith(".googleusercontent.com",StringComparison.Ordinal)) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,address);
            request.Headers.Authorization = new("Bearer",await token(limit.Token));
            using var response = await client.SendAsync(request,limit.Token);
            var type = response.Content.Headers.ContentType?.MediaType;
            if (!response.IsSuccessStatusCode || type is not ("image/jpeg" or "image/png" or "image/webp")) return null;
            return (await response.Content.ReadAsByteArrayAsync(limit.Token),type);
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    public static string Render(IEnumerable<(string Name,string? Key)> photos,string? next)
    {
        var cards = string.Concat(photos.Select(photo => {
            var name = WebUtility.HtmlEncode(photo.Name);
            return photo.Key is null ? $"<li><div class=document>Ingen forhåndsvisning</div><div class=meta>{name}</div></li>" :
                $"<li><a class=preview-photo href='/kvitteringer/drev/foto/{photo.Key}'><img loading='lazy' src='/kvitteringer/drev/foto/{photo.Key}?size=thumb' alt=''>{name}</a></li>";
        }));
        return Page("<a class=button id=receipt-back href='/kvitteringer'>← Alle kvitteringer</a><p class=source>Google Drev · Nyeste først · Kun læsning</p>" +
            (cards.Length==0 ? "<p>Ingen billeder i mappen.</p>" : $"<div id=inbox><ul>{cards}</ul></div>") +
            (next!=null ? $"<a class=button href='?cursor={next}'>Næste side →</a>" : ""));
    }

    static string Page(string body) => Shell.Render(Area.Receipts, body);
    public void Dispose() { handles.Dispose(); client.Dispose(); }
}
