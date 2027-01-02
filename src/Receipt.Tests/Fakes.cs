using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

// Synthetic stand-ins for Google Drive and Document Intelligence. Neither contacts the network.
public sealed record FakeFile(string Id, string Name, string Revision, string Mime, byte[] Bytes, string Folder = "folder",
    string? Taken = null, string? Created = null);

public sealed class FakeDrive : HttpMessageHandler
{
    public List<string> Requests = [];
    public List<FakeFile> Files = [];
    // The folders the service account has been given. "folder" is the configured one.
    public List<(string Id, string Name, string? Parent)> Folders = DefaultFolders();
    static List<(string Id, string Name, string? Parent)> DefaultFolders() =>
        [("folder", "Testmappen", null), ("trip", "Rejser", "folder"), ("removed", "Slettet", "folder")];
    // Moving needs the write token. These moves are refused, as when the account may only view.
    public HashSet<string> Immovable = [];
    public int PageSize = 2;
    // Downloads of these files break off without any HTTP status.
    public HashSet<string> Broken = [];
    // Downloads of these files are answered with a server error.
    public HashSet<string> Erroring = [];
    // Downloads can be slowed to see how many run at once.
    public TimeSpan Delay;
    // Drive offers renditions of its own only when a test asks for them.
    public bool Thumbnails;
    public string ThumbnailHost = "synthetic.googleusercontent.com";
    public HttpStatusCode? ThumbnailStatus;
    public int Running, MostRunning;
    public int Downloads => Requests.Count(r => r.Contains("alt=media"));
    // Visible synthetic receipts from Images/, showing what the fake analyzer reads from them.
    static byte[] Png(string key) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Images",
        (key is "a" or "b" or "top" or "bottom" ? key : "c") + ".png"));

    // What a synthetic image shows is written in its pixel density, which survives the metadata removal before sending.
    static readonly string[] Keys = ["a", "b", "c", "top", "bottom", "refund", "columns", "rounded", "rival", "foreign"];
    public static FakeFile Image(string key, string name, string revision = "1", string mime = "image/png")
    {
        using var image = new ImageMagick.MagickImage(Png(key));
        image.Density = new ImageMagick.Density(1000 + Array.IndexOf(Keys, key), 1000, ImageMagick.DensityUnit.PixelsPerCentimeter);
        return new("secret-file-" + key, name, "secret-rev-" + key + revision, mime, image.ToByteArray(ImageMagick.MagickFormat.Png));
    }

    // A PDF carries a trailing marker instead.
    public static string Shown(byte[] sent)
    {
        if (sent.AsSpan().StartsWith("%PDF"u8)) return Encoding.UTF8.GetString(sent).Split('|')[^1];
        var at = sent.AsSpan().IndexOf("pHYs"u8);
        var key = at < 0 ? -1 : System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(sent.AsSpan(at + 4)) / 100 - 1000;
        return key >= 0 && key < Keys.Length ? Keys[key] : "";
    }

    public static FakeFile Raw(string key, string name, string mime, byte[] bytes) =>
        new("secret-file-" + key, name, "secret-rev-" + key + "1", mime, bytes);

    public void Reset() => Files = Clear() ?? [Image("a", "Syntetisk 01.png"), Image("b", "Syntetisk 02.png"), Image("c", "Syntetisk 03.png")];

    List<FakeFile>? Clear() { Immovable.Clear(); Folders = DefaultFolders(); Broken.Clear(); Erroring.Clear(); Thumbnails = false; ThumbnailStatus = null; ThumbnailHost = "synthetic.googleusercontent.com"; return null; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        if (Delay > TimeSpan.Zero && req.RequestUri!.Query.Contains("alt=media"))
        {
            var now = Interlocked.Increment(ref Running);
            lock (Requests) MostRunning = Math.Max(MostRunning, now);
            await Task.Delay(Delay, ct);
            Interlocked.Decrement(ref Running);
        }
        return Answer(req);
    }

    HttpResponseMessage Answer(HttpRequestMessage req)
    {
        var moving = req.Method == HttpMethod.Patch;
        if (req.Headers.Authorization?.Parameter != (moving ? "synthetic-write" : "synthetic")) throw new Exception("Unauthorized");
        if (!moving && req.Method != HttpMethod.Get) throw new Exception("Nothing but a move may change Drive");
        var url = Uri.UnescapeDataString(req.RequestUri!.PathAndQuery);
        lock (Requests) Requests.Add(moving ? "PATCH " + url : url);
        HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
        object Meta(FakeFile f) => new { id = f.Id, name = f.Name, mimeType = f.Mime, headRevisionId = f.Revision,
            md5Checksum = Convert.ToHexStringLower(MD5.HashData(f.Bytes)), parents = new[] { f.Folder }, trashed = false,
            createdTime = f.Created, imageMediaMetadata = f.Taken == null ? null : new { time = f.Taken },
            thumbnailLink = Thumbnails ? $"https://{ThumbnailHost}/secret-thumb/{f.Id}=s220" : null };
        if (url.StartsWith("/secret-thumb/"))
        {
            if (ThumbnailStatus is { } expired) return new HttpResponseMessage(expired);
            using var small = new ImageMagick.MagickImage(ImageMagick.MagickColors.White, 30, 40);
            var rendition = new ByteArrayContent(small.ToByteArray(ImageMagick.MagickFormat.Jpeg));
            rendition.Headers.ContentType = new("image/jpeg");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = rendition };
        }
        if (moving)
        {
            var moved = req.RequestUri.AbsolutePath.Split('/')[^1];
            var at = Files.FindIndex(f => f.Id == moved);
            if (at < 0) return new HttpResponseMessage(HttpStatusCode.NotFound);
            if (Immovable.Contains(moved)) return new HttpResponseMessage(HttpStatusCode.Forbidden);
            var query = System.Web.HttpUtility.ParseQueryString(req.RequestUri.Query);
            if (query["removeParents"] != Files[at].Folder || query["addParents"] is not { } to) return new HttpResponseMessage(HttpStatusCode.BadRequest);
            Files[at] = Files[at] with { Folder = to };
            return Json(new { id = moved });
        }
        // A subfolder asked for by name.
        if (System.Text.RegularExpressions.Regex.Match(url, "'([A-Za-z0-9_-]+)' in parents and name = '([^']+)'") is { Success: true } named0)
            return Json(new { files = Folders.Where(f => f.Parent == named0.Groups[1].Value && f.Name == named0.Groups[2].Value)
                .Select(f => new { id = f.Id }) });
        if (url.Contains("mimeType = 'application/vnd.google-apps.folder'"))
            return Json(new { files = Folders.Select(f => new { id = f.Id, name = f.Name,
                parents = f.Parent == null ? Array.Empty<string>() : [f.Parent] }) });
        if (System.Text.RegularExpressions.Regex.Match(url, "'([A-Za-z0-9_-]+)' in parents") is { Success: true } asked)
        {
            var listed = Files.Where(f => f.Folder == asked.Groups[1].Value).ToList();
            var from = url.Contains("pageToken=") ? int.Parse(url.Split("pageToken=")[1].Split('&')[0]) : 0;
            var page = listed.Skip(from).Take(PageSize).Select(Meta).ToList();
            return Json(from + PageSize < listed.Count
                ? new { files = page, nextPageToken = (from + PageSize).ToString() } : (object)new { files = page });
        }
        var id = req.RequestUri.AbsolutePath.Split('/')[^1];
        if (Folders.Where(f => f.Id == id).ToList() is [var named]) return Json(new { name = named.Name });
        var file = Files.FirstOrDefault(f => f.Id == id);
        if (file == null) return new HttpResponseMessage(HttpStatusCode.NotFound);
        if (!url.Contains("alt=media")) return Json(Meta(file));
        if (Erroring.Contains(id)) return new HttpResponseMessage(HttpStatusCode.InternalServerError);
        if (Broken.Contains(id)) throw new HttpRequestException("secret-detail " + url);
        var content = new ByteArrayContent(file.Bytes);
        content.Headers.ContentType = new(file.Mime);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }
}

