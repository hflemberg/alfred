# UC-03 · Økonomi · Konti

## Organize accounts

Open Økonomi, select Ændr rækkefølge and move an account within Hverdagsforbrug by dragging or using the handle's arrow keys. Finish editing and open Budget.

## Mockup acceptance criteria

- [ ] All eleven accounts appear once across Nemkonto, Hverdagsforbrug, Opsparing and Lån. A move stays within its group and does not change balances.
- [ ] Reload with browser storage available to verify the order. Opening Budget shows its own [transactions](transactions.md).

## Exceptions

Single-account groups have no move handle. If saving fails, the page reports that the change applies only to the current view.

## Scope and future integration

The demo stores order locally. A bank connection, verified balances and cross-device preferences require separate work.

## Application acceptance tests

- [ ] Seed groups, group order and membership directly in the database. Verify the app offers no group maintenance or membership changes, including via the API.
- [ ] As owner, reorder accounts by keyboard and drag within one group. Reload on a second device. Verify identical ordering, stable balances and unchanged group membership.
- [ ] Submit a cross-group move, duplicate ID or stale order. Reject the entire request without changing any position. A viewer with finance access sees the saved order and cannot reorder.
