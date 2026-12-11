using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

/// <summary>Posizione proposta per uno sviluppo: angolo in alto a sinistra in UTM, metri per pixel dello sviluppo, rotazione.</summary>
public sealed record PosizioneSviluppo(double E, double N, double MetriPixel, double RotazioneGradi, double Coincidenza, double DistanzaMedia, double Rapporto);

/// <summary>
/// Riconoscimento delle forme di uno sviluppo: i tratti d'inchiostro del riquadro vengono confrontati con i lati delle
/// particelle attuali (mappa delle distanze), provando le scale tipiche degli sviluppi (1/2, 2/5, 1/3, 1/4, 1/5 di quella
/// del foglio), piccole rotazioni attorno a quella del foglio e tutte le posizioni nell'area del foglio.
/// La coincidenza è la quota di tratti che cadono entro 1,5 m da un lato attuale.
/// </summary>
public static class RiconoscimentoSviluppo
{
    public static readonly double[] RapportiTipici = { 1.0 / 2, 2.0 / 5, 1.0 / 3, 1.0 / 4, 1.0 / 5 };

    /// <summary>Pixel d'inchiostro di un'immagine RGBA, assottigliati a una griglia di passo dato (lontani dal bordo del riquadro).</summary>
    public static List<(double X, double Y)> PuntiInchiostro(byte[] rgba, int w, int h, int massimo = 4000)
    {
        var ist = new int[256];
        int Lum(int i) => (rgba[i] * 299 + rgba[i + 1] * 587 + rgba[i + 2] * 114) / 1000;
        for (int i = 0; i < w * h; i++) if (rgba[i * 4 + 3] > 0) ist[Lum(i * 4)]++;
        int tot = ist.Sum(), acc = 0, mediana = 255;
        for (int i = 0; i < 256; i++) { acc += ist[i]; if (acc >= tot / 2) { mediana = i; break; } }
        int soglia = Math.Max(20, mediana - 70);
        int bordo = Math.Max(4, (int)(Math.Min(w, h) * 0.04)); // la cornice del riquadro non è un lato di particella
        var celle = new HashSet<(int, int)>();
        var res = new List<(double, double)>();
        int passo = Math.Max(2, (int)Math.Sqrt((double)w * h / 60000));
        for (int y = bordo; y < h - bordo; y++)
            for (int x = bordo; x < w - bordo; x++)
            {
                int i = (y * w + x) * 4;
                if (rgba[i + 3] == 0 || Lum(i) >= soglia) continue;
                if (celle.Add((x / passo, y / passo))) res.Add((x, y));
            }
        if (res.Count <= massimo) return res;
        var rnd = new Random(1);
        return res.OrderBy(_ => rnd.Next()).Take(massimo).ToList();
    }

    /// <summary>Mappa delle distanze (metri) dai lati, su una griglia di passo <paramref name="res"/> metri.</summary>
    public sealed class MappaDistanze
    {
        public double MinE, MinN, Res; public int W, H; public float[] D = Array.Empty<float>();
        public double At(double e, double n)
        {
            int x = (int)((e - MinE) / Res), y = (int)((n - MinN) / Res);
            if (x < 0 || y < 0 || x >= W || y >= H) return 30;
            return D[y * W + x];
        }
    }

