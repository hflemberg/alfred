# Receipt grouping test plan

Reference revision dc9a404. The owner needs to combine overlapping images manually. The existing list and image details remain available. No provider, real identity, persistence, bank matching or deployment is included.

- Vitest and Testing Library exercise the standalone DOM. Require explicit selection, ordering, confirmation and a blocked state before review. No initial filename grouping.
- Playwright runs at 1024 and 360 pixels with Danish locale and Copenhagen time. Check existing list navigation, keyboard ordering, cancel, folder isolation, a single confirmed result searchable by either name and no payment action. Images are inline synthetic fixtures, with no network loading. Production authorization remains separate.
- Compare the original list and proposed change separately. Review the grouping screen at both widths. Never overwrite accepted references without review.

Run npm ci, npx playwright install chromium --only-shell and npm test in this directory on Windows. The reference captures use the locked Chromium build and Windows system fonts.

## Two-table revision

At 9ecb143 all five checks passed. Preserve list-original and group snapshots for review. New inbox and review snapshots capture the deliberate replacement of the separate selection screen. Compare before approval. Vitest checks zero, single and multiple checkbox states. Playwright checks one row per confirmed receipt, ordered photos, cancellation, filter reset, folder isolation and bank-match blocking. Thumbnails are inline fixtures. No network loading or authentication is simulated.

## Tap ordering and zoom

All seven checks passed on f0a432c. Retain the inbox and review images. Vitest checks ordering toggles and the incomplete-order gate. Playwright checks keyboard and pointer ordering, stable cards, renumbering, zoom isolation, Escape, close, focus return and single-photo confirmation. New visual references cover the modal and partially numbered grid. Preserve the unchanged inbox reference.
## Final confirmation

All nine checks passed on 407a226. Preserve the earlier zoom and partial-order snapshots. The proposed viewer has only a close control. The grid retains tap ordering without a zoom button. Test incomplete order, explicit confirmation, cancellation and Escape preserving selections, return focus and duplicate submission. Review new viewer, grid and confirmation captures at both widths.
## Unidentified photo grid

All nine checks passed on 2d5fdf6. Replace only the lower table with a list of uncropped images. Verify independent preview buttons and labeled checkboxes, selected cards, full-width mobile stacking and desktop alignment. Review grid and viewer references against the preserved inbox and full-image captures. Existing order and confirmation references must remain unchanged.
## Receipt tabs

All eleven checks passed on 11efbef. Retain the prior combined page, viewer, ordering and confirmation references. Verify default and keyboard-selected tabs, filter and checkbox state, empty folders, results after creation, and the absence of the Drive panel and duplicate ordering list. Review separate table, inbox, ordering, viewer and confirmation captures on both viewports.

## Order during selection

The 13 checks passed at 3adee8e. Replace the ordering step with numbered checkbox selections in the inbox. Preserve the previous references for comparison. Check stable image positions, keyboard selection, compact numbering after removal, reselect appending, independent preview, direct confirmation and preserved order on cancellation or Escape. Verify the resulting receipt uses the chosen order and that duplicate submits still create only one record.
## Unidentified image count

All 13 checks passed at a18ed73. Verify the total and its accessible description on both tabs, including after filtering, selecting, cancelling, confirming and changing folders. Preserve older screenshots and compare the new badge references at both widths.

## Processing status

Check all three visible Danish status labels, the Status header and the initial status for new receipts. Retain the table's existing columns and horizontal scrolling on small screens.

## Saved bank connection

Plan written before implementation. Baseline aec100e passed Vitest, 16 design tests, the two bank preview tests and five host tests. The preview without a database stays unchanged, so its bank references must not move.

`npx playwright test --config import.config.js` starts `src/Bank.Tests -- --saved` with a fresh LocalDB database, synthetic provider data and a generated key. Run it at 360 and 1024 pixels.

| Component or state | Observable outcome |
| --- | --- |
| Consent and first import | Choosing a bank and returning from consent lists the account and balance. |
| Persistence | Clearing cookies still shows the account. No provider identifier appears in the page. |
| Account postings | Both provider pages are listed once. No horizontal page scroll. |
| Filters | Inclusive dates, absolute amount bounds and reset change the visible postings. |
| Validation and empty result | An invalid date raises an alert and hides results. A search without hits says so. |
| Refused callback | A wrong state or a cancelled consent returns a retry page, creates no session and stores nothing. A failed exchange logs type, status and error code only. Covered by `src/DataChecks`. |
| Incomplete import | Short history or unreadable rows show a notice with Forny samtykke on the account page, also from a filtered address. The other postings stay. A new consent reads the long period again and clears the notice. |
| History window | A first import that succeeds hours after consent is flagged as short. Every new consent asks for the long period again. A run with no readable row does not count as synchronized. References differing only in letter case stay apart. Covered by `src/DataChecks` with a fake that limits history as the provider documents. |
| Amount input | `12,34` and `12.34` mean the same. A misplaced point raises the alert. Covered by `src/DataChecks`. |
| Consent renewal | An expired session shows an alert with Forny samtykke on the bank page and a notice on Egne data. Saved postings stay visible. Renewing clears both without duplicates. |

