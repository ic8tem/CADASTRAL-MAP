using System.Globalization;
using System.Text.RegularExpressions;

namespace CadastralMap.Core.Geo;

/// <summary>
/// Origine catastale Cassini-Soldner di un comune, letta da una stringa PROJ (+proj=cass …) o WKT (PROJECTION["Cassini_Soldner"]).
/// Le origini non sono pubblicate dall'Agenzia in un elenco libero: l'utente le inserisce o importa una tabella.
/// </summary>
public sealed class OrigineCassini
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public double Lat0 { get; init; }
    public double Lon0 { get; init; }
    public double FalsoEst { get; init; }
    public double FalsoNord { get; init; }
    public Ellipsoid Ellissoide { get; init; } = Bessel1841;
    /// <summary>Parametri verso WGS84/ETRS89 (+towgs84); null se la stringa non li ha.</summary>
    public HelmertParams? VersoWgs84 { get; init; }
    public string Testo { get; init; } = "";

    public static readonly Ellipsoid Bessel1841 = new(6377397.155, 1 / 299.1528128);

    // ------------------------------------------------------------------ lettura

    public static OrigineCassini Leggi(string testo)
    {
        testo = testo.Trim().Trim('"');
        return testo.StartsWith("PROJCS", StringComparison.OrdinalIgnoreCase) || testo.StartsWith("PROJCRS", StringComparison.OrdinalIgnoreCase)
            ? DaWkt(testo) : DaProj(testo);
    }

    private static double Num(string s) => double.Parse(s.Trim(), NumberStyles.Float, Inv);

    private static OrigineCassini DaProj(string t)
    {
        var p = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(t, @"\+(\w+)(?:=([^\s+]+))?")) p[m.Groups[1].Value] = m.Groups[2].Value;
        if (!p.TryGetValue("proj", out var proj) || !proj.StartsWith("cass", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("La stringa PROJ non è una proiezione Cassini-Soldner (+proj=cass).");
        Ellipsoid ell = Bessel1841;
        if (p.TryGetValue("ellps", out var el)) ell = EllissoideDaNome(el);
        if (p.TryGetValue("a", out var a))
        {
            double av = Num(a);
            if (p.TryGetValue("rf", out var rf)) ell = new Ellipsoid(av, 1 / Num(rf));
            else if (p.TryGetValue("b", out var b)) ell = new Ellipsoid(av, (av - Num(b)) / av);
        }
        HelmertParams? tw = null;
        if (p.TryGetValue("towgs84", out var tws)) tw = Towgs84(tws.Split(',').Select(Num).ToArray());
        return new OrigineCassini
        {
            Lat0 = p.TryGetValue("lat_0", out var la) ? Num(la) : 0,
            Lon0 = p.TryGetValue("lon_0", out var lo) ? Num(lo) : 0,
            FalsoEst = p.TryGetValue("x_0", out var x0) ? Num(x0) : 0,
            FalsoNord = p.TryGetValue("y_0", out var y0) ? Num(y0) : 0,
            Ellissoide = ell, VersoWgs84 = tw, Testo = t,
        };
    }

    private static OrigineCassini DaWkt(string t)
    {
        if (!Regex.IsMatch(t, @"Cassini", RegexOptions.IgnoreCase)) throw new FormatException("Il WKT non è una proiezione Cassini-Soldner.");
        double Par(string nome, double def)
        {
            var m = Regex.Match(t, $@"PARAMETER\[""{nome}""\s*,\s*([-+0-9.eE]+)", RegexOptions.IgnoreCase);
            return m.Success ? Num(m.Groups[1].Value) : def;
        }
        Ellipsoid ell = Bessel1841;
        var sp = Regex.Match(t, @"SPHEROID\[""[^""]*""\s*,\s*([-+0-9.eE]+)\s*,\s*([-+0-9.eE]+)", RegexOptions.IgnoreCase);
        if (sp.Success) ell = new Ellipsoid(Num(sp.Groups[1].Value), 1 / Num(sp.Groups[2].Value));
        HelmertParams? tw = null;
        var tm = Regex.Match(t, @"TOWGS84\[([^\]]+)\]", RegexOptions.IgnoreCase);
        if (tm.Success) tw = Towgs84(tm.Groups[1].Value.Split(',').Select(Num).ToArray());
        return new OrigineCassini
        {
            Lat0 = Par("latitude_of_origin", 0), Lon0 = Par("central_meridian", 0),
            FalsoEst = Par("false_easting", 0), FalsoNord = Par("false_northing", 0),
            Ellissoide = ell, VersoWgs84 = tw, Testo = t,
        };
    }

    private static HelmertParams Towgs84(double[] v) => v.Length >= 7
        ? new HelmertParams(v[0], v[1], v[2], v[3], v[4], v[5], v[6])
        : new HelmertParams(v.ElementAtOrDefault(0), v.ElementAtOrDefault(1), v.ElementAtOrDefault(2), 0, 0, 0, 0);

    private static Ellipsoid EllissoideDaNome(string nome) => nome.ToLowerInvariant() switch
    {
        "bessel" => Bessel1841,
        "intl" => Ellipsoid.International1924,
        "grs80" => Ellipsoid.Grs80,
        "wgs84" => Ellipsoid.Wgs84,
        _ => throw new FormatException("Ellissoide non riconosciuto: " + nome),
    };

    // ------------------------------------------------------------------ proiezione (Snyder, Map Projections 1987, cap. 13)

    private double M(double phi)
    {
        double e2 = Ellissoide.E2, e4 = e2 * e2, e6 = e4 * e2;
        return Ellissoide.A * ((1 - e2 / 4 - 3 * e4 / 64 - 5 * e6 / 256) * phi
                               - (3 * e2 / 8 + 3 * e4 / 32 + 45 * e6 / 1024) * Math.Sin(2 * phi)
                               + (15 * e4 / 256 + 45 * e6 / 1024) * Math.Sin(4 * phi)
                               - (35 * e6 / 3072) * Math.Sin(6 * phi));
    }

    /// <summary>Da coordinate geografiche sull'ellissoide locale a (Est, Nord) catastali.</summary>
    public (double Est, double Nord) Diretta(double latLocale, double lonLocale)
    {
        double phi = latLocale * Math.PI / 180, dl = (lonLocale - Lon0) * Math.PI / 180, phi0 = Lat0 * Math.PI / 180;
        double e2 = Ellissoide.E2, s = Math.Sin(phi), c = Math.Cos(phi);
        double n = Ellissoide.A / Math.Sqrt(1 - e2 * s * s);
        double t = Math.Tan(phi) * Math.Tan(phi), a = dl * c, cc = e2 / (1 - e2) * c * c;
        double x = n * (a - t * a * a * a / 6 - (8 - t + 8 * cc) * t * Math.Pow(a, 5) / 120);
        double y = M(phi) - M(phi0) + n * Math.Tan(phi) * (a * a / 2 + (5 - t + 6 * cc) * Math.Pow(a, 4) / 24);
        return (x + FalsoEst, y + FalsoNord);
    }

    /// <summary>Da (Est, Nord) catastali a coordinate geografiche sull'ellissoide locale.</summary>
    public (double Lat, double Lon) Inversa(double est, double nord)
    {
        double e2 = Ellissoide.E2, a = Ellissoide.A;
        double x = est - FalsoEst, y = nord - FalsoNord;
        double m1 = M(Lat0 * Math.PI / 180) + y;
        double mu = m1 / (a * (1 - e2 / 4 - 3 * e2 * e2 / 64 - 5 * e2 * e2 * e2 / 256));
        double r = Math.Sqrt(1 - e2), e1 = (1 - r) / (1 + r);
        double phi1 = mu + (3 * e1 / 2 - 27 * Math.Pow(e1, 3) / 32) * Math.Sin(2 * mu)
                         + (21 * e1 * e1 / 16 - 55 * Math.Pow(e1, 4) / 32) * Math.Sin(4 * mu)
                         + (151 * Math.Pow(e1, 3) / 96) * Math.Sin(6 * mu)
                         + (1097 * Math.Pow(e1, 4) / 512) * Math.Sin(8 * mu);
        double s1 = Math.Sin(phi1), c1 = Math.Cos(phi1), t1 = Math.Tan(phi1) * Math.Tan(phi1);
        double n1 = a / Math.Sqrt(1 - e2 * s1 * s1);
        double r1 = a * (1 - e2) / Math.Pow(1 - e2 * s1 * s1, 1.5);
        double d = x / n1;
        double phi = phi1 - n1 * Math.Tan(phi1) / r1 * (d * d / 2 - (1 + 3 * t1) * d * d * d * d / 24);
        double lam = (d - t1 * d * d * d / 3 + (1 + 3 * t1) * t1 * Math.Pow(d, 5) / 15) / c1;
        return (phi * 180 / Math.PI, Lon0 + lam * 180 / Math.PI);
    }

    /// <summary>Datum: parametri dichiarati o, in mancanza, quelli di Roma40 se l'ellissoide è l'Internazionale; altrimenti nessuno spostamento.</summary>
    public HelmertParams ParametriDatum(double lat, double lon) =>
        VersoWgs84 ?? (Ellissoide == Ellipsoid.International1924 ? HelmertParams.Roma40For(lat, lon) : new HelmertParams(0, 0, 0, 0, 0, 0, 0));

    /// <summary>Da ETRF2000 (gradi) a (Est, Nord) catastali.</summary>
    public (double Est, double Nord) DaEtrf(double lat, double lon)
    {
        // il punto si prende sulla superficie dell'ellissoide locale (quota locale zero), come le coordinate catastali:
        // una prima passata stima la differenza di quota tra i due ellissoidi
        var par = ParametriDatum(lat, lon);
        double h = 0, la = lat, lo = lon;
        for (int i = 0; i < 2; i++)
        {
            var (x, y, z) = Datum.ToGeocentric(Ellipsoid.Grs80, lat, lon, h);
            var (lx, ly, lz) = par.ApplyInverse(x, y, z);
            double hl;
            (la, lo, hl) = Datum.FromGeocentric(Ellissoide, lx, ly, lz);
            h -= hl;
        }
        return Diretta(la, lo);
    }

    /// <summary>Da (Est, Nord) catastali a ETRF2000 (gradi).</summary>
    public (double Lat, double Lon) VersoEtrf(double est, double nord)
    {
        var (la, lo) = Inversa(est, nord);
        var (x, y, z) = Datum.ToGeocentric(Ellissoide, la, lo);
        var (gx, gy, gz) = ParametriDatum(la, lo).Apply(x, y, z);
        var (lat, lon, _) = Datum.FromGeocentric(Ellipsoid.Grs80, gx, gy, gz);
        return (lat, lon);
    }

    /// <summary>
    /// Aggancio di un comune calcolato dall'origine: trasformazione a 4 parametri stimata su una griglia di 7×7 punti
    /// che copre l'area (lon/lat); il campo Fonte riporta lo scarto massimo della griglia.
    /// </summary>
    public AggancioCassini Aggancio(string nome, string? codiceComune, BBox area, int zona)
    {
        var pts = new List<(double E, double N, double Est, double Nord)>();
        for (int i = 0; i <= 6; i++)
            for (int j = 0; j <= 6; j++)
            {
                double lon = area.MinX + (area.MaxX - area.MinX) * i / 6, lat = area.MinY + (area.MaxY - area.MinY) * j / 6;
                var (e, n) = Crs.ToUtm(zona, lat, lon);
                var (est, nord) = DaEtrf(lat, lon);
                pts.Add((e, n, est, nord));
            }
        var h = Helmert2D.Stima(pts) ?? throw new InvalidOperationException("Area non valida.");
        double ec = pts.Average(p => p.E), nc = pts.Average(p => p.N);
        double mx = h.Scarti.Count > 0 ? h.Scarti.Max() : 0;
        return new AggancioCassini
        {
            Nome = nome, CodiceComune = codiceComune,
            Fissi = new[] { h.A, h.B, h.C, h.D, zona, h.ScartoQuadraticoMedio, pts.Count, ec, nc },
            Fonte = $"origine Cassini-Soldner (lat {Lat0.ToString("0.######", Inv)}°, lon {Lon0.ToString("0.######", Inv)}°)" +
                    (VersoWgs84 == null ? ", datum senza parametri: precisione di qualche metro" : "") +
                    $", scarto massimo della trasformazione piana {mx.ToString("0.000", Inv)} m",
        };
    }
}

