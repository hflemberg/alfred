using Microsoft.EntityFrameworkCore;

// The budget of Økonomi. Every year has its own sections and costs, so a change in one year touches no other.
// Section and cost ids are made by the page, so a saved year can be sent again without doubling anything.

public class BudgetYear
{
    public int Year { get; set; }
    public decimal? Opening { get; set; }
    // Raised by every save. A page that holds an older one is refused instead of overwriting newer figures.
    public int Revision { get; set; }
}

// The typed transfer and the typed balance of a month.
public class BudgetMonth
{
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal? Transfer { get; set; }
    public decimal? Known { get; set; }
}

public class BudgetSection
{
    public Guid BudgetSectionId { get; set; }
    public int Year { get; set; }
    public string Name { get; set; } = "";
    public int Position { get; set; }
}

public class BudgetCost
{
    public Guid BudgetCostId { get; set; }
    public Guid BudgetSectionId { get; set; }
    public Guid? ParentCostId { get; set; }
    public string Name { get; set; } = "";
    public int Position { get; set; }
}

// A negative amount is a cost, a positive one income. A typed 0 is kept; an empty month has no row.
public class BudgetAmount
{
    public Guid BudgetCostId { get; set; }
    public int Month { get; set; }
    public decimal Amount { get; set; }
}

// A posting stands on at most one line. No cost: the month's transfer line.
public class BudgetLink
{
    public long PostingId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public Guid? BudgetCostId { get; set; }
}

// A month the owner has closed for changes from Budget. The page enforces it; Budget status still writes.
public class BudgetLock
{
    public int Year { get; set; }
    public int Month { get; set; }
}

// A posting that only passed through the account and is put away from "Uden for budget".
public class BudgetSuppressed
{
    public long PostingId { get; set; }
}

// The one row of choices. No account: the one named "Budget".
public class BudgetSetting
{
    public int Id { get; set; } = 1;
    public long? AccountId { get; set; }
}

public static class BudgetModel
{
    public static void Configure(ModelBuilder model)
    {
        model.Entity<BudgetYear>(e =>
        {
            e.ToTable("BudgetYear");
            e.HasKey(x => x.Year);
            e.Property(x => x.Year).ValueGeneratedNever();
            e.Property(x => x.Revision).IsConcurrencyToken();
        });
        model.Entity<BudgetMonth>(e =>
        {
            e.ToTable("BudgetMonth");
            e.HasKey(x => new { x.Year, x.Month });
            e.HasOne<BudgetYear>().WithMany().HasForeignKey(x => x.Year);
        });
        model.Entity<BudgetSection>(e =>
        {
            e.ToTable("BudgetSection");
            e.HasKey(x => x.BudgetSectionId);
            e.Property(x => x.BudgetSectionId).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(40);
            e.HasOne<BudgetYear>().WithMany().HasForeignKey(x => x.Year);
        });
        model.Entity<BudgetCost>(e =>
        {
            e.ToTable("BudgetCost");
            e.HasKey(x => x.BudgetCostId);
            e.Property(x => x.BudgetCostId).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(60);
            e.HasOne<BudgetSection>().WithMany().HasForeignKey(x => x.BudgetSectionId);
            e.HasOne<BudgetCost>().WithMany().HasForeignKey(x => x.ParentCostId);
        });
        model.Entity<BudgetAmount>(e =>
        {
            e.ToTable("BudgetAmount");
            e.HasKey(x => new { x.BudgetCostId, x.Month });
            e.HasOne<BudgetCost>().WithMany().HasForeignKey(x => x.BudgetCostId);
        });
        // A link stays when its line has no amount for a while, so it is not tied to the cost by a key.
        model.Entity<BudgetLink>(e =>
        {
            e.ToTable("BudgetLink");
            e.HasKey(x => x.PostingId);
            e.Property(x => x.PostingId).ValueGeneratedNever();
            e.HasIndex(x => new { x.Year, x.Month });
            e.HasOne<Posting>().WithMany().HasForeignKey(x => x.PostingId);
            e.HasOne<BudgetYear>().WithMany().HasForeignKey(x => x.Year);
        });
        model.Entity<BudgetLock>(e =>
        {
            e.ToTable("BudgetLock");
            e.HasKey(x => new { x.Year, x.Month });
            e.HasOne<BudgetYear>().WithMany().HasForeignKey(x => x.Year);
        });
        model.Entity<BudgetSuppressed>(e =>
        {
            e.ToTable("BudgetSuppressed");
            e.HasKey(x => x.PostingId);
            e.Property(x => x.PostingId).ValueGeneratedNever();
            e.HasOne<Posting>().WithMany().HasForeignKey(x => x.PostingId);
        });
        model.Entity<BudgetSetting>(e =>
        {
            e.ToTable("BudgetSetting");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId);
        });
    }
}
