# UC-08 · Kvitteringer · Varelinjer

## Check extracted items

From the default receipt folder open IMG_0416.jpg. Compare its illustration with the four item lines and return via Alle kvitteringer.

## Mockup acceptance criteria

- [ ] The Føtex example totals 86,45 kr. Returning preserves the list filters and restores focus to the filename.
- [ ] IMG_0421.jpg shows Afventer without extracted lines. IMG_0412.png shows Tjek beløb with a warning to verify the sum.

## Exceptions

The pending illustration and date are synthetic. A production view must distinguish source metadata from verified purchase dates.

## Scope and future integration

Images and lines share hand-authored examples. No OCR, correction, approval or spending statistics run here. Keep unverified totals out of future statistics.

## Proposed extraction workflow

1. After opt-in, submit each new file revision once for the [receipt extraction trial](../architecture.md#receipt-extraction-trial). Show **Afventer** until results arrive. Leave unknown fields blank.
2. Show the original beside proposed merchant, date, total and item lines. Flag uncertain values and differences between the total and the sum of lines including discounts and deposits. Let the owner correct each field and explicitly approve the result. Keep unapproved lines and totals out of statistics.
3. If Danish extraction is unavailable or inaccurate, the image is incomplete, or processing is disabled, allow manual entry and review. Never infer purchase date from upload time.
4. When a file changes, preserve approved corrections until the owner reviews the new revision. Prevent duplicate spending across retries, versions and linked bank transactions.
5. Compare all ordered photos and keep raw extraction JSON per revision separate from corrections. If two photos show the same three lines at the boundary, count those lines once. Keep two genuinely separate purchases of the same item. Ask the owner to resolve uncertainty.
6. On demand, find a product across approved original lines using [cached mappings and AI suggestions](../architecture.md#product-matching-recommendation). Verify that a correction overrides an earlier suggestion on repeat searches. Recalculate totals deterministically from the matching lines without requiring a product catalogue.
