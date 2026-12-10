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

/// <summary>Come portare le coordinate di un file CXF sulla mappa (lat/lon ETRS89).</summary>
public sealed class GeorefCxf
{
    public SistemaCxf Sistema { get; set; }
    public int Zona { get; set; } = 33;
    /// <summary>Vero se nel file la X è la Nord (assi scambiati rispetto a Est, Nord).</summary>
    public bool Scambio { get; set; }
    /// <summary>Per i file catastali: trasformazione da UTM (Zona) a catastale (Est, Nord).</summary>
    public double[]? Helmert { get; set; }

    public (double Est, double Nord) Assi(double x, double y) => Scambio ? (y, x) : (x, y);

    public (double Lat, double Lon) ToLatLon(double x, double y)
    {
        var (a, b) = Assi(x, y);
        switch (Sistema)
        {
            case SistemaCxf.Geografico: return Math.Abs(a) > Math.Abs(b) ? (a, b) : (b, a);
            case SistemaCxf.Utm: return Crs.FromUtm(Zona, a, b);
            case SistemaCxf.GaussBoaga:
            {
                var r = Crs.FromGaussBoaga(a, b, a < 2.0e6 ? Crs.Fuso.Ovest : Crs.Fuso.Est);
                return (r.Lat, r.Lon);
            }
            default:
            {
                var h = Helmert!;
                var hh = new Helmert2D { A = h[0], B = h[1], C = h[2], D = h[3] };
                var (e, n) = hh.Inversa(a, b);
                return Crs.FromUtm(Zona, e, n);
            }
        }
    }

    /// <summary>Georeferenziazione diretta di un CXF già in UTM, Gauss-Boaga o geografiche.</summary>
    public static GeorefCxf Diretta(CxfFoglio f, int zona)
    {
        var p = f.Bordi.SelectMany(b => b.Anelli).SelectMany(r => r).FirstOrDefault();
        var s = f.Sistema;
        bool scambio = s switch
        {
            SistemaCxf.Geografico => false,
            _ => p.X > 3.9e6, // la Nord è nella X
        };
        return new GeorefCxf { Sistema = s, Zona = zona, Scambio = scambio };
    }
}

/// <summary>Risultato del confronto tra un foglio CXF e la mappa online (WFS) dello stesso foglio.</summary>
public sealed class CxfEsito
{
    /// <summary>Per i vertici della mappa online che hanno un vertice del CXF vicino (entro 3 m): posizione in gradi e distanza in metri dopo l'aggancio.</summary>
    public List<(double Lat, double Lon, double Scarto)> ScartiVertici { get; } = new();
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
    /// <summary>Come portare il file sulla mappa (null se l'aggancio non è riuscito).</summary>
    public GeorefCxf? Georef { get; init; }
    /// <summary>Vero se l'aggancio viene dal confronto con lo stesso foglio scaricato anche in ETRF2000.</summary>
    public bool DaCoppia { get; init; }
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

        CxfEsito Base(string? problema = null, Helmert2D? h = null, int vert = 0, double sqm = 0, double max = 0, double? sposta = null, List<FiducialeTrovato>? pf = null, GeorefCxf? geo = null, bool coppia = false) => new()
        {
            Georef = geo, DaCoppia = coppia,
            NomeMappa = cxf.NomeMappa, Sistema = sistema, ParticelleCxf = cxfPart.Count, ParticelleOnline = onPart.Count,
            ParticelleComuni = comuni.Count, SoloCxf = soloCxf, SoloOnline = soloOn, Aggancio = h, Zona = zona,
            VerticiUsati = vert, ScartoMedio = sqm, ScartoMassimo = max, SpostamentoMediano = sposta, Fiduciali = pf ?? new(), Problema = problema,
        };

        if (sistema != SistemaCxf.CatastaleLocale)
        {
            // CXF già georeferito: converto le coordinate e misuro lo spostamento rispetto alla mappa online
            var geo = GeorefCxf.Diretta(cxf, zona);
            Func<double, double, (double Lat, double Lon)> toLatLon = geo.ToLatLon;
            var dist = new List<double>();
            foreach (var k in comuni)
            {
                var c1 = CentroAnello(cxfPart[k].Anelli[0].Select(q => { var (la, lo) = toLatLon(q.X, q.Y); var (e, n) = Crs.ToUtm(zona, la, lo); return new PointD(e, n); }).ToArray());
                var c2 = CentroAnello(OnUtm(onPart[k]));
                dist.Add(Math.Sqrt((c1.X - c2.X) * (c1.X - c2.X) + (c1.Y - c2.Y) * (c1.Y - c2.Y)));
            }
            dist.Sort();
            var pfs = cxf.Fiduciali.Select(f => { var (la, lo) = toLatLon(f.X, f.Y); return new FiducialeTrovato { Nome = cxf.NomeFiduciale(f), Lat = la, Lon = lo }; }).ToList();
            return Base(null, null, 0, 0, 0, dist.Count > 0 ? dist[dist.Count / 2] : null, pfs, geo);
        }

