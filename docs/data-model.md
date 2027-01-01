# Alfred data model proposal

Alfred holds one owner's dataset per environment. Viewers can read selected sections of that dataset. They have no separate workspaces. This proposal supersedes the earlier multi-owner model. The schema is deployed to the test environment as the first EF Core migration. Accounts, balances and transactions are imported. Sign-in mapping and grants have tables but no application behavior yet. Categories and category rules drive the [Analyse tab](#analysis-of-spending). Receipts support [import, background reading, grouping and bank matching](../src/Alfred.Draft/Receipts/README.md#imported-receipts); line classification is not built.

Use SQL Server LocalDB for development and a paid Azure SQL Database Basic database in each hosted environment. Each environment has its own database. Use singular table names in one `dbo` schema. The schema simplifies migrations and foreign keys. Enforce access through the API on every request.

The diagrams show selected fields. Arrows run from parent to child. Labels count children per parent. PK marks the primary key and a question mark marks an optional field. Each entity repeated across views represents the same table.

## Module ownership

| Logical owner | Records it changes |
| --- | --- |
| Identity and access | AppUser, ExternalIdentity, SectionGrant |
| Integrations | SourceConnection, SettingsMenu |
| Car | ChargePoint, ChargePointImport, Restaurant, RestaurantImport (public data, replaced by background jobs; see [charge points](charge-points.md) and [restaurants](restaurants.md)) |
| Finance | AccountGroup, Account, Posting, Category, CategoryRule |
| Receipts | ReceiptSetting, Receipt, ReceiptImage, ReceiptSubmission, ImageExtraction, ReceiptExtraction, ExtractionInput, ReceiptLine, LineClassification |

Only the owning module changes its tables. For example, receipts checks a posting through finance before linking it. The daily overview requests permitted summaries. Calendar, training and trips will own their records when introduced.

## Identity and access

[Open the access diagram](er-access.html)

![One owner and manually approved viewers with per-section grants](er-access.png)

- Provision the owner and any viewers manually in Microsoft Entra External ID. Disable self-registration. Map each validated issuer and subject pair uniquely and case-sensitively to an active AppUser. Never automatically create a user at sign-in or match by email alone.
- Allow exactly one owner role, provisioned explicitly. Only that owner can change data, authorize connections, manage section access or view settings. The owner needs no self-grant. Enforce at most one owner in the database and verify the owner exists during setup.
- A viewer starts with no access. Each SectionGrant is keyed by ViewerId and SectionCode. Check active status and an unrevoked grant on every read, including summaries, searches, exports, direct file requests and images. Revocation applies on the next request. Require both finance and receipt access to expose a link or its existence. Never permit viewer writes or onward sharing.
- The one dataset needs no per-row OwnerId. SourceConnection records the provider and external source identifier separately from sign-in. Credentials stay in Key Vault. ReceiptSetting is a singleton with SettingId fixed to 1, one Drive connection and one selected folder ID. Changing the selection leaves prior imports intact.

## Accounts and future imports

[Open the finance diagram](er-finance.html)

![Groups, accounts, transaction categories and optional receipt links](er-finance.png)

