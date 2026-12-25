# Alfred

Alfred is the working name for a personal assistant that brings your calendar, finances, vehicle trips and training together in one web app. A future iPhone client should use the same API.

## Project map

- [Run the interactive draft](docs/preview.md) locally or in the authenticated Azure test environment.

- [Product brief](docs/product.md) covers the original scope and open questions.
- [Use cases](docs/use-cases/README.md) distinguish the demo from required behavior. See [account ordering](docs/use-cases/accounts.md#application-acceptance-tests), [category rules](docs/use-cases/transactions.md#application-acceptance-tests), [photo grouping](docs/use-cases/receipts.md#application-acceptance-tests) and [bank matching](docs/use-cases/receipt-details.md#application-acceptance-tests).
- [Design](design/) holds mockups and synthetic examples.
- [Architecture](docs/architecture.md) proposes the implementation roadmap, LocalDB setup, data model and Azure deployment.
- [How receipts are read and matched](docs/receipts.md): import, reading, grouping, held reasons and bank matching.
- [Data model](docs/data-model.md) shows one owner, read-only viewers, section grants, accounts and receipts.
- [Azure hosting](docs/azure.md) covers separate test and production environments, each with a paid Azure SQL Basic database.
- [Banking integration](docs/banking-integration.md) explores importing bank records.
- [Charge point locations](docs/charge-points.md) records how the Bil map's data is found, fetched and shown.
- [Infrastructure](infra/) holds Azure Bicep work.
- [Source](src/) contains the .NET draft host.
- [Delivery](docs/delivery.md) describes GitHub setup and how selected work reaches production.
- [Agent instructions](AGENTS.md) define the orchestrator and worker roles.

The demo uses synthetic data. For separate owner-only connections see the [integration preview](docs/preview.md#owner-connections).
