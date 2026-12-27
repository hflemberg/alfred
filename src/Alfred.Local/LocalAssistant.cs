using System.Text.Json;

// Alfred's model on the owner's PC: the deployment that infra/Deploy-Assistant.ps1 noted outside the checkout, called
// with the owner's own Azure CLI sign-in. Without the file the page says that Alfred is not set up.
public static class LocalAssistant
{
    static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Alfred");

    public static void Add(IServiceCollection services, string? file = null)
    {
        file ??= Path.Combine(Folder, "Local", "foundry.json");
        if (!File.Exists(file)) return;
        using var json = JsonDocument.Parse(File.ReadAllText(file));
        string? Value(string name) => json.RootElement.TryGetProperty(name, out var v) ? v.GetString() : null;
        var settings = new ModelSettings(Value("endpoint"), Value("deployment"), Value("effort"));
        if (!settings.Valid) return;
        // The same separate CLI profile as the deployment scripts.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AZURE_CONFIG_DIR")))
            Environment.SetEnvironmentVariable("AZURE_CONFIG_DIR", Path.Combine(Folder, "AzureCLI"));
        services.AddSingleton<IAssistantModel>(_ => FoundryModel.Create(settings, cloud: false));
    }
}
