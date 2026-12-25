"""CSV of McDonald's restaurants in Denmark from open data (not from mcdonalds.com).

Master list, names and addresses: Foedevarestyrelsen smiley data (pub.fvst.dk).
Coordinates, phone, opening hours, services: OpenStreetMap (ODbL, (c) OpenStreetMap contributors).
Run: python mcdonalds_dk.py   (standard library only)
"""
import csv, json, re, time, urllib.parse, urllib.request
import xml.etree.ElementTree as ET
from datetime import date
from pathlib import Path

AGENT = {"User-Agent": "research-script/1.0"}
SMILEY = "https://pub.fvst.dk/publikationer/Smileydata.xml"
OVERPASS = "https://overpass-api.de/api/interpreter"
NOMINATIM = "https://nominatim.openstreetmap.org/search"
QUERY = ('[out:json][timeout:120];area["ISO3166-1"="DK"][admin_level=2]->.dk;'
         'nwr["brand:wikidata"="Q38076"]["amenity"="fast_food"](area.dk);out center tags;')
# OSM element id -> smiley ID, for entries whose OSM reference tags are missing or wrong
# (checked by hand 2026-12-25).
MANUAL = {1203063878: "1358283",   # Risingsvej, Odense (OSM carries Aarup's numbers)
          14501215280: "1603402"}  # Hadsten, inferred from location (OSM has no reference)


def get(url, data=None):
    with urllib.request.urlopen(urllib.request.Request(url, data, AGENT), timeout=300) as r:
        return r.read()


def smiley():
    rows = ({c.tag: (c.text or "").strip() for c in r} for r in ET.fromstring(get(SMILEY)))
    return {r["ID_nummer"]: r for r in rows
            if re.match(r"mc ?donald", r.get("Virksomhed", ""), re.I)
            and not r.get("Smileybranche", "").startswith("K\u00e6dekontrol")}


def match(register, elements):
    found, taken = {}, set()

    def assign(rid, e):
        if rid in register and rid not in found and e["id"] not in taken:
            found[rid] = e
            taken.add(e["id"])

    for e in elements:
        if e["id"] in MANUAL:
            assign(MANUAL[e["id"]], e)
    for e in elements:
        assign(e["tags"].get("fvst:navnelbnr"), e)
    for e in elements:  # fall back to P-number when it points at exactly one restaurant
        p = e["tags"].get("ref:DK:cvr:pnummer")
        hits = [i for i, r in register.items() if p and r.get("P_nummer") == p]
        if len(hits) == 1:
            assign(hits[0], e)
    return found, [e for e in elements if e["id"] not in taken]


def geocode(row):
    time.sleep(1.1)  # Nominatim usage policy: at most 1 request per second
    q = urllib.parse.urlencode({"street": row["Adresse"], "postalcode": row["Postnummer"],
                                "country": "Denmark", "format": "json", "limit": 1})
    hits = json.loads(get(f"{NOMINATIM}?{q}"))
    return (float(hits[0]["lat"]), float(hits[0]["lon"])) if hits else (None, None)


def yesno(value):
    return {"yes": "Ja", "no": "Nej", "only": "Ja"}.get(value, value or "")


def phone(tags):
    digits = re.sub(r"\D", "", (tags.get("phone") or tags.get("contact:phone") or "").split(";")[0])
    digits = digits[-8:]
    return " ".join(digits[i:i + 2] for i in range(0, 8, 2)) if len(digits) == 8 else ""


def main():
    register = smiley()
    elements = json.loads(get(OVERPASS, urllib.parse.urlencode({"data": QUERY}).encode()))["elements"]
    found, unmatched = match(register, elements)
    rows = []
    for rid, r in register.items():
        e = found.get(rid)
        t = e["tags"] if e else {}
        if e:
            pos = e.get("center", e)
            lat, lon, source = pos["lat"], pos["lon"], "OpenStreetMap"
        else:
            lat, lon = geocode(r)
            source = "Adresseopslag (Nominatim)" if lat else ""
        num = lambda v: "" if v is None else f"{v:.6f}".replace(".", ",")
        rows.append({
            "Navn": r["Virksomhed"], "Gade": r.get("Adresse", ""), "Postnr": r.get("Postnummer", ""),
            "By": r.get("By", ""), "Breddegrad": num(lat), "Laengdegrad": num(lon),
            "Telefon": phone(t), "Aabningstider": t.get("opening_hours", ""),
            "McDrive": yesno(t.get("drive_through")), "Takeaway": yesno(t.get("takeaway")),
            "Levering": yesno(t.get("delivery")), "Wifi": "Ja" if t.get("internet_access") == "wlan" else "",
            "Indendoers": yesno(t.get("indoor_seating")), "Udendoers": yesno(t.get("outdoor_seating")),
            "Koerestol": {"limited": "Delvist"}.get(t.get("wheelchair"), yesno(t.get("wheelchair"))),
            "Koordinatkilde": source, "P-nummer": r.get("P_nummer", ""), "Smiley-URL": r.get("URL", ""),
        })
    rows.sort(key=lambda x: (x["Postnr"], x["Navn"]))
    out = Path(__file__).with_name(f"mcdonalds_dk_{date.today():%Y-%m-%d}.csv")
    with out.open("w", newline="", encoding="utf-8-sig") as f:
        w = csv.DictWriter(f, rows[0].keys(), delimiter=";")
        w.writeheader()
        w.writerows(rows)
    print(f"{len(rows)} restaurants -> {out}")
    for col in rows[0]:
        print(f"  {col}: {sum(1 for x in rows if x[col])} filled")
    for e in unmatched:
        print("In OSM but not in the register (check):", e["type"], e["id"], e["tags"].get("branch", ""))


if __name__ == "__main__":
    main()
