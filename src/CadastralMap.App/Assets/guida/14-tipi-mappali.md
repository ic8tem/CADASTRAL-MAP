# Tipi mappali

Aiuto alla preparazione di un tipo mappale (fabbricato nuovo o ampliamento). È una **bozza di studio**: l'atto valido è solo quello elaborato e controllato da **Pregeo**.

## Come si usa
1. Scegli nella lista la particella su cui sorge il fabbricato.
2. Disegna il contorno del fabbricato: clic destro sulla mappa → **Misura area**, clic sui vertici e chiusura sul primo punto. Con **Aggancia ai vertici della mappa catastale** acceso i clic si agganciano anche ai vertici del rilievo DXF orientato.
3. Premi **Tipo mappale…** sotto la lista: il programma usa l'ultima area misurata.

## Cosa controlla
- **Superficie e perimetro** del contorno.
- **Modesta entità**: sotto i 20 m² il fabbricato viene segnalato e tratteggiato sulla mappa e nel DXF.
- **Fuori dalla particella**: la parte del contorno che esce dalla particella scelta (confine da controllare o particella sbagliata).
- **Fabbricati già in mappa**: con i CXF del foglio caricati, la parte che si sovrappone ai fabbricati esistenti. Se c'è sovrapposizione la natura suggerita è **MA** (ampliamento), altrimenti **MC** (nuova costruzione). È solo un'indicazione.
- **Originale d'impianto**: se sotto il fabbricato c'è un originale posizionato, la quota del contorno che corre entro 1 m dai tratti disegnati all'impianto.
- **Vertici**: coordinate e distanza di ciascuno dal confine della particella.

## Bozza della riga 7
Il programma scrive una bozza della riga 7 (contorno) con i vertici chiamati P01, P02… nell'ordine in cui li hai presi, più l'elenco delle coordinate. In Pregeo i nomi vanno sostituiti con quelli dei punti rilevati, e verso del contorno e tipo di linea vanno controllati. La bozza si copia, si salva in .txt o si salva con il contorno in DXF.

Superfici e distanze vengono dal disegno della mappa dell'Agenzia, non da un rilievo: servono a capire, non a dichiarare.
