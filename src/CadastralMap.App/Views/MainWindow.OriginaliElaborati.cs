using System.Globalization;
using Avalonia.Controls;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Platform.Storage;
using CadastralMap.App.Map;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Geo;

namespace CadastralMap.App.Views;

// Originali d'impianto affiancati: ritaglio sul bordo del foglio e carta trasparente; importazione di un archivio in cartella.
public sealed partial class MainWindow
{
    /// <summary>Immagini elaborate (PNG con trasparenza) per nome della mappa, usate dalla mappa e dalle esportazioni.</summary>
    private readonly Dictionary<string, (string Chiave, string Png, int W, int H)> _oiElaborati = new(StringComparer.OrdinalIgnoreCase);
    private int _oiElaborazione;

    private static string CartellaElaborati => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CADASTRAL-MAP", "oi-elaborati");

    /// <summary>Larghezza massima delle immagini elaborate (come il dettaglio della mappa a video).</summary>
    private const int LarghezzaElaborati = 5000;

    /// <summary>
    /// Prepara in sottofondo le immagini ritagliate e/o con la carta trasparente degli originali posizionati, poi le mette sulla mappa.
    /// Le immagini restano in una cartella di lavoro e vengono rifatte solo se cambiano posizione, bordo o impostazioni.
    /// </summary>
    private async Task ElaboraOriginali()
    {
        int giro = ++_oiElaborazione;
        if (!S.OriginaliRitaglio && !S.OriginaliCartaTrasparente && !S.OriginaliCartaBianca) { _oiElaborati.Clear(); MettiElaboratiSullaMappa(); return; }
        var lista = _oiPosizionati.ToList();
        int zona = _map.View.Zone;
        var fogliPerComune = new Dictionary<string, IReadOnlyList<CadFeature>?>(StringComparer.OrdinalIgnoreCase);
        int fatti = 0;
        foreach (var (o, m) in lista)
        {
            if (giro != _oiElaborazione) return; // nel frattempo è partita un'altra elaborazione
            List<PointD[]>? confine = null;
            string fonteConfine = "";
            if (S.OriginaliRitaglio)
            {
                (confine, fonteConfine) = await ConfineFoglio(o, zona, fogliPerComune);
                if (confine == null && !S.OriginaliCartaTrasparente && !S.OriginaliCartaBianca) { _oiElaborati.Remove(o.NomeMappa); continue; }
            }
            var tl = U(zona, m.TL); var tr = U(zona, m.TR); var bl = U(zona, m.BL);
            string chiave = Chiave(o, tl, tr, bl, confine, S.OriginaliCartaTrasparente, S.OriginaliMargineRitaglio, S.OriginaliCartaBianca);
            if (_oiElaborati.TryGetValue(o.NomeMappa, out var gia) && gia.Chiave == chiave && File.Exists(gia.Png)) continue;
            string png = Path.Combine(CartellaElaborati, $"{o.NomeMappa}_{chiave[..16]}.png");
            try
            {
                _searchStatus.Text = $"Preparo l'originale {o.NomeMappa}{(confine != null ? " ritagliato sul bordo del foglio (" + fonteConfine + ")" : "")}…";
                bool carta = S.OriginaliCartaTrasparente, bianca = S.OriginaliCartaBianca; double margine = S.OriginaliMargineRitaglio;
                var (w, h) = File.Exists(png) ? DimensioniPng(png) : await Task.Run(() => Elabora(o, tl, tr, bl, confine, margine, carta, png, bianca));
                _oiElaborati[o.NomeMappa] = (chiave, png, w, h);
                _oiZoneFuori[o.NomeMappa] = (LeggiZone(png), w, h);
                fatti++;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                CrashLog.Write(ex);
                _oiElaborati.Remove(o.NomeMappa);
            }
        }
        if (giro != _oiElaborazione) return;
        _searchStatus.Text = fatti > 0 ? $"Originali d'impianto preparati: {fatti}." : _searchStatus.Text;
        MettiElaboratiSullaMappa();
        PulisciElaborati();
        await SegnalaSviluppi(lista, fogliPerComune);
    }

