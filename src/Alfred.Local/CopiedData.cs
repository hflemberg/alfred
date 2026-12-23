using System.Security.Cryptography;
using System.Text.Json;
using Google.Apis.Auth.OAuth2;
using Microsoft.EntityFrameworkCore;

// The app over a local copy of real data. There is no bank, no synchronization and no Document Intelligence. The one
// outside service is Google Drive, read with the same code as the deployed app.
public static class CopiedData
{
    const string Disabled = "Slået fra: her vises en lokal kopi af dine data. Intet blev sendt til banken.";

    public static async Task<WebApplication> Build(string database, ReceiptDrive drive, string address)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.AddFilter(AlfredLogging.Allows);
        using var key = RSA.Create(2048);
        builder.Configuration["Alfred:Database"] = RealCopy.LocalDatabase(database);
        builder.Configuration["Alfred:DataProtectionKey"] = "";
        // The pages only show a saved bank connection when a bank is configured. This key exists nowhere else.
        builder.Configuration["Bank:PrivateKey"] = key.ExportPkcs8PrivateKeyPem();
        builder.Configuration["Bank:PrivateKeyPath"] = "";
        builder.Configuration["Bank:ApplicationId"] = Guid.NewGuid().ToString();
        builder.Configuration["Bank:RedirectUri"] = "https://localhost:7443/live/bank/callback";

        builder.Services.AddAlfredData(builder.Configuration, cloud: false);
        builder.Services.AddSingleton(_ => new EnableBanking(builder.Configuration, new Offline()));
        builder.Services.AddSingleton<BankStore>();
        builder.Services.AddSingleton(drive);
        // No analyzer and no background worker is registered, so nothing can be read or synchronized.
        builder.Services.AddSingleton(new ReceiptOptions { Enabled = false });
        builder.Services.AddSingleton<ReceiptPipeline>();
        builder.WebHost.UseUrls(address);
        var app = builder.Build();

        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync())
            if (!await db.Database.CanConnectAsync() || (await db.Database.GetPendingMigrationsAsync()).Any())
                throw new InvalidOperationException("The copy is missing or out of date. Run .\\Copy-RealData.ps1 first.");

        app.UseOwnerGuard(azure: false, local: true, owner: null);
        // Everything that would call the bank answers here instead.
        app.Use((context, next) => context.Request.Path == "/konti/connect" || context.Request.Path == "/live/bank/callback"
            ? Shell.Page(Area.Settings, ReceiptPages.Notice(Disabled, true), 409).ExecuteAsync(context)
            : next());
        var receipts = app.MapReceiptRoutes();
        var bank = app.MapBankRoutes();
        app.MapSections(bank.Notice, receipts, bank.Settings);
        return app;
    }

    // Azure signs in as the service account with the app's managed identity. Here the owner's own Google sign-in on
    // this PC (application default credentials) stands in for that identity. No key is stored or created.
    // The folder and account are the deployed app's two settings, saved by Copy-RealData.ps1 outside the checkout.
    public static ReceiptDrive LocalDrive(string settingsFile)
    {
        var http = ReceiptDrive.Client();
        string folder = "", account = "";
        if (File.Exists(settingsFile))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(settingsFile));
            folder = json.RootElement.GetProperty("folder").GetString() ?? "";
            account = json.RootElement.GetProperty("account").GetString() ?? "";
        }
        GoogleCredential? credential = null;
        return new ReceiptDrive(http, folder, async ct =>
        {
            credential ??= (await GoogleCredential.GetApplicationDefaultAsync(ct)).Impersonate(
                new ImpersonatedCredential.Initializer(account) { Scopes = ["https://www.googleapis.com/auth/drive.readonly"] });
            return await ((ITokenAccess)credential).GetAccessTokenForRequestAsync(null, ct);
        });
    }

    // Stands where the bank's API would be.
    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("Switched off for copied data");
    }
}
