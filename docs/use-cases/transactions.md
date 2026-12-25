# UC-04 · Økonomi · Seneste posteringer

## Find a payment

Open Budget. Search for Ørsted, select Udbetalinger and set both date bounds to 18-12-2026 and both amount bounds to 530. Expand the result.

## Mockup acceptance criteria

- [ ] The −530 kr. payment matches both inclusive ranges. Details identify Betalingsservice and the booking date. Switching to Indbetalinger gives no matches.
- [ ] Nulstil filtre restores the selected account's entries. Alle konti returns to accounts. Opening another account clears the filters.

## Exceptions

An inverted range, invalid date or signed amount displays a validation message and hides results. A valid search with no matches shows an empty state.

## Scope and future integration

Only synthetic entries are searchable by description or category. Import, duplicate handling and bank reconciliation remain future work.

## Application acceptance tests

- [ ] Import a synthetic NETTO payment. The matching rule assigns Dagligvarer. Preserve the bank description and amount. Reimporting creates no duplicate.
- [ ] Change the category manually, then edit the rule and replay the import. The manual choice wins. Clearing it restores the applicable automatic rule.
- [ ] With competing rules apply the highest priority. Leave unresolved ties and unknown descriptions for review. A category rollup counts each posting once.
- [ ] A finance viewer can read the category but cannot edit a rule, alter a category or trigger recategorization. A finance grant alone never discloses a receipt link.
