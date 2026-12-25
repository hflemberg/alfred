# Charge point locations

Alfred's Bil page shows charge points on a map. The data comes from the map on <https://clever.dk/ladekort/>. Alfred fetches it itself ([in Alfred](#in-alfred)), and [the export script](../tools/clever-chargers/clever_chargers.py) writes the same selection to CSV. This page records how the source was found and what to know about it.

```powershell
python tools/clever-chargers/clever_chargers.py --output C:/temp/clever_chargers.csv
```

Python 3.8 or newer, standard library only. Without `--output` the file is written next to the script, where Git ignores it. Do not commit the data.

## Finding the source

The map page draws its pins from public JSON endpoints under `https://clever.dk/api/v2/chargers/`. They need no login and no key. The script calls the same ones, so it reads what a visitor's browser reads. No page is scraped.

| Endpoint | Gives |
| --- | --- |
| `locations` | All of Clever's own locations in one answer, with address, connectors and maximum power |
| `locations-by-area/{geohash}` | The locations in one map tile, used for partner networks |
| `roaming-agreements` | Display names for the partner codes |
| `clusters` | The map overview: counts per area and network |

## Coverage

1. Clever's own locations come from one `locations` request.
2. Partner locations are only served per tile (a three-character geohash, about 1.4 degrees square). The script asks for every tile over Denmark.
3. It also asks for any other tile where `clusters` places a selected partner. The overview alone is not enough, because it misses some Danish tiles.
4. A location is kept once, by its `locationId`.

A run on 2026-12-25 gave 5,431 locations: 3,684 Clever and 1,747 partner.

## Filters matched

The output follows the map as it was set up for the export. The partner networks are those selected in the map's address: `ALL`, `APC`, `BYH`, `EDF`, `EVI`, `EWI`, `IOY`, `PGO`, `STE` and `UFC`. Clever is always shown. Planned locations are left out, as the map hides them unless asked. The script prints locations and connectors per network, with the overview's count beside the partners, so a run can be checked.

## Request rate

A run makes a dozen or two requests, one at a time with a second's pause, and asks for gzip.

## Terms

`robots.txt` allows all. The pages read had no clause on scraping. The linked PDF documents and the privacy and cookie policies were not read. A missing clause is not permission. Ask Clever before republishing the data or using it commercially.

## A large list that arrives damaged

Seen on 2026-12-25: `locations` had grown past 8 MB, to 9.6 MB. The delivery network in front of it (Azure Front Door) does not compress objects that large, whatever the request asks, and fetches them in pieces of 8 MiB. The pieces can come from two versions of the answer, so the record on the boundary is broken or has parts missing and the whole answer is no longer JSON. Asking again, also with a new address, gave the same.

Both Alfred and the script then read the list record by record and take any Clever location that is lost from the map tiles, which list Clever's own too. Such a location has no address and no maximum power until a later run reads it whole. On that day one of 3,684 was affected.

## Limitations

- Partner rows have no address, country or maximum power. Only name and position say where they are.
- Partner connector counts are often higher than the map overview shows.
- The endpoints are undocumented and may change or disappear without notice.
- The export holds no free or occupied status.

## In Alfred

The app's background job (`src/Alfred.Draft/Car`) keeps the table `ChargePoint`, and the Bil page reads that table. It never asks clever.dk while a page is served.

- It fetches when the app first runs against a database, and then three days after the last successful run. `ChargePointImport` holds the last attempt and success, so restarts and deployments do not fetch more often.
- The rows are replaced in one transaction.
- A run that fails, or has fewer than 80% of the Clever or of the partner locations already stored, or none of either, changes nothing. It is tried again after six hours, or after one hour while there is nothing to show. A warning is logged with counts and the type of error only. If the source really shrinks that much, delete the rows in `ChargePoint` and `ChargePointImport` and restart the app.
- A run cut off by a shutdown is not counted and starts again at the next start.
- The setting `ChargePoints__Refresh=false` turns the job off. Test hosts use it or do not register the job. The local app with synthetic data has made-up points and never contacts clever.dk.

`dotnet run --project src/Car.Tests` covers the job against LocalDB with a stand-in for clever.dk.

## The map

Leaflet 1.9.4 and Leaflet.markercluster 1.5.3 are served by the app from `src/Alfred.Draft/Web/vendor`, with their licences (BSD-2 and MIT). Tiles come from `tile.openstreetmap.org` under the [tile usage policy](https://operations.osmfoundation.org/policies/tiles/): the map credits OpenStreetMap, only the tiles in view are asked for, the browser caches them as the server says, and they carry the site's address as `Referer`. The content security policy allows that host for images on `/bil` only. The browser therefore tells OpenStreetMap which parts of the map the owner looks at, and Alfred's address. Automated tests answer tile requests themselves.
