# First interactive preview

## One app

Every section is served in the layout of the [design mockup](../design/index.html), fed by real data. Accounts and postings are under `/konti`, receipts under `/kvitteringer` and the receipt folder and bank connection under `/indstillinger`. A feature that is not developed keeps its components with no data, and its controls do nothing. The app never shows the mockup's example data. The earlier `/live` pages redirect here. The bank callback stays at `/live/bank/callback`, so no registered address changes. Setup is described in the [bank](../src/Alfred.Draft/Bank/README.md) and [receipt](../src/Alfred.Draft/Receipts/README.md) notes.

Run on a trusted single-user workstation. Local mode trusts loopback connections, including other local processes. Do not expose this port via proxies, tunnels or shared machines. Keep keys outside the checkout. Restart after configuration changes. Do not record screenshots or browser traces of private pages.

```powershell
dotnet dev-certs https --trust
dotnet publish src/Alfred.Draft -c Release -o artifacts/owner
$env:ALFRED_TEST_DLL = 'artifacts/owner/Alfred.Draft.dll'
dotnet publish src/Alfred.Local -c Release -o artifacts/local
node --test src/host.test.mjs
dotnet artifacts/owner/Alfred.Draft.dll --local-draft true --urls https://127.0.0.1:5188
```

For an existing test site, use ZIP deployment only after verifying Easy Auth requires the expected owner. Do not reapply the initial test template over existing provider settings. Package only a clean publish directory, excluding configuration secrets and private files. Never enable HTTP request logging for callback URLs.

The host takes the menu, styles and behaviour from the mockup. The mockup file itself is the design reference and has its own tests. Use synthetic data for examples and screenshots.

## Try it locally with synthetic data

```powershell
.\start-local.ps1 -Background
```

Open <https://localhost:7443>. This needs the .NET 10 SDK and SQL Server LocalDB, and no Azure, bank or Google account. The first start may ask you to trust the development certificate.

- The data is synthetic and lives in the LocalDB database `AlfredLocal`. Changes are kept between starts. `-Reset` starts over and `-Stop` stops the app.
- The bank, Google Drive and Document Intelligence are stand-ins inside the process. Nothing is sent from the PC and nothing costs money, although the receipt pages still say a picture is sent to Azure.
- Connecting a bank goes straight back to the accounts.
- Nobody signs in: the app answers only this PC. It is a separate project, `src/Alfred.Local`, that is not published for Azure and refuses to start in App Service. `src/host.test.mjs` checks both.

A background instance runs until `-Stop` or a restart of the PC.

## Run with your own providers

Follow the [host build and launch instructions](../src/README.md) from the repository root. Stop the previous instance before rebuilding in the same folder. Open [Alfred](http://127.0.0.1:5187/) and check [health](http://127.0.0.1:5187/health) for the published revision.

Run the tests on Windows from `design/tests`. The first command tests the mockup file and the rendered pages, the others start their own synthetic hosts.

```powershell
Set-Location design/tests
npm.cmd ci
npx.cmd playwright install chromium --only-shell
npm.cmd test
foreach ($config in 'app','bank','import','pipeline') { npx.cmd playwright test --config "$config.config.js" }
```

Keep the reviewed reference images unchanged.

## Publish a test preview

This is a manual preview until the full release pipeline exists. Use the same tested output. Run the following from the repository root with Azure CLI and Bicep installed. The signed-in deployment account becomes the only permitted viewer. Use the intended owner's account and verify the subscription locally.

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
