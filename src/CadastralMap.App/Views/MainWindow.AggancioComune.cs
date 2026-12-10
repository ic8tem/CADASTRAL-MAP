using System.Globalization;
using System.Text;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Config;
using CadastralMap.Core.Geo;

namespace CadastralMap.App.Views;

// Aggancio unico di un comune da tutti i suoi CXF catastali, origine Cassini-Soldner stimata e avviso del grigliato Roma40.
public partial class MainWindow
{
    private static readonly CultureInfo ItAg = CultureInfo.GetCultureInfo("it-IT");

    /// <summary>Ultimo esito dell'aggancio unico per comune (per lo strato degli scarti e il riepilogo).</summary>
    private readonly Dictionary<string, EsitoAggancioComune> _esitiComune = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Ricalcola l'aggancio unico dei comuni indicati dai loro CXF catastali agganciati: lo salva tra gli agganci, lo rende attivo
    /// e, se l'origine stimata riproduce bene i punti, la salva come origine del comune (senza toccare un'origine inserita a mano).
    /// </summary>
    public async Task AggiornaAgganciComuneAsync(IEnumerable<string> comuni, bool mostra)
    {
        var esiti = new List<(string Nome, EsitoAggancioComune E, bool OrigineSalvata)>();
        foreach (var c in comuni.Distinct(StringComparer.OrdinalIgnoreCase).ToList())
        {
            var fogli = S.FogliCxf.Where(f => string.Equals(f.Comune, c, StringComparison.OrdinalIgnoreCase)
                                             && f.Georef is { Sistema: SistemaCxf.CatastaleLocale, Helmert: not null }
                                             && f.FileSalvato != null && File.Exists(f.FileSalvato)).ToList();
            if (fogli.Count == 0) continue;
            string nome = AppServices.Comuni.ByCode(c)?.Nome ?? c;
            EsitoAggancioComune? e;
            try
            {
                e = await Task.Run(() =>
                {
                    var dati = new List<(string, IReadOnlyList<(double, double, double, double)>)>();
                    foreach (var f in fogli)
                    {
                        var cxf = CxfFoglio.LeggiFile(f.FileSalvato!).FirstOrDefault(x => x.NomeMappa == f.NomeMappa);
                        if (cxf == null) continue;
                        var v = cxf.Particelle.SelectMany(b => b.Anelli).SelectMany(r => r).ToList();
                        int passo = Math.Max(1, v.Count / 500);
                        var g = f.Georef!;
                        dati.Add((CxfImport.Etichetta(f.NomeMappa), v.Where((_, i) => i % passo == 0).Select(p =>
                        {
                            var (la, lo) = g.ToLatLon(p.X, p.Y);
                            var (est, nord) = g.Assi(p.X, p.Y);
                            return (la, lo, est, nord);
                        }).ToList()));
                    }
                    return AggancioComune.Calcola(c, nome, dati, fogli[0].Georef!.Zona);
                });
            }
            catch (Exception ex) { CrashLog.Write(ex); continue; }
            if (e == null) continue;
            S.AgganciCassini.RemoveAll(a => a.Nome == e.Aggancio.Nome);
            S.AgganciCassini.Add(e.Aggancio);
            S.AggancioAttivo = e.Aggancio.Nome;
            bool salva = e.OrigineAffidabile && (!S.OriginiCassini.TryGetValue(c, out var vecchia) || AggancioComune.Stimata(vecchia));
            if (salva) S.OriginiCassini[c] = e.Origine!.Testo;
            _esitiComune[c] = e;
            esiti.Add((nome, e, salva));
        }
        if (esiti.Count == 0) return;
        S.Save();
        AggiornaCassini();
        AggiornaOriginali();
        AggiornaStratoScarti();
        if (mostra) await MostraAgganciComune(esiti);
        await AvvisoGrigliato();
    }

