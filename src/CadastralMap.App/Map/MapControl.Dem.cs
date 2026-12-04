using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CadastralMap.Core.Geo;

namespace CadastralMap.App.Map;

/// <summary>
/// Miglioria proposta da Claude: strato DEM opzionale (ombreggiatura e curve di livello) calcolato per la vista corrente
/// in sottofondo, a movimento concluso.
/// </summary>
public sealed partial class MapControl
{
    public Dem? Dem { get; set; }
    public bool DemOmbra { get; set; } = true;
    public bool DemCurve { get; set; } = true;
    /// <summary>Equidistanza delle curve (m); 0 = automatica secondo la scala.</summary>
    public double DemEquidistanza { get; set; }
    public double OpacitaDem { get; set; } = 0.55;

    private (Bitmap Bmp, int Zona, double E0, double N0, double E1, double N1)? _demImg;
    private List<(double Quota, double E1, double N1, double E2, double N2, bool Indice)> _demLinee = new();
    private int _demZona;
    private string _demChiave = "";
    private int _demLavoro;

    /// <summary>Equidistanza usata davvero (m).</summary>
    public double EquidistanzaEffettiva()
    {
        if (DemEquidistanza > 0) return DemEquidistanza;
        double obiettivo = View.Mpp * 30;
        foreach (var v in new[] { 1.0, 2, 5, 10, 20, 25, 50, 100, 200, 500 }) if (v >= obiettivo) return v;
        return 1000;
    }

    public void InvalidaDem() { _demChiave = ""; _demImg = null; _demLinee = new(); AggiornaDem(); InvalidateVisual(); }

    private void AggiornaDem()
    {
        var dem = Dem;
        if (dem == null || (!DemOmbra && !DemCurve)) { _demImg = null; _demLinee = new(); return; }
        double w = View.Width, h = View.Height, mpp = View.Mpp, ce = View.CenterE, cn = View.CenterN;
        int zona = View.Zone;
        double eq = EquidistanzaEffettiva();
        bool ombra = DemOmbra, curve = DemCurve;
        double opac = OpacitaDem;
        string chiave = $"{dem.GetHashCode()}|{w}|{h}|{mpp}|{ce:0.0}|{cn:0.0}|{zona}|{eq}|{ombra}|{curve}|{opac}";
        if (chiave == _demChiave) return;
        _demChiave = chiave;
        int lavoro = ++_demLavoro;
        Task.Run(() =>
        {
            const int passo = 2;
            int nx = (int)(w / passo) + 2, ny = (int)(h / passo) + 2;
            var g = new double?[ny, nx];
            for (int j = 0; j < ny; j++)
            {
                if (lavoro != _demLavoro) return;
                for (int i = 0; i < nx; i++)
                {
                    double e = ce + (i * passo - w / 2) * mpp, n = cn - (j * passo - h / 2) * mpp;
                    var (la, lo) = Crs.FromUtm(zona, e, n);
                    g[j, i] = dem.Quota(la, lo);
                }
            }
            byte[]? px = null;
            if (ombra)
            {
                px = new byte[nx * ny * 4];
                double pm = passo * mpp;
                for (int j = 1; j < ny - 1; j++)
                    for (int i = 1; i < nx - 1; i++)
                    {
                        if (g[j - 1, i] is not double zn || g[j + 1, i] is not double zs || g[j, i + 1] is not double ze || g[j, i - 1] is not double zo) continue;
                        byte s = Dem.Ombra(zn, zs, ze, zo, pm, pm);
                        // grigio scuro dove la luce non arriva, trasparente dove il versante è illuminato
                        double a = Math.Clamp((200 - s) / 200.0, 0, 1) * opac;
                        byte al = (byte)(a * 255);
                        int o = (j * nx + i) * 4;
                        px[o] = 0; px[o + 1] = 0; px[o + 2] = 0; px[o + 3] = al; // premoltiplicato: nero con alfa
                    }
            }
            var linee = new List<(double, double, double, double, double, bool)>();
            if (curve)
            {
                // griglia più rada per le curve (ogni 2 campioni = 4 px)
                int sx = (nx + 1) / 2, sy = (ny + 1) / 2;
                var gc = new double?[sy, sx];
                for (int j = 0; j < sy; j++) for (int i = 0; i < sx; i++) gc[j, i] = g[Math.Min(ny - 1, j * 2), Math.Min(nx - 1, i * 2)];
                foreach (var (q, x1, y1, x2, y2) in Dem.Curve(gc, eq))
                {
                    linee.Add((q, ce + (x1 * passo * 2 - w / 2) * mpp, cn - (y1 * passo * 2 - h / 2) * mpp, ce + (x2 * passo * 2 - w / 2) * mpp, cn - (y2 * passo * 2 - h / 2) * mpp,
                        Math.Abs(q / (eq * 5) - Math.Round(q / (eq * 5))) < 1e-6));
                }
            }
            Dispatcher.UIThread.Post(() =>
            {
                if (lavoro != _demLavoro) return;
                if (px != null)
                {
                    var wb = new WriteableBitmap(new PixelSize(nx, ny), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
                    using (var fb = wb.Lock())
                        for (int j = 0; j < ny; j++) Marshal.Copy(px, j * nx * 4, fb.Address + j * fb.RowBytes, nx * 4);
                    _demImg = (wb, zona, ce - (w / 2) * mpp - passo * mpp / 2, cn + (h / 2) * mpp + passo * mpp / 2,
                               ce + (nx * passo - w / 2) * mpp - passo * mpp / 2, cn - (ny * passo - h / 2) * mpp + passo * mpp / 2);
                }
                else _demImg = null;
                _demLinee = linee;
                _demZona = zona;
                InvalidateVisual();
            });
        });
    }

    private void DrawDem(DrawingContext ctx)
    {
        if (Dem == null) return;
        if (_demImg is { } im && im.Zona == View.Zone)
        {
            var (x0, y0) = View.ToScreen(im.E0, im.N0); var (x1, y1) = View.ToScreen(im.E1, im.N1);
            ctx.DrawImage(im.Bmp, new Rect(0, 0, im.Bmp.PixelSize.Width, im.Bmp.PixelSize.Height), new Rect(new Point(x0, y0), new Point(x1, y1)));
        }
        if (_demLinee.Count > 0 && _demZona == View.Zone)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(170, 0x8B, 0x5A, 0x2B)), 0.8);
            var penI = new Pen(new SolidColorBrush(Color.FromArgb(220, 0x8B, 0x5A, 0x2B)), 1.6);
            foreach (var (_, e1, n1, e2, n2, indice) in _demLinee)
            {
                var (a, b) = View.ToScreen(e1, n1); var (c, d) = View.ToScreen(e2, n2);
                ctx.DrawLine(indice ? penI : pen, new Point(a, b), new Point(c, d));
            }
        }
    }
}
