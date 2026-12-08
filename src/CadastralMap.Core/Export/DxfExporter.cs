using System.Globalization;
using CadastralMap.Core.Config;
using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Export;

public sealed class DxfExportResult
{
    public double OffsetE { get; init; }
    public double OffsetN { get; init; }
    public string Sistema { get; init; } = "";
    public bool ColoriConvertiti { get; init; }
    /// <summary>Codice EPSG del sistema del DXF (null per l'origine locale).</summary>
    public int? Epsg { get; init; }
    /// <summary>Il DXF contiene la posizione geografica per il comando GEOLOCALIZZAZIONE di AutoCAD.</summary>
    public bool Geolocalizzato { get; init; }
    /// <summary>Posizione geografica chiesta ma non scritta: il formato scelto è precedente ad AutoCAD 2010.</summary>
    public bool GeolocalizzazioneNonSupportata { get; init; }
}

/// <summary>File .prj ufficiali dell'IGM (nota EPSG, gennaio 2022) per i sistemi usati nell'esportazione.</summary>
public static class PrjIgm
{
    /// <summary>EPSG raccomandato dall'IGM: RDN2008 / UTM (E-N) 7791–7793, Monte Mario / Italy zone 1–2 3003–3004.</summary>
    public static int? EpsgUtm(int zone) => zone switch { 32 => 7791, 33 => 7792, 34 => 7793, _ => null };
    public static int EpsgGaussBoaga(Crs.Fuso fuso) => fuso == Crs.Fuso.Est ? 3004 : 3003;

    public static string? Testo(int epsg)
    {
        using var s = typeof(PrjIgm).Assembly.GetManifestResourceStream($"CadastralMap.Core.Resources.prj.{epsg}.prj");
        if (s == null) return null;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    /// <summary>Scrive accanto al file un .prj con lo stesso nome (es. disegno.dxf → disegno.prj).</summary>
    public static bool ScriviAccanto(string file, int? epsg)
    {
        if (epsg is not int e || Testo(e) is not string t) return false;
        File.WriteAllText(Path.ChangeExtension(file, ".prj"), t);
        return true;
    }
}

/// <summary>Immagine collegata al DXF: file accanto al disegno, angoli in UTM (alto-sinistra, alto-destra, basso-sinistra).</summary>
public sealed record DxfImmagine(string Layer, string File, int PixelW, int PixelH, PointD TL, PointD TR, PointD BL, bool Trasparente);

/// <summary>Esporta il modello in DXF, in metri, con tre possibili origini delle coordinate.</summary>
public static class DxfExporter
{
    public const string LayerFoto = "FOTO_AEREA";
    public const string LayerMappa = "MAPPA_CATASTALE";

