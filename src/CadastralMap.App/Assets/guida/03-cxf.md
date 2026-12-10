# Fogli CXF

Il CXF è il file vettoriale del foglio di mappa (particelle, fabbricati, testi, simboli, punti fiduciali disegnati). Si scarica gratuitamente dal servizio dell'Agenzia "Consultazione dei fogli di mappa" (accesso con SPID), in coordinate originarie catastali, Gauss-Boaga o ETRF2000.

## Caricarli
**Carica fogli CXF (facoltativo)…** apre i CXF o direttamente gli zip scaricati. Si possono anche trascinare gli zip sulla finestra.

## A che cosa servono
- **Geometria precisa**: i vertici del CXF sono quelli della mappa vettoriale; il frazionamento usa il contorno della particella preso dal CXF quando c'è.
- **Aggancio Cassini-Soldner**: dal CXF in coordinate catastali il programma ricava il legame tra coordinate catastali del comune e coordinate geografiche (vedi il capitolo Cassini-Soldner).
- **Fiduciali disegnati**: i punti fiduciali del CXF servono per orientare un rilievo e per confrontarli con la TAF.
- **DXF**: se spunti "Nel DXF la geometria dei fogli CXF", l'esportazione usa i vertici del CXF.

## Aggancio unico del comune e origine
Tutti i fogli catastali di un comune sono nello stesso sistema Cassini-Soldner. Dopo ogni caricamento il programma calcola, oltre all'aggancio di ciascun foglio, un **aggancio unico del comune** con i vertici di tutti i fogli insieme, e mostra di quanto ogni foglio se ne discosta (un foglio oltre 50 cm è segnalato). Dalla stessa base stima l'**origine Cassini-Soldner** del comune (latitudine e longitudine del punto 0,0 sull'ellissoide di Bessel): se lo scarto medio è entro 25 cm la salva come origine del comune, senza toccare un'origine inserita a mano. L'origine e l'aggancio compaiono nel cartiglio di PDF e DXF.

La geometria dei CXF resta disegnata con l'aggancio di ciascun foglio, il più vicino alla mappa online; l'aggancio unico vale per gli originali dei fogli senza CXF, per le coordinate catastali e per le conversioni.

## Scarti CXF / mappa online
Lo strato **Scarti CXF / mappa online** (pannello **Strati**, spento di partenza) colora i vertici dei CXF catastali confrontati con la mappa dell'Agenzia: verdi entro 10 cm, gialli fino a 30 cm, rossi oltre. Si vede sotto 1:5.000.

## Allegati in Gauss-Boaga
Gli allegati "Z" sono in Gauss-Boaga (Roma40). Senza grigliato il passaggio a ETRS89 usa i 7 parametri ufficiali (1–3 m): per una precisione centimetrica carica il grigliato NTv2 da **Opzioni** → **Carica grigliato…**.
