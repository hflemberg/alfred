using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

// The Bil page of design/index.html: a map of charge points and an empty Kørebog tab.
public static class CarRoutes
{
    // ChargePoints:Refresh = false keeps a host from asking clever.dk, as test hosts must.
    public static void AddChargePoints(this IServiceCollection services, IConfiguration config)
    {
        if (!config.GetValue("ChargePoints:Refresh", true)) return;
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(_ => CleverSource.Create());
        services.AddSingleton<ChargePointStore>();
        services.AddHostedService<ChargePointWorker>();
    }

    const string Leaflet = "/vendor/leaflet-1.9.4/", Cluster = "/vendor/leaflet.markercluster-1.5.3/";

    const string Page = $"""
        <link rel="stylesheet" href="{Leaflet}leaflet.css"><link rel="stylesheet" href="{Cluster}MarkerCluster.css"><link rel="stylesheet" href="/car.css">
        <div id="car">
         <div id="car-tabs" role="tablist" aria-label="Bil">
          <button id="car-map-tab" type="button" role="tab" aria-controls="car-map-panel" aria-selected="true">Lokationer</button>
          <button id="car-later-tab" type="button" role="tab" aria-controls="car-later-panel" aria-selected="false" tabindex="-1">Kørebog</button>
         </div>
         <div id="car-map-panel" role="tabpanel" aria-labelledby="car-map-tab">
          <div id="car-map-box">
           <div id="car-map" role="region" aria-label="Kort"></div>
           <div id="car-menu">
            <button id="car-burger" type="button" aria-label="Vælg datasæt" title="Vælg datasæt" aria-expanded="false" aria-controls="car-sets">☰</button>
            <fieldset id="car-sets" hidden>
             <legend>Datasæt</legend>
             <label><input type="checkbox" id="car-clever"><span>Clever ladepunkter<br><small id="car-count"></small></span></label>
             <ul><li>Clever</li><li class="partner">Partner</li></ul>
            </fieldset>
           </div>
           <div id="car-status" role="status"></div>
          </div>
         </div>
         <div id="car-later-panel" role="tabpanel" aria-labelledby="car-later-tab" hidden>
          <p id="car-later">Indholdet er ikke besluttet endnu.</p>
         </div>
        </div>
        <script src="{Leaflet}leaflet.js" defer></script><script src="{Cluster}leaflet.markercluster.js" defer></script><script src="/car.js" defer></script>
        """;

    public static void MapCar(this WebApplication app)
    {
        app.MapGet("/bil", () => Shell.Page(Area.Car, Page));
        app.MapGet("/bil/punkter", async (IDbContextFactory<AlfredDb> factory, CancellationToken ct) =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            var points = await db.ChargePoints.AsNoTracking().ToListAsync(ct);
            return Results.Json(points.Select(p => new
            {
                name = p.Name,
                lat = p.Latitude,
                lng = p.Longitude,
                provider = p.Provider,
                address = p.Address,
                types = new (string Speed, int Count)[] { ("Standard", p.StandardConnectors), ("Fast", p.FastConnectors), ("Rapid", p.RapidConnectors) }
                    .Where(t => t.Count > 0).Select(t => new object[] { t.Speed, t.Count }),
                plugs = p.Plugs.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => x == "Type2" ? "Type 2" : x),
                power = p.MaxPowerKw
            }));
        });
        File(app, "/car.js", "car.js", "text/javascript");
        File(app, "/car.css", "car.css", "text/css");
        File(app, Leaflet + "leaflet.js", "leaflet.js", "text/javascript", versioned: true);
        File(app, Leaflet + "leaflet.css", "leaflet.css", "text/css", versioned: true);
        File(app, Cluster + "leaflet.markercluster.js", "leaflet.markercluster.js", "text/javascript", versioned: true);
        File(app, Cluster + "MarkerCluster.css", "MarkerCluster.css", "text/css", versioned: true);
    }

    // The library files have their version in the address, so the owner's browser may keep them.
    static void File(WebApplication app, string path, string name, string type, bool versioned = false)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Alfred.Web." + name)!;
        var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var bytes = buffer.ToArray();
        app.MapGet(path, (HttpContext context) =>
        {
            if (versioned) context.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
            return Results.Bytes(bytes, type + "; charset=utf-8");
        });
    }
}
