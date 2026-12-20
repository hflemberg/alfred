# Alfred

Alfred is the working name for a personal assistant that brings your calendar, finances, vehicle trips and training together in one web app. A future iPhone client should use the same API.

## Project map

- [Product brief](docs/product.md) covers the original scope and open questions.
- [Use cases](docs/use-cases/README.md) describe the proposed workflows and acceptance criteria.
- [Design](design/) holds mockups and synthetic examples.
- [Architecture](docs/architecture.md) proposes the implementation roadmap, LocalDB setup, data model and Azure deployment.
- [Data model](docs/data-model.md) shows one owner, read-only viewers, section grants, accounts and receipts.
- [Azure hosting](docs/azure.md) covers the physical layout and cost plan.
- [Banking integration](docs/banking-integration.md) explores importing bank records.
- [Infrastructure](infra/) holds Azure Bicep work.
- [Source](src/) is reserved for application code.
- [Delivery](docs/delivery.md) describes GitHub setup and how selected work reaches production.
- [Agent instructions](AGENTS.md) define the orchestrator and worker roles.

The project is in design review. No application or cloud resources have been deployed by this draft.
