using System.Globalization;
using CadastralMap.App.Map;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Config;
using CadastralMap.Core.Export;
using CadastralMap.Core.Geo;
using CadastralMap.Core.Imagery;

namespace CadastralMap.App.Export;

public sealed class ExportRequest
{
    public required int Zone { get; init; }
    public required BBox Extent { get; init; }
    public required int Scala { get; init; }
    public required StyleSet Stili { get; init; }
    public required IReadOnlyList<CadFeature> Selezione { get; init; }
    public ImagerySource? Fondo { get; init; }
    public string? FondoDescrizione { get; init; }
    public bool IncludiFondo { get; init; }
    public bool IncludiVestizioni { get; init; }
    public bool Numeri { get; init; } = true;
    public bool Crocette { get; init; } = true;
    public bool Cartiglio { get; init; } = true;
    public AngoloCartiglio Angolo { get; init; }
    public bool CartiglioSemitrasparente { get; init; }
    public string RedattoDa { get; init; } = "";
    /// <summary>Riga del cartiglio con il sistema catastale del comune (aggancio e origine Cassini-Soldner), se noti.</summary>
    public string? RigaSistemaCatastale { get; init; }
    public string Intestazione { get; init; } = "";
    public string Committente { get; init; } = "";
    public string Pratica { get; init; } = "";
    public string Note { get; init; } = "";
    public string? EsriKey { get; init; }
}

/// <summary>Prepara il modello di esportazione (scarica particelle, fogli e immagini) e scrive PDF o DXF.</summary>
public static class ExportService
{
    private const double MaxMegapixel = 40;

    public static int DpiFor(ExportModel m)
    {
        double win = m.PaperWidthMm / 25.4, hin = m.PaperHeightMm / 25.4;
        double dpi = Math.Min(200, Math.Sqrt(MaxMegapixel * 1e6 / Math.Max(win * hin, 1e-6)));
        return (int)Math.Max(30, Math.Floor(dpi));
    }

