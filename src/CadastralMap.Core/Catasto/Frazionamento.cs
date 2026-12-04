using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Frazionamento di una particella con linee di taglio parallele a una direzione data: in n parti uguali oppure
/// in parti di superficie assegnata (l'ultima prende il resto). Ogni linea si trova per bisezione sull'area,
/// come nel processing "Frazionamenti" di Giulio Fattori (plugin QGIS Cadastral Divisions, CC BY 4.0); codice scritto da capo.
/// Coordinate piane in metri (catastali o UTM); gli anelli dopo il primo sono fori.
/// </summary>
public static class Frazionamento
{
    public sealed record Taglio(double Offset, List<(PointD A, PointD B)> Segmenti)
    {
        public double Lunghezza => Segmenti.Sum(s => Math.Sqrt(Math.Pow(s.B.X - s.A.X, 2) + Math.Pow(s.B.Y - s.A.Y, 2)));
    }

    public sealed record Parte(int Numero, double Area, PointD Baricentro);

    public sealed record Esito(double AreaTotale, List<Taglio> Tagli, List<Parte> Parti);

    /// <summary>Area di un poligono con fori (valore assoluto del primo anello meno quello dei fori).</summary>
    public static double Area(IReadOnlyList<PointD[]> anelli)
    {
        double a = 0;
        for (int i = 0; i < anelli.Count; i++) a += (i == 0 ? 1 : -1) * Math.Abs(AreaConSegno(anelli[i]));
        return a;
    }

    private static double AreaConSegno(IReadOnlyList<PointD> r)
    {
        double s = 0;
        for (int i = 0, j = r.Count - 1; i < r.Count; j = i++) s += r[j].X * r[i].Y - r[i].X * r[j].Y;
        return s / 2;
    }

    /// <summary>Taglia un anello con il semipiano s(p) = n·p ≤ t (anche per anelli concavi l'area del risultato è giusta).</summary>
    private static List<PointD> Ritaglia(IReadOnlyList<PointD> r, PointD n, double t, bool sotto)
    {
        var res = new List<PointD>();
        if (r.Count == 0) return res;
        double S(PointD p) => sotto ? t - (n.X * p.X + n.Y * p.Y) : (n.X * p.X + n.Y * p.Y) - t;
        var prev = r[^1]; double sp = S(prev);
        foreach (var cur in r)
        {
            double sc = S(cur);
            if (sc >= 0)
            {
                if (sp < 0) res.Add(Interseca(prev, cur, sp, sc));
                res.Add(cur);
            }
            else if (sp >= 0) res.Add(Interseca(prev, cur, sp, sc));
            prev = cur; sp = sc;
        }
        return res;
    }

    private static PointD Interseca(PointD a, PointD b, double sa, double sb)
    {
        double k = sa / (sa - sb);
        return new PointD(a.X + (b.X - a.X) * k, a.Y + (b.Y - a.Y) * k);
    }

    /// <summary>Area della parte del poligono compresa tra le rette n·p = t0 e n·p = t1 (t0 ≤ t1), con il baricentro.</summary>
    private static (double Area, PointD Baricentro) Striscia(IReadOnlyList<PointD[]> anelli, PointD n, double t0, double t1)
    {
        double a = 0, cx = 0, cy = 0;
        for (int i = 0; i < anelli.Count; i++)
        {
            var r = Ritaglia(Ritaglia(anelli[i], n, t0, false), n, t1, true);
            if (r.Count < 3) continue;
            double s = AreaConSegno(r), segno = (i == 0 ? 1 : -1) * Math.Sign(s);
            double x = 0, y = 0;
            for (int k = 0, j = r.Count - 1; k < r.Count; j = k++)
            {
                double f = r[j].X * r[k].Y - r[k].X * r[j].Y;
                x += (r[j].X + r[k].X) * f; y += (r[j].Y + r[k].Y) * f;
            }
            double ar = Math.Abs(s);
            if (ar > 0) { cx += segno * ar * (x / (6 * s)); cy += segno * ar * (y / (6 * s)); }
            a += segno * ar;
        }
        return (a, a > 0 ? new PointD(cx / a, cy / a) : new PointD(0, 0));
    }

