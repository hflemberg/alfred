# UC-07 · Kvitteringer

## Locate a receipt

In [settings](settings.md) choose Mit drev › Kvitteringer. Open the list, search for Føtex and select the filename to inspect [details](receipt-details.md).

## Existing mockup acceptance criteria

- [ ] The unfiltered folder has five images. Case-insensitive filename or extracted shop searches combine with inclusive date and total ranges.
- [ ] A date filter excludes pending rows. An amount filter also excludes unverified totals. Reset restores the folder's rows.

## Exceptions

Unknown fields display a dash. Invalid ranges show an error. A valid unmatched search reports no matches.

## Proposed receipt list and photo review

The proposed design puts the owner’s receipts and unresolved photos on one page. It replaces the separate **Saml billeder** action.

1. Keep the Danish search, date and amount filters at the top, with **Nulstil filtre**.
2. Show **Kvitteringer** directly below the filters. Each row represents one complete physical receipt. Include an explicit **Antal billeder** column. Completeness means that all photos belong together and cover the whole receipt. Extraction and payment verification can still be pending.
3. Below the table, show **Uidentificerede billeder** as thumbnails with individually labelled checkboxes. Select one complete photo or several photos of the same receipt and choose **Opret kvittering**.
4. Inspect the selected photos in reading order. Change their order where necessary, compare overlaps and confirm that the selection shows exactly one complete receipt. Cancel or go back if the evidence is incomplete.
5. On confirmation, remove only the selected thumbnails and add exactly one row to **Kvitteringer**. The [receipt detail](receipt-details.md#proposed-photo-review) shows all originals in confirmed order.

### Proposed mockup acceptance criteria

- [ ] With no selection, **Opret kvittering** is disabled. Selecting a single photo enables review. Confirming a complete single photo adds one row with **Antal billeder** equal to 1.
- [ ] Start with three unidentified photos. Select the two overlapping parts of one receipt, reorder them using the keyboard and confirm. With filters cleared, the table gains one row with a count of 2. The unrelated thumbnail remains unchecked below. Repeated confirmation cannot create another row.
- [ ] Cancelling review leaves both collections unchanged. A missing section of the receipt keeps the photos unresolved. Never initiate bank matching from selection or review.
- [ ] Search by either original filename to find the same receipt. Reset the filters to recover the full table. Show a clear empty state when all photos have been identified.

## Scope and future integration

The demo uses fixed rows. Drive discovery and automatic extraction require a future integration.

Group multiple overlapping photos of one receipt into one result. Preserve their order and original filenames so searching any filename locates the receipt. Allow the owner to correct grouping. Count each purchase once and allow at most one linked payment. Viewers need grants for both receipts and finance to see a payment link.

## Application acceptance tests

- [ ] Use two synthetic photos with the same three printed lines at their boundary. Shuffle filenames and upload order. When the visible evidence establishes a complete group, Alfred orders the photos and creates one receipt automatically. Search by either filename finds that receipt.
- [ ] Test two separate purchases at the same store on the same day for the same total. Treat these shared facts alone as insufficient. Ignore file metadata, upload proximity and bank transactions. Keep the photos unresolved when the visible content cannot distinguish them.
- [ ] As owner, inspect enlarged photos side by side, combine or split groups, change order and confirm completeness. Permit a complete single photo. Leave incomplete evidence pending. Cancelling leaves the prior state unchanged.
- [ ] For an unresolved group, verify zero bank-candidate queries, background matching jobs or proposals, even if an obvious posting exists. After a confident automatic result or owner resolution, apply the separate [payment checks](receipt-details.md#application-acceptance-tests).
- [ ] A receipt viewer cannot edit grouping or trigger extraction. A user without receipt access cannot fetch an image by direct URL.