- Each Account belongs to one AccountGroup and optionally one bank connection. The owner creates, renames, orders and deletes groups, assigns accounts to them and can give each account a name of their own. Group 1 is the default: it cannot be deleted, and deleting another group moves its accounts there. No endpoint deletes an account. Name is the bank's and every consent may rewrite it; CustomName is the owner's and nothing else writes it. Show CustomName when set, everywhere. Number is the whole account number, shown in full and never logged: registration and account number from a Danish IBAN, otherwise the bank's own number or the IBAN. A consent stores it, and a synchronization fetches it once for an account without one. A new consent finds an account by the provider's identification hash, or by another hash the provider lists for it, so names, group and order survive. A save sends the whole arrangement, the groups and accounts in order with their names, and is one transaction. Reject it without changing anything when a field is invalid or unknown, or an ID is unknown, duplicated or missing. Order groups by Position and AccountGroupId and accounts by Position and AccountId within each group. Store balance, currency and observation time together because imported history can be incomplete.
- Posting represents a transaction on exactly one account. Retain the original description, payment method and booking date. Store signed amounts as decimal(19,4) in the account's char(3) currency. Use date for booking and purchase days. Filter by absolute amount and inclusive dates. Index by AccountId, BookingDate and PostingId for stable paging.
- A Category has zero or one parent and any number of children. Reject self-links and cycles. A posting can reference one category or remain uncategorized. Roll up descendants once per posting. Retire obsolete categories without losing historical references. Apply ordered CategoryRule records on import, for example NETTO to Dagligvarer. Record the chosen rule and version or the manual source of the assignment. Manual choices survive retries and rule changes until the owner clears the override. Use explicit priority and leave unresolved ties or unknown descriptions for review. See [category tests](use-cases/transactions.md#application-acceptance-tests).
- Use filtered unique indexes on (ConnectionId, ExternalAccountId) and (AccountId, ExternalPostingId) when provider identifiers exist. Replaying a batch must preserve internal IDs. Hold ambiguous duplicates for review. Equal amounts and dates alone are insufficient evidence.
- A physical receipt can reference zero or one posting through nullable Receipt.PostingId, and a posting holds at most one receipt. A filtered unique index on non-null PostingId enforces it. Never create an extra posting for a receipt.
- Block every candidate query until [visual grouping](#receipt-workflow) is certain. Bind each suggestion and confirmation to the current grouping revision, extraction version and posting revision. Reject stale confirmation attempts. Suggest links from verified amounts, currency, direction, merchant and date proximity. Link automatically only under the [matching rules](#owner-decisions-2026-12-23); otherwise the owner chooses. Unverified or missing totals stay out of automatic matches and statistics. A missing amount is never zero.

## Owner decisions 2026-12-23

- Confident photo groups are accepted automatically. Uncertain ones wait for the owner, who can combine, split, reorder and correct them.
- One bank transaction has exactly one physical receipt and one receipt has one transaction. A receipt may be several photos. A refund receipt matches a deposit by the same rules.
- Photos of any size are accepted and shrunk for reading rather than left out, including HEIC. PDF receipts are read and linked like photos. The free tier reads two pages of a PDF, and the app says so.
- Alfred may send all receipt photos and PDFs, existing and new, to Azure Document Intelligence without asking per file: free tier F0, at most 450 pages a month by default, paced, with raw results kept as long as the receipt. The server setting that turns this on stays off by default.

Matching rules chosen in implementation, and how edits, dissolving and replaced files behave, are described in [how receipts are read and matched](receipts.md).

- Added 2026-12-25: lines that do not add up are read again from the stored words, and accepted only when they add up. Cash rounding of at most 0.25 kr. is allowed. Popups offer only unmatched items. A receipt in another currency is matched to a posting in kroner by the owner only. See [how receipts are read and matched](receipts.md).
- Dissolving a receipt permanently discards its values, lines, comments, match and the readings of its photos. As built, the photos are read again but wait for the owner to combine them; see [deleting and dissolving](receipts.md#deleting-and-dissolving).

## Analysis of spending

The Analyse tab beside the account list shows spending per group, category and expense, as in the [design mockup](../design/index.html). The code is in [`src/Alfred.Draft/Analysis`](../src/Alfred.Draft/Analysis).

- **Categories.** The mockup's eight groups by purpose, each with its categories, are seeded by the `Analysis` migration. Two further categories, transfers and savings, and income, mark postings that are not spending.
- **Rules.** `CategoryRule.Source` is `Builtin` (public chain and company names and everyday words, in the repository), `Private` (patterns added to one database outside the app, for the owner's own shops and people; never committed) or `Owner` (made on the Analyse tab, matching one merchant). Owner rules win over private rules when their priority is higher, and private over built-in. Rules of equal priority that disagree leave the posting uncategorised. The merchant is the posting text without card words and shop numbers.
- **When rules run.** After a bank synchronization, when the analysis is opened, after a rule change and when the local copy starts. A posting with a choice of the owner's is never changed by rules. Making a rule for a merchant is the one owner action that replaces earlier single choices for that merchant. Removing a rule switches it off.
- **What counts.** Booked kroner postings. Refunds are netted in their category. Left out: transfer and income categories, money in without a category, and equal opposite amounts on two own accounts at most 2 days apart where neither has a spending category. Mortgage is counted in its own category, and fast food is in Café & restaurant.
- **Receipt lines.** A matched receipt in kroner whose lines add up to the posting is shown line by line. A line has the posting's category until the owner gives it one (`LineClassification`, source `Owner`), which is found again by text and amount when the receipt gets new lines. There is no automatic line classification.
- **Account names.** A group names the account it is paid from only when exactly one account has the mockup's name for it: Mad & husholdning, Budget, Opsparing (bil), Anskaffelser, Periodiske udg., Opsparing (ferie) or Diverse.
- **Periods.** Calendar days, Monday to Sunday weeks, months and years of the Europe/Copenhagen date, each compared with the previous one. A running period is compared with the same part of the previous one, and chosen dates with the same number of days before.

## Trips and known places

`Trip` has its start and end in UTC and the distance. `TripEnd` is one row for departure and one for arrival: the actual address and position, and the recorded name, address and position, which are those of the known place the actual position was inside when the trip was made (nearest centre wins, the edge counts), else the actual ones. `KnownPlace` has a display name, address, centre and diameter. Recorded values are copies, so changing a place rewrites no trip; "Anvend på tidligere ture" does that on request. While a position is unknown, the end keeps the places of the trip's creation and is retried. `GeocodeCache` holds lookup answers. All of it is location history of the owner: keep it out of logs, exports and source control.

## Training

`Exercise` is the catalogue: the built-in exercises with fixed ids, seeded by the migration, and the owner's own. `Side` says what one weight counts for when the exercise is unilateral. A deleted exercise is kept and hidden, so earlier sessions still show it. `WorkoutTemplate` and `TemplateExercise` hold the order and the target of sets, repetitions and weight. `Workout` is one session, and `WorkoutExercise` keeps its target as it was, the weight used, the repetitions of each set and the tick. A new weight used also becomes the template's target, unless the next target was set from that session. A local copy keeps training typed locally.

## Budget

The Budget and Budget status tabs under Økonomi; code in [`src/Alfred.Draft/Budget`](../src/Alfred.Draft/Budget). `BudgetYear` owns its `BudgetSection`, `BudgetCost` (a part has a parent cost), `BudgetAmount` (one per cost and month, negative is a cost) and `BudgetMonth` (typed transfer and typed balance), so a change in one year touches no other. A budget month is a calendar month. `BudgetLink` puts one transaction of the budget account on one line of one month, or on the month's transfer. `BudgetSetting` holds the chosen budget account; without it the account named Budget is used. The page saves a whole year at a time with the revision it read, so an older page cannot overwrite a newer one. A local copy keeps a budget typed locally. `BudgetLock` marks a month of a year as locked: the page refuses changes to it, and a year with a locked month cannot be removed. `BudgetSuppressed` hides a transaction from Budget status until it is restored or linked. Excel import and export follow [these rules](budget-excel.md).

## Receipt workflow

[Open the receipt diagram](er-receipts.html)

![One receipt combines ordered images into versioned readings and original item lines](er-receipts.png)

1. **Capture.** A ReceiptImage may initially be unassigned. Once grouped, one Receipt represents a physical purchase document with one or more ordered photos. Keep provisional groups separate from confirmed reporting. Determine membership and order solely from visible evidence on the photos, never from bank entries or upload metadata. Use store, printed identifiers, date, total and overlapping line sequences. Accept a single complete file automatically: store, date and total present, field confidence at least 0.9, line amounts equal to the total to the cent and no identical receipt already accepted. Photos are combined only by the owner. ReceiptImage keeps the capture time and the Drive creation time. For missing, conflicting or ambiguous evidence, require the owner to split, combine, reorder or confirm photos visually. Record grouping state, revision, evidence and whether confirmation was automatic or manual. Recheck completeness even for one image. Save a unique position within each receipt. Track the connection, folder, stable file ID, file revision, capture time and content hash. Deduplicate repeated imports of a file revision by connection, file ID and revision. A rename does not create another receipt. Preserve earlier evidence when an image changes.
2. **Read each image.** Append an ImageExtraction version with immutable raw JSON, source revision, engine version, time and confidence where available. Keep raw payloads out of logs. A failed reading must not replace a successful one.
3. **Merge.** Append a ReceiptExtraction version per receipt with merged JSON, merge algorithm version, review state, merchant, purchase date, currency and total. ExtractionInput links each version to the exact ImageExtraction rows in source order. Its key is (ExtractionId, ImageExtractionId). Enforce a unique position per extraction and require all inputs to belong to the same receipt.
4. **Resolve overlap.** Compare adjacent image boundaries using ordered line sequences, positions and amounts. Record the source image and line references for each merged line. Collapse verified overlap only. Two identical purchases on one image remain two lines. Flag ambiguous overlap or inconsistent totals for review.
5. **Preserve evidence.** Each ReceiptLine retains its original text, order, quantity and amount when known, unique by extraction and line number. Keep old versions immutable. On source replacement, membership or order edits, mark all affected groups for revalidation, including the former receipt when a photo moves. Invalidate dependent merges, affected classifications, proposals and automatic bank links in the same transaction; a replaced file also drops the owner's link, unless the owner has edited the receipt: then it keeps its state and link and takes the new file revision. Retain prior approvals as history. Revalidate corrected extraction fields and changed postings before reuse. An unrelated category change does not change the visual evidence. Point the receipt to its current reviewed extraction from the same receipt. Pending receipts may lack any extraction. Report only one reviewed version per receipt.
6. **Classify optionally.** LineClassification can cache a versioned AI suggestion or record an owner override for a line. Store source, category reference, timestamp and applicable model, prompt version, confidence and input fingerprint. Reuse an inference only when the input and versions match. The latest active owner override wins. Never overwrite original wording or require a product catalogue. Reconcile overrides against new extraction versions before reuse.

## Historical archive

Keep original images and immutable raw and merged readings linked to the receipt, even after folder changes or later reprocessing, until the owner dissolves the receipt. Retain normalized lines, source references, category decisions and confirmed link history so an earlier report can be explained. Record effective times and the actor for changed links and overrides. Separate historical versions from the current reporting view to avoid double counting.

Keep original images in the selected private Drive source. Retain metadata, hashes, extraction JSON and structured history in SQL. A Drive reference alone cannot recover a deleted image. Flag unavailable evidence and request owner review. If independent image preservation is required, agree on a private copy policy and cost first. Follow the [optional cold export procedure](azure.md#optional-cold-exports) for structured history. Apply the same section checks to archive retrieval. Test restoring an older receipt and verifying its hash and exact extraction inputs. Archive retention, deletion and storage costs require a decision before copying personal files. Backups serve disaster recovery separately.

## Checks before implementation

1. Deny an unknown identity and a manually provisioned viewer without grants. Grant finance only. Verify postings are visible but receipt links, files, settings and writes are denied. Revoke access and repeat in the same session.
2. Reject a category cycle. Verify a parent total counts each descendant posting once.
3. Replay an import, rename a file and merge two overlapping images containing genuine repeated items. Verify one receipt, correct line counts and traceable evidence.
4. Reprocess an archived receipt and confirm that prior JSON, original lines and owner decisions remain recoverable. Verify a later automated suggestion cannot overwrite an override.
5. Try to assign two postings to one receipt concurrently. Reject a stale change and preserve the confirmed association.

## Decisions for review

- Should disabling the sole owner suspend viewer reads and background imports?
- Which stable identifiers survive reconnects and pending-to-booked changes? How should consent expiry and renewal reminders relate to the [SQL job schedule](architecture.md#scheduled-work-and-recovery)?
- How should split payments, gift cards and purchases paid partly in cash work, given one receipt per transaction?
- Do the confidence threshold, the completeness checks and the 4 day tolerance hold on real receipts? They are validated on synthetic cases only.
- How long should original files, provider payloads, old classifications and category hierarchies be kept? Which archive storage and deletion policies apply?