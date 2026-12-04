# Rilievo sui punti fiduciali

**Rilievo sui punti fiduciali (CSV, Pregeo)…** legge un rilievo e lo rototrasla sui fiduciali della TAF.

## File accettati
- **CSV**: righe `nome;x;y;z;note`.
- **Libretto Pregeo** (.dat) o direttamente il **PDF di Pregeo**, che contiene il libretto. Il programma legge stazioni e punti battuti (con o senza quote), collega le stazioni sui punti in comune, allineamenti e squadri (righe 4 e 5), le **righe GNSS** (riga 1 con le coordinate geocentriche del riferimento, righe 2 con le baseline) e i **contorni della riga 7** (linea nera o rossa, continua, tratteggiata o puntinata), che compaiono sulla mappa insieme ai punti.

I fiduciali si riconoscono dal nome: `PF12`, `PF12/0040`, `PF12/0040/B696`.

## Coordinate dei fiduciali: TAF o estratto di mappa
Le coordinate dei fiduciali si prendono dalla **TAF del comune** oppure dall'**estratto di mappa digitale (.emp)** rilasciato per l'aggiornamento: righe 8 con fiduciali e vertici, righe 6 con le note (anche la zona del rilievo che fissa la tolleranza sulle distanze tra fiduciali).

## Rilievo GNSS
Se il libretto contiene righe GNSS, il programma ricava le coordinate geografiche (ETRF2000) di ogni punto e propone di **posizionare il rilievo direttamente** con quelle, senza fiduciali; i punti celerimetrici si collegano ai GNSS sui punti in comune. Con il geoide EGM2008 scaricato mostra anche la quota sul livello del mare (h − N). È un aiuto alla lettura: l'inquadramento valido resta quello sui fiduciali in Pregeo.

## Risultato
Rotazione, scala, traslazione e **scarto** su ogni fiduciale. Il rilievo si salva in CSV, DXF o come **libretto Pregeo** (una stazione con i punti ricavati dalle coordinate, da controllare in Pregeo).

## Distanze tra fiduciali
Per ogni coppia di fiduciali misurati il programma confronta la distanza del rilievo con:
- la distanza dalle coordinate **TAF**;
- la **mutua distanza** del file DIS.

Una sintesi compare nel riepilogo; **Distanze tra fiduciali…** apre la tabella completa, ordinabile con un clic sulle intestazioni ed esportabile in CSV. Una coppia con differenza grande indica di solito un fiduciale sbagliato, spostato o con coordinate grafiche.
