# Charge point locations

Alfred's Bil page is meant to show charge points on a map. The data comes from the map on <https://clever.dk/ladekort/>. [The export script](../tools/clever-chargers/clever_chargers.py) writes it to CSV. This page records how it was found and built, and what to know before Alfred relies on it.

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

A run makes about a dozen requests, one at a time with a second's pause, and asks for gzip.

## Terms

`robots.txt` allows all. The pages read had no clause on scraping. The linked PDF documents and the privacy and cookie policies were not read. A missing clause is not permission. Ask Clever before republishing the data or using it commercially.

## Limitations

- Partner rows have no address, country or maximum power. Only name and position say where they are.
- Partner connector counts are often higher than the map overview shows.
- The endpoints are undocumented and may change or disappear without notice.
- The large location list has arrived corrupted when fetched uncompressed. Keep asking for gzip.
- The export holds no free or occupied status.

## Planned use in Alfred

Not built yet. A background job is to fetch the locations about every three days and keep a database table up to date, and the Bil page is to read that table. A failed or implausibly small run must leave the table as it was. The page is only a mockup so far, in [the design](../design/index.html).