`dotnet run --project src/DataChecks` covers migrations, constraints, idempotent replay, reconnect identity, the 24 hour schedule, leases, failures, consent expiry and encryption at rest against LocalDB.

## Receipt import and reading

Plan written before implementation. Baseline d697cc7 passed Vitest, the 16 design tests, the bank preview and import tests, the five host tests, `src/ReceiptChecks` and `src/DataChecks`. The Drive preview without a database stays unchanged, so its receipt reference must not move.

All data, images, Drive answers and analyzer answers are synthetic. No test contacts Google or Azure.

| Component or state | Observable outcome |
| --- | --- |
| Empty list | Says that no images are imported and offers Hent billedliste fra Drev. |
| Import | Lists each image once with status Ikke påbegyndt. A second import adds nothing. No image is downloaded or sent for reading. |
| Reading disabled (default) | The image page explains that reading is off and has no send button. A direct request is refused without any analyzer call. |
| Explicit send | The send button needs a ticked confirmation. One action sends one image. Keyboard only works. |
| Result | Store, date, total and lines are shown as unconfirmed. Status is Behandlet. A missing value shows a dash, never zero. |
| Unconfirmed total in the list | Every total in the list is marked Ikke bekræftet. A row without a total shows only a dash. New list screenshot with one read image at both widths. |
| Total check | Lines that do not add up to the total show a Tjek beløb warning. |
| Failure and recovery | A failed reading shows Mislykkedes, keeps the image and can be sent again. |
| Layout | No horizontal page scroll at 360 and 1024 pixels. No Drive identifier appears in the page. |

`npx vitest run receipt-pages.test.js` checks the rendered pages through accessible roles and labels. `npx playwright test --config pipeline.config.js` starts `src/Receipt.Tests -- --browser` with a fresh LocalDB database. `dotnet run --project src/Receipt.Tests` covers idempotent import, replaced revisions, the off switch, the monthly limit, throttling, unsupported and oversized files, cleanup of the Azure result, logging of a failed cleanup, rejected calls counting toward the limit, upgrade and rollback of the migration with stored receipts and log contents. The browser and LocalDB hosts run the production owner guard, so a form post with `Origin: null` fails the tests.

## Designed layout on the live pages

Plan written before implementation. Baseline 4261bad passed Vitest, the 16 design tests, the bank preview, saved bank and receipt pipeline tests, the five host tests, `src/DataChecks`, `src/ReceiptChecks`, `src/ReceiptTrial` and `src/Receipt.Tests`. The live pages take the design's navigation rail, panels and tables. Routes, forms, the owner guard and data behaviour stay the same, so the earlier behaviour tests still apply. The demo page and its screenshots do not change. All older screenshots of live pages are replaced on purpose and need reviewer acceptance.

| Component or state | Observable outcome |
| --- | --- |
| Rail | Every live page links to Egne data, Konti, Kvitteringer and Demo, marks the current area and works by keyboard without script. |
| Styling | One inline style block from one source. No script, style attribute or outside asset, and the content security policy lets the style apply. |
| Width | No sideways scroll of the page or of a table at 360 and 1024 pixels. |
| Receipt total | On screen without scrolling in the list and on the page of a read image at both widths. |
| Narrow tables | Receipt rows become labelled lines and keep their table roles and accessible names. |
| Screenshots | Synthetic images show a readable receipt. Import and consent times are fixed by the test host instead of masked. |

## Grouping, background reading and bank matching

Plan written before implementation. Baseline 7e3ae60 (feature/live-design with feature/test-data-platform merged) passed `npm test`, the bank, import and pipeline configs, the host tests, `src/Receipt.Tests`, `src/DataChecks`, `src/ReceiptChecks` and `src/ReceiptTrial`. All data, images, PDFs, Drive answers and analyzer answers are synthetic.

