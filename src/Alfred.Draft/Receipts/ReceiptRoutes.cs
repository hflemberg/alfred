using System.Globalization;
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
        var pipeline = app.Services.GetRequiredService<ReceiptPipeline>();
        app.MapImportedReceipts(pipeline);
        const string Closed = "Google Drev kunne ikke åbnes. Kontrollér adgangen til mappen.";
        static IResult Trouble(string message) => Shell.Page(Area.Finance, "<div id=\"receipts\"><a class=button id=receipt-back href='/kvitteringer'>← Alle kvitteringer</a>"
            + ReceiptPages.Notice(message, true) + "<a class=\"button next\" href='/kvitteringer/drev'>Prøv igen</a></div>", 502, heading: "Kvitteringer");
        app.MapGet("/kvitteringer/drev", async (ReceiptDrive drive, string? cursor, CancellationToken ct) =>
        {
            try { return Results.Content(await drive.List(await pipeline.Folder(ct), cursor, ct), "text/html; charset=utf-8"); }
            catch (DriveAccessException e) { return Trouble(e.Message); }
            catch (Exception) when (!ct.IsCancellationRequested) { return Trouble(Closed); }
        });
        app.MapGet("/kvitteringer/drev/foto/{key}", async (ReceiptDrive drive, string key, string? size, CancellationToken ct) =>
        {
            try { return await drive.Photo(key,PictureSize.Side(size),ct) ?? Results.NotFound(); }
            catch (DriveAccessException e) { return Trouble(e.Message); }
            catch (Exception) when (!ct.IsCancellationRequested) { return Results.StatusCode(502); }
        });
        return async ct =>
        {
            var drive = app.Services.GetRequiredService<ReceiptDrive>();
            var functions = "";
            try
            {
                var (used, limit) = await pipeline.Quota(ct);
                functions = ReceiptPages.FolderFunctions(new(pipeline.AnalysisEnabled, used, limit));
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            { functions = "<p class=notice role=status>Status for aflæsning kunne ikke hentes.</p>"; }
            if (drive.Folder != null) functions += "<p><a href='/kvitteringer/drev'>Se mappen på Drev</a></p>";
            string? current = null;
            List<DriveFolder> folders = [];
            try
            {
                current = await pipeline.Folder(ct);
                folders = await drive.Folders(ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
            // Without a list of folders the control only names the one in use.
            var name = folders.Count > 0 || current == null ? "" : await drive.FolderName(current, ct);
            return Sections.Folder(folders, current, name, functions);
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

public sealed record DriveImage(string Id, string Name, string MimeType, string Revision, string? Md5,
    DateTime? Captured = null, DateTime? Uploaded = null);
public sealed record DriveFolder(string Id, string Name);

public sealed class ReceiptDrive(HttpClient client, string folder, Func<CancellationToken,Task<string>> token,
    Func<CancellationToken,Task<string>>? writeToken = null) : IDisposable
{
    // The subfolder that deleted pictures are moved to. Listing a folder leaves its subfolders out.
    public const string Removed = "Slettet";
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
            if (cloud)
            {
                var federation = DriveFederation.FromEnvironment(http);
                return new ReceiptDrive(http,id!,federation.Token,federation.WriteToken);
            }
            var bytes = File.ReadAllBytes(Path.Combine(dir,"service-account.json"));
            using var json = JsonDocument.Parse(bytes);
            var data = json.RootElement;
            if (data.GetProperty("type").GetString() != "service_account") throw new InvalidDataException();
            var email = data.GetProperty("client_email").GetString()!;
            if (!email.EndsWith(".iam.gserviceaccount.com",StringComparison.Ordinal)) throw new InvalidDataException();
            var key = data.GetProperty("private_key").GetString();
            ServiceAccountCredential Scoped(string scope) => new(new ServiceAccountCredential.Initializer(email) { Scopes = [scope] }.FromPrivateKey(key));
            var credential = Scoped("https://www.googleapis.com/auth/drive.readonly");
            var writer = Scoped("https://www.googleapis.com/auth/drive");
            return new ReceiptDrive(http,id!,ct => credential.GetAccessTokenForRequestAsync(null,ct),
                ct => writer.GetAccessTokenForRequestAsync(null,ct));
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

    public async Task<string> List(string? from,string? cursor,CancellationToken ct)
    {
        if (!Valid(from)) return Page("<p class=notice>Google Drev er ikke tilsluttet. Kontrollér tjenestekontoen og den valgte mappe.</p>");
        var query = $"'{from}' in parents and trashed = false and (mimeType contains 'image/' or mimeType = 'application/pdf')";
        var path = $"?q={Uri.EscapeDataString(query)}&pageSize=24&orderBy=createdTime%20desc&fields=nextPageToken,files(id,name,mimeType)";
        // A page of another folder is not continued.
        if (cursor != null && handles.Get<string>("cursor"+cursor)?.Split('\n') is [var of, var next] && of == from)
            path += "&pageToken="+Uri.EscapeDataString(next);
        using var response = await Get(path,ct);
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct),cancellationToken:ct);
        var photos = new List<(string Name,string? Key)>();
        foreach(var file in doc.RootElement.GetProperty("files").EnumerateArray())
        {
            var id = file.GetProperty("id").GetString();
            if (!Valid(id)) continue;
            photos.Add((file.GetProperty("name").GetString()!,Types.Contains(file.GetProperty("mimeType").GetString()) ? Ticket("file",from+"\n"+id) : null));
        }
        return Render(photos,doc.RootElement.TryGetProperty("nextPageToken",out var page) ? Ticket("cursor",from+"\n"+page.GetString()) : null);
    }

    public async Task<IResult?> Photo(string key,int side,CancellationToken ct)
    {
        if (handles.Get<string>("file"+key)?.Split('\n') is not [var from, var id]) return null;
        if (side > 0 && await Find(id,from,ct) is { } file && await Thumbnail(file,side,ct) is var (bytes,type))
            return Results.Bytes(bytes,type);
        return await Read(id,from,ct);
    }

    // Every folder the service account has been given, named by the path it can see. The configured one is always there.
    public async Task<List<DriveFolder>> Folders(CancellationToken ct)
    {
        if (!Valid(folder)) return [];
        const string query = "mimeType = 'application/vnd.google-apps.folder' and trashed = false";
        var path = $"?q={Uri.EscapeDataString(query)}&pageSize=1000&fields=nextPageToken,files(id,name,parents)";
        var found = new Dictionary<string,(string Name,string? Parent)>(StringComparer.Ordinal);
        string? next = null;
        for (var pages = 0; pages < 20; pages++)
        {
            using var response = await Get(next == null ? path : path+"&pageToken="+Uri.EscapeDataString(next),ct);
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct),cancellationToken:ct);
            foreach (var file in doc.RootElement.GetProperty("files").EnumerateArray())
            {
                var id = file.GetProperty("id").GetString();
                if (!Valid(id)) continue;
                var parent = file.TryGetProperty("parents",out var parents) && parents.GetArrayLength() > 0 ? parents[0].GetString() : null;
                found[id!] = (file.GetProperty("name").GetString() ?? "",parent);
            }
            next = doc.RootElement.TryGetProperty("nextPageToken",out var more) ? more.GetString() : null;
            if (next == null) break;
        }
        // The folders of deleted pictures are never offered.
        foreach (var gone in found.Where(f => f.Value.Name == Removed && f.Value.Parent != null).Select(f => f.Key).ToList()) found.Remove(gone);
        if (!found.ContainsKey(folder)) found[folder] = (await FolderName(folder,ct),null);
        string Path(string id)
        {
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (string? at = id; at != null && seen.Add(at) && found.TryGetValue(at,out var entry); at = entry.Parent)
                names.Insert(0,entry.Name);
            return string.Join(" › ",names);
        }
        return found.Keys.Select(id => new DriveFolder(id,Path(id))).OrderBy(f => f.Name,StringComparer.Create(Shell.Danish,true)).ToList();
    }

    public string? Folder => Valid(folder) ? folder : null;

    // Empty when the folder cannot be asked.
    public async Task<string> FolderName(string of,CancellationToken ct)
    {
        if (!Valid(of)) return "";
        try
        {
            using var response = await Get($"/{of}?fields=name",ct);
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct),cancellationToken:ct);
            return doc.RootElement.TryGetProperty("name",out var name) ? name.GetString() ?? "" : "";
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return ""; }
    }

    // References only: names, types and revisions for every image directly in the folder.
    public async Task<List<DriveImage>> Images(string from,CancellationToken ct)
    {
        if (!Valid(folder) || !Valid(from)) throw new InvalidOperationException();
        var query = $"'{from}' in parents and trashed = false and (mimeType contains 'image/' or mimeType = 'application/pdf')";
        var path = $"?q={Uri.EscapeDataString(query)}&pageSize=100&orderBy=createdTime&fields=nextPageToken,files(id,name,mimeType,headRevisionId,md5Checksum,createdTime,imageMediaMetadata(time))";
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
                var taken = file.TryGetProperty("imageMediaMetadata",out var media) && media.ValueKind == JsonValueKind.Object ? Text(media,"time") : null;
                images.Add(new(id!, name.Length > 400 ? name[..400] : name, Text(file,"mimeType") ?? "", revision, md5,
                    Taken(taken), DateTimeOffset.TryParse(Text(file,"createdTime"),CultureInfo.InvariantCulture,DateTimeStyles.None,out var created)
                        ? created.UtcDateTime : null));
            }
            next = Text(doc.RootElement,"nextPageToken");
            if (next == null) return images;
        }
        throw new InvalidDataException("Folder paging did not finish");
    }

    // Drive gives the camera's own clock, without a zone. It is taken as Danish time.
    static DateTime? Taken(string? text) => DateTime.TryParseExact(text,"yyyy:MM:dd HH:mm:ss",CultureInfo.InvariantCulture,DateTimeStyles.None,out var local)
        && local.Year >= 1990 ? Shell.Utc(local) : null;

    // The folder "Slettet" in a folder, or null when there is none.
    public async Task<string?> RemovedFolder(string from,CancellationToken ct)
    {
        if (!Valid(from)) return null;
        var query = $"'{from}' in parents and name = '{Removed}' and mimeType = 'application/vnd.google-apps.folder' and trashed = false";
        using var response = await Get($"?q={Uri.EscapeDataString(query)}&pageSize=1&fields=files(id)",ct);
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct),cancellationToken:ct);
        var first = doc.RootElement.GetProperty("files").EnumerateArray().FirstOrDefault();
        return first.ValueKind == JsonValueKind.Object && first.GetProperty("id").GetString() is { } id && Valid(id) ? id : null;
    }

    // The one change ever made on Drive: a file changes folder. True when it is in "to" afterwards.
    public async Task<bool> Move(string id,string from,string to,CancellationToken ct)
    {
        if (writeToken == null || !Valid(id) || !Valid(from) || !Valid(to)) return false;
        using (var metadata = await Get($"/{id}?fields=parents",ct))
        {
            using var doc = await JsonDocument.ParseAsync(await metadata.Content.ReadAsStreamAsync(ct),cancellationToken:ct);
            var parents = doc.RootElement.TryGetProperty("parents",out var all) ? all.EnumerateArray().Select(p => p.GetString()).ToList() : [];
            if (parents.Contains(to)) return true;
            if (!parents.Contains(from)) return false;
        }
        using var request = new HttpRequestMessage(HttpMethod.Patch,$"{Files}/{id}?addParents={to}&removeParents={from}&fields=id")
        { Content = new StringContent("{}",System.Text.Encoding.UTF8,"application/json") };
        request.Headers.Authorization = new("Bearer",await writeToken(ct));
        using var response = await client.SendAsync(request,ct);
        return response.IsSuccessStatusCode;
    }

    public async Task<IResult?> Read(string id,string from,CancellationToken ct) =>
        await Content(id,from,ct) is var (bytes, type) ? Results.Bytes(bytes,type) : null;

    // The file's type, or null when it may not be read. Folder membership is checked before every download.
    public async Task<string?> Listed(string id,string from,CancellationToken ct) => (await Find(id,from,ct))?.Type;

    // The same check, with the address of Drive's own rendition of the file when it has one.
    public async Task<DriveFile?> Find(string id,string from,CancellationToken ct)
    {
        if (!Valid(id) || !Valid(from)) return null;
        using var metadata = await Get($"/{id}?fields=parents,mimeType,trashed,thumbnailLink",ct);
        using var doc = await JsonDocument.ParseAsync(await metadata.Content.ReadAsStreamAsync(ct),cancellationToken:ct);
        var data = doc.RootElement;
        var type = data.GetProperty("mimeType").GetString();
        if (!Readable.Contains(type) || data.GetProperty("trashed").GetBoolean() ||
            !data.GetProperty("parents").EnumerateArray().Any(p=>p.GetString()==from)) return null;
        return new(type!,data.TryGetProperty("thumbnailLink",out var link) ? link.GetString() : null);
    }

    public async Task<(byte[] Bytes,string Type)?> Content(string id,string from,CancellationToken ct)
    {
        return await Listed(id,from,ct) is { } type ? await Download(id,type,ct) : null;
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
            return photo.Key is null ? $"<li><span class=document>Ingen forhåndsvisning</span>{name}</li>" :
                $"<li><button type=\"button\" data-name=\"{name}\" data-src=\"/kvitteringer/drev/foto/{photo.Key}?size=view\" aria-label=\"Vis {name}\">"
                + $"<img loading='lazy' src='/kvitteringer/drev/foto/{photo.Key}?size=thumb' alt=''></button>{name}</li>";
        }));
        return Page("<div id=\"receipts\"><a class=button id=receipt-back href='/kvitteringer'>← Alle kvitteringer</a><p>Google Drev · Nyeste først · Kun læsning</p>" +
            (cards.Length==0 ? "<p>Ingen billeder i mappen.</p>" : $"<ul class=\"drive\">{cards}</ul>") +
            (next!=null ? $"<a class=\"button next\" href='?cursor={next}'>Næste side →</a>" : "") + "</div>" + Shell.Viewer);
    }

    static string Page(string body) => ReceiptPages.Frame(body);
    public void Dispose() { handles.Dispose(); client.Dispose(); }
}
