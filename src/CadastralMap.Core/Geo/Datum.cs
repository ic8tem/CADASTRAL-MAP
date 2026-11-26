namespace CadastralMap.Core.Geo;

/// <summary>Conversioni geodetiche ↔ geocentriche e trasformazione di Helmert a 7 parametri.</summary>
public static class Datum
{
    public static (double X, double Y, double Z) ToGeocentric(Ellipsoid ell, double latDeg, double lonDeg, double h = 0)
    {
        double phi = latDeg * Math.PI / 180, lam = lonDeg * Math.PI / 180;
        double sinPhi = Math.Sin(phi), cosPhi = Math.Cos(phi);
        double nu = ell.A / Math.Sqrt(1 - ell.E2 * sinPhi * sinPhi);
        return ((nu + h) * cosPhi * Math.Cos(lam), (nu + h) * cosPhi * Math.Sin(lam), (nu * (1 - ell.E2) + h) * sinPhi);
    }

    public static (double Lat, double Lon, double H) FromGeocentric(Ellipsoid ell, double x, double y, double z)
    {
        double lon = Math.Atan2(y, x);
        double p = Math.Sqrt(x * x + y * y);
        double phi = Math.Atan2(z, p * (1 - ell.E2));
        double h = 0;
        for (int i = 0; i < 10; i++)
        {
            double sinPhi = Math.Sin(phi);
            double nu = ell.A / Math.Sqrt(1 - ell.E2 * sinPhi * sinPhi);
            h = p / Math.Cos(phi) - nu;
            double phiNew = Math.Atan2(z, p * (1 - ell.E2 * nu / (nu + h)));
            if (Math.Abs(phiNew - phi) < 1e-13) { phi = phiNew; break; }
            phi = phiNew;
        }
        return (phi * 180 / Math.PI, lon * 180 / Math.PI, h);
    }
}

/// <summary>
/// Parametri di Helmert (convenzione "position vector", come +towgs84 di PROJ):
/// traslazioni in metri, rotazioni in secondi d'arco, scala in ppm.
/// Trasformano dal datum locale al datum globale (WGS84/ETRS89).
/// </summary>
public sealed record HelmertParams(double Tx, double Ty, double Tz, double Rx, double Ry, double Rz, double SPpm)
{
    /// <summary>Roma40 → WGS84/ETRS89, Italia continentale (EPSG "Monte Mario to WGS 84 (4)", precisione ~4 m).</summary>
    public static readonly HelmertParams Roma40ToWgs84 = new(-104.1, -49.1, -9.9, 0.971, -2.917, 0.714, -11.68);
    /// <summary>Roma40 → WGS84, Sicilia (EPSG "Monte Mario to WGS 84 (3)").</summary>
    public static readonly HelmertParams Roma40ToWgs84Sicilia = new(-50.2, -50.4, 84.8, -0.69, -2.012, 0.459, -28.08);
    /// <summary>Roma40 → WGS84, Sardegna (EPSG "Monte Mario to WGS 84 (2)").</summary>
    public static readonly HelmertParams Roma40ToWgs84Sardegna = new(-168.6, -34.0, 38.6, -0.374, -0.679, -1.379, -9.48);

    /// <summary>Parametri regionali come li sceglie PROJ per EPSG:3003/3004.</summary>
    public static HelmertParams Roma40For(double lat, double lon)
    {
        if (lon is >= 8.08 and <= 9.89 && lat is >= 38.82 and <= 41.31) return Roma40ToWgs84Sardegna;
        if (lon is >= 12.36 and < 15.62 && lat is >= 36.59 and <= 38.35) return Roma40ToWgs84Sicilia;
        return Roma40ToWgs84;
    }

    private const double Sec = Math.PI / (180.0 * 3600.0);

    public (double X, double Y, double Z) Apply(double x, double y, double z)
    {
        double rx = Rx * Sec, ry = Ry * Sec, rz = Rz * Sec, s = 1 + SPpm * 1e-6;
        return (Tx + s * (x - rz * y + ry * z),
                Ty + s * (rz * x + y - rx * z),
                Tz + s * (-ry * x + rx * y + z));
    }

    public (double X, double Y, double Z) ApplyInverse(double x, double y, double z)
    {
        double rx = Rx * Sec, ry = Ry * Sec, rz = Rz * Sec, s = 1 + SPpm * 1e-6;
        double dx = (x - Tx) / s, dy = (y - Ty) / s, dz = (z - Tz) / s;
        // matrice di rotazione ortogonale (piccoli angoli): l'inversa è la trasposta
        return (dx + rz * dy - ry * dz,
                -rz * dx + dy + rx * dz,
                ry * dx - rx * dy + dz);
    }
}
