using System.IO.Pipelines;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// Stands where the model deployment would be, with the events of the Responses API. Every answer is made up.
sealed class FakeFoundry : HttpMessageHandler
{
    public List<(JsonObject Body, string? Token, Uri Address)> Requests = [];
    public List<JsonObject> Asked => [.. Requests.Where(r => !Summary(r.Body)).Select(r => r.Body)];
    public static bool Summary(JsonObject body) => ((string)body["instructions"]!).StartsWith("Summarise", StringComparison.Ordinal);
    // A held answer waits here once before its first words and once before its last.
    public SemaphoreSlim Gate = new(0);
    public HttpStatusCode? Refuse;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = (JsonObject)JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;
        lock (Requests) Requests.Add((body, request.Headers.Authorization?.Parameter, request.RequestUri!));
        if (Refuse is { } status) return new(status) { Content = new StringContent("echo: " + body.ToJsonString()) };
        var input = (JsonArray)body["input"]!;
        var last = input[^1]!;
        var pipe = new Pipe();
        _ = Task.Run(async () =>
        {
            async Task Send(object data)
            {
                await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes("data: " + JsonSerializer.Serialize(data) + "\n\n"));
                await pipe.Writer.FlushAsync();
            }
            Task Say(string text) => Send(new { type = "response.output_text.delta", delta = text });
            Task Done() => Send(new { type = "response.completed", response = new { } });
            Task Call(string name, object arguments) => Send(new
            {
                type = "response.output_item.done",
                item = new { type = "function_call", call_id = "call-" + name, name, arguments = JsonSerializer.Serialize(arguments) }
            });
            try
            {
                if (Summary(body)) { await Say("Kort resume."); await Done(); return; }
                if ((string?)last["type"] == "function_call_output")
                {
                    var result = JsonNode.Parse((string)last["output"]!)!;
                    await Say(result["error"] is { } error ? "Værktøjet sagde: " + error : $"Du har brugt {result["total"]} kr. i supermarkeder.");
                    await Done();
                    return;
                }
                var question = (string)last["content"]!;
                if (question.Contains("supermarked"))
                {
                    await Call("get_spending", new { from = "2026-12-01", supermarkets_only = true });
                    await Done();
                }
                else if (question.StartsWith("loop")) { await Call("get_accounts", new { }); await Done(); }
                else if (question.StartsWith("slet")) { await Call("delete_everything", new { }); await Done(); }
                else if (question.StartsWith("vent"))
                {
                    await Gate.WaitAsync(TimeSpan.FromSeconds(20));
                    await Say("Første del");
                    await Gate.WaitAsync(TimeSpan.FromSeconds(20));
                    await Say(" og resten.");
                    await Done();
                }
                else if (question.StartsWith("afbrudt")) await Say("Halvt svar");
                else
                {
                    await Say(question.StartsWith("markup") ? "<img src=x onerror=alert(1)> **fed**" : "Svar: ");
                    await Say(question.StartsWith("markup") ? "" : question);
                    await Done();
                }
            }
            finally { await pipe.Writer.CompleteAsync(); }
        }, CancellationToken.None);
        return new(HttpStatusCode.OK) { Content = new StreamContent(pipe.Reader.AsStream()) };
    }
}

// Lets a test show the page without a model.
sealed class Switchable(IAssistantModel inner) : IAssistantModel
{
    public bool On = true;
    public bool Configured => On && inner.Configured;
    public IAsyncEnumerable<ModelPart> Respond(ModelRequest request, CancellationToken ct) => inner.Respond(request, ct);
}
