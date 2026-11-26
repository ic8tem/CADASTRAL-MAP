using System.Text.Json;

namespace CadastralMap.Core.Geo;

public enum PosizioneTerritorio { Italia, FuoriItalia, Escluso }

/// <summary>
/// Confine nazionale semplificato (da limiti regionali ISTAT, openpolis, CC BY 4.0) e
/// territori esclusi dal catasto italiano (San Marino, Città del Vaticano).
/// </summary>
public sealed class Confini
{
    private readonly List<Polygon> _italia = new();
    private readonly List<BBox> _italiaBox = new();
    private readonly List<(string Nome, List<Polygon> Polys)> _esclusi = new();

    public static Confini Load()
    {
        var c = new Confini();
        using var s = typeof(Confini).Assembly.GetManifestResourceStream("CadastralMap.Core.Resources.italia.json")
                      ?? throw new InvalidOperationException("Risorsa confini mancante");
        using var doc = JsonDocument.Parse(s);
        foreach (var poly in doc.RootElement.GetProperty("ITA").EnumerateArray())
        {
            var p = ReadPoly(poly);
            c._italia.Add(p); c._italiaBox.Add(p.Bounds);
        }
        foreach (var prop in doc.RootElement.GetProperty("EXCL").EnumerateObject())
            c._esclusi.Add((prop.Name, prop.Value.EnumerateArray().Select(ReadPoly).ToList()));
        return c;
    }

    private static Polygon ReadPoly(JsonElement poly)
    {
        var p = new Polygon();
        foreach (var ring in poly.EnumerateArray())
            p.Rings.Add(ring.EnumerateArray().Select(pt => new PointD(pt[0].GetDouble(), pt[1].GetDouble())).ToArray());
        return p;
    }

    /// <summary>
    /// Stabilisce dove si trova il punto. La tolleranza (metri) evita falsi allarmi lungo le coste.
    /// </summary>
    public (PosizioneTerritorio Pos, string? Nome) Classifica(double lon, double lat, double toleranceMeters = 500)
    {
        foreach (var (nome, polys) in _esclusi)
            if (polys.Any(p => p.Contains(lon, lat))) return (PosizioneTerritorio.Escluso, nome);

        for (int i = 0; i < _italia.Count; i++)
            if (_italiaBox[i].Contains(lon, lat) && _italia[i].Contains(lon, lat)) return (PosizioneTerritorio.Italia, null);

        // vicino alla costa o al confine: entro la tolleranza si considera ancora Italia
        double degLat = toleranceMeters / 111_320.0;
        double degLon = toleranceMeters / (111_320.0 * Math.Cos(lat * Math.PI / 180));
        var probe = new BBox(lon - degLon, lat - degLat, lon + degLon, lat + degLat);
        for (int i = 0; i < _italia.Count; i++)
        {
            if (!_italiaBox[i].Intersects(probe)) continue;
            foreach (var ring in _italia[i].Rings)
                for (int k = 0, j = ring.Length - 1; k < ring.Length; j = k++)
                {
                    double d = DistMeters(lon, lat, ring[j], ring[k]);
                    if (d <= toleranceMeters) return (PosizioneTerritorio.Italia, null);
                }
        }
        return (PosizioneTerritorio.FuoriItalia, null);
    }

    private static double DistMeters(double lon, double lat, PointD a, PointD b)
    {
        double kx = 111_320.0 * Math.Cos(lat * Math.PI / 180), ky = 110_574.0;
        double px = (lon - a.X) * kx, py = (lat - a.Y) * ky;
        double bx = (b.X - a.X) * kx, by = (b.Y - a.Y) * ky;
        double l2 = bx * bx + by * by;
        double t = l2 > 0 ? Math.Clamp((px * bx + py * by) / l2, 0, 1) : 0;
        double dx = px - t * bx, dy = py - t * by;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
