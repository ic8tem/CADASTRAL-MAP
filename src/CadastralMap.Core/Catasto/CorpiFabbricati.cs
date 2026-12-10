using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Corpi di fabbrica di una particella: superficie e perimetro di ciascun corpo, dai bordi vettoriali del CXF
/// oppure dall'immagine dei fabbricati del servizio WMS dell'Agenzia (maschera di pixel).
/// </summary>
public static class CorpiFabbricati
{
    /// <summary>Un corpo di fabbrica: superficie (m²), perimetro esterno (m), contorno esterno.</summary>
    public sealed record Corpo(double Area, double Perimetro, PointD[] Contorno);

    /// <summary>Superficie e perimetro di un poligono con fori (primo anello esterno): perimetro dei soli bordi esterni.</summary>
    public static (double Area, double Perimetro) Misura(IReadOnlyList<PointD[]> anelli)
    {
        if (anelli.Count == 0) return (0, 0);
        double area = Math.Abs(Polygon.RingArea(anelli[0]));
        for (int k = 1; k < anelli.Count; k++) area -= Math.Abs(Polygon.RingArea(anelli[k]));
        return (Math.Max(0, area), Perimetro(anelli[0]));
    }

    public static double Perimetro(PointD[] r)
    {
        double p = 0;
        for (int i = 0, j = r.Length - 1; i < r.Length; j = i++)
            p += Math.Sqrt((r[i].X - r[j].X) * (r[i].X - r[j].X) + (r[i].Y - r[j].Y) * (r[i].Y - r[j].Y));
        return p;
    }

    /// <summary>
    /// Corpi da una maschera di pixel (true = fabbricato), riga per riga dall'alto. <paramref name="angolo"/> porta l'angolo
    /// di un pixel (colonna, riga, anche frazionari) in metri. La superficie conta i pixel (cortili esclusi); il perimetro è
    /// quello del contorno esterno, semplificato per togliere la scalettatura dei pixel. Corpi più piccoli di
    /// <paramref name="minimoPixel"/> pixel vengono scartati.
    /// </summary>
    public static List<Corpo> DaMaschera(bool[] m, int w, int h, Func<double, double, PointD> angolo, int minimoPixel = 20)
    {
        if (m.Length != w * h) throw new ArgumentException("Dimensioni della maschera non coerenti.");
        var lab = new int[w * h];
        var res = new List<Corpo>();
        var coda = new Queue<int>();
        int etichetta = 0;
        // area di un pixel in metri (la trasformazione è affine: uguale ovunque)
        var o = angolo(0, 0); var ux = angolo(1, 0); var vy = angolo(0, 1);
        double cella = Math.Abs((ux.X - o.X) * (vy.Y - o.Y) - (ux.Y - o.Y) * (vy.X - o.X));
        for (int s = 0; s < m.Length; s++)
        {
            if (!m[s] || lab[s] != 0) continue;
            etichetta++;
            int conta = 0;
            lab[s] = etichetta; coda.Enqueue(s);
            while (coda.Count > 0)
            {
                int i = coda.Dequeue(); conta++;
                int x = i % w, y = i / w;
                if (x > 0 && m[i - 1] && lab[i - 1] == 0) { lab[i - 1] = etichetta; coda.Enqueue(i - 1); }
                if (x < w - 1 && m[i + 1] && lab[i + 1] == 0) { lab[i + 1] = etichetta; coda.Enqueue(i + 1); }
                if (y > 0 && m[i - w] && lab[i - w] == 0) { lab[i - w] = etichetta; coda.Enqueue(i - w); }
                if (y < h - 1 && m[i + w] && lab[i + w] == 0) { lab[i + w] = etichetta; coda.Enqueue(i + w); }
            }
            if (conta < minimoPixel) continue;
            var anello = ContornoEsterno(lab, w, h, etichetta);
            if (anello.Count < 3) continue;
            var semplice = RicalcoOi.DouglasPeucker(anello.Append(anello[0]).Select(p => new PointD(p.X, p.Y)).ToList(), 0.75);
            if (semplice.Count > 1 && semplice[0] == semplice[^1]) semplice.RemoveAt(semplice.Count - 1);
            var contorno = semplice.Select(p => angolo(p.X, p.Y)).ToArray();
            res.Add(new Corpo(conta * cella, Perimetro(contorno), contorno));
        }
        return res.OrderByDescending(c => c.Area).ToList();
    }

    /// <summary>
    /// Contorno esterno di una regione: lati dei pixel tra dentro e fuori, concatenati in anelli sugli angoli dei pixel;
    /// restituisce l'anello di superficie maggiore (quello esterno).
    /// </summary>
    private static List<(int X, int Y)> ContornoEsterno(int[] lab, int w, int h, int e)
    {
        bool D(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && lab[y * w + x] == e;
        // lati orientati con il dentro a destra (nel verso dello schermo, y verso il basso)
        var uscenti = new Dictionary<(int, int), List<(int, int)>>();
        void Lato((int, int) a, (int, int) b)
        {
            if (!uscenti.TryGetValue(a, out var l)) uscenti[a] = l = new List<(int, int)>(1);
            l.Add(b);
        }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (!D(x, y)) continue;
                if (!D(x, y - 1)) Lato((x, y), (x + 1, y));
                if (!D(x + 1, y)) Lato((x + 1, y), (x + 1, y + 1));
                if (!D(x, y + 1)) Lato((x + 1, y + 1), (x, y + 1));
                if (!D(x - 1, y)) Lato((x, y + 1), (x, y));
            }
        List<(int X, int Y)> migliore = new();
        double areaMax = 0;
        while (uscenti.Count > 0)
        {
            var inizio = uscenti.Keys.First();
            var anello = new List<(int X, int Y)>();
            var cur = inizio;
            int guardia = 0;
            while (uscenti.TryGetValue(cur, out var l) && guardia++ < 4 * w * h + 8)
            {
                var prossimo = l[^1];
                l.RemoveAt(l.Count - 1);
                if (l.Count == 0) uscenti.Remove(cur);
                anello.Add(cur);
                cur = prossimo;
                if (cur == inizio) break;
            }
            double a = 0;
            for (int i = 0, j = anello.Count - 1; i < anello.Count; j = i++) a += (double)(anello[j].X + anello[i].X) * (anello[j].Y - anello[i].Y);
            if (Math.Abs(a) > areaMax) { areaMax = Math.Abs(a); migliore = anello; }
        }
        // toglie i vertici allineati (lati consecutivi nella stessa direzione)
        var r = new List<(int X, int Y)>();
        for (int i = 0; i < migliore.Count; i++)
        {
            var p = migliore[(i - 1 + migliore.Count) % migliore.Count]; var c = migliore[i]; var n = migliore[(i + 1) % migliore.Count];
            if ((c.X - p.X) * (n.Y - c.Y) - (c.Y - p.Y) * (n.X - c.X) != 0) r.Add(c);
        }
        return r;
    }
}
