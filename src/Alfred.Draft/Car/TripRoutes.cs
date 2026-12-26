using System.Text.Json;
using Microsoft.EntityFrameworkCore;

// The requests of the Kørebog and Kendte steder tabs. Everything with an address or a position in it is a post, so none
// of it is part of an address that a log could keep.
public static class TripRoutes
{
    sealed record Position(double? Lat, double? Lng);
    sealed record Applying(bool Apply);

    static async Task<T?> Read<T>(HttpContext context) where T : class
    {
        try { return await context.Request.ReadFromJsonAsync<T>(context.RequestAborted); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    public static void MapTrips(this WebApplication app, PlaceSearch search)
    {
        var clock = app.Services.GetService<TimeProvider>() ?? TimeProvider.System;
        var geocoder = app.Services.GetService<Geocoder>()
            ?? new Geocoder(app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>(), search, clock);
        var store = app.Services.GetService<TripStore>() ?? new TripStore(app.Services.GetRequiredService<IDbContextFactory<AlfredDb>>(),
            geocoder, clock, app.Services.GetRequiredService<ILogger<TripStore>>());

        app.MapGet("/bil/ture", async (CancellationToken ct) =>
            Results.Json(new { today = Shell.Now.ToString("yyyy-MM-dd"), trips = await store.Trips(ct) }));
        app.MapPost("/bil/ture", async Task<IResult> (HttpContext c) =>
        {
            if (await Read<NewTrip>(c) is not { } input) return Results.BadRequest();
            var result = await store.Add(input, c.RequestAborted);
            return result.Error == null ? Results.Json(new { id = result.Id }) : Results.Json(new { error = result.Error }, statusCode: 400);
        });
        app.MapPost("/bil/ture/{id:long}/slet", async (long id, CancellationToken ct) =>
            await store.Remove(id, ct) ? Results.Ok() : Results.NotFound());

        app.MapGet("/bil/steder", async (CancellationToken ct) => Results.Json(new { places = await store.Places(ct) }));
        app.MapPost("/bil/steder", async Task<IResult> (HttpContext c) =>
        {
            if (await Read<PlaceInput>(c) is not { } input) return Results.BadRequest();
            var result = await store.Save(input, c.RequestAborted);
            return result.Error == null ? Results.Json(new { id = result.Id }) : Results.Json(new { error = result.Error },
                statusCode: result.Error == PlaceResult.NotFound ? 422 : result.Error == PlaceResult.Unavailable ? 503 : 400);
        });
        app.MapPost("/bil/steder/{id:long}/slet", async (long id, CancellationToken ct) =>
            await store.RemovePlace(id, ct) ? Results.Ok() : Results.NotFound());
        app.MapPost("/bil/steder/anvend", async Task<IResult> (HttpContext c) =>
            await Read<Applying>(c) is { } input ? Results.Json(new { changed = await store.Apply(input.Apply, c.RequestAborted) })
                : Results.BadRequest());

        // What stands at a point drawn on the map, to fill in the address.
        app.MapPost("/bil/adresse", async Task<IResult> (HttpContext c) =>
        {
            if (await Read<Position>(c) is not { Lat: { } lat, Lng: { } lng } || !(Math.Abs(lat) <= 90 && Math.Abs(lng) <= 180))
                return Results.BadRequest();
            var (outcome, place) = await geocoder.Reverse(lat, lng, c.RequestAborted);
            return outcome == Lookup.Failed ? Results.StatusCode(StatusCodes.Status502BadGateway)
                : place == null ? Results.NoContent()
                : Results.Json(new { street = place.Street, number = place.Number, zip = place.Zip, city = place.City });
        });

        // The picture of the car is not part of the source, which is public. See docs/preview.md.
        var picture = app.Configuration["Car:Image"] is { Length: > 0 } path ? path : Path.Combine(AppContext.BaseDirectory, "xc40.png");
        app.MapGet("/bil/bil.png", () => File.Exists(picture) ? Results.File(Path.GetFullPath(picture), "image/png") : Results.NotFound());
    }
}
