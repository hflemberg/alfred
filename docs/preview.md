# First interactive preview

## One app

Every section is served in the layout of the [design mockup](../design/index.html), fed by real data. Accounts and postings are under `/konti`, receipts under `/kvitteringer` and the receipt folder and bank connection under `/indstillinger`. Connecting a bank and renewing its consent are only there; other pages link to it. The receipt folder is chosen among the folders the Drive service account can see. Alfred only runs with a database. A feature that is not developed keeps its components with no data, and its controls do nothing. The app never shows the mockup's example data. The earlier `/live` pages redirect here. The bank callback stays at `/live/bank/callback`, so no registered address changes. Setup is described in the [bank](../src/Alfred.Draft/Bank/README.md) and [receipt](../src/Alfred.Draft/Receipts/README.md) notes.

Run on a trusted single-user workstation. Local mode trusts loopback connections, including other local processes. Do not expose this port via proxies, tunnels or shared machines. Keep keys outside the checkout. Restart after configuration changes. Do not record screenshots or browser traces of private pages.

```powershell
dotnet dev-certs https --trust
dotnet publish src/Alfred.Draft -c Release -o artifacts/owner
$env:ALFRED_TEST_DLL = 'artifacts/owner/Alfred.Draft.dll'
dotnet publish src/Alfred.Local -c Release -o artifacts/local
node --test src/host.test.mjs
$env:Alfred__Database = 'Server=(localdb)\MSSQLLocalDB;Database=Alfred;Integrated Security=true'
dotnet artifacts/owner/Alfred.Draft.dll --migrate true
dotnet artifacts/owner/Alfred.Draft.dll --local-draft true --urls https://127.0.0.1:5188
```

For an existing test site, use ZIP deployment only after verifying Easy Auth requires the expected owner. Do not reapply the initial test template over existing provider settings. Package only a clean publish directory, excluding configuration secrets and private files. Never enable HTTP request logging for callback URLs.

The host takes the menu, styles and behaviour from the mockup. The mockup file itself is the design reference and has its own tests. Use synthetic data for examples and screenshots.

## Try it locally with synthetic data

```powershell
.\start-local.ps1 -Background
```

Open <https://localhost:7443>. This needs the .NET 10 SDK and SQL Server LocalDB, and no Azure, bank or Google account. The first start may ask you to trust the development certificate.

To authorize Google Kalender explicitly, configure a Google web OAuth client and add `-Calendar` to the start command. Kalender then reads and writes directly through Google. [Google Kalender setup](google-calendar.md)

- The data is synthetic and lives in the LocalDB database `AlfredLocal`, with accounts grouped as in the mockup. Changes are kept between starts. `-Reset` starts over and `-Stop` stops the app. A database made before the groups existed shows them after `-Reset`.
- The charge points and McDonald's restaurants on the Bil map are made up, while the search asks the real [search service](place-search.md). To see real ones, run the app itself with `--local-draft true` as described [above](#one-app); it fetches them when it starts. The map tiles come from OpenStreetMap in both cases.
- The bank, Google Drive and Document Intelligence are stand-ins inside the process. Nothing is sent from the PC and nothing costs money, although the receipt pages still say a picture is sent to Azure.
- Connecting a bank goes straight back to the accounts.
- Nobody signs in: the app answers only this PC. It is a separate project, `src/Alfred.Local`, that is not published for Azure and refuses to start in App Service. `src/host.test.mjs` checks both.

A background instance runs until `-Stop` or a restart of the PC.

## Try it locally with your own data

There is no production environment, so your data is in Azure Test. It is copied one way into the LocalDB database `AlfredReal`; `AlfredLocal` stays synthetic. The local app is never pointed at the Azure database.

```powershell
.\Copy-RealData.ps1                     # refresh the copy
.\start-local.ps1 -Real -Background     # https://localhost:7443
```