| Component or state | Observable outcome |
| --- | --- |
| Single complete photo | Store, date, total and lines that add up are accepted automatically as one receipt. |
| Overlapping photos | Two or more photos with at least two shared lines at the boundary become one receipt in reading order. Shared lines count once. Repeated items on one photo stay separate. |
| Uncertain photos | Missing fields, low confidence, sums that do not add up, conflicting headers, several possible neighbours and possible duplicates stay unidentified with a written reason. |
| Manual handling | Combine selected photos, move a photo earlier or later, take one out, dissolve the receipt and correct store, date and total. Keyboard only works. A form from an older revision is refused. |
| Owner decisions | A receipt the owner split or unmatched is not grouped or matched again automatically. |
| Bank match | Linked only when one posting and one receipt fit each other: same amount and currency, booked 0 to 4 days after the purchase. A negative total matches a deposit. The owner can link and remove. One posting holds one receipt. |
| Any photo size and format | A photo over 4 MB, HEIC, TIFF, BMP, GIF and WebP are converted for reading and display. The original stays on Drive. |
| PDF | Read and linked like a photo. A PDF with more than two pages says only two were read and is not accepted automatically. |
| Background work | With the server setting off nothing is downloaded or sent. With it on, one round imports, reads pending files oldest first, stops at the monthly page limit or a throttle, and gives up on a file after three attempts. |
| Upgrade | The migration keeps stored readings and returns files marked unsupported to pending. |
| Tabs | Kvitteringer lists accepted receipts. Uidentificerede billeder shows the other files with thumbnails. No horizontal page scroll at 360 and 1024 pixels and no script. |

`dotnet run --project src/Receipt.Tests` covers grouping, matching, conversion, the background round and the migration. `receipt-pages.test.js` and `pipeline.config.js` cover the pages. The receipt list, image page and reading result change on purpose, so their earlier screenshots are replaced and need reviewer acceptance.

## Safety before automatic reading

Added before automatic reading is turned on. The checks run in `src/Receipt.Tests` with synthetic data; no page layout changes, so no screenshot changes.

| Component or state | Observable outcome |
| --- | --- |
| Service unusable | Sign-in, network, 401, 403, 404, 429 and 5xx use no quota and no attempts, end the round and delay the next. A manual send says that Azure or Drive could not be reached. |
| Unreadable file | Uses no quota, is given up after three attempts and does not hold up other files. |
| Owner values and links | Survive later readings, reordering, correction, removal and dissolving followed by combining the same files. A rejected match stays rejected. |
| Ambiguity | An automatic link is withdrawn when another posting or receipt fits. |
| Converted pictures | One conversion at a time, at most 1600 pixels, cached, and still checked against the folder. |
| Metadata | JPEG and PNG are sent without location, camera data, comments or trailing bytes, with the same pixels and upright. |


## Failures that must not spend the month's pages

Defined before the change, in `src/Receipt.Tests/ResilienceChecks.cs`, and seen to fail on the previous revision. No layout or screenshot changes.

| Component or state | Observable outcome |
| --- | --- |
| Lost readings | Status failed, poll time-out, refused result request, unexpected result address and a failed database write stop the round after two, wait longer each time also after a restart, give up no file and recover by themselves. A slow reading is waited for. |
| One bad file | A download that breaks off or errors and a 400 with an unknown code skip that file. The others are read. Three skips in a row end the round. A failed reading with a content error code uses up the file's three attempts. |
| Image resources | A lack of memory or disk leaves the file pending, not unsupported. |

## Database required

The preview without a database is gone, and `bank.config.js`, `bank.live.js` and their images with it. Earlier plans above that mention them are history. The current plan is in [UI testing](../../docs/ui-testing.md#mockup-drafts-30-to-34-existing-functions-the-drive-folder-and-a-required-database). Configs to run besides `npm test`: `app`, `import` and `pipeline`.

## Bil page

`npx playwright test --config car.config.js` starts `src/Car.Tests -- --browser` with synthetic charge points. Map tiles are answered by the tests (`tiles.js`), also in `app.live.js`. The plan is in [UI testing](../../docs/ui-testing.md#the-bil-page-in-the-app).

## Analyse tab

`npx playwright test --config analyse.config.js` starts `src/Analysis.Tests -- --browser` with synthetic spending. The plan is in [UI testing](../../docs/ui-testing.md#the-analyse-tab-in-the-app).

`npx playwright test --config training.config.js` starts `src/Training.Tests -- --browser` with synthetic training sessions. The plan is in [UI testing](../../docs/ui-testing.md#træning-in-the-app).
