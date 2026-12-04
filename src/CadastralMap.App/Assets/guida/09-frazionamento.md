# Frazionamento

Scegli la particella nell'elenco della selezione e premi **Frazionamento…**. Il programma usa il contorno del **CXF** se è caricato, altrimenti quello della mappa web.

## Quattro modi

![I quattro modi di frazionamento](frazionamento.png)

- **Parallele a una direzione**: due clic per la direzione; parti uguali o superfici assegnate. La prima parte è dal lato della linea tracciata; l'ultima prende il resto.
- **Per un punto fisso**: primo clic sul punto (si aggancia allo spigolo vicino), secondo clic verso dove va la dividente; la linea ruota fino a staccare la superficie richiesta.
- **Fascia di larghezza data**: un clic vicino al lato; la fascia ha la larghezza indicata (es. allargamento stradale).
- **Perpendicolari a un lato**: un clic vicino al lato; parti uguali o superfici a partire dal primo vertice del lato.

## Risultato
Linee e superfici sulla mappa, coordinate degli estremi delle dividenti (catastali o UTM) e salvataggio in DXF. Le superfici sono calcolate in coordinate catastali, oppure in UTM con il fattore di scala tolto.

Il calcolo è uno **studio**: per l'atto di aggiornamento il frazionamento va rifatto in Pregeo sulle misure. Metodo ispirato al plugin "Cadastral Divisions" di Giulio Fattori (CC BY 4.0).
