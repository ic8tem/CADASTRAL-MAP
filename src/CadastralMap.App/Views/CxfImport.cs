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

        // lo stesso foglio può arrivare in due sistemi: catastale + già georeferito (es. ETRF2000)
        foreach (var gruppo in fogli.GroupBy(f => f.NomeMappa))
        {
            var locale = gruppo.FirstOrDefault(f => f.Sistema == SistemaCxf.CatastaleLocale);
            var geo = gruppo.FirstOrDefault(f => f.Sistema != SistemaCxf.CatastaleLocale);
            var cxf = locale ?? geo!;
            var comune = AppServices.Comuni.ByCode(cxf.CodiceComune);
            if (comune == null || cxf.NumeroFoglio is not int nf)
            {
                await Dialogs.Info(owner, "Foglio non riconosciuto", $"Non riconosco comune e foglio di «{cxf.NomeMappa}».");
                continue;
            }
            main.Stato($"Analizzo il CXF del foglio {nf} di {comune.Nome}: scarico le particelle dalla mappa online…");
            CxfEsito esito;
            try
            {
                var online = await ParticelleOnlineAsync(comune, nf);
                esito = await Task.Run(() => locale != null && geo != null ? CxfAnalisi.AnalizzaCoppia(locale, geo, online) : CxfAnalisi.Analizza(cxf, online));
            }
            catch (Exception ex)
            {
                main.Stato("");
                await Dialogs.Info(owner, "Analisi non riuscita", $"Foglio {nf} di {comune.Nome}: {ex.Message}");
                continue;
            }
            main.Stato("");

            string msg = Descrivi(cxf, esito, comune.Nome, nf, gruppo.Count() > 1);
            bool utile = esito.Georef != null;
            if (!utile)
            {
                await Dialogs.Info(owner, $"CXF foglio {nf} di {comune.Nome}", msg + "\n\nNon si riesce a portare il foglio sulla mappa: non viene usato.");
                continue;
            }
            var r = await Dialogs.Ask(owner, $"CXF foglio {nf} di {comune.Nome}", msg + "\n\nVuoi usare questi dati nella visualizzazione (e nel DXF)?",
                "Usa", "Non usare");
            Registra(cxf, esito, comune, nf, r == "Usa");
        }
        S.Save();
        main.AggiornaCxf();
        main.AggiornaCassini();
    }

    public static async Task<List<CadFeature>> ParticelleOnlineAsync(Comune comune, int nf, bool bypass = false) =>
        await Task.Run(async () =>
        {
            var zoning = await AppServices.Catasto.FogliAsync(comune, CancellationToken.None, null, bypass);
            var miei = zoning.Where(z => z.Ref?.Foglio == nf).ToList();
            if (miei.Count == 0) return new List<CadFeature>();
            var box = miei.Aggregate(BBox.Empty, (b, z) => b.Union(z.Bounds));
            var parts = await AppServices.Ade.GetFeaturesAsync("CP:CadastralParcel", box, CancellationToken.None, bypassCache: bypass);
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
                var online = await ParticelleOnlineAsync(comune, f.Foglio);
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
        S.FogliCxf.RemoveAll(x => x.NomeMappa == cxf.NomeMappa);
        string? nomeAg = null;
        if (usa && e.Aggancio is Helmert2D h)
        {
            nomeAg = $"CXF {comune.Nome} foglio {cxf.NomeMappa[5..9].TrimStart('0')}{(cxf.NomeMappa.Length > 9 && cxf.NomeMappa[9] != '0' ? cxf.NomeMappa[9].ToString() : "")}";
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
        string? salvato = null;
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
        });
    }
}
