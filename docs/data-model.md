# Alfred data model proposal

Alfred holds one owner's dataset per environment. Viewers can read selected sections of that dataset. They have no separate workspaces. This proposal supersedes the earlier multi-owner model. No database changes have been deployed.

Use SQL Server LocalDB for development and Azure SQL Database for hosting. Each environment has its own database. Use singular table names in one `dbo` schema. The schema simplifies migrations and foreign keys. Enforce access through the API on every request.

The diagrams show selected fields. Arrows run from parent to child. Labels count children per parent. PK marks the primary key and a question mark marks an optional field. Each entity repeated across views represents the same table.

## Module ownership

| Logical owner | Records it changes |
| --- | --- |
| Identity and access | AppUser, ExternalIdentity, SectionGrant |
| Integrations | SourceConnection |
| Finance | AccountGroup, Account, Posting, Category |
| Receipts | ReceiptSetting, Receipt, ReceiptImage, ImageExtraction, ReceiptExtraction, ExtractionInput, ReceiptLine, LineClassification |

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

- Each Account belongs to one AccountGroup and optionally one bank connection. Order accounts by Position and AccountId within each group. Save reorders atomically. Store balance, currency and observation time together because imported history can be incomplete.
- Posting represents a transaction on exactly one account. Retain the original description, payment method and booking date. Store signed amounts as decimal(19,4) in the account's char(3) currency. Use date for booking and purchase days. Filter by absolute amount and inclusive dates. Index by AccountId, BookingDate and PostingId for stable paging.
- A Category has zero or one parent and any number of children. Reject self-links and cycles. A posting can reference one category or remain uncategorized. Roll up descendants once per posting. Retire obsolete categories without losing historical references.
- Use filtered unique indexes on (ConnectionId, ExternalAccountId) and (AccountId, ExternalPostingId) when provider identifiers exist. Replaying a batch must preserve internal IDs. Hold ambiguous duplicates for review. Equal amounts and dates alone are insufficient evidence.
- A physical receipt can reference zero or one posting through nullable Receipt.PostingId. **Assumption for review:** several receipts may refer to the same posting. If the owner requires the reverse to be unique too, add a filtered unique index on non-null PostingId. Never create an extra posting for a receipt.
- Suggest links from verified amounts, currency, direction, merchant and date proximity. Require owner confirmation before setting PostingId. Unverified or missing totals stay out of automatic suggestions and statistics. A missing amount is never zero.

## Receipt workflow

[Open the receipt diagram](er-receipts.html)

![One receipt combines ordered images into versioned readings and original item lines](er-receipts.png)

1. **Capture.** One Receipt represents one physical purchase document with one or more ReceiptImage rows. Save a unique position within each receipt. Track the connection, folder, stable file ID, file revision, capture time and content hash. Deduplicate repeated imports of a file revision by connection, file ID and revision. A rename does not create another receipt. Preserve earlier evidence when an image changes.
2. **Read each image.** Append an ImageExtraction version with immutable raw JSON, source revision, engine version, time and confidence where available. Keep raw payloads out of logs. A failed reading must not replace a successful one.
3. **Merge.** Append a ReceiptExtraction version per receipt with merged JSON, merge algorithm version, review state, merchant, purchase date, currency and total. ExtractionInput links each version to the exact ImageExtraction rows in source order. Its key is (ExtractionId, ImageExtractionId). Enforce a unique position per extraction and require all inputs to belong to the same receipt.
4. **Resolve overlap.** Compare adjacent image boundaries using ordered line sequences, positions and amounts. Record the source image and line references for each merged line. Collapse verified overlap only. Two identical purchases on one image remain two lines. Flag ambiguous overlap or inconsistent totals for review.
5. **Preserve evidence.** Each ReceiptLine retains its original text, order, quantity and amount when known, unique by extraction and line number. Keep old versions immutable. Point the receipt to its current reviewed extraction from the same receipt. Pending receipts may lack any extraction. Report only one reviewed version per receipt.
6. **Classify optionally.** LineClassification can cache a versioned AI suggestion or record an owner override for a line. Store source, category reference, timestamp and applicable model, prompt version, confidence and input fingerprint. Reuse an inference only when the input and versions match. The latest active owner override wins. Never overwrite original wording or require a product catalogue. Reconcile overrides against new extraction versions before reuse.

## Historical archive

Keep original images and immutable raw and merged readings linked to the receipt, even after folder changes or later reprocessing. Retain normalized lines, source references, category decisions and confirmed link history so an earlier report can be explained. Record effective times and the actor for changed links and overrides. Separate historical versions from the current reporting view to avoid double counting.

Proposed storage uses private, versioned object storage for archived image bytes and SQL for metadata, hashes, extraction JSON and relational history. Archive the bytes before depending on a Drive file that may later disappear. Apply the same section checks to archive retrieval. Test restoring an older receipt and verifying its hash and exact extraction inputs. Archive retention, deletion and storage costs require a decision before copying personal files. Backups serve disaster recovery separately.

## Checks before implementation

1. Deny an unknown identity and a manually provisioned viewer without grants. Grant finance only. Verify postings are visible but receipt links, files, settings and writes are denied. Revoke access and repeat in the same session.
2. Reject a category cycle. Verify a parent total counts each descendant posting once.
3. Replay an import, rename a file and merge two overlapping images containing genuine repeated items. Verify one receipt, correct line counts and traceable evidence.
4. Reprocess an archived receipt and confirm that prior JSON, original lines and owner decisions remain recoverable. Verify a later automated suggestion cannot overwrite an override.
5. Try to assign two postings to one receipt concurrently. Reject a stale change and preserve the confirmed association.

## Decisions for review

- Should disabling the sole owner suspend viewer reads and background imports?
- Which stable identifiers survive reconnects and pending-to-booked changes? Where should sync checkpoints, worker leases, consent expiry and renewal reminders be stored?
- Can several physical receipts share one posting? How should refunds, split payments, date tolerance and link revalidation after corrections work?
- How should images be grouped, reordered or replaced? Which confidence thresholds require review, and how should a changed extraction affect confirmed links?
- How long should original files, provider payloads, old classifications and category hierarchies be kept? Which archive storage and deletion policies apply?