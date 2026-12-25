using Microsoft.EntityFrameworkCore;

// A McDonald's restaurant. Public data, replaced as a whole by the background job. See docs/restaurants.md.
public class Restaurant
{
    public const string FromMap = "Map", FromAddress = "Address";
    // Fødevarestyrelsen's number for the place.
    public string SmileyId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    // Empty when neither the map nor the address lookup knew the place. It is then not shown, nor looked up again
    // until its address changes.
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    // As OpenStreetMap writes it.
    public string? OpeningHours { get; set; }
    // Comma separated, in the words the page shows.
    public string Services { get; set; } = "";
    public string? Phone { get; set; }
    public string PositionSource { get; set; } = FromMap;

    public static void Configure(ModelBuilder model)
    {
        model.Entity<Restaurant>(e =>
        {
            e.ToTable("Restaurant");
            e.HasKey(x => x.SmileyId);
            e.Property(x => x.SmileyId).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(400);
            e.Property(x => x.Address).HasMaxLength(400);
            e.Property(x => x.OpeningHours).HasMaxLength(400);
            e.Property(x => x.Services).HasMaxLength(400);
            e.Property(x => x.Phone).HasMaxLength(20);
            e.Property(x => x.PositionSource).HasMaxLength(10);
        });
        model.Entity<RestaurantImport>(e =>
        {
            e.ToTable("RestaurantImport", t => t.HasCheckConstraint("CK_RestaurantImport_Singleton", "[ImportId] = 1"));
            e.HasKey(x => x.ImportId);
            e.Property(x => x.ImportId).ValueGeneratedNever();
        });
    }
}

// When the sources were last asked and when that last succeeded, so a restart does not ask again too soon.
public class RestaurantImport
{
    public int ImportId { get; set; } = 1;
    public DateTime? AttemptedUtc { get; set; }
    public DateTime? SucceededUtc { get; set; }
}
