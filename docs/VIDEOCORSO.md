# CADASTRAL-MAP – copione del videocorso

Sequenza delle azioni da registrare sul PC con il programma collegato a Internet
(il servizio dell'Agenzia e le foto aeree non sono raggiungibili dagli ambienti di prova).
Ogni lezione dura 2–4 minuti. Esempio di riferimento: comune di Capri (B696).

Prima di registrare:
- risoluzione dello schermo 1920×1080, ingrandimento di Windows al 100%;
- installare l'ultima versione e cancellare le ricerche recenti, per partire da un programma "pulito";
- avere a portata di mano: lo zip dei CXF di Capri, gli zip degli originali d'impianto, un DWG di rilievo senza dati personali;
- in Opzioni → Generale, inserire la chiave Esri, se la si usa.

Nei titoli tra parentesi c'è il capitolo della guida (F1) collegato.

---

## 1. La finestra e la ricerca (Mappa e ricerca)

1. Apertura del programma: mappa a tutta finestra, riquadro di ricerca in alto a destra, riquadro della scala, barra in basso.
2. Scrivere "Capri" nel campo del comune: mostrare l'autocompletamento.
3. Foglio 4, particella 455, **Trova**: la particella viene evidenziata e centrata.
4. **Aggiungi** una seconda particella; Ctrl+clic su una terza direttamente sulla mappa.
5. Elenco delle particelle selezionate: **Inquadra**, **Inquadra tutte**, superficie e totale.
6. Barra in basso: coordinate UTM e Gauss-Boaga che seguono il mouse, scala, fonte e data della foto, pallino di stato del catasto.
7. Clic sul nome del fondo nella barra: cambiare la foto (automatica, Esri, AGEA, OpenStreetMap, nessuno).
8. Accenno a **Elenco…**, **Indirizzo…**, **Recenti** e **Preferiti**.

## 2. Misure e coordinate (Mappa e ricerca)

1. Clic destro sulla mappa → **Misura lunghezza**: tre punti, clic destro per finire.
2. Clic destro → **Misura area**: chiudere sul cerchio blu del primo punto.
3. Attivare **Aggancia ai vertici della mappa catastale** e ripetere: quadrato verde sullo spigolo.
4. Clic destro → **Esporta le misure in DXF…**.
5. Clic destro → **Coordinate di questo punto…**: gradi, UTM, MGRS, coordinate catastali, quota.

## 3. Esportazione in scala: PDF e DXF (Esportazioni)

1. Scegliere la scala 1:500: mostrare la misura del foglio che cambia spostando la mappa.
2. Spuntare o togliere fondo, vestizioni, numeri, crocette, cartiglio.
3. **Esporta PDF…**: aprire il PDF e mostrare i livelli.
4. **Esporta DXF…**: origine UTM, poi Gauss-Boaga, poi baricentro; versione AutoCAD.
5. Aprire il DXF in AutoCAD: layer, immagini già al loro posto, crocette.
6. Mostrare l'avviso oltre l'A0 e il blocco oltre 508 cm con una scala molto grande.

## 4. Fogli CXF e coordinate catastali (CXF; Coordinate catastali)

1. **Carica fogli CXF (facoltativo)…**: scegliere lo zip così com'è.
2. Riepilogo: fogli, fiduciali, scostamento dalla mappa online; **Usa i selezionati**.
3. Geometria blu dei CXF sulla mappa; clic su un punto fiduciale: coordinate e monografia.
4. **Cassini-Soldner: punti fiduciali…**: spiegare l'aggancio sui fiduciali.
5. Barra in basso: coordinate Cassini X/Y; esportazione DXF con origine "Cassini-Soldner catastale".

## 5. Punti fiduciali TAF (Punti fiduciali)

1. **Punti fiduciali TAF (Agenzia)…**: scaricamento della TAF della provincia.
2. Fiduciali in arancio sulla mappa; clic su un fiduciale: scheda con foto e monografia.
3. Distanze misurate (file DIS) ed esportazione della TAF in CSV.

## 6. Originali d'impianto (Originali d'impianto)

1. Trascinare uno zip dell'Agenzia sulla finestra.
2. Regolare la trasparenza nel pannello.
3. **Originali d'impianto…** → **Mostra/nascondi…**: togliere la spunta a un foglio.
4. **Scheda e centra…**: tabella dei metadati, centrare su un foglio.
5. Accenno all'**Aggancio automatico…** per i comuni senza CXF.

## 7. Rilievo DXF/DWG sulla mappa (Rilievo DXF e DWG)

1. **Rilievo DXF…**: aprire il DWG di prova; scelta dei layer.
2. **Orienta sui fiduciali** (TAF o CXF), oppure tre punti di appoggio sui punti triplici (cerchi verdi).
3. Tabella degli scarti, togliere un punto poco attendibile.
4. Confronto delle superfici e salvataggio del rilievo orientato in DXF.

## 8. Libretto Pregeo e rilievo sui fiduciali (Rilievo sui punti fiduciali)

1. **Rilievo sui punti fiduciali (CSV, Pregeo)…** con un CSV di prova.
2. Scarti, croci blu sulla mappa, **Distanze tra fiduciali…**.
3. Dire chiaramente che il libretto valido è solo quello prodotto da Pregeo.

## 9. Frazionamento (Frazionamento)

1. Selezionare una particella, **Frazionamento…**.
2. I quattro modi: dividenti parallele, per un punto fisso, fascia di larghezza data, perpendicolari a un lato.
3. Linee e superfici sulla mappa, riepilogo, salvataggio in DXF.
4. Ricordare che è una bozza di studio da rifare in Pregeo sulle misure.

## 10. DEM, dati della particella, visure (DEM e quote; Dati della particella e visure)

1. **DEM**: caricare un TINITALY; ombreggiatura, curve di livello, profilo lungo una misura.
2. **Dati particella…** (Zornade, con token).
3. **Visura online** e, su Windows, **Visura SISTER**.

## 11. Progetto e aggiornamenti

1. **Progetto** → salva (Ctrl+S) e riapri.
2. Opzioni → Generale: controllo degli aggiornamenti.
3. **Guida** (F1) e i pulsanti **?** accanto alle funzioni.

---

Chiusura di ogni lezione: ricordare che i dati vengono dall'Agenzia delle Entrate (CC BY 4.0) e che il programma
non sostituisce Pregeo né i controlli dell'Agenzia.
