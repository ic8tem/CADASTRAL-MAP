using System.Globalization;
using CadastralMap.App.Map;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Geo;

namespace CadastralMap.App.Views;

// Strumenti sui punti fiduciali: confronto TAF / CXF in tabella e proposta dei fiduciali per un rilievo.
public partial class MainWindow
{
    /// <summary>Tabella del confronto tra coordinate TAF e fiduciali disegnati nei CXF del comune.</summary>
    private async Task ConfrontoTafCxf(string com)
    {
        var punti = TafService.Punti(com);
        if (punti.Count == 0) { await Dialogs.Info(this, "Confronto TAF / CXF", "Per questo comune non c'è la TAF: scaricala da Fiduciali TAF."); return; }
        var inMappa = new Dictionary<string, (double, double)>();
        foreach (var f in _fiduciali.Where(f => string.Equals(f.Comune, com, StringComparison.OrdinalIgnoreCase))) inMappa.TryAdd(f.Pf.Nome, (f.Pf.Lat, f.Pf.Lon));
        if (inMappa.Count == 0) { await Dialogs.Info(this, "Confronto TAF / CXF", "Non ci sono CXF caricati per questo comune: il confronto si fa con i fiduciali disegnati nei CXF."); return; }
        var ag = new Dictionary<string, (Helmert2D, int)?>();
        var pos = TafPosizioni.Calcola(punti, p => AggancioPer(p, ag), inMappa);
        string Esito(double d) => d <= 1 ? "coerente" : d <= 10 ? "da verificare" : "anomalo";
        var righe = pos.Where(p => inMappa.ContainsKey(p.Punto.Nome)).Select(p => new[]
        {
            p.Punto.Nome, p.Punto.Foglio.ToString(It),
            Taf.DescriviAttendibilita(p.Punto.Attendibilita),
            p.ScartoDaMappa is double d ? d.ToString("0.00", It) : "–",
            p.ScartoDaMappa is double d2 ? Esito(d2) : (p.Lat == null ? "senza aggancio" : "–"),
            p.Punto.Data?.ToString("dd/MM/yyyy") ?? "",
        }).OrderByDescending(r => double.TryParse(r[3], NumberStyles.Float, It, out var v) ? v : -1).ToList();
        var soli = inMappa.Keys.Where(k => !punti.Any(p => p.Nome == k)).OrderBy(k => k).ToList();
        righe.AddRange(soli.Select(k => new[] { k, "", "", "–", "solo nel CXF", "" }));
        new TabellaWindow("Confronto TAF / CXF – " + (AppServices.Comuni.ByCode(com)?.Nome ?? com),
            "Distanza tra le coordinate ufficiali della TAF (portate sulla mappa con l'aggancio del comune) e il fiduciale disegnato nel CXF. " +
            "Coerente entro 1 m, da verificare fino a 10 m, anomalo oltre: in quei casi controlla la monografia. Un fiduciale solo nel CXF manca nella TAF scaricata.",
            new[] { "Fiduciale", "Foglio", "Attendibilità", "Distanza TAF–CXF (m)", "Esito", "Ultima modifica TAF" }, righe).Show(this);
    }

    /// <summary>Propone i fiduciali per il rilievo delle particelle selezionate e li collega sulla mappa.</summary>
    private async Task FiducialiPerRilievo()
    {
        if (_sel.Count == 0) { await Dialogs.Info(this, "Fiduciali per il rilievo", "Seleziona prima la particella (o le particelle) del rilievo."); return; }
        int z = _map.View.Zone;
        var centri = _sel.Select(s => s.F.Polygons.SelectMany(p => p.Exterior).ToList()).Where(l => l.Count > 0)
                         .Select(l => Crs.ToUtm(z, l.Average(q => q.Y), l.Average(q => q.X))).ToList();
        if (centri.Count == 0) return;
        double ce = centri.Average(c => c.E), cn = centri.Average(c => c.N);
        var pf = new List<(string, double, double)>();
        foreach (var v in _pfVisibili)
        {
            double? la = v.Cxf?.Lat ?? v.Taf?.Lat, lo = v.Cxf?.Lon ?? v.Taf?.Lon;
            if (la == null || lo == null) continue;
            var (e, n) = Crs.ToUtm(z, la.Value, lo.Value);
            if (Math.Abs(e - ce) > 3000 || Math.Abs(n - cn) > 3000) continue;
            pf.Add((v.Nome, e, n));
        }
        pf = pf.GroupBy(p => p.Item1).Select(g => g.First()).ToList();
        if (pf.Count < 3)
        {
            await Dialogs.Info(this, "Fiduciali per il rilievo", $"Entro 3 km ci sono solo {pf.Count} fiduciali sulla mappa: carica la TAF del comune (Fiduciali TAF) o i CXF dei fogli vicini.");
            return;
        }
        var prop = SceltaFiduciali.Proponi(pf, ce, cn);
        var scelti = prop.Where(p => p.Scelto).ToList();
        var verde = Avalonia.Media.Color.FromRgb(0x10, 0xA0, 0x40);
        var linee = new List<MapControl.LineaEvidenza>();
        var (clat, clon) = Crs.FromUtm(z, ce, cn);
        foreach (var s in scelti) { var (la, lo) = Crs.FromUtm(z, s.E, s.N); linee.Add(new MapControl.LineaEvidenza(new() { (clat, clon), (la, lo) }, verde, 2.2, true)); }
        _map.Evidenze["pfscelti"] = linee;
        _map.InvalidateVisual();
        string Az(double a) => a.ToString("0", It) + "°";
        var righe = prop.Take(15).Select(p => new[] { p.Nome, p.Distanza.ToString("0", It), Az(p.Azimut), p.Scelto ? "✔ proposto" : "" }).ToList();
        double varco = SceltaFiduciali.VarcoMassimo(scelti);
        new TabellaWindow("Fiduciali per il rilievo",
            $"Fiduciali più vicini al centro della zona selezionata (distanza in metri, direzione dal Nord in senso orario). Proposti: {string.Join(", ", scelti.Select(s => s.Nome))}, " +
            $"collegati in verde sulla mappa; il varco più ampio tra due di loro è {Az(varco)}" + (varco < 180 ? " (la zona sta dentro il loro poligono)." : " (la zona resta fuori dal loro poligono: valuta un fiduciale in più).") +
            " È una proposta geometrica: controlla con le monografie che i punti siano esistenti e visibili, e le regole dell'Agenzia sul rilievo.",
            new[] { "Fiduciale", "Distanza (m)", "Direzione", "Proposta" }, righe).Show(this);
    }
}
