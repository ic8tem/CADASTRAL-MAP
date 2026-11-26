namespace CadastralMap.Core.Geo;

public readonly record struct PointD(double X, double Y);

/// <summary>Rettangolo di ingombro (X = Est o longitudine, Y = Nord o latitudine).</summary>
public readonly record struct BBox(double MinX, double MinY, double MaxX, double MaxY)
{
    public double Width => MaxX - MinX;
    public double Height => MaxY - MinY;
    public PointD Center => new((MinX + MaxX) / 2, (MinY + MaxY) / 2);
    public bool IsEmpty => !(MaxX >= MinX && MaxY >= MinY);

    public static readonly BBox Empty = new(double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);

    public bool Intersects(BBox o) => MinX <= o.MaxX && MaxX >= o.MinX && MinY <= o.MaxY && MaxY >= o.MinY;
    public bool Contains(double x, double y) => x >= MinX && x <= MaxX && y >= MinY && y <= MaxY;
    public BBox Union(BBox o) => IsEmpty ? o : o.IsEmpty ? this : new(Math.Min(MinX, o.MinX), Math.Min(MinY, o.MinY), Math.Max(MaxX, o.MaxX), Math.Max(MaxY, o.MaxY));
    public BBox Expand(double d) => new(MinX - d, MinY - d, MaxX + d, MaxY + d);
    public BBox ExpandRel(double f) => Expand(Math.Max(Width, Height) * f);

    public static BBox Of(IEnumerable<PointD> pts)
    {
        double a = double.PositiveInfinity, b = double.PositiveInfinity, c = double.NegativeInfinity, d = double.NegativeInfinity;
        foreach (var p in pts)
        {
            if (p.X < a) a = p.X; if (p.Y < b) b = p.Y;
            if (p.X > c) c = p.X; if (p.Y > d) d = p.Y;
        }
        return new BBox(a, b, c, d);
    }
}

/// <summary>Poligono con anello esterno e fori.</summary>
public sealed class Polygon
{
    public List<PointD[]> Rings { get; } = new();
    public PointD[] Exterior => Rings[0];

    public Polygon() { }
    public Polygon(IEnumerable<PointD[]> rings) { Rings.AddRange(rings); }

    public BBox Bounds => BBox.Of(Rings.Count > 0 ? Rings[0] : Array.Empty<PointD>());

    public Polygon Transform(Func<PointD, PointD> f) => new(Rings.Select(r => r.Select(f).ToArray()));

    public static bool RingContains(PointD[] ring, double x, double y)
    {
        bool inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
        {
            double xi = ring[i].X, yi = ring[i].Y, xj = ring[j].X, yj = ring[j].Y;
            if (((yi > y) != (yj > y)) && (x < (xj - xi) * (y - yi) / (yj - yi) + xi)) inside = !inside;
        }
        return inside;
    }

    public bool Contains(double x, double y)
    {
        if (Rings.Count == 0 || !RingContains(Rings[0], x, y)) return false;
        for (int k = 1; k < Rings.Count; k++) if (RingContains(Rings[k], x, y)) return false;
        return true;
    }

    /// <summary>Area con segno di un anello (formula di Gauss).</summary>
    public static double RingArea(PointD[] r)
    {
        double a = 0;
        for (int i = 0, j = r.Length - 1; i < r.Length; j = i++) a += (r[j].X + r[i].X) * (r[j].Y - r[i].Y);
        return a / 2;
    }

    /// <summary>Area planare (unità del sistema: m² se proiettato).</summary>
    public double Area()
    {
        if (Rings.Count == 0) return 0;
        double a = Math.Abs(RingArea(Rings[0]));
        for (int k = 1; k < Rings.Count; k++) a -= Math.Abs(RingArea(Rings[k]));
        return a;
    }

    /// <summary>Baricentro geometrico dell'area (può cadere fuori dai poligoni concavi).</summary>
    public PointD Centroid()
    {
        double cx = 0, cy = 0, aTot = 0;
        for (int k = 0; k < Rings.Count; k++)
        {
            var r = Rings[k];
            double a = 0, x = 0, y = 0;
            for (int i = 0, j = r.Length - 1; i < r.Length; j = i++)
            {
                double f = r[j].X * r[i].Y - r[i].X * r[j].Y;
                a += f; x += (r[j].X + r[i].X) * f; y += (r[j].Y + r[i].Y) * f;
            }
            a /= 2;
            if (Math.Abs(a) < 1e-12) continue;
            double sign = k == 0 ? 1 : -1;
            double aa = Math.Abs(a) * sign;
            cx += x / (6 * a) * aa; cy += y / (6 * a) * aa; aTot += aa;
        }
        if (Math.Abs(aTot) < 1e-12) { var b = Bounds; return b.Center; }
        return new PointD(cx / aTot, cy / aTot);
    }

    /// <summary>Punto interno adatto all'etichetta (baricentro se interno, altrimenti metà della corda più lunga).</summary>
    public PointD LabelPoint()
    {
        var c = Centroid();
        if (Contains(c.X, c.Y)) return c;
        var b = Bounds;
        PointD best = c; double bestLen = -1;
        for (int s = 1; s <= 9; s++)
        {
            double y = b.MinY + b.Height * s / 10.0;
            var xs = new List<double>();
            foreach (var r in Rings)
                for (int i = 0, j = r.Length - 1; i < r.Length; j = i++)
                {
                    double yi = r[i].Y, yj = r[j].Y;
                    if ((yi > y) != (yj > y)) xs.Add(r[i].X + (y - yi) * (r[j].X - r[i].X) / (yj - yi));
                }
            xs.Sort();
            for (int k = 0; k + 1 < xs.Count; k += 2)
            {
                double len = xs[k + 1] - xs[k];
                // preferisce corde vicine al centro verticale
                double w = len * (1 - 0.3 * Math.Abs(s - 5) / 5.0);
                if (w > bestLen) { bestLen = w; best = new PointD((xs[k] + xs[k + 1]) / 2, y); }
            }
        }
        return best;
    }

    /// <summary>Area-weighted centroid of several polygons.</summary>
    public static PointD Centroid(IEnumerable<Polygon> polys)
    {
        double sx = 0, sy = 0, sa = 0;
        foreach (var p in polys)
        {
            double a = p.Area(); var c = p.Centroid();
            sx += c.X * a; sy += c.Y * a; sa += a;
        }
        return sa > 0 ? new PointD(sx / sa, sy / sa) : new PointD(0, 0);
    }
}
