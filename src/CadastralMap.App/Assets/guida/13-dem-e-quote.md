# DEM e quote

Il pulsante **DEM** aggiunge alla mappa un modello digitale del terreno letto da un file sul computer.

## File accettati
| Modello | File | Quote riferite a |
|---|---|---|
| **TINITALY 1.1** (INGV, 10 m, terreno nudo) | `.tif` o `.asc` in UTM 32N, anche dentro lo `.zip` | quote ortometriche italiane |
| **Copernicus GLO-30** (30 m, comprende alberi ed edifici) | `.tif` geografico | geoide EGM2008 |
| **SRTM 1"** (30 m, comprende alberi ed edifici) | `.hgt` (es. `N40E014.hgt`) | geoide EGM96 |

Altri GeoTIFF (UTM nord o geografici, senza compressione, LZW o Deflate) e griglie ESRI ASCII funzionano allo stesso modo. Dopo l'apertura si conferma a cosa sono riferite le quote.

## Sulla mappa
- **Ombreggiatura** (luce da nord-ovest), con intensità regolabile.
- **Curve di livello** con equidistanza automatica secondo la scala o fissa (1, 2, 5, 10, 25, 50, 100 m); ogni quinta curva è più marcata.

## Profilo
Misura una linea (clic destro → **Misura lunghezza**) e salvala; poi **DEM → Profilo lungo l'ultima linea misurata**: grafico e tabella delle quote, esportabile in CSV.

## Confronto tra due DEM
**Confronta con un secondo DEM…** calcola le differenze sui punti della vista (media, deviazione standard, percentili) e il profilo con le due serie. Se i riferimenti delle quote sono diversi (es. TINITALY e SRTM), il programma porta tutto a quote ellissoidiche con i geoidi **EGM96** ed **EGM2008** (GeographicLib, scaricati una volta). Nei DSM come Copernicus e SRTM le differenze positive grandi sono quasi sempre vegetazione o edifici.

## Geoide
L'altezza del GNSS è ellissoidica (h); la quota sul livello del mare è H = h − N, dove N è l'ondulazione del geoide. Il programma usa **EGM2008** (pubblico dominio, NGA) ritagliato sull'Italia. Il geoide ufficiale italiano è **ITALGEO2005** dell'IGM, distribuito a pagamento con Verto: le differenze con EGM2008 sono dell'ordine dei decimetri, quindi per le quote di progetto vale il dato IGM.

## Citazioni
- TINITALY: Tarquini S., Isola I., Favalli M., Battistini A., Dotta G. (2023). *TINITALY, a digital elevation model of Italy with a 10 meters cell size (Version 1.1)*. INGV. https://doi.org/10.13127/tinitaly/1.1 (CC BY 4.0).
- Copernicus DEM: © DLR e.V. 2010-2014 e © Airbus Defence and Space GmbH 2014-2018, fornito nell'ambito del programma COPERNICUS dall'Unione europea e dall'ESA.
- SRTM: NASA/USGS. Geoidi EGM96 ed EGM2008: NGA, griglie di GeographicLib (C. Karney).
