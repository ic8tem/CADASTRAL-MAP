# CADASTRAL-MAP

Programma per Windows 10/11, macOS e Linux per consultare la mappa catastale italiana dell'Agenzia delle Entrate su foto aerea o mappa, ed esportarla in scala per AutoCAD.

## Funzioni

**Ricerca** per comune, foglio e particella, con selezione di più particelle.

**Coordinate** sempre visibili: RDN2008 / UTM (EPSG 7791/7792) e Gauss-Boaga Roma40 (EPSG 3003/3004), con grigliato NTv2 opzionale.

**Fondi**: WorldView-3 2025 e AGEA 2023 (Città Metropolitana di Napoli), AGEA 2020 Campania, Esri, Google Satellite, AGEA 2012, Sentinel-2, OpenStreetMap, più fondi XYZ/WMS personalizzati o importati da un progetto QGIS.

**PDF in scala** da 1:1 a 1:5000 su foglio singolo, vettoriale, con fondo e cartiglio opzionali.

**DXF** da AutoCAD 2000 a 2018 in UTM, Gauss-Boaga o con origine nel baricentro o in coordinate catastali Cassini-Soldner (aggancio sui punti fiduciali), con foto aerea e vestizioni già collegate sui layer FOTO_AEREA e MAPPA_CATASTALE.

**Fogli CXF** facoltativi (servizio gratuito "Consultazione dei fogli di mappa catastale" dell'Agenzia): si carica direttamente lo zip scaricato, anche con tutti i fogli del comune; punti fiduciali sulla mappa, geometria originale del foglio e aggancio automatico alle coordinate catastali.

**Originali d'impianto**: le mappe storiche dell'Agenzia (JPG + JGW) sulla mappa e nel DXF; quelle di Capri sono incluse.

**Misura, visura online, copia sul computer**: distanze e aree sulla mappa, collegamento alla visura gratuita, particelle del comune salvate per quando il servizio dell'Agenzia non risponde.

**Punti fiduciali TAF**: la Tabella Attuale dei punti Fiduciali della provincia, scaricata gratis dal sito dell'Agenzia e aggiornata ogni mese, con coordinate ufficiali, attendibilità e quota di tutti i fiduciali, anche quelli assenti dai CXF, con monografia e foto scaricate dal servizio pubblico, mutue distanze (DIS), esportazione CSV e rototraslazione di un rilievo sui fiduciali (CSV o libretto Pregeo .dat/PDF, salvabile anche come libretto Pregeo).

**Frazionamento**: divide una particella in parti uguali o di superficie assegnata con linee parallele a una direzione tracciata sulla mappa, con esportazione DXF (metodo del plugin QGIS "Cadastral Divisions" di Giulio Fattori, CC BY 4.0).

**Dati della particella** (facoltativo, servizio gratuito Zornade con token personale): rischi naturali, subsidenza, terreno, uso del suolo, quotazioni OMI, vincoli culturali, erosione costiera, potenziale fotovoltaico.

**Visure SISTER** opzionali, con accesso SPID o CIE dell'utente.

## Installazione

Gli installabili sono nella pagina [Releases](https://github.com/ic8tem/CADASTRAL-MAP/releases): `CADASTRAL-MAP-Setup-x.y.z.exe` per Windows, `.dmg` per macOS (Apple Silicon o Intel), `.deb`, `.rpm`, pacchetto Arch, `.txz` (Slackware), AppImage o `.tar.gz` per Linux x86_64. Su macOS, al primo avvio, apri il programma con clic destro → Apri (non è firmato da Apple). Su macOS e Linux la visura SISTER si apre nel browser. Il programma installato controlla da solo se c'è una versione nuova e propone l'aggiornamento.

## Compilazione

Su Windows 10/11 fare doppio clic su `build.bat`: installa da solo il .NET 10 SDK e Inno Setup se mancano, esegue le prove e crea l'installatore in `installer\Output`.

## Autore

Costantino Cerrotta (ccerrotta@gmail.com)

I dati catastali sono dell'Agenzia delle Entrate (licenza CC BY 4.0); le foto aeree e le mappe appartengono ai rispettivi fornitori.

Alcune scelte di base (impostazioni che non perdono le voci sconosciute, controllo degli aggiornamenti, rotella sui campi solo dopo un clic) riprendono idee di Manoj Kumar R dai suoi port JTDX-VU e MSHV per macOS (GPLv3): sono solo idee, il codice è scritto da capo.
