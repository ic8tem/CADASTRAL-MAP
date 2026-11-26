using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

public sealed class FiducialeTrovato
{
    public string Nome { get; set; } = "";
    /// <summary>Coordinate catastali (X verso Nord, Y verso Est), se il CXF è in coordinate catastali.</summary>
    public double? CsX { get; set; }
    public double? CsY { get; set; }
    public double Lat { get; set; }
    public double Lon { get; set; }
}

/// <summary>Risultato del confronto tra un foglio CXF e la mappa online (WFS) dello stesso foglio.</summary>
public sealed class CxfEsito
{
    public string NomeMappa { get; init; } = "";
    public SistemaCxf Sistema { get; init; }
    public int ParticelleCxf { get; init; }
    public int ParticelleOnline { get; init; }
    public int ParticelleComuni { get; init; }
    public List<string> SoloCxf { get; init; } = new();
    public List<string> SoloOnline { get; init; } = new();
    /// <summary>Per i CXF catastali: trasformazione da UTM (zona) alle coordinate catastali.</summary>
    public Helmert2D? Aggancio { get; init; }
    public int Zona { get; init; }
    public int VerticiUsati { get; init; }
    public double ScartoMedio { get; init; }
    public double ScartoMassimo { get; init; }
    /// <summary>Per i CXF già georeferiti: distanza mediana tra le particelle del CXF e quelle online.</summary>
    public double? SpostamentoMediano { get; init; }
    public List<FiducialeTrovato> Fiduciali { get; init; } = new();
    public string? Problema { get; init; }
}

public static class CxfAnalisi
{
    private static PointD CentroAnello(PointD[] r)
    {
        double a = 0, cx = 0, cy = 0;
        double x0 = r[0].X, y0 = r[0].Y;
        for (int i = 0, j = r.Length - 1; i < r.Length; j = i++)
        {
            double xi = r[i].X - x0, yi = r[i].Y - y0, xj = r[j].X - x0, yj = r[j].Y - y0;
            double f = xj * yi - xi * yj;
            a += f; cx += (xj + xi) * f; cy += (yj + yi) * f;
        }
        if (Math.Abs(a) < 1e-9) return new PointD(r.Average(p => p.X), r.Average(p => p.Y));
        return new PointD(cx / (3 * a) + x0, cy / (3 * a) + y0);
    }

    private static double AreaAnello(PointD[] r)
    {
        double a = 0;
        for (int i = 0, j = r.Length - 1; i < r.Length; j = i++) a += (r[j].X + r[i].X) * (r[j].Y - r[i].Y);
        return Math.Abs(a) / 2;
    }

    private static string Chiave(string codice) => codice.Trim().TrimEnd('+').TrimStart('0').ToUpperInvariant();

    /// <summary>Stima robusta: ripete la stima togliendo i punti con scarto oltre 3 volte la mediana.</summary>
    private static Helmert2D? StimaRobusta(List<(double E, double N, double Est, double Nord)> p, double minSoglia)
    {
        var cur = p;
        Helmert2D? h = null;
        for (int it = 0; it < 4; it++)
        {
            h = Helmert2D.Stima(cur);
            if (h == null) return null;
            var res = cur.Select(q => { var (x, y) = h.Applica(q.E, q.N); return Math.Sqrt((x - q.Est) * (x - q.Est) + (y - q.Nord) * (y - q.Nord)); }).ToList();
            var ord = res.OrderBy(x => x).ToList();
            double soglia = Math.Max(minSoglia, 3 * ord[ord.Count / 2]);
            var next = cur.Where((q, i) => res[i] <= soglia).ToList();
            if (next.Count == cur.Count || next.Count < 3) break;
            cur = next;
        }
        return h;
    }

