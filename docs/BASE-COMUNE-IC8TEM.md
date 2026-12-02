# Base comune dei programmi IC8TEM: gruppo A nella prossima versione di CADASTRAL-MAP

Decisione di IC8TEM del 2/12/2026: le modifiche interessanti dei port di **VU2CPL** (Manoj Kumar R:
[JTDX-VU](https://github.com/vu2cpl/jtdx-vu) e [MSHV per macOS](https://github.com/vu2cpl/mshv-macos-port), GPLv3)
vanno di base in tutti i suoi programmi. Il **gruppo A** entra nella **prossima versione** di CADASTRAL-MAP.
Sono idee: il codice si scrive da capo. Crediti a VU2CPL nel README, nel wiki (se c'è) e nell'About,
dicendo che sono idee.

Già fatti, da prendere come esempio: MSHV-IC8TEM 2.76.7-ic8tem.39 (V1-V6, `src/mshv_ic8tem_base.h`,
`src/HvUpdate/mshv_updater.cpp`) e MadModem IC8TEM (ramo `base-comune-vu2cpl` di ic8tem/MM).
Il gruppo C (TX tardiva, spia del modo della radio, cambio banda che spegne gli automatismi, «ignora» e
«ferma e metti in coda») NON è stato approvato: non proporlo.

Stato visto il 2/12/2026 sul commit 43a564b; chi fa la prossima versione lo verifica nel codice.

| # | Requisito | In CADASTRAL-MAP |
|---|---|---|
| V1 | Impostazioni che non perdono le chiavi che non conoscono: chi riscrive il file delle impostazioni conserva le voci che non sa leggere (scritte da una versione più nuova o più vecchia, o da un'altra copia o da un altro programma sullo stesso file). Se due programmi o due copie scrivono lo stesso file: rileggerlo al salvataggio e scrivere solo le chiavi cambiate. | NON ANCORA: le impostazioni si scrivono intere con `JsonSerializer.Serialize(this)` e le chiavi sconosciute si perdono. Basta una proprietà `[JsonExtensionData] public Dictionary<string, JsonElement>? Altre { get; set; }` nella classe delle impostazioni: System.Text.Json conserva da sola le voci che non conosce (src/CadastralMap.Core/Config/AppSettings.cs). |
| V2 | Controllo degli aggiornamenti: se GitHub non risponde il controllo automatico tace e riprova dopo un'ora; versioni in ordine anche con rc, beta o numero di collaudo (1.0.3 < 1.0.10; rc1 < rc2 < finale); le compilazioni di sviluppo (Debug o fatte a mano, senza il numero della CI) non controllano da sole; la finestra aperta dal controllo automatico non ruba la tastiera (non si attiva) e Invio non installa (predefinito «Più tardi»); un controllo fatto a mano la porta davanti. | DA CONFRONTARE con src/CadastralMap.App/Piattaforma/Aggiornamenti.cs. |
| V3 | Versione esatta, con il numero di collaudo o la rc, nel titolo della finestra e nell'About. | Titolo con `AppServices.Version`: GIÀ COSÌ se comprende il numero di collaudo; About DA VERIFICARE. |
| V4 | Errori di rete nel riquadro o nella barra di stato, con l'ora dell'ultimo invio o collegamento riuscito e un pulsante Riconnetti dove c'è un collegamento; mai una finestra a ogni errore; indirizzi e porte controllati quando si esce dal campo, non a ogni tasto. | Servizi WMS/WFS dell'Agenzia delle Entrate: errori nella barra di stato con l'ora dell'ultima risposta riuscita, mai finestre a ogni errore (ci sono circa 8 finestre di messaggio nel codice). |
| V5 | Riconnessione automatica ogni 5 s dei collegamenti che cadono (CAT di rete, TCI, cluster, MQTT...), con la trasmissione fermata dove c'è, un messaggio di stato e il ritorno all'ultima frequenza dove serve. Controllo dell'audio ricevuto: 10 s senza audio (trasmissione esclusa) → lo richiede una volta, poi lo segnala; un messaggio quando torna. | NON SERVE (niente collegamenti continui; i nuovi tentativi ci sono già). |
| V6 | Schermi piccoli: finestre e impostazioni che stanno in 1366×768 e scorrono. La rotella cambia caselle numeriche e tendine solo dopo un clic sul campo: scorrendo una pagina non si cambia niente per sbaglio. Nei comandi di lavoro (frequenza, zoom, mappe, grafici) la rotella resta com'è. | Circa 5 caselle numeriche e 14 tendine: rotella dopo un clic; la mappa tiene la rotella. |
| V7 | Righe nuove di serie (frequenze, bande, modi, voci di elenchi) aggiunte una volta sola agli elenchi che l'utente ha già personalizzato, senza rimettere quelle che ha cancellato (si tiene l'elenco delle voci di serie già proposte). | DA VERIFICARE: elenchi di serie (scale, livelli). |