- The car's picture is read from `%LOCALAPPDATA%\Alfred\Local\xc40.png`, outside every checkout.
- Trips and known places typed here are kept by a new copy: once the local copy has any, those of Azure Test are ignored.
- Addresses of trips and places, and points drawn on the map, are sent to the [search service](place-search.md) to be looked up.
- The copy needs the Azure sign-in used for deployment. It only reads the Azure database, inside one snapshot, adds a firewall rule for this PC and removes it again. No export file is written.
- The bank session, the data protection keys and the sign-in tables are not copied. Only row counts are printed.
- Corrections made locally stay in `AlfredReal`. **Running `Copy-RealData.ps1` again overwrites them**, except account groups, own account names, order, category choices and rules. Nothing is ever written back.
- Once you have chosen a category or added a rule in the local copy, a refresh keeps the local categories and rules and ignores those made in Azure Test.
- Once you have changed groups, names or order in the local copy, a refresh keeps the local ones and ignores those made in Azure Test. Accounts new in Azure Test start in the default group. A copy you never arranged takes Azure Test's. Dropping the database starts over.
- Starting the app brings the copy's schema up to date, so a new version does not need a new copy.
- The bank is switched off: no consent, callback or synchronization. No receipt is sent to Document Intelligence, so reading receipts costs nothing. The only background jobs fetch the public [charge points](charge-points.md) and [McDonald's restaurants](restaurants.md) when they are due; a `Copy-RealData.ps1` run replaces them with Azure Test's, and they are fetched again when Azure Test has none. Grouping and matching run after your own edits.
- "Hent billedliste fra Drev" and the folder view read Google Drive, as in Azure, and change only the local copy. A new file stays unread.
- Alfred's chat answers only when a [model is set up](#alfred-chat). Then your questions, and the data of yours that the answer needs, go to that Azure deployment and it is paid per use. Chats made here are kept by a new copy.
- The data is real. Keep the PC to yourself and record no screenshots. Delete the database when you are done: `sqlcmd -S "(localdb)\MSSQLLocalDB" -Q "DROP DATABASE AlfredReal"` with the app stopped.

### Receipt pictures

The grid shows Drive's own small renditions and the viewer and receipt pages larger ones. The original is fetched when the picture on a file page is opened, and for reading. Your browser keeps the renditions privately for a day, also after you sign out; other pages are not kept.

Pictures are read from Google Drive with the same code as in Azure, read-only, as the same service account. Azure proves its identity with its managed identity; on the PC your own Google sign-in stands in for it. No key is created or stored. `Copy-RealData.ps1` saves the folder and account names in `%LOCALAPPDATA%\Alfred\Local\drive.json`.

Until the following is done once, pictures are unavailable locally. It installs software and grants your Google account one role on the receipt service account, so decide first.

```powershell
winget install --id Google.CloudSDK      # then open a new PowerShell window
gcloud auth login                        # the account that manages the Google Cloud project
$d = Get-Content "$env:LOCALAPPDATA\Alfred\Local\drive.json" | ConvertFrom-Json
$project = $d.account -replace '^.*@|\.iam\.gserviceaccount\.com$'
gcloud iam service-accounts add-iam-policy-binding $d.account --project $project `
    --member "user:<your Google account>" --role roles/iam.serviceAccountTokenCreator
gcloud auth application-default login    # the same account; tick every box on Google's consent page
.\start-local.ps1 -Real -Background
```

The role lets that account act as the service account, which can only view the receipt folder. A new grant can take a few minutes to work. If a box on the consent page is left unticked, `gcloud` reports `cloud-platform scope is required but not consented` and saves no sign-in: run the command again. A new sign-in is picked up without a restart. A page whose pictures cannot be fetched says why. To undo it, use `remove-iam-policy-binding` with the same arguments and `gcloud auth application-default revoke`.

`dotnet run --project src/Local.Tests` checks the copy and the switched-off functions with synthetic data.

## Alfred chat

The chat needs a model deployment in Azure AI Foundry, created with [`infra/Deploy-Assistant.ps1`](../infra/README.md). Both local modes read its address and name from `%LOCALAPPDATA%\Alfred\Local\foundry.json` and sign in as you with the Azure CLI profile in `%LOCALAPPDATA%\Alfred\AzureCLI`. No key exists. Without the file the page says that Alfred is not set up.

The model cannot query the database or change anything. It can only call the read-only functions in `src/Alfred.Draft/Assistant/AssistantTools.cs`, which never return bank sessions, tokens or keys. Sums are computed by the database. Questions, answers and tool results are not logged.

## Run with your own providers

Follow the [host build and launch instructions](../src/README.md) from the repository root. Stop the previous instance before rebuilding in the same folder. Open [Alfred](http://127.0.0.1:5187/) and check [health](http://127.0.0.1:5187/health) for the published revision.

Run the tests on Windows from `design/tests`. The first command tests the mockup file and the rendered pages, the others start their own synthetic hosts.

```powershell
Set-Location design/tests
npm.cmd ci
npx.cmd playwright install chromium --only-shell
npm.cmd test
foreach ($config in 'app','import','pipeline','car','analyse','calendar','alfred','budget') { npx.cmd playwright test --config "$config.config.js" }
```

Keep the reviewed reference images unchanged.

## Publish a test preview

This is a manual preview until the full release pipeline exists. Use the same tested output. Run the following from the repository root with Azure CLI and Bicep installed. The signed-in deployment account becomes the only permitted viewer. Use the intended owner's account and verify the subscription locally.

The picture of the car on the Bil page belongs to Volvo and the repository is public, so it is not committed. To show it, copy the file into the published folder before zipping: `Copy-Item "$env:LOCALAPPDATA\Alfred\Local\xc40.png" artifacts/host/xc40.png`. The app serves it only behind the sign-in, as `/bil/bil.png`; `Car__Image` names another file. Without it the page shows the picture's text. Each ZIP replaces the folder, so copy it at every deploy.

```powershell
# Use POSIX paths for the Linux worker, including nested runtime assemblies.
tar.exe -a -cf artifacts/alfred-draft.zip -C artifacts/host .
tar.exe -tf artifacts/alfred-draft.zip
$env:AZURE_CONFIG_DIR = "$env:LOCALAPPDATA\Alfred\AzureCLI"
az login --output none
$subscription = Read-Host 'Test subscription ID'
az account set --subscription $subscription
./infra/Deploy-Test.ps1 -SubscriptionId $subscription -Prepare
```

Preparation can create the test resource group, Entra registration and service principal. Review the what-if for the test group only. Deployment provisions billable Linux B1 capacity and checks owner restrictions before uploading.

```powershell
./infra/Deploy-Test.ps1 -SubscriptionId $subscription -Deploy
```

In a private browser, check that the returned URL redirects to sign-in. After owner sign-in, verify the revision at `/health`, open an account and a receipt. Never share authentication cookies or diagnostic payloads. If access is unexpectedly public, stop the test app immediately. For failed releases, restore the previous verified ZIP and repeat these checks. If none exists, stop the app and report the failure. Stopping the app alone does not end plan charges.
