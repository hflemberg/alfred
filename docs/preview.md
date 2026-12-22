# First interactive preview

## Owner connections

The root page remains a synthetic demo. Open **Indstillinger → Åbn egne data** or go to [Egne data](https://127.0.0.1:5188/live) for separate, read-only provider views. These pages never fall back to simulated balances or images. Setup is described in the [bank](../src/Alfred.Draft/Bank/README.md) and [receipt](../src/Alfred.Draft/Receipts/README.md) notes.

Run on a trusted single-user workstation. Local mode trusts loopback connections, including other local processes. Do not expose this port via proxies, tunnels or shared machines. Keep keys outside the checkout. Restart after configuration changes. Do not record screenshots or browser traces of private pages.

```powershell
dotnet dev-certs https --trust
dotnet publish src/Alfred.Draft -c Release -o artifacts/owner
$env:ALFRED_TEST_DLL = 'artifacts/owner/Alfred.Draft.dll'
node --test src/host.test.mjs
dotnet artifacts/owner/Alfred.Draft.dll --local-draft true --urls https://127.0.0.1:5188
```

In the UI test shell below, set `$env:ALFRED_INTEGRATION_TEST='1'` instead of ALFRED_LOCAL_TEST to test the hosted integration hub at 5188. The hub tests stop before any actual provider data appears. The original 5187 instructions are for the isolated demo workflow.

For an existing test site, use ZIP deployment only after verifying Easy Auth requires the expected owner. Do not reapply the initial test template over existing provider settings. Package only a clean publish directory, excluding configuration secrets and private files. Never enable HTTP request logging for callback URLs.

The .NET 10 host packages the Danish mockup from [design](../design/index.html). Use synthetic data only. Browser preferences may persist, but receipt grouping is session-only. The demo page does not use SQL, register viewers, contact a bank or connect to Drive. The owner connection pages do, as described above.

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

In a private browser, check that the returned URL redirects to sign-in. After owner sign-in, verify the revision at `/health`, open an account and confirm a grouped receipt. Never share authentication cookies or diagnostic payloads. If access is unexpectedly public, stop the test app immediately. For failed releases, restore the previous verified ZIP and repeat these checks. If none exists, stop the app and report the failure. Stopping the app alone does not end plan charges.
