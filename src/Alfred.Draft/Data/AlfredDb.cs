using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

// One owner's dataset per environment. See docs/data-model.md.
public class AlfredDb(DbContextOptions<AlfredDb> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<AppUser> AppUsers => Set<AppUser>();
    public DbSet<ExternalIdentity> ExternalIdentities => Set<ExternalIdentity>();
    public DbSet<SectionGrant> SectionGrants => Set<SectionGrant>();
    public DbSet<SourceConnection> SourceConnections => Set<SourceConnection>();
    public DbSet<AccountGroup> AccountGroups => Set<AccountGroup>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Posting> Postings => Set<Posting>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<CategoryRule> CategoryRules => Set<CategoryRule>();
    public DbSet<ReceiptSetting> ReceiptSettings => Set<ReceiptSetting>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<ReceiptImage> ReceiptImages => Set<ReceiptImage>();
    public DbSet<ImageExtraction> ImageExtractions => Set<ImageExtraction>();
    public DbSet<ReceiptSubmission> ReceiptSubmissions => Set<ReceiptSubmission>();
    public DbSet<ReceiptExtraction> ReceiptExtractions => Set<ReceiptExtraction>();
    public DbSet<ExtractionInput> ExtractionInputs => Set<ExtractionInput>();
    public DbSet<ReceiptLine> ReceiptLines => Set<ReceiptLine>();
    public DbSet<LineClassification> LineClassifications => Set<LineClassification>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
    public DbSet<ChargePoint> ChargePoints => Set<ChargePoint>();
    public DbSet<ChargePointImport> ChargePointImports => Set<ChargePointImport>();
    public DbSet<Restaurant> Restaurants => Set<Restaurant>();
    public DbSet<RestaurantImport> RestaurantImports => Set<RestaurantImport>();
    public DbSet<Trip> Trips => Set<Trip>();
    public DbSet<TripEnd> TripEnds => Set<TripEnd>();
    public DbSet<KnownPlace> KnownPlaces => Set<KnownPlace>();
    public DbSet<GeocodeEntry> GeocodeCache => Set<GeocodeEntry>();
    public DbSet<Exercise> Exercises => Set<Exercise>();
    public DbSet<WorkoutTemplate> WorkoutTemplates => Set<WorkoutTemplate>();
    public DbSet<TemplateExercise> TemplateExercises => Set<TemplateExercise>();
    public DbSet<Workout> Workouts => Set<Workout>();
    public DbSet<WorkoutExercise> WorkoutExercises => Set<WorkoutExercise>();
    public DbSet<ChatThread> ChatThreads => Set<ChatThread>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<BudgetYear> BudgetYears => Set<BudgetYear>();
    public DbSet<BudgetMonth> BudgetMonths => Set<BudgetMonth>();
    public DbSet<BudgetSection> BudgetSections => Set<BudgetSection>();
    public DbSet<BudgetCost> BudgetCosts => Set<BudgetCost>();
    public DbSet<BudgetAmount> BudgetAmounts => Set<BudgetAmount>();
    public DbSet<BudgetLink> BudgetLinks => Set<BudgetLink>();
    public DbSet<BudgetLock> BudgetLocks => Set<BudgetLock>();
    public DbSet<BudgetSuppressed> BudgetSuppressed => Set<BudgetSuppressed>();
    public DbSet<BudgetSetting> BudgetSettings => Set<BudgetSetting>();
    public DbSet<AulaConnection> AulaConnections => Set<AulaConnection>();
    public DbSet<AulaCache> AulaParts => Set<AulaCache>();
    public DbSet<SettingsMenu> SettingsMenus => Set<SettingsMenu>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<decimal>().HavePrecision(19, 4);
        builder.Properties<string>().HaveMaxLength(400);
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<AppUser>(e => {
            e.ToTable("AppUser", t => t.HasCheckConstraint("CK_AppUser_Role", "[Role] IN (N'Owner', N'Viewer')"));
            e.HasKey(x => x.UserId);
            e.Property(x => x.Role).HasMaxLength(10);
            e.HasIndex(x => x.Role).IsUnique().HasFilter("[Role] = N'Owner'");
        });
        model.Entity<SettingsMenu>(e => {
            e.ToTable("SettingsMenu");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Order).HasMaxLength(1000);
        });
        model.Entity<ExternalIdentity>(e => {
            e.ToTable("ExternalIdentity");
            e.HasKey(x => x.IdentityId);
            e.Property(x => x.Issuer).UseCollation("Latin1_General_100_BIN2").HasMaxLength(400);
            e.Property(x => x.Subject).UseCollation("Latin1_General_100_BIN2").HasMaxLength(200);
            e.HasIndex(x => new { x.Issuer, x.Subject }).IsUnique();
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId);
        });
        model.Entity<SectionGrant>(e => {
            e.ToTable("SectionGrant");
            e.HasKey(x => new { x.ViewerId, x.SectionCode });
            e.Property(x => x.SectionCode).HasMaxLength(40);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ViewerId);
        });
        model.Entity<SourceConnection>(e => {
            e.ToTable("SourceConnection");
            e.HasKey(x => x.ConnectionId);
            e.Property(x => x.Provider).HasMaxLength(40);
            e.Property(x => x.ExternalId).HasMaxLength(200);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.ProtectedSession).HasColumnType("nvarchar(max)");
            e.HasIndex(x => new { x.Provider, x.ExternalId }).IsUnique().HasFilter("[ExternalId] IS NOT NULL");
        });
        model.Entity<AccountGroup>(e => {
            e.ToTable("AccountGroup");
            e.HasKey(x => x.AccountGroupId);
            e.HasData(new AccountGroup { AccountGroupId = AccountGroup.DefaultId, Name = AccountGroup.DefaultName, Position = 0 });
        });
        model.Entity<Account>(e => {
            e.ToTable("Account");
            e.HasKey(x => x.AccountId);
            e.Property(x => x.ExternalAccountId).HasMaxLength(200);
            e.Property(x => x.CustomName).HasMaxLength(100);
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Currency).HasColumnType("char(3)");
            e.Property(x => x.BalanceType).HasMaxLength(10);
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => new { x.ConnectionId, x.ExternalAccountId }).IsUnique()
                .HasFilter("[ConnectionId] IS NOT NULL AND [ExternalAccountId] IS NOT NULL");
            e.HasOne<AccountGroup>().WithMany().HasForeignKey(x => x.AccountGroupId);
            e.HasOne<SourceConnection>().WithMany().HasForeignKey(x => x.ConnectionId);
        });
        model.Entity<Posting>(e => {
            e.ToTable("Posting");
            e.HasKey(x => x.PostingId);
            e.Property(x => x.ExternalPostingId).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.Version).IsRowVersion();
            e.Property(x => x.Comment).HasMaxLength(500);
            e.HasIndex(x => x.LinkedPostingId).IsUnique().HasFilter("[LinkedPostingId] IS NOT NULL");
            e.HasOne<Posting>().WithMany().HasForeignKey(x => x.LinkedPostingId);
            e.HasIndex(x => new { x.AccountId, x.ExternalPostingId }).IsUnique().HasFilter("[ExternalPostingId] IS NOT NULL");
            e.HasIndex(x => new { x.AccountId, x.BookingDate, x.PostingId });
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId);
            e.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId);
            e.HasOne<CategoryRule>().WithMany().HasForeignKey(x => x.CategoryRuleId);
        });
        model.Entity<Category>(e => {
            e.ToTable("Category", t => t.HasCheckConstraint("CK_Category_Parent",
                "[ParentCategoryId] IS NULL OR [ParentCategoryId] <> [CategoryId]"));
            e.HasKey(x => x.CategoryId);
            e.HasOne<Category>().WithMany().HasForeignKey(x => x.ParentCategoryId);
            e.HasData(SpendingCategories.Seed());
        });
        model.Entity<CategoryRule>(e => {
            e.ToTable("CategoryRule");
            e.HasKey(x => x.CategoryRuleId);
            e.Property(x => x.Source).HasMaxLength(10);
            e.Property(x => x.Pattern).HasMaxLength(2000);
            e.HasData(SpendingCategories.BuiltinRules());
            e.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId);
        });
        model.Entity<ReceiptSetting>(e => {
            e.ToTable("ReceiptSetting", t => t.HasCheckConstraint("CK_ReceiptSetting_Singleton", "[SettingId] = 1"));
            e.HasKey(x => x.SettingId);
            e.Property(x => x.SettingId).ValueGeneratedNever();
            e.HasOne<SourceConnection>().WithMany().HasForeignKey(x => x.ConnectionId);
        });
        model.Entity<Receipt>(e => {
            e.ToTable("Receipt");
            e.HasKey(x => x.ReceiptId);
            // Also part of the current-reading key, so EF would not generate it by convention.
            e.Property(x => x.ReceiptId).UseSequence("ReceiptSequence");
            e.Property(x => x.GroupingState).HasMaxLength(20);
            e.Property(x => x.MatchState).HasMaxLength(20);
            // Comments moved from postings are added below the receipt's own, so there is no room to run out of.
            e.Property(x => x.Comment).HasMaxLength(-1);
            // One bank transaction holds one physical receipt.
            e.HasIndex(x => x.PostingId).IsUnique().HasFilter("[PostingId] IS NOT NULL");
            e.Property(x => x.Evidence).HasColumnType("nvarchar(max)");
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<Posting>().WithMany().HasForeignKey(x => x.PostingId);
            // The current reading must belong to the same receipt.
            e.HasOne<ReceiptExtraction>().WithMany().HasForeignKey(x => new { x.CurrentExtractionId, x.ReceiptId })
                .HasPrincipalKey(x => new { x.ExtractionId, x.ReceiptId }).IsRequired(false);
        });
        model.Entity<ReceiptImage>(e => {
            e.ToTable("ReceiptImage");
            e.HasKey(x => x.ReceiptImageId);
            e.Property(x => x.FolderId).HasMaxLength(256);
            e.Property(x => x.FileId).HasMaxLength(256);
            e.Property(x => x.Revision).HasMaxLength(128);
            e.HasIndex(x => new { x.ConnectionId, x.FileId, x.Revision }).IsUnique();
            e.HasIndex(x => new { x.ReceiptId, x.Position }).IsUnique().HasFilter("[ReceiptId] IS NOT NULL AND [Position] IS NOT NULL");
            e.HasOne<SourceConnection>().WithMany().HasForeignKey(x => x.ConnectionId);
            e.HasOne<Receipt>().WithMany().HasForeignKey(x => x.ReceiptId);
        });
        model.Entity<ImageExtraction>(e => {
            e.ToTable("ImageExtraction");
            e.HasKey(x => x.ImageExtractionId);
            e.Property(x => x.RawJson).HasColumnType("nvarchar(max)");
            e.HasOne<ReceiptImage>().WithMany().HasForeignKey(x => x.ReceiptImageId);
        });
        model.Entity<ReceiptSubmission>(e => {
            e.ToTable("ReceiptSubmission");
            e.HasKey(x => x.ReceiptSubmissionId);
            e.HasIndex(x => x.SubmittedUtc);
            e.Property(x => x.Pages).HasDefaultValue(1);
            e.Property(x => x.Result).HasMaxLength(20);
            e.HasOne<ReceiptImage>().WithMany().HasForeignKey(x => x.ReceiptImageId);
        });
        model.Entity<ReceiptExtraction>(e => {
            e.ToTable("ReceiptExtraction");
            e.HasKey(x => x.ExtractionId);
            e.Property(x => x.MergedJson).HasColumnType("nvarchar(max)");
            e.Property(x => x.Currency).HasColumnType("char(3)");
            e.HasOne<Receipt>().WithMany().HasForeignKey(x => x.ReceiptId);
        });
        model.Entity<ExtractionInput>(e => {
            e.ToTable("ExtractionInput");
            e.HasKey(x => new { x.ExtractionId, x.ImageExtractionId });
            e.HasIndex(x => new { x.ExtractionId, x.Position }).IsUnique();
            e.HasOne<ReceiptExtraction>().WithMany().HasForeignKey(x => x.ExtractionId);
            e.HasOne<ImageExtraction>().WithMany().HasForeignKey(x => x.ImageExtractionId);
        });
        model.Entity<ReceiptLine>(e => {
            e.ToTable("ReceiptLine");
            e.HasKey(x => x.ReceiptLineId);
            e.Property(x => x.OriginalText).HasMaxLength(1000);
            e.Property(x => x.Comment).HasMaxLength(1000);
            e.Property(x => x.SourceReferences).HasColumnType("nvarchar(max)");
            e.HasIndex(x => new { x.ExtractionId, x.Position }).IsUnique();
            e.HasOne<ReceiptExtraction>().WithMany().HasForeignKey(x => x.ExtractionId);
        });
        model.Entity<LineClassification>(e => {
            e.ToTable("LineClassification");
            e.HasKey(x => x.ClassificationId);
            e.HasOne<ReceiptLine>().WithMany().HasForeignKey(x => x.ReceiptLineId);
            e.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId);
        });
        ChargePoint.Configure(model);
        Restaurant.Configure(model);
        TripLog.Configure(model);
        TrainingModel.Configure(model);
        ChatThread.Configure(model);
        BudgetModel.Configure(model);
        AulaCache.Configure(model);
        model.Entity<DataProtectionKey>(e => { e.ToTable("DataProtectionKey"); e.Property(x => x.Xml).HasColumnType("nvarchar(max)"); });
        foreach (var key in model.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()))
            key.DeleteBehavior = DeleteBehavior.Restrict;
    }
}

// Used by dotnet-ef to author migrations. No database is contacted.
public class AlfredDbFactory : IDesignTimeDbContextFactory<AlfredDb>
{
    public AlfredDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<AlfredDb>()
        .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=AlfredDesign;Integrated Security=true").Options);
}
