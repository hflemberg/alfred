# UC-07 · Kvitteringer

## Locate a receipt

In [settings](settings.md) choose Mit drev › Kvitteringer. Open the list, search for Føtex and select the filename to inspect [details](receipt-details.md).

## Mockup acceptance criteria

- [ ] The unfiltered folder has five images. Case-insensitive filename or extracted shop searches combine with inclusive date and total ranges.
- [ ] A date filter excludes pending rows. An amount filter also excludes unverified totals. Reset restores the folder's rows.

## Exceptions

Unknown fields display a dash. Invalid ranges show an error. A valid unmatched search reports no matches.

## Scope and future integration

The demo uses fixed rows. Drive discovery and automatic extraction require a future integration.

Group multiple overlapping photos of one receipt into one result. Preserve their order and original filenames so searching any filename locates the receipt. Allow the owner to correct grouping. Count each purchase once and allow at most one linked payment. Viewers need grants for both receipts and finance to see a payment link.
