# McDonald's restaurants

The McDonald's dataset on the Bil map. McDonald's own website blocks automated access and is never used.

`tools/mcdonalds-restaurants/mcdonalds_dk.py` makes a CSV of the same restaurants (standard Python only). The CSV is not committed. The app's job does the same selection and matching in C#.

## Sources

| Source | Gives | Terms |
| --- | --- | --- |
| [Fødevarestyrelsen smiley data](https://pub.fvst.dk/publikationer/Smileydata.xml) | Which restaurants exist, name and address | Public data |
| [Overpass](https://overpass-api.de/api/interpreter) (OpenStreetMap, `brand:wikidata=Q38076`) | Position, opening hours, phone, services | ODbL, © OpenStreetMap contributors |
| [Nominatim](https://nominatim.openstreetmap.org/) | Position of the few restaurants the map lacks | [Usage policy](https://operations.osmfoundation.org/policies/nominatim/) |

The map credits Fødevarestyrelsen and OpenStreetMap while the dataset is on.

## Selection and matching

- A register row counts when its name starts with "McDonald" or "Mc Donald" and its trade is not "Kædekontrol" (chain inspection).
- A map element is matched by hand-checked ids, then `fvst:navnelbnr`, then `ref:DK:cvr:pnummer` when exactly one restaurant has that number.
- An unmatched restaurant is looked up by street and postal code. The answer, also an empty one, is kept with the row and not asked again until the address changes. At most one lookup a second, at most 20 in a run, as `alfred-restaurants/1.0`. The owner chose to use Nominatim for this.
- Opening hours are stored as OpenStreetMap writes them and shown in Danish. Unusual forms are shown as written.

## In Alfred

The background job (`src/Alfred.Draft/Car`) keeps the table `Restaurant`; the page reads only the table.

- It fetches when first run against a database, then seven days after the last successful run. `RestaurantImport` holds the last attempt and success.
- The smiley file is about 60 MB. It is read row by row as it arrives, so it is never held in memory or written to disk, which suits the small App Service plan.
- The rows are replaced in one transaction.
- A run changes nothing when a source fails, the file is cut off, Overpass reports a partial answer, no restaurant is on the map, fewer than 80% of the stored restaurants (all, or those placed by the map) come back, or more than 20 lookups would be needed. It is tried again after six hours, or one hour while there is nothing to show. If the chain really shrinks that much, delete the rows in `Restaurant` and `RestaurantImport` and restart.
- `ChargePoints__Refresh=false` turns off this job too.

`dotnet run --project src/Car.Tests` covers the job with stand-ins for all three sources.

## Coverage

On 2026-12-25 the script found 123 restaurants, 122 placed by the map, 75 with opening hours and 19 with a phone number. Missing details show as "Ikke oplyst".
