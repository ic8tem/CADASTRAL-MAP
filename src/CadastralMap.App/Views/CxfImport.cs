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

        foreach (var cxf in fogli)
        {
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
                var online = await Task.Run(async () =>
                {
                    var zoning = await AppServices.Catasto.FogliAsync(comune, CancellationToken.None);
                    var miei = zoning.Where(z => z.Ref?.Foglio == nf).ToList();
                    if (miei.Count == 0) return new List<CadFeature>();
                    var box = miei.Aggregate(BBox.Empty, (b, z) => b.Union(z.Bounds));
                    var parts = await AppServices.Ade.GetFeaturesAsync("CP:CadastralParcel", box, CancellationToken.None);
                    return parts.Where(p => p.Ref?.CodiceComune == comune.Codice && p.Ref?.Foglio == nf)
                                .GroupBy(p => p.RefText).Select(g => g.First()).ToList();
                });
                esito = await Task.Run(() => CxfAnalisi.Analizza(cxf, online));
            }
            catch (Exception ex)
            {
                main.Stato("");
                await Dialogs.Info(owner, "Analisi non riuscita", $"Foglio {nf} di {comune.Nome}: {ex.Message}");
                continue;
            }
            main.Stato("");

            string msg = Descrivi(cxf, esito, comune.Nome, nf);
            bool utile = esito.Aggancio != null || esito.Fiduciali.Count > 0;
            if (!utile)
            {
                await Dialogs.Info(owner, $"CXF foglio {nf} di {comune.Nome}", msg + "\n\nNon c'è niente da aggiungere alla visualizzazione.");
                continue;
            }
            var r = await Dialogs.Ask(owner, $"CXF foglio {nf} di {comune.Nome}", msg + "\n\nVuoi usare questi dati nella visualizzazione?",
                "Usa", "Non usare");
            Registra(cxf, esito, comune, nf, r == "Usa");
        }
        S.Save();
        main.AggiornaFiduciali();
        main.AggiornaCassini();
    }

    private static string Descrivi(CxfFoglio cxf, CxfEsito e, string comune, int nf)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"File: {cxf.NomeFile} – {CxfFoglio.NomeSistema(e.Sistema)}.\n");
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
            sb.Append($"\n  • Coordinate catastali Cassini-Soldner automatiche per il foglio {nf}: calcolate su {e.VerticiUsati.ToString("N0", It)} spigoli, " +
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
        if (e.Fiduciali.Count > 0)
            sb.Append($"\n  • {e.Fiduciali.Count} punti fiduciali del foglio, mostrati sulla mappa sotto 1:10.000 ({Elenco(e.Fiduciali.Select(f => f.Nome).ToList())}).");
        else sb.Append("\n  • Nessun punto fiduciale nel file.");
        if (e.Sistema != SistemaCxf.CatastaleLocale)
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
        S.FogliCxf.Add(new CxfImportato
        {
            NomeMappa = cxf.NomeMappa, Comune = comune.Codice, Foglio = nf, File = cxf.NomeFile, Caricato = DateTime.Now,
            Sistema = CxfFoglio.NomeSistema(e.Sistema), Usa = usa, Aggancio = nomeAg, Fiduciali = e.Fiduciali,
            Particelle = cxf.Particelle.Select(p => p.Codice).ToList(),
        });
    }

    /// <summary>Fogli in uso caricati da più di 6 mesi: vanno riscaricati.</summary>
    public static List<CxfImportato> DaAggiornare() =>
        S.FogliCxf.Where(f => f.Usa && (DateTime.Now - f.Caricato).TotalDays > GiorniValidita).ToList();
}