        if (onPart.Count == 0)
            return Base("la mappa online dell'Agenzia non ha restituito le particelle di questo foglio (servizio lento o non raggiungibile). " +
                        "Il CXF è a posto: ricaricalo più tardi per ottenere l'aggancio.");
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
        var georef = new GeorefCxf { Sistema = SistemaCxf.CatastaleLocale, Zona = zona, Scambio = scambio, Helmert = new[] { h2.A, h2.B, h2.C, h2.D } };
        var esito = Base(null, h2, nVert, sqm, max, null, fid, georef);
        // scarti vertice per vertice, per lo strato che mostra dove CXF e mappa online coincidono
        var visti = new HashSet<(long, long)>();
        foreach (var c in centri)
        {
            var cv = cxfPart[c.K].Anelli[0].Select(Cs).ToArray();
            foreach (var v in OnUtm(onPart[c.K]))
            {
                if (!visti.Add(((long)Math.Round(v.X * 100), (long)Math.Round(v.Y * 100)))) continue;
                var (x, y) = h2.Applica(v.X, v.Y);
                double bd = double.MaxValue;
                foreach (var q in cv) bd = Math.Min(bd, (q.X - x) * (q.X - x) + (q.Y - y) * (q.Y - y));
                if (bd > 9) continue;
                var (la, lo) = Crs.FromUtm(zona, v.X, v.Y);
                esito.ScartiVertici.Add((la, lo, Math.Sqrt(bd)));
            }
        }
        return esito;
    }

    /// <summary>
    /// Stesso foglio scaricato in coordinate catastali e già georeferito (es. ETRF2000): gli spigoli corrispondono uno a uno,
    /// quindi l'aggancio è calcolato su tutti i vertici, senza dipendere dalla mappa online.
    /// </summary>
    public static CxfEsito AnalizzaCoppia(CxfFoglio locale, CxfFoglio georef, IReadOnlyList<CadFeature> online)
    {
        var baseEsito = Analizza(locale, online);
        int zona = baseEsito.Zona;
        var g = GeorefCxf.Diretta(georef, zona);
        var gb = georef.Bordi.GroupBy(b => b.Codice).ToDictionary(x => x.Key, x => x.First());
        var coppie = new List<(double E, double N, double X, double Y)>();
        foreach (var b in locale.Bordi)
        {
            if (!gb.TryGetValue(b.Codice, out var b2) || b2.Anelli.Count != b.Anelli.Count) continue;
            for (int r = 0; r < b.Anelli.Count; r++)
            {
                if (b.Anelli[r].Length != b2.Anelli[r].Length) continue;
                for (int i = 0; i < b.Anelli[r].Length; i++)
                {
                    var (la, lo) = g.ToLatLon(b2.Anelli[r][i].X, b2.Anelli[r][i].Y);
                    var (e, n) = Crs.ToUtm(zona, la, lo);
                    coppie.Add((e, n, b.Anelli[r][i].X, b.Anelli[r][i].Y));
                }
            }
        }
        coppie = coppie.GroupBy(c => (Math.Round(c.X, 2), Math.Round(c.Y, 2))).Select(x => x.First()).ToList();
        if (coppie.Count < 6) return baseEsito;

        Helmert2D? best = null; bool scambio = false; double bestSqm = double.MaxValue;
        foreach (bool sc in new[] { false, true })
        {
            var pairs = coppie.Select(c => (c.E, c.N, sc ? c.Y : c.X, sc ? c.X : c.Y)).ToList();
            var h = StimaRobusta(pairs, 0.05);
            if (h == null || Math.Abs(h.Scala - 1) > 0.01) continue;
            double sqm = Math.Sqrt(h.Scarti.Sum(x => x * x) / h.Scarti.Count);
            if (sqm < bestSqm) { bestSqm = sqm; best = h; scambio = sc; }
        }
        if (best == null) return baseEsito;
        var geo = new GeorefCxf { Sistema = SistemaCxf.CatastaleLocale, Zona = zona, Scambio = scambio, Helmert = new[] { best.A, best.B, best.C, best.D } };
        var fid = locale.Fiduciali.Select(f =>
        {
            var (est, nord) = geo.Assi(f.X, f.Y);
            var (la, lo) = geo.ToLatLon(f.X, f.Y);
            return new FiducialeTrovato { Nome = locale.NomeFiduciale(f), CsX = nord, CsY = est, Lat = la, Lon = lo };
        }).ToList();
        return new CxfEsito
        {
            NomeMappa = locale.NomeMappa, Sistema = SistemaCxf.CatastaleLocale,
            ParticelleCxf = baseEsito.ParticelleCxf, ParticelleOnline = baseEsito.ParticelleOnline, ParticelleComuni = baseEsito.ParticelleComuni,
            SoloCxf = baseEsito.SoloCxf, SoloOnline = baseEsito.SoloOnline, Aggancio = best, Zona = zona, VerticiUsati = best.NumeroPunti,
            ScartoMedio = bestSqm, ScartoMassimo = best.Scarti.Max(), Fiduciali = fid, Georef = geo, DaCoppia = true,
        };
    }
}

