# Azure hosting proposal

Start with one small deployment for authenticated internet access. Keep the web build and API together. Use one employer-provided Azure subscription with separate resource groups and access controls. Deploy synthetic test workloads to `rg-alfred-test` and live workloads to `rg-alfred-prod`. The diagram shows one environment. No resources have been provisioned.

```mermaid
flowchart LR
  Owner[Owner browser] -->|HTTPS| App
  Owner -->|Sign in| IdP[Personal identity provider]
  IdP -->|OIDC via browser| App
  subgraph Azure[One Azure environment]
    App[Linux App Service B1 / web and API] -->|TLS and managed identity| SQL[(Azure SQL Database)]
    App -->|Managed identity| Vault[Key Vault]
    App -->|Redacted metrics and errors| Logs[Azure Monitor]
  end
  subgraph Windows[Local development]
    Dev[Local web and API] -->|Windows authentication| Local[(SQL Server Express LocalDB)]
  end
```

Use separate identity registrations and databases per environment. Restrict SQL firewall rules to required application egress addresses, disable broad Azure access and grant the runtime only its required data permissions. Use a separate deployment identity for schema changes. Revisit private networking if the threat model warrants the cost. Keep provider tokens, request bodies and personal records out of telemetry. Verify backups by restoring to an isolated database before launch.

## Credit and ownership

The reported USD 100 monthly credit is unverified. [Microsoft's Visual Studio credit terms](https://azure.microsoft.com/en-us/pricing/member-offers/credit-for-visual-studio-subscribers/) list USD 100 for MSDN Platforms, USD 50 for Professional and Test Professional Standard, and USD 150 for Enterprise Standard. The individual benefit covers development and testing only, has no financially backed SLA and permits suspension of continuously running instances after 120 hours. Treat routine personal use as production even with a single user.

The owner accepts the risk of losing access and data if the employer withdraws the subscription. [Removing a Visual Studio assignment](https://learn.microsoft.com/en-us/visualstudio/subscriptions/subscription-removed) ends new credits. Confirm employer permission for this private project, personal data and billing before using the subscription. Review who can administer the resources and what retention policies apply.

The subscription type cannot be inferred from its credit amount. Individual Visual Studio credits and [Azure Dev/Test offers](https://azure.microsoft.com/en-us/pricing/offers/dev-test/) exclude production use. Separate resource groups do not change these terms. The shared subscription design assumes production rights for live use. Budget for both groups together.

## Monthly planning envelope

Aim for USD 50 per month before any credit. These are spending allocations for one small environment, not quoted rates.

| Component | USD per month |
| --- | ---: |
| [Linux App Service](https://azure.microsoft.com/en-us/pricing/details/app-service/linux/) B1, one instance | 20 |
| [Azure SQL Database](https://azure.microsoft.com/en-us/pricing/details/azure-sql-database/single/) Basic, one database | 10 |
| Secrets, monitoring, storage and outbound traffic | 10 |
| Contingency | 10 |
| Total | 50 |

Before provisioning, price 730 hours in the chosen region with the [Azure calculator](https://azure.microsoft.com/en-us/pricing/calculator/). Confirm database size, retention, taxes, currency and any identity costs. Reprice before adding OCR, background processing, private endpoints or a second persistent environment. Set budget alerts at USD 25, 40 and 50 and review actual charges after the first week. Alerts do not cap charges. Tear down disposable test resources via Bicep deployment tooling when finished.
