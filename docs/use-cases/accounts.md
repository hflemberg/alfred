# UC-03 · Økonomi · Konti

## Organize accounts

Open Økonomi and select Gruppér below the accounts. In place of the list, add, rename or delete groups, rename accounts, choose each account's group and change the order of groups and accounts. Gem saves it all; Annuller discards it all. Then open Budget.

## Mockup acceptance criteria

- [ ] All eleven accounts appear once across Nemkonto, Hverdagsforbrug, Opsparing and Lån. Grouping does not change balances. Groups without accounts show only while grouping.
- [ ] Reload with browser storage available to verify the account order. Opening Budget shows its own [transactions](transactions.md).

## Exceptions

A group with one account has no account handle. An account changes group through its Gruppe list. The default group Konti can be renamed and moved, not deleted. A group needs a name that no other group has. If saving fails, the page reports that the change applies only to the current view.

## Scope and future integration

The demo stores only the account order locally; its groups and names last until the page is reloaded. A bank connection, verified balances and cross-device preferences require separate work.

## Application acceptance tests

- [ ] As owner, select Gruppér, create a group, move an account into it, give both a name and select Gem. Verify the list, the account page and receipt links show the names. An account's own name shows the bank's name beneath it while grouping.
- [ ] Change something and select Annuller. Verify nothing changed.
- [ ] Delete the group and empty the account name. Verify the account is back in the default group under the bank's name, with the same balance and postings.
- [ ] Renew the bank consent. Verify names, groups and order are unchanged.
- [ ] As owner, reorder accounts within a group by keyboard and drag, and the groups, the default one too, by arrow buttons, keyboard and drag. Select Gem. Reload on a second device. Verify identical ordering and stable balances.
- [ ] Submit an unknown, duplicate or missing ID, or an invalid name. Reject the entire request without changing anything. A viewer with finance access sees the saved names and order and cannot change them.
