# Rilievo sui punti fiduciali

**Rilievo sui punti fiduciali (CSV, Pregeo)…** legge un rilievo e lo rototrasla sui fiduciali della TAF.

## File accettati
- **CSV**: righe `nome;x;y;z;note`.
- **Libretto Pregeo** (.dat) o direttamente il **PDF di Pregeo**, che contiene il libretto. Il programma legge stazioni e punti battuti (con o senza quote), collega le stazioni sui punti in comune, allineamenti e squadri. Le righe GPS sono segnalate e saltate.

I fiduciali si riconoscono dal nome: `PF12`, `PF12/0040`, `PF12/0040/B696`.

## Risultato
Rotazione, scala, traslazione e **scarto** su ogni fiduciale. Il rilievo si salva in CSV, DXF o come **libretto Pregeo** (una stazione con i punti ricavati dalle coordinate, da controllare in Pregeo).

## Distanze tra fiduciali
Per ogni coppia di fiduciali misurati il programma confronta la distanza del rilievo con:
- la distanza dalle coordinate **TAF**;
- la **mutua distanza** del file DIS.

Una sintesi compare nel riepilogo; **Distanze tra fiduciali…** apre la tabella completa, ordinabile con un clic sulle intestazioni ed esportabile in CSV. Una coppia con differenza grande indica di solito un fiduciale sbagliato, spostato o con coordinate grafiche.
