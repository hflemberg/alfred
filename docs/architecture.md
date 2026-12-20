# Architecture proposal

The owner has selected one employer-provided Azure subscription with separate test and production resource groups. Bicep is the initial choice for Azure infrastructure because the project targets one cloud.

## Logical design

Build the responsive web client with React and TypeScript. Use Vite for local development and production builds. Serve the built assets and ASP.NET Core JSON API from one application. A future iPhone client can call the same API. Publish an OpenAPI contract with the implementation.

On a PC, open Alfred in a normal desktop browser. Require no installation and show no install or notification prompts. On iPhone, optionally add Alfred to the Home Screen as a progressive web app for [opt-in renewal reminders](banking-integration.md#proposed-phone-reminder-and-renewal-flow). All core features, including manual consent renewal, remain available in the browser without push.

Set [`Cache-Control: no-store`](https://learn.microsoft.com/en-us/aspnet/core/performance/caching/response) on authenticated pages, API responses, downloads and receipt images. Allow the service worker to cache only explicitly listed public static assets. Keep private records out of browser storage and notification payloads. Clear in-memory data on sign-out and verify that browser history and offline navigation cannot reveal the previous session.

Keep finance, receipts, calendar, training and trips as logical modules within that application. One deployment simplifies operations, but the modules release and scale together. See the [logical architecture diagram](logical-architecture.png).

Each module owns its writes. The daily view queries module summaries using the owner's local day boundaries. Provider adapters translate external records into module commands. Preserve provider identifiers per connection so repeat imports can update records safely.

```mermaid
flowchart LR
  Web[React and TypeScript built with Vite] --> API[ASP.NET Core API]
  Phone[Future iPhone app] -.-> API
  API --> Policy[Authenticate and authorize each request]
  Policy --> Daily[Daily overview]
  Policy --> Modules[Finance / Receipts / Calendar / Training / Trips]
  Daily -->|Authorized summaries only| Modules
  Modules --> DB[(Owner records in dbo)]
  Sources[External providers] --> Adapters[Server-side adapters]
  Adapters -->|Owner-bound commands| Modules
```

Launch with a single approved owner accessing the app over HTTPS from the internet. Use OpenID Connect with Microsoft Entra External ID and match the issuer and subject to an approved user. Deny unknown identities even after successful sign-in. Use secure, HTTP-only session cookies and CSRF protection for browser writes. Require authentication for all private pages, data and files. Only sign-in infrastructure and non-sensitive static assets need anonymous access.

Alfred has exactly one owner, who provisions viewers directly in Entra. Disable self-signup. Viewers have no independent data and no access by default. Only the owner can explicitly grant a named user read access to selected sections, one [section grant](data-model.md#identity-and-access) per section. The recipient cannot write, share onward or access credentials or connection settings. Check the active identity and current section grant on every shared read so revocation applies to the next request. Apply the same rules to summaries, searches, exports and receipt images. Test direct object URLs, cross-section joins, revoked grants and aggregate leakage before enabling sharing.

## Proposed Azure layout

Serve the web build and API together on Azure App Service. Check the authenticated role and section permissions on every request. Use a managed identity for access to Azure Key Vault. Store records in Azure SQL Database using the app identity with narrowly scoped database permissions. Add scheduled import jobs when the first integration requires them.

The owner approved two separate Linux App Service Basic B1 plans, one in `rg-alfred-test` and one in `rg-alfred-prod`. This isolates scheduled jobs and web traffic between environments while meeting the [combined cost target](azure.md#windows-and-linux-comparison). Use one paid Azure SQL Database Basic database per environment in West Europe. The free SQL offer is outside the deployment plan. Isolate identities, credentials, data and push subscriptions. Use synthetic providers in test. See the [physical architecture diagram](physical-architecture.html) and [Azure plan](azure.md). Confirm regional availability, subscription permissions, Entra tenant configuration, spending limit, network access, backup retention and recovery targets before provisioning.

### Scheduled work and recovery

Run an ASP.NET Core `BackgroundService` alongside the API for the initial daily bank import. Enable [Always On in Basic](https://learn.microsoft.com/azure/app-service/webjobs-execution) in each environment. [App Service sends a request to the root every five minutes](https://learn.microsoft.com/en-us/azure/app-service/configure-common) to prevent idle unloading. Keep that request inexpensive and free of private data. Deployments, maintenance and crashes can still interrupt work. [Hosted services](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/hosted-services) share the web process and may never receive a graceful shutdown callback.

1. Persist one schedule per connection and job type in SQL. Track the next due time, last success, import cursor, lease token and lease expiry in UTC. Check for overdue work at startup and periodically thereafter. Coalesce missed daily runs into one catch-up from the saved cursor.
2. Claim due work with one conditional SQL update using database time and a fresh token. Only the successful claimant proceeds. Renew the lease during long runs. Keep provider calls outside database transactions. Stop if renewal fails or consent is no longer valid.
3. In a short transaction, verify the unexpired lease and token, apply idempotent writes and advance the cursor. Reject stale workers. Release the lease on completion. After abrupt termination, allow another worker to reclaim expired work. Exercise crash recovery, overlapping instances and repeat imports in tests.
4. Bound retries, respect provider limits and pause for [consent renewal](banking-integration.md#sync-and-consent) when required. Alert on overdue runs without logging financial records. The server runs independently of the owner's devices.

The web process and imports compete for resources. [SQL Basic provides 5 DTUs and up to 2 GB](https://learn.microsoft.com/en-us/azure/azure-sql/database/resource-limits-dtu-single-databases). Monitor storage, query latency and missed schedules. Keep receipt images out of SQL and review GPS retention before enabling continuous tracking. Consider a separate worker if imports degrade interactive requests or need independent availability.

## Relational model sketch

Give each environment a separate database. Use singular table names. All application tables in that database share the `dbo` schema. Version EF Core migrations alongside the API. A shared schema simplifies migrations and foreign keys across modules. Enforce [module ownership](data-model.md#module-ownership) in code and test role and section authorization on every access path.

| Module | Relationships and constraints |
| --- | --- |
| Identity | Only the single owner manages provider connections. |
| Access | A user has a unique issuer and subject pair. A viewer needs a current read grant for each permitted section. Only the owner can change grants. |
| Calendar | A calendar has many events. Keep timed instants with the source time zone and use dates for all-day events. |
| Finance | Maintain groups and membership in the database. The owner can reorder accounts within a group. Apply [category rules](use-cases/transactions.md#application-acceptance-tests) to postings and preserve manual overrides. |
| Receipts | A receipt groups one or more ordered photos, potentially overlapping, and one reconciled set of lines. It links to at most one payment. Reading a match requires access to both sections. |
| Trips | A vehicle has many trips. Device observations may be unassigned until grouped into a trip. |
| Training | A workout has ordered sets. Each set references an exercise and records reps, optional load and unit. Derive the last load from completed sets. |

Review recurring events, transfers, device reassignment and deletion rules before implementing the relevant modules. Evaluate SQL spatial types if route queries need spatial indexing.

## Development database

Assume one developer running the API under their Windows account. Use [SQL Server Express LocalDB](https://learn.microsoft.com/en-us/sql/database-engine/configure-windows/sql-server-express-localdb) with Windows authentication and the automatic instance `(localdb)\MSSQLLocalDB`. It starts on demand and inherits Express limitations. Keep database files outside the checkout. Commit migrations and a deterministic synthetic seed so a clean database can be recreated.

Use [Microsoft.EntityFrameworkCore.SqlServer](https://learn.microsoft.com/en-us/ef/core/providers/sql-server/) for both LocalDB and Azure SQL Database. Run migration and query tests against SQL Server in CI and smoke-test on Azure SQL before release. LocalDB cannot validate Azure identity, networking or service limits.

This proposal supersedes the PostgreSQL draft to keep a single Microsoft SQL provider throughout development and hosting. PostgreSQL remains an option if PostGIS becomes essential. SQLite simplifies setup but changes query and migration behavior. Prefer SQL Server Developer for a shared development service or a supported SQL Server container for isolated CI runs.

## Integration boundaries

Keep provider credentials and API calls on the server. An account import adapter maps source transactions into finance records. Enforce uniqueness per source account and external transaction ID when available. Resolve ambiguous matches before importing. A separate Google Drive adapter reads only the agreed receipt scope and tracks file IDs and revisions. Treat extracted line items as candidates pending review. Linking a receipt to a transaction must never create a second expense. Keep raw images and provider responses out of logs and Git.

### Receipt extraction trial

Evaluate [Azure AI Document Intelligence v4.0](https://learn.microsoft.com/en-us/azure/ai-services/document-intelligence/prebuilt/receipt?view=doc-intel-4.0.0) with `prebuilt-receipt` and API version `2024-11-30`. Microsoft [lists Danish (`da`) for thermal receipts](https://learn.microsoft.com/en-us/azure/ai-services/document-intelligence/language-support/prebuilt?view=doc-intel-4.0.0#receipt). Test synthetic Danish shop receipts before relying on merchant, purchase date, total and item descriptions, quantities, unit prices or line totals. Measure missing fields and reconciliation failures for discounts, deposits and decimal commas. Language coverage alone cannot establish accuracy.

Start with [F0's 500 free pages per month](https://azure.microsoft.com/en-us/pricing/details/document-intelligence/). [F0 limits](https://learn.microsoft.com/en-us/azure/ai-services/document-intelligence/service-limits) include 4 MB per document and analysis of only the first two pages. Check subscription and regional availability. Count retries against the trial budget. Route oversized, incomplete or unsupported inputs to [manual review](use-cases/receipt-details.md#proposed-extraction-workflow). Pause at quota and confirm regional S0 per-page pricing and owner approval before any paid upgrade.

Before enabling cloud processing, obtain owner approval for the selected folder and processing region. The server sends only the selected receipt bytes over HTTPS. Keep original images in Drive and follow the [historical archive policy](data-model.md#historical-archive). Store immutable raw JSON per photo revision and merged JSON per receipt version in SQL alongside structured candidates, confidence where available and review state. Restrict raw JSON to the owner and extraction service. Define retention and deletion before live ingestion. [Microsoft documents regional processing and 24-hour retention of inputs and results after analysis](https://learn.microsoft.com/en-us/azure/foundry/responsible-ai/document-intelligence/data-privacy-security). Request early deletion with Delete Analyze Result after saving the candidates. Retry failed deletion requests without logging document content. Offer manual entry without cloud submission.

### Photo grouping and bank matching

Group [receipt photos](use-cases/receipts.md#application-acceptance-tests) solely from visible evidence. Use the store, date, total, printed identifiers and ordered overlapping lines. Never use bank data, filenames, upload order or folder proximity to resolve grouping. Accept an unambiguous complete group automatically. Otherwise let the owner inspect, split, merge and order photos manually. Keep unassigned images available without inventing receipts.

Require a complete, unambiguous group before even generating candidate bank matches. Check this for a single photo too. Require verified purchase fields and reconciled totals independently. Only then may the server suggest a posting for [owner confirmation](use-cases/receipt-details.md#application-acceptance-tests). Changes to evidence invalidate affected results and stale background jobs must not restore them. Enforce these checks on the server. Viewers cannot invoke processing or see proposed matches.

### Product matching recommendation

The owner selected a hybrid approach for product searches. This is separate from transaction category rules and bank matching. The design decision does not authorize paid inference or disclosure of personal data.

Preserve original receipt lines and their photo references. Align overlapping sequences by position, description and price. Keep repeated purchases on the same receipt distinct and flag ambiguous overlaps for review.

For an owner-requested product query, reuse cached mappings and owner corrections first. Ask AI to propose matches only for unresolved descriptions, using minimal text and no images or raw JSON. Cache suggestions separately from confirmed matches. Owner corrections take precedence and invalidate affected suggestions. Keep uncertain results separate. Compute totals deterministically in SQL or application code over distinct approved lines, with decimal arithmetic and explicit currency and discount handling. No manual catalogue is required. Viewers can only read permitted results.

## Proposed implementation roadmap

The [use cases](use-cases/README.md) guide acceptance criteria. The finance workflow below supersedes the earlier workout-first suggestion for planning. The owner still selects each issue under the [delivery process](delivery.md).

1. **Establish authenticated access.** Build a minimal web page and protected API for the approved owner. Verify anonymous and unapproved access is denied. Use Bicep for an internet-accessible test environment in `rg-alfred-test` with synthetic records. Keep test identities confined to automated tests.
2. **Browse accounts and transactions.** Seed two synthetic accounts with distinct postings and a third empty account. Serve an owner-scoped account list and paged transaction query through the API. Open an account in the web client, filter by inclusive posting dates and return to the list. Store posting dates as dates and order by date and ID for stable paging. Verify both date boundaries, empty results, invalid ranges, failed requests and denial without a finance grant. Keep this slice read-only behind the same access checks locally and online.
3. **Review receipts.** Use synthetic files and itemized previews to validate folder selection, filtering and missing extraction results. Agree on provider permissions, retention and review rules before connecting Drive or adding automated extraction.
4. **Prepare production.** Validate viewer restrictions, migrations and restore procedures in `rg-alfred-prod` before using personal data. See [subscription terms and ownership risks](azure.md#credit-and-ownership).
5. **Add integrations individually.** Confirm the bank source and duplicate handling, then validate each adapter against synthetic fixtures. Schedule calendar, training and GPS work according to the owner's priorities.