    private static PointD U(int zona, (double Lat, double Lon) p) { var (e, n) = Crs.ToUtm(zona, p.Lat, p.Lon); return new PointD(e, n); }

    /// <summary>Sostituisce sulla mappa le immagini degli originali con quelle elaborate, dove ci sono.</summary>
    private void MettiElaboratiSullaMappa()
    {
        _map.Originali = _oiPosizionati.Select(x =>
            _oiElaborati.TryGetValue(x.Oi.NomeMappa, out var el) && File.Exists(el.Png)
                ? new OiSullaMappa { File = el.Png, Nome = x.Map.Nome, W = el.W, H = el.H, TL = x.Map.TL, TR = x.Map.TR, BL = x.Map.BL }
                : x.Map).Concat(SviluppiSullaMappa()).ToList();
        _map.InvalidateVisual();
    }

    /// <summary>Bordo del foglio in UTM: dal CXF caricato (CONFINE), altrimenti dalla mappa attuale dell'Agenzia.</summary>
    private async Task<(List<PointD[]>?, string)> ConfineFoglio(OriginaleImpianto o, int zona, Dictionary<string, IReadOnlyList<CadFeature>?> cache)
    {
        string mappa = o.NomeMappa.Length >= 11 ? o.NomeMappa[..11] : o.NomeMappa;
        var cxf = _cxfGeo.FirstOrDefault(g => string.Equals(g.NomeMappa, mappa, StringComparison.OrdinalIgnoreCase) && g.Confine.Count > 0);
        if (cxf != null)
            return (cxf.Confine.Select(r => r.Select(q => { var (e, n) = Crs.ToUtm(zona, q.Y, q.X); return new PointD(e, n); }).ToArray()).ToList(), "CXF");
        var comune = AppServices.Comuni.ByCode(o.Comune);
        if (comune == null) return (null, "");
        if (!cache.TryGetValue(o.Comune, out var fogli))
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                fogli = await AppServices.Catasto.FogliAsync(comune, cts.Token);
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException or GmlParser.WfsException or IOException or InvalidOperationException)
            {
                fogli = null;
            }
            cache[o.Comune] = fogli;
        }
        var fg = fogli?.FirstOrDefault(f => string.Equals(f.RefText, mappa, StringComparison.OrdinalIgnoreCase));
        if (fg == null) return (null, "");
        return (fg.Polygons.SelectMany(p => p.Rings).Select(r => r.Select(q => { var (e, n) = Crs.ToUtm(zona, q.Y, q.X); return new PointD(e, n); }).ToArray()).ToList(), "mappa attuale");
    }

    private static string Chiave(OriginaleImpianto o, PointD tl, PointD tr, PointD bl, List<PointD[]>? confine, bool carta, double margine, bool bianca)
    {
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        sb.Append("v2|").Append(bianca).Append('|').Append(o.FileImmagine).Append('|').Append(File.GetLastWriteTimeUtc(o.FileImmagine).Ticks).Append('|').Append(carta).Append('|').Append(margine.ToString(ci));
        foreach (var p in new[] { tl, tr, bl }) sb.Append('|').Append(p.X.ToString("0.00", ci)).Append(',').Append(p.Y.ToString("0.00", ci));
        if (confine != null)
            foreach (var r in confine) { sb.Append('#').Append(r.Length); foreach (var p in r) sb.Append(';').Append(p.X.ToString("0.0", ci)).Append(',').Append(p.Y.ToString("0.0", ci)); }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    private static (int W, int H) DimensioniPng(string png)
    {
        using var codec = SkiaSharp.SKCodec.Create(png) ?? throw new InvalidDataException("PNG non leggibile");
        return (codec.Info.Width, codec.Info.Height);
    }

    /// <summary>Ritaglia (maschera sul bordo del foglio allargato del margine) e/o rende trasparente la carta; salva in PNG.</summary>
    private static (int W, int H) Elabora(OriginaleImpianto o, PointD tl, PointD tr, PointD bl, List<PointD[]>? confine, double margine, bool carta, string png, bool bianca)
    {
        using var codec = SkiaSharp.SKCodec.Create(o.FileImmagine) ?? throw new InvalidDataException("Immagine non leggibile: " + Path.GetFileName(o.FileImmagine));
        float fattore = (float)Math.Min(1.0, (double)LarghezzaElaborati / Math.Max(1, o.Larghezza));
        var dim = codec.GetScaledDimensions(fattore);
        var info = new SkiaSharp.SKImageInfo(dim.Width, dim.Height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        using var bmp = new SkiaSharp.SKBitmap(info);
        var res = codec.GetPixels(info, bmp.GetPixels());
        if (res is not (SkiaSharp.SKCodecResult.Success or SkiaSharp.SKCodecResult.IncompleteInput)) throw new InvalidDataException("Immagine non leggibile: " + res);
        byte[] rgba = bmp.Bytes;

        byte[]? maschera = null;
        if (confine != null)
        {
            var inPixel = ElaborazioneOi.UtmInPixel(tl, tr, bl, dim.Width, dim.Height);
            double metriPixel = Math.Sqrt((tr.X - tl.X) * (tr.X - tl.X) + (tr.Y - tl.Y) * (tr.Y - tl.Y)) / dim.Width;
            var mi = new SkiaSharp.SKImageInfo(dim.Width, dim.Height, SkiaSharp.SKColorType.Alpha8, SkiaSharp.SKAlphaType.Premul);
            using var mb = new SkiaSharp.SKBitmap(mi);
            using (var canvas = new SkiaSharp.SKCanvas(mb))
            using (var path = new SkiaSharp.SKPath { FillType = SkiaSharp.SKPathFillType.EvenOdd })
            using (var paint = new SkiaSharp.SKPaint
                   {
                       Color = SkiaSharp.SKColors.White, IsAntialias = true, Style = SkiaSharp.SKPaintStyle.StrokeAndFill,
                       StrokeWidth = (float)Math.Max(0, 2 * margine / Math.Max(1e-6, metriPixel)), StrokeJoin = SkiaSharp.SKStrokeJoin.Round,
                   })
            {
                canvas.Clear(SkiaSharp.SKColors.Transparent);
                foreach (var r in confine.Where(r => r.Length >= 3))
                {
                    var p0 = inPixel(r[0]);
                    path.MoveTo((float)p0.X, (float)p0.Y);
                    for (int i = 1; i < r.Length; i++) { var p = inPixel(r[i]); path.LineTo((float)p.X, (float)p.Y); }
                    path.Close();
                }
                canvas.DrawPath(path, paint);
            }
            maschera = mb.Bytes;
            if (maschera.Length != dim.Width * dim.Height) maschera = null; // righe con riempimento: maschera non usabile
        }
        // zone disegnate fuori dal bordo del foglio (sviluppi, tabelle): salvate accanto all'immagine
        var zone = maschera != null ? ElaborazioneOi.ZoneFuoriFoglio(rgba, maschera, dim.Width, dim.Height) : new List<(int X0, int Y0, int X1, int Y1)>();
        // carta bianca (e carta trasparente): prima via il giallo del foglio, poi trasparenti solo i pixel quasi bianchi,
        // così le campiture rosse dei fabbricati restano piene
        if (bianca || carta) { ElaborazioneOi.SbiancaCarta(rgba, dim.Width, dim.Height); ElaborazioneOi.AlfaDaBianco(rgba, maschera, carta); }
        else ElaborazioneOi.ApplicaAlfa(rgba, maschera, false);
        Directory.CreateDirectory(Path.GetDirectoryName(png)!);
        File.WriteAllLines(png + ".zone", zone.Select(z => $"{z.X0};{z.Y0};{z.X1};{z.Y1}"));
        using var img = SkiaSharp.SKImage.FromPixelCopy(info, rgba, info.RowBytes);
        using var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        // nome temporaneo unico: due elaborazioni dello stesso foglio possono sovrapporsi
        string tmp = png + "." + Guid.NewGuid().ToString("N")[..8] + ".part";
        try
        {
            using (var fs = File.Create(tmp)) data.SaveTo(fs);
            File.Move(tmp, png, overwrite: true);
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } }
        return (dim.Width, dim.Height);
    }

    /// <summary>Zone fuori dal foglio trovate nell'immagine elaborata (pixel), con le dimensioni dell'immagine.</summary>
    private readonly Dictionary<string, (List<(int X0, int Y0, int X1, int Y1)> Zone, int W, int H)> _oiZoneFuori = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _sviluppiSegnalati = new(StringComparer.OrdinalIgnoreCase);

    private static List<(int X0, int Y0, int X1, int Y1)> LeggiZone(string png)
    {
        var l = new List<(int, int, int, int)>();
        try
        {
            if (!File.Exists(png + ".zone")) return l;
            foreach (var r in File.ReadAllLines(png + ".zone"))
            {
                var p = r.Split(';');
                if (p.Length == 4 && int.TryParse(p[0], out var a) && int.TryParse(p[1], out var b) && int.TryParse(p[2], out var c) && int.TryParse(p[3], out var d)) l.Add((a, b, c, d));
            }
        }
        catch (IOException) { }
        return l;
    }

    /// <summary>
    /// Segnala gli sviluppi: fogli che nella mappa attuale hanno uno sviluppo (es. 1_Z) e zone dell'originale disegnate fuori dal
    /// bordo del foglio, di solito il riquadro dello sviluppo a scala diversa. Le zone sono segnate in arancio sulla mappa.
    /// Ogni foglio viene segnalato una volta per sessione.
    /// </summary>
    private async Task SegnalaSviluppi(List<(OriginaleImpianto Oi, OiSullaMappa Map)> lista, Dictionary<string, IReadOnlyList<CadFeature>?> fogliPerComune)
    {
        var righe = new List<string>();
        var segni = new List<MapControl.LineaEvidenza>();
        var arancio = Avalonia.Media.Color.FromRgb(0xF0, 0x80, 0x00);
        foreach (var (o, m) in lista)
        {
            if (o.Sviluppo != "0") continue; // è già uno sviluppo a sé
            var sviluppi = (fogliPerComune.TryGetValue(o.Comune, out var fg) ? fg : null)?
                .Where(f => f.Ref is { } r && r.Foglio == o.Foglio && r.Sviluppo != "" && (r.Allegato == (o.Allegato == "0" ? "" : o.Allegato)))
                .Select(f => f.Ref!.FoglioLabel).Distinct().ToList() ?? new List<string>();
            (List<(int X0, int Y0, int X1, int Y1)> Zone, int W, int H) zone = (new List<(int X0, int Y0, int X1, int Y1)>(), 0, 0);
            if (_oiZoneFuori.TryGetValue(o.NomeMappa, out var z)) zone = z;
            if (sviluppi.Count == 0 && zone.Zone.Count == 0) continue;
            // riquadri delle zone sulla mappa, dagli spigoli dell'immagine
            if (zone.W > 0)
                foreach (var (x0, y0, x1, y1) in zone.Zone)
                {
                    (double, double) P(double c, double r) => (m.TL.Lat + (m.TR.Lat - m.TL.Lat) * c / zone.W + (m.BL.Lat - m.TL.Lat) * r / zone.H,
                                                              m.TL.Lon + (m.TR.Lon - m.TL.Lon) * c / zone.W + (m.BL.Lon - m.TL.Lon) * r / zone.H);
                    segni.Add(new MapControl.LineaEvidenza(new() { P(x0, y0), P(x1, y0), P(x1, y1), P(x0, y1) }, arancio, 2.2, true, true));
                }
            if (_sviluppiSegnalati.Contains(o.NomeMappa)) continue;
            _sviluppiSegnalati.Add(o.NomeMappa);
            string nome = AppServices.Comuni.ByCode(o.Comune)?.Nome ?? o.Comune;
            righe.Add($"• {nome}, foglio {o.Etichetta}: " +
                (zone.Zone.Count > 0 ? $"{zone.Zone.Count} {(zone.Zone.Count == 1 ? "zona disegnata" : "zone disegnate")} fuori dal bordo del foglio (riquadro arancio)" : "") +
                (zone.Zone.Count > 0 && sviluppi.Count > 0 ? "; " : "") +
                (sviluppi.Count > 0 ? "nella mappa attuale esiste lo sviluppo " + string.Join(", ", sviluppi) : ""));
        }
        _map.Evidenze["sviluppi"] = segni;
        _map.InvalidateVisual();
        if (righe.Count == 0) return;
        var r = await Dialogs.Ask(this, "Sviluppi negli originali d'impianto",
            "Negli originali ci sono probabilmente degli sviluppi:\n" + string.Join("\n", righe) + "\n\n" +
            "Uno sviluppo è una parte del foglio ridisegnata a scala più grande (per esempio 1:1000 su un foglio 1:2000) in un riquadro, " +
            "di solito in uno spazio libero del foglio, come il mare. Non è nella sua posizione reale: non va confrontato con la mappa né usato per riorientare. " +
            "Con «Originali ritagliati sul bordo del foglio» acceso resta fuori dalla mappa.\n\n" +
            "Per rimetterlo al suo posto: «Applica uno sviluppo», poi 2-3 clic su punti riconoscibili dello sviluppo e gli stessi punti sulla mappa attuale " +
            "(si ritrova anche in Impianto → Altri comandi).",
            "Applica uno sviluppo…", "Più tardi");
        if (r == "Applica uno sviluppo…") await ApplicaSviluppo();
    }

    /// <summary>Cancella le immagini elaborate non più usate.</summary>
    private void PulisciElaborati()
    {
        try
        {
            if (!Directory.Exists(CartellaElaborati)) return;
            var usati = new HashSet<string>(_oiElaborati.Values.Select(v => v.Png), StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.GetFiles(CartellaElaborati, "*.png"))
                if (!usati.Contains(f) && File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-30)) File.Delete(f);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Immagine dell'originale per le esportazioni: quella elaborata (PNG con trasparenza) se c'è, altrimenti il JPG.</summary>
    private (string File, int W, int H, bool Png) ImmagineOriginale(OriginaleImpianto o) =>
        _oiElaborati.TryGetValue(o.NomeMappa, out var el) && File.Exists(el.Png) ? (el.Png, el.W, el.H, true) : (o.FileImmagine, o.Larghezza, o.Altezza, false);

    /// <summary>Pixel RGBA non premoltiplicati di un PNG (per il PDF).</summary>
    private static byte[] RgbaDaPng(string png)
    {
        using var codec = SkiaSharp.SKCodec.Create(png) ?? throw new InvalidDataException("PNG non leggibile");
        var info = new SkiaSharp.SKImageInfo(codec.Info.Width, codec.Info.Height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        using var bmp = new SkiaSharp.SKBitmap(info);
        codec.GetPixels(info, bmp.GetPixels());
        return bmp.Bytes;
    }

    /// <summary>
    /// Con gli originali d'impianto visibili sulla mappa, il catasto attuale va sopra a sole linee (facoltativo in rosso):
    /// l'originale fa da fondo e si vede cosa è cambiato. Ricarica l'immagine del catasto solo se il modo cambia.
    /// </summary>
    private void AggiornaModoCatasto()
    {
        bool linee = S.CatastoSoloLineeSuOriginali && S.MostraOriginali && OriginaliInVista();
        bool rosse = linee && S.CatastoLineeRosse;
        var camp = CampituraScelta();
        AggiornaBandaImpianto();
        if (_map.CatastoSoloLinee == linee && _map.LineeCatastoRosse == rosse && _map.CampituraFabbricati == camp) return;
        _map.CatastoSoloLinee = linee;
        _map.LineeCatastoRosse = rosse;
        _map.CampituraFabbricati = camp;
        _map.Refresh();
    }

    /// <summary>Colore delle campiture dei fabbricati attuali sopra gli originali (null = arancio della mappa).</summary>
    private (byte R, byte G, byte B, byte A)? CampituraScelta() => S.CampituraFabbricatiAttuali switch
    {
        "verde" => (0x10, 0xA0, 0x40, 110),
        "viola" => (0x8E, 0x3C, 0xC8, 110),
        "grigio" => (0x50, 0x50, 0x50, 90),
        "nessuna" => (0, 0, 0, 0),
        "arancio" => null,
        _ => (0x1E, 0x7C, 0xE0, 110),
    };

    // ================================================================== mappa d'impianto come fondo

    /// <summary>
    /// Fondo "Mappa d'impianto": niente foto, gli originali d'impianto accesi e pieni come fondo, il catasto di oggi sopra a linee.
    /// Lasciando questo fondo per un altro, gli originali si spengono (si riaccendono dal pannello Strati).
    /// </summary>
    private async Task FondoImpianto(string prima, string ora)
    {
        if (ora == "impianto")
        {
            if (_chkOi.IsChecked != true) _chkOi.IsChecked = true; // accende gli originali e il catasto a linee
            if (_opOi.Value < 100) _opOi.Value = 100;
            if (!S.CatastoSoloLineeSuOriginali) { S.CatastoSoloLineeSuOriginali = true; S.Save(); AggiornaModoCatasto(); }
            if (OriginaliService.Tutti.Count == 0)
            {
                var r = await Dialogs.Ask(this, "Mappa d'impianto",
                    "Per usare la mappa d'impianto come fondo servono gli originali d'impianto del comune: non ce ne sono nell'archivio.\n\n" +
                    "Puoi scaricare un comune già pronto (oggi Capri) oppure caricare i tuoi zip dell'Agenzia.",
                    "Scarica un comune…", "Carica file…", "Più tardi");
                if (r == "Scarica un comune…") await ScaricaComuneOriginali();
                else if (r == "Carica file…") await CaricaFileDialogo();
            }
            else if (_oiSenzaAggancio.Count > 0) await AiutoSenzaAggancio(_oiSenzaAggancio.ToList());
            else if (_oiPosizionati.Count > 0 && !_oiPosizionati.Any(p => Visibile(p.Map)))
                _searchStatus.Text = "Fondo: mappa d'impianto. In questa zona non ci sono originali: spostati sui comuni dell'archivio (Impianto → Archivio per comune).";
        }
        else if (prima == "impianto" && _chkOi.IsChecked == true) _chkOi.IsChecked = false;
    }

    private bool Visibile(OiSullaMappa m)
    {
        var (lat, lon) = _map.View.CenterLatLon;
        double la0 = new[] { m.TL.Lat, m.TR.Lat, m.BL.Lat }.Min(), la1 = new[] { m.TL.Lat, m.TR.Lat, m.BL.Lat }.Max();
        double lo0 = new[] { m.TL.Lon, m.TR.Lon, m.BL.Lon }.Min(), lo1 = new[] { m.TL.Lon, m.TR.Lon, m.BL.Lon }.Max();
        double dLa = la1 - la0, dLo = lo1 - lo0;
        return lat >= la0 - dLa && lat <= la1 + dLa && lon >= lo0 - dLo && lon <= lo1 + dLo;
    }

    /// <summary>Vero se almeno un originale posizionato cade nella parte di mappa visibile.</summary>
    private bool OriginaliInVista()
    {
        if (_oiPosizionati.Count == 0) return false;
        var ext = _map.View.Extent;
        int z = _map.View.Zone;
        foreach (var (_, m) in _oiPosizionati)
        {
            var pts = new[] { m.TL, m.TR, m.BL, (m.TR.Lat + m.BL.Lat - m.TL.Lat, m.TR.Lon + m.BL.Lon - m.TL.Lon) }
                .Select(p => Crs.ToUtm(z, p.Item1, p.Item2)).Select(u => (E: u.Item1, N: u.Item2)).ToList();
            var bb = new BBox(pts.Min(p => p.E), pts.Min(p => p.N), pts.Max(p => p.E), pts.Max(p => p.N));
            if (bb.Intersects(ext)) return true;
        }
        return false;
    }

    /// <summary>
    /// Esce dal confronto con l'impianto in ogni caso: interrompe la presa dei punti, toglie le evidenze, spegne gli originali,
    /// riporta il catasto normale e, se il fondo era la mappa d'impianto, torna alla foto automatica.
    /// </summary>
    private void EsciDalConfronto()
    {
        AnnullaPresa();
        foreach (var k in new[] { "confronto", "riorienta", "sviluppi" }) _map.Evidenze.Remove(k);
        S.MostraOriginali = false;
        S.Save();
        _map.MostraOriginali = false;
        if (_chkOi.IsChecked != false) _chkOi.IsChecked = false;
        if (S.FondoPreferito == "impianto")
        {
            int i = Array.FindIndex(Fondi, f => f.Id == "auto");
            if (i >= 0) _fondoBox.SelectedIndex = i;
        }
        _stratiWin?.Ricarica();
        AggiornaModoCatasto();
        if (_bandaImpianto != null) _bandaImpianto.IsVisible = false;
        _map.InvalidateVisual();
        _searchStatus.Text = "Confronto con l'impianto chiuso. Gli originali si riaccendono dal pannello Strati o da Impianto.";
    }

    // ================================================================== banda del confronto con l'impianto

    private Border? _bandaImpianto;
    private readonly Slider _bandaOpacita = new() { Minimum = 10, Maximum = 100, Width = 120, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
    private readonly Button _bandaInterrompi = new() { Content = "Interrompi", IsVisible = false };
    private bool _bandaCarico;

    /// <summary>
    /// Banda in basso a destra, visibile quando gli originali d'impianto sono sulla mappa: spiega cosa si sta guardando,
    /// regola l'opacità dell'originale, porta ai comandi successivi e permette di uscire dal confronto.
    /// </summary>
    private void AggiornaBandaImpianto()
    {
        // la banda serve finché si studia la sovrapposizione: chiusa con "Va bene, chiudi" ricompare solo durante la presa di punti
        bool attiva = S.MostraOriginali && OriginaliInVista() && (!S.BandaImpiantoChiusa || _presa != null);
        if (_bandaImpianto == null)
        {
            if (!attiva) return;
            var testo = new TextBlock
            {
                TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 520, FontSize = 12,
                Text = "Confronto con l'impianto: sotto c'è l'originale, sopra in rosso il catasto di oggi. Sposta e ingrandisci la mappa: " +
                       "dove le linee coincidono non è cambiato nulla; dove si scostano c'è stata una modifica (frazionamento, nuovo fabbricato) " +
                       "o un diverso allineamento. Se tutto il foglio è spostato, riorientalo su 2-3 punti sicuri.",
            };
            _bandaOpacita.Value = S.OpacitaOriginaliPercento;
            _bandaOpacita.PropertyChanged += (_, e) => { if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty && !_bandaCarico) _opOi.Value = _bandaOpacita.Value; };
            var riorienta = new Button { Content = "Riorienta un foglio…" };
            riorienta.Click += (_, _) => _ = RiorientaOriginale();
            var confronto = new Button { Content = "Confronto automatico…" };
            ToolTip.SetTip(confronto, "Ricalca l'originale e colora i suoi tratti: verdi se coincidono con il catasto di oggi entro 2 m, rossi se si scostano");
            confronto.Click += (_, _) => _ = ConfrontoOriginale();
            var esci = new Button { Content = "Esci dal confronto", FontWeight = Avalonia.Media.FontWeight.SemiBold };
            ToolTip.SetTip(esci, "Nasconde gli originali e riporta il catasto normale (gli originali restano nell'archivio; si riaccendono dal pannello Strati o da Impianto)");
            esci.Click += (_, _) => EsciDalConfronto();
            _bandaInterrompi.Click += (_, _) => { AnnullaPresa(); _searchStatus.Text = "Presa dei punti interrotta."; };
            ToolTip.SetTip(_bandaInterrompi, "Interrompe la presa dei punti in corso (come il tasto Esc)");
            var guida = new Button { Content = "?" };
            guida.Click += (_, _) => new GuidaWindow("Originali d'impianto").Show(this);
            var chiudi = new Button { Content = "Va bene, chiudi" };
            ToolTip.SetTip(chiudi, "Tiene l'originale sotto e il catasto di oggi sopra, e nasconde questa banda (si richiama da Impianto → Altri comandi)");
            chiudi.Click += (_, _) =>
            {
                S.BandaImpiantoChiusa = true; S.Save();
                AggiornaBandaImpianto();
                _searchStatus.Text = "Sovrapposizione accettata: originale sotto, catasto di oggi sopra. La banda del confronto si richiama da Impianto → Altri comandi.";
            };
            var riga1 = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
            riga1.Children.Add(new TextBlock { Text = "Opacità dell'originale", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, FontSize = 12 });
            riga1.Children.Add(_bandaOpacita);
            var riga2 = new WrapPanel { Orientation = Avalonia.Layout.Orientation.Horizontal };
            foreach (var b in new Control[] { chiudi, riorienta, confronto, _bandaInterrompi, guida, esci }) { b.Margin = new Avalonia.Thickness(0, 0, 6, 0); riga2.Children.Add(b); }
            var sp = new StackPanel { Spacing = 6 };
            sp.Children.Add(testo); sp.Children.Add(riga1); sp.Children.Add(riga2);
            _bandaImpianto = new Border
            {
                Child = sp, Padding = new Avalonia.Thickness(10, 8), CornerRadius = new Avalonia.CornerRadius(6),
                Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(0xF0, 0xFF, 0xF8, 0xF0)),
                BorderBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(0xE0, 0x10, 0x10)), BorderThickness = new Avalonia.Thickness(1),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom,
                Margin = new Avalonia.Thickness(12, 12, 12, 40), MaxWidth = 560,
            };
            _mapLayer.Children.Add(_bandaImpianto);
        }
        _bandaImpianto.IsVisible = attiva;
        _bandaCarico = true;
        _bandaOpacita.Value = S.OpacitaOriginaliPercento;
        _bandaCarico = false;
    }

    // ================================================================== archivio in cartella

    /// <summary>Importa tutti gli originali di una cartella e delle sue sottocartelle: zip dell'Agenzia e JPG con il loro JGW.</summary>
    private async Task ImportaCartellaOriginali()
    {
        var cartelle = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Cartella con gli originali d'impianto", AllowMultiple = false });
        var dir = cartelle.FirstOrDefault()?.TryGetLocalPath();
        if (dir == null) return;
        _searchStatus.Text = "Cerco gli originali nella cartella…";
        var file = await Task.Run(() =>
        {
            var l = new List<string>();
            foreach (var f in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                string e = Path.GetExtension(f).ToLowerInvariant();
                if (e == ".zip") l.Add(f);
                else if ((e is ".jpg" or ".jpeg") && (File.Exists(Path.ChangeExtension(f, ".jgw")) || File.Exists(Path.ChangeExtension(f, ".JGW")))) l.Add(f);
            }
            return l;
        });
        _searchStatus.Text = "";
        if (file.Count == 0) { await Dialogs.Info(this, "Originali d'impianto", "Nella cartella non ci sono zip né JPG con il file .jgw."); return; }
        int zip = file.Count(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        if (!await Dialogs.Confirm(this, "Originali d'impianto",
                $"Trovati {zip} zip e {file.Count - zip} JPG con il file .jgw. Gli zip senza originali vengono saltati; quelli con i CXF vengono proposti all'importazione dei CXF. " +
                "Ogni foglio finisce nella cartella del suo comune nell'archivio.", "Importa", "Annulla")) return;
        await ImportaOriginali(file);
    }
}