    public static MappaDistanze Distanze(IReadOnlyList<(PointD A, PointD B)> lati, BBox area, double res)
    {
        var m = new MappaDistanze { MinE = area.MinX, MinN = area.MinY, Res = res, W = (int)Math.Ceiling(area.Width / res) + 1, H = (int)Math.Ceiling(area.Height / res) + 1 };
        var d = new float[m.W * m.H];
        Array.Fill(d, 1e6f);
        foreach (var (a, b) in lati)
        {
            double len = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            int n = Math.Max(1, (int)(len / (res * 0.5)));
            for (int k = 0; k <= n; k++)
            {
                double e = a.X + (b.X - a.X) * k / n, nn = a.Y + (b.Y - a.Y) * k / n;
                int x = (int)((e - m.MinE) / res), y = (int)((nn - m.MinN) / res);
                if (x >= 0 && y >= 0 && x < m.W && y < m.H) d[y * m.W + x] = 0;
            }
        }
        // distanza chamfer 3-4 in due passate (in passi di griglia), poi in metri
        float c1 = 1f, c2 = 1.4142f;
        for (int y = 0; y < m.H; y++)
            for (int x = 0; x < m.W; x++)
            {
                int i = y * m.W + x; float v = d[i];
                if (x > 0) v = Math.Min(v, d[i - 1] + c1);
                if (y > 0) { v = Math.Min(v, d[i - m.W] + c1); if (x > 0) v = Math.Min(v, d[i - m.W - 1] + c2); if (x < m.W - 1) v = Math.Min(v, d[i - m.W + 1] + c2); }
                d[i] = v;
            }
        for (int y = m.H - 1; y >= 0; y--)
            for (int x = m.W - 1; x >= 0; x--)
            {
                int i = y * m.W + x; float v = d[i];
                if (x < m.W - 1) v = Math.Min(v, d[i + 1] + c1);
                if (y < m.H - 1) { v = Math.Min(v, d[i + m.W] + c1); if (x < m.W - 1) v = Math.Min(v, d[i + m.W + 1] + c2); if (x > 0) v = Math.Min(v, d[i + m.W - 1] + c2); }
                d[i] = v;
            }
        for (int i = 0; i < d.Length; i++) d[i] = (float)Math.Min(30, d[i] * res);
        m.D = d;
        return m;
    }

    /// <summary>Punto UTM di un pixel dello sviluppo per una posizione.</summary>
    public static (double E, double N) Punto(PosizioneSviluppo p, double x, double y)
    {
        double t = p.RotazioneGradi * Math.PI / 180, c = Math.Cos(t), s = Math.Sin(t);
        double u = x * p.MetriPixel, v = y * p.MetriPixel;
        return (p.E + u * c + v * s, p.N + u * s - v * c);
    }

    private static (double Media, double Quota) Valuta(MappaDistanze dm, IReadOnlyList<(double X, double Y)> pt, double e, double n, double mpp, double cos, double sin)
    {
        double somma = 0; int vicini = 0;
        foreach (var (x, y) in pt)
        {
            double u = x * mpp, v = y * mpp;
            double d = dm.At(e + u * cos + v * sin, n + u * sin - v * cos);
            somma += Math.Min(d, 8); if (d <= 1.5) vicini++;
        }
        return (somma / pt.Count, (double)vicini / pt.Count);
    }

