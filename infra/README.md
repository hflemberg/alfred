# Azure infrastructure

Keep Bicep entry points, reusable modules and non-secret environment parameters here. The proposed resources are described in [the architecture draft](../docs/architecture.md).

`test.bicep` hosts the app. `test-data.bicep` adds Azure SQL Database Basic, a Key Vault key for data protection, firewall rules for the app's outbound addresses and the two app settings, merged with the existing ones. SQL is in Sweden Central because the test subscription rejects new SQL servers in West Europe.

```powershell
./infra/Deploy-TestData.ps1          # what-if
./infra/Deploy-TestData.ps1 -Apply   # deploy, migrate and grant the app identity data access
```

The app does not start without the database setting this adds, so a new site needs it before the app is deployed; `Deploy-Test.ps1 -Deploy` stops if it is missing. Run it again after adding a migration and before deploying the app. It adds a temporary firewall rule for the operator and removes it afterwards. Rerun it if App Service outbound addresses change.

`receipt-intelligence.bicep` adds the F0 Document Intelligence account, the app identity's role and the settings `ALFRED_DOCUMENT_ENDPOINT` and `ALFRED_RECEIPT_ANALYSIS`. Reading stays `disabled` unless the owner turns it on and deploys with `analysisEnabled=true`. Enabled, the app imports and sends every receipt photo and PDF in the folder in the background, existing and new, up to the monthly page limit. Deploying it restarts the app, so avoid doing so during a bank consent.

`assistant.bicep` adds the Azure AI Foundry account for Alfred's chat (Sweden Central, Entra ID only, no keys), the role that lets the owner and the app call it, a monthly budget warning on the account and, on request, the model deployment and the app settings `ALFRED_FOUNDRY_ENDPOINT` and `ALFRED_FOUNDRY_DEPLOYMENT`. The model is paid per use. On 27 December 2026 the owner chose the cheapest capable option without a requirement on where it processes, so the default is `gpt-oss-120b`, version 4, as Global Standard: questions and tool results may be processed outside the EU. It costs $0.15 per million input tokens and $0.60 per million output tokens (Sweden Central retail), takes text only and retires on 15 September 2027. `gpt-6-luna` is cheaper ($0.10 and $0.50), reads images and files and retires in March 2028, but the subscription has no quota for it in any deployment type; request it at https://aka.ms/oai/stuquotarequest and then deploy with `-ModelName gpt-6-luna -ModelVersion 2026-09-22 -ModelFormat OpenAI`, and remove the old deployment.

```powershell
./infra/Deploy-Assistant.ps1 -SubscriptionId <id>                              # what-if
./infra/Deploy-Assistant.ps1 -SubscriptionId <id> -Apply                       # account, roles and budget
./infra/Deploy-Assistant.ps1 -SubscriptionId <id> -Apply -DeployModel          # also the model; notes it for the local app
./infra/Deploy-Assistant.ps1 -SubscriptionId <id> -Apply -DeployModel -ConfigureApp   # also the app settings; restarts the app
```

On Test the chat also needs the database migrations and the build that has the chat: run `Deploy-TestData.ps1 -Apply`, release the ZIP with `Deploy-Test.ps1`, then run the last command above.

With `-DeployModel` the script writes `%LOCALAPPDATA%\Alfred\Local\foundry.json` (address and deployment name), which the local app reads. The local app calls the model with the Azure CLI sign-in in `%LOCALAPPDATA%\Alfred\AzureCLI`.

Before deployment, validate the templates and review an Azure what-if preview. Use federated authentication for GitHub Actions and store secret values outside Git.
