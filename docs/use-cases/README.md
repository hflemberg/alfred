# Alfred use cases

The owner is the primary actor. The owner provisions viewers directly in Microsoft Entra External ID. Alfred offers no self-signup. A viewer starts with no access and can read only explicitly granted sections. Only the owner may change data, settings or grants. Verify denial of direct links, files and summaries outside the grant, including immediately after revocation.

Open the [Danish mockup](../../design/index.html) with synthetic data. Follow the steps and use the checkboxes as review criteria. Application acceptance tests specify required behavior beyond the mockup. Follow the [UI testing requirements](../ui-testing.md) when implementing them. Documenting requirements does not select an issue for development.

| Use case | Owner goal | Current scope |
| --- | --- | --- |
| [UC-01 · I dag](overview.md) | Review the day | Sample dashboard |
| [UC-02 · Kalender](calendar.md) | Check the next appointment | Expandable placeholder card |
| [UC-03 · Økonomi · Konti](accounts.md) | Organize accounts | Interactive demo |
| [UC-04 · Økonomi · Seneste posteringer](transactions.md) | Find a payment | Interactive demo |
| [UC-05 · Træning](training.md) | Review lifting progress | Expandable placeholder card |
| [UC-06 · Bil](car.md) | Find a charge point | Map of charge points; log of trips and known places |
| [UC-07 · Kvitteringer](receipts.md) | Locate a receipt | Interactive demo |
| [UC-08 · Kvitteringer · Varelinjer](receipt-details.md) | Check extracted items | Interactive demo |
| [UC-09 · Indstillinger](settings.md) | Choose a receipt folder | Interactive demo |

No live accounts or external services are required. Account order and receipt folder selection can persist in browser storage. Use a fresh browser profile for repeatable defaults.
