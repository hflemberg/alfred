"""Export the charge point locations on https://clever.dk/ladekort/ to CSV.

Uses the public endpoints the map page itself calls (no login, no key).
Run:  python clever_chargers.py [--output PATH]
      The default is clever_chargers.csv next to the script. The data is not committed.
Strategy, terms and limitations: docs/charge-points.md
Python 3.8+, standard library only. About a dozen requests, one per second.
"""
import argparse, collections, csv, gzip, json, pathlib, time, urllib.request

API = "https://clever.dk/api/v2/chargers/"
# The partner networks selected in the map URL. Clever itself is always shown.
OPERATORS = "ALL,APC,BYH,EDF,EVI,EWI,IOY,PGO,STE,UFC".split(",")
INCLUDE_PLANNED = False  # the map hides planned locations unless asked for
SPEEDS = ["Standard", "Fast", "Rapid"]
PLUGS = ["CCS", "CHAdeMO", "Type2"]


def get(path):
    # Ask for gzip: without it the large location list has come back corrupted
    # from the site's CDN (and the download is ten times the size).
    request = urllib.request.Request(API + path, headers={
        "User-Agent": "charger-csv-export", "Accept-Encoding": "gzip"})
    with urllib.request.urlopen(request, timeout=120) as response:
        body = response.read()
        if response.headers.get("Content-Encoding") == "gzip":
            body = gzip.decompress(body)
    time.sleep(1)
    return json.loads(body)


def geohash3(lat, lng):
    """The 3-character geohash (map tile of about 1.4 x 1.4 degrees) of a point."""
    spans, value, bits = [[-180.0, 180.0], [-90.0, 90.0]], (lng, lat), []
    for i in range(15):
        span = spans[i % 2]
        middle = sum(span) / 2
        upper = value[i % 2] >= middle
        bits.append(upper)
        span[0 if upper else 1] = middle
    return "".join("0123456789bcdefghjkmnpqrstuvwxyz"[int("".join(
        "1" if b else "0" for b in bits[i:i + 5]), 2)] for i in (0, 5, 10))


def denmark_tiles():
    return {geohash3(54.4 + a * 0.5, 7.9 + o * 0.5) for a in range(8) for o in range(16)}


def number(value):
    """Decimal comma, so Danish Excel reads the value as a number."""
    return "" if value is None else str(value).replace(".", ",")


def joined(values, order):
    present = {v.lower() for v in values if v}
    return ", ".join(o for o in order if o.lower() in present)


def make_row(loc, code, name, group, address, items, max_power):
    """items: (speed, plug type, connector count)"""
    row = {
        "name": loc.get("name", ""),
        "street": address.get("address", ""),
        "postal_code": address.get("postalCode", ""),
        "city": address.get("city", ""),
        "country": address.get("countryCode", ""),
        "latitude": number(loc["coordinates"]["lat"]),
        "longitude": number(loc["coordinates"]["lng"]),
        "operator_code": code,
        "operator_name": name,
        "network": group,
        "status": loc.get("state", ""),
        "charger_types": joined((i[0] for i in items), SPEEDS),
        "plug_types": joined((i[1] for i in items), PLUGS),
        "connectors_total": sum(i[2] for i in items),
    }
    for kind, index, values in (("speed", 0, SPEEDS), ("plug", 1, PLUGS)):
        for value in values:
            row[f"connectors_{value.lower()}"] = sum(
                i[2] for i in items if i[index].lower() == value.lower())
    row["max_power_kw"] = number(max_power)
    row["location_id"] = loc["locationId"]
    return row


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--output", type=pathlib.Path,
                        default=pathlib.Path(__file__).with_name("clever_chargers.csv"),
                        help="CSV file to write")
    out = parser.parse_args().output

    names = {a["referenceId"]: a["displayName"] for a in get("roaming-agreements")}
    rows = []

    # Clever's own locations: one request, with addresses and power.
    for loc in get("locations").values():
        connectors = [c for e in loc["evses"].values() for c in e["connectors"].values()]
        rows.append(make_row(
            loc, "CLE", "Clever", "Clever", loc.get("address") or {},
            [(c["speed"], c["plugType"], 1) for c in connectors],
            max((c["maxPowerKw"] for c in connectors if c.get("maxPowerKw") is not None), default=None)))

    # Partner locations: the map loads them per geohash tile. Ask for every tile
    # over Denmark, plus any other tile where the cluster overview places a
    # selected partner. (The overview alone misses some Danish tiles.)
    clusters = get("clusters")
    wanted = {o.lower() for o in OPERATORS}
    expected = collections.Counter()
    tiles = denmark_tiles()
    for cluster in clusters:
        for part in cluster["evseBreakdown"]:
            if cluster["clusterType"] == "Partner" and part.get("operator") in wanted:
                expected[part["operator"].upper()] += part["count"]
                tiles.add(cluster["geohash"][:3])
    partners = {}
    for tile in sorted(tiles):
        for loc in get("locations-by-area/" + tile):
            if loc.get("origin") != "Clever" and loc.get("operator") in OPERATORS:
                partners[loc["locationId"]] = loc
    found = collections.Counter()
    for loc in partners.values():
        code = loc["operator"]
        items = [(p["speed"], p["plugType"], p["count"]) for p in loc["evseBreakdown"]]
        found[code] += sum(i[2] for i in items)
        rows.append(make_row(loc, code, names.get(code, code), "Partner", {}, items, None))

    if not INCLUDE_PLANNED:
        rows = [r for r in rows if r["status"] != "Planned"]
    rows.sort(key=lambda r: (r["network"] != "Clever", r["operator_code"], r["name"].lower()))

    with out.open("w", encoding="utf-8-sig", newline="") as handle:
        writer = csv.DictWriter(handle, fieldnames=list(rows[0]), delimiter=";")
        writer.writeheader()
        writer.writerows(rows)

    print(f"{len(rows)} locations -> {out}")
    print("operator  locations  standard  fast  rapid  connectors  (partner overview count)")
    for code in sorted({r["operator_code"] for r in rows}):
        own = [r for r in rows if r["operator_code"] == code]
        by_type = [sum(1 for r in own if r[f"connectors_{s.lower()}"]) for s in SPEEDS]
        print(f"{code:8}{len(own):11}{by_type[0]:10}{by_type[1]:6}{by_type[2]:7}"
              f"{sum(r['connectors_total'] for r in own):12}  {expected.get(code, '')}")
    missing = [o for o in OPERATORS if o not in found]
    if missing:
        print("No locations found for:", ", ".join(missing))


if __name__ == "__main__":
    main()
