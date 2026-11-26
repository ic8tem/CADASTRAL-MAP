using CadastralMap.Core.Geo;

namespace CadastralMap.App.Map;

/// <summary>
/// Stato della vista: centro in ETRS89/UTM del fuso <see cref="Zone"/> e metri per pixel logico.
/// L'asse Y dello schermo cresce verso il basso, il Nord verso l'alto.
/// </summary>
public sealed class MapView
{
    public int Zone { get; private set; } = 33;
    public double CenterE { get; private set; }
    public double CenterN { get; private set; }
    /// <summary>Metri per pixel logico (DIP).</summary>
    public double Mpp { get; private set; } = 1.0;
    public double Width { get; set; } = 800;
    public double Height { get; set; } = 600;

    public const double MinMpp = 0.005;
    public const double MaxMpp = 2000;

    public void SetCenterLatLon(double lat, double lon, int? zone = null)
    {
        Zone = zone ?? Crs.UtmZoneFor(lon);
        (CenterE, CenterN) = Crs.ToUtm(Zone, lat, lon);
    }

    public void SetCenter(double e, double n) { CenterE = e; CenterN = n; CheckZone(); }

    public void SetMpp(double mpp) => Mpp = Math.Clamp(mpp, MinMpp, MaxMpp);

    public (double Lat, double Lon) CenterLatLon => Crs.FromUtm(Zone, CenterE, CenterN);

    /// <summary>Cambia fuso UTM quando il centro esce di oltre 1° dal fuso corrente.</summary>
    private void CheckZone()
    {
        var (lat, lon) = CenterLatLon;
        double cm = Zone * 6 - 183;
        if (lon < cm - 4 || lon > cm + 4)
        {
            int nz = Crs.UtmZoneFor(lon);
            if (nz != Zone) { Zone = nz; (CenterE, CenterN) = Crs.ToUtm(Zone, lat, lon); }
        }
    }

    public (double X, double Y) ToScreen(double e, double n) =>
        ((e - CenterE) / Mpp + Width / 2, (CenterN - n) / Mpp + Height / 2);

    public (double E, double N) ToGround(double x, double y) =>
        (CenterE + (x - Width / 2) * Mpp, CenterN - (y - Height / 2) * Mpp);

    public BBox Extent => new(CenterE - Width / 2 * Mpp, CenterN - Height / 2 * Mpp, CenterE + Width / 2 * Mpp, CenterN + Height / 2 * Mpp);

    /// <summary>Ingombro geografico (lon/lat) della vista.</summary>
    public BBox ExtentLonLat
    {
        get
        {
            var ex = Extent;
            var pts = new[] { (ex.MinX, ex.MinY), (ex.MaxX, ex.MinY), (ex.MaxX, ex.MaxY), (ex.MinX, ex.MaxY), ((ex.MinX + ex.MaxX) / 2, ex.MaxY), ((ex.MinX + ex.MaxX) / 2, ex.MinY) }
                .Select(p => { var (la, lo) = Crs.FromUtm(Zone, p.Item1, p.Item2); return new PointD(lo, la); });
            return BBox.Of(pts);
        }
    }

    /// <summary>Zoom mantenendo fermo il punto dello schermo (x, y).</summary>
    public void ZoomAt(double factor, double x, double y)
    {
        var (e, n) = ToGround(x, y);
        SetMpp(Mpp / factor);
        CenterE = e - (x - Width / 2) * Mpp;
        CenterN = n + (y - Height / 2) * Mpp;
        CheckZone();
    }

    public void Pan(double dx, double dy)
    {
        CenterE -= dx * Mpp;
        CenterN += dy * Mpp;
        CheckZone();
    }

    /// <summary>Inquadra un rettangolo UTM (del fuso corrente) con un margine.</summary>
    public void Fit(BBox utm, double marginFraction = 0.25, double minMpp = 0.05)
    {
        CenterE = (utm.MinX + utm.MaxX) / 2; CenterN = (utm.MinY + utm.MaxY) / 2;
        double w = Math.Max(utm.Width, 1) * (1 + 2 * marginFraction), h = Math.Max(utm.Height, 1) * (1 + 2 * marginFraction);
        SetMpp(Math.Max(minMpp, Math.Max(w / Math.Max(Width, 50), h / Math.Max(Height, 50))));
    }
}
