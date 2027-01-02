public class SourceConnection
{
    public long ConnectionId {get;set;}
    public string Provider {get;set;} = "";
    public string? ExternalId {get;set;}
    public string Name {get;set;} = "";
    public string? ProtectedSession {get;set;}
    public DateTime? LastSuccessUtc {get;set;}
    public DateTime? LastAttemptUtc {get;set;}
    public string Status {get;set;} = "Pending";
    public DateTime? LeaseUntilUtc {get;set;}
    public Guid? LeaseId {get;set;}
    public DateTime? NextDueUtc {get;set;}
    public DateTime? ConsentUntilUtc {get;set;}
    // When the owner last gave access. Unknown for connections made before it was stored.
    public DateTime? ConsentedUtc {get;set;}
}

public class AccountGroup
{
    // Accounts without another group, also after their group is deleted. It cannot be deleted itself.
    public const long DefaultId = 1;
    public const string DefaultName = "Konti";
    public long AccountGroupId {get;set;}
    public string Name {get;set;} = "";
    public int Position {get;set;}
}

public class Account
{
    public long AccountId {get;set;}
    public long AccountGroupId {get;set;} = 1;
    public long? ConnectionId {get;set;}
    public string? ExternalAccountId {get;set;}
    // The bank's name. Every consent may rewrite it; the owner's own name is kept apart and shown instead.
    public string Name {get;set;} = "";
    public string? CustomName {get;set;}
    public string DisplayName => CustomName ?? Name;
    // The account number as the bank gives it, in full. Shown to the owner and never logged.
    public string? Number {get;set;}
    public string Currency {get;set;} = "DKK";
    public decimal? Balance {get;set;}
    public DateTime? BalanceUtc {get;set;}
    public string? BalanceType {get;set;}
    public DateTime? SyncedUtc {get;set;}
    // The bank returned less than was asked for, or rows could not be read. A new consent reads everything again.
    public bool HistoryShort {get;set;}
    public int SkippedRows {get;set;}
    public int Position {get;set;}
    public byte[] Version {get;set;} = [];
}

public class Posting
{
    public long PostingId {get;set;}
    public long AccountId {get;set;}
    public string? ExternalPostingId {get;set;}
    public DateOnly BookingDate {get;set;}
    public decimal Amount {get;set;}
    public string Description {get;set;} = "";
    public string? PaymentMethod {get;set;}
    public string Status {get;set;} = "Booked";
    public long? CategoryId {get;set;}
    public long? CategoryRuleId {get;set;}
    public int? RuleRevision {get;set;}
    public bool ManualCategory {get;set;}
    // The owner removed or moved this posting's match, from this receipt. It is never matched automatically again.
    public long? BlockedReceiptId {get;set;}
    // The owner's words about a posting without a receipt. Attaching one moves them to the receipt's comment.
    public string? Comment {get;set;}
    // The one other posting this belongs with, set on both, such as an expense and the money paid back for it.
    public long? LinkedPostingId {get;set;}
    public byte[] Version {get;set;} = [];
}

