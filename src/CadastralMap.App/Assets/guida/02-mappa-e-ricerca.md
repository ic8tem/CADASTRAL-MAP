# Mappa e ricerca

## Cercare una particella
1. Scrivi il **comune** (es. Capri) e sceglilo dall'elenco.
2. Scegli il **foglio** e scrivi la **particella**.
3. Premi **Trova**: la particella si colora e la mappa la inquadra. **Aggiungi** la mette nella selezione senza togliere le altre.

## Altri modi di cercare
- **Elenco di particelle**: più particelle in una volta (es. `120, 121, 135` o `4/120 5/7`).
- **Indirizzo**: via e numero civico (OpenStreetMap); la posizione degli indirizzi è indicativa. Nello stesso riquadro si possono scrivere anche **coordinate in gradi** (`40.5506, 14.2426`) o un riferimento **MGRS** (`33TVE 35870 89146`).
- **Recenti**: le ultime ricerche.
- **Preferiti**: salvano selezione e vista con un nome (es. "Pratica Rossi").

## Progetto
Il pulsante **Progetto** salva in un file `.cmap` il lavoro in corso: comune, vista, particelle selezionate, misure, frazionamento e rilievo DXF orientato con i punti di appoggio (il disegno resta nel suo file: il progetto ne ricorda il percorso). **Ctrl+S** salva.

## Clic sulla mappa
- **Clic** su una particella: la identifica e compila la ricerca con i suoi dati.
- **Ctrl+clic**: aggiunge o toglie la particella dalla selezione.
- Clic su un punto fiduciale (sotto 1:10.000): apre la sua scheda.

## Selezione
Nell'elenco delle particelle selezionate: **Inquadra**, **Inquadra tutte**, **Rimuovi**, **Svuota**, **Frazionamento…** e **Dati particella…** lavorano sulla particella scelta nell'elenco.

## Misure (clic destro sulla mappa)
Il **clic destro** sulla mappa apre un menu:
- **Misura lunghezza**: clic sui punti; la lunghezza totale compare vicino al cursore. Clic destro per finire, Esc per cancellare.
- **Misura area**: clic sui vertici; avvicinandoti al primo punto compare un **cerchio blu**: un clic lì chiude il poligono e dà superficie e perimetro (anche il clic destro chiude).
- **Aggancia ai vertici della mappa catastale** (facoltativo): il cursore si aggancia ai vertici delle particelle nella vista, ai bordi dei CXF caricati (anche i fabbricati) e ai vertici del rilievo DXF; un **quadrato verde** mostra il punto agganciato. Funziona sotto 1:5.000.
- **Coordinate di questo punto**: gradi, UTM, MGRS, coordinate catastali (se c'è l'aggancio del foglio), quota dal DEM e ondulazione del geoide EGM2008.
- **Copia le coordinate di questo punto**.

Le misure sono distanze sul terreno: il fattore di scala UTM è già tolto. Il pulsante **Misura** fa lo stesso con lunghezza e area insieme.

## Strumenti
- **Visura online**: apre la visura gratuita sul sito dell'Agenzia (SPID, CIE o CNS).
- **Copia sul computer…**: salva le particelle del comune, usate quando il servizio dell'Agenzia non risponde.
- **Rilievo DXF…**: vedi il capitolo sul rilievo DXF e DWG.

## Caricare più file insieme
Il pulsante **Carica file…** nella barra in alto (oppure il trascinamento sulla finestra) accetta più file in una volta, anche dentro archivi **zip, 7z, rar, tar o gz**, uno dentro l'altro. Il programma apre gli archivi, riconosce i file e li manda dove servono:

- originali d'impianto (JPG con il file .jgw) e fogli **CXF**;
- **TAF** e mutue distanze (**DIS**);
- **progetti** (.cmap);
- **DEM** (.tif, .asc, .hgt), **rilievi DXF/DWG** e **rilievi sui fiduciali** (CSV, libretto Pregeo .dat o PDF): se ce n'è più di uno, chiede quale usare.

Prima di caricare mostra cosa ha trovato; alla fine un riepilogo con quello che ha caricato e quello che ha saltato. Gli archivi vengono aperti in una cartella temporanea, cancellata da sola dopo due giorni.

## Dati della particella cliccata
Un clic su una particella apre in basso a sinistra una scheda con:

- superficie e perimetro della particella;
- i corpi di fabbrica che contiene, ciascuno con superficie e perimetro, e la superficie costruita totale; sulla mappa i corpi sono contornati in viola.

Se il CXF del foglio è caricato, i fabbricati vengono dai suoi bordi vettoriali. Altrimenti il programma li ricava dall'immagine dei fabbricati della mappa dell'Agenzia: è una stima con una precisione di qualche decimetro, con la superficie contata dai pixel (cortili esclusi) e il perimetro esterno. **Copia** mette i dati negli appunti. Sono valori dal disegno della mappa, non da un rilievo.

## Sfondi e trasparenza
Il cursore **Catasto** regola la trasparenza della mappa catastale sopra l'ortofoto.

## Strati della mappa
Il pulsante **Strati** apre il pannello dei layer: per ogni strato (foto di fondo, mappa catastale, originali d'impianto, DEM, fogli CXF, punti fiduciali, rilievo sui fiduciali, rilievo DXF/DWG, frazionamento, misure) una casella per vederlo o nasconderlo e un cursore per l'opacità. Le modifiche si vedono subito e restano alla riapertura del programma. **Ripristina** torna a tutti gli strati visibili con l'opacità di partenza.

Il pannello vale per la mappa a video: cosa finisce nel PDF e nel DXF si sceglie con le caselle del pannello di esportazione. Le immagini Esri non vengono salvate né conservate dal programma.

## Attese dell'Agenzia
Il servizio dell'Agenzia a volte è lento. Nella barra in basso un cronometro mostra da quanto si aspetta; dopo 5 secondi compare **Interrompi**, che smette di aspettare: il programma continua con i dati che ha e, se c'è, con la copia del comune sul computer. Quando un'attesa di almeno 30 secondi finisce, una notifica in alto a destra lo segnala.

Con **Copia sul computer…** si salvano particelle e fogli di un comune. Con l'opzione **Usa per prima la copia del comune sul computer** (Opzioni → Generale, attiva di partenza) ricerca, clic sulla mappa, CXF e frazionamento usano la copia senza aspettare l'Agenzia, quando copre la zona; la mappa a video resta quella online. Rifai la copia ogni tanto per avere le ultime variazioni.

## Scala a video
Un clic sulla scala nella barra in basso permette di scriverla (per esempio 1000). Per farla corrispondere a un righello sullo schermo, tara la dimensione del pixel in Opzioni → Generale.