/// <summary>Tabella delle origini comunali importata (CSV con codice catastale e stringa PROJ o WKT).</summary>
public static class TabellaOrigini
{
    /// <summary>
    /// Legge un CSV con intestazione: una colonna col codice del comune (CodCata, codice, comune…) e una con la
    /// stringa PROJ o WKT (srtext, proj4, proj, wkt…). Le righe non valide sono saltate.
    /// </summary>
    public static Dictionary<string, string> Leggi(string testo)
    {
        var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var r = new StringReader(testo);
        var head = r.ReadLine();
        if (head == null) return res;
        char sep = head.Count(ch => ch == ';') > head.Count(ch => ch == ',') ? ';' : ',';
        var cols = Campi(head, sep).Select(c => c.Trim().ToLowerInvariant()).ToList();
        int ic = cols.FindIndex(c => c is "codcata" or "codice" or "cod_catastale" or "codice_catastale" or "comune" or "belfiore");
        int ip = cols.FindIndex(c => c is "srtext" or "proj4" or "proj4text" or "proj" or "wkt" or "crs");
        if (ic < 0 || ip < 0) throw new FormatException("Servono una colonna col codice catastale (es. CodCata) e una con la stringa PROJ o WKT (es. srtext).");
        string? riga;
        while ((riga = r.ReadLine()) != null)
        {
            var c = Campi(riga, sep);
            if (c.Count <= Math.Max(ic, ip)) continue;
            string cod = c[ic].Trim().ToUpperInvariant();
            if (Regex.IsMatch(cod, @"^[A-Z]\d{3}$")) res[cod] = c[ip].Trim();
        }
        return res;
    }

    private static List<string> Campi(string riga, char sep)
    {
        var l = new List<string>(); var sb = new System.Text.StringBuilder(); bool q = false;
        for (int i = 0; i < riga.Length; i++)
        {
            char ch = riga[i];
            if (ch == '"') { if (q && i + 1 < riga.Length && riga[i + 1] == '"') { sb.Append('"'); i++; } else q = !q; }
            else if (ch == sep && !q) { l.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(ch);
        }
        l.Add(sb.ToString());
        return l;
    }
}
