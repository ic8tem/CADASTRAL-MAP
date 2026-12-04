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
