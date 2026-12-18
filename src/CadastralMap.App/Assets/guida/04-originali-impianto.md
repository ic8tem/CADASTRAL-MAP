# Originali d'impianto

Sono le scansioni delle mappe di primo impianto, georeferenziate dall'Agenzia: un'immagine JPG con il file .jgw (posizione) e un .txt (metadati: comune, foglio, scala, data di orientamento, scarti).

## Importarli
Dal pulsante **Impianto** nella barra in alto (oppure **Originali d'impianto…** nel pannello di esportazione) → **Carica zip o JPG…**, oppure trascinando gli zip sulla finestra, così come sono stati scaricati. Il programma accetta:
- zip singoli o zip che contengono altri zip;
- file con nomi diversi da quelli standard o in sottocartelle;
- zip che contengono anche i CXF: in quel caso propone di caricarli.

Con **Carica una cartella…** si importa un archivio intero: il programma cerca in tutte le sottocartelle gli zip dell'Agenzia e i JPG accompagnati dal loro file .jgw, e mette ogni foglio nella cartella del suo comune.

Non sono importabili gli **estratti in PDF** (non georeferenziati) e, per ora, le immagini **TIFF**.

## L'originale come fondo del catasto attuale
Nel menu **Fondo** (in alto a sinistra o cliccando il nome del fondo nella barra in basso) c'è la voce **Mappa d'impianto (originali)**: toglie la foto, mette gli originali d'impianto pieni come fondo e il catasto di oggi sopra a sole linee. Se nell'archivio non ci sono originali, o manca l'aggancio del comune, il programma lo dice e propone come rimediare. Scegliendo un altro fondo gli originali si spengono.

Quando gli originali sono sulla mappa compare in basso a destra la **banda del confronto**: spiega cosa si sta guardando, regola l'opacità dell'originale e porta ai comandi **Riorienta un foglio…** e **Confronto automatico…**. **Interrompi** (o Esc) ferma la presa dei punti del riorientamento; **Esci dal confronto** nasconde gli originali e riporta il catasto normale (restano nell'archivio e si riaccendono dal pannello Strati o da Impianto).

Con gli originali sulla mappa, il catasto attuale si disegna **sopra** di loro a sole linee: spariscono i riempimenti di particelle, fabbricati e strade e restano confini, numeri e simboli, di partenza in **rosso**. Così l'originale fa da fondo e si vede subito cosa è cambiato dall'impianto e se gli allineamenti coincidono. Le due caselle **Sopra gli originali, catasto attuale a sole linee** e **Linee del catasto attuale in rosso** sono nel pannello di esportazione; con gli originali spenti il catasto torna normale.

## Fogli vicini: ritaglio e carta trasparente
Ogni scansione contiene anche il margine, il cartiglio e parte dei fogli confinanti, quindi a bordo foglio un originale copre l'altro. Nel pannello di esportazione due caselle risolvono il problema; valgono per la mappa, il PDF e il DXF:

- **Originali ritagliati sul bordo del foglio** (accesa di partenza): ogni originale viene tagliato sul bordo del suo foglio, preso dal CXF se è caricato oppure dalla mappa attuale dell'Agenzia, con 5 m di margine. I fogli vicini si affiancano come un mosaico. Il bordo attuale può differire da quello dell'impianto, se nel tempo i fogli sono stati modificati.
- **Carta degli originali trasparente**: il bianco della carta diventa trasparente e resta l'inchiostro. Sotto si vede la foto o la mappa, e a bordo foglio si leggono insieme i tratti di entrambi i fogli.

Le immagini elaborate si preparano in sottofondo la prima volta (qualche secondo per foglio) e vengono rifatte solo se cambiano la posizione, il bordo o le impostazioni. Nel DXF diventano PNG con la trasparenza.

## Sviluppi
Alcuni originali contengono uno **sviluppo**: una parte del foglio (per esempio il centro abitato) ridisegnata a scala più grande, come «Sviluppo A Scala di 1:1000», in un riquadro messo in uno spazio libero del foglio, spesso il mare. Lo sviluppo **non è nella sua posizione reale** e non va confrontato con la mappa né usato per riorientare.

Quando prepara gli originali ritagliati, il programma cerca le zone disegnate fuori dal bordo del foglio e controlla se nella mappa attuale il foglio ha uno sviluppo (per esempio 1_Z). Se ne trova, lo segnala con un messaggio e contorna la zona in **arancio** sulla mappa. Con il ritaglio sul bordo del foglio acceso lo sviluppo resta fuori. Il riconoscimento delle zone è automatico: può segnalare anche tabelle o legende disegnate fuori dal foglio.

### Rimettere uno sviluppo al suo posto
Da **Altri comandi…** → **Applica uno sviluppo** (o dal messaggio che segnala gli sviluppi) si apre una procedura guidata, in una finestra accanto alla mappa che non la blocca:

1. **Lo sviluppo**: la finestra lo mostra intero e la mappa ti porta dove è disegnato nel foglio (che non è il suo posto vero).
2. **Ricerca automatica**: il programma scarica le particelle attuali del foglio, ricava i tratti dello sviluppo e li confronta con i lati delle particelle, provando le scale tipiche (metà, due quinti, un terzo, un quarto, un quinto di quella del foglio) e tutte le posizioni nel foglio. Poi ti porta sulla mappa nel punto proposto e ti dice quanta parte dei tratti coincide con le linee di oggi; con la trasparenza confronti a occhio. Puoi passare alla proposta successiva.
3. **Punti**: se la proposta è vicina ma non perfetta, o non c'è, fai clic su un punto riconoscibile **sull'immagine dello sviluppo** nella finestra e poi sullo **stesso punto sulla mappa** (si aggancia agli spigoli); con 2 punti la posizione si vede già, meglio 3 o 4 lontani tra loro.
4. **Conferma**: la finestra riassume posizione e scala dello sviluppo; con **Salva** compare sempre sopra l'originale, nel PDF e nel DXF.

Dallo stesso comando lo si riposiziona o lo si toglie.

## Archivio per comune
Gli originali stanno nell'archivio sul computer, una cartella per comune (codice catastale, per esempio B696 per Capri). Dal programma non sono più inclusi: da **Originali d'impianto…** → **Archivio per comune…**:

- **Scarica un comune…** elenca i comuni già pronti nel repository del programma (oggi Capri) e li scarica nell'archivio;
- **Togli un comune…** cancella dall'archivio gli originali di un comune;
- **Agganci…** risolve l'aggancio dei comuni con originali ancora fuori dalla mappa, ed **esporta** o **importa** un aggancio in un piccolo file (.aggancio.json) da passare a un collega o da aggiungere al repository degli originali;
- **Apri la cartella** mostra l'archivio sul computer.

Per ogni comune l'elenco dice quanti originali sono sulla mappa, quanti sono senza aggancio e quale aggancio si usa.

Gli originali caricati con le versioni precedenti, e quelli di Capri che erano inclusi nel programma, vengono spostati da soli nella cartella del loro comune.

## Perché non vedo gli originali
Gli originali in coordinate catastali (Cassini-Soldner) compaiono sulla mappa solo quando il comune ha un **aggancio**, cioè il legame tra le sue coordinate catastali e quelle della mappa. Senza aggancio restano nell'archivio ma non vengono disegnati, e aprendo **Impianto** il programma lo spiega con una finestra di aiuto che propone le soluzioni:

- **Usa l'aggancio pronto**: per i comuni del repository (oggi Capri) c'è un aggancio già verificato sui punti fiduciali; scaricando il comune viene aggiunto da solo;
- **Aggancio automatico**: sovrappone i tratti dell'originale alle particelle attuali (precisione 1-2 m);
- **Carica i CXF**: i fogli CXF in coordinate catastali danno l'aggancio più preciso. L'aggancio si calcola confrontando le particelle del CXF con quelle della mappa online dell'Agenzia: se in quel momento l'Agenzia non risponde, il CXF resta caricato e il programma ritenta da solo, dopo l'avvio e ogni 10 minuti, avvisando quando ci riesce. Gli allegati in Gauss-Boaga e i file in ETRS89 non danno aggancio;
- la finestra **Cassini-Soldner: punti fiduciali…**, con 2-3 punti fiduciali delle monografie.

Ogni originale usa l'aggancio del suo foglio, se c'è; altrimenti quello calcolato dal CXF del foglio più vicino (entro 3 km), poi quello attivo del comune. Nella **Scheda e centra…** la colonna **Aggancio** dice quale si usa e avvisa quando viene da un altro foglio (possibili scarti di qualche decimetro).

## Sulla mappa
Gli originali si posizionano con l'aggancio Cassini-Soldner del comune. La trasparenza si regola nel pannello o nel pannello **Strati**.

**Carta bianca** (pannello "Contenuto ed esportazione"): il colore della carta viene stimato zona per zona e tolto, così il giallo e le macchie del foglio antico diventano bianco mentre l'inchiostro e le campiture rosse dei fabbricati restano. Con la **carta trasparente** si parte dalla carta sbiancata e diventano trasparenti solo i pixel quasi bianchi: il rosso dei fabbricati resta pieno.

Con il catasto attuale a sole linee sopra gli originali, le **campiture dei fabbricati attuali** si colorano di azzurro (o verde, viola, grigio, nessuna, arancio a scelta), per non confonderle con il rosso dei fabbricati dell'impianto.

Quando ci sono originali nella parte di mappa visibile compare la banda del confronto. **Va bene, chiudi** tiene l'originale sotto e il catasto di oggi sopra e nasconde la banda; si richiama da **Altri comandi…** → **Mostra la banda del confronto**. **Esci dal confronto** invece spegne gli originali.

Da **Originali d'impianto…** → **Altri comandi…**:

- **Mostra o nascondi i fogli** elenca i fogli caricati con una casella ciascuno: senza spunta il foglio resta caricato ma non viene disegnato, né sulla mappa né nelle esportazioni.
- **Scheda dei metadati e centra su un foglio** apre una tabella con i metadati che l'Agenzia fornisce con ogni foglio (ufficio, scala, data dell'orientamento, scarto medio e massimo della georeferenziazione, sistema del file, dimensione del pixel) e lo stato nel programma; poi si può centrare la mappa su un foglio già posizionato.

## Aggancio automatico
Per un comune senza CXF né origine, **Aggancio automatico** sovrappone i tratti d'inchiostro dell'originale ai confini delle particelle attuali e cerca spostamento, rotazione e scala. Se la sovrapposizione è netta propone di salvare l'aggancio per il comune.

La precisione è quella del disegno, in genere 1-2 m: va bene per vedere l'originale; per i lavori precisi è preferibile l'aggancio dai CXF o dai fiduciali, che il programma usa quando c'è.

## Riorientamento a mano
Quando un foglio non cade bene sulla mappa (aggancio approssimato, foglio deformato), **Riorienta un foglio su punti di appoggio** lo sposta a mano:

1. scegli il foglio;
2. per ogni punto, un clic su un punto riconoscibile dell'**originale** (incrocio di confini, spigolo di un fabbricato) e un clic sullo stesso punto della **mappa attuale**, che si aggancia allo spigolo più vicino;
3. con almeno 2 punti premi **Calcola**: con 3 o più vedi lo scarto di ciascun punto.

La correzione (rotazione, scala e spostamento) vale solo per quel foglio, resta salvata e si toglie dallo stesso comando. Non cambia l'aggancio Cassini-Soldner del comune.

## Confronto con la mappa attuale
**Confronto con la mappa attuale** ricalca i tratti d'inchiostro del foglio e li confronta con le particelle e il bordo del foglio attuali dell'Agenzia: sulla mappa i tratti entro 2 m sono **verdi**, quelli più lontani **rossi**; una tabella dà la quota dei tratti entro 1, 2 e 5 m. Testi, tratteggi e simboli dell'originale finiscono tra i tratti diversi: contano soprattutto le linee lunghe. Lo strato si spegne dal pannello **Strati**.

## Ricalco in DXF
**Ricalco del foglio in DXF** trasforma i tratti d'inchiostro in polilinee (layer ORIGINALE_RICALCO) e le salva in DXF, in UTM oppure nelle coordinate del file dell'Agenzia (catastali o Gauss-Boaga). Dopo un confronto, in UTM, i tratti diversi vanno sul layer ORIGINALE_DIVERSO e le linee attuali su MAPPA_ATTUALE. Il ricalco è automatico: va controllato, e non sostituisce un rilievo.
