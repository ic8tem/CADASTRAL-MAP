using System.Globalization;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Config;
using CadastralMap.Core.Geo;

namespace CadastralMap.App.Views;

/// <summary>
/// Caricamento facoltativo dei fogli CXF (servizio gratuito "Consultazione dei fogli di mappa catastale"):
/// confronto con la mappa online, popup con i vantaggi trovati e scelta dell'utente se usarli.
/// </summary>
internal static class CxfImport
{
    private static AppSettings S => AppServices.Settings;
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    public const string PaginaServizio = "https://www.agenziaentrate.gov.it/portale/area-riservata";
    public const int GiorniValidita = 180;

    public static async Task ImportaAsync(Window owner, MainWindow main)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Fogli CXF dell'Agenzia delle Entrate (anche gli zip scaricati)",
            AllowMultiple = true,
            FileTypeFilter = new[] { new FilePickerFileType("CXF o zip") { Patterns = new[] { "*.cxf", "*.CXF", "*.zip" } } },
        });
        var paths = files.Select(f => f.TryGetLocalPath()).Where(p => p != null).Cast<string>().ToList();
        if (paths.Count == 0) return;
        await ImportaAsync(owner, main, paths);
    }

    /// <summary>Importa i CXF dai file indicati (anche zip, anche trascinati sulla finestra).</summary>
    public static async Task ImportaAsync(Window owner, MainWindow main, IReadOnlyList<string> paths)
    {

        var fogli = new List<CxfFoglio>();
        foreach (var p in paths)
        {
            try { fogli.AddRange(CxfFoglio.LeggiFile(p)); }
            catch (Exception ex) { await Dialogs.Info(owner, "File non leggibile", $"{Path.GetFileName(p)}: {ex.Message}"); }
        }
        if (fogli.Count == 0)
        {
            await Dialogs.Info(owner, "Nessun foglio", "Nei file scelti non c'è nessun foglio CXF.");
            return;
        }

        // uno zip dell'Agenzia può contenere tutti i fogli del comune (anche gli sviluppi "Z");
        // lo stesso foglio può arrivare in due sistemi: catastale + già georeferito (es. ETRF2000)
        var gruppi = fogli.GroupBy(f => f.NomeMappa).OrderBy(g => g.Key).ToList();
        var risultati = new List<CxfRiepilogoWindow.Voce>();
        var cacheOnline = new Dictionary<(string, int), List<CadFeature>>();
        int k = 0;
        // l'Agenzia può essere molto lenta: per ogni foglio si aspetta al massimo AttesaMappaOnline; se non basta, gli altri fogli
        // si analizzano senza mappa online e l'aggancio dei fogli catastali si ritenta da solo più tardi (lo scaricamento intanto
        // continua e resta in cache, così il nuovo tentativo è veloce)
        bool agenziaLenta = false;
        foreach (var gruppo in gruppi)
        {
            k++;
            var locale = gruppo.FirstOrDefault(f => f.Sistema == SistemaCxf.CatastaleLocale);
            var geo = gruppo.FirstOrDefault(f => f.Sistema != SistemaCxf.CatastaleLocale);
            var cxf = locale ?? geo!;
            var comune = AppServices.Comuni.ByCode(cxf.CodiceComune);
            if (comune == null || cxf.NumeroFoglio is not int nf)
            {
                risultati.Add(new CxfRiepilogoWindow.Voce(cxf, null, null, 0, $"{cxf.NomeMappa}: comune o foglio non riconosciuti.", false));
                continue;
            }
            main.Stato($"Analizzo i fogli CXF: {k} di {gruppi.Count} ({cxf.NomeMappa}), scarico le particelle dalla mappa online…");
            try
            {
                if (!cacheOnline.TryGetValue((comune.Codice, nf), out var tutte))
                {
                    if (agenziaLenta) tutte = new List<CadFeature>();
                    else
                    {
                        string fase = $"Analizzo i fogli CXF: {k} di {gruppi.Count} ({cxf.NomeMappa}), scarico le particelle dalla mappa online";
                        var prog = new Progress<string>(m => main.Stato($"{fase}: {m}"));
                        var scarico = ParticelleOnlineAsync(comune, nf, false, prog);
                        var fine = await Task.WhenAny(scarico, Task.Delay(AttesaMappaOnline));
                        if (fine == scarico) tutte = await scarico;
                        else
                        {
                            agenziaLenta = true;
                            tutte = new List<CadFeature>();
                            _ = scarico.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                            HttpFetcher.Log?.Invoke($"CXF {cxf.NomeMappa}: la mappa online non ha risposto in {AttesaMappaOnline.TotalSeconds:0} s, aggancio rimandato");
                        }
                    }
                    cacheOnline[(comune.Codice, nf)] = tutte;
                }
                var online = tutte.Where(p => p.RefText.StartsWith(cxf.NomeMappa + ".", StringComparison.OrdinalIgnoreCase)).ToList();
                var esito = await Task.Run(() => locale != null && geo != null ? CxfAnalisi.AnalizzaCoppia(locale, geo, online) : CxfAnalisi.Analizza(cxf, online));
                string titolo = $"{comune.Nome} – foglio {Etichetta(cxf.NomeMappa)}";
                risultati.Add(new CxfRiepilogoWindow.Voce(cxf, esito, comune, nf, titolo + "\n" + Descrivi(cxf, esito, comune.Nome, nf, gruppo.Count() > 1), esito.Georef != null));
            }
            catch (Exception ex)
            {
                // mappa online non raggiungibile: l'analisi si fa lo stesso senza (coppie e file già georeferiti restano utilizzabili;
                // per i fogli catastali l'aggancio si ritenta da solo quando l'Agenzia risponde)
                CxfEsito? es = null;
                try { es = await Task.Run(() => locale != null && geo != null ? CxfAnalisi.AnalizzaCoppia(locale, geo, new List<CadFeature>()) : CxfAnalisi.Analizza(cxf, new List<CadFeature>())); }
                catch (Exception ex2) { CrashLog.Write(ex2); }
                string titolo = $"{comune.Nome} – foglio {Etichetta(cxf.NomeMappa)}";
                risultati.Add(es == null
                    ? new CxfRiepilogoWindow.Voce(cxf, null, comune, nf, $"{cxf.NomeMappa}: analisi non riuscita ({ex.Message}).", false)
                    : new CxfRiepilogoWindow.Voce(cxf, es, comune, nf, titolo + $"\nMappa online dell'Agenzia non raggiungibile ({ex.Message}).\n" +
                                                  Descrivi(cxf, es, comune.Nome, nf, gruppo.Count() > 1), es.Georef != null));
            }
        }
        main.Stato("");

        var win = new CxfRiepilogoWindow(risultati);
        var scelti = await win.ShowDialog<HashSet<string>?>(owner);
        foreach (var v in risultati.Where(v => v.Esito != null && v.Comune != null))
            Registra(v.Cxf, v.Esito!, v.Comune!, v.Foglio, scelti?.Contains(v.Cxf.NomeMappa) == true);
        S.Save();
        main.AggiornaCxf();
        main.AggiornaCassini();
        await main.AggiornaAgganciComuneAsync(risultati.Where(v => v.Comune != null && v.Esito?.Aggancio != null).Select(v => v.Comune!.Codice), true);
        if (scelti is { Count: > 0 })
            main.Stato($"Fogli CXF in uso: {scelti.Count}. Fiduciali sulla mappa sotto 1:10.000, geometria del foglio sotto 1:5.000.");
    }

    /// <summary>B696_000400 → "4", B696_00010Z → "1 (sviluppo Z)", B696_0004A0 → "4 allegato A".</summary>
    public static string Etichetta(string nomeMappa)
    {
        if (nomeMappa.Length < 11 || !int.TryParse(nomeMappa.AsSpan(5, 4), out int f)) return nomeMappa;
        string t = f.ToString();
        if (nomeMappa[9] != '0') t += $" allegato {nomeMappa[9]}";
        if (nomeMappa[10] != '0') t += $" (sviluppo {nomeMappa[10]})";
        return t;
    }

    /// <summary>Attesa massima della mappa online per un foglio durante l'importazione dei CXF.</summary>
    public static readonly TimeSpan AttesaMappaOnline = TimeSpan.FromSeconds(90);

    public static async Task<List<CadFeature>> ParticelleOnlineAsync(Comune comune, int nf, bool bypass = false, IProgress<string>? progress = null) =>
        await Task.Run(async () =>
        {
            var zoning = await AppServices.Catasto.FogliAsync(comune, CancellationToken.None, null, bypass);
            var miei = zoning.Where(z => z.Ref?.Foglio == nf).ToList();
            if (miei.Count == 0) return new List<CadFeature>();
            var box = miei.Aggregate(BBox.Empty, (b, z) => b.Union(z.Bounds));
            var parts = await AppServices.Ade.GetFeaturesAsync("CP:CadastralParcel", box, CancellationToken.None, progress: progress, bypassCache: bypass);
            return parts.Where(p => p.Ref?.CodiceComune == comune.Codice && p.Ref?.Foglio == nf)
                        .GroupBy(p => p.RefText).Select(g => g.First()).ToList();
        });

    public static string CartellaCxf
    {
        get
        {
            string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CADASTRAL-MAP", "cxf");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    /// <summary>
    /// Confronta le particelle dei CXF in uso con la mappa online (una volta al giorno per foglio) e restituisce
    /// i fogli cambiati, con la descrizione delle differenze.
    /// </summary>
    public static async Task<List<CxfImportato>> ControllaAggiornamentiAsync()
    {
        var cambiati = new List<CxfImportato>();
        foreach (var f in S.FogliCxf.Where(f => f.Usa).ToList())
        {
            if ((DateTime.Now - f.UltimoControllo).TotalHours < 20) { if (!string.IsNullOrEmpty(f.Cambiamenti)) cambiati.Add(f); continue; }
            var comune = AppServices.Comuni.ByCode(f.Comune);
            if (comune == null) continue;
            try
            {
                var online = (await ParticelleOnlineAsync(comune, f.Foglio))
                    .Where(p => p.RefText.StartsWith(f.NomeMappa + ".", StringComparison.OrdinalIgnoreCase)).ToList();
                if (online.Count == 0) continue;
                string K(string c) => c.Trim().TrimEnd('+').TrimStart('0').ToUpperInvariant();
                var cxfSet = f.Particelle.Select(K).ToHashSet();
                var onSet = online.Select(o => K(o.Label)).ToHashSet();
                var nuove = onSet.Except(cxfSet).OrderBy(x => x.Length).ThenBy(x => x).ToList();
                var soppresse = cxfSet.Except(onSet).OrderBy(x => x.Length).ThenBy(x => x).ToList();
                f.UltimoControllo = DateTime.Now;
                f.Cambiamenti = nuove.Count + soppresse.Count == 0 ? null :
                    (nuove.Count > 0 ? $"nuove online: {Elenco(nuove)}" : "") + (nuove.Count > 0 && soppresse.Count > 0 ? "; " : "") +
                    (soppresse.Count > 0 ? $"non più online: {Elenco(soppresse)}" : "");
                if (f.Cambiamenti != null) cambiati.Add(f);
            }
            catch { }
        }
        S.Save();
        return cambiati;
    }

    private static string Descrivi(CxfFoglio cxf, CxfEsito e, string comune, int nf, bool coppia)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(coppia ? $"Foglio caricato in due sistemi (catastale e georeferito): {cxf.NomeFile}.\n" : $"File: {cxf.NomeFile} – {CxfFoglio.NomeSistema(e.Sistema)}.\n");
        sb.Append($"Particelle: {e.ParticelleCxf} nel CXF, {e.ParticelleOnline} nella mappa online, {e.ParticelleComuni} in comune.");
        if (e.SoloCxf.Count > 0 || e.SoloOnline.Count > 0)
        {
            sb.Append("\nDifferenze tra le due mappe:");
            if (e.SoloCxf.Count > 0) sb.Append($"\n  • solo nel CXF: {Elenco(e.SoloCxf)}");
            if (e.SoloOnline.Count > 0) sb.Append($"\n  • solo online: {Elenco(e.SoloOnline)}");
            sb.Append("\n  (di solito indicano frazionamenti recenti: è più aggiornata la mappa che ha i numeri più alti)");
        }
        sb.Append("\n\nCosa si ottiene:");
        if (e.Aggancio != null)
        {
            var h = e.Aggancio;
            sb.Append($"\n  • Coordinate catastali Cassini-Soldner automatiche per il foglio {nf}: calcolate su {e.VerticiUsati.ToString("N0", It)} spigoli " +
                      (e.DaCoppia ? "identici nei due file, " : "confrontati con la mappa online, ") +
                      $"scarto medio {(e.ScartoMedio * 100).ToString("0.#", It)} cm (massimo {(e.ScartoMassimo * 100).ToString("0.#", It)} cm), " +
                      $"rotazione {h.RotazioneGradi.ToString("0.0000", It)}°, scala {((h.Scala - 1) * 1e6).ToString("+0;-0", It)} ppm.");
            var att = S.Aggancio;
            if (att != null && att.Fissi == null && att.Calcola(e.Zona) is Helmert2D hm && hm.NumeroPunti >= 2)
                sb.Append($"\n    Al posto dell'aggancio manuale «{att.Nome}» su {hm.NumeroPunti} punti fiduciali.");
            sb.Append("\n    Valgono per la barra in basso e per il DXF \"Cassini-Soldner catastale\", senza prendere punti a mano.");
        }
        else if (e.SpostamentoMediano is double d)
            sb.Append($"\n  • Il CXF è già georeferito: le particelle distano in media {d.ToString("0.00", It)} m da quelle online.");
        if (e.Problema != null) sb.Append($"\n  • Aggancio automatico non possibile: {e.Problema}");
        sb.Append($"\n  • Geometria originale del foglio ({e.ParticelleCxf} particelle, {cxf.Testi} testi, {cxf.Simboli} simboli, {cxf.Linee} linee) sulla mappa e, se vuoi, nel DXF al posto di quella online.");
        if (e.Fiduciali.Count > 0)
            sb.Append($"\n  • {e.Fiduciali.Count} punti fiduciali del foglio, mostrati sulla mappa sotto 1:10.000 ({Elenco(e.Fiduciali.Select(f => f.Nome).ToList())}).");
        else sb.Append("\n  • Nessun punto fiduciale nel file.");
        if (e.Sistema != SistemaCxf.CatastaleLocale && !e.DaCoppia)
            sb.Append("\n\nPer avere anche le coordinate catastali scarica lo stesso foglio nel sistema di riferimento catastale (Cassini-Soldner).");
        return sb.ToString();
    }

    private static string Elenco(List<string> l) =>
        l.Count <= 12 ? string.Join(", ", l) : string.Join(", ", l.Take(12)) + $" e altri {l.Count - 12}";

    private static void Registra(CxfFoglio cxf, CxfEsito e, Comune comune, int nf, bool usa)
    {
        var prima = S.FogliCxf.FirstOrDefault(x => x.NomeMappa == cxf.NomeMappa);
        S.FogliCxf.RemoveAll(x => x.NomeMappa == cxf.NomeMappa);
        string? nomeAg = null;
        if (usa && e.Aggancio is Helmert2D h)
        {
            nomeAg = $"CXF {comune.Nome} foglio {Etichetta(cxf.NomeMappa)}";
            S.AgganciCassini.RemoveAll(a => a.Nome == nomeAg);
            // centro del foglio in UTM, per riusare l'aggancio anche in un fuso diverso
            var c = e.Fiduciali.Count > 0 ? Crs.ToUtm(e.Zona, e.Fiduciali.Average(f => f.Lat), e.Fiduciali.Average(f => f.Lon)) : h.Inversa(0, 0);
            S.AgganciCassini.Add(new AggancioCassini
            {
                Nome = nomeAg, CodiceComune = comune.Codice,
                Fissi = new[] { h.A, h.B, h.C, h.D, e.Zona, e.ScartoMedio, e.VerticiUsati, c.Item1, c.Item2 },
                Fonte = $"CXF {cxf.NomeMappa}, {e.VerticiUsati.ToString("N0", It)} spigoli, scarto medio {(e.ScartoMedio * 100).ToString("0.#", It)} cm",
            });
            S.AggancioAttivo = nomeAg;
        }
        string? salvato = prima?.FileSalvato is { } fs && File.Exists(fs) ? fs : null;
        if (cxf.Testo != null)
        {
            salvato = Path.Combine(CartellaCxf, cxf.NomeMappa + ".cxf");
            File.WriteAllText(salvato, cxf.Testo, System.Text.Encoding.Latin1);
        }
        S.FogliCxf.Add(new CxfImportato
        {
            Georef = e.Georef, FileSalvato = salvato, DaCoppia = e.DaCoppia, UltimoControllo = DateTime.Now,
            NomeMappa = cxf.NomeMappa, Comune = comune.Codice, Foglio = nf, File = cxf.NomeFile, Caricato = DateTime.Now,
            Sistema = CxfFoglio.NomeSistema(e.Sistema), Usa = usa, Aggancio = nomeAg, Fiduciali = e.Fiduciali,
            Particelle = cxf.Particelle.Select(p => p.Codice).ToList(),
            // foglio catastale senza aggancio solo perché la mappa online non ha dato particelle: si riprova da solo
            AggancioDaRifare = e.Aggancio == null && e.Sistema == SistemaCxf.CatastaleLocale && e.ParticelleOnline == 0 && salvato != null,
        });
        if (e.ScartiVertici.Count > 0)
        {
            try
            {
                File.WriteAllLines(FileScarti(cxf.NomeMappa), e.ScartiVertici.Select(s =>
                    string.Create(CultureInfo.InvariantCulture, $"{s.Lat:0.00000000};{s.Lon:0.00000000};{s.Scarto:0.000}")));
            }
            catch (IOException) { }
        }
    }

    /// <summary>File con gli scarti vertice per vertice tra il CXF e la mappa online (lat;lon;metri).</summary>
    public static string FileScarti(string nomeMappa) => Path.Combine(CartellaCxf, nomeMappa + ".scarti.csv");

    /// <summary>Scarti dei CXF in uso, per lo strato "scarti".</summary>
    public static List<(double Lat, double Lon, double Scarto)> LeggiScarti()
    {
        var res = new List<(double, double, double)>();
        foreach (var f in S.FogliCxf.Where(f => f.Usa))
        {
            var p = FileScarti(f.NomeMappa);
            if (!File.Exists(p)) continue;
            try
            {
                foreach (var riga in File.ReadLines(p))
                {
                    var c = riga.Split(';');
                    if (c.Length == 3 && double.TryParse(c[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var la)
                        && double.TryParse(c[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lo)
                        && double.TryParse(c[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var s))
                        res.Add((la, lo, s));
                }
            }
            catch (IOException) { }
        }
        return res;
    }

    /// <summary>
    /// Ritenta l'aggancio dei fogli CXF catastali rimasti senza perché la mappa online non aveva risposto.
    /// Restituisce i fogli agganciati ora ("Anacapri foglio 1").
    /// </summary>
    public static async Task<List<string>> RiprovaAgganciAsync()
    {
        var fatti = new List<string>();
        bool cambiato = false;
        foreach (var f in S.FogliCxf.Where(f => f.AggancioDaRifare).ToList())
        {
            var comune = AppServices.Comuni.ByCode(f.Comune);
            if (comune == null || f.FileSalvato == null || !File.Exists(f.FileSalvato)) { f.AggancioDaRifare = false; cambiato = true; continue; }
            try
            {
                var cxf = CxfFoglio.LeggiFile(f.FileSalvato).FirstOrDefault(x => x.NomeMappa == f.NomeMappa && x.Sistema == SistemaCxf.CatastaleLocale);
                if (cxf == null) { f.AggancioDaRifare = false; cambiato = true; continue; }
                var online = (await ParticelleOnlineAsync(comune, f.Foglio))
                    .Where(p => p.RefText.StartsWith(f.NomeMappa + ".", StringComparison.OrdinalIgnoreCase)).ToList();
                if (online.Count == 0) continue; // l'Agenzia ancora non risponde: si riprova più tardi
                var e = await Task.Run(() => CxfAnalisi.Analizza(cxf, online));
                cambiato = true;
                if (e.Aggancio == null) { f.AggancioDaRifare = false; f.Cambiamenti = null; continue; } // motivo diverso dalla rete: inutile insistere
                Registra(cxf, e, comune, f.Foglio, true);
                fatti.Add($"{comune.Nome} foglio {Etichetta(f.NomeMappa)}");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { HttpFetcher.Log?.Invoke($"Aggancio CXF {f.NomeMappa} da rifare: {ex.Message}"); }
        }
        if (cambiato) S.Save();
        return fatti;
    }
}
