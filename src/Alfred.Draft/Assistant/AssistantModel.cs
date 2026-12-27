using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.Core;
using Azure.Identity;

// The language model behind Alfred: one deployment in Azure AI Foundry, called with the Responses API.
public interface IAssistantModel
{
    bool Configured { get; }
    // Text as it arrives, then one final part with everything the model produced.
    IAsyncEnumerable<ModelPart> Respond(ModelRequest request, CancellationToken ct);
}

public sealed record ModelTool(string Name, string Description, JsonNode Parameters);
public sealed record ModelRequest(string Instructions, JsonArray Input, IReadOnlyList<ModelTool> Tools, int MaxOutputTokens);
// Output is the model's items (messages, function calls, reasoning), which go back with the tool results.
public sealed record ModelPart(string? Delta, JsonArray? Output = null, bool Incomplete = false);

// Only the status is kept: the service's error text can quote what was sent.
public sealed class ModelException(HttpStatusCode? status) : Exception("The model did not answer.")
{
    public HttpStatusCode? Status { get; } = status;
}

public sealed record ModelSettings(string? Endpoint, string? Deployment, string? Effort)
{
    public static ModelSettings From(IConfiguration config) =>
        new(config["ALFRED_FOUNDRY_ENDPOINT"], config["ALFRED_FOUNDRY_DEPLOYMENT"], config["ALFRED_FOUNDRY_EFFORT"]);

    // Only an Azure AI host, so a wrong setting cannot send the owner's data or token elsewhere.
    public bool Valid => !string.IsNullOrWhiteSpace(Deployment)
        && Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.PathAndQuery == "/"
        && uri.IsDefaultPort && uri.UserInfo.Length == 0
        && (uri.Host.EndsWith(".openai.azure.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".cognitiveservices.azure.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".services.ai.azure.com", StringComparison.OrdinalIgnoreCase));
}

public sealed class FoundryModel(HttpClient http, ModelSettings settings, Func<CancellationToken, Task<string>> token) : IAssistantModel
{
    public bool Configured => settings.Valid;

    // The app identity in Azure, the owner's own Azure CLI sign-in on their PC. There are no keys.
    public static FoundryModel Create(ModelSettings settings, bool cloud)
    {
        TokenCredential identity = cloud ? new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned) : new AzureCliCredential();
        var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromMinutes(2) };
        return new(http, settings, async ct => (await identity.GetTokenAsync(
            new TokenRequestContext(["https://cognitiveservices.azure.com/.default"]), ct)).Token);
    }

    public async IAsyncEnumerable<ModelPart> Respond(ModelRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = settings.Deployment,
            ["instructions"] = request.Instructions,
            ["input"] = request.Input.DeepClone(),
            ["max_output_tokens"] = request.MaxOutputTokens,
            ["stream"] = true,
            // The service keeps no copy of the conversation.
            ["store"] = false,
        };
        if (request.Tools.Count > 0)
            body["tools"] = new JsonArray(request.Tools.Select(t => (JsonNode)new JsonObject
            {
                ["type"] = "function", ["name"] = t.Name, ["description"] = t.Description,
                ["parameters"] = t.Parameters.DeepClone(), ["strict"] = false,
            }).ToArray());
        // Only reasoning models take these. Without stored answers their reasoning travels with the request.
        if (!string.IsNullOrWhiteSpace(settings.Effort))
        {
            body["reasoning"] = new JsonObject { ["effort"] = settings.Effort };
            body["include"] = new JsonArray("reasoning.encrypted_content");
        }

        HttpResponseMessage response;
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(settings.Endpoint!), "openai/v1/responses"))
            { Content = JsonContent.Create(body) };
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await token(ct));
            response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (Exception e) when (e is HttpRequestException or AuthenticationFailedException
            || e is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new ModelException(null);
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode) throw new ModelException(response.StatusCode);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
            var items = new JsonArray();
            while (true)
            {
                string? line;
                try { line = await reader.ReadLineAsync(ct); }
                catch (Exception e) when (e is IOException or HttpRequestException) { throw new ModelException(null); }
                if (line == null) break;
                if (!line.StartsWith("data: ", StringComparison.Ordinal) || line == "data: [DONE]") continue;
                JsonNode? data;
                try { data = JsonNode.Parse(line.AsSpan(6).ToString()); }
                catch (JsonException) { throw new ModelException(null); }
                switch ((string?)data?["type"])
                {
                    case "response.output_text.delta":
                        yield return new((string?)data!["delta"] ?? "");
                        break;
                    case "response.output_item.done":
                        items.Add(data!["item"]!.DeepClone());
                        break;
                    case "response.completed":
                        yield return new(null, items);
                        yield break;
                    case "response.incomplete":
                        yield return new(null, items, Incomplete: true);
                        yield break;
                    case "response.failed":
                    case "error":
                        throw new ModelException(null);
                }
            }
            // The stream broke off before the model had finished.
            throw new ModelException(null);
        }
    }
}

// Without settings there is no model, and the page says so.
public sealed class NoModel : IAssistantModel
{
    public bool Configured => false;
    public IAsyncEnumerable<ModelPart> Respond(ModelRequest request, CancellationToken ct) => throw new ModelException(null);
}
