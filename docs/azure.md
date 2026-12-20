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
| **Planning total** | **$8.87 below target** | **41.13** |

The $5 reserve is a planning assumption. Confirm actual ingestion, egress and shared billing allowances in the [Azure calculator](https://azure.microsoft.com/en-us/pricing/calculator/) before provisioning. Each [Basic database](https://learn.microsoft.com/en-us/azure/azure-sql/database/resource-limits-dtu-single-databases?view=azuresql) has a 2 GB limit. Monitor storage, CPU and memory before increasing retention or job volume. No OCR, banking provider fees, domain registration, private endpoints, long-term backup retention, extra instances or currency conversion are included.

Enable Always On in each plan. Serve React from ASP.NET Core and run scheduled work in a hosted BackgroundService in the same process. Persist due times and acquire expiring SQL leases atomically per job and owner in the environment database. Renew while working, retry safely after restarts and deduplicate side effects. Keep synthetic test jobs isolated from live integrations and push subscriptions. No separate worker compute is budgeted.

Set combined budget alerts at USD 25, 40 and 50 and review actual charges after one week. Alerts do not cap charges. If projected costs exceed USD 50, reduce telemetry first, then recreate the test plan and app only for test windows using Bicep. At 100 test hours this saves $11.34 per month with both databases retained. Delete the idle test plan to end its compute charges. Keep production independent and always on.
