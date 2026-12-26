using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

// The Bil page of design/index.html: the map, the log of trips and the known places.
public static class CarRoutes
{
    // ChargePoints:Refresh = false keeps a host from asking clever.dk and the restaurant sources, as test hosts must.
    public static void AddChargePoints(this IServiceCollection services, IConfiguration config)
    {
        if (!config.GetValue("ChargePoints:Refresh", true)) return;
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(_ => CleverSource.Create());
        services.AddSingleton<ChargePointStore>();
        services.AddHostedService<ChargePointWorker>();
        services.TryAddSingleton(_ => McDonaldsSource.Create());
        services.AddSingleton<RestaurantStore>();
        services.AddHostedService<RestaurantWorker>();
    }

    // The trips and known places, and the queue that looks up addresses the service could not answer at once.
    public static void AddTripLog(this IServiceCollection services, IConfiguration config)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(_ => PlaceSearch.Create(config));
        services.AddSingleton<Geocoder>();
        services.AddSingleton<TripStore>();
        services.AddHostedService<TripLookupWorker>();
    }

    const string Leaflet = "/vendor/leaflet-1.9.4/", Cluster = "/vendor/leaflet.markercluster-1.5.3/";

    const string Page = $"""
        <link rel="stylesheet" href="{Leaflet}leaflet.css"><link rel="stylesheet" href="{Cluster}MarkerCluster.css"><link rel="stylesheet" href="/car.css">
        <div id="car">
         <div id="car-tabs" role="tablist" aria-label="Bil">
          <button id="car-map-tab" type="button" role="tab" aria-controls="car-map-panel" aria-selected="true">Kort</button>
          <button id="car-later-tab" type="button" role="tab" aria-controls="car-later-panel" aria-selected="false" tabindex="-1">Kørebog</button>
          <button id="car-places-tab" type="button" role="tab" aria-controls="car-places-panel" aria-selected="false" tabindex="-1">Kendte steder</button>
         </div>
         <div id="car-map-panel" role="tabpanel" aria-labelledby="car-map-tab">
          <div id="car-map-box">
           <div id="car-map" role="region" aria-label="Kort"></div>
           <div id="car-search" role="search">
            <div id="car-field">
             <input id="car-q" type="text" role="combobox" aria-label="Søg på kortet" placeholder="Søg på kortet" autocomplete="off" spellcheck="false" enterkeyhint="search" aria-autocomplete="list" aria-expanded="false" aria-controls="car-suggest" maxlength="200">
             <button id="car-clear" type="button" aria-label="Ryd søgning" title="Ryd søgning" hidden>×</button>
             <button id="car-go" type="button" aria-label="Søg" title="Søg"><svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="10.5" cy="10.5" r="6.5"/><path d="M15.5 15.5L21 21"/></svg></button>
            </div>
            <ul id="car-suggest" role="listbox" aria-label="Forslag" hidden></ul>
           </div>
           <button id="car-area" type="button" hidden>Søg i dette område</button>
           <div id="car-menu">
            <button id="car-burger" type="button" aria-label="Vælg datasæt" title="Vælg datasæt" aria-expanded="false" aria-controls="car-sets">☰</button>
            <fieldset id="car-sets" hidden>
             <legend>Datasæt</legend>
             <label><input type="checkbox" id="car-own"><span>Min bil<br><small id="car-own-note"></small></span></label>
             <label><input type="checkbox" id="car-clever"><span>Clever ladepunkter<br><small id="car-count"></small></span></label>
             <ul><li>Clever</li><li class="partner">Partner</li></ul>
             <label><input type="checkbox" id="car-mcdonalds"><span>McDonald’s<br><small id="car-mcdonalds-count"></small></span></label>
             <ul><li class="burger">Restaurant</li></ul>
            </fieldset>
           </div>
           <div id="car-status" role="status"></div>
          </div>
         </div>
         <div id="car-later-panel" role="tabpanel" aria-labelledby="car-later-tab" hidden>
          <div id="log-car">
           <img id="log-picture" src="/bil/bil.png" alt="Volvo XC40 Recharge, hvid" width="900" height="314">
           <dl id="log-status" role="group" aria-label="Bilens status">
            <div><dt>Ladestand</dt><dd><span id="log-charge">64 %</span><meter id="log-meter" min="0" max="100" low="20" high="50" optimum="90" value="64" aria-hidden="true"></meter><small>Opdigtet tal, indtil bilen er koblet på</small></dd></div>
            <div><dt>Position</dt><dd><span id="log-position"></span><small id="log-updated"></small></dd></div>
           </dl>
          </div>
          <div id="log-actions"><button type="button" id="log-new">Ny tur</button></div>
          <div class="ledger" id="log-filter">
           <div class="filter-head">
            <h2><button type="button" id="log-toggle" class="filter-toggle" aria-expanded="false" aria-controls="log-filter-body">Søg og filtrér</button></h2>
            <small id="log-active" class="filter-summary" role="status"></small>
           </div>
           <small id="log-summary" role="status"></small>
           <div id="log-filter-body" class="filter-body" hidden>
            <div class="ranges">
             <label>Fra dato<input type="date" id="log-from"></label>
             <label>Til dato<input type="date" id="log-to"></label>
            </div>
            <button type="button" id="log-reset">Nulstil filtre</button>
           </div>
          </div>
          <div class="ledger listbox" id="log-list" role="region" aria-label="Turliste" tabindex="0">
           <table id="log-trips" aria-label="Ture">
            <thead><tr><th scope="col">Fra sted</th><th scope="col">Fra tidspunkt</th><th scope="col">Til sted</th><th scope="col">Til tidspunkt</th><th scope="col">Varighed</th><th scope="col" class="number">Afstand (km)</th><th scope="col"><span class="log-hidden">Slet</span></th></tr></thead>
            <tbody></tbody>
           </table>
          </div>
          <dialog id="trip-dialog" aria-labelledby="trip-title">
           <h2 id="trip-title">Ny tur</h2>
           <form id="trip-form" novalidate>
            <label>Fra sted<input name="from" required maxlength="200" placeholder="Vejnavn 1, 0000 By"></label>
            <label>Fra tidspunkt<input name="start" type="datetime-local" required></label>
            <label>Til sted<input name="to" required maxlength="200" placeholder="Vejnavn 1, 0000 By"></label>
            <label>Til tidspunkt<input name="end" type="datetime-local" required></label>
            <p>Varighed (hh:mm): <output id="trip-duration">—</output></p>
            <label>Afstand (km)<input name="km" type="number" min="0.1" max="3000" step="0.1" required inputmode="decimal"></label>
            <p id="trip-error" role="alert"></p>
            <div class="dialog-buttons"><button type="button" id="trip-cancel">Annuller</button><button type="submit" class="primary" id="trip-save">Gem</button></div>
           </form>
          </dialog>
          <dialog id="trip-info" aria-labelledby="trip-info-title">
           <h2 id="trip-info-title"></h2>
           <div id="trip-info-body"></div>
           <div class="dialog-buttons"><button type="button" id="trip-info-close">Luk</button></div>
          </dialog>
          <dialog id="trip-delete" aria-labelledby="trip-delete-title">
           <h2 id="trip-delete-title">Er du sikker på du vil slette turen?</h2>
           <div class="dialog-buttons"><button type="button" id="trip-keep">Annuller</button><button type="button" class="danger" id="trip-remove">Slet</button></div>
          </dialog>
         </div>
         <div id="car-places-panel" role="tabpanel" aria-labelledby="car-places-tab" hidden>
          <div id="place-map"></div>
          <div id="place-draft" role="region" aria-label="Sted på kortet" hidden>
           <h2 id="place-draft-title">Nyt sted på kortet</h2>
           <p>Tryk på kortet der, hvor midten skal være. Træk i den yderste prik for størrelsen og i den midterste for at flytte.</p>
          </div>
          <div id="place-actions"><small id="place-applied" role="status"></small><button type="button" id="place-apply">Anvend på tidligere ture</button><button type="button" id="place-draw">Tegn på kortet</button><button type="button" id="place-new">Nyt sted</button></div>
          <div class="ledger listbox" id="place-list" role="region" aria-label="Stedliste" tabindex="0">
           <table aria-label="Kendte steder">
            <thead><tr><th scope="col">Vist navn</th><th scope="col">Adresse</th><th scope="col" class="number">Diameter (m)</th><th scope="col"><span class="log-hidden">Handlinger</span></th></tr></thead>
            <tbody></tbody>
           </table>
           <p id="place-empty" hidden>Ingen kendte steder endnu.</p>
          </div>
          <dialog id="place-dialog" aria-labelledby="place-title">
           <h2 id="place-title">Nyt sted</h2>
           <form id="place-form" novalidate>
            <label>Vist navn<input name="label" required maxlength="60" placeholder="Hjem"></label>
            <div class="two"><label>Vej<input name="street" maxlength="100" placeholder="Vejnavn"></label><label>Husnummer<input name="number" maxlength="10"></label></div>
            <div class="two"><label>By<input name="city" maxlength="60"></label><label>Postnummer<input name="zip" maxlength="10" inputmode="numeric"></label></div>
            <label>Diameter (m)<input name="diameter" type="number" min="10" max="5000" step="1" inputmode="numeric"></label>
            <p id="place-error" role="alert"></p>
            <div class="dialog-buttons"><button type="button" id="place-onmap" hidden>Placér på kortet</button><button type="button" id="place-cancel">Annuller</button><button type="submit" class="primary" id="place-save">Gem</button></div>
           </form>
          </dialog>
          <dialog id="place-apply-dialog" aria-labelledby="place-apply-text">
           <h2 id="place-apply-text"></h2>
           <div class="dialog-buttons"><button type="button" id="place-apply-no">Annuller</button><button type="button" class="primary" id="place-apply-yes">Anvend</button></div>
          </dialog>
          <dialog id="place-delete" aria-labelledby="place-delete-title">
           <h2 id="place-delete-title">Er du sikker på du vil slette stedet?</h2>
           <div class="dialog-buttons"><button type="button" id="place-keep">Annuller</button><button type="button" class="danger" id="place-remove">Slet</button></div>
          </dialog>
         </div>
        </div>
        <script src="{Leaflet}leaflet.js" defer></script><script src="{Cluster}leaflet.markercluster.js" defer></script><script src="/car.js" defer></script><script src="/car-log.js" defer></script>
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
        app.MapGet("/bil/restauranter", async (IDbContextFactory<AlfredDb> factory, CancellationToken ct) =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            var restaurants = await db.Restaurants.AsNoTracking().Where(r => r.Latitude != null).ToListAsync(ct);
            return Results.Json(restaurants.Select(r => new
            {
                name = r.Name,
                lat = r.Latitude,
                lng = r.Longitude,
                address = r.Address,
                hours = OpeningHours.Danish(r.OpeningHours),
                services = r.Services.Split(',', StringSplitOptions.RemoveEmptyEntries),
                phone = r.Phone ?? ""
            }));
        });
        var search = app.Services.GetService<PlaceSearch>() ?? PlaceSearch.Create(app.Configuration);
        // A post, so the search text is not part of any address and thereby of no access log.
        app.MapPost("/bil/soeg", async (HttpContext context, CancellationToken ct) =>
        {
            PlaceQuery? query = null;
            try { query = await context.Request.ReadFromJsonAsync<PlaceQuery>(ct); }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { }
            if (query == null || !PlaceSearch.Valid(query)) return Results.StatusCode(StatusCodes.Status400BadRequest);
            var (answer, status) = await search.Ask(query, ct);
            return answer == null ? Results.StatusCode(status) : Results.Bytes(answer, "application/json");
        });
        app.MapTrips(search);
        File(app, "/car.js", "car.js", "text/javascript");
        File(app, "/car-log.js", "car-log.js", "text/javascript");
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
