using System.Security.Cryptography;
using System.Text.Json;
using Alfred.Calendar;
using Google.Apis.Auth.OAuth2;
using Microsoft.EntityFrameworkCore;

// The app over a local copy of real data. There is no bank, no synchronization and no Document Intelligence. The
// outside services are Google Drive, read with the same code as the deployed app, Google Kalender when asked for, and
// the public charge points of the Bil map, which send nothing of the owner's.
public static class CopiedData
{
    // The picture of the car, kept outside the checkout because the repository is public.
    public static readonly string CarPicture = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Alfred", "Local", "xc40.png");

    const string Disabled = "Slået fra: her vises en lokal kopi af dine data. Intet blev sendt til banken.";

    public static async Task<WebApplication> Build(string database, ReceiptDrive drive, string address, bool calendar = false,
        bool chargePoints = false, bool assistant = false)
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
        if (calendar) CalendarCredentials.Register(builder.Services, builder.Configuration, localFile: true);
        // The owner's own start also fetches the map's datasets and retries address lookups; the checks do not.
        if (chargePoints)
        {
            builder.Services.AddChargePoints(builder.Configuration);
            builder.Services.AddTripLog(builder.Configuration);
        }
        builder.Configuration["Car:Image"] = CarPicture;
        // Questions about the copy go to the model, when one is set up. The checks leave it out.
        if (assistant) LocalAssistant.Add(builder.Services);
        builder.Services.AddSingleton(_ => new EnableBanking(builder.Configuration, new Offline()));
        builder.Services.AddSingleton<BankStore>();
        builder.Services.AddSingleton(drive);
        // No analyzer and no bank or receipt worker is registered, so nothing can be read or synchronized.
        builder.Services.AddSingleton(new ReceiptOptions { Enabled = false });
        builder.Services.AddSingleton<ReceiptPipeline>();
        builder.WebHost.UseUrls(address);
        var app = builder.Build();

        await using (var db = await app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>().CreateDbContextAsync())
        {
            if (!await db.Database.CanConnectAsync())
                throw new InvalidOperationException("The copy is missing. Run .\\Copy-RealData.ps1 first.");
            // The copy is this PC's own database, so a newer app brings it up to date without a new copy.
            await db.Database.MigrateAsync();
            await Categorizer.Apply(db, default);
        }