    /// <summary>Tratti della retta n·p = t interni al poligono (intersezioni con i lati, ordinate lungo la retta e prese a coppie).</summary>
    private static List<(PointD A, PointD B)> Segmenti(IReadOnlyList<PointD[]> anelli, PointD n, double t)
    {
        var u = new PointD(n.Y, -n.X);
        var pts = new List<PointD>();
        foreach (var r in anelli)
            for (int i = 0, j = r.Length - 1; i < r.Length; j = i++)
            {
                double sa = n.X * r[j].X + n.Y * r[j].Y - t, sb = n.X * r[i].X + n.Y * r[i].Y - t;
                if ((sa < 0) != (sb < 0)) pts.Add(Interseca(r[j], r[i], sa, sb));
            }
        pts.Sort((p, q) => (u.X * p.X + u.Y * p.Y).CompareTo(u.X * q.X + u.Y * q.Y));
        var res = new List<(PointD, PointD)>();
        for (int i = 0; i + 1 < pts.Count; i += 2) res.Add((pts[i], pts[i + 1]));
        return res;
    }

    /// <summary>
    /// Calcola i tagli paralleli alla retta p0→p1. <paramref name="aree"/>: superfici delle parti a partire dal lato della retta
    /// tracciata (le prime k; l'ultima parte prende il resto). Per n parti uguali usare <see cref="PartiUguali"/>.
    /// </summary>
    public static Esito Calcola(IReadOnlyList<PointD[]> anelli, PointD p0, PointD p1, IReadOnlyList<double> aree)
    {
        if (anelli.Count == 0 || anelli[0].Length < 3) throw new ArgumentException("Poligono vuoto.");
        double lx = p1.X - p0.X, ly = p1.Y - p0.Y, l = Math.Sqrt(lx * lx + ly * ly);
        if (l < 1e-9) throw new ArgumentException("La direzione del taglio ha lunghezza nulla.");
        var n = new PointD(-ly / l, lx / l);
        double smin = anelli[0].Min(p => n.X * p.X + n.Y * p.Y), smax = anelli[0].Max(p => n.X * p.X + n.Y * p.Y);
        // si parte dal lato della retta tracciata
        double s0 = n.X * p0.X + n.Y * p0.Y;
        if (s0 > (smin + smax) / 2) { n = new PointD(-n.X, -n.Y); (smin, smax) = (-smax, -smin); }
        double totale = Area(anelli);
        if (aree.Any(a => a <= 0)) throw new ArgumentException("Le superfici devono essere positive.");
        if (aree.Sum() >= totale) throw new ArgumentException($"La somma delle superfici ({aree.Sum():0.00} m²) non è minore della superficie della particella ({totale:0.00} m²).");
        double margine = (smax - smin) * 1e-9 + 1e-9;
        var tagli = new List<Taglio>();
        double cumulata = 0, tPrec = smin - margine;
        foreach (var a in aree)
        {
            cumulata += a;
            double lo = tPrec, hi = smax + margine;
            for (int it = 0; it < 200 && hi - lo > 1e-7; it++)
            {
                double mid = (lo + hi) / 2;
                if (Striscia(anelli, n, smin - margine, mid).Area < cumulata) lo = mid; else hi = mid;
            }
            double t = (lo + hi) / 2;
            tagli.Add(new Taglio(t, Segmenti(anelli, n, t)));
            tPrec = t;
        }
        var parti = new List<Parte>();
        double inizio = smin - margine;
        var limiti = tagli.Select(x => x.Offset).Append(smax + margine).ToList();
        for (int i = 0; i < limiti.Count; i++)
        {
            var (ar, b) = Striscia(anelli, n, inizio, limiti[i]);
            parti.Add(new Parte(i + 1, ar, b));
            inizio = limiti[i];
        }
        return new Esito(totale, tagli, parti);
    }

