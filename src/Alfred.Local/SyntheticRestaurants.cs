// Made-up McDonald's restaurants for the local app and the browser tests, the same on every start.
public static class SyntheticRestaurants
{
    public static List<Restaurant> Make()
    {
        (string Name, double Lat, double Lng)[] towns =
            [("København", 55.676, 12.55), ("Roskilde", 55.64, 12.08), ("Odense", 55.39, 10.39), ("Esbjerg", 55.49, 8.46),
             ("Aarhus", 56.155, 10.18), ("Aalborg", 57.045, 9.92), ("Rønne", 55.1, 14.71)];
        var random = new Random(11);
        var restaurants = new List<Restaurant>();
        for (var i = 0; i < 90; i++)
        {
            var town = towns[random.Next(towns.Length)];
            restaurants.Add(new()
            {
                SmileyId = "synthetic-" + i,
                Name = $"McDonald's {town.Name} {i + 1}",
                Address = $"Eksempelvej {1 + i % 90}, {town.Name}",
                Latitude = town.Lat + (random.NextDouble() - .5) * .06,
                Longitude = town.Lng + (random.NextDouble() - .5) * .1,
                OpeningHours = random.Next(2) == 0 ? "Mo-Su 07:00-24:00" : null,
                Services = random.Next(2) == 0 ? "McDrive,Takeaway" : "",
                PositionSource = Restaurant.FromMap,
            });
        }
        // Two fixed examples on their own, south-west of the middle of Jutland.
        restaurants.Add(new()
        {
            SmileyId = "synthetic-full", Name = "McDonald's Eksempelby", Address = "Eksempelvej 10, 7000 Eksempelby",
            Latitude = 55.7, Longitude = 8.9, OpeningHours = "Mo-Th 07:00-23:00; Fr-Su 07:00-01:00",
            Services = "McDrive,Takeaway,Wifi", Phone = "00 00 00 00", PositionSource = Restaurant.FromMap,
        });
        restaurants.Add(new()
        {
            SmileyId = "synthetic-bare", Name = "McDonald's uden oplysninger", Address = "Eksempelvej 12, 7000 Eksempelby",
            Latitude = 55.7, Longitude = 9.1, Services = "", PositionSource = Restaurant.FromMap,
        });
        return restaurants;
    }
}
