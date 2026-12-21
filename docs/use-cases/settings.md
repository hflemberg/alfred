# UC-09 · Indstillinger

## Choose a receipt folder

Open **Indstillinger** to view or change the receipt folder. Choose Mit drev › Bolig › Kvitteringer and select Vis kvitteringer.

## Mockup acceptance criteria

- [ ] Only the IKEA and JYSK examples appear. Changing folders clears the previous filters and prevents carrying selected photos into another folder. Switching [receipt tabs](receipts.md#proposed-receipt-list-and-photo-review) within one folder preserves both filters and selections.
- [ ] Reload with storage enabled to verify the selection persists in this browser. Switching to Rejser › Bilag shows only the DSB example.

## Exceptions

When browser storage is unavailable, the selection still works until reload and the page explains the limitation.

## Scope and future integration

All three folders are simulated. A future Drive connection must handle denied access and removed folders without silently switching to another source.

## Application acceptance tests

- [ ] Only the owner can read settings, choose a Drive folder or start provider authorization. Verify direct requests from a viewer fail even with all section grants.
- [ ] Switching folders preserves imported evidence and confirmed history. A revoked Drive connection pauses processing and requests owner action.
