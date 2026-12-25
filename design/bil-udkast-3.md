# Bil-udkast 3: søgning og McDonald's

Godkendt af ejeren og bygget i appen. Dette er udkastets beskrivelse.

## Søgefeltet

Feltet ligger til venstre for datasætmenuen.

- Forslag, mens man skriver (fra 3 tegn, 400 ms efter sidste tast). Piletaster, Enter og Escape virker.
- En adresse flytter kortet derhen og sætter en markør.
- Et navn (fx "Elgiganten") viser alle træf i kortudsnittet. Er der ingen, vises de tre nærmeste.
- Kategoriord fra en fast dansk liste (fx "apotek") viser stedtypen i udsnittet.
- "Søg i dette område" kommer frem, når kortet er flyttet eller zoomet.
- Krydset rydder søgningen.
- Sættes der flueben ved et datasæt uden punkter i udsnittet, vises de nærmeste. Efter en adressesøgning
  tilbyder statuslinjen det samme ("Vis de nærmeste").

Mockuppen søger rigtigt. Testene bruger en efterligning af tjenesten og opdigtede steder.

## Søgetjeneste

| Tjeneste | Valg | Begrundelse |
|---|---|---|
| Photon (photon.komoot.io) | Bruges | Tillader søgning under indtastning ved rimeligt forbrug. |
| Nominatim | Fravalgt | Forbyder autofuldførelse, højst 1 kald i sekundet, og kræver et bevidst valg af udvikleren, når appen er bygget med en LLM. |
| Overpass (offentlig server) | Fravalgt | Frarådes som backend for en app. |
| DAWA autocomplete | Fravalgt | Svarede 401 ved prøven. |

Photons grænser: ingen garanti for oppetid, stort forbrug bliver droslet, højst 50 træf pr. kald.
Til mere end lejlighedsvis brug bør man selv hoste Photon.

Det sendes til Photon: den indtastede tekst (også under indtastning), kortets midte og zoom,
kortudsnittet ved områdesøgning, samt det browseren altid sender (IP-adresse og afsenderside).

I appen går søgningen gennem Alfreds server, så tjenesten ikke ser brugerens IP-adresse. Se [docs/place-search.md](../docs/place-search.md).

## Forskelle fra Google Maps

- Ufuldstændige adresser giver svage forslag: "Mågevej 5 Hø" viser andre byers Mågevej 5, ikke Høng.
  Den fulde adresse rammer rigtigt.
- "Rådhuspladsen 1 København" går til pladsen, ikke til husnummeret.
- Stavefejl tåles kun delvist: "Elgigantn" går til én butik i stedet for at vise alle.
- Højst 50 træf, så kæder over hele landet kræver, at man zoomer ind.
- Et udsnit med Sverige giver også svenske butikker.
- Ingen åbningstider, telefon, anmeldelser, billeder eller ruter i træffene.
- Dækningen afhænger af OpenStreetMap. Kategoriord virker kun for den faste liste.

## McDonald's

Mockuppen har opdigtede restauranter. Appens rigtige data er beskrevet i [docs/restaurants.md](../docs/restaurants.md).