    /// <param name="online">Particelle del foglio scaricate dal WFS (coordinate lon/lat).</param>
    public static CxfEsito Analizza(CxfFoglio cxf, IReadOnlyList<CadFeature> online)
    {
        var sistema = cxf.Sistema;
        var cxfPart = cxf.Particelle.Where(b => b.Anelli.Count > 0 && b.Anelli[0].Length >= 3)
                                    .GroupBy(b => Chiave(b.Codice)).ToDictionary(g => g.Key, g => g.First());
        var onPart = online.Where(f => f.Polygons.Count > 0 && f.Label.Length > 0)
                           .GroupBy(f => Chiave(f.Label)).ToDictionary(g => g.Key, g => g.First());
        var comuni = cxfPart.Keys.Intersect(onPart.Keys).ToList();
        var soloCxf = cxfPart.Keys.Except(onPart.Keys).OrderBy(k => k.Length).ThenBy(k => k).ToList();
        var soloOn = onPart.Keys.Except(cxfPart.Keys).OrderBy(k => k.Length).ThenBy(k => k).ToList();

        double lon0 = online.Count > 0 ? online.SelectMany(f => f.Polygons).Select(p => p.Bounds).Aggregate(BBox.Empty, (a, b) => a.Union(b)).Center.X : 12.5;
        int zona = Crs.UtmZoneFor(lon0);

        // particelle online in UTM (anello esterno del poligono più grande)
        PointD[] OnUtm(CadFeature f)
        {
            var poly = f.Polygons.OrderByDescending(p => p.Area()).First();
            return poly.Exterior.Select(q => { var (e, n) = Crs.ToUtm(zona, q.Y, q.X); return new PointD(e, n); }).ToArray();
        }

        CxfEsito Base(string? problema = null, Helmert2D? h = null, int vert = 0, double sqm = 0, double max = 0, double? sposta = null, List<FiducialeTrovato>? pf = null) => new()
        {
            NomeMappa = cxf.NomeMappa, Sistema = sistema, ParticelleCxf = cxfPart.Count, ParticelleOnline = onPart.Count,
            ParticelleComuni = comuni.Count, SoloCxf = soloCxf, SoloOnline = soloOn, Aggancio = h, Zona = zona,
            VerticiUsati = vert, ScartoMedio = sqm, ScartoMassimo = max, SpostamentoMediano = sposta, Fiduciali = pf ?? new(), Problema = problema,
        };

        if (sistema != SistemaCxf.CatastaleLocale)
        {
            // CXF già georeferito: converto le coordinate e misuro lo spostamento rispetto alla mappa online
            Func<double, double, (double Lat, double Lon)> toLatLon = sistema switch
            {
                SistemaCxf.Geografico => (x, y) => Math.Abs(x) > Math.Abs(y) ? (x, y) : (y, x),
                SistemaCxf.Utm => (x, y) => { var (e, n) = x > 3.9e6 ? (y, x) : (x, y); return Crs.FromUtm(zona, e, n); },
                _ => (x, y) =>
                {
                    var (e, n) = x > 3.9e6 ? (y, x) : (x, y);
                    var r = Crs.FromGaussBoaga(e, n, e < 2.0e6 ? Crs.Fuso.Ovest : Crs.Fuso.Est);
                    return (r.Lat, r.Lon);
                },
            };
            var dist = new List<double>();
            foreach (var k in comuni)
            {
                var c1 = CentroAnello(cxfPart[k].Anelli[0].Select(q => { var (la, lo) = toLatLon(q.X, q.Y); var (e, n) = Crs.ToUtm(zona, la, lo); return new PointD(e, n); }).ToArray());
                var c2 = CentroAnello(OnUtm(onPart[k]));
                dist.Add(Math.Sqrt((c1.X - c2.X) * (c1.X - c2.X) + (c1.Y - c2.Y) * (c1.Y - c2.Y)));
            }
            dist.Sort();
            var pfs = cxf.Fiduciali.Select(f => { var (la, lo) = toLatLon(f.X, f.Y); return new FiducialeTrovato { Nome = cxf.NomeFiduciale(f), Lat = la, Lon = lo }; }).ToList();
            return Base(null, null, 0, 0, 0, dist.Count > 0 ? dist[dist.Count / 2] : null, pfs);
        }

        if (comuni.Count < 3)
            return Base($"Solo {comuni.Count} particelle del CXF trovate anche nella mappa online: servono almeno 3 per l'aggancio automatico.");

        // 1) stima iniziale sui baricentri delle particelle, provando i due ordini degli assi del file
        var centri = new List<(string K, PointD Utm, PointD File, double AreaRatio)>();
        foreach (var k in comuni)
        {
            var ou = OnUtm(onPart[k]);
            var cr = cxfPart[k].Anelli[0];
            double a1 = AreaAnello(ou), a2 = AreaAnello(cr);
            if (a1 < 1 || a2 < 1) continue;
            centri.Add((k, CentroAnello(ou), CentroAnello(cr), a2 / a1));
        }
        centri = centri.Where(c => c.AreaRatio > 0.8 && c.AreaRatio < 1.25).ToList();
        if (centri.Count < 3) return Base("Le particelle in comune hanno forme troppo diverse per un aggancio affidabile.");

        Helmert2D? best = null; bool scambio = false; double bestMed = double.MaxValue;
        foreach (bool sc in new[] { false, true })
        {
            var pairs = centri.Select(c => (c.Utm.X, c.Utm.Y, sc ? c.File.Y : c.File.X, sc ? c.File.X : c.File.Y)).ToList();
            var h = StimaRobusta(pairs, 2.0);
            if (h == null || Math.Abs(h.Scala - 1) > 0.01) continue;
            var res = pairs.Select(q => { var (x, y) = h.Applica(q.Item1, q.Item2); return Math.Sqrt((x - q.Item3) * (x - q.Item3) + (y - q.Item4) * (y - q.Item4)); }).OrderBy(x => x).ToList();
            double med = res[res.Count / 2];
            if (med < bestMed) { bestMed = med; best = h; scambio = sc; }
        }
        if (best == null) return Base("Non trovo una trasformazione coerente tra il CXF e la mappa online (scala lontana da 1).");

        PointD Cs(PointD p) => scambio ? new PointD(p.Y, p.X) : p; // (Est, Nord)

        // 2) affinamento sugli spigoli delle particelle
        Helmert2D h2 = best;
        int nVert = 0;
        foreach (double soglia in new[] { 1.5, 0.5, 0.3 })
        {
            var pairs = new List<(double E, double N, double Est, double Nord)>();
            foreach (var c in centri)
            {
                var cv = cxfPart[c.K].Anelli[0].Select(Cs).ToArray();
                foreach (var v in OnUtm(onPart[c.K]))
                {
                    var (x, y) = h2.Applica(v.X, v.Y);
                    double bd = double.MaxValue; PointD bp = default;
                    foreach (var q in cv)
                    {
                        double d = (q.X - x) * (q.X - x) + (q.Y - y) * (q.Y - y);
                        if (d < bd) { bd = d; bp = q; }
                    }
                    if (Math.Sqrt(bd) <= soglia) pairs.Add((v.X, v.Y, bp.X, bp.Y));
                }
            }
            // tolgo i doppioni (spigoli condivisi tra particelle confinanti)
            pairs = pairs.GroupBy(p => (Math.Round(p.Est, 2), Math.Round(p.Nord, 2))).Select(g => g.First()).ToList();
            if (pairs.Count < 6) break;
            var hn = StimaRobusta(pairs, soglia / 3);
            if (hn == null) break;
            h2 = hn; nVert = hn.NumeroPunti;
        }

        double sqm = h2.Scarti.Count > 0 ? Math.Sqrt(h2.Scarti.Sum(x => x * x) / h2.Scarti.Count) : bestMed;
        double max = h2.Scarti.Count > 0 ? h2.Scarti.Max() : bestMed;

        var fid = cxf.Fiduciali.Select(f =>
        {
            var p = Cs(new PointD(f.X, f.Y));
            var (e, n) = h2.Inversa(p.X, p.Y);
            var (la, lo) = Crs.FromUtm(zona, e, n);
            return new FiducialeTrovato { Nome = cxf.NomeFiduciale(f), CsX = p.Y, CsY = p.X, Lat = la, Lon = lo };
        }).ToList();
        return Base(null, h2, nVert, sqm, max, null, fid);
    }
}
