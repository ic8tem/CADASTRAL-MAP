namespace CadastralMap.Core.Geo;

/// <summary>Ellissoide di riferimento (semiasse maggiore e schiacciamento).</summary>
public sealed class Ellipsoid
{
    public double A { get; }
    public double F { get; }
    public double B => A * (1 - F);
    public double E2 => F * (2 - F);

    public Ellipsoid(double a, double f) { A = a; F = f; }

    /// <summary>GRS80 (ETRS89 / RDN2008).</summary>
    public static readonly Ellipsoid Grs80 = new(6378137.0, 1 / 298.257222101);
    /// <summary>WGS84.</summary>
    public static readonly Ellipsoid Wgs84 = new(6378137.0, 1 / 298.257223563);
    /// <summary>Internazionale 1924 (Hayford), usato da Roma40.</summary>
    public static readonly Ellipsoid International1924 = new(6378388.0, 1 / 297.0);
}
