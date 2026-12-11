using System.Globalization;
using Avalonia.Platform.Storage;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Export;
using CadastralMap.Core.Geo;

namespace CadastralMap.App.Views;

// Esportazione della zona inquadrata in KMZ per Google Earth.
public partial class MainWindow
{
    private async Task ExportKmz()
    {
        int z = _map.View.Zone;
        var ext = _map.View.Extent;
        double areaKm2 = ext.Width * ext.Height / 1e6;
        bool hanOi = S.MostraOriginali && _map.Originali.Count > 0;
        var sc = await Dialogs.Scelte(this, "Esporta per Google Earth (KMZ)",
            "Della zona inquadrata nella finestra il programma prepara un file KMZ da aprire in Google Earth (o in altri programmi che leggono KML). Cosa mettere:",
            new (string, bool, bool)[]
            {
                ("Particelle (contorni con numero, cliccabili)", areaKm2 <= 6, true),
                ("Particelle selezionate (in rosso)", _sel.Count > 0, _sel.Count > 0),
                ("Fogli (contorni)", true, true),
                ("Mappa catastale come immagine (come a video)", true, true),
                ("Originali d'impianto sulla mappa", hanOi, hanOi),
                ("Punti fiduciali", _pfVisibili.Count > 0, _pfVisibili.Count > 0),
            });
        if (sc is not { } r) return;
        bool[] o = r.Scelte;
        if (!o.Any(x => x)) return;
        string nomeBase = _sel.Count > 0 ? $"{_comune?.Nome ?? "Catasto"} {string.Join(" ", _sel.Take(3).Select(s => s.F.Label))}" : $"{_comune?.Nome ?? "Catasto"} zona";
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Esporta KMZ per Google Earth",
            SuggestedFileName = string.Concat(nomeBase.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '_')).Trim() + ".kmz",
            DefaultExtension = "kmz",
            FileTypeChoices = new[] { new FilePickerFileType("Google Earth (KMZ)") { Patterns = new[] { "*.kmz" } }, new FilePickerFileType("KML senza immagini") { Patterns = new[] { "*.kml" } } },
        });
        var path = file?.TryGetLocalPath();
        if (path == null) return;
        bool soloKml = path.EndsWith(".kml", StringComparison.OrdinalIgnoreCase);
        try
        {
            _searchStatus.Text = "Preparo il file per Google Earth…";
            (double Lat, double Lon) G(double e, double n) => Crs.FromUtm(z, e, n);
            var bl = G(ext.MinX, ext.MinY); var br = G(ext.MaxX, ext.MinY); var tr = G(ext.MaxX, ext.MaxY); var tl = G(ext.MinX, ext.MaxY);
            var lonLat = new BBox(new[] { bl.Lon, br.Lon, tr.Lon, tl.Lon }.Min(), new[] { bl.Lat, br.Lat, tr.Lat, tl.Lat }.Min(),
                                  new[] { bl.Lon, br.Lon, tr.Lon, tl.Lon }.Max(), new[] { bl.Lat, br.Lat, tr.Lat, tl.Lat }.Max());
            List<IReadOnlyList<(double, double)>> Anelli(CadFeature f) =>
                f.Polygons.SelectMany(p => p.Rings).Select(rg => (IReadOnlyList<(double, double)>)rg.Select(q => (q.Y, q.X)).ToList()).ToList();
            var cartelle = new List<KmlExport.CartellaPoligoni>();
            if (o[0])
            {
                _searchStatus.Text = "Scarico le particelle della zona…";
                var parts = await AppServices.Ade.GetFeaturesAsync("CP:CadastralParcel", lonLat, CancellationToken.None);
                cartelle.Add(new("Particelle", "ffd400", 1.5, "ffffff", 0, parts.Where(f => f.Bounds.Intersects(lonLat))
                    .Select(f => new KmlExport.Poligono(f.Label, f.RefText, Anelli(f))).ToList()));
            }
            if (o[1])
                cartelle.Add(new("Particelle selezionate", "ff2020", 3, "ff2020", 0.25, _sel.Select(s => new KmlExport.Poligono(s.F.Label,
                    s.F.RefText + $" – superficie dal disegno {s.AreaM2.ToString("N0", It)} m²", Anelli(s.F))).ToList()));
            if (o[2])
            {
                _searchStatus.Text = "Scarico i fogli della zona…";
                var fogli = await AppServices.Ade.GetFeaturesAsync("CP:CadastralZoning", lonLat, CancellationToken.None);
                cartelle.Add(new("Fogli", "00c0ff", 2.5, "00c0ff", 0, fogli.Select(f => new KmlExport.Poligono("Foglio " + f.Label, f.RefText, Anelli(f))).ToList()));
            }
            var immagini = new List<KmlExport.Immagine>();
            if (o[3] && !soloKml)
            {
                _searchStatus.Text = "Scarico l'immagine della mappa catastale…";
                double k = Math.Min(1, 2048.0 / Math.Max(_map.Bounds.Width, _map.Bounds.Height));
                int w = Math.Max(256, (int)(_map.Bounds.Width * Math.Max(k, 1))), h = Math.Max(256, (int)(_map.Bounds.Height * Math.Max(k, 1)));
                double f2 = Math.Min(1, 2048.0 / Math.Max(w, h)); w = (int)(w * f2); h = (int)(h * f2);
                var data = await AppServices.Http.GetCachedAsync(AdeClient.WmsGetMapUrl(AdeClient.LayersVideo, z, ext, w, h), ".img", CancellationToken.None);
                if (Map.ImageCodec.IsImage(data))
                    immagini.Add(new("Mappa catastale (Agenzia delle Entrate)", "files/catasto.png", data, bl, br, tr, tl, 1, 10));
            }
            if (o[4] && !soloKml)
            {
                int i = 0;
                foreach (var oi in _map.Originali)
                {
                    var a = Crs.ToUtm(z, oi.TL.Lat, oi.TL.Lon); var b = Crs.ToUtm(z, oi.TR.Lat, oi.TR.Lon); var c = Crs.ToUtm(z, oi.BL.Lat, oi.BL.Lon);
                    var box = new BBox(new[] { a.E, b.E, c.E, b.E + c.E - a.E }.Min(), new[] { a.N, b.N, c.N, b.N + c.N - a.N }.Min(),
                                       new[] { a.E, b.E, c.E, b.E + c.E - a.E }.Max(), new[] { a.N, b.N, c.N, b.N + c.N - a.N }.Max());
                    if (!box.Intersects(ext) || !File.Exists(oi.File)) continue;
                    _searchStatus.Text = $"Preparo l'originale {oi.Nome}…";
                    var png = await Task.Run(() => PngRidotto(oi.File, 4096));
                    var obr = Crs.FromUtm(z, b.E + c.E - a.E, b.N + c.N - a.N);
                    immagini.Add(new(oi.Nome, $"files/originale_{i++}.png", png, oi.BL, obr, oi.TR, oi.TL, Math.Clamp(S.OpacitaOriginaliPercento / 100.0, 0.2, 1), 5));
                }
            }
            var fid = new List<KmlExport.Segnaposto>();
            if (o[5])
                foreach (var v in _pfVisibili)
                {
                    double? la = v.Cxf?.Lat ?? v.Taf?.Lat, lo = v.Cxf?.Lon ?? v.Taf?.Lon;
                    if (la == null || lo == null || !lonLat.Contains(lo.Value, la.Value)) continue;
                    fid.Add(new(v.Nome, la.Value, lo.Value, v.Taf != null ? "Dalla TAF" + (v.Cxf != null ? " e dal CXF" : "") : "Dal CXF"));
                }
            var c0 = G((ext.MinX + ext.MaxX) / 2, (ext.MinY + ext.MaxY) / 2);
            string kml = KmlExport.Kml(nomeBase,
                $"Esportato da CADASTRAL-MAP {AppServices.Version} il {DateTime.Now:dd/MM/yyyy HH:mm}. Dati catastali: © Agenzia delle Entrate. " +
                "Le posizioni sono indicative: i dati catastali non sostituiscono un rilievo.",
                cartelle, fid, immagini, (c0.Lat, c0.Lon, Math.Max(ext.Width, ext.Height) * 1.2));
            if (soloKml) await File.WriteAllTextAsync(path, kml, new System.Text.UTF8Encoding(false));
            else await File.WriteAllBytesAsync(path, KmlExport.Kmz(kml, immagini));
            int np = cartelle.Sum(c => c.Poligoni.Count);
            _searchStatus.Text = $"File per Google Earth salvato: {Path.GetFileName(path)} ({np} poligoni, {fid.Count} fiduciali, {immagini.Count} immagini).";
            if (await Dialogs.Confirm(this, "Esporta per Google Earth", $"Salvato {Path.GetFileName(path)}: {np} poligoni, {fid.Count} fiduciali, {immagini.Count} immagini.\n\nAprirlo ora (con Google Earth, se installato)?", "Apri", "Chiudi"))
                Piattaforma.ApriUrl(path);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            CrashLog.Write(ex);
            _searchStatus.Text = "";
            await Dialogs.Info(this, "Esporta per Google Earth", "File non preparato: " + ex.Message);
        }
    }

    /// <summary>PNG ridotto al lato massimo indicato (gli originali sono molto grandi per Google Earth).</summary>
    private static byte[] PngRidotto(string file, int lato)
    {
        using var src = SkiaSharp.SKBitmap.Decode(file) ?? throw new InvalidDataException("Immagine non leggibile: " + Path.GetFileName(file));
        double f = Math.Min(1, (double)lato / Math.Max(src.Width, src.Height));
        using var dst = f < 1 ? src.Resize(new SkiaSharp.SKImageInfo((int)(src.Width * f), (int)(src.Height * f), src.ColorType, src.AlphaType), SkiaSharp.SKFilterQuality.Medium) : src.Copy();
        using var img = SkiaSharp.SKImage.FromBitmap(dst);
        using var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
