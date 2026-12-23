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

- [ ] As owner, open Navne og grupper, create a group, move an account into it and give both a name. Verify the list, the account page and receipt links show the names, and that each group shows its balance sum.
- [ ] Delete the group and empty the account name. Verify the account is back in the default group under the bank's name, with the same balance and postings.
- [ ] Renew the bank consent. Verify names, groups and order are unchanged.
- [ ] As owner, reorder accounts within a group and the groups themselves by keyboard and drag. Reload on a second device. Verify identical ordering and stable balances.
- [ ] Submit an unknown or duplicate ID, or an invalid name. Reject the entire request without changing anything. A viewer with finance access sees the saved names and order and cannot change them.