    /// <summary>
    /// Una dividente che passa per il punto fisso <paramref name="punto"/> (es. uno spigolo) e ruota fino a staccare
    /// <paramref name="area"/> (la parte 1), da una parte o dall'altra della linea dal punto verso <paramref name="verso"/>.
    /// Tra le soluzioni possibili sceglie quella con la direzione più vicina a quella indicata.
    /// </summary>
    public static Esito PerPunto(IReadOnlyList<PointD[]> anelli, PointD punto, PointD verso, double area)
    {
        double totale = Area(anelli);
        if (area <= 0 || area >= totale) throw new ArgumentException($"La superficie deve stare tra 0 e {totale:0.00} m².");
        double guida = Math.Atan2(verso.Y - punto.Y, verso.X - punto.X);
        // parte a destra della retta di direzione θ per il punto: n = normale sinistra, parte con n·p ≤ n·P
        PointD N(double th) => new(-Math.Sin(th), Math.Cos(th));
        double margine = 1e6;
        double A(double th)
        {
            var n = N(th); double t = n.X * punto.X + n.Y * punto.Y;
            return Striscia(anelli, n, t - margine, t).Area;
        }
        var soluzioni = new List<double>();
        const int passi = 720;
        var valori = Enumerable.Range(0, passi + 1).Select(i => A(2 * Math.PI * i / passi)).ToArray();
        foreach (var obiettivo in new[] { area, totale - area })
            for (int i = 1; i <= passi; i++)
            {
                double prec = valori[i - 1] - obiettivo, v = valori[i] - obiettivo;
                if (Math.Sign(v) == Math.Sign(prec) || prec == 0) continue;
                double lo = 2 * Math.PI * (i - 1) / passi, hi = 2 * Math.PI * i / passi, flo = prec;
                for (int it = 0; it < 80; it++)
                {
                    double mid = (lo + hi) / 2, fm = A(mid) - obiettivo;
                    if (Math.Sign(fm) == Math.Sign(flo)) { lo = mid; flo = fm; } else hi = mid;
                }
                soluzioni.Add((lo + hi) / 2);
            }
        if (soluzioni.Count == 0) throw new ArgumentException("Nessuna dividente per quel punto stacca la superficie richiesta.");
        double Diff(double th) { double d = Math.Abs(th - guida) % (2 * Math.PI); return d > Math.PI ? 2 * Math.PI - d : d; }
        double best = soluzioni.OrderBy(Diff).First();
        var nb = N(best); double tb = nb.X * punto.X + nb.Y * punto.Y;
        var taglio = new Taglio(tb, Segmenti(anelli, nb, tb));
        var p1 = Striscia(anelli, nb, tb - margine, tb); var p2 = Striscia(anelli, nb, tb, tb + margine);
        if (Math.Abs(p2.Area - area) < Math.Abs(p1.Area - area)) (p1, p2) = (p2, p1);
        return new Esito(totale, new() { taglio }, new() { new Parte(1, p1.Area, p1.Baricentro), new Parte(2, p2.Area, p2.Baricentro) });
    }

    /// <summary>
    /// Fascia di larghezza <paramref name="larghezza"/> lungo il lato <paramref name="a"/>→<paramref name="b"/> (es. allargamento
    /// stradale): una dividente parallela al lato, verso l'interno della particella. La parte 1 è la fascia.
    /// </summary>
    public static Esito Fascia(IReadOnlyList<PointD[]> anelli, PointD a, PointD b, double larghezza)
    {
        double lx = b.X - a.X, ly = b.Y - a.Y, l = Math.Sqrt(lx * lx + ly * ly);
        if (l < 1e-9) throw new ArgumentException("Lato di lunghezza nulla.");
        if (larghezza <= 0) throw new ArgumentException("La larghezza deve essere positiva.");
        var n = new PointD(-ly / l, lx / l);
        double s0 = n.X * a.X + n.Y * a.Y;
        // verso l'interno: dalla parte del baricentro
        var g = Striscia(anelli, n, -1e12, 1e12).Baricentro;
        if (n.X * g.X + n.Y * g.Y < s0) { n = new PointD(-n.X, -n.Y); s0 = -s0; }
        double t = s0 + larghezza, totale = Area(anelli);
        var f = Striscia(anelli, n, s0 - 1e6, t); var r = Striscia(anelli, n, t, s0 + 1e6);
        if (f.Area <= 0 || r.Area <= 1e-6) throw new ArgumentException("La fascia copre tutta la particella o non la tocca.");
        return new Esito(totale, new() { new Taglio(t, Segmenti(anelli, n, t)) }, new() { new Parte(1, f.Area, f.Baricentro), new Parte(2, r.Area, r.Baricentro) });
    }

    /// <summary>Lato del poligono più vicino a un punto (estremi in ordine).</summary>
    public static (PointD A, PointD B) LatoVicino(IReadOnlyList<PointD[]> anelli, PointD p)
    {
        double best = double.MaxValue; (PointD, PointD) res = default;
        foreach (var r in anelli)
            for (int i = 0, j = r.Length - 1; i < r.Length; j = i++)
            {
                var a = r[j]; var b = r[i];
                double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
                double u = l2 > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1) : 0;
                double d = Math.Pow(a.X + u * dx - p.X, 2) + Math.Pow(a.Y + u * dy - p.Y, 2);
                if (d < best) { best = d; res = (a, b); }
            }
        return res;
    }

    /// <summary>Superfici per dividere in <paramref name="n"/> parti uguali (le prime n-1).</summary>
    public static List<double> PartiUguali(IReadOnlyList<PointD[]> anelli, int n)
    {
        if (n < 2) throw new ArgumentException("Servono almeno 2 parti.");
        double a = Area(anelli) / n;
        return Enumerable.Repeat(a, n - 1).ToList();
    }
}
