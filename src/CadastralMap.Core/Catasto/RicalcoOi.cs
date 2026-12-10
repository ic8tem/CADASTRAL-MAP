using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Ricalco degli originali d'impianto: dai pixel d'inchiostro dell'immagine alle polilinee (assottigliamento di Zhang-Suen,
/// inseguimento dei tratti, semplificazione di Douglas-Peucker) e confronto dei tratti con la mappa attuale.
/// Codice scritto da capo per CADASTRAL-MAP.
/// </summary>
public static class RicalcoOi
{
    /// <summary>
    /// Vettorizza una maschera d'inchiostro (true = inchiostro, riga per riga dall'alto) in polilinee nelle coordinate date da
    /// <paramref name="coordinate"/> (colonna, riga del centro del pixel → coordinate). Tratti più corti di
    /// <paramref name="minimoPixel"/> pixel vengono scartati (macchie, puntini); <paramref name="tolleranza"/> è la semplificazione
    /// nelle stesse unità delle coordinate.
    /// </summary>
    public static List<PointD[]> Vettorizza(bool[] inchiostro, int w, int h, Func<double, double, PointD> coordinate,
                                            double tolleranza, int minimoPixel = 6, CancellationToken ct = default)
    {
        if (inchiostro.Length != w * h) throw new ArgumentException("Dimensioni della maschera non coerenti.");
        var img = new byte[w * h];
        for (int i = 0; i < img.Length; i++) img[i] = inchiostro[i] ? (byte)1 : (byte)0;
        // il bordo resta vuoto: semplifica i controlli sui vicini
        for (int x = 0; x < w; x++) { img[x] = 0; img[(h - 1) * w + x] = 0; }
        for (int y = 0; y < h; y++) { img[y * w] = 0; img[y * w + w - 1] = 0; }
        Assottiglia(img, w, h, ct);
        var tratti = Insegui(img, w, h, minimoPixel, ct);
        var res = new List<PointD[]>(tratti.Count);
        foreach (var t in tratti)
        {
            var pts = t.Select(p => coordinate(p.X + 0.5, p.Y + 0.5)).ToList();
            var s = DouglasPeucker(pts, tolleranza);
            if (s.Count >= 2) res.Add(s.ToArray());
        }
        return res;
    }

    // ------------------------------------------------------------------ assottigliamento (Zhang-Suen)

    private static readonly int[] Dx = { 0, 1, 1, 1, 0, -1, -1, -1 };
    private static readonly int[] Dy = { -1, -1, 0, 1, 1, 1, 0, -1 };

    private static void Assottiglia(byte[] img, int w, int h, CancellationToken ct)
    {
        var togli = new List<int>();
        bool cambiato = true;
        int giri = 0;
        while (cambiato && giri++ < 200)
        {
            ct.ThrowIfCancellationRequested();
            cambiato = false;
            for (int passo = 0; passo < 2; passo++)
            {
                togli.Clear();
                for (int y = 1; y < h - 1; y++)
                {
                    int r = y * w;
                    for (int x = 1; x < w - 1; x++)
                    {
                        int i = r + x;
                        if (img[i] == 0) continue;
                        int p2 = img[i - w], p3 = img[i - w + 1], p4 = img[i + 1], p5 = img[i + w + 1];
                        int p6 = img[i + w], p7 = img[i + w - 1], p8 = img[i - 1], p9 = img[i - w - 1];
                        int b = p2 + p3 + p4 + p5 + p6 + p7 + p8 + p9;
                        if (b < 2 || b > 6) continue;
                        int a = (p2 == 0 && p3 == 1 ? 1 : 0) + (p3 == 0 && p4 == 1 ? 1 : 0) + (p4 == 0 && p5 == 1 ? 1 : 0) + (p5 == 0 && p6 == 1 ? 1 : 0)
                              + (p6 == 0 && p7 == 1 ? 1 : 0) + (p7 == 0 && p8 == 1 ? 1 : 0) + (p8 == 0 && p9 == 1 ? 1 : 0) + (p9 == 0 && p2 == 1 ? 1 : 0);
                        if (a != 1) continue;
                        if (passo == 0 ? (p2 * p4 * p6 != 0 || p4 * p6 * p8 != 0) : (p2 * p4 * p8 != 0 || p2 * p6 * p8 != 0)) continue;
                        togli.Add(i);
                    }
                }
                foreach (int i in togli) img[i] = 0;
                if (togli.Count > 0) cambiato = true;
            }
        }
    }

