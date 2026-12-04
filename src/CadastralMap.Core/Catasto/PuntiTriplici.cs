using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Vertici dei confini di particella con il numero di particelle che vi si incontrano. I punti triplici (tre o più particelle)
/// sono i punti di appoggio migliori per orientare un rilievo sulla mappa: sono univoci e di solito materializzati sul terreno.
/// </summary>
public static class PuntiTriplici
{
    /// <param name="Vuoto">attorno al vertice resta un'area senza particella (strada, acqua, area non censita)</param>
    public sealed record Vertice(PointD P, int Particelle, List<string> Etichette, bool Vuoto = false)
    {
        /// <summary>Tre o più particelle, contando come una particella l'eventuale strada o acqua.</summary>
        public bool Triplice => Particelle + (Vuoto ? 1 : 0) >= 3;
    }

    /// <param name="particelle">poligoni delle particelle già in coordinate piane (stessa unità di <paramref name="tolleranza"/>)</param>
    public static List<Vertice> Calcola(IEnumerable<(string Etichetta, IEnumerable<PointD[]> Anelli)> particelle, double tolleranza = 0.05)
    {
        var celle = new Dictionary<(long, long), List<(PointD P, string Et, double Angolo)>>();
        (long, long) Cella(PointD p) => ((long)Math.Floor(p.X / tolleranza), (long)Math.Floor(p.Y / tolleranza));
        foreach (var (et, anelli) in particelle)
        {
            int k = 0;
            foreach (var r0 in anelli)
            {
                var r = r0.ToList();
                if (r.Count > 1 && Math.Abs(r[0].X - r[^1].X) < 1e-9 && Math.Abs(r[0].Y - r[^1].Y) < 1e-9) r.RemoveAt(r.Count - 1);
                if (r.Count < 3) { k++; continue; }
                // interno della particella a sinistra: anello esterno antiorario, fori orari
                double area = 0;
                for (int i = 0, j = r.Count - 1; i < r.Count; j = i++) area += r[j].X * r[i].Y - r[i].X * r[j].Y;
                if ((k == 0) != (area > 0)) r.Reverse();
                for (int i = 0; i < r.Count; i++)
                {
                    var p = r[i]; var prev = r[(i - 1 + r.Count) % r.Count]; var next = r[(i + 1) % r.Count];
                    double a1 = Math.Atan2(next.Y - p.Y, next.X - p.X), a2 = Math.Atan2(prev.Y - p.Y, prev.X - p.X);
                    double ang = a2 - a1; while (ang <= 0) ang += 2 * Math.PI; while (ang > 2 * Math.PI) ang -= 2 * Math.PI;
                    var c = Cella(p);
                    if (!celle.TryGetValue(c, out var l)) celle[c] = l = new();
                    l.Add((p, et, ang));
                }
                k++;
            }
        }
        var usati = new HashSet<(long, long)>();
        var res = new List<Vertice>();
        foreach (var (c, _) in celle)
        {
            if (usati.Contains(c)) continue;
            // raccoglie la cella e le vicine (i punti a cavallo di due celle)
            var gruppo = new List<(PointD P, string Et, double Angolo)>();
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
            double coperto = gruppo.Sum(g => g.Angolo);
            res.Add(new Vertice(new PointD(gruppo.Average(g => g.P.X), gruppo.Average(g => g.P.Y)), et.Count, et, coperto < 2 * Math.PI - 0.02));
        }
        return res;
    }
}
