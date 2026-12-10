using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CadastralMap.App.Export;
using CadastralMap.App.Map;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Config;
using CadastralMap.Core.Export;
using CadastralMap.Core.Geo;

namespace CadastralMap.App.Views;

// Originali d'impianto (archivio per comune, riorientamento, confronto e ricalco) e aiuto ai tipi mappali.
public sealed partial class MainWindow
{
    // ================================================================== presa di un punto sulla mappa

    private TaskCompletionSource<(double E, double N)?>? _presa;
    private bool _presaSpigolo;

    /// <summary>
    /// Aspetta un clic sulla mappa e restituisce il punto in UTM del fuso della vista (null con Esc).
    /// Con <paramref name="spigolo"/> il clic si aggancia al vertice della mappa catastale più vicino (entro 12 pixel).
    /// </summary>
    private async Task<(double E, double N)?> PrendiPunto(string messaggio, bool spigolo)
    {
        AnnullaPresa();
        var presa = new TaskCompletionSource<(double E, double N)?>();
        _presa = presa;
        _presaSpigolo = spigolo;
        if (spigolo) await AggiornaVerticiAggancio(true);
        // nel frattempo la presa può essere stata annullata (Esc, Interrompi, Esci dal confronto)
        if (_presa != presa) return await presa.Task;
        _searchStatus.Text = messaggio + " (Esc o \"Interrompi\" per finire)";
        _map.Cursor = new Cursor(StandardCursorType.Cross);
        _bandaInterrompi.IsVisible = true;
        AggiornaBandaImpianto();
        return await presa.Task;
    }

    private void AnnullaPresa()
    {
        var p = _presa;
        _presa = null;
        _map.Cursor = Cursor.Default;
        _bandaInterrompi.IsVisible = false;
        AggiornaBandaImpianto();
        p?.TrySetResult(null);
    }

    private Task RisolviPresa(double e, double n)
    {
        var p = _presa!;
        _presa = null;
        _map.Cursor = Cursor.Default;
        _bandaInterrompi.IsVisible = false;
        AggiornaBandaImpianto();
        if (_presaSpigolo && _map.VerticiAggancio.Count > 0)
        {
            double tol = 12 * _map.View.Mpp, best = tol * tol;
            foreach (var v in _map.VerticiAggancio)
            {
                double d = (v.E - e) * (v.E - e) + (v.N - n) * (v.N - n);
                if (d < best) { best = d; (e, n) = (v.E, v.N); }
            }
        }
        p.TrySetResult((e, n));
        return Task.CompletedTask;
    }

    // ================================================================== archivio per comune

    private async Task ArchivioOriginali()
    {
        while (true)
        {
            var comuni = OriginaliService.ComuniInArchivio();
            string elenco = comuni.Count == 0 ? "L'archivio è vuoto."
                : string.Join("\n", comuni.Select(c => $"• {c.Nome} ({c.Codice}): {c.Fogli} {(c.Fogli == 1 ? "foglio" : "fogli")}, {MB(c.Byte)}\n    {StatoAggancioComune(c.Codice)}"));
            bool senza = _oiSenzaAggancio.Any(o => o.Sistema == SistemaOi.CassiniSoldner);
            var pulsanti = new[] { "Scarica un comune…", "Togli un comune…", "Agganci…", "Apri la cartella", "Chiudi" };
            var r = await Dialogs.Ask(this, "Archivio degli originali d'impianto",
                "Ogni comune ha la sua cartella nell'archivio, sul computer. Gli originali si aggiungono caricando gli zip dell'Agenzia oppure " +
                "scaricando i comuni già pronti dal repository del programma. Quelli in coordinate catastali si vedono sulla mappa solo se il comune ha un aggancio.\n\n" + elenco,
                pulsanti);
            if (r == "Scarica un comune…") await ScaricaComuneOriginali();
            else if (r == "Agganci…")
            {
                var sub = new List<string>();
                if (senza) sub.Add("Risolvi l'aggancio…");
                sub.AddRange(new[] { "Esporta un aggancio…", "Importa un aggancio…", "Indietro" });
                var ra = await Dialogs.Ask(this, "Agganci Cassini-Soldner",
                    "Un aggancio dice al programma dove stanno sulla mappa le coordinate catastali di un comune: senza, gli originali d'impianto di quel comune non si vedono.\n\n" +
                    (senza ? "• Risolvi l'aggancio: per i comuni con originali ancora fuori dalla mappa (aggancio pronto, automatico, CXF o punti fiduciali).\n" : "") +
                    "• Esporta un aggancio: lo salva in un piccolo file da passare a un collega o da aggiungere al repository degli originali.\n" +
                    "• Importa un aggancio: carica un file esportato da un altro computer.",
                    sub.ToArray());
                if (ra == "Risolvi l'aggancio…") { if (!await AiutoSenzaAggancio(_oiSenzaAggancio.ToList())) return; }
                else if (ra == "Esporta un aggancio…") await EsportaAggancio();
                else if (ra == "Importa un aggancio…") await ImportaAggancio();
            }
            else if (r == "Togli un comune…")
            {
                if (comuni.Count == 0) continue;
                var sc = await Dialogs.Scelte(this, "Togli un comune", "Gli originali del comune scelto vengono cancellati dall'archivio sul computer.",
                    Array.Empty<(string, bool, bool)>(), "Comune:", comuni.Select(c => $"{c.Nome} ({c.Codice}) – {c.Fogli} fogli").ToList());
                if (sc is not { Voce: >= 0 } v) continue;
                var com = comuni[v.Voce];
                if (!await Dialogs.Confirm(this, "Togli un comune", $"Cancellare dall'archivio i {com.Fogli} originali di {com.Nome}?", "Cancella", "Annulla")) continue;
                int n = OriginaliService.EliminaComune(com.Codice);
                AggiornaOriginali();
                _searchStatus.Text = $"Tolti {n} originali di {com.Nome} dall'archivio.";
            }
            else if (r == "Apri la cartella") { Directory.CreateDirectory(OriginaliService.CartellaUtente); Piattaforma.MostraFile(OriginaliService.CartellaUtente); }
            else return;
        }
    }

