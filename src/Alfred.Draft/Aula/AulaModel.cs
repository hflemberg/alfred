using Microsoft.EntityFrameworkCore;

// The one connection to Aula. The session holds the guardian's tokens, protected with the app's data protection keys.
public class AulaConnection
{
    public const string Connected = "Connected", Expired = "Expired";

    public int Id { get; set; }
    // Changes on every new login, so a run that started before cannot write over it or bring deleted data back.
    public Guid Generation { get; set; }
    public string? ProtectedSession { get; set; }
    public string Status { get; set; } = Connected;
    // Set before the refresh token is sent and cleared once the outcome is known. Left set, the token may be spent.
    public bool Refreshing { get; set; }
    public DateTime? LastSuccessUtc { get; set; }
    public DateTime? LastAttemptUtc { get; set; }
    // The last attempt left something unfetched.
    public bool Incomplete { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTime? LeaseUntilUtc { get; set; }
}

// What the Aula page shows and nothing else, one row per part, so a failing source leaves the others alone.
public class AulaCache
{
    public string Key { get; set; } = "";
    public string Json { get; set; } = "";

    public static void Configure(ModelBuilder model)
    {
        model.Entity<AulaConnection>(e =>
        {
            e.ToTable("AulaConnection", t => t.HasCheckConstraint("CK_AulaConnection_Singleton", "[Id] = 1"));
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.ProtectedSession).HasColumnType("nvarchar(max)");
        });
        model.Entity<AulaCache>(e =>
        {
            e.ToTable("AulaCache");
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(40);
            e.Property(x => x.Json).HasColumnType("nvarchar(max)");
        });
    }
}