public sealed class FakeAnalyzer : HttpMessageHandler
{
    public const string Endpoint = "https://synthetic.cognitiveservices.azure.com/";
    public List<string> Requests = [];
    public int FailNext, ThrottleNext, ThrottlePoll, Documents = 1;
    public bool ForeignOperation, DeleteThrows, TokenFails, SubmitThrows;
    // Every submit or every result request is answered with this status until cleared.
    public HttpStatusCode? SubmitStatus, PollStatus;
    // The one file the service finds unreadable.
    public string? Unreadable;
    // Submits of these files get a 400 with a code the app does not know.
    public HashSet<string> Odd = [];
    // Accepted requests stay unfinished for this many result requests.
    public int RunningPolls;
    // The error code of a failed reading, and the one file it applies to.
    public (string Key, string Code)? FailedFile;
    public HttpStatusCode DeleteStatus = HttpStatusCode.NoContent;
    public List<byte[]> Sent = [];
    string shown = "";

    public int Submitted => Requests.Count(r => r.StartsWith("POST"));
    public void Reset() { Confidence = null; Requests.Clear(); Sent.Clear(); FailNext = ThrottleNext = ThrottlePoll = 0; Documents = 1; ForeignOperation = DeleteThrows = TokenFails = SubmitThrows = false; SubmitStatus = PollStatus = null; Unreadable = null; Odd.Clear(); RunningPolls = 0; FailedFile = null; DeleteStatus = HttpStatusCode.NoContent; }