public class ReceiptImage
{
    public long ReceiptImageId {get;set;}
    public long ConnectionId {get;set;}
    public string FolderId {get;set;} = "";
    public string FileId {get;set;} = "";
    public string Revision {get;set;} = "";
    public string FileName {get;set;} = "";
    public string? ContentHash {get;set;}
    public string? MimeType {get;set;}
    // The owner deleted it. The row only remembers the file, so that it is never imported again.
    public DateTime? DeletedUtc {get;set;}
    // When the camera took the picture, if the file says, and when it reached Drive.
    public DateTime? CapturedUtc {get;set;}
    public DateTime? UploadedUtc {get;set;}
    public bool IsCurrent {get;set;} = true;
    public long? ReceiptId {get;set;}
    public int? Position {get;set;}
    public string Status {get;set;} = "Pending";
    // Pages in a PDF. The free tier reads the first two.
    public int? PageCount {get;set;}
}
public class Receipt
{
    public long ReceiptId {get;set;}
    public long? PostingId {get;set;}
    public string GroupingState {get;set;} = "Pending";
    public int GroupingRevision {get;set;} = 1;
    public string? Evidence {get;set;}
    public long? CurrentExtractionId {get;set;}
    // Auto, Manual or Rejected: the owner removed a link and it must not come back by itself.
    public string? MatchState {get;set;}
    public string? Comment {get;set;}
    public byte[] Version {get;set;} = [];
}
public class ImageExtraction
{
    public long ImageExtractionId {get;set;}
    public long ReceiptImageId {get;set;}
    public string EngineVersion {get;set;} = "";
    public string RawJson {get;set;} = "";
    public DateTime CreatedUtc {get;set;} = DateTime.UtcNow;
    public decimal? Confidence {get;set;}
}
// One row per file actually sent for reading. It enforces the free tier's monthly page limit across restarts.
public class ReceiptSubmission
{
    public long ReceiptSubmissionId {get;set;}
    public long ReceiptImageId {get;set;}
    public DateTime SubmittedUtc {get;set;}
    public int Pages {get;set;} = 1;
    // "Read", or "Rejected" when the file itself cannot be read. Empty while unknown, and when the reading was lost.
    public string? Result {get;set;}
}
public class ReceiptExtraction
{
    public long ExtractionId {get;set;}
    public long ReceiptId {get;set;}
    public int GroupingRevision {get;set;}
    public string MergeVersion {get;set;} = "";
    public string ReviewState {get;set;} = "Pending";
    public string MergedJson {get;set;} = "";
    public string? Merchant {get;set;}
    public DateOnly? PurchaseDate {get;set;}
    public decimal? Total {get;set;}
    public string? Currency {get;set;}
    public DateTime CreatedUtc {get;set;} = DateTime.UtcNow;
}
public class ExtractionInput
{
    public long ExtractionId {get;set;}
    public long ImageExtractionId {get;set;}
    public int Position {get;set;}
}
public class ReceiptLine
{
    public long ReceiptLineId {get;set;}
    public long ExtractionId {get;set;}
    public int Position {get;set;}
    public string OriginalText {get;set;} = "";
    public decimal? Quantity {get;set;}
    public decimal? UnitPrice {get;set;}
    public decimal? Amount {get;set;}
    public string? SourceReferences {get;set;}
    public string? Comment {get;set;}
}
public class AppUser
{
    public long UserId {get;set;}
    public string Role {get;set;} = "Viewer";
    public bool IsActive {get;set;} = true;
}
public class ExternalIdentity
{
    public long IdentityId {get;set;}
    public long UserId {get;set;}
    public string Issuer {get;set;} = "";
    public string Subject {get;set;} = "";
}
public class SectionGrant
{
    public long ViewerId {get;set;}
    public string SectionCode {get;set;} = "";
    public DateTime? RevokedAtUtc {get;set;}
}
public class Category
{
    public long CategoryId {get;set;}
    public long? ParentCategoryId {get;set;}
    public string Name {get;set;} = "";
    public bool IsRetired {get;set;}
}
public class CategoryRule
{
    // Builtin rules come with the app, Private rules are added to one database outside the app, Owner rules are
    // made on the Analyse tab. Builtin and Private patterns are regular expressions, an Owner pattern is a merchant.
    public const string Builtin = "Builtin", Private = "Private", Owner = "Owner";
    public long CategoryRuleId {get;set;}
    // None: the owner wants this merchant left uncategorised.
    public long? CategoryId {get;set;}
    public string Source {get;set;} = Owner;
    public string Pattern {get;set;} = "";
    public int Priority {get;set;}
    public int Revision {get;set;} = 1;
    public bool IsActive {get;set;} = true;
}
public class ReceiptSetting
{
    public int SettingId {get;set;} = 1;
    public long ConnectionId {get;set;}
    public string FolderId {get;set;} = "";
}
public class LineClassification
{
    public long ClassificationId {get;set;}
    public long ReceiptLineId {get;set;}
    public long? CategoryId {get;set;}
    public string Source {get;set;} = "";
    public DateTime CreatedUtc {get;set;} = DateTime.UtcNow;
    public string? Model {get;set;}
    public string? PromptVersion {get;set;}
    public decimal? Confidence {get;set;}
    public string? InputFingerprint {get;set;}
    public bool IsActive {get;set;} = true;
}

// The owner's arrangement of the menu under Indstillinger. One row.
public class SettingsMenu
{
    public int Id {get;set;}
    public string Order {get;set;} = "";
}