    /// <summary>Stato degli originali e dell'aggancio di un comune dell'archivio, in una riga.</summary>
    private string StatoAggancioComune(string codice)
    {
        bool Eq(string a) => string.Equals(a, codice, StringComparison.OrdinalIgnoreCase);
        var oi = OriginaliService.Tutti.Where(o => Eq(o.Comune)).ToList();
        int sulla = oi.Count(o => _oiPosizionati.Any(p => p.Oi.NomeMappa == o.NomeMappa));
        int senza = oi.Count(o => _oiSenzaAggancio.Contains(o));
        int nascosti = oi.Count(o => S.OriginaliNascosti.Contains(o.NomeMappa, StringComparer.OrdinalIgnoreCase));
        var ags = S.AgganciCassini.Where(a => a.CodiceComune != null && Eq(a.CodiceComune)).ToList();
        string ag = ags.Count switch
        {
            0 => S.OriginiCassini.ContainsKey(codice) ? "aggancio dall'origine catastale" : "nessun aggancio",
            1 => "aggancio: " + ags[0].Nome,
            _ => $"{ags.Count} agganci ({string.Join(", ", ags.Take(3).Select(a => a.Nome))}{(ags.Count > 3 ? "…" : "")})",
        };
        string t = $"sulla mappa {sulla} su {oi.Count}" + (senza > 0 ? $", {senza} senza aggancio" : "") + (nascosti > 0 ? $", {nascosti} nascosti" : "") + " – " + ag;
        if (S.FogliCxf.Any(f => Eq(f.Comune) && f.AggancioDaRifare))
            t += " – CXF in attesa della mappa online dell'Agenzia: l'aggancio si ritenta da solo ogni 10 minuti";
        return t;
    }