/// <summary>Geometria di un foglio CXF portata in lon/lat (X = lon, Y = lat) per la mappa e per il DXF.</summary>
public sealed class CxfGeo
{
    public string NomeMappa { get; init; } = "";
    public int? Foglio { get; init; }
    public string Comune { get; init; } = "";
    /// <summary>Particelle (codice senza "+") con i loro anelli.</summary>
    public Dictionary<string, List<PointD[]>> Particelle { get; } = new();
    /// <summary>Tutti i bordi (particelle, fabbricati, strade, acque, confine) come linee chiuse.</summary>
    public List<PointD[]> Bordi { get; } = new();
    public List<PointD[]> Linee { get; } = new();
    /// <summary>Fabbricati (bordi con codice "+"), ciascuno con i suoi anelli.</summary>
    public List<List<PointD[]>> Fabbricati { get; } = new();
    /// <summary>Bordo del foglio (codice CONFINE), anelli in lon/lat.</summary>
    public List<PointD[]> Confine { get; } = new();
    /// <summary>Testi: posizione, testo, angolo in gradi (antiorario, da Est).</summary>
    public List<(PointD Pos, string Testo, double AngoloGradi)> Testi { get; } = new();
    public List<(PointD Pos, string Codice)> Simboli { get; } = new();
    public BBox Ingombro { get; set; } = BBox.Empty;

    /// <summary>
    /// Angoli CXF: in radianti, antiorari dall'asse X del file (verificato sui CXF dell'Agenzia: valori tra 0 e 2π).
    /// Con gli assi scambiati (X = Nord) vanno riportati all'angolo antiorario da Est.
    /// </summary>
    public static double AngoloInGradi(double angoloCxf, bool scambio)
    {
        double g = angoloCxf * 180 / Math.PI;
        return scambio ? 90 - g : g;
    }

    public static CxfGeo Converti(CxfFoglio f, GeorefCxf g)
    {
        var geo = new CxfGeo { NomeMappa = f.NomeMappa, Foglio = f.NumeroFoglio, Comune = f.CodiceComune };
        PointD P(double x, double y) { var (la, lo) = g.ToLatLon(x, y); return new PointD(lo, la); }
        var box = BBox.Empty;
        foreach (var b in f.Bordi)
        {
            var anelli = b.Anelli.Select(r => r.Select(q => P(q.X, q.Y)).ToArray()).ToList();
            geo.Bordi.AddRange(anelli);
            foreach (var r in anelli) box = box.Union(BBox.Of(r));
            if (b.Tipo == "FABBRICATO") geo.Fabbricati.Add(anelli);
            if (b.Tipo == "CONFINE") geo.Confine.AddRange(anelli);
            if (b.Tipo is "PARTICELLA" or "FABBRICATO")
            {
                string k = b.Codice.Trim().TrimEnd('+').TrimStart('0').ToUpperInvariant();
                if (b.Tipo == "PARTICELLA" || !geo.Particelle.ContainsKey(k)) geo.Particelle[k] = anelli;
            }
        }
        foreach (var l in f.LineeCxf) geo.Linee.Add(l.Punti.Select(q => P(q.X, q.Y)).ToArray());
        foreach (var t in f.TestiCxf) geo.Testi.Add((P(t.X, t.Y), t.Testo, AngoloInGradi(t.Angolo, g.Scambio)));
        foreach (var s in f.SimboliCxf) geo.Simboli.Add((P(s.X, s.Y), s.Codice));
        geo.Ingombro = box;
        return geo;
    }
}