    // ------------------------------------------------------------------ inseguimento dei tratti

    private static int Vicini(byte[] img, int w, int i)
    {
        int x = i % w, y = i / w, n = 0;
        for (int k = 0; k < 8; k++) if (img[(y + Dy[k]) * w + x + Dx[k]] != 0) n++;
        return n;
    }

    /// <summary>Insegue lo scheletro: parte dalle estremità e dai nodi, poi chiude gli anelli rimasti. Ogni pixel è usato una volta sola.</summary>
    private static List<List<(int X, int Y)>> Insegui(byte[] img, int w, int h, int minimo, CancellationToken ct)
    {
        var usato = new bool[img.Length];
        var res = new List<List<(int, int)>>();
        var partenze = new List<int>();
        for (int i = 0; i < img.Length; i++)
            if (img[i] != 0 && Vicini(img, w, i) != 2) partenze.Add(i);

        void Da(int start)
        {
            // un tratto per ogni vicino non ancora usato del punto di partenza
            for (int k = 0; k < 8; k++)
            {
                int x0 = start % w, y0 = start / w;
                int j = (y0 + Dy[k]) * w + x0 + Dx[k];
                if (img[j] == 0 || usato[j]) continue;
                var t = new List<(int, int)> { (x0, y0) };
                usato[start] = true;
                int cur = j;
                while (true)
                {
                    usato[cur] = true;
                    t.Add((cur % w, cur / w));
                    if (cur != start && Vicini(img, w, cur) != 2 && t.Count > 2) break; // nodo o estremità
                    int prossimo = -1;
                    int cx = cur % w, cy = cur / w;
                    // prima i vicini in croce, poi quelli in diagonale: lo scheletro resta continuo
                    foreach (int kk in new[] { 0, 2, 4, 6, 1, 3, 5, 7 })
                    {
                        int n = (cy + Dy[kk]) * w + cx + Dx[kk];
                        if (img[n] != 0 && !usato[n]) { prossimo = n; break; }
                    }
                    if (prossimo < 0) break;
                    cur = prossimo;
                }
                if (t.Count >= minimo) res.Add(t);
            }
        }

        foreach (int s in partenze) { ct.ThrowIfCancellationRequested(); Da(s); }
        // anelli chiusi (nessuna estremità né nodo)
        for (int i = 0; i < img.Length; i++)
            if (img[i] != 0 && !usato[i]) { ct.ThrowIfCancellationRequested(); Da(i); }
        return res;
    }

    // ------------------------------------------------------------------ semplificazione

    public static List<PointD> DouglasPeucker(IReadOnlyList<PointD> p, double tol)
    {
        if (p.Count < 3) return p.ToList();
        var tieni = new bool[p.Count];
        tieni[0] = tieni[^1] = true;
        var pila = new Stack<(int, int)>();
        pila.Push((0, p.Count - 1));
        while (pila.Count > 0)
        {
            var (a, b) = pila.Pop();
            double max = -1; int idx = -1;
            for (int i = a + 1; i < b; i++)
            {
                double d = DistanzaSegmento(p[i], p[a], p[b]);
                if (d > max) { max = d; idx = i; }
            }
            if (idx >= 0 && max > tol) { tieni[idx] = true; pila.Push((a, idx)); pila.Push((idx, b)); }
        }
        var r = new List<PointD>();
        for (int i = 0; i < p.Count; i++) if (tieni[i]) r.Add(p[i]);
        return r;
    }