    /// <param name="punti">Tratti dello sviluppo in pixel del riquadro.</param>
    /// <param name="w">Larghezza del riquadro in pixel.</param>
    /// <param name="h">Altezza del riquadro in pixel.</param>
    /// <param name="mppFoglio">Metri per pixel dell'originale (scala del foglio).</param>
    /// <param name="rotFoglio">Rotazione del foglio sulla mappa (gradi, antioraria).</param>
    /// <param name="lati">Lati delle particelle attuali (UTM).</param>
    /// <param name="area">Dove cercare (area del foglio, UTM).</param>
    public static List<PosizioneSviluppo> Cerca(IReadOnlyList<(double X, double Y)> punti, int w, int h, double mppFoglio, double rotFoglio,
        IReadOnlyList<(PointD A, PointD B)> lati, BBox area, CancellationToken ct, IProgress<int>? avanzamento = null, IReadOnlyList<double>? rapporti = null)
    {
        rapporti ??= RapportiTipici;
        if (punti.Count < 30 || lati.Count == 0) return new();
        double margine = Math.Max(w, h) * mppFoglio * 0.6;
        var est = new BBox(area.MinX - margine, area.MinY - margine, area.MaxX + margine, area.MaxY + margine);
        double res = Math.Clamp(Math.Sqrt(est.Width * est.Height / 6e6), 0.5, 2.0);
        var dm = Distanze(lati, est, res);
        var rnd = new Random(3);
        var grossi = punti.OrderBy(_ => rnd.Next()).Take(250).ToList();
        var fini = punti.Count > 2500 ? punti.OrderBy(_ => rnd.Next()).Take(2500).ToList() : punti.ToList();

        var migliori = new List<(double Score, double E, double N, double Mpp, double Rot, double Rap)>();
        int prove = rapporti.Count * 3, fatte = 0;
        foreach (var rap in rapporti)
            foreach (var dr in new[] { -1.0, 0.0, 1.0 })
            {
                ct.ThrowIfCancellationRequested();
                double mpp = mppFoglio * rap, rot = rotFoglio + dr, t = rot * Math.PI / 180, c = Math.Cos(t), s = Math.Sin(t);
                double larg = w * mpp, alt = h * mpp;
                double passo = Math.Max(res * 2, Math.Min(larg, alt) / 60);
                // l'angolo in alto a sinistra varia in modo che il centro del riquadro resti nell'area del foglio
                for (double cy = area.MinY; cy <= area.MaxY; cy += passo)
                    for (double cx = area.MinX; cx <= area.MaxX; cx += passo)
                    {
                        double e = cx - (larg / 2 * c + alt / 2 * s), n = cy - (larg / 2 * s - alt / 2 * c);
                        var (media, _) = Valuta(dm, grossi, e, n, mpp, c, s);
                        if (migliori.Count < 40 || media < migliori[^1].Score)
                        {
                            migliori.Add((media, e, n, mpp, rot, rap));
                            migliori.Sort((a, b) => a.Score.CompareTo(b.Score));
                            if (migliori.Count > 40) migliori.RemoveAt(migliori.Count - 1);
                        }
                    }
                avanzamento?.Report(++fatte * 80 / prove);
            }

        // affinamento dei migliori: posizione, scala (±4%) e rotazione (±1°)
        var risultati = new List<PosizioneSviluppo>();
        int k = 0;
        foreach (var m in migliori)
        {
            ct.ThrowIfCancellationRequested();
            double e = m.E, n = m.N, mpp = m.Mpp, rot = m.Rot;
            double Score(double ee, double nn, double mm, double rr)
            {
                double t = rr * Math.PI / 180;
                return Valuta(dm, fini, ee, nn, mm, Math.Cos(t), Math.Sin(t)).Media;
            }
            double best = Score(e, n, mpp, rot);
            double pe = Math.Max(res * 2, 4), pm = mpp * 0.02, pr = 0.5;
            for (int it = 0; it < 60 && pe > 0.1; it++)
            {
                bool meglio = false;
                foreach (var (de, dn, dmpp, drr) in new[] { (pe, 0.0, 0.0, 0.0), (-pe, 0, 0, 0), (0, pe, 0, 0), (0, -pe, 0, 0), (0, 0, pm, 0), (0, 0, -pm, 0), (0, 0, 0, pr), (0, 0, 0, -pr) })
                {
                    double nm = mpp + dmpp, nr = rot + drr;
                    if (Math.Abs(nm / m.Mpp - 1) > 0.05 || Math.Abs(nr - m.Rot) > 1.5) continue;
                    // cambiando scala o rotazione si tiene fermo il centro del riquadro
                    double cxo = e + (w / 2.0 * mpp) * Math.Cos(rot * Math.PI / 180) + (h / 2.0 * mpp) * Math.Sin(rot * Math.PI / 180);
                    double cyo = n + (w / 2.0 * mpp) * Math.Sin(rot * Math.PI / 180) - (h / 2.0 * mpp) * Math.Cos(rot * Math.PI / 180);
                    double tn = nr * Math.PI / 180;
                    double ne = cxo - (w / 2.0 * nm) * Math.Cos(tn) - (h / 2.0 * nm) * Math.Sin(tn) + de;
                    double nn = cyo - (w / 2.0 * nm) * Math.Sin(tn) + (h / 2.0 * nm) * Math.Cos(tn) + dn;
                    double sc = Score(ne, nn, nm, nr);
                    if (sc < best - 1e-6) { best = sc; e = ne; n = nn; mpp = nm; rot = nr; meglio = true; }
                }
                if (!meglio) { pe /= 2; pm /= 2; pr /= 2; }
            }
            double tt = rot * Math.PI / 180;
            var (media, quota) = Valuta(dm, fini, e, n, mpp, Math.Cos(tt), Math.Sin(tt));
            risultati.Add(new PosizioneSviluppo(e, n, mpp, rot, quota, media, mpp / mppFoglio));
            avanzamento?.Report(80 + ++k * 20 / migliori.Count);
        }
        // tolte le posizioni quasi uguali, dalla migliore
        var finali = new List<PosizioneSviluppo>();
        foreach (var r in risultati.OrderByDescending(r => r.Coincidenza))
            if (!finali.Any(f => Math.Abs(f.E - r.E) < 15 && Math.Abs(f.N - r.N) < 15)) finali.Add(r);
        return finali.Take(5).ToList();
    }
}
