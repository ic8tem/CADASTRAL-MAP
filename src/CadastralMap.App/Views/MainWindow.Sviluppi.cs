using System.Globalization;
using CadastralMap.App.Map;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Config;
using CadastralMap.Core.Geo;

namespace CadastralMap.App.Views;

// Sviluppi degli originali d'impianto: il riquadro disegnato fuori dal bordo del foglio (a scala diversa) viene ritagliato
// e rimesso al suo posto sulla mappa con 2 o più punti di appoggio.
public partial class MainWindow
{
    /// <summary>Sviluppo in corso di posizionamento (mostrato anche se non ancora salvato).</summary>
    private SviluppoApplicato? _svProvvisorio;
    private bool _svInPreparazione;

    private static string FileSviluppo(SviluppoApplicato sv, bool carta) =>
        Path.Combine(CartellaElaborati, $"{sv.NomeMappa}_sv_{sv.X0}_{sv.Y0}_{sv.X1}_{sv.Y1}{(carta ? "_c" : "")}.png");

    private static OiSullaMappa ComeImmagine(SviluppoApplicato sv, string file) => new()
    {
        File = file, Nome = sv.NomeMappa + " (sviluppo)", W = sv.X1 - sv.X0, H = sv.Y1 - sv.Y0,
        TL = (sv.TLLat, sv.TLLon), TR = (sv.TRLat, sv.TRLon), BL = (sv.BLLat, sv.BLLon),
    };

    /// <summary>Sviluppi da disegnare: quelli degli originali sulla mappa, con il ritaglio già pronto (gli altri si preparano in sottofondo).</summary>
    private List<OiSullaMappa> SviluppiSullaMappa()
    {
        bool carta = S.OriginaliCartaTrasparente;
        var res = new List<OiSullaMappa>();
        bool mancano = false;
        foreach (var sv in S.SviluppiApplicati.Append(_svProvvisorio).Where(s => s != null).Select(s => s!))
        {
            if (!_oiPosizionati.Any(p => p.Oi.NomeMappa == sv.NomeMappa)) continue;
            string f = FileSviluppo(sv, carta);
            if (File.Exists(f)) res.Add(ComeImmagine(sv, f)); else mancano = true;
        }
        if (mancano && !_svInPreparazione) _ = PreparaSviluppiAsync();
        return res;
    }

    private async Task PreparaSviluppiAsync()
    {
        _svInPreparazione = true;
        bool fatto = false;
        try
        {
            bool carta = S.OriginaliCartaTrasparente;
            foreach (var sv in S.SviluppiApplicati.Append(_svProvvisorio).Where(s => s != null).Select(s => s!).ToList())
            {
                var o = _oiPosizionati.FirstOrDefault(p => p.Oi.NomeMappa == sv.NomeMappa).Oi;
                string f = FileSviluppo(sv, carta);
                if (o == null || File.Exists(f)) continue;
                await Task.Run(() => CreaRitaglio(o.FileImmagine, sv, carta, f));
                fatto = true;
            }
        }
        catch (Exception ex) { CrashLog.Write(ex); }
        finally { _svInPreparazione = false; }
        if (fatto) MettiElaboratiSullaMappa();
    }