    // A printed receipt: each row is cells of text and where the text ends.
    public static object[] Pages(double slope, params (string Text, int Right)[][] rows) => [new { words = rows
        .SelectMany((row, i) => row.SelectMany(cell =>
        {
            var parts = cell.Text.Split(' ');
            var start = cell.Right - cell.Text.Length * 10;
            return parts.Select((part, p) =>
            {
                double left = start + parts.Take(p).Sum(x => (x.Length + 1) * 10), right = left + part.Length * 10, top = 100 + i * 40;
                return new { content = part, polygon = new[] { left, top + slope * left, right, top + slope * right,
                    right, top + 20 + slope * right, left, top + 20 + slope * left } };
            });
        })).ToArray() }];

    public static readonly (string, int)[][] TwoColumns =
    [
        [("Juice", 150), ("30,00", 300)],
        [("RABAT", 150), ("5,00-", 300), ("25,00", 420)],
        [("Bolle", 150), ("30,00", 420)],
        [("AT BETALE", 150), ("55,00", 420)],
        [("Kort", 150), ("55,00", 420)]
    ];

    // Overrides the confidence of the store name.
    public double? Confidence;
    static object Money(decimal amount, string currency = "DKK") => new { valueCurrency = new { amount, currencyCode = currency }, confidence = 0.95 };
    static object Line(string text, decimal? total, decimal quantity = 1) => new { content = text, valueObject = total is { } t
        ? (object)new { Description = new { valueString = text }, Quantity = new { valueNumber = quantity }, TotalPrice = Money(t) }
        : new { Description = new { valueString = text } } };