    public static DxfExportResult Export(ExportModel m, string version, OrigineDxf origine, Stream output, PointD? baricentroUtm = null,
        IReadOnlyList<DxfImmagine>? immagini = null, Helmert2D? cassini = null, string? nomeAggancio = null, bool geolocalizza = false)
    {
        var st = m.Stili;
        var dxf = new DxfWriter(version);
        // tratteggio: 3 mm sulla carta
        dxf.SetLinetypeScale(m.Scala / 1000.0 * 0.6667);
        dxf.AddLayer("Particelle", st.Particelle.Colore, st.Particelle.SpessoreMm, st.Particelle.Linea == TipoLinea.Tratteggiata);
        dxf.AddLayer("Foglio", st.Foglio.Colore, st.Foglio.SpessoreMm, st.Foglio.Linea == TipoLinea.Tratteggiata);
        dxf.AddLayer("Selezione", st.Selezione.Colore, st.Selezione.SpessoreMm, st.Selezione.Linea == TipoLinea.Tratteggiata);
        dxf.AddLayer("Numeri", st.Numeri.Colore, 0.18, false);
        dxf.AddLayer("Crocette", st.Crocette.Colore, st.Crocette.SpessoreMm, false);
        dxf.AddLayer("Cartiglio", st.Cartiglio.Colore, st.Cartiglio.SpessoreMm, false);
        dxf.AddLayer("Attribuzioni", "#000000", 0.13, false);

        // trasformazione delle coordinate
        Func<double, double, (double X, double Y)> T;
        double offE = 0, offN = 0;
        string sistema;
        int? epsg = null;
        switch (origine)
        {
            case OrigineDxf.GaussBoaga:
            {
                int zone = m.Zone;
                bool anyGrid = false;
                Crs.Fuso? fuso = null;
                T = (e, n) =>
                {
                    var (lat, lon) = Crs.FromUtm(zone, e, n);
                    var g = Crs.ToGaussBoaga(lat, lon, fuso);
                    fuso ??= g.Fuso;
                    anyGrid |= g.Precise;
                    return (g.E, g.N);
                };
                var c = m.Extent.Center;
                var gc = Crs.ToGaussBoaga(Crs.FromUtm(zone, c.X, c.Y).Lat, Crs.FromUtm(zone, c.X, c.Y).Lon);
                fuso = gc.Fuso;
                epsg = PrjIgm.EpsgGaussBoaga(gc.Fuso);
                sistema = $"Gauss-Boaga Roma40 fuso {(gc.Fuso == Crs.Fuso.Est ? "Est" : "Ovest")} · EPSG {epsg}" + (gc.Precise ? " (grigliato IGM)" : " (7 parametri, ±1–3 m)");
                break;
            }
            case OrigineDxf.CassiniSoldner:
            {
                var h = cassini ?? throw new InvalidOperationException("Per il DXF in Cassini-Soldner serve un aggancio su almeno 2 punti fiduciali (pulsante \"Cassini-Soldner…\").");
                // asse X del disegno = Y catastale (Est), asse Y del disegno = X catastale (Nord)
                T = (e, n) => h.Applica(e, n);
                sistema = $"Cassini-Soldner catastale (aggancio «{nomeAggancio}» su {h.NumeroPunti} punti" +
                          (h.NumeroPunti > 2 ? $", scarto medio {h.ScartoQuadraticoMedio:0.00} m)" : ")") +
                          " – nel disegno X = Y catastale (Est), Y = X catastale (Nord)";
                break;
            }
            case OrigineDxf.BaricentroSelezione:
            {
                var b = baricentroUtm ?? m.Extent.Center;
                offE = b.X; offN = b.Y;
                T = (e, n) => (e - offE, n - offN);
                sistema = "Locale: origine 0,0 nel baricentro";
                break;
            }
            default:
                T = (e, n) => (e, n);
                epsg = PrjIgm.EpsgUtm(m.Zone);
                sistema = $"RDN2008 / UTM {m.Zone}N" + (epsg != null ? $" · EPSG {epsg}" : "");
                break;
        }

        // immagini collegate: per prime, così restano sotto alle linee
        if (immagini is { Count: > 0 })
        {
            foreach (var layer in immagini.Select(i => i.Layer).Distinct())
                dxf.AddLayer(layer, "#000000", 0, false);
            foreach (var im in immagini)
            {
                var tl = T(im.TL.X, im.TL.Y); var tr = T(im.TR.X, im.TR.Y); var bl = T(im.BL.X, im.BL.Y);
                double ux = (tr.X - tl.X) / im.PixelW, uy = (tr.Y - tl.Y) / im.PixelW;
                double vx = (tl.X - bl.X) / im.PixelH, vy = (tl.Y - bl.Y) / im.PixelH;
                dxf.AddImage(im.Layer, im.File, im.PixelW, im.PixelH, bl.X, bl.Y, ux, uy, vx, vy, im.Trasparente);
            }
        }

        var ext = m.Extent;
        // anelli ritagliati sul riquadro esportato: tratti aperti, senza bordi artificiali
        IEnumerable<(List<(double X, double Y)> Pts, bool Closed)> Clip(PointD[] r)
        {
            var b = ext;
            if (r.All(p => b.Contains(p.X, p.Y)))
            {
                yield return (r.Select(p => T(p.X, p.Y)).ToList(), true);
                yield break;
            }
            foreach (var part in ClipRing(r, b)) yield return (part.Select(p => T(p.X, p.Y)).ToList(), false);
        }
        double H(double mm) => mm * m.MetersPerPaperMm;

        foreach (var p in m.Particelle)
            foreach (var poly in p.Polygons)
                foreach (var ring in poly.Rings)
                    foreach (var (pts, closed) in Clip(ring))
                        dxf.AddPolyline(p.Selezionata ? "Selezione" : "Particelle", pts, closed);
        if (m.LineeCxf.Count > 0 || m.TestiCxf.Count > 0)
        {
            dxf.AddLayer("Linee CXF", "#404040", 0, false);
            dxf.AddLayer("Testi CXF", "#404040", 0, false);
            foreach (var l in m.LineeCxf)
                foreach (var (pts, _) in ClipLinea(l, ext))
                    dxf.AddPolyline("Linee CXF", pts.Select(q => T(q.X, q.Y)).ToList(), false);
            foreach (var (pos, testo, ang) in m.TestiCxf)
            {
                if (!ext.Contains(pos.X, pos.Y) || string.IsNullOrWhiteSpace(testo)) continue;
                var (x, y) = T(pos.X, pos.Y);
                dxf.AddText("Testi CXF", x, y, H(1.8), testo, 1, 2, ang);
            }
        }
        foreach (var f in m.Fogli)
            foreach (var poly in f.Polygons)
                foreach (var ring in poly.Rings)
                    foreach (var (pts, closed) in Clip(ring))
                        dxf.AddPolyline("Foglio", pts, closed);
        // riquadro dell'area esportata (stesso bordo del PDF)
        dxf.AddPolyline("Cartiglio", new[] { T(ext.MinX, ext.MinY), T(ext.MaxX, ext.MinY), T(ext.MaxX, ext.MaxY), T(ext.MinX, ext.MaxY) }, true);

        if (m.MostraNumeri)
            foreach (var p in m.Particelle)
            {
                if (p.Label.Length == 0) continue;
                var main = p.Polygons.OrderByDescending(x => x.Area()).First();
                var lp = main.LabelPoint();
                if (!ext.Contains(lp.X, lp.Y)) continue;
                var (x, y) = T(lp.X, lp.Y);
                dxf.AddText("Numeri", x, y, H(st.Numeri.AltezzaTestoMm), p.Label, 1, 2);
            }

        if (m.MostraCrocette)
        {
            // crocette sui valori tondi del sistema del disegno (UTM, Gauss-Boaga o catastale)
            double step = st.PassoCrocetteM > 0 ? st.PassoCrocetteM : PaperSize.PassoCrocette(m.Scala);
            double arm = H(2.5);
            var quad = new[] { T(ext.MinX, ext.MinY), T(ext.MaxX, ext.MinY), T(ext.MaxX, ext.MaxY), T(ext.MinX, ext.MaxY) };
            double x0 = Math.Ceiling(quad.Min(q => q.X) / step) * step, x1 = quad.Max(q => q.X);
            double y0 = Math.Ceiling(quad.Min(q => q.Y) / step) * step, y1 = quad.Max(q => q.Y);
            int count = 0;
            for (double x = x0; x <= x1 && count < 20000; x += step)
                for (double y = y0; y <= y1 && count < 20000; y += step)
                {
                    if (!DentroQuadrilatero(quad, x, y)) continue;
                    count++;
                    dxf.AddLine("Crocette", x - arm, y, x + arm, y);
                    dxf.AddLine("Crocette", x, y - arm, x, y + arm);
                }
        }

        // cartiglio nello stesso angolo del PDF
        double th = H(st.Cartiglio.AltezzaTestoMm), lead = th * 1.75, pad = H(2), margin = H(4);
        if (m.CartiglioAttivo && m.RigheCartiglio.Count > 0)
        {
            double maxW = m.RigheCartiglio.Max(r => PdfWriter.TextWidth("Helvetica", r, th / 0.72)) * 1.2;
            double boxW = Math.Min(maxW + 2 * pad, m.Extent.Width - 2 * margin);
            double boxH = m.RigheCartiglio.Count * lead + 2 * pad;
            bool right = m.AngoloCartiglio is AngoloCartiglio.BassoDestra or AngoloCartiglio.AltoDestra;
            bool top = m.AngoloCartiglio is AngoloCartiglio.AltoDestra or AngoloCartiglio.AltoSinistra;
            double bx = right ? m.Extent.MaxX - margin - boxW : m.Extent.MinX + margin;
            double by = top ? m.Extent.MaxY - margin - boxH : m.Extent.MinY + margin + H(3);
            var rect = new[] { T(bx, by), T(bx + boxW, by), T(bx + boxW, by + boxH), T(bx, by + boxH) };
            dxf.AddPolyline("Cartiglio", rect, true);
            double y = by + boxH - pad - th;
            foreach (var r in m.RigheCartiglio)
            {
                var (tx, ty) = T(bx + pad, y);
                dxf.AddText("Cartiglio", tx, ty, th, r);
                y -= lead;
            }
        }
        if (m.Attribuzioni.Count > 0)
        {
            var (ax, ay) = T(m.Extent.MinX + margin, m.Extent.MinY + H(2));
            dxf.AddText("Attribuzioni", ax, ay, H(1.6), string.Join("  -  ", m.Attribuzioni));
        }
        if (origine == OrigineDxf.BaricentroSelezione)
        {
            var c = new PointD(offE, offN);
            var (lat, lon) = Crs.FromUtm(m.Zone, c.X, c.Y);
            var gb = Crs.ToGaussBoaga(lat, lon);
            string f(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
            var (x0, y0) = T(m.Extent.MinX + margin, m.Extent.MaxY - margin - th);
            dxf.AddText("Cartiglio", x0, y0, th,
                $"Origine 0,0 = UTM {m.Zone}N E {f(c.X)} N {f(c.Y)}  |  Gauss-Boaga E {f(gb.E)} N {f(gb.N)}");
            dxf.AddLine("Cartiglio", -H(3), 0, H(3), 0);
            dxf.AddLine("Cartiglio", 0, -H(3), 0, H(3));
        }

        if (geolocalizza)
        {
            // posizione geografica per AutoCAD (GEOLOCALIZZAZIONE): il centro dell'area esportata, il Nord e la scala del disegno
            // rispetto alla griglia UTM, ricavati dalla stessa trasformazione usata per le coordinate
            var c = m.Extent.Center;
            var (dx, dy) = T(c.X, c.Y);
            var (nx, ny) = T(c.X, c.Y + 100);
            var (ex, ey) = T(c.X + 100, c.Y);
            double lE = Math.Sqrt((ex - dx) * (ex - dx) + (ey - dy) * (ey - dy));
            if (lE > 1e-9) dxf.SetGeolocalizzazione(m.Zone, dx, dy, c.X, c.Y, nx - dx, ny - dy, 100 / lE);
        }

        dxf.Save(output);
        return new DxfExportResult { OffsetE = offE, OffsetN = offN, Sistema = sistema, ColoriConvertiti = dxf.ColoriConvertiti, Epsg = epsg,
                                     Geolocalizzato = dxf.Geolocalizzato, GeolocalizzazioneNonSupportata = geolocalizza && !dxf.Geolocalizzabile };
    }

    /// <summary>Ritaglia un anello chiuso sul rettangolo (Liang–Barsky per lato), restituendo i tratti interni.</summary>
    public static List<List<PointD>> ClipRing(PointD[] ring, BBox b)
    {
        var parts = new List<List<PointD>>();
        List<PointD>? cur = null;
        int n = ring.Length;
        if (n < 2) return parts;
        bool closedInput = ring[0] == ring[n - 1];
        int segs = closedInput ? n - 1 : n;
        for (int i = 0; i < segs; i++)
        {
            var a = ring[i]; var c = ring[(i + 1) % n];
            if (!ClipSegment(a, c, b, out var p0, out var p1)) { cur = null; continue; }
            if (cur != null && cur[^1] == p0) cur.Add(p1);
            else { cur = new List<PointD> { p0, p1 }; parts.Add(cur); }
            if (p1 != c) cur = null; // il tratto esce dal riquadro
        }
        // unisce l'ultimo tratto al primo se l'anello è stato aperto a metà
        if (parts.Count > 1 && parts[^1][^1] == parts[0][0])
        {
            parts[^1].AddRange(parts[0].Skip(1));
            parts.RemoveAt(0);
        }
        return parts.Where(p => p.Count >= 2).ToList();
    }

    private static bool ClipSegment(PointD a, PointD c, BBox b, out PointD p0, out PointD p1)
    {
        double t0 = 0, t1 = 1, dx = c.X - a.X, dy = c.Y - a.Y;
        p0 = a; p1 = c;
        bool Edge(double p, double q)
        {
            if (Math.Abs(p) < 1e-15) return q >= 0;
            double r = q / p;
            if (p < 0) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
            return true;
        }
        if (!Edge(-dx, a.X - b.MinX) || !Edge(dx, b.MaxX - a.X) || !Edge(-dy, a.Y - b.MinY) || !Edge(dy, b.MaxY - a.Y)) return false;
        if (t0 > 0) p0 = new PointD(a.X + t0 * dx, a.Y + t0 * dy);
        if (t1 < 1) p1 = new PointD(a.X + t1 * dx, a.Y + t1 * dy);
        return true;
    }

    /// <summary>
    /// File mondo generico (anche ruotato) dagli angoli esterni dell'immagine nel sistema di destinazione.
    /// </summary>
    /// <summary>Spezza una polilinea aperta sul riquadro (tratti interni).</summary>
    private static IEnumerable<(List<PointD> Pts, bool Chiusa)> ClipLinea(PointD[] l, BBox b)
    {
        var cur = new List<PointD>();
        for (int i = 0; i + 1 < l.Length; i++)
        {
            if (!ClipSegment(l[i], l[i + 1], b, out var a, out var c)) { if (cur.Count > 1) yield return (cur, false); cur = new(); continue; }
            if (cur.Count == 0 || Math.Abs(cur[^1].X - a.X) > 1e-9 || Math.Abs(cur[^1].Y - a.Y) > 1e-9)
            {
                if (cur.Count > 1) yield return (cur, false);
                cur = new() { a };
            }
            cur.Add(c);
        }
        if (cur.Count > 1) yield return (cur, false);
    }

    private static bool DentroQuadrilatero((double X, double Y)[] q, double x, double y)
    {
        bool dentro = false;
        for (int i = 0, j = q.Length - 1; i < q.Length; j = i++)
            if ((q[i].Y > y) != (q[j].Y > y) && x < (q[j].X - q[i].X) * (y - q[i].Y) / (q[j].Y - q[i].Y) + q[i].X) dentro = !dentro;
        return dentro;
    }

    public static string WorldFile(int pxW, int pxH, (double X, double Y) tl, (double X, double Y) tr, (double X, double Y) bl)
    {
        double a = (tr.X - tl.X) / pxW, d = (tr.Y - tl.Y) / pxW;
        double b = (bl.X - tl.X) / pxH, e = (bl.Y - tl.Y) / pxH;
        double c = tl.X + a / 2 + b / 2, f = tl.Y + d / 2 + e / 2;
        var ci = CultureInfo.InvariantCulture;
        return string.Join("\r\n", new[] { a, d, b, e }.Select(v => v.ToString("0.############", ci))
            .Concat(new[] { c.ToString("0.####", ci), f.ToString("0.####", ci) })) + "\r\n";
    }

    /// <summary>
    /// File mondo (.jgw/.pgw) per un'immagine allineata al nord che copre <paramref name="extentUtm"/>,
    /// nello stesso sistema scelto per il DXF (solo UTM o locale: con Gauss-Boaga l'immagine sarebbe ruotata).
    /// </summary>
    public static string WorldFile(BBox extentUtm, int pxW, int pxH, double offE, double offN)
    {
        double sx = extentUtm.Width / pxW, sy = extentUtm.Height / pxH;
        var c = CultureInfo.InvariantCulture;
        return string.Join("\r\n",
            sx.ToString("0.##########", c), "0", "0", (-sy).ToString("0.##########", c),
            (extentUtm.MinX - offE + sx / 2).ToString("0.####", c),
            (extentUtm.MaxY - offN - sy / 2).ToString("0.####", c)) + "\r\n";
    }
}
