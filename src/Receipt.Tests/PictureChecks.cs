using System.Net;
using ImageMagick;
using Microsoft.EntityFrameworkCore;

// Renditions of receipt pictures: what is fetched from Drive, what the browser may keep and the fallbacks.
public static class PictureChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Picture check failed: " + check); }

    public static async Task Run(HttpClient client, IDbContextFactory<AlfredDb> factory, ReceiptPipeline pipeline, FakeDrive drive, IEnumerable<string> lines, Func<Task> reset)
    {
        await reset();
        byte[] Picture(MagickFormat format, uint width, uint height)
        {
            using var image = new MagickImage(MagickColors.White, width, height);
            return image.ToByteArray(format);
        }
        var large = Picture(MagickFormat.Jpeg, 2400, 3200);
        drive.Files = [FakeDrive.Raw("j", "En.jpg", "image/jpeg", large),
            FakeDrive.Raw("h", "To.heic", "image/heic", PhotoChecks.Heic()),
            FakeDrive.Raw("p", "Tre.pdf", "application/pdf", "%PDF-1.4|pdf"u8.ToArray())];
        await pipeline.Import(default);
        async Task<long> Id(string name)
        {
            await using var db = await factory.CreateDbContextAsync();
            return (await db.ReceiptImages.SingleAsync(i => i.FileName == name)).ReceiptImageId;
        }
        var id = await Id("En.jpg");
        var address = $"/kvitteringer/billeder/{id}";
        var list = await client.GetStringAsync("/kvitteringer/uidentificerede");
        var version = System.Text.RegularExpressions.Regex.Match(list, $@"billeder/{id}\?size=thumb&amp;v=([0-9a-f]+)").Groups[1].Value;
        // The card opens the review page; the large view is there.
        Require(version.Length > 0 && list.Contains($"href=\"/kvitteringer/u/{id}\""));
        var page = await client.GetStringAsync($"/kvitteringer/{id}");
        Require(page.Contains($"src='{address}?size=view&amp;v={version}'") && page.Contains($"href='{address}'"));

        async Task<(HttpResponseMessage Response, byte[] Bytes)> Get(string url)
        {
            var response = await client.GetAsync(url);
            return (response, await response.Content.ReadAsByteArrayAsync());
        }
        string Cache(HttpResponseMessage response) => response.Headers.CacheControl?.ToString() ?? "";

        // Drive's rendition, with one metadata request and no download of the original.
        drive.Thumbnails = true; drive.Requests.Clear();
        var (shown, bytes) = await Get($"{address}?size=thumb&v={version}");
        Require(shown.StatusCode == HttpStatusCode.OK && shown.Content.Headers.ContentType?.MediaType == "image/jpeg");
        Require(drive.Downloads == 0 && drive.Requests.Count == 2 && drive.Requests[1].EndsWith("=s600", StringComparison.Ordinal));
        Require(Cache(shown).Contains("private") && Cache(shown).Contains("max-age=86400") && !Cache(shown).Contains("public"));
        Require(!shown.Headers.ToString().Contains("secret-") && !System.Text.Encoding.Latin1.GetString(bytes).Contains("secret-"));
        // Kept on the server, while membership of the folder is still checked.
        drive.Requests.Clear();
        await Get($"{address}?size=thumb&v={version}");
        Require(drive.Requests.Count == 1 && drive.Requests[0].Contains("parents"));
        drive.Requests.Clear();
        await Get($"{address}?size=view&v={version}");
        Require(drive.Requests.Count == 2 && drive.Requests[1].EndsWith("=s1600", StringComparison.Ordinal));
        // An address that does not name this file's version is not kept by the browser.
        Require(Cache((await Get($"{address}?size=thumb")).Response) == "no-store");
        Require(Cache((await Get($"{address}?size=thumb&v=0")).Response) == "no-store");
        // The original is what it was.
        drive.Requests.Clear();
        (shown, bytes) = await Get(address);
        Require(bytes.AsSpan().SequenceEqual(large) && drive.Downloads == 1 && Cache(shown) == "no-store");

        // No usable rendition: the original is shrunk here.
        async Task Fallback(string url, uint side, int thumbnailRequests)
        {
            pipeline.Resume();
            drive.Requests.Clear();
            var (answer, content) = await Get(url);
            var info = new MagickImageInfo(content);
            Require(answer.StatusCode == HttpStatusCode.OK && answer.Content.Headers.ContentType?.MediaType == "image/jpeg");
            Require(Math.Max(info.Width, info.Height) <= side && drive.Downloads == 1);
            Require(drive.Requests.Count(r => r.Contains("secret-thumb")) == thumbnailRequests);
        }
        drive.ThumbnailStatus = HttpStatusCode.Forbidden;
        await Fallback($"{address}?size=thumb", 600, 1);
        drive.ThumbnailStatus = null; drive.ThumbnailHost = "other.invalid";
        await Fallback($"{address}?size=view", 1600, 0);
        drive.Thumbnails = false;
        await Fallback($"{address}?size=thumb", 600, 0);
        await Fallback($"/kvitteringer/billeder/{await Id("To.heic")}?size=thumb", 600, 0);
        var (pdf, _) = await Get($"/kvitteringer/billeder/{await Id("Tre.pdf")}?size=view");
        Require(pdf.Content.Headers.ContentType?.MediaType == "application/pdf");

        // A file that left the folder is not served, and neither pages nor logs name Drive's own references.
        drive.Files.RemoveAt(0);
        (shown, _) = await Get($"{address}?size=thumb&v={version}");
        Require(shown.StatusCode != HttpStatusCode.OK && !Cache(shown).Contains("max-age"));
        var log = string.Join("\n", lines);
        Require(!(list + page).Contains("secret-") && !log.Contains("secret-"));
    }
}