    public static async Task<ExportModel> BuildModelAsync(ExportRequest r, bool forPdf, IProgress<string> progress, CancellationToken ct)
    {
        var m = new ExportModel
        {
            Zone = r.Zone, Extent = r.Extent, Scala = r.Scala, Stili = r.Stili,
            MostraNumeri = r.Numeri, MostraCrocette = r.Crocette, CartiglioAttivo = r.Cartiglio,
            AngoloCartiglio = r.Angolo, CartiglioSemitrasparente = r.CartiglioSemitrasparente,
        };
        // ---- vettori dal WFS
        var ll = ExtentLonLat(r.Zone, r.Extent);
        var (parcels, fogli) = await AppServices.Catasto.ContenutoAreaAsync(ll, ct, progress);
        var selRefs = new HashSet<string>(r.Selezione.Select(s => s.RefText), StringComparer.OrdinalIgnoreCase);
        foreach (var s in r.Selezione) if (parcels.All(p => !string.Equals(p.RefText, s.RefText, StringComparison.OrdinalIgnoreCase))) parcels.Add(s);
        foreach (var p in parcels)
        {
            if (p.IsStradaOAcqua && !selRefs.Contains(p.RefText))
            {
                m.Particelle.Add(new ExportParcel { Ref = p.RefText, Label = "", Polygons = ToUtm(p, r.Zone) });
                continue;
            }
            m.Particelle.Add(new ExportParcel { Ref = p.RefText, Label = p.Label, Polygons = ToUtm(p, r.Zone), Selezionata = selRefs.Contains(p.RefText) });
        }
        foreach (var f in fogli)
            m.Fogli.Add(new ExportFoglio { Ref = f.RefText, Label = f.Ref?.FoglioLabel ?? f.Label, Polygons = ToUtm(f, r.Zone) });

        // ---- immagini per il PDF
        if (forPdf)
        {
            int dpi = DpiFor(m);
            double g = m.Extent.Width / (m.PaperWidthMm / 25.4 * dpi); // metri per pixel desiderati
            if (r.IncludiFondo && r.Fondo != null)
            {
                progress.Report("Scarico la foto di fondo…");
                if (r.Fondo.Kind == SourceKind.Xyz) m.Fondo.AddRange(await XyzTilesAsync(r.Fondo, r.Zone, r.Extent, g, r.EsriKey, ct));
                else m.Fondo.AddRange(await WmsChunksAsync(r.Fondo, r.Zone, r.Extent, g, ct));
            }
            if (r.IncludiVestizioni)
            {
                progress.Report("Scarico le vestizioni catastali…");
                m.Vestizioni.AddRange(await VestizioniAsync(r.Zone, r.Extent, Math.Min(g, 1.0), ct));
            }
        }

        // ---- cartiglio e attribuzioni
        var refs = r.Selezione.Select(s => s.Ref).Where(x => x != null).Select(x => x!).ToList();
        string fondoTxt = r.IncludiFondo && r.Fondo != null ? (r.FondoDescrizione ?? r.Fondo.Nome) : "";
        m.RigheCartiglio.AddRange(Cartiglio.Costruisci(refs, AppServices.Comuni, r.Scala, r.Zone, fondoTxt, r.RedattoDa, DateTime.Now));
        if (!string.IsNullOrEmpty(r.RigaSistemaCatastale)) m.RigheCartiglio.Add(r.RigaSistemaCatastale);
        // intestazione dello studio subito sotto il titolo, poi committente, pratica e note
        var extra = r.Intestazione.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        if (r.Committente.Trim().Length > 0) extra.Add("Committente: " + r.Committente.Trim());
        if (r.Pratica.Trim().Length > 0) extra.Add("Pratica: " + r.Pratica.Trim());
        if (r.Note.Trim().Length > 0) extra.Add("Note: " + r.Note.Trim());
        if (m.RigheCartiglio.Count > 0) m.RigheCartiglio.InsertRange(1, extra);
        m.Attribuzioni.Add(AdeClient.Attribution);
        if (r.IncludiFondo && r.Fondo != null) m.Attribuzioni.Add(r.Fondo.Attribuzione);
        return m;
    }

    public static BBox ExtentLonLat(int zone, BBox ext)
    {
        var pts = new[] { (ext.MinX, ext.MinY), (ext.MaxX, ext.MinY), (ext.MaxX, ext.MaxY), (ext.MinX, ext.MaxY) }
            .Select(p => { var (la, lo) = Crs.FromUtm(zone, p.Item1, p.Item2); return new PointD(lo, la); });
        return BBox.Of(pts);
    }

    public static List<Polygon> ToUtm(CadFeature f, int zone) =>
        f.Polygons.Select(p => p.Transform(q => { var (e, n) = Crs.ToUtm(zone, q.Y, q.X); return new PointD(e, n); })).ToList();

    // ------------------------------------------------------------------ riquadri XYZ (Web Mercator)

    private static int ZoomFor(ImagerySource src, double lat, double groundMpp, BBox ll, out int tx0, out int ty0, out int tx1, out int ty1)
    {
        int z = (int)Math.Ceiling(Math.Log2(156543.03392 * Math.Cos(lat * Math.PI / 180) / Math.Max(groundMpp, 0.01)));
        z = Math.Clamp(z, Math.Max(1, src.MinZoom), src.MaxZoom);
        while (true)
        {
            var (x0, y0) = Crs.TileXY(z, ll.MaxY, ll.MinX);
            var (x1, y1) = Crs.TileXY(z, ll.MinY, ll.MaxX);
            tx0 = (int)Math.Floor(x0); ty0 = (int)Math.Floor(y0); tx1 = (int)Math.Floor(x1); ty1 = (int)Math.Floor(y1);
            if ((tx1 - tx0 + 1) * (ty1 - ty0 + 1) <= 600 || z <= 1) return z;
            z--;
        }
    }