    /// <summary>Salva un aggancio del comune in un file, per un collega o per il repository degli originali.</summary>
    private async Task EsportaAggancio()
    {
        var ags = S.AgganciCassini.Where(a => !string.IsNullOrEmpty(a.CodiceComune) && (a.Fissi != null || a.Punti.Count(p => p.Usa && p.Completo) >= 2)).ToList();
        if (ags.Count == 0) { await Dialogs.Info(this, "Esporta un aggancio", "Non ci sono agganci completi da esportare."); return; }
        string Voce(AggancioCassini a) => $"{AppServices.Comuni.ByCode(a.CodiceComune!)?.Nome ?? a.CodiceComune} – {a.Nome}";
        var sc = await Dialogs.Scelte(this, "Esporta un aggancio",
            "L'aggancio va in un piccolo file (.aggancio.json) con i punti in coordinate catastali e geografiche, o i parametri calcolati dal CXF. " +
            "Un collega lo carica con \"Importa un aggancio…\"; lo stesso contenuto può andare nell'indice degli originali del repository.",
            Array.Empty<(string, bool, bool)>(), "Aggancio:", ags.Select(Voce).ToList());
        if (sc is not { Voce: >= 0 } v) return;
        var a = ags[v.Voce];
        var nomeFile = string.Concat($"{a.CodiceComune} {a.Nome}".Select(ch => char.IsLetterOrDigit(ch) || ch is ' ' or '-' or '_' ? ch : '_')).Trim();
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Esporta l'aggancio", SuggestedFileName = nomeFile + AggancioFile.Estensione, DefaultExtension = "json",
            FileTypeChoices = new[] { new FilePickerFileType("Aggancio di CADASTRAL-MAP") { Patterns = new[] { "*.json" } } },
        });
        var path = file?.TryGetLocalPath();
        if (path == null) return;
        try
        {
            await File.WriteAllTextAsync(path, AggancioFile.Scrivi(a), new UTF8Encoding(false));
            _searchStatus.Text = $"Aggancio «{a.Nome}» salvato in {Path.GetFileName(path)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await Dialogs.Info(this, "Esporta un aggancio", "File non scritto: " + ex.Message);
        }
    }

    /// <summary>Carica un aggancio da un file esportato da un altro computer e riposiziona gli originali del comune.</summary>
    private async Task ImportaAggancio()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Aggancio di CADASTRAL-MAP (.aggancio.json)",
            FileTypeFilter = new[] { new FilePickerFileType("Aggancio di CADASTRAL-MAP") { Patterns = new[] { "*.json" } } },
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path == null) return;
        AggancioCassini a;
        try
        {
            if (new FileInfo(path).Length > 2_000_000) throw new FormatException("il file è troppo grande per essere un aggancio.");
            a = AggancioFile.Leggi(await File.ReadAllTextAsync(path));
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            await Dialogs.Info(this, "Importa un aggancio", "Aggancio non letto: " + ex.Message);
            return;
        }
        var comune = AppServices.Comuni.ByCode(a.CodiceComune!);
        string nomeComune = comune?.Nome ?? a.CodiceComune!;
        var uguale = S.AgganciCassini.FirstOrDefault(x => x.Nome == a.Nome);
        if (uguale != null)
        {
            if (!await Dialogs.Confirm(this, "Importa un aggancio", $"C'è già un aggancio «{a.Nome}». Sostituirlo con quello del file?", "Sostituisci", "Annulla")) return;
            S.AgganciCassini.Remove(uguale);
        }
        S.AgganciCassini.Add(a);
        S.Save();
        AggiornaCassini();
        AggiornaOriginali();
        int sulla = _oiPosizionati.Count(p => string.Equals(p.Oi.Comune, a.CodiceComune, StringComparison.OrdinalIgnoreCase));
        await Dialogs.Info(this, "Importa un aggancio",
            $"Aggancio «{a.Nome}» di {nomeComune} caricato" + (a.Fonte is { Length: > 0 } f ? $" ({f})" : "") + "." +
            (sulla > 0 ? $"\n\nOriginali d'impianto di {nomeComune} sulla mappa: {sulla}." : $"\n\nNell'archivio non ci sono ancora originali di {nomeComune}: compariranno appena li carichi."));
    }

    /// <summary>Ritenta l'aggancio dei CXF catastali rimasti senza perché l'Agenzia non rispondeva; se riesce riposiziona gli originali.</summary>
    private bool _riprovaInCorso;
    private async Task RiprovaAgganciCxfAsync()
    {
        if (_riprovaInCorso || !S.FogliCxf.Any(f => f.AggancioDaRifare)) return;
        _riprovaInCorso = true;
        try
        {
            var fatti = await CxfImport.RiprovaAgganciAsync();
            if (fatti.Count == 0) return;
            AggiornaCxf();
            AggiornaCassini();
            AggiornaOriginali();
            _searchStatus.Text = "Aggancio dei CXF calcolato ora che la mappa online risponde: " + string.Join(", ", fatti) + ".";
            await Dialogs.Info(this, "Aggancio dei CXF",
                "La mappa online dell'Agenzia ora risponde: l'aggancio Cassini-Soldner è stato calcolato per\n" + string.Join("\n", fatti.Select(x => "• " + x)) +
                "\n\nGli originali d'impianto di questi comuni, se sono nell'archivio, ora sono sulla mappa.");
        }
        catch (Exception ex) { CrashLog.Write(ex); }
        finally { _riprovaInCorso = false; }
    }

    private static string MB(long b) => b >= 1_000_000 ? (b / 1_000_000.0).ToString("0.0", CultureInfo.GetCultureInfo("it-IT")) + " MB" : (b / 1000.0).ToString("0", CultureInfo.GetCultureInfo("it-IT")) + " kB";

    private async Task ScaricaComuneOriginali()
    {
        IReadOnlyList<OriginaliService.ComuneScaricabile> indice;
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        try
        {
            _searchStatus.Text = "Leggo l'elenco dei comuni scaricabili…";
            indice = await OriginaliService.IndiceRemoto(cts.Token);
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            _searchStatus.Text = "";
            await Dialogs.Info(this, "Scarica un comune", "Elenco non raggiungibile: " + ex.Message);
            return;
        }
        _searchStatus.Text = "";
        if (indice.Count == 0) { await Dialogs.Info(this, "Scarica un comune", "Nel repository non ci sono comuni scaricabili."); return; }
        var presenti = OriginaliService.ComuniInArchivio().Select(c => c.Codice).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sc = await Dialogs.Scelte(this, "Scarica un comune",
            "Originali d'impianto pronti nel repository del programma. Fonte: © Agenzia delle Entrate; prima di ridistribuirli a terzi verifica le condizioni d'uso dell'Agenzia.",
            Array.Empty<(string, bool, bool)>(), "Comune:",
            indice.Select(c => $"{c.Nome} ({c.Codice}{(c.Provincia.Length > 0 ? ", " + c.Provincia : "")}) – {c.Fogli.Count} fogli, {MB(c.Byte)}{(presenti.Contains(c.Codice) ? " – già nell'archivio" : "")}").ToList());
        if (sc is not { Voce: >= 0 } v) return;
        var com = indice[v.Voce];
        try
        {
            var prog = new Progress<string>(m => _searchStatus.Text = $"{com.Nome}: {m}");
            int n = await OriginaliService.ScaricaComune(com, prog, cts.Token);
            bool agg = AggiungiAggancioPronto(com);
            AggiornaOriginali();
            _searchStatus.Text = $"{com.Nome}: {n} originali nell'archivio.";
            var senza = _oiSenzaAggancio.Where(o => string.Equals(o.Comune, com.Codice, StringComparison.OrdinalIgnoreCase)).ToList();
            await Dialogs.Info(this, "Scarica un comune",
                $"Scaricati {n} originali di {com.Nome}." +
                (agg ? $"\n\nAggiunto anche l'aggancio Cassini-Soldner del comune ({com.Aggancio!.Nome}): gli originali sono già sulla mappa." : ""));
            if (senza.Count > 0) await AiutoSenzaAggancio(senza);
            if (OriginaliService.Tutti.FirstOrDefault(o => string.Equals(o.Comune, com.Codice, StringComparison.OrdinalIgnoreCase) && _oiPosizionati.Any(p => p.Oi.NomeMappa == o.NomeMappa)) is { } primo)
                CentraSuOriginale(primo);
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException or IOException)
        {
            _searchStatus.Text = "";
            await Dialogs.Info(this, "Scarica un comune", "Scaricamento non riuscito: " + ex.Message);
        }
    }

    /// <summary>Aggiunge l'aggancio Cassini-Soldner che il repository fornisce per il comune, se il comune non ne ha già uno.</summary>
    private bool AggiungiAggancioPronto(OriginaliService.ComuneScaricabile com)
    {
        if (com.Aggancio == null) return false;
        if (S.AgganciCassini.Any(a => string.Equals(a.CodiceComune, com.Codice, StringComparison.OrdinalIgnoreCase))) return false;
        S.AgganciCassini.Add(com.Aggancio);
        S.Save();
        AggiornaCassini();
        return true;
    }

    /// <summary>
    /// Spiega perché alcuni originali non si vedono (manca l'aggancio Cassini-Soldner del comune) e propone le soluzioni.
    /// Restituisce false se l'utente ha scelto un'azione (il chiamante non deve proseguire con altre finestre).
    /// </summary>
    private async Task<bool> AiutoSenzaAggancio(List<OriginaleImpianto> senza, bool dopoCxf = false)
    {
        var comuni = senza.Where(o => o.Sistema == SistemaOi.CassiniSoldner).GroupBy(o => o.Comune).ToList();
        if (comuni.Count == 0) return true;
        string elenco = string.Join("\n", comuni.Select(g =>
            $"• {(AppServices.Comuni.ByCode(g.Key)?.Nome ?? (g.Key.Length > 0 ? g.Key : "comune non riconosciuto"))}: fogli {string.Join(", ", g.Select(o => o.Etichetta))}"));
        // il repository può avere un aggancio pronto per questi comuni
        IReadOnlyList<OriginaliService.ComuneScaricabile> indice = Array.Empty<OriginaliService.ComuneScaricabile>();
        try { using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20)); indice = await OriginaliService.IndiceRemoto(cts.Token); }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException) { }
        var pronti = indice.Where(c => c.Aggancio != null && comuni.Any(g => string.Equals(g.Key, c.Codice, StringComparison.OrdinalIgnoreCase))).ToList();

        var pulsanti = new List<string>();
        if (pronti.Count > 0) pulsanti.Add("Usa l'aggancio pronto");
        pulsanti.Add("Aggancio automatico");
        pulsanti.Add(dopoCxf ? "Ricarica i CXF…" : "Carica i CXF…");
        pulsanti.Add("Guida");
        pulsanti.Add("Più tardi");
        var r = await Dialogs.Ask(this, "Perché alcuni originali non si vedono",
            "Questi originali d'impianto sono caricati ma non compaiono sulla mappa:\n" + elenco + "\n\n" +
            "Sono disegnati nelle coordinate catastali del comune (Cassini-Soldner), un sistema locale che va «agganciato» alle coordinate della mappa. " +
            "Finché il comune non ha un aggancio, il programma non sa dove metterli.\n\n" +
            (dopoCxf ? "I CXF appena caricati non hanno dato l'aggancio. Succede in due casi:\n" +
                       "• il CXF di quel foglio non è in coordinate catastali (Cassini-Soldner): gli allegati in Gauss-Boaga o i file in ETRS89 non servono per l'aggancio;\n" +
                       "• la mappa online dell'Agenzia non ha risposto per quel foglio: l'aggancio si calcola confrontando le particelle del CXF con quelle online. " +
                       "In questo caso ricarica gli stessi CXF più tardi: i file vanno bene.\n" +
                       "Il motivo preciso è scritto, foglio per foglio, nel riepilogo dell'importazione dei CXF.\n\n" : "") +
            "Come risolvere:\n" +
            (pronti.Count > 0 ? "• Usa l'aggancio pronto: per " + string.Join(", ", pronti.Select(c => c.Nome)) + " il programma ha già un aggancio verificato sui punti fiduciali.\n" : "") +
            "• Aggancio automatico: sovrappone i tratti dell'originale alle particelle attuali e trova la posizione da solo (precisione 1-2 m, qualche secondo per foglio).\n" +
            "• Carica i CXF: i fogli CXF in coordinate catastali scaricati dall'Agenzia danno l'aggancio più preciso.\n" +
            "• In alternativa, la finestra \"Cassini-Soldner: punti fiduciali…\" con le coordinate di 2-3 punti fiduciali dalle monografie.",
            pulsanti.ToArray());
        switch (r)
        {
            case "Usa l'aggancio pronto":
                foreach (var c in pronti) AggiungiAggancioPronto(c);
                AggiornaOriginali();
                var primo = OriginaliService.Tutti.FirstOrDefault(o => pronti.Any(c => c.Codice == o.Comune) && _oiPosizionati.Any(p => p.Oi.NomeMappa == o.NomeMappa));
                if (primo != null) CentraSuOriginale(primo);
                _searchStatus.Text = $"Aggancio aggiunto: {_oiPosizionati.Count} originali sulla mappa.";
                return false;
            case "Aggancio automatico": await AgganciaOriginaliAutomatico(senza); return false;
            case "Carica i CXF…": case "Ricarica i CXF…": await CaricaCxf(); return false;
            case "Guida": new GuidaWindow("Originali d'impianto").Show(this); return false;
            default: return true;
        }
    }

    // ================================================================== posizione degli originali

    /// <summary>Applica la correzione a mano a un punto in gradi.</summary>
    private static (double Lat, double Lon) Corretto(CorrezioneOriginale c, (double Lat, double Lon) p)
    {
        var (e, n) = Crs.ToUtm(c.Zona, p.Lat, p.Lon);
        double e2 = c.A * e - c.B * n + c.C, n2 = c.B * e + c.A * n + c.D;
        return Crs.FromUtm(c.Zona, e2, n2);
    }

    /// <summary>Dal pixel dell'immagine dell'originale (colonna, riga) all'UTM del fuso, con la posizione attuale sulla mappa.</summary>
    private static Func<double, double, PointD> PixelInUtm(OiSullaMappa m, int zona)
    {
        var (e0, n0) = Crs.ToUtm(zona, m.TL.Lat, m.TL.Lon);
        var (e1, n1) = Crs.ToUtm(zona, m.TR.Lat, m.TR.Lon);
        var (e2, n2) = Crs.ToUtm(zona, m.BL.Lat, m.BL.Lon);
        double ux = (e1 - e0) / m.W, uy = (n1 - n0) / m.W, vx = (e2 - e0) / m.H, vy = (n2 - n0) / m.H;
        return (c, r) => new PointD(e0 + ux * c + vx * r, n0 + uy * c + vy * r);
    }

    private async Task<(OriginaleImpianto Oi, OiSullaMappa Map)?> ScegliOriginalePosizionato(string titolo, string messaggio)
    {
        if (_oiPosizionati.Count == 0)
        {
            await Dialogs.Info(this, titolo, "Non ci sono originali d'impianto sulla mappa: caricali o scaricali, e controlla che il comune abbia l'aggancio.");
            return null;
        }
        // proposto per primo quello sotto il centro della vista
        var (clat, clon) = _map.View.CenterLatLon;
        var lista = _oiPosizionati.OrderBy(p => Math.Pow((p.Map.TR.Lat + p.Map.BL.Lat) / 2 - clat, 2) + Math.Pow((p.Map.TR.Lon + p.Map.BL.Lon) / 2 - clon, 2)).ToList();
        var sc = await Dialogs.Scelte(this, titolo, messaggio, Array.Empty<(string, bool, bool)>(), "Foglio:",
            lista.Select(p => NomeOriginale(p.Oi) + (S.CorrezioniOriginali.ContainsKey(p.Oi.NomeMappa) ? " – posizione corretta a mano" : "")).ToList());
        return sc is { Voce: >= 0 } v ? lista[v.Voce] : null;
    }

    // ================================================================== riorientamento a mano

    private async Task RiorientaOriginale()
    {
        if (await ScegliOriginalePosizionato("Riorienta un originale",
                "Scegli il foglio da riorientare. Poi, per ogni punto di appoggio, un clic su un punto riconoscibile dell'originale " +
                "(incrocio di confini, spigolo di un fabbricato) e un clic sullo stesso punto della mappa attuale, che si aggancia allo spigolo più vicino.") is not { } sel) return;
        var o = sel.Oi;
        S.CorrezioniOriginali.TryGetValue(o.NomeMappa, out var vecchia);
        if (vecchia != null)
        {
            var r0 = await Dialogs.Ask(this, "Riorienta un originale",
                $"{NomeOriginale(o)} ha già una correzione a mano ({vecchia.Punti} punti, scarto quadratico medio {vecchia.ScartoQuadraticoMedio.ToString("0.00", It)} m, del {vecchia.Data:dd/MM/yyyy}).",
                "Aggiungi una correzione", "Togli la correzione", "Annulla");
            if (r0 == "Togli la correzione")
            {
                S.CorrezioniOriginali.Remove(o.NomeMappa); S.Save();
                AggiornaOriginali();
                _searchStatus.Text = $"{o.NomeMappa}: tolta la correzione a mano.";
                return;
            }
            if (r0 != "Aggiungi una correzione") return;
        }
        int zona = vecchia?.Zona ?? _map.View.Zone;
        var coppie = new List<(double E, double N, double Est, double Nord)>();
        var segni = new List<MapControl.LineaEvidenza>();
        _map.Evidenze["riorienta"] = segni;
        (double, double) InZona((double E, double N) p) { var (la, lo) = Crs.FromUtm(_map.View.Zone, p.E, p.N); return Crs.ToUtm(zona, la, lo); }
        try
        {
            while (true)
            {
                int k = coppie.Count + 1;
                var a = await PrendiPunto($"Punto {k}: fai clic su un punto riconoscibile dell'ORIGINALE", false);
                if (a == null) break;
                var b = await PrendiPunto($"Punto {k}: ora fai clic sullo stesso punto della MAPPA ATTUALE", true);
                if (b == null) break;
                var (ea, na) = InZona(a.Value); var (eb, nb) = InZona(b.Value);
                coppie.Add((ea, na, eb, nb));
                var la = Crs.FromUtm(_map.View.Zone, a.Value.E, a.Value.N); var lb = Crs.FromUtm(_map.View.Zone, b.Value.E, b.Value.N);
                segni.Add(new MapControl.LineaEvidenza(new() { la, lb }, Color.FromRgb(0xE0, 0x10, 0xC0), 2.0));
                _map.InvalidateVisual();
                if (coppie.Count >= 2)
                {
                    var r = await Dialogs.Ask(this, "Riorienta un originale",
                        $"{coppie.Count} punti di appoggio presi. Con 2 punti la correzione passa esattamente per i punti; con 3 o più vedi lo scarto di ciascuno.",
                        "Aggiungi un punto", "Calcola", "Annulla");
                    if (r == "Calcola") break;
                    if (r != "Aggiungi un punto") { coppie.Clear(); break; }
                }
            }
            if (coppie.Count < 2)
            {
                _searchStatus.Text = coppie.Count == 0 ? "" : "Riorientamento annullato: servono almeno 2 punti di appoggio.";
                return;
            }
            var h = Helmert2D.Stima(coppie);
            if (h == null) { await Dialogs.Info(this, "Riorienta un originale", "Punti non adatti al calcolo (troppo vicini tra loro?)."); return; }
            var righe = coppie.Select((c, i) => new[]
            {
                (i + 1).ToString(It),
                h.Scarti.Count > i ? h.Scarti[i].ToString("0.00", It) : "–",
                Math.Sqrt((c.Est - c.E) * (c.Est - c.E) + (c.Nord - c.N) * (c.Nord - c.N)).ToString("0.00", It),
            }).ToList();
            new TabellaWindow("Riorientamento " + o.NomeMappa,
                $"Rotazione {h.RotazioneGradi.ToString("0.0000", It)}°, scala {h.Scala.ToString("0.000000", It)}, scarto quadratico medio {h.ScartoQuadraticoMedio.ToString("0.00", It)} m. " +
                "Spostamento: di quanto si muove ogni punto dell'originale.",
                new[] { "Punto", "Scarto (m)", "Spostamento (m)" }, righe).Show(this);
            var ok = await Dialogs.Ask(this, "Riorienta un originale",
                $"{NomeOriginale(o)}: rotazione {h.RotazioneGradi.ToString("0.000", It)}°, scala {h.Scala.ToString("0.00000", It)}, " +
                $"scarto quadratico medio {h.ScartoQuadraticoMedio.ToString("0.00", It)} m su {coppie.Count} punti.\n\n" +
                "La correzione vale solo per questo foglio e solo per la sua posizione sulla mappa e nelle esportazioni; " +
                "non cambia l'aggancio Cassini-Soldner del comune. Salvarla?",
                "Salva la correzione", "Annulla");
            if (ok != "Salva la correzione") return;
            // composizione con la correzione già presente: prima la vecchia, poi la nuova
            double A = h.A, B = h.B, C = h.C, D = h.D;
            if (vecchia != null)
                (A, B, C, D) = (h.A * vecchia.A - h.B * vecchia.B, h.A * vecchia.B + h.B * vecchia.A,
                                h.A * vecchia.C - h.B * vecchia.D + h.C, h.B * vecchia.C + h.A * vecchia.D + h.D);
            S.CorrezioniOriginali[o.NomeMappa] = new CorrezioneOriginale
            {
                Zona = zona, A = A, B = B, C = C, D = D,
                Punti = coppie.Count + (vecchia?.Punti ?? 0), ScartoQuadraticoMedio = h.ScartoQuadraticoMedio, Data = DateTime.Now,
            };
            S.Save();
            AggiornaOriginali();
            _searchStatus.Text = $"{o.NomeMappa}: posizione corretta su {coppie.Count} punti di appoggio.";
        }
        finally
        {
            AnnullaPresa();
            _map.Evidenze.Remove("riorienta");
            _map.InvalidateVisual();
        }
    }

    // ================================================================== ricalco e confronto

    /// <summary>Maschera d'inchiostro dell'originale, ridotta a circa <paramref name="metriPixel"/> metri per pixel.</summary>
    private static (bool[] Ink, int W, int H, double Sx, double Sy) MascheraInchiostro(OriginaleImpianto o, double metriPixel)
    {
        using var codec = SkiaSharp.SKCodec.Create(o.FileImmagine) ?? throw new InvalidDataException("Immagine non leggibile: " + Path.GetFileName(o.FileImmagine));
        double mpp = Math.Sqrt(o.A * o.A + o.D * o.D);
        float fattore = (float)Math.Clamp(mpp / metriPixel, 1.0 / 8, 1.0);
        var dim = codec.GetScaledDimensions(fattore);
        var info = new SkiaSharp.SKImageInfo(dim.Width, dim.Height, SkiaSharp.SKColorType.Gray8, SkiaSharp.SKAlphaType.Opaque);
        using var bmp = new SkiaSharp.SKBitmap(info);
        var res = codec.GetPixels(info, bmp.GetPixels());
        if (res is not (SkiaSharp.SKCodecResult.Success or SkiaSharp.SKCodecResult.IncompleteInput)) throw new InvalidDataException("Immagine non leggibile: " + res);
        var px = bmp.GetPixelSpan();
        var ist = new int[256];
        foreach (var v in px) ist[v]++;
        int meta = px.Length / 2, acc = 0, mediana = 255;
        for (int i = 0; i < 256; i++) { acc += ist[i]; if (acc >= meta) { mediana = i; break; } }
        int soglia = Math.Max(20, mediana - 70);
        var ink = new bool[px.Length];
        for (int i = 0; i < px.Length; i++) ink[i] = px[i] < soglia;
        return (ink, dim.Width, dim.Height, (double)o.Larghezza / dim.Width, (double)o.Altezza / dim.Height);
    }

    /// <summary>Segmenti delle particelle e del bordo del foglio attuali, in UTM del fuso, dal servizio dell'Agenzia.</summary>
    private async Task<List<(PointD, PointD)>?> LatiMappaAttuale(OriginaleImpianto o, int zona, CancellationToken ct)
    {
        var comune = AppServices.Comuni.ByCode(o.Comune);
        if (comune == null) return null;
        var fogli = await AppServices.Catasto.FogliAsync(comune, ct);
        string mappa = o.NomeMappa.Length >= 11 ? o.NomeMappa[..11] : o.NomeMappa;
        var fg = fogli.FirstOrDefault(f => string.Equals(f.RefText, mappa, StringComparison.OrdinalIgnoreCase))
                 ?? fogli.FirstOrDefault(f => f.Ref is { } rf && rf.Foglio == o.Foglio);
        if (fg == null) return null;
        var bb = fg.Polygons.Select(p => p.Bounds).Aggregate((a, b) => a.Union(b));
        var particelle = await AppServices.Ade.GetFeaturesAsync("CP:CadastralParcel", bb, ct);
        particelle = particelle.Where(p => p.Ref is { } rp && rp.CodiceComune == o.Comune && rp.Foglio == fg.Ref!.Foglio && rp.Allegato == fg.Ref.Allegato).ToList();
        var lati = new List<(PointD, PointD)>();
        foreach (var f in particelle.Append(fg))
            foreach (var poly in f.Polygons)
                foreach (var ring in poly.Rings)
                    for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                    {
                        var (e1, n1) = Crs.ToUtm(zona, ring[j].Y, ring[j].X); var (e2, n2) = Crs.ToUtm(zona, ring[i].Y, ring[i].X);
                        lati.Add((new PointD(e1, n1), new PointD(e2, n2)));
                    }
        return lati;
    }

    private sealed record EsitoRicalco(OriginaleImpianto Oi, int Zona, List<PointD[]> Utm, List<PointD[]> Originale,
                                       RicalcoOi.Confronto? Confronto, List<(PointD, PointD)>? Mappa);

    /// <summary>Ricalca l'originale scelto (in UTM e nel sistema del file) e, se richiesto, lo confronta con la mappa attuale.</summary>
    private async Task<EsitoRicalco?> EseguiRicalco(string titolo, bool confronta)
    {
        if (await ScegliOriginalePosizionato(titolo,
                "Scegli il foglio. Il programma legge i tratti d'inchiostro dell'immagine e li trasforma in polilinee: " +
                "per un foglio intero può servire qualche decina di secondi.") is not { } sel) return null;
        var (o, m) = sel;
        int zona = _map.View.Zone;
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        try
        {
            _searchStatus.Text = $"{o.NomeMappa}: leggo e ricalco i tratti dell'originale…";
            var pixUtm = PixelInUtm(m, zona);
            var (utm, orig) = await Task.Run(() =>
            {
                var (ink, w, h, sx, sy) = MascheraInchiostro(o, 0.4);
                double mpp = Math.Sqrt(o.A * o.A + o.D * o.D) * Math.Max(sx, sy);
                double tol = Math.Max(0.2, mpp * 0.6);
                var u = RicalcoOi.Vettorizza(ink, w, h, (c, r) => pixUtm(c * sx, r * sy), tol, 6, cts.Token);
                var q = RicalcoOi.Vettorizza(ink, w, h, (c, r) => { var (x, y) = o.Punto(c * sx, r * sy); return new PointD(x, y); }, tol, 6, cts.Token);
                return (u, q);
            }, cts.Token);
            RicalcoOi.Confronto? cf = null; List<(PointD, PointD)>? lati = null;
            if (confronta)
            {
                _searchStatus.Text = $"{o.NomeMappa}: scarico le particelle attuali del foglio {o.Etichetta}…";
                lati = await LatiMappaAttuale(o, zona, cts.Token);
                if (lati == null || lati.Count == 0)
                {
                    _searchStatus.Text = "";
                    await Dialogs.Info(this, titolo, "Il foglio non è stato trovato nella mappa attuale dell'Agenzia: il confronto non si può fare.");
                }
                else
                {
                    var l2 = lati;
                    cf = await Task.Run(() => RicalcoOi.Confronta(utm, l2, 2.0), cts.Token);
                }
            }
            _searchStatus.Text = $"{o.NomeMappa}: {utm.Count} tratti ricalcati.";
            return new EsitoRicalco(o, zona, utm, orig, cf, lati);
        }
        catch (OperationCanceledException) { _searchStatus.Text = ""; await Dialogs.Info(this, titolo, "Tempo scaduto."); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Net.Http.HttpRequestException or GmlParser.WfsException or InvalidOperationException)
        {
            _searchStatus.Text = "";
            await Dialogs.Info(this, titolo, "Non riuscito: " + ex.Message);
        }
        return null;
    }

    private List<(double Lat, double Lon)> InGradi(int zona, IEnumerable<PointD> pts) => pts.Select(p => Crs.FromUtm(zona, p.X, p.Y)).ToList();

    private async Task ConfrontoOriginale()
    {
        var es = await EseguiRicalco("Confronto con la mappa attuale", true);
        if (es?.Confronto is not { } cf) return;
        var verde = Color.FromRgb(0x10, 0xA0, 0x40); var rosso = Color.FromRgb(0xE0, 0x20, 0x20);
        var linee = cf.Coincidenti.Select(p => new MapControl.LineaEvidenza(InGradi(es.Zona, p), verde, 1.4))
                  .Concat(cf.Diversi.Select(p => new MapControl.LineaEvidenza(InGradi(es.Zona, p), rosso, 2.0))).ToList();
        _map.Evidenze["confronto"] = linee;
        _map.InvalidateVisual();
        string P(double l) => cf.Quota(l).ToString("P0", It);
        double lDiv = cf.Diversi.Sum(p => Lunghezza(p));
        new TabellaWindow("Confronto " + es.Oi.NomeMappa,
            "Tratti d'inchiostro dell'originale confrontati con le linee della mappa attuale dell'Agenzia (particelle e bordo del foglio). " +
            "Sulla mappa: in verde i tratti entro 2 m, in rosso quelli più lontani. Testi, tratteggi e simboli dell'originale finiscono tra i tratti diversi: " +
            "contano soprattutto le linee lunghe.",
            new[] { "Voce", "Valore" },
            new List<string[]>
            {
                new[] { "Lunghezza ricalcata", Lunghezza(cf.LunghezzaTotale) },
                new[] { "Entro 1 m dalla mappa attuale", P(cf.LunghezzaEntro1) },
                new[] { "Entro 2 m", P(cf.LunghezzaEntro2) },
                new[] { "Entro 5 m", P(cf.LunghezzaEntro5) },
                new[] { "Tratti diversi (oltre 2 m)", $"{cf.Diversi.Count} ({Lunghezza(lDiv)})" },
                new[] { "Posizione dell'originale", S.CorrezioniOriginali.ContainsKey(es.Oi.NomeMappa) ? "corretta a mano" : "dall'aggancio del comune" },
            }).Show(this);
        var r = await Dialogs.Ask(this, "Confronto con la mappa attuale",
            $"{NomeOriginale(es.Oi)}: {P(cf.LunghezzaEntro2)} dei tratti dell'originale coincide con la mappa attuale entro 2 m. " +
            "Il confronto resta sulla mappa (strato \"Confronto originale / mappa attuale\" nel pannello Strati).",
            "Salva DXF…", "Togli dalla mappa", "OK");
        if (r == "Salva DXF…") await SalvaRicalcoDxf(es);
        else if (r == "Togli dalla mappa") { _map.Evidenze.Remove("confronto"); _map.InvalidateVisual(); }
    }

    private static double Lunghezza(PointD[] p)
    {
        double l = 0;
        for (int i = 1; i < p.Length; i++) l += Math.Sqrt((p[i].X - p[i - 1].X) * (p[i].X - p[i - 1].X) + (p[i].Y - p[i - 1].Y) * (p[i].Y - p[i - 1].Y));
        return l;
    }

    private static string Lunghezza(double m) => m >= 1000 ? (m / 1000).ToString("0.00", It) + " km" : m.ToString("0", It) + " m";

    private async Task RicalcoOriginaleDxf()
    {
        var es = await EseguiRicalco("Ricalco del foglio in DXF", false);
        if (es != null) await SalvaRicalcoDxf(es);
    }

    private async Task SalvaRicalcoDxf(EsitoRicalco es)
    {
        var o = es.Oi;
        bool catastali = o.Sistema == SistemaOi.CassiniSoldner && !S.CorrezioniOriginali.ContainsKey(o.NomeMappa);
        string nomeSist = o.Sistema switch
        {
            SistemaOi.CassiniSoldner => "coordinate catastali del foglio",
            SistemaOi.GaussBoagaEst or SistemaOi.GaussBoagaOvest => "Gauss-Boaga",
            _ => "sistema del file",
        };
        string? scelta = await Dialogs.Ask(this, "Ricalco in DXF",
            $"In quale sistema scrivo il ricalco di {NomeOriginale(o)}?\n\n" +
            $"• UTM {es.Zona}N: si sovrappone agli altri DXF del programma in UTM.\n" +
            $"• {char.ToUpper(nomeSist[0]) + nomeSist[1..]}: le coordinate del file JGW dell'Agenzia, senza conversioni" +
            (S.CorrezioniOriginali.ContainsKey(o.NomeMappa) ? " (senza la correzione a mano, che vale in UTM)." : ".") +
            (es.Confronto != null ? "\n\nI tratti diversi dalla mappa attuale vanno sul layer ORIGINALE_DIVERSO, in rosso." : ""),
            $"UTM {es.Zona}N", char.ToUpper(nomeSist[0]) + nomeSist[1..], "Annulla");
        if (scelta == null || scelta == "Annulla") return;
        bool utm = scelta.StartsWith("UTM", StringComparison.Ordinal);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Ricalco dell'originale in DXF", SuggestedFileName = $"ricalco_{o.NomeMappa}.dxf", DefaultExtension = "dxf",
            FileTypeChoices = new[] { new FilePickerFileType("DXF") { Patterns = new[] { "*.dxf" } } },
        });
        var path = file?.TryGetLocalPath();
        if (path == null) return;
        var w = new DxfWriter(S.DxfVersione);
        w.AddLayer("ORIGINALE_RICALCO", "#7A4A10", 0.18, false);
        if (utm && es.Confronto != null)
        {
            w.AddLayer("ORIGINALE_DIVERSO", "#E02020", 0.30, false);
            w.AddLayer("MAPPA_ATTUALE", "#000000", 0.13, false);
            foreach (var p in es.Confronto.Coincidenti) w.AddPolyline("ORIGINALE_RICALCO", p.Select(q => (q.X, q.Y)).ToList(), false);
            foreach (var p in es.Confronto.Diversi) w.AddPolyline("ORIGINALE_DIVERSO", p.Select(q => (q.X, q.Y)).ToList(), false);
            foreach (var (a, b) in es.Mappa ?? new()) w.AddLine("MAPPA_ATTUALE", a.X, a.Y, b.X, b.Y);
        }
        else
            foreach (var p in utm ? es.Utm : es.Originale) w.AddPolyline("ORIGINALE_RICALCO", p.Select(q => (q.X, q.Y)).ToList(), false);
        using (var fs = File.Create(path)) w.Save(fs);
        _searchStatus.Text = $"Ricalco di {o.NomeMappa} salvato in {Path.GetFileName(path)} ({(utm ? $"UTM {es.Zona}N" : nomeSist)}).";
        if (!utm && catastali)
            _searchStatus.Text += " In DXF X = Est (Y catastale), Y = Nord (X catastale).";
    }

    // ================================================================== tipo mappale

    private async Task AvviaTipoMappale()
    {
        const string titolo = "Tipo mappale";
        var s = ParticellaScelta();
        if (s == null)
        {
            await Dialogs.Info(this, titolo, "Scegli nella lista la particella su cui sorge il fabbricato (cercala, oppure Ctrl+clic sulla mappa).");
            return;
        }
        var area = _map.MisureSalvate.LastOrDefault(m => m.Area && m.Punti.Count >= 3);
        if (area.Punti == null)
        {
            await Dialogs.Info(this, titolo,
                "Disegna prima il contorno del fabbricato nuovo o ampliato: clic destro sulla mappa → Misura area, clic sui vertici e chiusura sul primo punto. " +
                "Con \"Aggancia ai vertici della mappa catastale\" acceso i clic si agganciano anche ai vertici del rilievo DXF orientato.\n\n" +
                "Poi premi di nuovo \"Tipo mappale…\": il programma usa l'ultima area misurata.");
            return;
        }
        int zona = _map.View.Zone;
        var contorno = area.Punti.Select(p => { var (e, n) = Crs.ToUtm(zona, p.Lat, p.Lon); return new PointD(e, n); }).ToArray();
        var particella = ExportService.ToUtm(s.F, zona).SelectMany(p => p.Rings).ToList();
        var fab = _cxfGeo.SelectMany(g => g.Fabbricati)
                         .Select(f => (IReadOnlyList<PointD[]>)f.Select(r => r.Select(q => { var (e, n) = Crs.ToUtm(zona, q.Y, q.X); return new PointD(e, n); }).ToArray()).ToList())
                         .ToList();

        // originale d'impianto sotto il fabbricato, se c'è: indice dei pixel d'inchiostro vicini al contorno
        RicalcoOi.IndiceSegmenti? indOi = null; string? nomeOi = null;
        var bbC = BBox.Of(contorno).Expand(5);
        foreach (var (oi, m) in _oiPosizionati)
        {
            var pix = PixelInUtm(m, zona);
            var cen = bbC.Center;
            var c0 = pix(0, 0); var c1 = pix(m.W, 0); var c2 = pix(0, m.H); var c3 = pix(m.W, m.H);
            if (!BBox.Of(new[] { c0, c1, c2, c3 }).Contains(cen.X, cen.Y)) continue;
            try
            {
                _searchStatus.Text = $"Leggo l'originale {oi.NomeMappa}…";
                var punti = await Task.Run(() =>
                {
                    var (ink, w, h, sx, sy) = MascheraInchiostro(oi, 0.25);
                    var l = new List<(PointD, PointD)>();
                    for (int riga = 0; riga < h; riga++)
                        for (int col = 0; col < w; col++)
                            if (ink[riga * w + col])
                            {
                                var p = pix((col + 0.5) * sx, (riga + 0.5) * sy);
                                if (bbC.Contains(p.X, p.Y)) l.Add((p, p));
                            }
                    return l;
                });
                indOi = new RicalcoOi.IndiceSegmenti(punti, 2);
                nomeOi = oi.NomeMappa;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException) { CrashLog.Write(ex); }
            _searchStatus.Text = "";
            break;
        }

        TipoMappale.Esito es;
        try { es = TipoMappale.Analizza(contorno, particella, fab, indOi); }
        catch (ArgumentException ex) { await Dialogs.Info(this, titolo, ex.Message); return; }

        // sulla mappa: contorno viola, tratteggiato se di modesta entità
        var viola = Color.FromRgb(0x80, 0x20, 0xC0);
        var ev = new List<MapControl.LineaEvidenza> { new(InGradi(zona, contorno), viola, 2.4, es.Modesta, true) };
        if (es.Modesta)
            foreach (var (a, b) in TipoMappale.Tratteggio(contorno, Math.Max(0.3, Math.Sqrt(es.Area) / 12)))
                ev.Add(new MapControl.LineaEvidenza(InGradi(zona, new[] { a, b }), viola, 1.0));
        _map.Evidenze["tipomappale"] = ev;
        _map.InvalidateVisual();

        string M2(double v) => v.ToString("0.00", It) + " m²";
        var righe = new List<string[]>
        {
            new[] { "Particella", $"{s.F.Label} (foglio {s.F.Ref?.FoglioLabel})" },
            new[] { "Superficie del contorno", M2(es.Area) },
            new[] { "Perimetro", es.Perimetro.ToString("0.00", It) + " m" },
            new[] { "Modesta entità", es.Modesta ? $"sì: sotto {TipoMappale.SogliaModesta:0} m² (tratteggiato sulla mappa)" : "no" },
            new[] { "Fuori dalla particella", es.AreaFuoriParticella < 0.05 ? "niente" : M2(es.AreaFuoriParticella) + " – controlla il confine o la particella scelta" },
            new[] { "Sovrapposto a fabbricati in mappa", fab.Count == 0 ? "non controllato: nessun CXF caricato" : es.AreaSuFabbricati < 0.05 ? "niente" : M2(es.AreaSuFabbricati) },
            new[] { "Natura suggerita", fab.Count == 0 ? "–" : es.NaturaSuggerita == "MA" ? "MA (ampliamento): il contorno tocca un fabbricato già in mappa" : "MC (nuova costruzione): nessun fabbricato in mappa sotto il contorno" },
            new[] { "Sull'originale d'impianto", es.QuotaSullOriginale is double quota ? $"{quota.ToString("P0", It)} del contorno entro 1 m da tratti di {nomeOi}" : "nessun originale sotto il fabbricato" },
        };
        for (int i = 0; i < es.Vertici.Count; i++)
            righe.Add(new[] { $"Vertice P{i + 1:00}", $"E {es.Vertici[i].P.X.ToString("0.00", It)}  N {es.Vertici[i].P.Y.ToString("0.00", It)} – a {es.Vertici[i].DistanzaConfine.ToString("0.00", It)} m dal confine della particella" });
        new TabellaWindow(titolo + " – particella " + s.F.Label,
            "Bozza di studio, da verificare ed elaborare in Pregeo. Superfici e distanze dal disegno della mappa dell'Agenzia, non da un rilievo. " +
            $"Coordinate UTM {zona}N.",
            new[] { "Voce", "Valore" }, righe).Show(this);

        string riga7 = TipoMappale.BozzaRiga7(contorno, s.F.Label, $"UTM {zona}N");
        var scelta = await Dialogs.Ask(this, titolo,
            $"Contorno di {M2(es.Area)} sulla particella {s.F.Label}." + (es.Modesta ? " Fabbricato di modesta entità (sotto 20 m²)." : "") +
            "\n\nBozza della riga 7 (contorno) da riportare in Pregeo con i nomi dei punti rilevati:\n\n" + riga7.Split('\n').First(l => l.StartsWith("7|", StringComparison.Ordinal)),
            "Copia la bozza", "Salva bozza (.txt)…", "Salva DXF…", "Togli dalla mappa", "OK");
        if (scelta == "Copia la bozza") { var cb = TopLevel.GetTopLevel(this)?.Clipboard; if (cb != null) await cb.SetTextAsync(riga7); }
        else if (scelta == "Salva bozza (.txt)…")
        {
            var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Bozza della riga 7", SuggestedFileName = $"bozza_riga7_{s.F.Ref?.CodiceComune}_{s.F.Ref?.Foglio}_{s.F.Label}.txt", DefaultExtension = "txt",
                FileTypeChoices = new[] { new FilePickerFileType("Testo") { Patterns = new[] { "*.txt" } } },
            });
            if (f?.TryGetLocalPath() is { } p) { await File.WriteAllTextAsync(p, riga7, new UTF8Encoding(true)); _searchStatus.Text = "Bozza salvata in " + Path.GetFileName(p) + "."; }
        }
        else if (scelta == "Salva DXF…")
        {
            var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Tipo mappale in DXF", SuggestedFileName = $"tipo_mappale_{s.F.Ref?.CodiceComune}_{s.F.Ref?.Foglio}_{s.F.Label}.dxf", DefaultExtension = "dxf",
                FileTypeChoices = new[] { new FilePickerFileType("DXF") { Patterns = new[] { "*.dxf" } } },
            });
            if (f?.TryGetLocalPath() is not { } p) return;
            var w = new DxfWriter(S.DxfVersione);
            w.AddLayer("PARTICELLA", "#000000", 0.35, false);
            w.AddLayer("FABBRICATI_MAPPA", "#606060", 0.18, false);
            w.AddLayer("FABBRICATO_NUOVO", "#8020C0", 0.35, es.Modesta);
            w.AddLayer("FABBRICATO_TRATTEGGIO", "#8020C0", 0.13, false);
            w.AddLayer("FABBRICATO_TESTI", "#8020C0", 0.18, false);
            foreach (var ring in particella) w.AddPolyline("PARTICELLA", ring.Select(q => (q.X, q.Y)).ToList(), true);
            var bb = BBox.Of(contorno).Expand(50);
            foreach (var fb in fab.Where(fb => fb.Count > 0 && BBox.Of(fb[0]).Intersects(bb)))
                foreach (var ring in fb) w.AddPolyline("FABBRICATI_MAPPA", ring.Select(q => (q.X, q.Y)).ToList(), true);
            var cc = TipoMappale.Pulisci(contorno);
            w.AddPolyline("FABBRICATO_NUOVO", cc.Select(q => (q.X, q.Y)).ToList(), true);
            if (es.Modesta)
                foreach (var (a, b) in TipoMappale.Tratteggio(cc, Math.Max(0.3, Math.Sqrt(es.Area) / 12)))
                    w.AddLine("FABBRICATO_TRATTEGGIO", a.X, a.Y, b.X, b.Y);
            for (int i = 0; i < cc.Length; i++) w.AddText("FABBRICATO_TESTI", cc[i].X + 0.2, cc[i].Y + 0.2, 0.5, $"P{i + 1:00}");
            var lp = new Polygon(new[] { cc }).LabelPoint();
            w.AddText("FABBRICATO_TESTI", lp.X, lp.Y, 0.8, M2(es.Area), 1, 2);
            using (var fs = File.Create(p)) w.Save(fs);
            _searchStatus.Text = $"Tipo mappale salvato in {Path.GetFileName(p)} (UTM {zona}N, bozza di studio).";
        }
        else if (scelta == "Togli dalla mappa") { _map.Evidenze.Remove("tipomappale"); _map.InvalidateVisual(); }
    }
}
