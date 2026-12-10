# Originali d'impianto scaricabili

Fogli originali d'impianto (immagine JPG, georeferenziazione JGW, metadati TXT) forniti dall'Agenzia delle Entrate
con il servizio "Consultazione dei fogli di mappa catastale". Non fanno parte del programma: CADASTRAL-MAP li scarica
a richiesta dal pulsante "Originali d'impianto…" → "Archivio per comune…", leggendo l'elenco in `indice.json`.

Fonte: © Agenzia delle Entrate. Le condizioni di riuso delle immagini degli originali d'impianto non sono ancora state
verificate: prima di ridistribuirle a terzi controllare la licenza dell'Agenzia.

## Aggancio di un comune

Ogni comune dell'indice può avere un campo `aggancio`, lo stesso contenuto dei file esportati dal programma
("Archivio per comune…" → "Agganci…" → "Esporta un aggancio…", file `.aggancio.json`, senza le righe `programma`,
`tipo`, `versione` e `comune`):

- `punti`: almeno due punti con `nome`, coordinate catastali `csX` (verso Nord) e `csY` (verso Est), `lat` e `lon` in gradi ETRS89;
- oppure `fissi`: i parametri di un aggancio calcolato da CXF `[A, B, C, D, fuso UTM, scarto medio, spigoli usati, Est centro, Nord centro]`.

Scaricando il comune, il programma aggiunge l'aggancio da solo se il comune non ne ha già uno.