    /// <summary>Ritaglia il riquadro dello sviluppo dall'immagine originale e lo salva in PNG (con la carta trasparente se richiesta).</summary>
    private static void CreaRitaglio(string jpg, SviluppoApplicato sv, bool carta, string png)
    {
        using var src = SkiaSharp.SKBitmap.Decode(jpg) ?? throw new InvalidDataException("Immagine non leggibile: " + Path.GetFileName(jpg));
        int x0 = Math.Clamp(sv.X0, 0, src.Width - 1), y0 = Math.Clamp(sv.Y0, 0, src.Height - 1);
        int x1 = Math.Clamp(sv.X1, x0 + 1, src.Width), y1 = Math.Clamp(sv.Y1, y0 + 1, src.Height);
        var info = new SkiaSharp.SKImageInfo(x1 - x0, y1 - y0, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        using var dst = new SkiaSharp.SKBitmap(info);
        using (var c = new SkiaSharp.SKCanvas(dst))
            c.DrawBitmap(src, new SkiaSharp.SKRect(x0, y0, x1, y1), new SkiaSharp.SKRect(0, 0, info.Width, info.Height));
        var rgba = dst.Bytes;
        ElaborazioneOi.ApplicaAlfa(rgba, null, carta);
        Directory.CreateDirectory(Path.GetDirectoryName(png)!);
        using var img = SkiaSharp.SKImage.FromPixelCopy(info, rgba, info.RowBytes);
        using var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        string tmp = png + ".part";
        using (var fs = File.Create(tmp)) data.SaveTo(fs);
        File.Move(tmp, png, overwrite: true);
    }

    /// <summary>Applica (o toglie) uno sviluppo: scelta del riquadro, punti di appoggio sullo sviluppo e sulla mappa attuale.</summary>
    private async Task ApplicaSviluppo()
    {
        var cand = new List<(OriginaleImpianto O, OiSullaMappa M, int X0, int Y0, int X1, int Y1)>();
        foreach (var (o, m) in _oiPosizionati)
        {
            if (!_oiZoneFuori.TryGetValue(o.NomeMappa, out var z) || z.W <= 0 || z.H <= 0) continue;
            double fx = (double)o.Larghezza / z.W, fy = (double)o.Altezza / z.H;
            foreach (var (a, b, c, d) in z.Zone)
                cand.Add((o, m, (int)(a * fx), (int)(b * fy), (int)Math.Ceiling(c * fx), (int)Math.Ceiling(d * fy)));
        }
        var voci = cand.Select(c =>
        {
            bool fatto = S.SviluppiApplicati.Any(s => s.NomeMappa == c.O.NomeMappa && s.X0 == c.X0 && s.Y0 == c.Y0);
            return $"{NomeOriginale(c.O)} – riquadro {c.X1 - c.X0} × {c.Y1 - c.Y0} px{(fatto ? " (già applicato: lo riposizioni)" : "")}";
        }).ToList();
        var applicati = S.SviluppiApplicati.ToList();
        voci.AddRange(applicati.Select(s => $"Togli lo sviluppo applicato di {s.NomeMappa} ({s.X1 - s.X0} × {s.Y1 - s.Y0} px)"));
        if (voci.Count == 0)
        {
            await Dialogs.Info(this, "Sviluppi",
                "Negli originali sulla mappa non è stato riconosciuto nessuno sviluppo. Gli sviluppi si riconoscono quando l'originale ha il bordo del foglio " +
                "(dal CXF o dalla mappa attuale) e il ritaglio sul bordo è acceso: sono le zone contornate in arancio.");
            return;
        }
        var sc = await Dialogs.Scelte(this, "Applica uno sviluppo",
            "Uno sviluppo è una parte del foglio ridisegnata in un riquadro, di solito a scala più grande e in uno spazio libero. " +
            "Scegli il riquadro: poi fai clic su almeno 2 punti riconoscibili dello sviluppo (spigoli di particelle o di fabbricati) e sugli stessi punti della mappa attuale. " +
            "Il riquadro viene spostato, ruotato e scalato al suo posto.",
            Array.Empty<(string, bool, bool)>(), "Riquadro:", voci);
        if (sc is not { Voce: >= 0 } v) return;
        if (v.Voce >= cand.Count)
        {
            var t = applicati[v.Voce - cand.Count];
            S.SviluppiApplicati.Remove(t); S.Save();
            MettiElaboratiSullaMappa();
            _searchStatus.Text = $"Sviluppo di {t.NomeMappa} tolto dalla mappa.";
            return;
        }
        var (oi, mp, x0, y0, x1, y1) = cand[v.Voce];
        var esistente = S.SviluppiApplicati.FirstOrDefault(s => s.NomeMappa == oi.NomeMappa && s.X0 == x0 && s.Y0 == y0);
        (double Lat, double Lon) P(double c, double r) => (mp.TL.Lat + (mp.TR.Lat - mp.TL.Lat) * c / mp.W + (mp.BL.Lat - mp.TL.Lat) * r / mp.H,
                                                           mp.TL.Lon + (mp.TR.Lon - mp.TL.Lon) * c / mp.W + (mp.BL.Lon - mp.TL.Lon) * r / mp.H);
        var sv = esistente != null
            ? new SviluppoApplicato { NomeMappa = oi.NomeMappa, X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, TLLat = esistente.TLLat, TLLon = esistente.TLLon, TRLat = esistente.TRLat, TRLon = esistente.TRLon, BLLat = esistente.BLLat, BLLon = esistente.BLLon }
            : new SviluppoApplicato { NomeMappa = oi.NomeMappa, X0 = x0, Y0 = y0, X1 = x1, Y1 = y1 };
        if (esistente == null)
        {
            (sv.TLLat, sv.TLLon) = P(x0, y0); (sv.TRLat, sv.TRLon) = P(x1, y0); (sv.BLLat, sv.BLLon) = P(x0, y1);
        }
        int zona = _map.View.Zone;
        _svProvvisorio = sv;
        try
        {
            string f = FileSviluppo(sv, S.OriginaliCartaTrasparente);
            if (!File.Exists(f)) { _searchStatus.Text = "Preparo il ritaglio dello sviluppo…"; await Task.Run(() => CreaRitaglio(oi.FileImmagine, sv, S.OriginaliCartaTrasparente, f)); }
            MettiElaboratiSullaMappa();
            var tl = Crs.ToUtm(zona, sv.TLLat, sv.TLLon); var tr = Crs.ToUtm(zona, sv.TRLat, sv.TRLon); var bl = Crs.ToUtm(zona, sv.BLLat, sv.BLLon);
            var br = (E: tr.E + bl.E - tl.E, N: tr.N + bl.N - tl.N);
            _map.View.Fit(new BBox(new[] { tl.E, tr.E, bl.E, br.E }.Min(), new[] { tl.N, tr.N, bl.N, br.N }.Min(), new[] { tl.E, tr.E, bl.E, br.E }.Max(), new[] { tl.N, tr.N, bl.N, br.N }.Max()), 0.6);
            _map.Refresh();

            var coppie = new List<(double E, double N, double Est, double Nord)>();
            for (int k = 1; ; k++)
            {
                var a = await PrendiPunto($"Sviluppo, punto {k}: clic su un punto riconoscibile dello sviluppo (riquadro)", false);
                if (a == null) break;
                if (k == 1 && esistente == null)
                    _searchStatus.Text = "Ora sposta la mappa dove sta davvero lo sviluppo e fai clic sullo stesso punto.";
                var b = await PrendiPunto($"Punto {k}: clic sullo stesso punto nella mappa attuale (si aggancia agli spigoli)", true);
                if (b == null) break;
                coppie.Add((a.Value.E, a.Value.N, b.Value.E, b.Value.N));
                if (coppie.Count < 2) continue;
                var r = await Dialogs.Ask(this, "Applica lo sviluppo",
                    $"Punti di appoggio: {coppie.Count}. Con 2 punti la posizione è esatta su quei punti; con 3 o più il programma calcola anche gli scarti.",
                    "Applica", "Aggiungi un punto", "Annulla");
                if (r == "Applica") break;
                if (r != "Aggiungi un punto") { coppie.Clear(); break; }
            }
            if (coppie.Count < 2) { _searchStatus.Text = "Sviluppo non applicato: servono almeno 2 punti di appoggio."; return; }
            var h = Helmert2D.Stima(coppie);
            if (h == null) { await Dialogs.Info(this, "Sviluppo", "Punti di appoggio non validi (troppo vicini?)."); return; }
            (double, double) Nuovo((double Lat, double Lon) p)
            {
                var (e, n) = Crs.ToUtm(zona, p.Lat, p.Lon);
                var (x, y) = h.Applica(e, n);
                return Crs.FromUtm(zona, x, y);
            }
            (sv.TLLat, sv.TLLon) = Nuovo((sv.TLLat, sv.TLLon)); (sv.TRLat, sv.TRLon) = Nuovo((sv.TRLat, sv.TRLon)); (sv.BLLat, sv.BLLon) = Nuovo((sv.BLLat, sv.BLLon));
            string scarti = coppie.Count >= 3 && h.Scarti.Count > 0
                ? $", scarto medio {h.ScartoQuadraticoMedio.ToString("0.00", It)} m, massimo {h.Scarti.Max().ToString("0.00", It)} m" : "";
            sv.Nota = $"{coppie.Count} punti di appoggio, rapporto di scala {h.Scala.ToString("0.000", It)}{scarti}";
            S.SviluppiApplicati.RemoveAll(s => s.NomeMappa == sv.NomeMappa && s.X0 == sv.X0 && s.Y0 == sv.Y0);
            S.SviluppiApplicati.Add(sv);
            S.Save();
            _searchStatus.Text = $"Sviluppo di {oi.NomeMappa} applicato: {sv.Nota}.";
            double scala = h.Scala > 0 ? 1 / h.Scala : 0;
            await Dialogs.Info(this, "Sviluppo applicato",
                $"Lo sviluppo di {NomeOriginale(oi)} è al suo posto ({sv.Nota}).\n\n" +
                (oi.Scala > 0 && scala > 0 ? $"Rispetto al foglio (1:{oi.Scala.ToString("N0", It)}) lo sviluppo era disegnato a circa 1:{Math.Round(oi.Scala / scala / 50) * 50:N0}.\n\n" : "") +
                "Compare sulla mappa sopra l'originale, nel PDF e nel DXF; si toglie o si riposiziona da Impianto → Altri comandi → Applica uno sviluppo.");
        }
        finally
        {
            _svProvvisorio = null;
            MettiElaboratiSullaMappa();
        }
    }
}
