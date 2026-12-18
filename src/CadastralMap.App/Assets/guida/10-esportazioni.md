# Esportazioni

## Estratto di mappa in PDF
**Esporta PDF…** scrive la tavola in scala, con crocette, numeri di particella, vestizioni, cartiglio, **barra di scala** e **freccia del Nord**. Gli originali d'impianto visibili vanno sotto la mappa, le linee del frazionamento sopra.

Prima di esportare puoi aggiungere:
- il **rilievo DXF orientato** con i punti di appoggio;
- la **tabella delle superfici** (particelle selezionate e parti del frazionamento; superfici calcolate dal disegno della mappa);
- il **formato fisso** A4 o A3, verticale o orizzontale, centrato sulla vista.

In AutoCAD il PDF si importa con PDFIMPORT mantenendo i livelli.

## DXF
**Esporta DXF…** scrive particelle, fogli, vestizioni e, a scelta, la geometria dei CXF e gli originali d'impianto (layer ORIGINALE_IMPIANTO), nella versione DXF scelta nelle opzioni.

### Posizione geografica per AutoCAD
Con la casella **Posizione geografica nel DXF** (spenta di partenza) il file contiene anche dove si trova il disegno sulla Terra, nel formato del comando **GEOLOCALIZZAZIONE** (GEOGRAPHICLOCATION) di AutoCAD: il centro dell'area esportata, la direzione del Nord e la scala, agganciati al sistema ETRS89 / UTM del fuso. Vale per tutte le origini (UTM, Gauss-Boaga, catastale e locale), perché sono ricavati dalla stessa trasformazione delle coordinate.

In AutoCAD la mappa online di Autodesk si allinea da sola sotto il disegno e il cursore mostra anche latitudine e longitudine. Serve il formato AutoCAD 2010 o successivo: nei formati più vecchi la posizione non viene scritta e il messaggio finale lo dice. Il programma non può provare il file in AutoCAD: se il sistema non viene riconosciuto, AutoCAD ignora la posizione e il disegno resta com'è.

## Formati, più tavole, cartiglio e legenda
Nella finestra di **Esporta PDF…** il formato fisso va da A4 ad A0 (verticale o orizzontale) oppure **su misura** in millimetri; la scala si scrive liberamente. Con originali d'impianto nella zona si possono aggiungere due tavole nello stesso PDF, una per pagina: **l'originale da solo** e **il confronto** (originale sotto, particelle attuali in rosso).

In **Opzioni → Cartiglio** si scrivono l'**intestazione** (studio, tecnico, albo, su più righe), il **committente**, la **pratica** e le **note**: compaiono sotto il titolo del cartiglio di PDF e DXF e restano finché non li cambi. La **legenda** elenca gli elementi davvero presenti nella tavola.

## Google Earth
**Esporta per Google Earth (KMZ)…** salva la zona inquadrata in un file KMZ: particelle con numero (cliccabili), particelle selezionate, fogli, punti fiduciali, la mappa catastale come immagine e gli originali d'impianto al loro posto. Scegliendo il formato KML si ottengono solo le geometrie, senza immagini.

## Che cosa esportare e in quali coordinate
Prima di ogni PDF o DXF una finestra chiede **quali strati mettere** (fondo, vestizioni, numeri, crocette, cartiglio, CXF, originali, misure, frazionamento): la scelta precedente è già proposta. Per il DXF il programma chiede ogni volta anche le **coordinate**: UTM, Gauss-Boaga, Cassini-Soldner del comune o locali con origine nel baricentro. Il PDF ha sempre la **scala grafica** e la **freccia del Nord**.

Il pannello **Contenuto, originali ed esportazione** è diviso in tre schede: **Mappa** (cosa si vede), **Originali** (ritaglio, carta trasparente o bianca, catasto a linee, colore delle campiture) ed **Esportazione** (versione e origine del DXF, GEODATA).
