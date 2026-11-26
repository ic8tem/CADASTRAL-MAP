namespace CadastralMap.Core.Geo;

/// <summary>
/// Sistemi di coordinate usati dal programma.
/// Le coordinate geografiche "di lavoro" sono sempre ETRS89/RDN2008 (EPSG:6706 ≈ EPSG:4258 ≈ WGS84 al metro).
/// </summary>
public static class Crs
{
    private static readonly Dictionary<int, TransverseMercator> UtmZones = new();
    private static readonly TransverseMercator GbOvest = new(Ellipsoid.International1924, 9, 0.9996, 1_500_000, 0);
    private static readonly TransverseMercator GbEst = new(Ellipsoid.International1924, 15, 0.9996, 2_520_000, 0);

    /// <summary>Grigliato NTv2 opzionale per Roma40 (se caricato, sostituisce i 7 parametri).</summary>
    public static Ntv2Grid? Roma40Grid { get; set; }

    public static TransverseMercator Utm(int zone)
    {
        lock (UtmZones)
        {
            if (!UtmZones.TryGetValue(zone, out var tm))
            {
                tm = new TransverseMercator(Ellipsoid.Grs80, zone * 6 - 183, 0.9996, 500_000, 0);
                UtmZones[zone] = tm;
            }
            return tm;
        }
    }

    /// <summary>Fuso UTM per l'Italia (32, 33 o 34) in base alla longitudine.</summary>
    public static int UtmZoneFor(double lonDeg)
    {
        int z = (int)Math.Floor((lonDeg + 180) / 6) + 1;
        return Math.Clamp(z, 32, 34);
    }

    /// <summary>Codice EPSG ETRS89/UTM (258xx) del fuso, supportato dal WMS catastale.</summary>
    public static int EtrsUtmEpsg(int zone) => 25800 + zone;

    public static (double E, double N) ToUtm(int zone, double lat, double lon) => Utm(zone).Forward(lat, lon);
    public static (double Lat, double Lon) FromUtm(int zone, double e, double n) => Utm(zone).Inverse(e, n);

    /// <summary>Converte coordinate UTM da un fuso a un altro.</summary>
    public static (double E, double N) UtmToUtm(int fromZone, int toZone, double e, double n)
    {
        if (fromZone == toZone) return (e, n);
        var (lat, lon) = FromUtm(fromZone, e, n);
        return ToUtm(toZone, lat, lon);
    }

    // ------------------------------------------------------------------ Gauss-Boaga

    public enum Fuso { Ovest, Est }

    public static Fuso GaussBoagaFusoFor(double lonDeg) => lonDeg < 12.0 ? Fuso.Ovest : Fuso.Est;

    /// <summary>ETRS89 → Roma40 geografiche (con grigliato se disponibile, altrimenti 7 parametri).</summary>
    public static (double Lat, double Lon, bool FromGrid) Etrs89ToRoma40(double lat, double lon)
    {
        var grid = Roma40Grid;
        if (grid != null)
        {
            // il grigliato è definito in Roma40: iterazione per invertirlo
            double rLat = lat, rLon = lon;
            for (int i = 0; i < 4; i++)
            {
                var s = grid.Shift(rLat, rLon);
                if (s == null) { rLat = double.NaN; break; }
                rLat = lat - s.Value.DLat;
                rLon = lon - s.Value.DLon;
            }
            if (!double.IsNaN(rLat)) return (rLat, rLon, true);
        }
        var (x, y, z) = Datum.ToGeocentric(Ellipsoid.Grs80, lat, lon);
        var (xr, yr, zr) = HelmertParams.Roma40For(lat, lon).ApplyInverse(x, y, z);
        var (la, lo, _) = Datum.FromGeocentric(Ellipsoid.International1924, xr, yr, zr);
        return (la, lo, false);
    }

    public static (double Lat, double Lon) Roma40ToEtrs89(double lat, double lon)
    {
        var grid = Roma40Grid;
        if (grid != null)
        {
            var s = grid.Shift(lat, lon);
            if (s != null) return (lat + s.Value.DLat, lon + s.Value.DLon);
        }
        var (x, y, z) = Datum.ToGeocentric(Ellipsoid.International1924, lat, lon);
        var (xw, yw, zw) = HelmertParams.Roma40For(lat, lon).Apply(x, y, z);
        var (la, lo, _) = Datum.FromGeocentric(Ellipsoid.Grs80, xw, yw, zw);
        return (la, lo);
    }

    /// <summary>ETRS89 → Gauss-Boaga (fuso scelto in base alla longitudine, salvo forzatura).</summary>
    public static (double E, double N, Fuso Fuso, bool Precise) ToGaussBoaga(double lat, double lon, Fuso? force = null)
    {
        var (rl, ro, precise) = Etrs89ToRoma40(lat, lon);
        var fuso = force ?? GaussBoagaFusoFor(ro);
        var tm = fuso == Fuso.Ovest ? GbOvest : GbEst;
        var (e, n) = tm.Forward(rl, ro);
        return (e, n, fuso, precise);
    }

    public static (double Lat, double Lon) FromGaussBoaga(double e, double n, Fuso fuso)
    {
        var tm = fuso == Fuso.Ovest ? GbOvest : GbEst;
        var (rl, ro) = tm.Inverse(e, n);
        return Roma40ToEtrs89(rl, ro);
    }

    // ------------------------------------------------------------------ Web Mercator (riquadri delle foto)

    public const double WebMercR = 6378137.0;

    public static (double X, double Y) ToWebMercator(double lat, double lon)
    {
        double x = WebMercR * lon * Math.PI / 180;
        double y = WebMercR * Math.Log(Math.Tan(Math.PI / 4 + lat * Math.PI / 360));
        return (x, y);
    }

    public static (double Lat, double Lon) FromWebMercator(double x, double y)
    {
        double lon = x / WebMercR * 180 / Math.PI;
        double lat = (2 * Math.Atan(Math.Exp(y / WebMercR)) - Math.PI / 2) * 180 / Math.PI;
        return (lat, lon);
    }

    /// <summary>Coordinate lat/lon dell'angolo nord-ovest del riquadro XYZ (x,y) al livello z.</summary>
    public static (double Lat, double Lon) TileCorner(int z, double x, double y)
    {
        double n = Math.Pow(2, z);
        double lon = x / n * 360.0 - 180.0;
        double lat = Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y / n))) * 180.0 / Math.PI;
        return (lat, lon);
    }

    public static (double X, double Y) TileXY(int z, double lat, double lon)
    {
        double n = Math.Pow(2, z);
        double x = (lon + 180.0) / 360.0 * n;
        double latRad = lat * Math.PI / 180;
        double y = (1 - Math.Log(Math.Tan(latRad) + 1 / Math.Cos(latRad)) / Math.PI) / 2 * n;
        return (x, y);
    }
}
