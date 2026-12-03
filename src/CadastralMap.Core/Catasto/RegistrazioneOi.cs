using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Aggancio automatico di un originale d'impianto alla mappa attuale: i tratti scuri dell'immagine (in coordinate catastali
/// del file .jgw) vengono sovrapposti ai lati delle particelle e al contorno del foglio (in UTM) cercando la trasformazione
/// conforme (traslazione, rotazione, scala) che li fa coincidere meglio ("chamfer matching" su una mappa delle distanze).
/// Serve per i comuni senza CXF né origine nota; la precisione è quella del disegno, in genere 1-2 m.
/// </summary>
public static class RegistrazioneOi
{
    /// <summary>Trasformazione da catastale (Est, Nord) a UTM: E = s(cosθ·x − sinθ·y) + Tx, N = s(sinθ·x + cosθ·y) + Ty.</summary>
    public sealed record Similitudine(double Scala, double Rotazione, double Tx, double Ty)
    {
        public (double E, double N) Applica(double x, double y)
        {
            double c = Math.Cos(Rotazione) * Scala, s = Math.Sin(Rotazione) * Scala;
            return (c * x - s * y + Tx, s * x + c * y + Ty);
        }
    }

    /// <param name="Coincidenti">quota dei tratti dell'originale entro 1 m da un lato della mappa attuale (0-1)</param>
    /// <param name="Contrasto">costo migliore diviso il costo mediano delle posizioni provate: più è basso, più l'aggancio è netto</param>
    public sealed record Esito(Similitudine T, double Coincidenti, double ScartoMedio, double Contrasto, int Punti)
    {
        public bool Affidabile => Coincidenti >= 0.20 && Contrasto <= 0.6;

        /// <summary>Parametri per <see cref="AggancioCassini.Fissi"/>: Helmert da UTM (zona) a catastale.</summary>
        public double[] Fissi(int zona, PointD centroCs)
        {
            var pts = new List<(double E, double N, double Est, double Nord)>();
            foreach (var dx in new[] { -1500.0, 0, 1500 })
                foreach (var dy in new[] { -1500.0, 0, 1500 })
                {
                    double x = centroCs.X + dx, y = centroCs.Y + dy;
                    var (e, n) = T.Applica(x, y);
                    pts.Add((e, n, x, y));
                }
            var h = Helmert2D.Stima(pts)!;
            var c = T.Applica(centroCs.X, centroCs.Y);
            return new[] { h.A, h.B, h.C, h.D, zona, ScartoMedio, Punti, c.E, c.N };
        }
    }

    /// <summary>Mappa delle distanze (m) dai lati, su una griglia regolare in UTM.</summary>
    private sealed class Distanze
    {
        public double X0, Y0, Passo; public int W, H; public float[] D = Array.Empty<float>();

        public static Distanze Da(IReadOnlyList<(PointD A, PointD B)> lati, double margine, double passo)
        {
            double minx = double.MaxValue, miny = double.MaxValue, maxx = double.MinValue, maxy = double.MinValue;
            foreach (var (a, b) in lati)
            {
                minx = Math.Min(minx, Math.Min(a.X, b.X)); maxx = Math.Max(maxx, Math.Max(a.X, b.X));
                miny = Math.Min(miny, Math.Min(a.Y, b.Y)); maxy = Math.Max(maxy, Math.Max(a.Y, b.Y));
            }
            var g = new Distanze { X0 = minx - margine, Y0 = miny - margine, Passo = passo };
            g.W = (int)Math.Ceiling((maxx - minx + 2 * margine) / passo) + 1;
            g.H = (int)Math.Ceiling((maxy - miny + 2 * margine) / passo) + 1;
            if ((long)g.W * g.H > 60_000_000) throw new InvalidOperationException("Area troppo grande per l'aggancio automatico.");
            var d = new float[g.W * g.H];
            Array.Fill(d, 1e6f);
            foreach (var (a, b) in lati)
            {
                double len = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2));
                int n = Math.Max(1, (int)(len / (passo * 0.5)));
                for (int k = 0; k <= n; k++)
                {
                    double x = a.X + (b.X - a.X) * k / n, y = a.Y + (b.Y - a.Y) * k / n;
                    int i = (int)Math.Round((x - g.X0) / passo), j = (int)Math.Round((y - g.Y0) / passo);
                    if (i >= 0 && j >= 0 && i < g.W && j < g.H) d[j * g.W + i] = 0;
                }
            }
            // distanza a smusso 3-4 in due passate
            float a1 = (float)passo, a2 = (float)(passo * 1.41421356);
            int w = g.W, h = g.H;
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    int p = j * w + i; float v = d[p];
                    if (i > 0) v = Math.Min(v, d[p - 1] + a1);
                    if (j > 0)
                    {
                        v = Math.Min(v, d[p - w] + a1);
                        if (i > 0) v = Math.Min(v, d[p - w - 1] + a2);
                        if (i < w - 1) v = Math.Min(v, d[p - w + 1] + a2);
                    }
                    d[p] = v;
                }
            for (int j = h - 1; j >= 0; j--)
                for (int i = w - 1; i >= 0; i--)
                {
                    int p = j * w + i; float v = d[p];
                    if (i < w - 1) v = Math.Min(v, d[p + 1] + a1);
                    if (j < h - 1)
                    {
                        v = Math.Min(v, d[p + w] + a1);
                        if (i < w - 1) v = Math.Min(v, d[p + w + 1] + a2);
                        if (i > 0) v = Math.Min(v, d[p + w - 1] + a2);
                    }
                    d[p] = v;
                }
            g.D = d;
            return g;
        }

        public float A(double x, double y, float fuori)
        {
            double fi = (x - X0) / Passo, fj = (y - Y0) / Passo;
            int i = (int)fi, j = (int)fj;
            if (fi < 0 || fj < 0 || i >= W - 1 || j >= H - 1) return fuori;
            double u = fi - i, v = fj - j; int p = j * W + i;
            return (float)(D[p] * (1 - u) * (1 - v) + D[p + 1] * u * (1 - v) + D[p + W] * (1 - u) * v + D[p + W + 1] * u * v);
        }
    }

    private static double Costo(Distanze g, IReadOnlyList<PointD> pts, int n, Similitudine t, double tetto)
    {
        double c = Math.Cos(t.Rotazione) * t.Scala, s = Math.Sin(t.Rotazione) * t.Scala, somma = 0;
        float cap = (float)tetto;
        for (int k = 0; k < n; k++)
        {
            var p = pts[k];
            somma += Math.Min(cap, g.A(c * p.X - s * p.Y + t.Tx, s * p.X + c * p.Y + t.Ty, cap));
        }
        return somma / n;
    }

    /// <summary>
    /// Cerca la sovrapposizione migliore. <paramref name="trattiCs"/>: punti scuri dell'originale (Est, Nord catastali);
    /// <paramref name="latiUtm"/>: lati delle particelle e del foglio attuali in UTM. Null se non si trova nulla di sensato.
    /// </summary>
    public static Esito? Allinea(IReadOnlyList<PointD> trattiCs, IReadOnlyList<(PointD A, PointD B)> latiUtm,
                                 double raggio = 300, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (trattiCs.Count < 200 || latiUtm.Count < 4) return null;
        var rnd = new Random(12345);
        var pts = trattiCs.OrderBy(_ => rnd.Next()).Take(20000).ToList();
        progress?.Report("Preparo la mappa delle distanze…");
        var g = Distanze.Da(latiUtm, raggio + 50, 1.0);
        var g4 = Distanze.Da(latiUtm, raggio + 50, 4.0);

        // partenza: baricentro dei tratti sul baricentro dei lati (pesato con la lunghezza)
        double sx = 0, sy = 0, sl = 0;
        foreach (var (a, b) in latiUtm)
        {
            double l = Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2));
            sx += (a.X + b.X) / 2 * l; sy += (a.Y + b.Y) / 2 * l; sl += l;
        }
        double cxU = sx / sl, cyU = sy / sl, cxC = pts.Average(p => p.X), cyC = pts.Average(p => p.Y);

        // 1) ricerca a griglia grossolana (mappa delle distanze a 4 m): rotazione ±3° a passi di 1°, traslazione ±raggio a passi di 4 m
        int nG = Math.Min(600, pts.Count);
        var costi = new List<double>();
        var migliore = (Costo: double.MaxValue, T: new Similitudine(1, 0, 0, 0));
        for (double rotG = -3; rotG <= 3.0001; rotG += 1)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Cerco la posizione (rotazione {rotG:+0.0;-0.0;0}°)…");
            double r = rotG * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
            double tx0 = cxU - (c * cxC - s * cyC), ty0 = cyU - (s * cxC + c * cyC);
            for (double dx = -raggio; dx <= raggio; dx += 4)
                for (double dy = -raggio; dy <= raggio; dy += 4)
                {
                    var t = new Similitudine(1, r, tx0 + dx, ty0 + dy);
                    double k = Costo(g4, pts, nG, t, 12);
                    costi.Add(k);
                    if (k < migliore.Costo) migliore = (k, t);
                }
        }
        costi.Sort();
        double mediana = costi[costi.Count / 2];

        // 2) affinamento locale con tetto decrescente (simplesso di Nelder-Mead su Tx, Ty, rotazione, scala)
        var best = migliore.T;
        foreach (var (tetto, n) in new[] { (6.0, 4000), (3.0, 8000), (1.5, pts.Count) })
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Affino l'aggancio (tolleranza {tetto:0.0} m)…");
            int nn = Math.Min(n, pts.Count);
            best = NelderMead(best, t => Costo(g, pts, nn, t, tetto) + 50 * Math.Pow(t.Scala - 1, 2), tetto);
        }
        // qualità
        double cc = Math.Cos(best.Rotazione) * best.Scala, ss = Math.Sin(best.Rotazione) * best.Scala;
        int dentro = 0; double somma = 0;
        foreach (var p in pts)
        {
            float d = g.A(cc * p.X - ss * p.Y + best.Tx, ss * p.X + cc * p.Y + best.Ty, 99);
            if (d <= 1.0) { dentro++; somma += d * d; }
        }
        double frazione = (double)dentro / pts.Count;
        double finale = Costo(g4, pts, nG, best, 12);
        return new Esito(best, frazione, dentro > 0 ? Math.Sqrt(somma / dentro) : 99, mediana > 0 ? finale / mediana : 1, pts.Count);
    }

    private static Similitudine NelderMead(Similitudine t0, Func<Similitudine, double> f, double passo)
    {
        double[] V(Similitudine t) => new[] { t.Tx, t.Ty, t.Rotazione * 1000, (t.Scala - 1) * 10000 };
        Similitudine S(double[] v) => new(1 + v[3] / 10000, v[2] / 1000, v[0], v[1]);
        var x0 = V(t0);
        var simplesso = new List<double[]> { x0 };
        double[] delta = { passo, passo, passo * 2, passo * 20 }; // rotazione in mrad, scala in decimi di millesimo
        for (int i = 0; i < 4; i++) { var x = (double[])x0.Clone(); x[i] += delta[i]; simplesso.Add(x); }
        var val = simplesso.Select(x => f(S(x))).ToList();
        for (int it = 0; it < 400; it++)
        {
            var ord = Enumerable.Range(0, 5).OrderBy(i => val[i]).ToList();
            simplesso = ord.Select(i => simplesso[i]).ToList(); val = ord.Select(i => val[i]).ToList();
            if (Math.Abs(val[4] - val[0]) < 1e-6 && it > 30) break;
            var c = new double[4];
            for (int i = 0; i < 4; i++) for (int k = 0; k < 4; k++) c[k] += simplesso[i][k] / 4;
            double[] P(double a) => Enumerable.Range(0, 4).Select(k => c[k] + a * (simplesso[4][k] - c[k])).ToArray();
            var xr = P(-1); double fr = f(S(xr));
            if (fr < val[0])
            {
                var xe = P(-2); double fe = f(S(xe));
                if (fe < fr) { simplesso[4] = xe; val[4] = fe; } else { simplesso[4] = xr; val[4] = fr; }
            }
            else if (fr < val[3]) { simplesso[4] = xr; val[4] = fr; }
            else
            {
                var xc = P(0.5); double fc = f(S(xc));
                if (fc < val[4]) { simplesso[4] = xc; val[4] = fc; }
                else
                    for (int i = 1; i < 5; i++)
                    {
                        for (int k = 0; k < 4; k++) simplesso[i][k] = simplesso[0][k] + 0.5 * (simplesso[i][k] - simplesso[0][k]);
                        val[i] = f(S(simplesso[i]));
                    }
            }
        }
        int b = Enumerable.Range(0, 5).OrderBy(i => val[i]).First();
        return S(simplesso[b]);
    }
}
