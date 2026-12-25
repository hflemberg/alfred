# Kørebog-udkast 1

Kun mockup. Intet er bygget i appen. Alle ture, adresser og ladetal er opdigtede, og ture du selv taster gemmes kun i din browser.
Mockuppens dag er 19. december 2026.

## Siden

- Øverst: bilen, ladestand og position. Begge tages fra den seneste tur (ankomststed, og den seneste tur med ladestand).
- Perioden filtrerer på turens startdag, begge dage medregnet. Standard er den seneste måned.
- Tabellen viser nyeste tur øverst. På smalle skærme bliver hver tur til et lille felt.
- En tur uden adresser står i listen med "Afventer adresse".

## Manuel indtastning (midlertidig, fjernes når GPS'en kobles på)

"Ny tur" har fra og til sted (fritekst), fra og til tidspunkt med dato, afstand i km og valgfri ladestand ved ankomst.
Varigheden beregnes, også over midnat. Afstanden taster man selv: uden GPS-spor kan den ikke beregnes rigtigt.
Sletning kræver bekræftelse. En ny tur uden for perioden udvider perioden.

Mockuppen regner i lokal tid uden hensyn til sommertid. I appen skal tidspunkter gemmes i UTC.

## Omvendt geokodning (koordinat til adresse)

Mockuppen kalder ingen tjeneste.

[Nominatims brugspolitik](https://operations.osmfoundation.org/policies/nominatim/) for den offentlige server:

- højst 1 kald i sekundet for hele appen, egen User-Agent, synlig kreditering af OpenStreetMap, resultater skal caches;
- faste, tilbagevendende kørsler er højst 4 kald i minuttet, og appen skal kunne skifte tjeneste uden ny udgivelse;
- "Please do not submit personal data": koordinater for din bils ture er personoplysninger (en lokationshistorik);
- tjenester hvis primære funktion er geokodning, herunder sporing af køretøjer, skal køre deres egen server;
- er appen skrevet med en LLM, kræver brugen et bevidst, informeret valg af udvikleren, som selv står for at overholde reglerne.

Kvoten rækker rigeligt til en bils ture. Det er privatlivet og sporingsklausulen, der taler imod den offentlige Nominatim.

Forslag: omvendt opslag hos Photon (samme tjeneste som søgningen, adressen kan konfigureres), fra Alfreds server.
En prøve med et punkt i Høng gav den rigtige husnummeradresse. Photon har ingen garanti og beder om rimeligt forbrug.
Koordinaterne forlader stadig huset, men uden brugerens IP-adresse. Alternativet uden tredjepart er en egen
geokodningsserver, som ikke kan være på den nuværende App Service-plan.

DAWA er lukket (1. oktober 2026), og adresseopslag hos Dataforsyningen svarer 401 uden nøgle. Datafordeleren
kræver oprettelse, og dens omvendte opslag er ikke undersøgt nærmere.

Plan i appen:

- Turen gemmes straks med koordinater. Adresserne er tomme, indtil de er slået op.
- En kø i databasen: et baggrundsjob tager ét punkt ad gangen med pause imellem, stopper ved fejl eller afvisning og prøver
  igen senere med stigende ventetid.
- Cache efter koordinat afrundet til 4 decimaler (cirka 11 m), så hjem og arbejde kun slås op én gang.
- Kun koordinatet sendes. Intet logges. OpenStreetMap krediteres ved tabellen.

## Ladestand og position senere

- GPS-enheden: position og ture. Ladestand kun hvis enheden aflæser bilen.
- Volvo Cars API: Energy API (batteriniveau) og Location API (seneste position). Ifølge tredjepartskilder er de gratis,
  kræver en udviklerkonto og en app med OAuth-samtykke, testnøgler udløber efter cirka en time, og varig brug kræver
  udgivelse af appen. Volvos udviklerside afviste automatisk hentning, og der er ikke oprettet nogen konto, så
  vilkår, kvoter og om din bil er understøttet er ikke bekræftet.
  Kilder: [volvo-mcp](https://github.com/koen-seeuws/volvo-mcp), [apis.io](https://apis.io/providers/volvo-cars/).

## Bilbilledet

| | |
| --- | --- |
| Original | [Volvo XC40 Plus B4 AWD '23 (1).jpg](https://commons.wikimedia.org/wiki/File:Volvo_XC40_Plus_B4_AWD_%2723_(1).jpg), Wikimedia Commons |
| Fotograf | Oq10pass |
| Licens | CC0 1.0 (fri brug og bearbejdning, ingen kreditering krævet) |
| Ændringer | Baggrund fjernet (rembg), beskåret, skaleret til 640 px, gemt som WebP inde i `index.html` |

Bilen på billedet er ikke din: det er en B4 (mild hybrid) uden ladestik. Volvo og XC40 er Volvos varemærker.