    private static async Task<List<PlacedImage>> XyzTilesAsync(ImagerySource src, int zone, BBox ext, double groundMpp, string? key, CancellationToken ct)
    {
        var ll = ExtentLonLat(zone, ext);
        int z = ZoomFor(src, ll.Center.Y, groundMpp, ll, out int tx0, out int ty0, out int tx1, out int ty1);
        var tasks = new List<Task<PlacedImage?>>();
        for (int ty = ty0; ty <= ty1; ty++)
            for (int tx = tx0; tx <= tx1; tx++)
            {
                int x = tx, y = ty;
                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        string url = src.TileUrl(z, x, y, key);
                        var data = src.Id == "esri" ? await AppServices.Http.GetBytesAsync(url, ct, 3) : await AppServices.Http.GetCachedAsync(url, ".tile", ct);
                        if (!ImageCodec.IsImage(data)) return null;
                        var (la0, lo0) = Crs.TileCorner(z, x, y); var (la1, lo1) = Crs.TileCorner(z, x + 1, y); var (la2, lo2) = Crs.TileCorner(z, x, y + 1);
                        var tl = Crs.ToUtm(zone, la0, lo0); var tr = Crs.ToUtm(zone, la1, lo1); var bl = Crs.ToUtm(zone, la2, lo2);
                        if (ImageCodec.IsJpeg(data))
                        {
                            var (w, h) = ImageCodec.Size(data);
                            return new PlacedImage { Data = data, IsJpeg = true, PixelWidth = w, PixelHeight = h, TopLeft = new(tl.E, tl.N), TopRight = new(tr.E, tr.N), BottomLeft = new(bl.E, bl.N) };
                        }
                        var (rgba, pw, ph) = ImageCodec.DecodeRgba(data);
                        return new PlacedImage { Data = rgba, IsJpeg = false, PixelWidth = pw, PixelHeight = ph, TopLeft = new(tl.E, tl.N), TopRight = new(tr.E, tr.N), BottomLeft = new(bl.E, bl.N) };
                    }
                    catch (OperationCanceledException) { throw; }
                    catch { return null; }
                }, ct));
            }
        var res = await Task.WhenAll(tasks);
        return res.Where(p => p != null).Select(p => p!).ToList();
    }

    // ------------------------------------------------------------------ WMS a blocchi

    private static IEnumerable<(BBox Box, int W, int H)> Chunks(BBox ext, double groundMpp, int maxPx = 1800)
    {
        int totalW = Math.Max(1, (int)Math.Ceiling(ext.Width / groundMpp));
        int totalH = Math.Max(1, (int)Math.Ceiling(ext.Height / groundMpp));
        int nx = (int)Math.Ceiling(totalW / (double)maxPx), ny = (int)Math.Ceiling(totalH / (double)maxPx);
        double cw = ext.Width / nx, ch = ext.Height / ny;
        int pw = (int)Math.Ceiling(totalW / (double)nx), ph = (int)Math.Ceiling(totalH / (double)ny);
        for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
                yield return (new BBox(ext.MinX + i * cw, ext.MaxY - (j + 1) * ch, ext.MinX + (i + 1) * cw, ext.MaxY - j * ch), pw, ph);
    }

    private static async Task<List<PlacedImage>> WmsChunksAsync(ImagerySource src, int zone, BBox ext, double groundMpp, CancellationToken ct)
    {
        var tasks = Chunks(ext, Math.Max(groundMpp, 0.1)).Select(c => Task.Run(async () =>
        {
            string url = MapControl.WmsFondoUrl(src, zone, c.Box, c.W, c.H, out var corners);
            var data = await AppServices.Http.GetCachedAsync(url, ".img", ct);
            if (!ImageCodec.IsImage(data)) { AppServices.Http.Cache.Remove(url, ".img"); return null; }
            var cr = corners ?? (new PointD(c.Box.MinX, c.Box.MaxY), new PointD(c.Box.MaxX, c.Box.MaxY), new PointD(c.Box.MinX, c.Box.MinY));
            if (ImageCodec.IsJpeg(data))
            {
                var (w, h) = ImageCodec.Size(data);
                return new PlacedImage { Data = data, IsJpeg = true, PixelWidth = w, PixelHeight = h, TopLeft = cr.TL, TopRight = cr.TR, BottomLeft = cr.BL };
            }
            var (rgba, pw, ph) = ImageCodec.DecodeRgba(data);
            return (PlacedImage?)new PlacedImage { Data = rgba, PixelWidth = pw, PixelHeight = ph, TopLeft = cr.TL, TopRight = cr.TR, BottomLeft = cr.BL };
        }, ct)).ToList();
        var res = await Task.WhenAll(tasks);
        return res.Where(p => p != null).Select(p => p!).ToList();
    }

    private static async Task<List<(BBox Box, byte[] Data)>> VestizioniRawAsync(int zone, BBox ext, double groundMpp, CancellationToken ct)
    {
        // le vestizioni sono visibili fino a 1:5.000 (pixel OGC 0,28 mm → 1,4 m/pixel)
        double g = Math.Clamp(groundMpp, 0.05, 1.2);
        var tasks = Chunks(ext, g).Select(c => Task.Run(async () =>
        {
            string url = AdeClient.WmsGetMapUrl(AdeClient.LayersVestizioni, zone, c.Box, c.W, c.H);
            var data = await AppServices.Http.GetCachedAsync(url, ".img", ct);
            if (!ImageCodec.IsImage(data)) { AppServices.Http.Cache.Remove(url, ".img"); throw new InvalidDataException("Il servizio catastale non ha restituito le vestizioni."); }
            return (c.Box, data);
        }, ct)).ToList();
        return (await Task.WhenAll(tasks)).ToList();
    }

    private static async Task<List<PlacedImage>> VestizioniAsync(int zone, BBox ext, double groundMpp, CancellationToken ct)
    {
        var raw = await VestizioniRawAsync(zone, ext, groundMpp, ct);
        return raw.Select(r =>
        {
            var (rgba, w, h) = ImageCodec.DecodeRgba(r.Data);
            return new PlacedImage { Data = rgba, PixelWidth = w, PixelHeight = h, TopLeft = new(r.Box.MinX, r.Box.MaxY), TopRight = new(r.Box.MaxX, r.Box.MaxY), BottomLeft = new(r.Box.MinX, r.Box.MinY) };
        }).ToList();
    }

    // ------------------------------------------------------------------ immagini allegate al DXF

    public sealed record DxfImageResult(List<string> Files, string? Note, List<DxfImmagine> Immagini);

    /// <summary>
    /// Salva fondo e vestizioni come immagini con file mondo, nello stesso sistema del DXF.
    /// Il fondo Esri non è consentito: al suo posto si usa l'ortofoto AGEA.
    /// </summary>
    public static async Task<DxfImageResult> SaveDxfImagesAsync(ExportRequest r, string dxfPath, OrigineDxf origine, double offE, double offN,
        IProgress<string> progress, CancellationToken ct, Helmert2D? cassini = null)
    {
        var files = new List<string>();
        var immagini = new List<DxfImmagine>();
        string? note = null;
        string basePath = Path.Combine(Path.GetDirectoryName(dxfPath)!, Path.GetFileNameWithoutExtension(dxfPath));
        double paperWmm = r.Extent.Width / r.Scala * 1000, paperHmm = r.Extent.Height / r.Scala * 1000;
        double dpi = Math.Min(200, Math.Sqrt(MaxMegapixel * 1e6 / Math.Max(paperWmm / 25.4 * paperHmm / 25.4, 1e-6)));
        double g = r.Extent.Width / (paperWmm / 25.4 * dpi);
        // limite di 8000 pixel per lato
        g = Math.Max(g, Math.Max(r.Extent.Width, r.Extent.Height) / 8000.0);

        (double X, double Y) T(double e, double n)
        {
            switch (origine)
            {
                case OrigineDxf.GaussBoaga:
                    var (lat, lon) = Crs.FromUtm(r.Zone, e, n);
                    var gb = Crs.ToGaussBoaga(lat, lon);
                    return (gb.E, gb.N);
                case OrigineDxf.BaricentroSelezione: return (e - offE, n - offN);
                case OrigineDxf.CassiniSoldner when cassini != null: return cassini.Applica(e, n);
                default: return (e, n);
            }
        }

        if (r.IncludiFondo && r.Fondo != null)
        {
            var src = r.Fondo;
            if (!src.ConsentitaInDxf)
            {
                src = ImagerySources.Agea2012;
                note = "Le condizioni Esri non consentono di salvare la foto come file: per il DXF è stata usata l'ortofoto AGEA 2012.";
            }
            progress.Report("Preparo la foto di fondo per il DXF…");
            if (src.Kind == SourceKind.Wms)
            {
                var parts = await WmsRawAsync(src, r.Zone, r.Extent, g, ct);
                int W = (int)Math.Round(r.Extent.Width / g), H = (int)Math.Round(r.Extent.Height / g);
                var img = ImageCodec.Compose(W, H, parts.Select(p => (p.Data, (p.Box.MinX - r.Extent.MinX) / g, (r.Extent.MaxY - p.Box.MaxY) / g, p.Box.Width / g, p.Box.Height / g)), jpeg: true);
                string path = basePath + "_fondo.jpg";
                await File.WriteAllBytesAsync(path, img, ct);
                await File.WriteAllTextAsync(basePath + "_fondo.jgw",
                    DxfExporter.WorldFile(W, H, T(r.Extent.MinX, r.Extent.MaxY), T(r.Extent.MaxX, r.Extent.MaxY), T(r.Extent.MinX, r.Extent.MinY)), ct);
                files.Add(path);
                immagini.Add(new DxfImmagine(src.IsFoto ? DxfExporter.LayerFoto : "FONDO_MAPPA", Path.GetFileName(path), W, H,
                    new PointD(r.Extent.MinX, r.Extent.MaxY), new PointD(r.Extent.MaxX, r.Extent.MaxY), new PointD(r.Extent.MinX, r.Extent.MinY), false));
            }
            else
            {
                // riquadri Web Mercator composti nella loro griglia; il file mondo li porta nel sistema del DXF
                var ll = ExtentLonLat(r.Zone, r.Extent);
                int z = ZoomFor(src, ll.Center.Y, g, ll, out int tx0, out int ty0, out int tx1, out int ty1);
                var tiles = new List<(byte[] Data, double X, double Y, double W, double H)>();
                foreach (var ty in Enumerable.Range(ty0, ty1 - ty0 + 1))
                    foreach (var tx in Enumerable.Range(tx0, tx1 - tx0 + 1))
                    {
                        try
                        {
                            var d = await AppServices.Http.GetCachedAsync(src.TileUrl(z, tx, ty, r.EsriKey), ".tile", ct);
                            if (ImageCodec.IsImage(d)) tiles.Add((d, (tx - tx0) * 256.0, (ty - ty0) * 256.0, 256, 256));
                        }
                        catch (OperationCanceledException) { throw; }
                        catch { }
                    }
                int W = (tx1 - tx0 + 1) * 256, H = (ty1 - ty0 + 1) * 256;
                var img = ImageCodec.Compose(W, H, tiles, jpeg: true);
                var (la0, lo0) = Crs.TileCorner(z, tx0, ty0); var (la1, lo1) = Crs.TileCorner(z, tx1 + 1, ty0); var (la2, lo2) = Crs.TileCorner(z, tx0, ty1 + 1);
                var a = Crs.ToUtm(r.Zone, la0, lo0); var b = Crs.ToUtm(r.Zone, la1, lo1); var c = Crs.ToUtm(r.Zone, la2, lo2);
                string path = basePath + "_fondo.jpg";
                await File.WriteAllBytesAsync(path, img, ct);
                await File.WriteAllTextAsync(basePath + "_fondo.jgw", DxfExporter.WorldFile(W, H, T(a.E, a.N), T(b.E, b.N), T(c.E, c.N)), ct);
                files.Add(path);
                immagini.Add(new DxfImmagine(src.IsFoto ? DxfExporter.LayerFoto : "FONDO_MAPPA", Path.GetFileName(path), W, H,
                    new PointD(a.E, a.N), new PointD(b.E, b.N), new PointD(c.E, c.N), false));
            }
        }

        if (r.IncludiVestizioni)
        {
            progress.Report("Preparo le vestizioni per il DXF…");
            double gv = Math.Clamp(g, 0.05, 1.2);
            var parts = await VestizioniRawAsync(r.Zone, r.Extent, gv, ct);
            int W = (int)Math.Round(r.Extent.Width / gv), H = (int)Math.Round(r.Extent.Height / gv);
            var img = ImageCodec.Compose(W, H, parts.Select(p => (p.Data, (p.Box.MinX - r.Extent.MinX) / gv, (r.Extent.MaxY - p.Box.MaxY) / gv, p.Box.Width / gv, p.Box.Height / gv)), jpeg: false);
            string path = basePath + "_vestizioni.png";
            await File.WriteAllBytesAsync(path, img, ct);
            await File.WriteAllTextAsync(basePath + "_vestizioni.pgw",
                DxfExporter.WorldFile(W, H, T(r.Extent.MinX, r.Extent.MaxY), T(r.Extent.MaxX, r.Extent.MaxY), T(r.Extent.MinX, r.Extent.MinY)), ct);
            files.Add(path);
            immagini.Add(new DxfImmagine(DxfExporter.LayerMappa, Path.GetFileName(path), W, H,
                new PointD(r.Extent.MinX, r.Extent.MaxY), new PointD(r.Extent.MaxX, r.Extent.MaxY), new PointD(r.Extent.MinX, r.Extent.MinY), true));
        }
        return new DxfImageResult(files, note, immagini);
    }

    private static async Task<List<(BBox Box, byte[] Data)>> WmsRawAsync(ImagerySource src, int zone, BBox ext, double g, CancellationToken ct)
    {
        var tasks = Chunks(ext, Math.Max(g, 0.1)).Select(c => Task.Run(async () =>
        {
            string url = MapControl.WmsFondoUrl(src, zone, c.Box, c.W, c.H, out _);
            var data = await AppServices.Http.GetCachedAsync(url, ".img", ct);
            return (c.Box, data);
        }, ct)).ToList();
        return (await Task.WhenAll(tasks)).Where(x => ImageCodec.IsImage(x.data)).Select(x => (x.Box, x.data)).ToList();
    }

    /// <summary>Nome file suggerito, es. "Capri_Fg7_p100_1-500".</summary>
    public static string NomeSuggerito(IReadOnlyList<CadFeature> sel, int scala)
    {
        string s;
        if (sel.Count == 0) s = "estratto";
        else
        {
            var f = sel[0];
            var nome = AppServices.Comuni.ByCode(f.Ref?.CodiceComune ?? "")?.Nome ?? f.AdministrativeUnit;
            s = $"{nome}_Fg{f.Ref?.FoglioLabel}_p{f.Label}" + (sel.Count > 1 ? $"_e_altre{sel.Count - 1}" : "");
        }
        s = string.Concat(s.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) || ch == ' ' ? '_' : ch));
        return $"{s}_1-{scala.ToString(CultureInfo.InvariantCulture)}";
    }
}