    // a: complete and consistent. b: lines do not add up. c: nothing readable but one unpriced line.
    object Fields() => shown switch
    {
        "a" => new { MerchantName = new { valueString = "Testkøbmanden", confidence = 0.98 },
            TransactionDate = new { valueDate = "2026-01-02", confidence = 0.97 }, Total = Money(37.50m),
            Items = new { valueArray = new[] { Line("Mælk", 12.50m), Line("Rugbrød", 25.00m) } } },
        "b" => new { MerchantName = new { valueString = "Prøvebageren <b>", confidence = 0.9 },
            TransactionDate = new { valueDate = "2026-01-03", confidence = 0.9 }, Total = Money(100m),
            Items = new { valueArray = new[] { Line("Kage", 40m) } } },
        // The two halves of one long receipt, with two shared lines.
        "top" => new { MerchantName = new { valueString = "Testmarkedet", confidence = 0.96 },
            TransactionDate = new { valueDate = "2026-01-05", confidence = 0.95 },
            Items = new { valueArray = new[] { Line("Havregryn", 10m), Line("Banan", 8m), Line("Ost", 32m) } } },
        "bottom" => new { Total = Money(65m), Items = new { valueArray = new[] { Line("Banan", 8m), Line("Ost", 32m), Line("Te", 15m) } } },
        "refund" => new { MerchantName = new { valueString = "Testmarkedet", confidence = 0.96 },
            TransactionDate = new { valueDate = "2026-01-07", confidence = 0.95 }, Total = Money(-25m),
            Items = new { valueArray = new[] { Line("Retur vare", -25m) } } },
        // Two price columns, which the service's lines do not get right.
        "columns" => new { MerchantName = new { valueString = "Prøvebageren", confidence = Confidence ?? 0.95 },
            TransactionDate = new { valueDate = "2026-01-09", confidence = 0.95 }, Total = Money(55m),
            Items = new { valueArray = new[] { Line("Juice", 30m), Line("Bolle", 30m) } } },
        "rounded" => new { MerchantName = new { valueString = "Prøvebageren", confidence = 0.95 },
            TransactionDate = new { valueDate = "2026-01-09", confidence = 0.95 }, Total = Money(125.50m),
            Items = new { valueArray = new[] { Line("Vitamin", 125.40m) } } },
        // Same shop, date and total as "a", with lines that do not add up.
        "rival" => new { MerchantName = new { valueString = "Testkøbmanden", confidence = 0.96 },
            TransactionDate = new { valueDate = "2026-01-02", confidence = 0.95 }, Total = Money(37.50m),
            Items = new { valueArray = new[] { Line("Sløret vare", 3m) } } },
        "foreign" => new { MerchantName = new { valueString = "Café Udland", confidence = 0.95 },
            TransactionDate = new { valueDate = "2026-01-09", confidence = 0.95 }, Total = Money(10m, "EUR"),
            Items = new { valueArray = new[] { Line("Kaffee", 10m) } } },
        "pdf" => new { MerchantName = new { valueString = "Testforsikring", confidence = 0.96 },
            TransactionDate = new { valueDate = "2026-01-08", confidence = 0.95 }, Total = Money(200m),
            Items = new { valueArray = new[] { Line("Præmie", 200m) } } },
        _ => new { Items = new { valueArray = new[] { Line("Ulæselig vare", null) } } }
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        if (req.Headers.Authorization?.Parameter != "synthetic-ai") throw new Exception("Unauthorized");
        var url = req.RequestUri!.AbsoluteUri;
        Requests.Add(req.Method + " " + url);
        if (!url.StartsWith(Endpoint)) throw new Exception("Token sent to another host");
        HttpResponseMessage Busy()
        {
            var busy = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            busy.Headers.RetryAfter = new(TimeSpan.FromSeconds(ThrottlePoll > 0 ? 0 : 60));
            return busy;
        }
        if (req.Method == HttpMethod.Post)
        {
            if (ThrottleNext > 0) { ThrottleNext--; return Busy(); }
            if (SubmitThrows) throw new HttpRequestException("secret-detail " + url);
            if (SubmitStatus is { } refused) return new(refused);
            var bytes = await req.Content!.ReadAsByteArrayAsync(ct);
            shown = FakeDrive.Shown(bytes);
            if (shown == Unreadable)
                return new(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = new
                    { code = "InvalidRequest", innererror = new { code = "InvalidContent", message = "secret-detail" } } }) };
            if (Odd.Contains(shown))
                return new(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = new { code = "InvalidRequest" } }) };
            Sent.Add(bytes);
            var accepted = new HttpResponseMessage(HttpStatusCode.Accepted);
            accepted.Headers.Add("Operation-Location", (ForeignOperation ? "https://other.invalid/" : Endpoint)
                + "documentintelligence/documentModels/prebuilt-receipt/analyzeResults/secret-op?api-version=2024-11-30");
            return accepted;
        }
        if (req.Method == HttpMethod.Delete)
            return DeleteThrows ? throw new HttpRequestException("secret-detail " + url) : new HttpResponseMessage(DeleteStatus);
        if (PollStatus is { } broken) return new(broken);
        if (ThrottlePoll > 0) { var busy = Busy(); ThrottlePoll--; return busy; }
        if (RunningPolls > 0)
        {
            RunningPolls--;
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { status = "running" }) };
        }
        if (FailedFile is var (key, code) && key == shown)
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { status = "failed",
                error = new { code = "InvalidRequest", innererror = new { code, message = "secret-detail" } } }) };
        if (FailNext > 0)
        {
            FailNext--;
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { status = "failed", error = new { message = "secret-detail" } }) };
        }
        var documents = Enumerable.Range(0, Documents).Select(_ => new { fields = Fields() }).ToArray();
        // The service uses these exact field names, so no naming policy is applied.
        return new(HttpStatusCode.OK) { Content = JsonContent.Create(options: new System.Text.Json.JsonSerializerOptions(), inputValue: new { status = "succeeded",
            analyzeResult = new { modelId = "prebuilt-receipt", apiVersion = "2024-11-30", documents,
                pages = shown == "columns" ? Pages(0, TwoColumns) : [] } }) };
    }
}
