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

## Application acceptance tests

- [ ] Use two synthetic photos with the same three printed lines at their boundary. Shuffle filenames and upload order. When the visible evidence establishes a complete group, Alfred orders the photos and creates one receipt automatically. Search by either filename finds that receipt.
- [ ] Test two separate purchases at the same store on the same day for the same total. Treat these shared facts alone as insufficient. Ignore file metadata, upload proximity and bank transactions. Keep the photos unresolved when the visible content cannot distinguish them.
- [ ] As owner, inspect enlarged photos side by side, combine or split groups, change order and confirm completeness. Permit a complete single photo. Leave incomplete evidence pending. Cancelling leaves the prior state unchanged.
- [ ] For an unresolved group, verify zero bank-candidate queries, background matching jobs or proposals, even if an obvious posting exists. After a confident automatic result or owner resolution, apply the separate [payment checks](receipt-details.md#application-acceptance-tests).
- [ ] A receipt viewer cannot edit grouping or trigger extraction. A user without receipt access cannot fetch an image by direct URL.
