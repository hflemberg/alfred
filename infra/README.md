# Azure infrastructure

Keep Bicep entry points, reusable modules and non-secret environment parameters here. The proposed resources are described in [the architecture draft](../docs/architecture.md).

`test.bicep` hosts the app. `test-data.bicep` adds Azure SQL Database Basic, a Key Vault key for data protection, firewall rules for the app's outbound addresses and the two app settings, merged with the existing ones. SQL is in Sweden Central because the test subscription rejects new SQL servers in West Europe.

```powershell
./infra/Deploy-TestData.ps1          # what-if
./infra/Deploy-TestData.ps1 -Apply   # deploy, migrate and grant the app identity data access
```

Run it again after adding a migration and before deploying the app. It adds a temporary firewall rule for the operator and removes it afterwards. Rerun it if App Service outbound addresses change.

Before deployment, validate the templates and review an Azure what-if preview. Use federated authentication for GitHub Actions and store secret values outside Git.
