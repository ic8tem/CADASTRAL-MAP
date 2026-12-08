# Originali d'impianto

Sono le scansioni delle mappe di primo impianto, georeferenziate dall'Agenzia: un'immagine JPG con il file .jgw (posizione) e un .txt (metadati: comune, foglio, scala, data di orientamento, scarti).

## Importarli
Da **Originali d'impianto…** → **Carica zip o JPG…**, oppure trascinando gli zip sulla finestra, così come sono stati scaricati. Il programma accetta:
- zip singoli o zip che contengono altri zip;
- file con nomi diversi da quelli standard o in sottocartelle;
- zip che contengono anche i CXF: in quel caso propone di caricarli.

Non sono importabili gli **estratti in PDF** (non georeferenziati) e, per ora, le immagini **TIFF**.

## Sulla mappa
Gli originali si posizionano con l'aggancio Cassini-Soldner del comune. La trasparenza si regola nel pannello.

Dal pulsante **Originali d'impianto…**:

- **Mostra/nascondi…** elenca i fogli caricati con una casella ciascuno: senza spunta il foglio resta caricato ma non viene disegnato, né sulla mappa né nelle esportazioni.
- **Scheda e centra…** apre una tabella con i metadati che l'Agenzia fornisce con ogni foglio (ufficio, scala, data dell'orientamento, scarto medio e massimo della georeferenziazione, sistema del file, dimensione del pixel) e lo stato nel programma; poi si può centrare la mappa su un foglio già posizionato.

## Aggancio automatico
Per un comune senza CXF né origine, **Aggancio automatico** sovrappone i tratti d'inchiostro dell'originale ai confini delle particelle attuali e cerca spostamento, rotazione e scala. Se la sovrapposizione è netta propone di salvare l'aggancio per il comune.

La precisione è quella del disegno, in genere 1-2 m: va bene per vedere l'originale; per i lavori precisi è preferibile l'aggancio dai CXF o dai fiduciali, che il programma usa quando c'è.
