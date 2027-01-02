# How receipts are read and matched

This describes what the code does, checked at commit 88fc777. Code is in [`src/Alfred.Draft/Receipts`](../src/Alfred.Draft/Receipts): import and reading in `ReceiptPipeline.cs`, grouping in `ReceiptGrouping.cs`, matching in `ReceiptMatching.cs` and `ReceiptBook.cs`. Product decisions are in [the data model](data-model.md#owner-decisions-2026-12-23), and setup of Drive and Azure in [the receipts README](../src/Alfred.Draft/Receipts/README.md).

## The flow

1. **Import** notes which files are in the Drive folder.
2. **Reading** sends each file to Azure Document Intelligence once.
3. **Grouping** turns readings into receipts, or holds them with a reason.
4. **Matching** links a receipt to one bank posting.

In Azure a background round runs every 15 minutes: import and reading (only when reading is on), then grouping and matching. Grouping and matching also run after an owner's change and after "send" on a single file. A bank synchronization does not start them; new postings are picked up by the next round. The local copy of real data has no background rounds, so matching there runs only after your own changes.

## Import from Drive

- The folder is the one chosen under Indstillinger, else the configured one. Only images and PDFs **directly** in it are listed, not in subfolders.
- One row is stored per file revision: name, type, revision and content hash. Nothing is downloaded. A rename updates the name.
- A new revision replaces the old one, see [replaced files](#replaced-and-removed-files).
- Pictures are fetched from Drive when shown or read and are never stored or changed. A file is fetched only while it is still in the folder it was imported from.

## Reading

Reading is off unless the server setting `ALFRED_RECEIPT_ANALYSIS=enabled` is set, and it never runs locally. It uses the `prebuilt-receipt` model.

- JPEG and PNG up to 4 MB are sent without being encoded again, with location and camera data removed. Other pictures (HEIC, TIFF, BMP, GIF, WebP, too large or rotated) are converted to JPEG under 4 MB first. A file over 100 MB cannot be fetched.
- PDFs are sent as they are, at most 4 MB. The free tier reads the first two pages.
- At most `ALFRED_RECEIPT_MONTHLY_LIMIT` pages per UTC month (default 450, at most 500). A page counts once Azure accepts the request, also if reading then fails.
- Failures back off and retry. A file the service says it cannot read is sent at most three times automatically. The details are in [the receipts README](../src/Alfred.Draft/Receipts/README.md#imported-receipts).

**Stored:** Azure's whole result for each file (`ImageExtraction.RawJson`): the text, every word and line with its position, and the fields. It is kept as long as the receipt and deleted from Azure afterwards. From it the app takes shop name, purchase date, total, currency, item lines (text, quantity, unit price, amount) and a confidence. A value Azure did not give stays empty. A picture in which Azure sees no receipt, or several, gets no values.

The receipt's values are kept separately as versions (`ReceiptExtraction`, `ReceiptLine`, and `ExtractionInput` linking each version to the readings behind it).

## The second reading pass

Azure's item lines often miss on receipts with two price columns (old price and discount left, price paid right). When the lines of a picture do not add up to its total, the app reads the stored words and positions again (`SecondPass.cs`). Nothing is sent anywhere and no quota is used.

1. Words are turned upright by the slope of the amounts and totals, and grouped into printed rows.
2. The row that states the total is found ("total", "at betale", "i alt", "betalt" and similar). Without one, nothing is read.
3. Above it, only amounts in the **right-hand amount column** count. Amounts further left are information. A trailing or leading minus is a discount. Whole numbers count only when the total is printed without decimals.
4. It starts after column headings when that gives a sum that fits.
5. The result is used only if it adds up to the total, including [cash rounding](#cash-rounding). No amount is ever left out to force the sum.

It only ever replaces lines that did not add up, and only for a receipt of one picture. It applies to new readings and to pictures read earlier:

- A picture held because of its lines becomes a receipt, unless another held reason applies.
- A receipt accepted earlier because the bank confirmed its total gets the new lines and loses "Tjek beløb". Its match stays.
- Receipts you have changed keep your values and lines.

The receipt's version is marked `second-pass-1`.

### Cash rounding

Cash is rounded to 50 øre. The lines may differ from the total by at most 0.25 when the amounts are in kroner, the total is a whole 50 øre and every line has an amount. Such a receipt counts as adding up, and the bank amount may be the printed total or the sum of the lines.

## Approval

Only visible content of the files is used, never bank data. Each file that is read and waiting is judged alone. It goes to "Kvitteringer" by itself only when nothing below applies. Checks are made in this order, and the first that applies is the reason.

| Held as | When |
| --- | --- |
| `Truncated` | A PDF with more than two pages. |
| `Incomplete` | Shop, date or total was not read. |
| `Uncertain` | Confidence below 0.9 for shop, date or total. |
| `Sum` | No lines, a line without an amount, or the lines differ from the total to the last cent, in both reading passes. There is no cash rounding or other tolerance, and a bank posting never approves. |
| `Ambiguous` | It may be one part of a receipt photographed in parts: two lines or more are shared with another picture. |
| `Duplicate` | Same shop, date, total and lines as another receipt. |
| `Owner` | You dissolved a receipt, took the file out or put pictures together. |
| `Replaced` | A file on a receipt that was not yet approved has a new revision. |

Photos are never combined automatically.

Receipts already on "Kvitteringer" stay there with their matches, comments and edits, also when they do not meet these rules and when a file is imported or read again. Some were approved earlier because a bank posting confirmed the total; they keep that match by the same rule.

### Uidentificerede billeder

The newest capture time comes first. A picture without one shows the Drive date labelled "Uploadet" and comes last. Capture time is Drive's `imageMediaMetadata.time`, the camera's own clock, read as Danish time; pictures imported earlier get it at the next import.

A picture opens a page like the receipt page, with what was read filled in. "Tilføj billede" combines photos of one receipt and "Tag ud" takes one back. "Gem og godkend kvittering" saves and approves; it requires a date and a total, and the lines need not add up. Nothing is matched before approval, by the app or by hand. After a save the page returns to where it was opened from.

## Status values

| Value | Meaning |
| --- | --- |
| File status `Pending`, `Processing`, `Read`, `Failed`, `Unsupported` | Not yet read, being read, read, the last attempt failed, cannot be read. `Processing` older than ten minutes counts as failed. |
| Receipt `GroupingState` `Pending`, `Auto`, `Manual`, `Dissolved` | Held, accepted by the app, accepted or changed by you, no longer a receipt. |
| Receipt `MatchState` empty, `Auto`, `Manual`, `Rejected` | No match decision, matched by the app, matched by you, you removed or moved the match. |
| "Tjek beløb" (shown, not stored) | The lines do not add up to the total, and you have neither typed the total nor saved the receipt. |

## Matching

A receipt takes part when it is accepted and its match was not removed. Each receipt has at most one posting and each posting at most one receipt.

### The automatic rule

- **Posting date:** the posting's booking date (`BookingDate`). If the bank gives none, the value date and then the transaction date are stored there. Only booked postings are imported.
- **Window:** from the purchase date to **4 days** after.
- **Amount:** exactly the total, with opposite sign (a purchase is money out). The only exception is [cash rounding](#cash-rounding).
- **Currency:** the account's. A reading without a currency counts as DKK.
- **A receipt's currency** is what the Valuta field holds. The receipt page writes the sum of the lines, the total beside it and whether the booked amount is shown in that currency as it is typed; an empty field is DKK, and a half typed code changes nothing. Lists and popups show the saved currency. A file's own reading page keeps what was read from that file.
- **Ambiguity:** exactly one free posting fits the receipt, and only that receipt claims the posting. Otherwise neither is matched. There is no nearest-date or name tie-break.
- A positive total on a reading that mentions a refund or credit note is left to you. A negative total matches a deposit.
- A receipt whose lines do not add up, and whose total you have not typed, is never matched by this rule, unless an earlier version approved it on the bank's word.
- A **held** file of that kind, fitting by date and amount and not naming another shop, still counts as a claimant: the posting is left unmatched rather than given to the other receipt. This stops new matches only. A match made before stays.
- The shop name is otherwise not compared in this rule.

Automatic matches are judged again every time. A later posting or receipt that makes one ambiguous removes it. Your matches are never changed by this.

### Receipts the bank confirmed earlier

An earlier version approved some receipts because one posting had the read total. The app no longer does this. Those receipts stay, keep "Tjek beløb" until their lines add up or you save them, and stay linked while exactly one posting fits.

**"Gem" approves.** Saving the receipt page ("Gem" or "Gem og godkend kvittering"), also with nothing changed, makes what it shows the receipt's own: "Tjek beløb", "Kontrollér summen", "Mislykkedes" and "Kan ikke aflæses" go, the list shows the saved total, and reading a file again changes neither the values nor the lines. Moving, adding or removing a picture can still rebuild lines you never changed, without bringing the warning back. "Behandles" and "Ikke påbegyndt" say where the reading of a file is and stay. Receipts you have not saved keep their warning.

### Comparing shop names

Used only by the rule above and for held claimants (`ReceiptMatching.NamesShop`). The result is "agrees", "says nothing" or "differs"; only "differs" blocks.

- Both texts are split into words, with Danish letters written both ways (`ø` as `oe` and as `o`).
- Terminal, payment-provider and card words are dropped from the posting text. If nothing is left, it says nothing.
- It agrees when the first distinctive word of the shop name is found: equal (three characters or more, or with a digit), or one the beginning of the other (four or more). General words such as "café" or "butik" are not distinctive.
- It also agrees when the names written together match the same way, or when the first three letters of the shop name start a word and another word of the shop name (four letters or more, such as a branch) follows or stands by itself.
- A name of general words only must be found word for word.

### Matching and unmatching yourself

- From the receipt or the posting, in a table where a row is the choice. Only **free** postings and receipts are offered. A posting that has a receipt shows just that one and "Fjern match". To move a match, remove it first.
- **Suggested** are those booked from the purchase date to **7 days** after, with the same amount (or the sum before cash rounding), sign and currency. No ambiguity rule and no name comparison.
- A receipt in another currency is suggested postings in kroner: same direction, same window, **any amount**. It is never matched like this automatically. The receipt then shows what the bank booked.
- When nothing is suggested, everything free is listed instead: from the receipt all free postings, narrowed by account, "Indbetalinger"/"Udbetalinger" and text (the 200 newest are shown); from the posting all free receipts, narrowed by text and by money back (a total below zero) or purchase. **Any of them can be chosen**, whatever its date, amount or "Tjek beløb".
- A removed match is never made again automatically: the receipt is `Rejected`, and the posting it left is closed to **all** automatic matching (`Posting.BlockedReceiptId`). You can still match either by hand. Dissolving the receipt that left it opens the posting again.

The receipt list can be narrowed to "Kun uden match" and "Kun ikke behandlede" (everything without the green "Behandlet", including "Tjek beløb").
An account's postings are boxed by date and can be narrowed to "Kun uden kvittering" or "Kun med kvittering".

## Your edits, and reading again

- Values, lines and comments you save are kept in their own version. A later reading or added photo never replaces them, also not a field you emptied.
- Reordering, adding or removing photos and saving values drops an automatic match and judges it again. A match you made stays.
- A file you take out of a receipt is held as `Owner` and keeps a `Rejected` mark if the receipt had one.

## Deleting and dissolving

"Opløs kvitteringen", and taking out the only photo, permanently deletes the receipt's values, lines, comment, match, the memory of a removed match, and the readings of its files. Drive is not touched.

The files are read again, which uses quota, but stay held as `Owner`: they are **not** grouped or matched automatically. Combine them yourself to make a receipt.

## Replaced and removed files

- **Replaced on a receipt you edited:** the new revision takes the old one's place, and your values stay.
- **Replaced on a receipt you did not edit:** the receipt loses its match and the new file is read as a new one. Other photos of the old receipt are held as `Replaced`.
- **Removed from the folder:** the next import does not notice. The receipt and match stay, but the picture can no longer be shown.

## Known limitations

- A foreign-currency purchase booked in kroner is matched only by you. A foreign reading **without** a currency counts as DKK and could match a DKK posting of the same number.
- Cash rounding is applied to kroner only. Tips and other differences from the booking do not match.
- A purchase booked more than 4 days later needs a manual match, and after more than 7 days it is not suggested.
- Two equal purchases close together are ambiguous and neither is matched.
- The second reading pass needs a printed row with the total and one right-hand column of amounts. Its rules were tuned on one set of receipts, so expect it to help less on new shops. It does not read joined photos.
- Pictures held for other reasons are not accepted by the second pass, also when its lines add up.
- A photo accepted because the bank confirmed it is not joined with later photos by itself. A second identical photo makes the match ambiguous and removes it.
- The name comparison can block a correct posting whose text uses the company's legal name or a name Azure misread.
