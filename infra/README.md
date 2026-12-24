# Azure infrastructure

Keep Bicep entry points, reusable modules and non-secret environment parameters here. The proposed resources are described in [the architecture draft](../docs/architecture.md).

`test.bicep` hosts the app. `test-data.bicep` adds Azure SQL Database Basic, a Key Vault key for data protection, firewall rules for the app's outbound addresses and the two app settings, merged with the existing ones. SQL is in Sweden Central because the test subscription rejects new SQL servers in West Europe.

```powershell
./infra/Deploy-TestData.ps1          # what-if
./infra/Deploy-TestData.ps1 -Apply   # deploy, migrate and grant the app identity data access
```

The app does not start without the database setting this adds, so a new site needs it before the app is deployed; `Deploy-Test.ps1 -Deploy` stops if it is missing. Run it again after adding a migration and before deploying the app. It adds a temporary firewall rule for the operator and removes it afterwards. Rerun it if App Service outbound addresses change.

`receipt-intelligence.bicep` adds the F0 Document Intelligence account, the app identity's role and the settings `ALFRED_DOCUMENT_ENDPOINT` and `ALFRED_RECEIPT_ANALYSIS`. Reading stays `disabled` unless the owner turns it on and deploys with `analysisEnabled=true`. Enabled, the app imports and sends every receipt photo and PDF in the folder in the background, existing and new, up to the monthly page limit. Deploying it restarts the app, so avoid doing so during a bank consent.

Before deployment, validate the templates and review an Azure what-if preview. Use federated authentication for GitHub Actions and store secret values outside Git.
