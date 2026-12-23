using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
static void Require(bool result) { if (!result) throw new Exception("Receipt test failed"); }
if (args.Contains("--example")) { Shell.Clock = new FixedClock(); Console.Write(ReceiptDrive.Render([("Billede 01.jpg","sample"),("Billede 02.heic",null)],"page2")); return; }
await FederationChecks.Run();
var handler = new Fake();
var drive = new ReceiptDrive(new HttpClient(handler), "folder", _ => Task.FromResult("synthetic"));
var page = await drive.List(null, default);
Require(page.Contains("&lt;test&gt;.jpg") && !page.Contains("<test>") && page.Contains("Næste"));
Require(handler.Count == 1);
Require(await drive.Read("not/a/file",default) is null && handler.Count == 1);
Require(await drive.Read("outsider",default) is null && handler.Count == 2);
Require(await drive.Read("valid",default) is not null && handler.Count == 4);
Require(ReceiptDrive.Render([("a.jpg","k")],null).Contains("src='/kvitteringer/drev/foto/k?size=thumb'"));
Require(ReceiptDrive.Render([],null).Contains("Ingen billeder"));
Console.WriteLine("Receipt scope and HTML checks passed.");
class Fake : HttpMessageHandler {
 public int Count;
 protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token) {
    Count++;
    if (req.Headers.Authorization?.Parameter != "synthetic") throw new Exception();
    var url = Uri.UnescapeDataString(req.RequestUri!.ToString());
    var data = url.Contains("alt=media") ? "image" :
      url.Contains("outsider") ? """{"parents":["different"],"mimeType":"image/jpeg","trashed":false}""" :
      url.Contains("/valid") ? """{"parents":["folder"],"mimeType":"image/jpeg","trashed":false}""" :
      url.Contains("'folder' in parents") ? """{"files":[{"id":"valid","name":"<test>.jpg","mimeType":"image/jpeg"}],"nextPageToken":"next"}""" : throw new Exception();
    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(data,Encoding.UTF8,data=="image"?"image/jpeg":"application/json") });
 }
}

// The saved picture of the folder view was taken that day.
sealed class FixedClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 12, 23, 11, 0, 0, TimeSpan.Zero);
}