        app.UseOwnerGuard(azure: false, local: true, owner: null);
        // Everything that would call the bank answers here instead.
        app.Use((context, next) => context.Request.Path == "/konti/connect" || context.Request.Path == "/live/bank/callback"
            ? Shell.Page(Area.Settings, ReceiptPages.Notice(Disabled, true), 409).ExecuteAsync(context)
            // The button for the bank's raw answer shows the text it gets, so it gets the words alone.
            : context.Request.Path == "/konti/raa"
            ? Results.Text(Disabled, "text/plain; charset=utf-8", statusCode: 409).ExecuteAsync(context)
            : next());
        // Groups, names or order chosen here are marked, so the next copy keeps them.
        app.Use(async (context, next) =>
        {
            await next();
            if (HttpMethods.IsPost(context.Request.Method) && context.Response.StatusCode < 400
                && context.Request.Path.Value == "/konti/grupper")
                await RealCopy.MarkOrganised(database);
        });
        var receipts = app.MapReceiptRoutes();
        var bank = app.MapBankRoutes();
        app.MapSections(bank.Notice, receipts, bank.Settings);
        return app;
    }

    // Azure signs in as the service account with the app's managed identity. Here the owner's own Google sign-in on
    // this PC (application default credentials) stands in for that identity. No key is stored or created.
    // The folder and account are the deployed app's two settings, saved by Copy-RealData.ps1 outside the checkout.
    public static ReceiptDrive LocalDrive(string settingsFile, string? signInFile = null,
        Google.Apis.Http.IHttpClientFactory? google = null)
    {
        var http = ReceiptDrive.Client();
        string folder = "", account = "";
        if (File.Exists(settingsFile))
        {
            using var json = JsonDocument.Parse(File.ReadAllText(settingsFile));
            folder = json.RootElement.GetProperty("folder").GetString() ?? "";
            account = json.RootElement.GetProperty("account").GetString() ?? "";
        }
        signInFile ??= SignInFile();
        // The library's own default credential remembers a missing sign-in until the app stops, so the file is read
        // here, and again whenever a new sign-in has rewritten it. Its impersonation also drops Google's reason for a
        // refusal, so that one call is made here.
        var client = (google ?? new Google.Apis.Http.HttpClientFactory()).CreateHttpClient(new Google.Apis.Http.CreateHttpClientArgs());
        var gate = new SemaphoreSlim(1);
        DateTime written = default, expires = default;
        var token = "";
        return new ReceiptDrive(http, folder, async ct =>
        {
            if (!File.Exists(signInFile)) throw new DriveAccessException("no-sign-in",
                "Billederne kan ikke hentes: denne PC er ikke logget ind hos Google. " + SignInAgain);
            await gate.WaitAsync(ct);
            try
            {
                var changed = File.GetLastWriteTimeUtc(signInFile);
                if (changed == written && DateTime.UtcNow < expires) return token;
                var user = (await CredentialFactory.FromFileAsync<UserCredential>(signInFile, ct)).ToGoogleCredential();
                if (google != null) user = user.CreateWithHttpClientFactory(google);
                using var request = new HttpRequestMessage(HttpMethod.Post,
                    $"https://iamcredentials.googleapis.com/v1/projects/-/serviceAccounts/{account}:generateAccessToken")
                { Content = JsonContent.Create(new { scope = new[] { "https://www.googleapis.com/auth/drive.readonly" }, lifetime = "3600s" }) };
                request.Headers.Authorization = new("Bearer", await ((ITokenAccess)user).GetAccessTokenForRequestAsync(null, ct));
                using var response = await client.SendAsync(request, ct);
                var answer = await response.Content.ReadAsStringAsync(ct);
                if (!response.IsSuccessStatusCode) throw new HttpRequestException(answer, null, response.StatusCode);
                using var json = JsonDocument.Parse(answer);
                (token, written, expires) = (json.RootElement.GetProperty("accessToken").GetString()!, changed, DateTime.UtcNow.AddMinutes(50));
                return token;
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { throw Explain(e); }
            finally { gate.Release(); }
        });
    }

    const string SignInAgain = "Kør 'gcloud auth application-default login', sæt flueben i alle felter på Googles side, og genindlæs.";

    // Where gcloud writes the application default credentials.
    static string SignInFile()
    {
        if (Environment.GetEnvironmentVariable("GOOGLE_APPLICATION_CREDENTIALS") is { Length: > 0 } named) return named;
        var config = Environment.GetEnvironmentVariable("CLOUDSDK_CONFIG") is { Length: > 0 } set ? set
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "gcloud");
        return Path.Combine(config, "application_default_credentials.json");
    }

    // Google's answer is only searched for its reason. None of it reaches the page or the log.
    static DriveAccessException Explain(Exception e)
    {
        var answer = e.ToString();
        bool Says(params string[] any) => any.Any(a => answer.Contains(a, StringComparison.OrdinalIgnoreCase));
        var (code, text) =
            Says("insufficient authentication scopes", "ACCESS_TOKEN_SCOPE_INSUFFICIENT", "invalid_scope")
                ? ("missing-scope", "Google-login på denne PC mangler en tilladelse. " + SignInAgain)
            : Says("invalid_grant", "invalid_rapt", "invalid_client")
                ? ("sign-in-expired", "Google-login på denne PC er udløbet eller trukket tilbage. " + SignInAgain)
            : Says("SERVICE_DISABLED", "has not been used in project", "it is disabled")
                ? ("api-disabled", "IAM Service Account Credentials API er slået fra i Google-projektet. Slå den til, og genindlæs.")
            : Says("iam.serviceAccounts.getAccessToken", "PERMISSION_DENIED")
                ? ("not-permitted", "Din Google-konto må ikke handle som appens servicekonto. Giv kontoen rollen Service Account Token Creator, vent et par minutter, og genindlæs.")
            : ("unknown", "Google-login på denne PC virkede ikke. " + SignInAgain);
        return new DriveAccessException(code, "Billederne kan ikke hentes: " + text);
    }

    // Stands where the bank's API would be.
    sealed class Offline : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("Switched off for copied data");
    }
}
