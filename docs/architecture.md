# Architecture proposal

All technology and hosting choices below are open for review. Bicep is the initial choice for Azure infrastructure because the project targets one cloud.

## Logical design

Use a responsive React and TypeScript client and an ASP.NET Core JSON API. Keep calendar, finance, trips and training in separate modules within one deployable application. A future iPhone client can call the same API. Publish an OpenAPI contract with the implementation.

Each module owns its writes. The daily view queries module summaries using the owner's local day boundaries. Provider adapters translate external records into module commands. Preserve provider identifiers per connection so repeat imports can update records safely.

## Proposed Azure layout

Serve the web build and API together on Azure App Service. Authenticate the owner through OpenID Connect and check ownership on every request. Use a managed identity for access to Azure Key Vault. Store records in Azure Database for PostgreSQL Flexible Server. Add scheduled import jobs when the first integration requires them.

Before provisioning, agree on the identity provider, region, monthly cost limit, network access, backup retention and recovery targets. Keep development and production data separate.

## Relational model sketch

Use PostgreSQL with EF Core migrations. Give each record a primary key and enforce relationships with foreign keys. Scope records to an owner directly or through their parent.

| Module | Relationships and constraints |
| --- | --- |
| Identity | An owner has many provider connections. Each connection belongs to one owner. |
| Calendar | A calendar has many events. Keep timed instants with the source time zone and use dates for all-day events. |
| Finance | An account has many transactions. Keep signed decimal amounts and currency codes. |
| Trips | A vehicle has many trips. Device observations may be unassigned until grouped into a trip. |
| Training | A workout has ordered sets. Each set references an exercise and records reps, optional load and unit. Derive the last load from completed sets. |

Review recurring events, transfers, device reassignment and deletion rules before implementing the relevant modules. Evaluate PostGIS if route queries need spatial indexing.
