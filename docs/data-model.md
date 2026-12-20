# Alfred data model proposal

Start with one approved owner and synthetic records. Each future user has a private workspace keyed by their user ID. An invitation or approved sign-in alone never shares records. The owner can later grant a named user read access to selected sections of the owner's workspace.

This logical model supports the [finance and receipt use cases](use-cases/README.md). It proposes SQL Server LocalDB for development and Azure SQL Database for hosting, following the [architecture](architecture.md). No schema has been deployed.

## Module ownership

Use one database per environment and the same `dbo` schema for all Alfred tables in each database. This keeps migrations and cross-module foreign keys straightforward. The schema provides no isolation between modules or workspaces. The API must authorize the acting user for the workspace and every section involved before reading or changing records.

| Logical owner | Records it can change |
| --- | --- |
| Identity and access | AppUser, ExternalIdentity, SectionGrant |
| Integrations | SourceConnection |
| Finance | AccountGroup, Account, Posting |
| Receipts | ReceiptSetting, Receipt, ReceiptLine, ReceiptMatch |

Other modules request changes through the owning module. For example, receipts checks a posting through finance before saving a match and never changes the posting. The daily overview reads authorized summaries from each module. Calendar, training and trips will own their respective records when added.

## Relationships

These two views show the same `dbo` schema. Arrows point from parent to child. Each label counts children per parent. `0..*` means zero or more and `0..1` means at most one. PK marks the primary key. Repeated entities connect the views. Owner references are implicit wherever OwnerId appears.

### [Workspace access and connections](er-access.html)

![User identities, grants, connections, groups and the optional folder setting](er-access.png)

### [Accounts, receipts and matching](er-finance.html)

![Accounts have postings and receipts have lines. Each match joins one posting to one receipt.](er-finance.png)

### Combined model

The diagram shows selected fields. Every private relationship also checks the owner as described below. A connection represents a data source, independent of how someone signs in.

```mermaid
erDiagram
    AppUser ||--o{ ExternalIdentity : authenticates
    AppUser ||--o{ SectionGrant : issues
    AppUser ||--o{ SectionGrant : receives
    AppUser ||--o{ SourceConnection : authorizes
    AppUser ||--o{ AccountGroup : owns
    AccountGroup ||--o{ Account : contains
    SourceConnection o|--o{ Account : supplies
    Account ||--o{ Posting : records
    AppUser ||--o| ReceiptSetting : chooses
    SourceConnection ||--o| ReceiptSetting : configures
    SourceConnection ||--o{ Receipt : supplies
    Receipt ||--o{ ReceiptLine : contains
    Receipt ||--o{ ReceiptMatch : references
    Posting ||--o{ ReceiptMatch : references

    AppUser {
        bigint UserId PK
        bit IsActive
    }
    ExternalIdentity {
        bigint IdentityId PK
        bigint UserId FK
        nvarchar Issuer
        nvarchar Subject
    }
    SectionGrant {
        bigint OwnerId PK,FK
        bigint RecipientId PK,FK
        varchar SectionCode PK
        datetime2 RevokedAtUtc
    }
    SourceConnection {
        bigint ConnectionId PK
        bigint OwnerId FK
        varchar Provider
        nvarchar ExternalSourceId
    }
    AccountGroup {
        bigint GroupId PK
        bigint OwnerId FK
        nvarchar Name
        int Position
    }
    Account {
        bigint AccountId PK
        bigint OwnerId FK
        bigint GroupId FK
        bigint ConnectionId FK
        nvarchar ExternalAccountId
        nvarchar Name
        int Position
        decimal Balance
        char Currency
        datetime2 BalanceAsOfUtc
    }
    Posting {
        bigint PostingId PK
        bigint OwnerId FK
        bigint AccountId FK
        nvarchar ExternalPostingId
        date BookingDate
        decimal Amount
        nvarchar Description
        nvarchar Category
        nvarchar PaymentMethod
    }
    ReceiptSetting {
        bigint OwnerId PK,FK
        bigint ConnectionId FK
        nvarchar FolderId
    }
    Receipt {
        bigint ReceiptId PK
        bigint OwnerId FK
        bigint ConnectionId FK
        nvarchar FolderId
        nvarchar FileId
        nvarchar FileName
        varchar ReviewState
        date PurchaseDate
        nvarchar Merchant
        decimal Total
        char Currency
    }
    ReceiptLine {
        bigint OwnerId FK
        bigint ReceiptId PK,FK
        int LineNumber PK
        nvarchar Description
        decimal Amount
    }
    ReceiptMatch {
        bigint OwnerId FK
        bigint ReceiptId PK,FK
        bigint PostingId PK,FK
        varchar Decision
    }
```

