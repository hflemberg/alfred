// Made-up charge points for the local app and the browser tests, the same on every start. No real export is used.
public static class SyntheticChargePoints
{
    public static List<ChargePoint> Make()
    {
        (string Name, double Lat, double Lng)[] towns =
            [("København", 55.676, 12.55), ("Roskilde", 55.64, 12.08), ("Odense", 55.39, 10.39), ("Esbjerg", 55.49, 8.46),
             ("Aarhus", 56.155, 10.18), ("Aalborg", 57.045, 9.92), ("Rønne", 55.1, 14.71)];
        (string Code, string Name)[] partners = [("EWI", "EWII"), ("EDF", "EDF"), ("PGO", "PowerGo Danmark")];
        var random = new Random(7);
        var points = new List<ChargePoint>();
        for (var i = 0; i < 400; i++)
        {
            var town = towns[random.Next(towns.Length)];
            var speed = random.Next(10) switch { < 7 => "Standard", < 9 => "Fast", _ => "Rapid" };
            var point = Point(i + 1, $"Eksempel-ladeplads {town.Name} {i + 1}", town.Lat + (random.NextDouble() - .5) * .1,
                town.Lng + (random.NextDouble() - .5) * .16, speed, 2 + random.Next(6));
            if (random.Next(3) == 0)
            {
                var (code, name) = partners[random.Next(partners.Length)];
                (point.ProviderCode, point.Provider, point.Address, point.MaxPowerKw) = (code, name, null, null);
            }
            else point.Address = $"Eksempelvej {1 + i % 90}, {town.Name}";
            points.Add(point);
        }
        // Three fixed examples on their own, south-west of the middle of Jutland.
        var blend = Point(401, "Eksempel Clever, blandet", 55.9, 8.9, "Standard", 4);
        (blend.RapidConnectors, blend.Plugs, blend.MaxPowerKw, blend.Address) = (2, "Type2,CCS", 300, "Eksempelvej 1, 7000 Eksempelby");
        var other = Point(402, "Eksempel-ladeplads Vest 402", 55.9, 9.0, "Standard", 4);
        other.Address = "Eksempelvej 2, Vest";
        var partner = Point(403, "Eksempel partner uden adresse", 55.9, 9.1, "Fast", 4);
        (partner.ProviderCode, partner.Provider, partner.MaxPowerKw) = ("EWI", "EWII", null);
        points.AddRange([blend, other, partner]);
        return points;
    }

    static ChargePoint Point(int number, string name, double lat, double lng, string speed, int connectors) => new()
    {
        LocationId = "synthetic-" + number,
        Name = name,
        Latitude = lat,
        Longitude = lng,
        ProviderCode = ChargePoint.OwnProvider,
        Provider = "Clever",
        StandardConnectors = speed == "Standard" ? connectors : 0,
        FastConnectors = speed == "Fast" ? connectors : 0,
        RapidConnectors = speed == "Rapid" ? connectors : 0,
        Plugs = speed == "Standard" ? "Type2" : "CCS",
        MaxPowerKw = speed == "Standard" ? 22 : speed == "Fast" ? 50 : 300
    };
}
