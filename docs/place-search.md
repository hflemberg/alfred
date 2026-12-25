# Search on the Bil map

The browser asks the app (`POST /bil/soeg`), and the app asks the search service. The service therefore never sees the owner's IP address or browser. The request is a post, so the search text is in no address and no access log. The app logs no search text.

## Service

The default is [Photon](https://photon.komoot.io) by komoot, built on OpenStreetMap. It allows search while typing under fair use, gives no uptime guarantee and returns at most 50 places. `Search__Url` points the app at another server that answers like Photon, for example a self-hosted one.

It receives the typed text (also while typing, from three characters), the map's centre and zoom, the visible area for area searches, and the app server's address.

## Fair use

- The page waits 400 ms after the last key and cancels the earlier request.
- The app remembers up to 200 answers for an hour, in memory only.
- It sends at most two questions a second over time, with a burst of ten and ten waiting. Beyond that the page says that the search does not answer.

## Limits compared with Google Maps

Partial addresses give weak suggestions, spelling mistakes are only partly forgiven, house numbers are sometimes missed, and results have no opening hours, reviews or routes.

## Other services considered

Nominatim forbids autocomplete, public Overpass advises against use as an app backend, and DAWA's autocomplete refused unauthenticated requests.
