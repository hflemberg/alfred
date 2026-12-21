# UC-08 · Kvitteringer · Varelinjer

## Check extracted items

With the default folder configured, open the **Kvitteringer** tab and select IMG_0416.jpg. Compare its illustration with the four item lines and return via Alle kvitteringer.

## Mockup acceptance criteria

- [ ] The Føtex example totals 86,45 kr. Returning preserves the list filters and restores focus to the filename.
- [ ] IMG_0421.jpg shows Afventer without extracted lines. IMG_0412.png shows Tjek beløb with a warning to verify the sum.

## Proposed photo review

Open a row from the proposed [Kvitteringer table](receipts.md#proposed-receipt-list-and-photo-review). The owner can inspect a single original or step through the full ordered sequence without navigating to a different receipt.

- [ ] Verify the displayed photo count equals **Antal billeder** in the list. For a two-photo receipt, inspect both originals in the confirmed order and compare the overlapping lines against the single merged result.
- [ ] Verify the sequence follows the [numbered badges](receipts.md#proposed-mockup-acceptance-criteria), even when the owner selected photos in a different order from their grid positions. Inspecting a photo before confirmation must not change its saved position.
- [ ] Return to the same filtered **Kvitteringer** tab and restore focus to the receipt row. No assigned photo reappears under **Uidentificerede billeder**.
- [ ] Confirming photo completeness alone never confirms a payment. Block bank suggestions while the group is incomplete or the extracted purchase information remains unverified.

## Exceptions

The pending illustration and date are synthetic. A production view must distinguish source metadata from verified purchase dates.

## Scope and future integration

Images and lines share hand-authored examples. No OCR, correction, approval or spending statistics run here. Keep unverified totals out of future statistics.

## Proposed extraction workflow

1. After opt-in, submit each new file revision once for the [receipt extraction trial](../architecture.md#receipt-extraction-trial). Show **Afventer** until results arrive. Leave unknown fields blank.
2. Show the original beside proposed merchant, date, total and item lines. Flag uncertain values and differences between the total and the sum of lines including discounts and deposits. Let the owner correct each field and explicitly approve the result. Keep unapproved lines and totals out of statistics.
3. If Danish extraction is unavailable or inaccurate, the image is incomplete, or processing is disabled, allow manual entry and review. Never infer purchase date from upload time.
4. When a file changes, retain approved corrections as history and suspend affected approvals and links until revalidation. Prevent duplicate spending across retries, versions and linked bank transactions.
5. Compare all ordered photos and keep raw extraction JSON per revision separate from corrections. If two photos show the same three lines at the boundary, count those lines once. Keep two genuinely separate purchases of the same item. Ask the owner to resolve uncertainty.
6. On demand, find a product across approved original lines using [cached mappings and AI suggestions](../architecture.md#product-matching-recommendation). Verify that a correction overrides an earlier suggestion on repeat searches. Recalculate totals deterministically from the matching lines without requiring a product catalogue.

## Application acceptance tests

- [ ] Merge a boundary overlap once while retaining two genuinely repeated purchases. Preserve ordered source references, raw per-image JSON, versioned merged results and original lines. Never expose raw JSON to viewers.
- [ ] For a certain group with an unverified total, ambiguous overlap or inconsistent currency, generate no bank proposal. For a reconciled receipt with verified fields, suggest eligible postings but persist a link only after owner confirmation. A receipt can have at most one active posting.
- [ ] Move a photo between two receipts, replace an image or change the order. Both affected groups lose stale approvals, suggestions and active links. Reject late job results and stale confirmations. Keep prior versions available for audit. Revalidate corrected amounts or changed postings before relinking.
- [ ] Run a product query twice. Reuse an approved mapping or valid cached suggestion. Submit only unresolved descriptions for permitted AI processing. An owner override takes precedence. With AI disabled, preserve manual lookup and explicitly flag uncertainty. Sum distinct approved lines deterministically.
- [ ] A viewer with just one section grant cannot discover a payment link. With both grants a viewer can read a confirmed link but cannot see candidate matches, approve, correct or trigger AI processing.
