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
        Path.Combine(CartellaElaborati, $"{sv.NomeMappa}_sv_{sv.X0}_{sv.Y0}_{sv.X1}_{sv.Y1}{(carta ? "_c" : "")}{(AppServices.Settings.OriginaliCartaBianca ? "_b" : "")}.png");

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
        if (carta || AppServices.Settings.OriginaliCartaBianca) { ElaborazioneOi.SbiancaCarta(rgba, info.Width, info.Height); ElaborazioneOi.AlfaDaBianco(rgba, null, carta); }
        else ElaborazioneOi.ApplicaAlfa(rgba, null, false);
        Directory.CreateDirectory(Path.GetDirectoryName(png)!);
        using var img = SkiaSharp.SKImage.FromPixelCopy(info, rgba, info.RowBytes);
        using var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        string tmp = png + "." + Guid.NewGuid().ToString("N")[..8] + ".part";
        using (var fs = File.Create(tmp)) data.SaveTo(fs);
        File.Move(tmp, png, overwrite: true);
    }

    /// <summary>Applica (o toglie) uno sviluppo: scelta del riquadro, punti di appoggio sullo sviluppo e sulla mappa attuale.</summary>
    private async Task ApplicaSviluppo()
    {
        if (_guida != null) { _guida.Activate(); return; }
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
        var sc = voci.Count == 1 ? ((bool[] Scelte, int Voce)?)(Array.Empty<bool>(), 0) : await Dialogs.Scelte(this, "Applica uno sviluppo",
            "Uno sviluppo è una parte del foglio ridisegnata in un riquadro, di solito a scala più grande e in uno spazio libero. " +
            "Scegli il riquadro: poi una procedura guidata, in una finestra accanto alla mappa, cerca dove va confrontando le forme e ti accompagna passo per passo.",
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
        await ProceduraSviluppo(oi, mp, sv, x0, y0, x1, y1);
    }

    private SviluppoGuidaWindow? _guida;

    /// <summary>
    /// Procedura guidata in 4 passi, in una finestra accanto alla mappa: 1) lo sviluppo; 2) ricerca automatica della posizione
    /// confrontando le forme con le particelle di oggi, con la mappa portata sul punto proposto; 3) correzione con punti
    /// presi sull'immagine dello sviluppo e sulla mappa; 4) conferma e salvataggio.
    /// </summary>
    private async Task ProceduraSviluppo(OriginaleImpianto oi, OiSullaMappa mp, SviluppoApplicato sv, int x0, int y0, int x1, int y1)
    {
        int zona = _map.View.Zone;
        int w = x1 - x0, h = y1 - y0;
        string file = FileSviluppo(sv, S.OriginaliCartaTrasparente);
        if (!File.Exists(file))
        {
            _searchStatus.Text = "Preparo il ritaglio dello sviluppo…";
            try { await Task.Run(() => CreaRitaglio(oi.FileImmagine, sv, S.OriginaliCartaTrasparente, file)); }
            catch (Exception ex) { CrashLog.Write(ex); await Dialogs.Info(this, "Sviluppo", "Ritaglio non riuscito: " + ex.Message); return; }
        }
        // posizione sul foglio (dove è disegnato), da cui si parte
        (double, double) Pf(double c, double r) => (mp.TL.Lat + (mp.TR.Lat - mp.TL.Lat) * c / mp.W + (mp.BL.Lat - mp.TL.Lat) * r / mp.H,
                                                    mp.TL.Lon + (mp.TR.Lon - mp.TL.Lon) * c / mp.W + (mp.BL.Lon - mp.TL.Lon) * r / mp.H);
        var (tl0, tr0, bl0) = (Pf(x0, y0), Pf(x1, y0), Pf(x0, y1));
        var sulFoglio = (tl0.Item1, tl0.Item2, tr0.Item1, tr0.Item2, bl0.Item1, bl0.Item2);
        var g = new SviluppoGuidaWindow($"Applica lo sviluppo – {NomeOriginale(oi)}") { WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.Manual };
        g.Position = new Avalonia.PixelPoint(Math.Max(0, Position.X + (int)((Bounds.Width - 540) * RenderScaling)), Position.Y + (int)(90 * RenderScaling));
        _guida = g;
        var candidati = new List<PosizioneSviluppo>();
        var coppie = new List<(double X, double Y, double E, double N)>();
        bool inPunti = false, inAttesaMappa = false, finito = false;
        CancellationTokenSource? cts = null;
        double opacitaPrima = _opOi.Value;
        var it = It;

        (double, double) Lat(double e, double n) => Crs.FromUtm(zona, e, n);
        void Mostra(bool vai)
        {
            _svProvvisorio = sv;
            MettiElaboratiSullaMappa();
            if (!vai) return;
            var a = Crs.ToUtm(zona, sv.TLLat, sv.TLLon); var b = Crs.ToUtm(zona, sv.TRLat, sv.TRLon); var c = Crs.ToUtm(zona, sv.BLLat, sv.BLLon);
            var d = (E: b.E + c.E - a.E, N: b.N + c.N - a.N);
            _map.View.Fit(new BBox(new[] { a.E, b.E, c.E, d.E }.Min(), new[] { a.N, b.N, c.N, d.N }.Min(), new[] { a.E, b.E, c.E, d.E }.Max(), new[] { a.N, b.N, c.N, d.N }.Max()), 0.6);
            _map.Refresh();
        }
        void DaPosizione(PosizioneSviluppo p)
        {
            var (e0, n0) = RiconoscimentoSviluppo.Punto(p, 0, 0); var (e1, n1) = RiconoscimentoSviluppo.Punto(p, w, 0); var (e2, n2) = RiconoscimentoSviluppo.Punto(p, 0, h);
            (sv.TLLat, sv.TLLon) = Lat(e0, n0); (sv.TRLat, sv.TRLon) = Lat(e1, n1); (sv.BLLat, sv.BLLon) = Lat(e2, n2);
        }
        string ScalaSviluppo(double rapporto) => oi.Scala > 0 ? "1:" + (Math.Round(oi.Scala * rapporto / 50) * 50).ToString("N0", it) : $"{rapporto:0.00} della scala del foglio";
        void Chiudi()
        {
            if (finito) return;
            finito = true;
            cts?.Cancel();
            if (inAttesaMappa) AnnullaPresa();
            _svProvvisorio = null;
            _opOi.Value = opacitaPrima;
            MettiElaboratiSullaMappa();
            _guida = null;
            try { g.Close(); } catch { }
        }
        g.Chiusa += Chiudi;
        g.OpacitaCambiata += v => _opOi.Value = Math.Round(v * 100);

        void Passo1()
        {
            inPunti = false; g.Cliccabile(false); g.MostraOpacita(false, 0.8); g.Progresso(null);
            (sv.TLLat, sv.TLLon, sv.TRLat, sv.TRLon, sv.BLLat, sv.BLLon) = sulFoglio;
            Mostra(true);
            g.Passo("Passo 1 di 4", "Questo è lo sviluppo",
                $"Nel foglio {oi.Etichetta} c'è un riquadro disegnato fuori dal bordo del foglio ({w} × {h} pixel): è uno sviluppo, cioè una parte del foglio " +
                "ridisegnata più in grande e messa in uno spazio libero. Qui sotto lo vedi intero; sulla mappa ti ho portato dove è disegnato nel foglio, che NON è il suo posto vero.\n\n" +
                "Puoi lasciare che il programma cerchi da solo dove va (confronta i tratti dello sviluppo con le particelle di oggi e ti porta sul punto trovato), " +
                "oppure posizionarlo tu con 2-3 punti.",
                ("Cerca la posizione da solo", () => _ = Cerca(), true), ("Lo posiziono io con i punti", Punti, false), ("Annulla", Chiudi, false));
        }

        async Task Cerca()
        {
            inPunti = false; g.Cliccabile(false);
            cts = new CancellationTokenSource();
            var ct = cts.Token;
            g.Passo("Passo 2 di 4", "Cerco dove va lo sviluppo",
                "Scarico le particelle attuali del foglio, ricavo i tratti dello sviluppo e li confronto con i lati delle particelle, provando le scale tipiche degli sviluppi " +
                "(metà, due quinti, un terzo, un quarto, un quinto della scala del foglio) e tutte le posizioni nel foglio. Può richiedere un minuto.",
                ("Interrompi", () => cts.Cancel(), false));
            g.Progresso(0);
            try
            {
                var lati = await LatiMappaAttuale(oi, zona, ct);
                if (lati == null || lati.Count == 0) { NonTrovato("La mappa attuale del foglio non è arrivata dall'Agenzia (o il foglio è vuoto)."); return; }
                g.Progresso(5);
                var a = Crs.ToUtm(zona, mp.TL.Lat, mp.TL.Lon); var b = Crs.ToUtm(zona, mp.TR.Lat, mp.TR.Lon); var c = Crs.ToUtm(zona, mp.BL.Lat, mp.BL.Lon);
                var d = (E: b.E + c.E - a.E, N: b.N + c.N - a.N);
                var area = new BBox(new[] { a.E, b.E, c.E, d.E }.Min(), new[] { a.N, b.N, c.N, d.N }.Min(), new[] { a.E, b.E, c.E, d.E }.Max(), new[] { a.N, b.N, c.N, d.N }.Max());
                var lp = lati.Select(l => (l.Item1, l.Item2)).ToList();
                double mppFoglio = Math.Sqrt((b.E - a.E) * (b.E - a.E) + (b.N - a.N) * (b.N - a.N)) / mp.W;
                double rot = Math.Atan2(b.N - a.N, b.E - a.E) * 180 / Math.PI;
                var prog = new Progress<int>(v => g.Progresso(5 + v * 95 / 100));
                candidati = await Task.Run(() =>
                {
                    using var bmp = SkiaSharp.SKBitmap.Decode(file) ?? throw new InvalidDataException("Ritaglio non leggibile.");
                    var info = new SkiaSharp.SKImageInfo(bmp.Width, bmp.Height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
                    using var conv = new SkiaSharp.SKBitmap(info);
                    using (var cv = new SkiaSharp.SKCanvas(conv)) cv.DrawBitmap(bmp, 0, 0);
                    var punti = RiconoscimentoSviluppo.PuntiInchiostro(conv.Bytes, info.Width, info.Height);
                    return RiconoscimentoSviluppo.Cerca(punti, info.Width, info.Height, mppFoglio, rot, lp, area, ct, prog);
                }, ct);
                g.Progresso(null);
                if (candidati.Count == 0 || candidati[0].Coincidenza < 0.12) { NonTrovato("Le forme dello sviluppo non coincidono abbastanza con nessuna zona del foglio."); return; }
                Candidato(0);
            }
            catch (OperationCanceledException) { g.Progresso(null); if (!finito) Passo1(); }
            catch (Exception ex) { CrashLog.Write(ex); g.Progresso(null); NonTrovato("Errore nella ricerca: " + ex.Message); }
        }

        void NonTrovato(string motivo)
        {
            g.Passo("Passo 2 di 4", "Posizione non trovata",
                motivo + "\n\nPuoi posizionare lo sviluppo con 2-3 punti: ti guido io.",
                ("Lo posiziono io con i punti", Punti, true), ("Indietro", Passo1, false), ("Annulla", Chiudi, false));
        }

        void Candidato(int i)
        {
            var p = candidati[i];
            DaPosizione(p);
            Mostra(true);
            g.MostraOpacita(true, _opOi.Value / 100);
            string giudizio = p.Coincidenza >= 0.55 ? "molto probabile" : p.Coincidenza >= 0.35 ? "probabile" : "poco convincente: controlla bene";
            var bott = new List<(string, Action, bool)> { ("Sì, è qui", Conferma, true) };
            if (i + 1 < candidati.Count) bott.Add(($"Prova la proposta {i + 2}", () => Candidato(i + 1), false));
            if (i > 0) bott.Add(("Proposta precedente", () => Candidato(i - 1), false));
            bott.Add(("È vicino: correggo con i punti", Punti, false));
            bott.Add(("Annulla", Chiudi, false));
            g.Passo($"Passo 2 di 4 – proposta {i + 1} di {candidati.Count}", "Controlla sulla mappa",
                $"Ti ho portato sul punto proposto. Il {(p.Coincidenza * 100).ToString("0", it)}% dei tratti dello sviluppo cade entro 1,5 m dalle linee della mappa di oggi " +
                $"(distanza media {p.DistanzaMedia.ToString("0.0", it)} m): posizione {giudizio}.\n" +
                $"Lo sviluppo risulta disegnato a circa {ScalaSviluppo(p.Rapporto)}, ruotato di {(p.RotazioneGradi).ToString("0.0", it)}°.\n\n" +
                "Guarda se strade, fabbricati e confini coincidono; regola la trasparenza qui sotto per confrontare. Puoi spostare e ingrandire la mappa liberamente.",
                bott.ToArray());
        }

        void TestoPunti()
        {
            string elenco = coppie.Count == 0 ? "nessuno" : string.Join(", ", coppie.Select((_, k) => "A" + (k + 1)));
            g.Passo("Passo 3 di 4", "Posiziona con i punti",
                "1. Fai clic QUI SOTTO, sull'immagine dello sviluppo, su un punto ben riconoscibile: uno spigolo di fabbricato o un incrocio di confini.\n" +
                "2. Poi fai clic sullo STESSO punto sulla mappa: il clic si aggancia agli spigoli delle particelle. Se serve, prima sposta la mappa dove sta davvero la zona.\n" +
                "Ripeti per almeno 2 punti, meglio 3 o 4 lontani tra loro e agli angoli dello sviluppo.\n\n" +
                $"Punti presi: {elenco}." + (coppie.Count >= 2 ? " Sulla mappa vedi già lo sviluppo nella posizione che ne risulta." : ""),
                coppie.Count >= 2
                    ? new (string, Action, bool)[] { ("Va bene così", ApplicaPunti, true), ("Togli l'ultimo punto", TogliUltimo, false), ("Indietro", Passo1, false), ("Annulla", Chiudi, false) }
                    : new (string, Action, bool)[] { ("Togli l'ultimo punto", TogliUltimo, false), ("Indietro", Passo1, false), ("Annulla", Chiudi, false) });
            g.Segni(coppie.Select((c, k) => (c.X, c.Y, "A" + (k + 1))));
        }
        void Punti() { inPunti = true; g.Cliccabile(true); g.MostraOpacita(true, _opOi.Value / 100); TestoPunti(); }
        void TogliUltimo() { if (coppie.Count > 0) coppie.RemoveAt(coppie.Count - 1); if (coppie.Count >= 2) DaPunti(); TestoPunti(); }

        Helmert2D? DaPunti()
        {
            var hh = Helmert2D.Stima(coppie.Select(c => (c.X, -c.Y, c.E, c.N)).ToList());
            if (hh == null) return null;
            (double, double) T(double x, double y) { var (e, n) = hh.Applica(x, -y); return Lat(e, n); }
            (sv.TLLat, sv.TLLon) = T(0, 0); (sv.TRLat, sv.TRLon) = T(w, 0); (sv.BLLat, sv.BLLon) = T(0, h);
            Mostra(false);
            return hh;
        }

        g.ImmagineCliccata += async (x, y) =>
        {
            if (!inPunti || inAttesaMappa || finito) return;
            inAttesaMappa = true;
            int n = coppie.Count + 1;
            g.Segni(coppie.Select((c, k) => (c.X, c.Y, "A" + (k + 1))).Append((x, y, "A" + n)));
            g.Testo($"Punto A{n} preso sullo sviluppo. Ora fai clic sullo STESSO punto sulla mappa (si aggancia agli spigoli). Esc per rinunciare a questo punto.");
            var b = await PrendiPunto($"A{n}: fai clic sulla mappa sullo stesso punto scelto sullo sviluppo", true);
            inAttesaMappa = false;
            if (finito) return;
            if (b != null)
            {
                coppie.Add((x, y, b.Value.E, b.Value.N));
                if (coppie.Count >= 2) DaPunti();
            }
            TestoPunti();
        };

        void ApplicaPunti()
        {
            var hh = DaPunti();
            if (hh == null) { g.Testo("I punti non bastano per calcolare la posizione (sono troppo vicini?). Aggiungine uno."); return; }
            string scarti = coppie.Count >= 3 && hh.Scarti.Count > 0 ? $", scarto medio {hh.ScartoQuadraticoMedio.ToString("0.00", it)} m, massimo {hh.Scarti.Max().ToString("0.00", it)} m" : "";
            sv.Nota = $"{coppie.Count} punti di appoggio{scarti}";
            Mostra(true);
            Conferma();
        }

        void Conferma()
        {
            inPunti = false; g.Cliccabile(false);
            var a = Crs.ToUtm(zona, sv.TLLat, sv.TLLon); var b = Crs.ToUtm(zona, sv.TRLat, sv.TRLon);
            double mppSv = Math.Sqrt((b.E - a.E) * (b.E - a.E) + (b.N - a.N) * (b.N - a.N)) / w;
            var am = Crs.ToUtm(zona, mp.TL.Lat, mp.TL.Lon); var bm = Crs.ToUtm(zona, mp.TR.Lat, mp.TR.Lon);
            double mppFoglio = Math.Sqrt((bm.E - am.E) * (bm.E - am.E) + (bm.N - am.N) * (bm.N - am.N)) / mp.W;
            double rap = mppSv / mppFoglio;
            sv.Nota ??= candidati.Count > 0 ? "posizione trovata dal confronto delle forme" : null;
            sv.Nota = (sv.Nota ?? "") + $", scala dello sviluppo circa {ScalaSviluppo(rap)}";
            g.Passo("Passo 4 di 4", "Salvo lo sviluppo in questa posizione?",
                $"Lo sviluppo del foglio {oi.Etichetta} va sopra l'originale, nella posizione che vedi sulla mappa ({sv.Nota.TrimStart(',', ' ')}).\n\n" +
                "Una volta salvato compare sempre sulla mappa insieme all'originale, nel PDF e nel DXF. Si riposiziona o si toglie da Impianto → Altri comandi → Applica uno sviluppo.",
                ("Salva", Salva, true), ("Correggo con i punti", Punti, false), ("Ricomincia", () => { coppie.Clear(); candidati.Clear(); sv.Nota = null; Passo1(); }, false), ("Annulla", Chiudi, false));
        }

        void Salva()
        {
            S.SviluppiApplicati.RemoveAll(s => s.NomeMappa == sv.NomeMappa && s.X0 == sv.X0 && s.Y0 == sv.Y0);
            S.SviluppiApplicati.Add(sv);
            S.Save();
            _searchStatus.Text = $"Sviluppo del foglio {oi.Etichetta} applicato.";
            Chiudi();
        }

        g.Show(this);
        g.Immagine(file);
        Passo1();
    }
}
