# First interactive preview

The .NET 10 host packages the Danish mockup from [design](../design/index.html). Use synthetic data only. Browser preferences may persist, but receipt grouping is session-only. This preview does not provision SQL, register viewers, contact a bank or connect to Drive.

## Run locally

Follow the [host build and launch instructions](../src/README.md) from the repository root. Stop the previous instance before rebuilding in the same folder. Open [Alfred](http://127.0.0.1:5187/) and check [health](http://127.0.0.1:5187/health) for the published revision.

In another PowerShell window on Windows, run the regression suite against the running site.

```powershell
Set-Location design/tests
npm.cmd ci
npx.cmd playwright install chromium --only-shell
$env:ALFRED_LOCAL_TEST = '1'
npm.cmd test
```

The Vitest check uses the source DOM. Playwright exercises the hosted page at phone and desktop widths. Keep the approved reference images unchanged.

## Publish a test preview

This is a manual preview until the full release pipeline exists. Use the same tested output. Run the following from the repository root with Azure CLI and Bicep installed. The signed-in deployment account becomes the only permitted viewer. Use the intended owner's account and verify the subscription locally.

```powershell
Compress-Archive -Path artifacts/host/* -DestinationPath artifacts/alfred-draft.zip -Force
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

In a private browser, check that the returned URL redirects to sign-in. After owner sign-in, verify the revision at `/health`, open an account and confirm a grouped receipt. Never share authentication cookies or diagnostic payloads. If access is unexpectedly public, stop the test app immediately. For failed releases, restore the previous verified ZIP and repeat these checks. If none exists, stop the app and report the failure. Stopping the app alone does not end plan charges.
