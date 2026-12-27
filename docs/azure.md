# Azure hosting plan

The owner approved two separate Linux App Service Basic B1 plans, one for test and one for production. This choice isolates compute and keeps the combined estimate at $41.13 per month before optional AI within the $50 target. Keep the web build and API together. Use one employer-provided Azure subscription with separate resource groups and access controls. Deploy synthetic test workloads to `rg-alfred-test` and live workloads to `rg-alfred-prod`. The diagram shows one environment. No resources have been provisioned.

```mermaid
flowchart LR
  Owner[Owner browser] -->|HTTPS| App
  Owner -->|Sign in| IdP[Microsoft Entra External ID]
  IdP -->|OIDC via browser| App
  subgraph Azure[One Azure environment]
    App[Linux B1 / React + ASP.NET Core + jobs] -->|TLS and managed identity| SQL[(Azure SQL Database)]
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

## Combined monthly estimate

West Europe, USD retail before credits and taxes, checked 21 December 2026 via the [Azure Retail Prices API](https://learn.microsoft.com/en-us/rest/api/cost-management/retail-prices/azure-retail-prices). The USD 50 target covers both environments together. Each group has its own Linux B1 plan with one instance, one web app, one Basic database and one Standard vault. API links below return current prices, which may change.

| Resource | Combined usage over 730 hours | USD |
| --- | --- | ---: |
| [Azure App Service Basic Plan - Linux, B1](https://prices.azure.com/api/retail/prices?$filter=armRegionName%20eq%20%27westeurope%27%20and%20meterName%20eq%20%27B1%27) | 2 × 730 hours × $0.018 | 26.28 |
| [SQL Database Single Basic, B DTU](https://prices.azure.com/api/retail/prices?$filter=armRegionName%20eq%20%27westeurope%27%20and%20productName%20eq%20%27SQL%20Database%20Single%20Basic%27) | 2 × (730 / 24) days × $0.161 per 5-DTU database | 9.79 |
| [Key Vault Standard, Operations](https://prices.azure.com/api/retail/prices?$filter=armRegionName%20eq%20%27westeurope%27%20and%20serviceName%20eq%20%27Key%20Vault%27%20and%20skuName%20eq%20%27Standard%27) | 10,000 standard operations per vault × 2 at $0.03 per 10,000 | 0.06 |
| [Microsoft Entra External ID](https://azure.microsoft.com/en-us/pricing/details/microsoft-entra-external-id/) | Two active identities within the first 50,000 free core monthly active users, no SMS or add-ons | 0.00 |
| Web Push | Direct browser push endpoints, up to 100 small notifications per day, no paid broker | 0.00 |
| **Priced subtotal** | | **36.13** |
| [Azure Monitor](https://azure.microsoft.com/en-us/pricing/details/monitor/) and traffic allowance | Budget reserve for up to 1 GB of sampled logs and 1 GB of outbound traffic combined, default retention | 5.00 |
| **Infrastructure total including paid SQL** | **$8.87 below target** | **41.13** |

The $5 reserve is a planning assumption. Confirm actual ingestion, egress and shared billing allowances in the [Azure calculator](https://azure.microsoft.com/en-us/pricing/calculator/) before provisioning. Each [Basic database](https://learn.microsoft.com/en-us/azure/azure-sql/database/resource-limits-dtu-single-databases?view=azuresql) has a 2 GB limit. Monitor storage, CPU and memory before increasing retention or job volume. No paid OCR, banking provider fees, domain registration, private endpoints, long-term backup retention, extra instances or currency conversion are included.

Enable Always On in each plan. Serve React from ASP.NET Core and run scheduled work in a hosted BackgroundService in the same process. Persist due times and acquire expiring SQL leases atomically per job and owner in the environment database. Renew while working, retry safely after restarts and deduplicate side effects. Keep synthetic test jobs isolated from live integrations and push subscriptions. No separate worker compute is budgeted.

Set combined budget alerts at USD 25, 40 and 50 and review actual charges after one week. Alerts do not cap charges. If projected costs exceed USD 50, reduce telemetry first, then recreate the test plan and app only for test windows using Bicep. At 100 test hours this saves $11.34 per month with both databases retained. Delete the idle test plan to end its compute charges. Keep production independent and always on.

## Windows and Linux comparison

The [West Europe B1 price query](https://prices.azure.com/api/retail/prices?$filter=armRegionName%20eq%20%27westeurope%27%20and%20serviceName%20eq%20%27Azure%20App%20Service%27%20and%20skuName%20eq%20%27B1%27) returns the Windows B1 App meter and the Linux B1 meter. Use Consumption prices for both environments. The separate Windows DevTestConsumption rate of $0.044/hour requires eligibility and cannot be used for production. The comparison retains both databases and vaults and the $5 allowance in every scenario.

| Hosting option | Hourly USD per instance | Compute over 730 hours | Combined monthly USD | Against $50 target |
| --- | ---: | ---: | ---: | ---: |
| Two [Linux B1](https://azure.microsoft.com/en-us/pricing/details/app-service/linux/) plans | 0.018 | 26.28 | 41.13 | 8.87 under |
| Two [Windows B1](https://azure.microsoft.com/en-us/pricing/details/app-service/windows/) plans | 0.075 | 109.50 | 124.35 | 74.35 over |
| Windows B1 production and Linux B1 test | 0.075 and 0.018 | 67.89 | 82.74 | 32.74 over |
| One Windows B1 plan hosting two apps | 0.075 | 54.75 | 69.60 | 19.60 over |

Both B1 variants provide one core and 1.75 GB RAM per instance. On a [shared plan](https://learn.microsoft.com/en-us/azure/app-service/overview-hosting-plans), both apps and their scheduled tasks compete for that capacity and scale together. Separate databases and identities still apply. Keep two Linux plans for independent compute within budget. Windows development with LocalDB remains compatible with this choice because hosted environments use Azure SQL.

## Deployment approval

Follow the [delivery process](delivery.md). After merge, deploy the tested build to the test group and run smoke tests. The owner must manually approve and initiate promotion of that same artifact to production. Verify subscription eligibility before enabling the live environment.

## SQL capacity and retention

Retain the two paid Basic databases in the estimate. The West Europe B DTU rate above is $0.161 per database per day, about $4.90 per database for 730 hours. Monitor each 2 GB limit separately, including indexes. Review growth at 70% and plan a capacity increase or a verified export at 85%. These proposed alerts never authorize deletion. Keep structured history online by default and original receipt images in Drive. Avoid retaining duplicate source payloads.

The [Azure SQL free tier](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-tier?view=azuresql) offers up to ten new General Purpose serverless databases per subscription. Each gets 100,000 vCore-seconds, 32 GB data and 32 GB backup storage monthly. It has no SLA and cannot accept an existing database via conversion or restore. Repeated job polling can consume the allowance. For an eligible synthetic trial, pause at exhaustion until the next month and require separate approval for paid overages.

The current [free tier FAQ](https://learn.microsoft.com/en-us/azure/azure-sql/database/free-tier-faq?view=azuresql) does not establish a blanket Visual Studio Enterprise exclusion. Verify the exact offer and free-tier option in the target subscription before counting any savings. Individual Visual Studio Enterprise credits still exclude live workloads under the terms above, even if a free database can be created.

### Optional cold exports

1. Agree on retention by record type and owner. Export a consistent snapshot of closed periods to a private, encrypted Blob container per environment. Use owner-scoped paths, restricted managed identities and immutable export IDs. Include schema version, source range, UTC timestamp, record counts, checksums and totals by currency in a protected manifest. Keep each revision separately. Exclude credentials and preserve links, corrections and source IDs needed to prevent duplicate imports.
2. Read back the stored bytes and verify checksums. Restore into an isolated database, validate relationships and owner isolation, reconcile counts and totals, and test representative queries. Record the restore outcome without private values. Keep database backups independent of these exports.
3. Present the exact proposed deletion scope, affected reports and recovery steps to the owner. Only prune after explicit approval for that batch and a successful restore test. Recheck that rows are unchanged and no live dependencies would break. On failure, missing approval or low space, preserve the data and escalate. Never delete automatically based on age, budget or storage pressure.

[West Europe retail capacity](https://prices.azure.com/api/retail/prices?$filter=armRegionName%20eq%20%27westeurope%27%20and%20productName%20eq%20%27General%20Block%20Blob%20v2%27%20and%20%28meterName%20eq%20%27Cold%20LRS%20Data%20Stored%27%20or%20meterName%20eq%20%27Archive%20LRS%20Data%20Stored%27%29) for 10 GB of locally redundant block blobs costs about $0.045/month in Cold or $0.018/month in Archive. Prefer online Cold for recovery. [Archive requires rehydration](https://learn.microsoft.com/en-us/azure/storage/blobs/access-tiers-overview), potentially up to 15 hours. Early deletion can incur charges before 90 days in Cold or 180 days in Archive. The baseline excludes export capacity, retained versions, operations, retrieval, rehydration, transfer and temporary restore resources.

## Optional AI usage

The combined $41.13 already includes both paid SQL Basic databases. With the text classification example below and free receipt extraction, plan for **$41.38/month**, leaving about **$8.62** before the $50 target. Prices exclude tax and credits. No model deployment or paid usage is approved by this estimate.

### Alfred chat

The chat uses `gpt-oss-120b` as Global Standard at $0.15 per million input and $0.60 per million output tokens (Sweden Central retail, 27 December 2026). A question that reads the database takes two or more model calls, each carrying the instructions and tool descriptions, so assume about 10,000 input and 1,000 output tokens: about $0.002 a question, or $2 for 1,000 questions. A budget on the model account warns at 50 and 100 percent of 75 a month; it stops nothing.

### Text classification

Use [West Europe Azure OpenAI retail meters](https://prices.azure.com/api/retail/prices?$filter=armRegionName%20eq%20%27westeurope%27%20and%20contains%28meterName%2C%20%275.4%20nano%27%29%20and%20contains%28meterName%2C%20%27Dz%27%29) for GPT-5.4 nano (2026-03-17), EU Data Zone Standard, as a pricing benchmark checked 21 December 2026. Data Zone processing can occur elsewhere in the EU. [Microsoft lists this model as generally available](https://learn.microsoft.com/en-us/azure/foundry/openai/concepts/model-retirement-schedule). Verify deployment availability, quota and current pricing before implementation.

Assume 1,000 classification requests across both environments per month including retries, each averaging 500 uncached input tokens for instructions, categories and minimized merchant or item text, and 100 billed output tokens including any reasoning tokens for a structured suggestion. No images, tools or provisioned capacity.

| Meter | Monthly calculation | USD |
| --- | --- | ---: |
| Input | 500,000 tokens × $0.22 per million | 0.1100 |
| Output | 100,000 tokens × $1.375 per million | 0.1375 |
| Total | 1,000 requests | 0.2475 |

At 10,000 similar requests, inference costs $2.475 and the combined estimate reaches $43.61. Doubling input length alone at 1,000 requests raises inference to $0.3575. [Foundry tools and connected services](https://azure.microsoft.com/en-us/pricing/details/ai-foundry/) may add costs. Confirm owner permission, region and quota before submitting data. Enforce request and token limits, [monitor billed usage](https://learn.microsoft.com/en-us/azure/foundry/concepts/manage-costs) and fall back to manual categorization.

### Receipt photographs

Budget one [F0 allowance of 500 pages per month](https://learn.microsoft.com/en-ie/answers/questions/5926810/azure-document-intelligence-free-tier-page-limit) across the project pending confirmation in the target subscription. Use synthetic fixtures offline in test. Never share production credentials. [Document Intelligence limits](https://learn.microsoft.com/en-us/azure/ai-services/document-intelligence/service-limits) include 4 MB per F0 document and only the first two pages analyzed per request.

Count each separately submitted photo as one page. For example, 150 receipts with two photos each plus 30 repeat analyses of single photos use 330 pages and leave 170. Keep the photos ordered under one receipt and review overlapping lines before totaling. Flag incomplete results for manual review. Pause at quota and require owner approval and a new estimate before moving to paid S0. F0 page allowances do not cover classification tokens.
