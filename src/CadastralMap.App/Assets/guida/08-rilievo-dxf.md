# Rilievo DXF e DWG

**Rilievo DXF…** sovrappone alla mappa un rilievo planimetrico o un piano quotato.

## Lettura
Si leggono linee, polilinee (anche con archi), cerchi, punti, testi delle quote e blocchi con attributi. I DWG si aprono direttamente. Le immagini raster contenute nel disegno non vengono lette.

## Scelta dei layer
Molti disegni contengono anche la mappa catastale, inserita in un'altra posizione. Il programma propone solo i layer che stanno attorno ai punti del rilievo; puoi cambiare la scelta.

## Sistema delle coordinate
Indica se il disegno è in coordinate **locali dello strumento**, **catastali** del comune o **UTM**. Il programma lavora in coordinate catastali se il comune ha l'aggancio, altrimenti in UTM con il fattore di scala della proiezione.

## Orientamento sui fiduciali scritti
Se nel disegno sono scritti i fiduciali (es. `PF24/0020/B696`), il programma li cerca nella **TAF** e nei **CXF** caricati e propone di orientare il rilievo su quelli che sceglie tu.

## Punti di appoggio e punti triplici
Puoi orientare (o migliorare l'orientamento) riconoscendo almeno **tre punti di appoggio**: un clic sul vertice del rilievo (viola), poi un clic sul vertice corrispondente della mappa.

![Punti di appoggio](appoggio.png)


Meglio i **punti triplici** (cerchi verdi): vertici dove si incontrano tre o più particelle. Una strada o un'acqua accanto al vertice conta come una particella. Sono univoci e di solito materializzati sul terreno.

![Punti triplici](triplici.png)


## Risultato
Rotazione, scala (rigida o con fattore di scala), scarto su ogni punto e scarto quadratico medio. Con **Togli un punto…** escludi un punto con scarto grande. Da **Rilievo DXF…** puoi poi vedere gli **scostamenti** tra vertici del rilievo e vertici della mappa ed **esportare il rilievo orientato** in DXF.

Gli scarti misurano l'accordo tra rilievo e mappa, che ha la sua tolleranza grafica: l'inquadramento valido resta quello sui fiduciali in Pregeo.

## Osnap (aggancio ai punti)
Come nei programmi CAD, il clic si aggancia ai punti notevoli della geometria vicina al cursore (entro 12 pixel). Le fonti sono tre: la **mappa dell'Agenzia** (le particelle che si vedono nella mappa WMS, lette dal servizio come vettori), i **CXF** caricati e il **rilievo DXF**. Un segno sotto il cursore dice che cosa si sta agganciando e da dove:

- quadrato: **vertice**; triangolo: **punto medio**; croce: **intersezione**; clessidra: **sulla linea** (punto più vicino); ⊥: **perpendicolare** dal punto precedente; cerchio rosso: **punto fiduciale**.

Durante i punti di appoggio del rilievo, il riorientamento degli originali e gli sviluppi l'osnap è sempre attivo; nelle misure si accende e si spegne con **F3** o dal clic destro sulla mappa → **Osnap**, dove si scelgono anche i modi e le fonti. Per gli appoggi del rilievo i punti triplici restano i preferiti; se vicino al clic non ce n'è uno, vale l'osnap.