    public static double DistanzaSegmento(PointD p, PointD a, PointD b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
        double t = l2 > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1) : 0;
        double ex = a.X + t * dx - p.X, ey = a.Y + t * dy - p.Y;
        return Math.Sqrt(ex * ex + ey * ey);
    }

    // ------------------------------------------------------------------ confronto con la mappa attuale

    /// <summary>Indice a griglia dei segmenti della mappa, per trovare in fretta la distanza di un punto dal segmento più vicino.</summary>
    public sealed class IndiceSegmenti
    {
        private readonly Dictionary<(int, int), List<(PointD A, PointD B)>> _celle = new();
        private readonly double _lato;

        public IndiceSegmenti(IEnumerable<(PointD A, PointD B)> segmenti, double lato)
        {
            _lato = lato;
            foreach (var s in segmenti)
            {
                int x0 = (int)Math.Floor(Math.Min(s.A.X, s.B.X) / lato), x1 = (int)Math.Floor(Math.Max(s.A.X, s.B.X) / lato);
                int y0 = (int)Math.Floor(Math.Min(s.A.Y, s.B.Y) / lato), y1 = (int)Math.Floor(Math.Max(s.A.Y, s.B.Y) / lato);
                if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > 10_000) continue; // segmento anomalo
                for (int x = x0; x <= x1; x++)
                    for (int y = y0; y <= y1; y++)
                    {
                        if (!_celle.TryGetValue((x, y), out var l)) _celle[(x, y)] = l = new();
                        l.Add(s);
                    }
            }
        }

        /// <summary>Distanza dal segmento più vicino entro <paramref name="massimo"/>; oltre, restituisce double.PositiveInfinity.</summary>
        public double Distanza(PointD p, double massimo)
        {
            int r = (int)Math.Ceiling(massimo / _lato);
            int cx = (int)Math.Floor(p.X / _lato), cy = (int)Math.Floor(p.Y / _lato);
            double best = double.PositiveInfinity;
            for (int x = cx - r; x <= cx + r; x++)
                for (int y = cy - r; y <= cy + r; y++)
                    if (_celle.TryGetValue((x, y), out var l))
                        foreach (var s in l) best = Math.Min(best, DistanzaSegmento(p, s.A, s.B));
            return best <= massimo ? best : double.PositiveInfinity;
        }
    }

    /// <summary>Esito del confronto: tratti dell'originale divisi in coincidenti e diversi, e le statistiche sulla lunghezza.</summary>
    public sealed record Confronto(List<PointD[]> Coincidenti, List<PointD[]> Diversi, double LunghezzaTotale,
                                   double LunghezzaEntro1, double LunghezzaEntro2, double LunghezzaEntro5, double Soglia)
    {
        public double Quota(double l) => LunghezzaTotale > 0 ? l / LunghezzaTotale : 0;
    }

    /// <summary>
    /// Confronta le polilinee del ricalco con i segmenti della mappa attuale: ogni tratto viene campionato ogni
    /// <paramref name="passo"/> e diviso nei pezzi più vicini e più lontani di <paramref name="soglia"/> dalla mappa.
    /// </summary>
    public static Confronto Confronta(IReadOnlyList<PointD[]> ricalco, IEnumerable<(PointD A, PointD B)> mappa, double soglia = 2.0, double passo = 0.5)
    {
        var ind = new IndiceSegmenti(mappa, Math.Max(5, soglia * 4));
        var vicini = new List<PointD[]>(); var lontani = new List<PointD[]>();
        double tot = 0, e1 = 0, e2 = 0, e5 = 0;
        foreach (var pl in ricalco)
        {
            var pezzo = new List<PointD>(); bool? statoPezzo = null;
            void Chiudi()
            {
                if (pezzo.Count >= 2) (statoPezzo == true ? vicini : lontani).Add(pezzo.ToArray());
            }
            for (int k = 0; k + 1 < pl.Length; k++)
            {
                var a = pl[k]; var b = pl[k + 1];
                double l = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                int n = Math.Max(1, (int)Math.Ceiling(l / passo));
                for (int s = 0; s < n; s++)
                {
                    double t0 = (double)s / n, tm = (s + 0.5) / n, t1 = (double)(s + 1) / n;
                    var p0 = new PointD(a.X + (b.X - a.X) * t0, a.Y + (b.Y - a.Y) * t0);
                    var pm = new PointD(a.X + (b.X - a.X) * tm, a.Y + (b.Y - a.Y) * tm);
                    var p1 = new PointD(a.X + (b.X - a.X) * t1, a.Y + (b.Y - a.Y) * t1);
                    double d = ind.Distanza(pm, 5);
                    double ls = l / n;
                    tot += ls;
                    if (d <= 1) e1 += ls;
                    if (d <= 2) e2 += ls;
                    if (d <= 5) e5 += ls;
                    bool vicino = d <= soglia;
                    if (statoPezzo != vicino)
                    {
                        Chiudi();
                        pezzo = new List<PointD> { p0 };
                        statoPezzo = vicino;
                    }
                    pezzo.Add(p1);
                }
            }
            Chiudi();
        }
        return new Confronto(vicini, lontani, tot, e1, e2, e5, soglia);
    }
}