    private async Task MostraAgganciComune(List<(string Nome, EsitoAggancioComune E, bool OrigineSalvata)> esiti)
    {
        string Cm(double m) => (m * 100).ToString("0.#", ItAg) + " cm";
        var sb = new StringBuilder();
        foreach (var (nome, e, salvata) in esiti)
        {
            sb.AppendLine($"{nome}: aggancio unico su {e.Fogli.Count} {(e.Fogli.Count == 1 ? "foglio" : "fogli")} CXF.");
            sb.AppendLine($"  Distanza dagli agganci dei singoli fogli: in media {Cm(e.ScartoMedio)}, al massimo {Cm(e.ScartoMassimo)}.");
            foreach (var f in e.Fogli.OrderBy(f => f.Foglio, StringComparer.Ordinal))
                sb.AppendLine($"    foglio {f.Foglio}: media {Cm(f.Medio)}, massimo {Cm(f.Massimo)}" + (f.Massimo > 0.5 ? "  ← si discosta dagli altri" : ""));
            if (e.Origine != null)
            {
                sb.AppendLine($"  Origine Cassini-Soldner stimata: lat {e.Origine.Lat0.ToString("0.000000", CultureInfo.InvariantCulture)}°, " +
                              $"lon {e.Origine.Lon0.ToString("0.000000", CultureInfo.InvariantCulture)}° (Bessel), scarto medio {Cm(e.OrigineMedio)}, massimo {Cm(e.OrigineMassimo)}.");
                sb.AppendLine(salvata ? "  Salvata come origine del comune: conversioni dirette tra catastale, Gauss-Boaga ed ETRS89, anche nel cartiglio di PDF e DXF."
                              : e.OrigineAffidabile ? "  Non salvata: il comune ha già un'origine inserita a mano."
                              : "  Non salvata: scarti troppo alti per usarla nelle conversioni (resta l'aggancio).");
            }
            sb.AppendLine();
        }
        sb.Append("La geometria dei CXF resta disegnata con l'aggancio di ciascun foglio, il più vicino alla mappa online; l'aggancio unico vale per gli originali dei fogli senza CXF, " +
                  "per le coordinate catastali e per le conversioni. Lo strato \"Scarti CXF / mappa online\" mostra dove i CXF si discostano dalla mappa dell'Agenzia.");
        await Dialogs.Info(this, "Aggancio del comune dai CXF", sb.ToString());
    }

    /// <summary>Riga del cartiglio di PDF e DXF con l'aggancio e l'origine del sistema catastale, se c'è un aggancio attivo.</summary>
    private string? RigaSistemaCatastale()
    {
        var ag = S.Aggancio;
        if (ag?.CodiceComune is not { Length: > 0 } c) return null;
        string t = $"Catastale: aggancio «{ag.Nome}»";
        if (S.OriginiCassini.TryGetValue(c, out var testo))
        {
            try
            {
                var o = OrigineCassini.Leggi(testo);
                t += $", origine Cassini-Soldner lat {o.Lat0.ToString("0.000000", CultureInfo.InvariantCulture)}° lon {o.Lon0.ToString("0.000000", CultureInfo.InvariantCulture)}°" +
                     (AggancioComune.Stimata(testo) ? " (stimata dai CXF)" : "");
            }
            catch (FormatException) { }
        }
        return t;
    }

    /// <summary>Rilegge gli scarti vertice per vertice dei CXF in uso per lo strato "scarti".</summary>
    private void AggiornaStratoScarti()
    {
        try { _map.ScartiCxf = CxfImport.LeggiScarti(); }
        catch (Exception ex) { CrashLog.Write(ex); }
        _map.InvalidateVisual();
    }

    private void ApriOpzioni() => _ = ShowOptions();

    /// <summary>Una volta sola: se ci sono dati in Gauss-Boaga e non è caricato il grigliato Roma40, propone di caricarlo.</summary>
    private async Task AvvisoGrigliato()
    {
        if (!string.IsNullOrEmpty(S.GrigliatoRoma40) || S.AvvisoGrigliatoMostrato) return;
        bool gb = S.FogliCxf.Any(f => f.Usa && f.Georef?.Sistema == SistemaCxf.GaussBoaga)
                  || OriginaliService.Tutti.Any(o => o.Sistema is SistemaOi.GaussBoagaEst or SistemaOi.GaussBoagaOvest);
        if (!gb) return;
        S.AvvisoGrigliatoMostrato = true;
        S.Save();
        var r = await Dialogs.Ask(this, "Allegati in Gauss-Boaga",
            "Sulla mappa ci sono fogli in Gauss-Boaga (per esempio gli allegati \"Z\" da rilievo aerofotogrammetrico). " +
            "Senza grigliato il passaggio da Roma40 a ETRS89 usa i 7 parametri ufficiali, con una precisione di 1–3 metri: " +
            "questi fogli possono apparire spostati rispetto alla mappa online.\n\n" +
            "Con il grigliato NTv2 (.gsb) Roma40 → ETRS89 dell'IGM la precisione diventa centimetrica. Si carica da Opzioni → \"Carica grigliato…\".",
            "Apri le opzioni", "Più tardi");
        if (r == "Apri le opzioni") ApriOpzioni();
    }
}
