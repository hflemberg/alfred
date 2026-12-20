# UC-09 · Indstillinger

## Choose a receipt folder

Use Skift mappe from receipts or open Indstillinger. Choose Mit drev › Bolig › Kvitteringer and select Vis kvitteringer.

## Mockup acceptance criteria

- [ ] Only the IKEA and JYSK examples appear. Changing folders clears the previous filters.
- [ ] Reload with storage enabled to verify the selection persists in this browser. Switching to Rejser › Bilag shows only the DSB example.

## Exceptions

When browser storage is unavailable, the selection still works until reload and the page explains the limitation.

## Scope and future integration

All three folders are simulated. A future Drive connection must handle denied access and removed folders without silently switching to another source.
