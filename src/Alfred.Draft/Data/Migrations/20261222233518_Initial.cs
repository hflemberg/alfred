using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Alfred.Draft.Data.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AccountGroup",
                columns: table => new
                {
                    AccountGroupId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountGroup", x => x.AccountGroupId);
                });

            migrationBuilder.CreateTable(
                name: "AppUser",
                columns: table => new
                {
                    UserId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Role = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppUser", x => x.UserId);
                    table.CheckConstraint("CK_AppUser_Role", "[Role] IN (N'Owner', N'Viewer')");
                });

            migrationBuilder.CreateTable(
                name: "Category",
                columns: table => new
                {
                    CategoryId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ParentCategoryId = table.Column<long>(type: "bigint", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    IsRetired = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Category", x => x.CategoryId);
                    table.CheckConstraint("CK_Category_Parent", "[ParentCategoryId] IS NULL OR [ParentCategoryId] <> [CategoryId]");
                    table.ForeignKey(
                        name: "FK_Category_Category_ParentCategoryId",
                        column: x => x.ParentCategoryId,
                        principalTable: "Category",
                        principalColumn: "CategoryId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DataProtectionKey",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FriendlyName = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Xml = table.Column<string>(type: "nvarchar(max)", maxLength: 400, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DataProtectionKey", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SourceConnection",
                columns: table => new
                {
                    ConnectionId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Provider = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ExternalId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Name = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    ProtectedSession = table.Column<string>(type: "nvarchar(max)", maxLength: 400, nullable: true),
                    LastSuccessUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastAttemptUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    LeaseUntilUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LeaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    NextDueUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ConsentUntilUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SourceConnection", x => x.ConnectionId);
                });

            migrationBuilder.CreateTable(
                name: "ExternalIdentity",
                columns: table => new
                {
                    IdentityId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Issuer = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Subject = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalIdentity", x => x.IdentityId);
                    table.ForeignKey(
                        name: "FK_ExternalIdentity_AppUser_UserId",
                        column: x => x.UserId,
                        principalTable: "AppUser",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SectionGrant",
                columns: table => new
                {
                    ViewerId = table.Column<long>(type: "bigint", nullable: false),
                    SectionCode = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    RevokedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SectionGrant", x => new { x.ViewerId, x.SectionCode });
                    table.ForeignKey(
                        name: "FK_SectionGrant_AppUser_ViewerId",
                        column: x => x.ViewerId,
                        principalTable: "AppUser",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CategoryRule",
                columns: table => new
                {
                    CategoryRuleId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CategoryId = table.Column<long>(type: "bigint", nullable: false),
                    Pattern = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Priority = table.Column<int>(type: "int", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CategoryRule", x => x.CategoryRuleId);
                    table.ForeignKey(
                        name: "FK_CategoryRule_Category_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "Category",
                        principalColumn: "CategoryId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Account",
                columns: table => new
                {
                    AccountId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccountGroupId = table.Column<long>(type: "bigint", nullable: false),
                    ConnectionId = table.Column<long>(type: "bigint", nullable: true),
                    ExternalAccountId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Name = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Currency = table.Column<string>(type: "char(3)", maxLength: 400, nullable: false),
                    Balance = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                    BalanceUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    BalanceType = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    SyncedUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Position = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Account", x => x.AccountId);
                    table.ForeignKey(
                        name: "FK_Account_AccountGroup_AccountGroupId",
                        column: x => x.AccountGroupId,
                        principalTable: "AccountGroup",
                        principalColumn: "AccountGroupId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Account_SourceConnection_ConnectionId",
                        column: x => x.ConnectionId,
                        principalTable: "SourceConnection",
                        principalColumn: "ConnectionId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReceiptSetting",
                columns: table => new
                {
                    SettingId = table.Column<int>(type: "int", nullable: false),
                    ConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    FolderId = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptSetting", x => x.SettingId);
                    table.CheckConstraint("CK_ReceiptSetting_Singleton", "[SettingId] = 1");
                    table.ForeignKey(
                        name: "FK_ReceiptSetting_SourceConnection_ConnectionId",
                        column: x => x.ConnectionId,
                        principalTable: "SourceConnection",
                        principalColumn: "ConnectionId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Posting",
                columns: table => new
                {
                    PostingId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AccountId = table.Column<long>(type: "bigint", nullable: false),
                    ExternalPostingId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    BookingDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    PaymentMethod = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CategoryId = table.Column<long>(type: "bigint", nullable: true),
                    CategoryRuleId = table.Column<long>(type: "bigint", nullable: true),
                    RuleRevision = table.Column<int>(type: "int", nullable: true),
                    ManualCategory = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Posting", x => x.PostingId);
                    table.ForeignKey(
                        name: "FK_Posting_Account_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Account",
                        principalColumn: "AccountId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Posting_CategoryRule_CategoryRuleId",
                        column: x => x.CategoryRuleId,
                        principalTable: "CategoryRule",
                        principalColumn: "CategoryRuleId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Posting_Category_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "Category",
                        principalColumn: "CategoryId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExtractionInput",
                columns: table => new
                {
                    ExtractionId = table.Column<long>(type: "bigint", nullable: false),
                    ImageExtractionId = table.Column<long>(type: "bigint", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExtractionInput", x => new { x.ExtractionId, x.ImageExtractionId });
                });

            migrationBuilder.CreateTable(
                name: "ImageExtraction",
                columns: table => new
                {
                    ImageExtractionId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReceiptImageId = table.Column<long>(type: "bigint", nullable: false),
                    EngineVersion = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    RawJson = table.Column<string>(type: "nvarchar(max)", maxLength: 400, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Confidence = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImageExtraction", x => x.ImageExtractionId);
                });

            migrationBuilder.CreateTable(
                name: "LineClassification",
                columns: table => new
                {
                    ClassificationId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReceiptLineId = table.Column<long>(type: "bigint", nullable: false),
                    CategoryId = table.Column<long>(type: "bigint", nullable: true),
                    Source = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Model = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    PromptVersion = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Confidence = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                    InputFingerprint = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LineClassification", x => x.ClassificationId);
                    table.ForeignKey(
                        name: "FK_LineClassification_Category_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "Category",
                        principalColumn: "CategoryId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Receipt",
                columns: table => new
                {
                    ReceiptId = table.Column<long>(type: "bigint", nullable: false),
                    PostingId = table.Column<long>(type: "bigint", nullable: true),
                    GroupingState = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    GroupingRevision = table.Column<int>(type: "int", nullable: false),
                    Evidence = table.Column<string>(type: "nvarchar(max)", maxLength: 400, nullable: true),
                    CurrentExtractionId = table.Column<long>(type: "bigint", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Receipt", x => x.ReceiptId);
                    table.ForeignKey(
                        name: "FK_Receipt_Posting_PostingId",
                        column: x => x.PostingId,
                        principalTable: "Posting",
                        principalColumn: "PostingId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReceiptExtraction",
                columns: table => new
                {
                    ExtractionId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReceiptId = table.Column<long>(type: "bigint", nullable: false),
                    GroupingRevision = table.Column<int>(type: "int", nullable: false),
                    MergeVersion = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    ReviewState = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    MergedJson = table.Column<string>(type: "nvarchar(max)", maxLength: 400, nullable: false),
                    Merchant = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    PurchaseDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Total = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                    Currency = table.Column<string>(type: "char(3)", maxLength: 400, nullable: true),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptExtraction", x => x.ExtractionId);
                    table.UniqueConstraint("AK_ReceiptExtraction_ExtractionId_ReceiptId", x => new { x.ExtractionId, x.ReceiptId });
                    table.ForeignKey(
                        name: "FK_ReceiptExtraction_Receipt_ReceiptId",
                        column: x => x.ReceiptId,
                        principalTable: "Receipt",
                        principalColumn: "ReceiptId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReceiptImage",
                columns: table => new
                {
                    ReceiptImageId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConnectionId = table.Column<long>(type: "bigint", nullable: false),
                    FolderId = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    FileId = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Revision = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    ContentHash = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    MimeType = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    CapturedUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsCurrent = table.Column<bool>(type: "bit", nullable: false),
                    ReceiptId = table.Column<long>(type: "bigint", nullable: true),
                    Position = table.Column<int>(type: "int", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptImage", x => x.ReceiptImageId);
                    table.ForeignKey(
                        name: "FK_ReceiptImage_Receipt_ReceiptId",
                        column: x => x.ReceiptId,
                        principalTable: "Receipt",
                        principalColumn: "ReceiptId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReceiptImage_SourceConnection_ConnectionId",
                        column: x => x.ConnectionId,
                        principalTable: "SourceConnection",
                        principalColumn: "ConnectionId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReceiptLine",
                columns: table => new
                {
                    ReceiptLineId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ExtractionId = table.Column<long>(type: "bigint", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    OriginalText = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                    UnitPrice = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                    SourceReferences = table.Column<string>(type: "nvarchar(max)", maxLength: 400, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReceiptLine", x => x.ReceiptLineId);
                    table.ForeignKey(
                        name: "FK_ReceiptLine_ReceiptExtraction_ExtractionId",
                        column: x => x.ExtractionId,
                        principalTable: "ReceiptExtraction",
                        principalColumn: "ExtractionId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "AccountGroup",
                columns: new[] { "AccountGroupId", "Name", "Position" },
                values: new object[] { 1L, "Konti", 0 });

            migrationBuilder.CreateIndex(
                name: "IX_Account_AccountGroupId",
                table: "Account",
                column: "AccountGroupId");

            migrationBuilder.CreateIndex(
                name: "IX_Account_ConnectionId_ExternalAccountId",
                table: "Account",
                columns: new[] { "ConnectionId", "ExternalAccountId" },
                unique: true,
                filter: "[ConnectionId] IS NOT NULL AND [ExternalAccountId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AppUser_Role",
                table: "AppUser",
                column: "Role",
                unique: true,
                filter: "[Role] = N'Owner'");

            migrationBuilder.CreateIndex(
                name: "IX_Category_ParentCategoryId",
                table: "Category",
                column: "ParentCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_CategoryRule_CategoryId",
                table: "CategoryRule",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalIdentity_Issuer_Subject",
                table: "ExternalIdentity",
                columns: new[] { "Issuer", "Subject" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalIdentity_UserId",
                table: "ExternalIdentity",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ExtractionInput_ExtractionId_Position",
                table: "ExtractionInput",
                columns: new[] { "ExtractionId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExtractionInput_ImageExtractionId",
                table: "ExtractionInput",
                column: "ImageExtractionId");

            migrationBuilder.CreateIndex(
                name: "IX_ImageExtraction_ReceiptImageId",
                table: "ImageExtraction",
                column: "ReceiptImageId");

            migrationBuilder.CreateIndex(
                name: "IX_LineClassification_CategoryId",
                table: "LineClassification",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_LineClassification_ReceiptLineId",
                table: "LineClassification",
                column: "ReceiptLineId");

            migrationBuilder.CreateIndex(
                name: "IX_Posting_AccountId_BookingDate_PostingId",
                table: "Posting",
                columns: new[] { "AccountId", "BookingDate", "PostingId" });

            migrationBuilder.CreateIndex(
                name: "IX_Posting_AccountId_ExternalPostingId",
                table: "Posting",
                columns: new[] { "AccountId", "ExternalPostingId" },
                unique: true,
                filter: "[ExternalPostingId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Posting_CategoryId",
                table: "Posting",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Posting_CategoryRuleId",
                table: "Posting",
                column: "CategoryRuleId");

            migrationBuilder.CreateIndex(
                name: "IX_Receipt_CurrentExtractionId_ReceiptId",
                table: "Receipt",
                columns: new[] { "CurrentExtractionId", "ReceiptId" });

            migrationBuilder.CreateIndex(
                name: "IX_Receipt_PostingId",
                table: "Receipt",
                column: "PostingId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptExtraction_ReceiptId",
                table: "ReceiptExtraction",
                column: "ReceiptId");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptImage_ConnectionId_FileId_Revision",
                table: "ReceiptImage",
                columns: new[] { "ConnectionId", "FileId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptImage_ReceiptId_Position",
                table: "ReceiptImage",
                columns: new[] { "ReceiptId", "Position" },
                unique: true,
                filter: "[ReceiptId] IS NOT NULL AND [Position] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptLine_ExtractionId_Position",
                table: "ReceiptLine",
                columns: new[] { "ExtractionId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReceiptSetting_ConnectionId",
                table: "ReceiptSetting",
                column: "ConnectionId");

            migrationBuilder.CreateIndex(
                name: "IX_SourceConnection_Provider_ExternalId",
                table: "SourceConnection",
                columns: new[] { "Provider", "ExternalId" },
                unique: true,
                filter: "[ExternalId] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_ExtractionInput_ImageExtraction_ImageExtractionId",
                table: "ExtractionInput",
                column: "ImageExtractionId",
                principalTable: "ImageExtraction",
                principalColumn: "ImageExtractionId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ExtractionInput_ReceiptExtraction_ExtractionId",
                table: "ExtractionInput",
                column: "ExtractionId",
                principalTable: "ReceiptExtraction",
                principalColumn: "ExtractionId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ImageExtraction_ReceiptImage_ReceiptImageId",
                table: "ImageExtraction",
                column: "ReceiptImageId",
                principalTable: "ReceiptImage",
                principalColumn: "ReceiptImageId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LineClassification_ReceiptLine_ReceiptLineId",
                table: "LineClassification",
                column: "ReceiptLineId",
                principalTable: "ReceiptLine",
                principalColumn: "ReceiptLineId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Receipt_ReceiptExtraction_CurrentExtractionId_ReceiptId",
                table: "Receipt",
                columns: new[] { "CurrentExtractionId", "ReceiptId" },
                principalTable: "ReceiptExtraction",
                principalColumns: new[] { "ExtractionId", "ReceiptId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Account_AccountGroup_AccountGroupId",
                table: "Account");

            migrationBuilder.DropForeignKey(
                name: "FK_Account_SourceConnection_ConnectionId",
                table: "Account");

            migrationBuilder.DropForeignKey(
                name: "FK_CategoryRule_Category_CategoryId",
                table: "CategoryRule");

            migrationBuilder.DropForeignKey(
                name: "FK_Posting_Category_CategoryId",
                table: "Posting");

            migrationBuilder.DropForeignKey(
                name: "FK_Receipt_ReceiptExtraction_CurrentExtractionId_ReceiptId",
                table: "Receipt");

            migrationBuilder.DropTable(
                name: "DataProtectionKey");

            migrationBuilder.DropTable(
                name: "ExternalIdentity");

            migrationBuilder.DropTable(
                name: "ExtractionInput");

            migrationBuilder.DropTable(
                name: "LineClassification");

            migrationBuilder.DropTable(
                name: "ReceiptSetting");

            migrationBuilder.DropTable(
                name: "SectionGrant");

            migrationBuilder.DropTable(
                name: "ImageExtraction");

            migrationBuilder.DropTable(
                name: "ReceiptLine");

            migrationBuilder.DropTable(
                name: "AppUser");

            migrationBuilder.DropTable(
                name: "ReceiptImage");

            migrationBuilder.DropTable(
                name: "AccountGroup");

            migrationBuilder.DropTable(
                name: "SourceConnection");

            migrationBuilder.DropTable(
                name: "Category");

            migrationBuilder.DropTable(
                name: "ReceiptExtraction");

            migrationBuilder.DropTable(
                name: "Receipt");

            migrationBuilder.DropTable(
                name: "Posting");

            migrationBuilder.DropTable(
                name: "Account");

            migrationBuilder.DropTable(
                name: "CategoryRule");
        }
    }
}
