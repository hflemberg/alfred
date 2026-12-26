# UC-06 · Bil

## Find a charge point

Open Bil. The Kort tab shows a map. Switch on Clever ladepunkter in the menu in its upper right corner; the choice is remembered in the browser. Zoom in on a cluster and select a pin to see address (or "Adresse ikke oplyst"), provider, charger types with their number of connectors, plugs and maximum power. No free or occupied status is shown. The data is at most a few days old, see [charge points](../charge-points.md). "Min bil" in the same menu shows the car where the latest trip ended.

## Log trips and known places

Kørebog lists trips typed by hand until a GPS unit is connected. Kendte steder holds places with a display name and a circle on the map; a trip that starts or ends inside one is recorded there, and keeps the actual address too. The charge level shown is a made-up fixed number. The behaviour is that of [Kørebog-udkast 8](../../design/korebog-udkast-8.md), and [how addresses are looked up](../place-search.md) applies.

## Review the latest drive

Open Bil and compare the latest drive with Denne uge.

## Mockup acceptance criteria

- [ ] The illustration shows Lyngby to Østerbro, 14,2 km in 26 minutes.
- [ ] The weekly summary shows eight trips totaling 112,6 km and 3 hours 21 minutes.

## Exceptions

If GPS points are missing, a future view should flag an incomplete route and avoid inventing a path.

## Scope and future integration

The drive card on I dag is a placeholder without data. The mockup route is illustrative. Device ingestion, trip boundaries and location retention need agreement.
