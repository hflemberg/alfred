using Microsoft.EntityFrameworkCore;

// A place to charge, as the map on clever.dk shows it. Public data, replaced as a whole by the background job.
public class ChargePoint
{
    public const string OwnProvider = "CLE";
    public string LocationId { get; set; } = "";
    public string Name { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string ProviderCode { get; set; } = "";
    public string Provider { get; set; } = "";
    // Partner networks are served without an address and without a maximum power.
    public string? Address { get; set; }
    public int StandardConnectors { get; set; }
    public int FastConnectors { get; set; }
    public int RapidConnectors { get; set; }
    // The plug types as the source names them, comma separated.
    public string Plugs { get; set; } = "";
    public double? MaxPowerKw { get; set; }

    public static void Configure(ModelBuilder model)
    {
        model.Entity<ChargePoint>(e =>
        {
            e.ToTable("ChargePoint");
            e.HasKey(x => x.LocationId);
            e.Property(x => x.LocationId).HasMaxLength(200);
            e.Property(x => x.ProviderCode).HasMaxLength(10);
        });
        model.Entity<ChargePointImport>(e =>
        {
            e.ToTable("ChargePointImport", t => t.HasCheckConstraint("CK_ChargePointImport_Singleton", "[ImportId] = 1"));
            e.HasKey(x => x.ImportId);
            e.Property(x => x.ImportId).ValueGeneratedNever();
        });
    }
}

// When the source was last asked and when that last succeeded, so a restart does not ask again too soon.
public class ChargePointImport
{
    public int ImportId { get; set; } = 1;
    public DateTime? AttemptedUtc { get; set; }
    public DateTime? SucceededUtc { get; set; }
}
