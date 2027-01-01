# Connect Google Kalender

1. In project `personal-economy-assistant`, confirm that Google Calendar API is enabled. Set the app name to Alfred and supply the support and developer contact addresses in Google Auth Platform. [Calendar API](https://console.cloud.google.com/apis/library/calendar-json.googleapis.com?project=personal-economy-assistant) · [Branding](https://console.cloud.google.com/auth/branding?project=personal-economy-assistant)
2. Set the audience for the existing project. Use Internal only if the project belongs to a Google Workspace organization and only that organization will authorize it. For a personal Google account on an External project, add your account under Test users while the app is in Testing. Google Calendar refresh tokens issued to External apps in Testing expire after seven days. For ongoing owner use, select Publish app to move External to In production, then reconnect. Google may show an unverified-app warning for sensitive scopes. [Audience](https://console.cloud.google.com/auth/audience?project=personal-economy-assistant) · [Token lifetime](https://developers.google.com/identity/protocols/oauth2#expiration) · [Limited-audience verification exception](https://support.google.com/cloud/answer/13464323)
3. In Data Access, add `https://www.googleapis.com/auth/calendar.calendarlist.readonly` and `https://www.googleapis.com/auth/calendar.events`. These let Alfred list subscribed calendars and read or edit events as permitted by the connected account’s calendar roles. [Data Access](https://console.cloud.google.com/auth/scopes?project=personal-economy-assistant) · [Google Calendar scopes](https://developers.google.com/workspace/calendar/api/auth)
4. Create a **Web application** OAuth client and add the two exact authorized redirect URIs below. Download the client JSON to a private location outside the repository. You can also use separate web clients for local and test, each with its own redirect. [Clients](https://console.cloud.google.com/auth/clients?project=personal-economy-assistant) · [Web-server OAuth](https://developers.google.com/identity/protocols/oauth2/web-server)

   - `https://localhost:7443/kalender/google/callback`
   - `https://alfred-test-306ddedd0a9c.azurewebsites.net/kalender/google/callback`

5. Locally, run `./infra/Set-Calendar.ps1 -ClientFile '<private Google client JSON path>'` and start `./start-local.ps1 -Calendar`. Add `-Real` to use the local database copy. The script protects the client credentials with Windows DPAPI for your Windows user. In Alfred, open **Indstillinger → Google Kalender → Forbind Google Kalender** and grant both permissions using the Google account whose calendars you want to use.

## Azure test

Store the OAuth client ID and secret in Key Vault. Give the app’s system-assigned managed identity secret read access. Configure the following App Service settings, preserving the existing settings and data-protection key. [Key Vault references](https://learn.microsoft.com/azure/app-service/app-service-key-vault-references)

| App setting | Value |
| --- | --- |
| `Alfred__Calendar__ClientId` | `@Microsoft.KeyVault(SecretUri=https://<vault>.vault.azure.net/secrets/<client-id-name>/)` |
| `Alfred__Calendar__ClientSecret` | `@Microsoft.KeyVault(SecretUri=https://<vault>.vault.azure.net/secrets/<client-secret-name>/)` |
| `Alfred__Calendar__RedirectUri` | `https://alfred-test-306ddedd0a9c.azurewebsites.net/kalender/google/callback` |

Use a dedicated Google test account and synthetic events on Test. Once the configured build is deployed, authorize that account from Indstillinger. For rollback, remove the Calendar OAuth app settings or restore the previous artifact. No database migration is required. Alfred protects the refresh token with its existing data-protection keys and stores it in the provider session table. Event data is fetched on demand. Local and Azure authorize separately.

## Provider limits

- Google Calendar controls what a shared calendar reveals and whether Alfred can write. Alfred treats special Google event types and locked events as read-only.
- Alfred patches changed fields. Existing guest responses, Google Meet details and attachments stay with the event. The editor has no Meet or attachment fields.
- Alfred can split simple daily, weekday, weekly, monthly and yearly rules, including finite series. For custom rules or exceptions from the chosen occurrence onward, make the split in Google Calendar. Changes to time or recurrence for a whole series with existing exceptions also use Google Calendar. Google applies a split as separate API operations. If the result is uncertain, Alfred asks you to check both series before retrying.
- Google controls invitation delivery. The choices in Alfred send `all` or `none` to Google for the explicit save or deletion. [Google event updates](https://developers.google.com/workspace/calendar/api/v3/reference/events/patch)

Run `dotnet run --project src/Calendar.Tests` from the repository root and `npx playwright test --config calendar.config.js` from `design/tests`. The app uses a fake Google API and a synthetic LocalDB for both suites.

Indstillinger shows when the access expires only when Google names a lifetime (`refresh_token_expires_in`), counted from the time access was given. Otherwise it says "Ukendt". A connection made before that time was stored says so until it is renewed.
