using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Vertici dei confini di particella con il numero di particelle che vi si incontrano. I punti triplici (tre o più particelle)
/// sono i punti di appoggio migliori per orientare un rilievo sulla mappa: sono univoci e di solito materializzati sul terreno.
/// </summary>
public static class PuntiTriplici
{
    public sealed record Vertice(PointD P, int Particelle, List<string> Etichette)
    {
        public bool Triplice => Particelle >= 3;
    }

    /// <param name="particelle">poligoni delle particelle già in coordinate piane (stessa unità di <paramref name="tolleranza"/>)</param>
    public static List<Vertice> Calcola(IEnumerable<(string Etichetta, IEnumerable<PointD[]> Anelli)> particelle, double tolleranza = 0.05)
    {
        var celle = new Dictionary<(long, long), List<(PointD P, string Et)>>();
        (long, long) Cella(PointD p) => ((long)Math.Floor(p.X / tolleranza), (long)Math.Floor(p.Y / tolleranza));
        foreach (var (et, anelli) in particelle)
            foreach (var r in anelli)
                foreach (var p in r)
                {
                    var c = Cella(p);
                    if (!celle.TryGetValue(c, out var l)) celle[c] = l = new();
                    l.Add((p, et));
                }
        var usati = new HashSet<(long, long)>();
        var res = new List<Vertice>();
        foreach (var (c, _) in celle)
        {
            if (usati.Contains(c)) continue;
            // raccoglie la cella e le vicine (i punti a cavallo di due celle)
            var gruppo = new List<(PointD P, string Et)>();
            for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                {
                    var k = (c.Item1 + dx, c.Item2 + dy);
                    if (usati.Contains(k) || !celle.TryGetValue(k, out var l)) continue;
                    var p0 = celle[c][0].P;
                    if (l.All(q => Math.Abs(q.P.X - p0.X) <= tolleranza && Math.Abs(q.P.Y - p0.Y) <= tolleranza)) { gruppo.AddRange(l); usati.Add(k); }
                }
            if (gruppo.Count == 0) continue;
            var et = gruppo.Select(g => g.Et).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            res.Add(new Vertice(new PointD(gruppo.Average(g => g.P.X), gruppo.Average(g => g.P.Y)), et.Count, et));
        }
        return res;
    }
}
