# UC-07 · Kvitteringer

## Locate a receipt

In [settings](settings.md) choose Mit drev › Kvitteringer. Open the list, search for Føtex and select the filename to inspect [details](receipt-details.md).

## Existing mockup acceptance criteria

- [ ] The default unfiltered table starts with five receipts. Case-insensitive filename or extracted shop searches combine with inclusive date and total ranges.
- [ ] A date filter excludes pending rows. An amount filter also excludes unverified totals. Reset restores the folder's rows.
- [ ] Both tabs show the current folder's total on **Uidentificerede billeder**, including zero. Announce count changes to assistive technology. Filters, selection and cancellation leave the count unchanged. Confirming a receipt removes its photos from the count exactly once.
- [ ] The **Status** column uses visible text and distinct styling for **Ikke påbegyndt**, **Behandles** and **Behandlet**. New receipts start at **Ikke påbegyndt**. Processing status is independent of payment matching and owner approval.

## Exceptions

Unknown fields display a dash. Invalid ranges show an error. A valid unmatched search reports no matches.

## Proposed receipt list and photo review

Open **Kvitteringer** by default. Switching between **Kvitteringer** and **Uidentificerede billeder** preserves receipt filters and photo selections. Only [Indstillinger](settings.md) shows the Drive folder, path and folder controls.

1. On the **Kvitteringer** tab, keep the Danish search, date and amount filters at the top, with **Nulstil filtre**.
2. Show the receipt table directly below the filters with **Filnavn**, **Billeder**, **Status**, **Dato**, **Butiksnavn** and **Totalbeløb**. Each row represents one complete physical receipt. Completeness means that all photos belong together and cover the whole receipt. Extraction and payment verification can still be pending.
3. On **Uidentificerede billeder**, show a responsive grid of large thumbnails. Each item shows the full photo and its filename. Open the photo to inspect it. Use its separately labelled checkbox to select one or several images, then choose **Opret kvittering**.
4. Select photos in reading order directly in the **Uidentificerede billeder** grid. Each selection adds a border and the next numbered badge in the upper-right corner. Keep thumbnails in place. Deselecting a photo removes its badge and closes the gap. Reselecting appends it to the sequence. Opening a full-size image leaves the sequence unchanged.
5. Choose **Opret kvittering** to open a confirmation dialog directly over the grid. Check that the selected images show one complete receipt. The dialog asks **Er du sikker på, at du vil oprette kvitteringen?** Choose **Annuller** or press Escape to return to the unchanged order. Choose **Opret kvittering** to remove only the selected thumbnails, create one receipt and return to the **Kvitteringer** tab. Clear active filters on creation and show **Filtre nulstillet for at vise den nye kvittering.** so the new row is visible. The [receipt detail](receipt-details.md#proposed-photo-review) shows all originals in confirmed order.

### Proposed mockup acceptance criteria

- [ ] Verify the initial tab shows the filters and receipt table only. Enter a search, switch tabs, select two photos and switch back and forth. Confirm the search and both selections persist. Neither tab shows folder information or a folder action.
- [ ] At 1024 px, compare large thumbnails side by side. At 360 px, verify the thumbnail grid wraps to fit without horizontal scrolling or cropping the photos. The receipt table retains its columns, filters and behavior.
- [ ] Use keyboard and pointer input to select two photos independently without opening the viewer. Deselect one and verify the other remains checked. Resizing the grid preserves the selection. Inspection and selection have distinct accessible names for each filename.
- [ ] Open a thumbnail under **Uidentificerede billeder** at full size without changing its checkbox. Close the viewer with its close control or Escape. Restore focus to the thumbnail and preserve the filters, selected photos and scroll position.
- [ ] With no selection, **Opret kvittering** is disabled. The first selected photo immediately receives badge 1 and enables **Opret kvittering**. Deselecting the last photo disables it again. The owner still confirms completeness before the table gains a row with **Antal billeder** equal to 1.
- [ ] Start with three unchecked images A, B and C. Check C, A and B in that order. The badges read 1 on C, 2 on A and 3 on B. The grid remains A, B, C throughout.
- [ ] Uncheck A. Its border and badge disappear, B becomes 2 and C remains 1. All three images remain in the grid and **Opret kvittering** stays enabled. Check A again to assign 3. Confirm and verify the saved order C, B, A.
- [ ] At desktop and mobile widths, verify that only the unidentified photo tab opens a full-size image and the viewer has no magnification controls. Verify **Opret kvittering** opens the dialog without an intermediate page or separate ordering list.
- [ ] For both single and multiple photos, open the final dialog. Verify the exact Danish question and that no receipt is created yet. Test **Annuller** and Escape separately. Each preserves selection, borders and numbers. Reopen the dialog and activate **Opret kvittering** twice rapidly. Exactly one receipt is created.
- [ ] Start with three unidentified photos. Select the two overlapping parts of one receipt, change their order by unchecking and rechecking the first photo using the keyboard and confirm. Verify the active tab returns to **Kvitteringer**. Verify the search clears automatically, a reset notice appears and the table gains one row with a count of 2. Switch to **Uidentificerede billeder** and verify only the unrelated, unchecked thumbnail remains. Repeated confirmation cannot create another row.
- [ ] Cancelling the dialog leaves both collections unchanged. A missing section of the receipt keeps the photos unresolved. Never initiate bank matching from selection or review.
- [ ] Search by either original filename to find the same receipt. Reset the filters to recover the full table. Show a clear empty state when all photos have been identified.

## Scope and future integration

The demo uses fixed rows. Drive discovery and automatic extraction require a future integration.

Group multiple overlapping photos of one receipt into one result. Preserve their order and original filenames so searching any filename locates the receipt. Allow the owner to correct grouping. Count each purchase once and allow at most one linked payment. Viewers need grants for both receipts and finance to see a payment link.

## Application acceptance tests

- [ ] Use two synthetic photos with the same three printed lines at their boundary. Shuffle filenames and upload order. When the visible evidence establishes a complete group, Alfred orders the photos and creates one receipt automatically. Search by either filename finds that receipt.
- [ ] Test two separate purchases at the same store on the same day for the same total. Treat these shared facts alone as insufficient. Ignore file metadata, upload proximity and bank transactions. Keep the photos unresolved when the visible content cannot distinguish them.
- [ ] As owner, inspect the originals on **Uidentificerede billeder**, combine or split groups, change order and confirm completeness. Permit a complete single photo. Leave incomplete evidence pending. Cancelling leaves the prior state unchanged.
- [ ] For an unresolved group, verify zero bank-candidate queries, background matching jobs or proposals, even if an obvious posting exists. After a confident automatic result or owner resolution, apply the separate [payment checks](receipt-details.md#application-acceptance-tests).
- [ ] A receipt viewer cannot edit grouping or trigger extraction. A user without receipt access cannot fetch an image by direct URL.
