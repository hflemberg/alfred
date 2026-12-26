# Kørebog-udkast 8

Mockup, godkendt af ejeren og bygget i appen. I appen gemmes ture og steder i databasen, matching og adresseopslag sker på serveren, og bilbilledet leveres uden om git (se [preview](../docs/preview.md)). Alle ture, adresser og ladetal er opdigtede, og ture du selv taster gemmes kun i din browser.
Mockuppens dag er 19. december 2026.

## Bilen

Ren elbil (ikke plug-in-hybrid) med det lille batteri, cirka 300 km på en opladning, og forhjulstræk.

Det passer på XC40 Recharge med én motor, modelår 2023 ("Recharge Pure Electric", solgt februar 2022 til april 2023):
forhjulstræk, 170 kW, 67 kWh til rådighed (69 kWh i alt), cirka 330 km reel rækkevidde
([ev-database](https://ev-database.org/car/1592/Volvo-XC40-Recharge-Pure-Electric)). Efterfølgeren med én motor,
modelår 2024, har baghjulstræk ([ev-database](https://ev-database.org/car/1796/Volvo-XC40-Recharge-Single-Motor)).
Tallene er tredjepartstal og ikke bekræftet hos Volvo.

## Siden

- Øverst: bilen, ladestand og position. Positionen er ankomststedet for den seneste tur.
- "Søg og filtrér" er en boks for sig, lukket fra start, som på bank og kvitteringer. Perioden filtrerer på turens
  startdag, begge dage medregnet. Standard er den seneste måned.
- Turene vises i samme boks og udseende som kvitteringerne, men som en tabel med overskrifter og en kolonne til hver
  værdi: Fra sted, Fra tidspunkt, Til sted, Til tidspunkt, Varighed (hh:mm), Afstand (km) og Slet. Én linje pr. tur.
  Overskrifterne er fede og mørke på en blå baggrund uden streg under; alle værdier, også stederne, står i normal skrift.
  Tidspunkter har dato og klokkeslæt. Hver anden række er farvet. Nyeste tur øverst.
- På smalle skærme ruller tabellen vandret. Siden gør ikke.
- En tur uden adresser står i listen med "Afventer adresse".

## Ladestand i mockuppen

Ladestanden tastes ikke på turen. Uden GPS-enhed eller Volvos API er der ingen kilde, så mockuppen viser et fast,
opdigtet tal (64 %) og siger det. Besluttet af ejeren: tallet bliver stående.

## Min bil på kortet (fanen Kort)

"Min bil" i ☰-menuen er et datasæt med ét punkt: ankomststedet for den seneste tur, vist med et lille billede af
bilen. Et klik (eller Enter) på bilen centrerer den og zoomer ind på kvarteret omkring den (zoom 15), uden at zoome
ud fra et tættere udsnit, og viser adresse og ankomsttid. Valget huskes i browseren. Markøren flytter sig, når ture oprettes eller slettes (også i en anden fane).

En indtastet tur har kun adresser. De slås op hos Photon (samme tjeneste som søgningen), når turen oprettes, og
svaret gemmes i browseren. Kun adressen sendes. Photon gætter: en forkert stavet adresse kan give et forkert sted, og
findes adressen ikke, vises ingen bil, og kortet siger det. De opdigtede ture har faste, opdigtede positioner. I appen
går opslaget gennem Alfreds server med cache.

## Manuel indtastning (midlertidig, fjernes når GPS'en kobles på)

"Ny tur" har fra og til sted (fritekst), fra og til tidspunkt med dato og afstand i km.
Varigheden beregnes, også over midnat. Afstanden taster man selv: uden GPS-spor kan den ikke beregnes rigtigt.
Sletning spørger "Er du sikker på du vil slette turen?". En ny tur uden for perioden udvider perioden.

Mockuppen regner i lokal tid uden hensyn til sommertid. I appen skal tidspunkter gemmes i UTC.

## Faner

Kort (før "Lokationer"), Kørebog og Kendte steder. `#bil` og `#korebog` virker som før.

## Kendte steder

Steder man ofte kører til (hjem, arbejde, indkøb, svømmehal, mor, far). Formålet: starter eller slutter bilen ved et
af dem, skal turen registreres dér og ikke hos naboen eller på vejen uden husnummer.

Hvert sted har ét navn, **Vist navn** (påkrævet), en adresse, et midtpunkt og en diameter i meter. Vist navn er det,
turlisten viser.

**Fanen:** det samme kort som under Kort, med samme søgning, over en tabel. Hver cirkel har sin rigtige størrelse og
sit Vist navn. Fanen viser hverken datasæt eller bilen; Kort beholder sit eget udsnit. Et tryk på en række viser
stedet på kortet.

Knapperne "Anvend på tidligere ture", "Tegn på kortet" og "Nyt sted" står mellem kortet og tabellen.

**Tegn på kortet:** først efter knappen vælger et klik eller tryk midten, så almindelig panorering intet gør. Er man
zoomet længere ud end zoom 15, zoomer det første tryk kun ind. Cirklen starter på 100 m. Den yderste prik trækkes for
størrelsen, den midterste for at flytte; diameteren kan også tastes. Formularen står under kortet. Adressen foreslås
ud fra punktet og kan rettes; felter man selv har skrevet i, overskrives ikke.

**Nyt sted:** Vist navn, Vej, Husnummer, Postnummer, By og Diameter (100 m). Adressen slås op; kun et svar med samme
husnummer (og postnummer) godtages. Ellers siger formularen det og tilbyder "Placér på kortet".

**Ret** åbner samme formular. Koordinaterne slås kun op igen, hvis adressen ændres. "Flyt på kortet" flytter cirklen.
**Slet** spørger kun "Er du sikker på du vil slette stedet?".

## Ture og kendte steder

- Hver ende af en tur har den **faktiske** position (indtastet eller målt) og den **registrerede**: det kendte sted,
  hvis punktet ligger inden for dets cirkel (på kanten tæller med), ellers det faktiske. Ligger punktet i flere
  cirkler, vinder det nærmeste midtpunkt.
- Fra sted og Til sted viser det registrerede. Et tryk på rækken (eller på stedet med tastaturet) viser begge med
  koordinater.
- Der matches, når turen oprettes. Senere rettelser og sletninger ændrer ikke af sig selv gamle ture; navn, adresse og
  midtpunkt er kopieret ind på turen.
- Kendes koordinaterne ikke endnu, gemmes turen alligevel. De slås op senere (næste besøg, eller når forbindelsen
  vender tilbage) og matches mod stederne, som de var, da turen blev oprettet.
- "Min bil" og positionen på kortet er altid den faktiske. Øverst i Kørebogen står det registrerede sted og derunder
  den faktiske adresse.

## Anvend på tidligere ture

Besluttet af ejeren. Knappen matcher alle ture mod de kendte steder, som de er nu (nærmeste midtpunkt vinder). Kun det
registrerede sted ændres, også tilbage til det faktiske, hvor intet sted længere dækker punktet. Faktiske adresser og
koordinater ændres aldrig.

- Først vises, hvor mange ture der ændres, og man bekræfter. Ændres ingen, står der blot "Ingen ture ændres.".
- "Anvend" i bekræftelsen viser en spinner, mens den kører.
- Ture, der venter på koordinater, tælles ikke med, men matches derefter mod stederne, som de var ved "Anvend".
  Uden "Anvend" matches de fortsat mod stederne, da turen blev oprettet.
- Alle ture matches, ikke kun dem i Kørebogens valgte periode. Der er ingen fortryd.

## Valg der kan ændres, og uklarheder

- Teksten "a certain diameter": grænserne 10 til 5000 m og forslaget 100 m er valgt her.
- "Faktisk position" er for indtastede ture kun et opslag af den indtastede adresse. Den er ikke mere præcis end
  Photons svar, og et opslag uden husnummer kan ramme en anden cirkel. Med GPS-enheden er den målt.
- En adresse, der ikke findes, matches ikke mod noget sted, selv om teksten ligner stedets adresse.
- I appen skal koordinater for hjem og familie behandles som personoplysninger. Mockuppen gemmer dem i browseren og
  sender punktet til Photon, når en adresse foreslås, og adressen, når den slås op.

## Prøv det

Seks opdigtede steder ligger samlet omkring det opdigtede hjem. Turen 18. dec. 23:40 startede faktisk på
Prøvebakken 5, inden for cirklen "Fars hus" (Prøvebakken 3), og står derfor som "Fars hus".

Mockuppen har skiftet lagernøgler; ture, man har tastet i tidligere udkast, vises ikke længere.

## Omvendt geokodning (koordinat til adresse)

Mockuppen kalder Photon direkte fra browseren for at finde en indtastet adresses position og for at foreslå en adresse til
et punkt på kortet.

Besluttet af ejeren ("If it works and is free, then yes"): Photon, kaldt fra Alfreds server, med cache og en kø for
punkter der venter. Byggeriet af siden er ikke godkendt endnu.

[Nominatims brugspolitik](https://operations.osmfoundation.org/policies/nominatim/) for den offentlige server:

- højst 1 kald i sekundet for hele appen, egen User-Agent, synlig kreditering af OpenStreetMap, resultater skal caches;
- faste, tilbagevendende kørsler er højst 4 kald i minuttet, og appen skal kunne skifte tjeneste uden ny udgivelse;
- "Please do not submit personal data": koordinater for din bils ture er personoplysninger (en lokationshistorik);
- tjenester hvis primære funktion er geokodning, herunder sporing af køretøjer, skal køre deres egen server;
- er appen skrevet med en LLM, kræver brugen et bevidst, informeret valg af udvikleren, som selv står for at overholde reglerne.

Kvoten rækker rigeligt til en bils ture. Det er privatlivet og sporingsklausulen, der taler imod den offentlige Nominatim.

Valgt: omvendt opslag hos Photon (samme tjeneste som søgningen, adressen kan konfigureres), fra Alfreds server.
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

Ejerens valg: Volvos eget konfiguratorbillede (XC40 set fra siden, gennemsigtig baggrund),
[wizz.volvocars.com](https://wizz.volvocars.com/images/2027/536/exterior/studioProportional/left/transparent_exterior-studioProportional-left_668761D296EA19C094C75EAF1E8D40D03F77E178.png?client=car-configurator&w=1920).
Billedet tilhører Volvo, og repositoriet er offentligt, så det er ikke committet. Mockuppen læser en lokal kopi,
`design/local/xc40.png` (ignoreret af git, beskåret og skaleret til 900 px). Uden filen vises kun billedets tekst.
Kopien hentes med en almindelig browser; adressen afviser automatiske hentninger. Bygges siden ind i appen, skal
billedet leveres uden om git.
