# Alfred backlog

The owner selects work explicitly. See [delivery](../delivery.md), [epics 01-06](01-06.md) and [epics 07-12](07-12.md).

## Development infrastructure & CI/CD [#3](https://github.com/hflemberg/alfred/issues/3)

- [#15 01.01 Make local builds and tests reproducible](https://github.com/hflemberg/alfred/issues/15)
- [#16 01.02 Gate pull requests on build and regression evidence](https://github.com/hflemberg/alfred/issues/16)
- [#17 01.03 Deploy a tested artifact to test and recover failed releases](https://github.com/hflemberg/alfred/issues/17)
- [#18 01.04 Require manual owner promotion of the tested production artifact](https://github.com/hflemberg/alfred/issues/18)

## Application foundation [#4](https://github.com/hflemberg/alfred/issues/4)

- [#19 02.01 Bootstrap a single React and ASP.NET Core deployment](https://github.com/hflemberg/alfred/issues/19)
- [#20 02.02 Establish SQL persistence and repeatable migrations](https://github.com/hflemberg/alfred/issues/20)

## Authentication and authorisation [#5](https://github.com/hflemberg/alfred/issues/5)

- [#21 03.01 Authenticate the approved owner with Entra External ID](https://github.com/hflemberg/alfred/issues/21)
- [#22 03.02 Enforce read-only viewer permissions per section](https://github.com/hflemberg/alfred/issues/22)

## Azure infrastructure [#6](https://github.com/hflemberg/alfred/issues/6)

- [#23 04.01 Define isolated Azure environments in Bicep](https://github.com/hflemberg/alfred/issues/23)
- [#24 04.02 Configure deployment and runtime identities for test](https://github.com/hflemberg/alfred/issues/24)
- [#25 04.03 Monitor service health and rehearse SQL recovery](https://github.com/hflemberg/alfred/issues/25)

## Navigation and shared UI components [#7](https://github.com/hflemberg/alfred/issues/7)

- [#26 05.01 Build the Danish navigation shell](https://github.com/hflemberg/alfred/issues/26)
- [#27 05.02 Provide reusable Danish filters and accessible result states](https://github.com/hflemberg/alfred/issues/27)
- [#28 05.03 Compose the permission-aware daily overview](https://github.com/hflemberg/alfred/issues/28)

## Banking and transactions [#8](https://github.com/hflemberg/alfred/issues/8)

- [#29 06.01 Browse grouped accounts and save their order](https://github.com/hflemberg/alfred/issues/29)
- [#30 06.02 Search and inspect account postings](https://github.com/hflemberg/alfred/issues/30)
- [#31 06.03 Categorize postings with rules and owner overrides](https://github.com/hflemberg/alfred/issues/31)
- [#32 06.04 Validate read-only bank consent and daily synchronization](https://github.com/hflemberg/alfred/issues/32)

## Enable Banking integration [#9](https://github.com/hflemberg/alfred/issues/9)

- [#33 07.01 Validate Enable Banking with a read-only sandbox trial](https://github.com/hflemberg/alfred/issues/33)
- [#34 07.02 Connect, renew and disconnect a bank account](https://github.com/hflemberg/alfred/issues/34)
- [#35 07.03 Import bank balances and postings idempotently](https://github.com/hflemberg/alfred/issues/35)

## Receipt management [#10](https://github.com/hflemberg/alfred/issues/10)

- [#36 08.01 Browse and filter receipts with an accessible image count](https://github.com/hflemberg/alfred/issues/36)
- [#37 08.02 Select ordered photos and confirm a single receipt](https://github.com/hflemberg/alfred/issues/37)
- [#38 08.03 Inspect and correct receipt membership and order](https://github.com/hflemberg/alfred/issues/38)
- [#39 08.04 Suggest and confirm one payment per verified receipt](https://github.com/hflemberg/alfred/issues/39)

## Google Drive integration [#11](https://github.com/hflemberg/alfred/issues/11)

- [#40 09.01 Authorize Drive and choose one receipt folder](https://github.com/hflemberg/alfred/issues/40)
- [#41 09.02 Discover and serve image revisions from the selected folder](https://github.com/hflemberg/alfred/issues/41)

## Receipt recognition and extraction [#12](https://github.com/hflemberg/alfred/issues/12)

- [#42 10.01 Evaluate Danish receipt extraction and retain versioned results](https://github.com/hflemberg/alfred/issues/42)
- [#43 10.02 Recognize complete receipts and merge overlapping photos](https://github.com/hflemberg/alfred/issues/43)
- [#44 10.03 Review extracted lines and support manual correction](https://github.com/hflemberg/alfred/issues/44)

## AI-assisted categorisation and analytics [#13](https://github.com/hflemberg/alfred/issues/13)

- [#45 11.01 Resolve product queries with optional AI suggestions](https://github.com/hflemberg/alfred/issues/45)
- [#46 11.02 Review suggestions and retain owner overrides](https://github.com/hflemberg/alfred/issues/46)
- [#47 11.03 Compute traceable spending totals from reviewed data](https://github.com/hflemberg/alfred/issues/47)

## Background processing and notifications [#14](https://github.com/hflemberg/alfred/issues/14)

- [#48 12.01 Persist schedules and recover interrupted background work](https://github.com/hflemberg/alfred/issues/48)
- [#49 12.02 Schedule account refresh and receipt discovery](https://github.com/hflemberg/alfred/issues/49)
- [#50 12.03 Remind the owner to renew consent safely](https://github.com/hflemberg/alfred/issues/50)