## Identity and access

- Provision the first owner explicitly. Use test identities only in automated tests. Map a validated OpenID Connect issuer and subject to one approved active user. Enforce an exact, case-sensitive unique pair. Never link accounts by email alone.
- Derive the acting user from the session. The owner has access to their own workspace without self-grants. For another workspace, require an active SectionGrant matching the requested OwnerId, acting RecipientId and SectionCode on every read. Both IDs reference AppUser.UserId and must differ. Only the owner may create or revoke grants. A non-null RevokedAtUtc denies access from the next request without changing the records.
- Filter every query by the authorized owner, including dashboard tiles, searches, images, exports and aggregates. Require access to each underlying section. A finance grant alone cannot expose receipt details or even whether a match exists. Viewing matches requires both grants in the same workspace. Only the owner can change matches, write data, manage connections or view settings. Credentials stay server-side. Scope imports to the connection owner.
- Every OwnerId references AppUser.UserId. Give each referenced private parent a unique key on (OwnerId, parent ID). Use both columns in child foreign keys. In particular, both foreign keys on ReceiptMatch must use the same OwnerId. This blocks cross-owner links even when both IDs exist. Reads still require owner filters.

## Accounts and future imports

- Order accounts within their group by Position and AccountId. Save reorders atomically. Keep the latest balance and UTC observation time together because the imported posting history can be incomplete.
- Use decimal(19,4) for monetary values and char(3) currency codes. Posting amounts are signed and expressed in the account currency. Match unsigned filter bounds against the absolute amount. Store booking and purchase days as dates. Index postings by (OwnerId, AccountId, BookingDate, PostingId) for inclusive ranges and stable paging.
- Local accounts may lack a connection. For bank imports, enforce filtered unique indexes on (OwnerId, ConnectionId, ExternalAccountId) and (OwnerId, AccountId, ExternalPostingId) when provider IDs exist. Replaying a batch updates the same records. If identifiers are absent or unstable, hold ambiguous entries for review. Equal amounts and dates alone do not establish duplication.

## Receipt workflow

- Keep one selected Drive folder per user. Save the connection and provider folder ID, and resolve its display path separately. Scope the list to both values. Changing folders leaves prior records intact. If access is revoked, stop synchronization and ask the user to reconnect.
- Deduplicate by (OwnerId, ConnectionId, FileId). A filename may change. The demo uses local browser preferences and illustrated receipts. Persistent settings and Drive access are future work.
- Pending receipts can lack a purchase date, merchant, total and lines. A receipt needing review can show a tentative total in detail. Exclude unknown or unverified totals from amount filters, matching and statistics. Never substitute zero for an unknown amount.
- Suggest matches using a verified total, equal currency, opposite posting sign, nearby booking date and merchant evidence. Store suggested, confirmed or rejected decisions per pair. Require explicit confirmation. Initially enforce at most one confirmed match on each side with two filtered unique indexes. Defer split payments and refunds until their rules are agreed. Count the posting once in spending totals and use receipt lines only for detail.

## Checks before implementation

1. Invite a second user and approve sign-in. Verify neither user can see the other's records. Grant only finance access to the second user. Verify they can read the owner's postings but cannot write, see receipts, inspect settings or share onward. Test the composite foreign keys directly.
2. Revoke finance access. Verify the next request in the same session cannot expose finance data through direct account URLs, dashboard summaries, exports or matching endpoints.
3. Replay an import, rename a receipt file and change folders. Check that records remain unique and only the selected folder appears.
4. Present two plausible postings for one receipt. Verify neither is confirmed automatically and concurrent confirmations cannot both succeed.

## Decisions for review

- **Disabled owner.** Should disabling the owner immediately suspend existing grants and imports? What requires fresh authorization after reactivation?
- **Account identity.** Which provider identifier survives a reconnect? How should the owner verify continuity when both the connection and external account ID change?
- **Pending payments.** Should pending items appear before booking? How should a booked posting replace a pending item when its identifier, amount or date changes?
- **Daily sync.** Where should each import save a checkpoint after a successful batch? How should overlapping workers acquire a lease, recover an expired lease and resume without duplicates?
- **Consent.** Which expiry and revocation signals pause imports? When should Alfred notify the owner to renew consent manually?
- **Receipt revisions.** Which file revisions and field confidence scores should be retained, and which readings require manual review? What happens when the source image is deleted?
- **Match validity.** What booking-date tolerance is acceptable? Which changes to a receipt or posting invalidate a confirmed match and require another review? How should split payments and refunds work?

Resolve each decision before writing the affected migrations.
