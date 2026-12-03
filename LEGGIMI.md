# CADASTRAL-MAP 1.0.23

Mappa catastale per Windows 10/11, macOS e Linux con ricerca per comune, foglio e particella ed esportazione in scala
(PDF vettoriale e DXF da AutoCAD 2000 a 2018) per l'inserimento nei disegni.

## Compilazione

Requisiti sul PC:
- .NET 10 SDK (https://dotnet.microsoft.com/download)
- Inno Setup 6 (https://jrsoftware.org/isdl.php), solo per creare l'installatore

Doppio clic su **`build.bat`** (oppure, da PowerShell: `.\build.ps1 -Version 1.0.23`).

Lo script:
1. collauda il nucleo di calcolo (proiezioni, lettura WFS, PDF e DXF): deve finire con `0 FALLITI`;
2. compila il programma per win-x64 con .NET incluso (cartella `publish`);
3. scarica il programma d'installazione ufficiale di Microsoft WebView2 (`installer\redist`);
4. crea `installer\Output\CADASTRAL-MAP-Setup-1.0.23.exe`.

Per provare senza installatore: `dotnet run --project src\CadastralMap.App`.

## Struttura

| Cartella | Contenuto |
|---|---|
| `src\CadastralMap.Core` | Calcolo puro, senza interfaccia: UTM/Gauss-Boaga, grigliato NTv2, comuni e confini, client WMS/WFS dell'Agenzia, ricerca, PDF vettoriale con livelli, DXF 2000–2018 |
| `src\CadastralMap.App` | Interfaccia Avalonia: mappa, riquadri di ricerca e scala, barra delle coordinate, opzioni, esportazione, modulo SISTER (WinForms + WebView2 su thread separato) |
| `tests\CadastralMap.Tests` | Collaudo del nucleo (72 verifiche; Gauss-Boaga confrontato con PROJ/EPSG:3004) |
| `installer` | Script Inno Setup con controllo e riparazione di WebView2 |

## Note di funzionamento

- **Ricerca**: il WFS dell'Agenzia accetta solo richieste per riquadro, quindi la ricerca passa da ingombro del comune → fogli → particelle del foglio. I risultati restano in cache per 7 giorni (modificabile).
- **Scala**: l'area esportata è quella visibile nella finestra; la scala decide la misura del foglio
  (es. 250 m a 1:500 = 50 cm). Avviso oltre l'A0, blocco oltre 508 cm (limite del PDF).
- **PDF**: livelli separati (Fondo, Vestizioni, Selezione, Particelle, Foglio, Numeri, Crocette, Cartiglio, Attribuzioni);
  con PDFIMPORT di AutoCAD, attivando i livelli PDF, diventano livelli di AutoCAD.
- **DXF**: in metri, origine a scelta (baricentro della selezione, UTM, Gauss-Boaga). Fondo e vestizioni
  sono salvati accanto al DXF come immagini con file mondo (.jgw/.pgw), da inserire con IMAGEATTACH o MAPIINSERT.
  La foto Esri non viene mai salvata come file (condizioni Esri): per il DXF si usa l'ortofoto AGEA.
- **Gauss-Boaga**: 7 parametri EPSG regionali (continente, Sicilia, Sardegna), precisione 1–3 m;
  con un grigliato NTv2 `.gsb` caricato in Opzioni diventa centimetrica.
- **Foto Esri**: serve la chiave API gratuita di ArcGIS Location Platform (Opzioni → Generale), salvata cifrata con DPAPI.
- **SISTER**: il login (SPID o CIE) lo fa l'utente nella finestra del portale; "Compila campi" inserisce provincia, comune,
  foglio e particella, l'invio lo conferma sempre l'utente.

File dell'utente: `%APPDATA%\CADASTRAL-MAP\impostazioni.json`, cache in `%LOCALAPPDATA%\CADASTRAL-MAP\cache`,
errori in `%APPDATA%\CADASTRAL-MAP\errori.log`.

## Versioni

- **1.0.23** – Frazionamento: scelta la particella nella lista, due clic sulla mappa danno la direzione e il programma traccia le linee di taglio parallele per dividerla in parti uguali o in parti di superficie assegnata (l'ultima prende il resto, la prima è dal lato della linea tracciata), anche per particelle concave o con fori. Calcolo in coordinate catastali se c'è l'aggancio del comune, altrimenti in UTM con il fattore di scala tolto dalle aree; linee e superfici sulla mappa, coordinate degli estremi e salvataggio in DXF. Metodo del plugin "Cadastral Divisions" di Giulio Fattori (CC BY 4.0), codice scritto da capo. "Dati particella…": rischio sismico, frane e alluvioni, subsidenza, quote e pendenze, uso del suolo, quotazioni OMI, vincoli culturali, erosione costiera e potenziale fotovoltaico dal servizio gratuito Zornade, con token personale conservato cifrato e con le fonti indicate. Originali d'impianto importati direttamente dagli zip dell'Agenzia così come scaricati, anche trascinandoli sulla finestra: zip annidati, file con nomi diversi o in sottocartelle, comune ricavato dai metadati, sezione e allegato; se lo zip contiene anche i CXF li propone per l'aggancio; avvisi per estratti PDF, TIFF e immagini senza .jgw.
- **1.0.22** – Libretti di Pregeo nel "Rilievo sui punti fiduciali": oltre al CSV si apre il libretto delle misure (.dat) o direttamente il PDF prodotto da Pregeo (il libretto è nell'annotazione [TAG1000]). Stazioni celerimetriche con punti battuti, con o senza quote (angoli centesimali), stazioni collegate tra loro sui punti in comune, allineamenti e squadri; le righe GPS sono segnalate e saltate. I fiduciali chiamati come in Pregeo (PF12/0040/B696) sono riconosciuti. Il rilievo si può salvare anche come libretto Pregeo (.dat) con una stazione e i punti battuti ricavati dalle coordinate, da controllare in Pregeo prima dell'uso. Idee dal plugin topog4qgis e da Convertitore-ProgPregeo, codice scritto da capo.
- **1.0.21** – Le funzioni dei plugin TAF per QGIS dentro il programma. Scheda del punto fiduciale (clic sul triangolo): scarica da sola la monografia dal servizio pubblico dell'Agenzia (senza accesso), ne mostra la foto e apre il PDF; i PDF restano sul computer. Mutue distanze (DIS): scarico dal sito o caricamento del file, e nella scheda ogni distanza misurata con il suo s.q.m. accanto a quella calcolata dalle coordinate TAF e alla differenza. Esportazione della TAF del comune in CSV con tutti i campi, coordinate geografiche e nome della monografia. "Rilievo sui punti fiduciali": un rilievo CSV (nome;x;y;z;note) rototraslato ai minimi quadrati, rigido o con scala, sui fiduciali della TAF (punti doppi chiamati PF12/0040 o PF12), con scarti, croci blu sulla mappa e salvataggio in CSV o DXF in coordinate catastali. I messaggi con molti pulsanti vanno a capo.
- **1.0.20** – Originali d'impianto: il programma legge gli zip dell'Agenzia ("Fogli Originali di Impianto": JPG + JGW + TXT, anche più zip insieme o zip annidati) e i JPG con JGW; quelli in coordinate catastali si posizionano con l'aggancio Cassini-Soldner del foglio o del comune, quelli in Gauss-Boaga o UTM direttamente. Sulla mappa, sotto le linee del catasto, con trasparenza regolabile; nel DXF come immagini collegate sul layer ORIGINALE_IMPIANTO (in catastale con il file mondo originale dell'Agenzia). I 7 fogli dell'impianto di Capri sono inclusi nel programma e compaiono da soli (verificati sulla geometria dei CXF). Misura sulla mappa: lunghezza, ultimo tratto, area e perimetro, con il fattore di scala UTM tolto. "Visura online": copia i dati della particella e apre la visura gratuita dell'Agenzia (SPID, CIE o CNS). "Copia sul computer": particelle e fogli di un comune salvati sul computer, scaricati dal servizio a riquadri o presi dallo zip del download massivo dell'Agenzia (CC BY 4.0); quando il servizio online non risponde il programma usa la copia e lo segnala nella barra di stato. Origini Cassini-Soldner: aggancio calcolato con la proiezione rigorosa da una stringa PROJ o WKT del comune, anche da una tabella CSV importata (le origini non sono pubblicate dall'Agenzia in un elenco libero). Grigliato NTv2 (.gsb) usato da solo se è nella cartella "griglie" accanto al programma o in Documenti/CADASTRAL-MAP.
- **1.0.19** – Crediti in Informazioni, README e note: Manoj Kumar R citato per nome, senza nominativo.
- **1.0.18** – Punti fiduciali dalla TAF (Tabella Attuale dei punti Fiduciali) dell'Agenzia: con "Punti fiduciali TAF (Agenzia)…" il programma scarica gratis il file della provincia (lo stesso che usa Pregeo, aggiornato ogni mese) e lo riscarica da solo dopo 30 giorni; si può anche caricare un .taf o .zip scaricato a mano. Sulla mappa compaiono in arancio i fiduciali assenti dai CXF (per Capri 89 punti nella TAF, compresi PF24/0040 e PF17/0050); i punti catastali sono portati in mappa con l'aggancio Cassini-Soldner, quelli in Gauss-Boaga con Roma40 corretto sui fiduciali in comune con i CXF. Il clic su un fiduciale mostra anche le coordinate ufficiali, l'attendibilità, la quota, la monografia, la data dell'ultima modifica e la distanza dal punto disegnato in mappa (segnalata se oltre 10 m). Nella finestra Cassini-Soldner il pulsante "Coordinate dalla TAF" scrive X e Y dei punti chiamati come PF12/0040. I punti con coordinate fuori zona rispetto al resto del comune (es. PF26/0020 di Capri) vengono segnalati e non disegnati.
  Base comune (gruppo A, idee di Manoj Kumar R da JTDX-VU e MSHV per macOS, codice scritto da capo): le impostazioni conservano le voci che la versione non conosce e, se due copie del programma sono aperte, ognuna scrive solo le voci che ha cambiato; il controllo automatico degli aggiornamenti tace e riprova dopo un'ora se GitHub non risponde, confronta le versioni anche con rc e beta, non parte nelle copie compilate a mano, apre la finestra senza prendere la tastiera e con Invio su "Più tardi"; versione con il numero della compilazione nel titolo e in Informazioni; nella barra di stato l'ora dell'ultima risposta riuscita del catasto; la rotella cambia tendine e caselle numeriche solo dopo un clic sul campo; finestra principale ingrandita da sola sugli schermi piccoli e messaggi lunghi che scorrono; gli stili di serie nuovi vengono proposti una sola volta.
- **1.0.17** – WFS dell'Agenzia: quando risponde "200" ma con un testo di poche centinaia di byte al posto delle particelle (visto in rete.log), la risposta non viene più salvata in cache e la richiesta viene ripetuta fino a 4 volte; prima l'area restava vuota per 7 giorni. Anche le pagine senza particelle non restano in cache. Le risposte anomale sono scritte in rete.log con il loro inizio.
- **1.0.16** – Zip dell'Agenzia con più fogli (anche tutto il comune, con gli sviluppi "Z"): si carica così com'è; il programma analizza tutti i fogli e mostra un solo riepilogo, con la scelta di quali usare. Ogni foglio è confrontato solo con le particelle del suo stesso foglio/sviluppo. Angoli dei testi CXF in radianti (verificato su un CXF reale di Capri: PF12/0040 a 4,7 cm dallo spigolo della particella 455).
- **1.0.15** – CXF: si può caricare lo stesso foglio in due sistemi (catastale e ETRF2000) e l'aggancio si calcola sugli spigoli identici dei due file; la geometria originale del foglio (bordi, linee, testi, simboli) si vede sulla mappa sotto 1:5.000 e, a scelta, va nel DXF al posto di quella online (layer "Linee CXF" e "Testi CXF"). All'avvio il programma confronta i fogli CXF con la mappa online e avvisa solo se sono cambiati. Clic su un punto fiduciale: coordinate catastali, UTM, Gauss-Boaga e geografiche, da copiare, e apertura del PDF della monografia dalla cartella scelta.
- **1.0.14** – Caricamento facoltativo dei fogli CXF (anche gli zip scaricati gratis da "Consultazione dei fogli di mappa catastale" dell'Agenzia): il programma li confronta con la mappa online e mostra in un riquadro cosa si ottiene (aggancio automatico alle coordinate catastali Cassini-Soldner calcolato su tutti gli spigoli, punti fiduciali del foglio, particelle diverse tra le due mappe), poi chiede se usarli. I fiduciali compaiono sulla mappa sotto 1:10.000; dopo 6 mesi il programma ricorda di riscaricare il foglio.
- **1.0.13** – Coordinate catastali Cassini-Soldner: nella finestra "Cassini-Soldner: punti fiduciali…" (pannello DXF) si inseriscono X e Y dei punti fiduciali dalle monografie e li si prende sulla mappa con un clic, agganciato allo spigolo di particella più vicino; il programma calcola la trasformazione (2 punti esatta, 3 o più ai minimi quadrati con gli scarti) e mostra le coordinate catastali nella barra in basso. Nuova origine DXF "Cassini-Soldner catastale" (X del disegno = Y catastale, Y del disegno = X catastale). Le crocette del DXF cadono ora sui valori tondi del sistema scelto (UTM, Gauss-Boaga o catastale).
- **1.0.12** – Accanto al DXF (e alle immagini) viene salvato il file .prj ufficiale IGM del sistema scelto: EPSG 7791/7792/7793 per RDN2008 / UTM, 3003/3004 per Gauss-Boaga; il codice EPSG compare anche nel messaggio finale. Aggiornamenti automatici: all'avvio il programma controlla su GitHub se c'è una versione nuova e la installa (su Windows si chiude, si aggiorna e si riapre); si può disattivare o controllare a mano in Opzioni → Generale. Corretto il testo tagliato del menu Fondo.
- **1.0.11** – Versioni per macOS (Apple Silicon e Intel, .dmg) e Linux (.deb e .tar.gz) oltre a Windows; su macOS e Linux SISTER si apre nel browser con i dati dell'immobile copiati negli appunti. Gli installabili vengono compilati su GitHub ad ogni release.
- **1.0.10** – DXF: la foto aerea e le vestizioni della mappa catastale sono già collegate nel disegno come immagini, sui layer FOTO_AEREA e MAPPA_CATASTALE, sotto alle linee (i file JPG/PNG vanno tenuti nella cartella del DXF).
- **1.0.9** – `build.ps1` controlla il .NET 10 SDK e, se manca, lo installa da solo con winget (errore NETSDK1045).
- **1.0.8** – Google Satellite già presente nell'elenco dei fondi (si sceglie a mano, la scelta automatica non lo usa); eventuali copie importate nella 1.0.7 vengono tolte.
- **1.0.7** – Nuovi fondi: WorldView-3 2025 e AGEA 2023 (Città Metropolitana di Napoli), AGEA 2020 a 20 cm (Regione Campania); la scelta automatica parte dalla foto più recente che copre la zona. Opzioni → Fondi personalizzati: aggiunta di fondi XYZ/WMS a mano o importati da un progetto QGIS (.qgs/.qgz), compreso Google Satellite.
- **1.0.6** – DXF: linee e testi neri ora in colore 7 di AutoCAD (visibili anche su sfondo scuro); particelle e fogli ritagliati sull'area esportata, con il riquadro del bordo e i numeri solo dentro l'area.
- **1.0.5** – Il fondo si cambia anche con un clic sulla scritta della foto nella barra in basso.
- **1.0.4** – Esportazione: secondi trascorsi e pagine scaricate in tempo reale, limite di 60 s per tentativo, registro delle richieste in `%APPDATA%\\CADASTRAL-MAP\\rete.log`; voci DXF più corte.
- **1.0.3** – La foto si vede dentro le particelle (riempimento crema del catasto reso trasparente, disattivabile in Opzioni); testi del riquadro di ricerca non più tagliati; pulsanti di zoom spostati sopra la scritta © dell'Agenzia.
- **1.0.2** – Prima compilazione completa riuscita; `build.ps1` installa da solo Inno Setup con winget se manca.
- **1.0.1** – Corretta la versione di Windows dichiarata nel progetto (errore NETSDK1135); tolto un pacchetto superfluo con .NET 10; aggiunto `build.bat`; corretto un conflitto di nomi nella mappa (CS0119) e le impostazioni DPI (WFO0003).
- **1.0.0** – Prima versione.
