using System.Globalization;
using CadastralMap.Core.Config;
using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Export;

/// <summary>Esporta il modello in un PDF in scala: 1 mm sulla carta = Scala/1000 metri.</summary>
public static class PdfExporter
{
    private const double PtPerMm = 72.0 / 25.4;

    public static void Export(ExportModel m, Stream output) => Export(new[] { m }, output);

    /// <summary>Più tavole nello stesso PDF, una per pagina (ognuna con la sua misura).</summary>
    public static void Export(IReadOnlyList<ExportModel> tavole, Stream output)
    {
        PdfWriter? pdf = null;
        foreach (var m in tavole)
        {
            double wPt = m.PaperWidthMm * PtPerMm, hPt = m.PaperHeightMm * PtPerMm;
            if (Math.Max(wPt, hPt) > 14400.0001) throw new InvalidOperationException("Il foglio supera il limite del formato PDF (508 cm).");
            if (pdf == null) pdf = new PdfWriter(wPt, hPt) { Title = "Estratto cartografico catastale" };
            else pdf.NuovaPagina(wPt, hPt);
            Disegna(pdf, m);
        }
        pdf?.WriteTo(output);
    }

    private static void Disegna(PdfWriter pdf, ExportModel m)
    {
        double wPt = m.PaperWidthMm * PtPerMm, hPt = m.PaperHeightMm * PtPerMm;
        var st = m.Stili;
        double k = 1000.0 / m.Scala * PtPerMm; // punti per metro reale
        (double X, double Y) P(PointD p) => ((p.X - m.Extent.MinX) * k, (p.Y - m.Extent.MinY) * k);
        (double X, double Y) PE(double e, double n) => ((e - m.Extent.MinX) * k, (n - m.Extent.MinY) * k);

        // ritaglio sulla pagina
        pdf.Save();
        pdf.Rect(0, 0, wPt, hPt); pdf.Clip();

        // ---- Fondo
        if (m.Fondo.Count > 0)
        {
            var l = pdf.Layer("Fondo");
            pdf.BeginLayer(l);
            if (st.Fondo.TrasparenzaPercento > 0) { pdf.Save(); pdf.SetGState(pdf.Opacity(1 - st.Fondo.TrasparenzaPercento / 100.0, 1)); }
            foreach (var img in m.Fondo) DrawPlaced(pdf, img, P);
            if (st.Fondo.TrasparenzaPercento > 0) pdf.Restore();
            pdf.EndLayer();
        }
        // ---- Originali d'impianto
        if (m.Originali.Count > 0)
        {
            var l = pdf.Layer("Originali d'impianto");
            pdf.BeginLayer(l);
            pdf.Save(); pdf.SetGState(pdf.Opacity(Math.Clamp(m.OpacitaOriginali, 0.05, 1), 1));
            foreach (var img in m.Originali) DrawPlaced(pdf, img, P);
            pdf.Restore();
            pdf.EndLayer();
        }
        // ---- Vestizioni
        if (m.Vestizioni.Count > 0)
        {
            var l = pdf.Layer("Vestizioni");
            pdf.BeginLayer(l);
            if (st.Vestizioni.TrasparenzaPercento > 0) { pdf.Save(); pdf.SetGState(pdf.Opacity(1 - st.Vestizioni.TrasparenzaPercento / 100.0, 1)); }
            foreach (var img in m.Vestizioni) DrawPlaced(pdf, img, P);
            if (st.Vestizioni.TrasparenzaPercento > 0) pdf.Restore();
            pdf.EndLayer();
        }

        // ---- Selezione (riempimento semitrasparente + contorno)
        var sel = m.Particelle.Where(p => p.Selezionata).ToList();
        if (sel.Count > 0)
        {
            var l = pdf.Layer("Selezione");
            pdf.BeginLayer(l);
            pdf.Save();
            pdf.SetGState(pdf.Opacity(1 - st.Selezione.TrasparenzaPercento / 100.0, 1));
            pdf.FillColor(st.Selezione.Colore);
            foreach (var p in sel) foreach (var poly in p.Polygons) { PolyPath(pdf, poly, P); }
            pdf.Fill();
            pdf.Restore();
            pdf.Save();
            Stroke(pdf, st.Selezione);
            foreach (var p in sel) foreach (var poly in p.Polygons) PolyPath(pdf, poly, P);
            pdf.Stroke();
            pdf.Restore();
            pdf.EndLayer();
        }

        // ---- Particelle
        if (m.Particelle.Count > 0)
        {
            var l = pdf.Layer("Particelle");
            pdf.BeginLayer(l);
            pdf.Save();
            Stroke(pdf, st.Particelle);
            foreach (var p in m.Particelle) foreach (var poly in p.Polygons) PolyPath(pdf, poly, P);
            pdf.Stroke();
            pdf.Restore();
            pdf.EndLayer();
        }

        // ---- Foglio
        if (m.Fogli.Count > 0)
        {
            var l = pdf.Layer("Foglio");
            pdf.BeginLayer(l);
            pdf.Save();
            Stroke(pdf, st.Foglio);
            foreach (var f in m.Fogli) foreach (var poly in f.Polygons) PolyPath(pdf, poly, P);
            pdf.Stroke();
            pdf.Restore();
            pdf.EndLayer();
        }

        // ---- Numeri di particella
        if (m.MostraNumeri && m.Particelle.Count > 0)
        {
            var l = pdf.Layer("Numeri");
            pdf.BeginLayer(l);
            var font = FontName(st.Numeri.Font);
            var fr = pdf.Font(font);
            double size = st.Numeri.AltezzaTestoMm * PtPerMm / 0.72; // altezza maiuscole ≈ 0,72 del corpo
            pdf.Save();
            pdf.FillColor(st.Numeri.Colore);
            foreach (var p in m.Particelle)
            {
                if (p.Label.Length == 0) continue;
                var main = p.Polygons.OrderByDescending(x => x.Area()).First();
                var lp = main.LabelPoint();
                var (x, y) = P(lp);
                if (x < -50 || y < -50 || x > wPt + 50 || y > hPt + 50) continue;
                pdf.Text(fr, font, size, x, y - size * 0.36, p.Label, 1);
            }
            pdf.Restore();
            pdf.EndLayer();
        }

        // ---- Crocette con coordinate UTM
        if (m.MostraCrocette)
        {
            var l = pdf.Layer("Crocette");
            pdf.BeginLayer(l);
            double step = st.PassoCrocetteM > 0 ? st.PassoCrocetteM : PaperSize.PassoCrocette(m.Scala);
            double arm = 2.5 * PtPerMm;
            var font = FontName(st.Crocette.Font);
            var fr = pdf.Font(font);
            double size = st.Crocette.AltezzaTestoMm * PtPerMm / 0.72;
            pdf.Save();
            Stroke(pdf, st.Crocette, noDash: true);
            pdf.FillColor(st.Crocette.Colore);
            double e0 = Math.Ceiling(m.Extent.MinX / step) * step, n0 = Math.Ceiling(m.Extent.MinY / step) * step;
            int count = 0;
            for (double e = e0; e <= m.Extent.MaxX && count < 20000; e += step)
                for (double n = n0; n <= m.Extent.MaxY && count < 20000; n += step, count++)
                {
                    var (x, y) = PE(e, n);
                    pdf.MoveTo(x - arm, y); pdf.LineTo(x + arm, y);
                    pdf.MoveTo(x, y - arm); pdf.LineTo(x, y + arm);
                }
            pdf.Stroke();
            string fmt(double v) => v.ToString("#,##0.##", CultureInfo.GetCultureInfo("it-IT"));
            for (double e = e0; e <= m.Extent.MaxX; e += step)
            {
                var (x, _) = PE(e, 0);
                pdf.Text(fr, font, size, x + 1, 2 * PtPerMm, "E " + fmt(e), 0, 90);
            }
            for (double n = n0; n <= m.Extent.MaxY; n += step)
            {
                var (_, y) = PE(0, n);
                pdf.Text(fr, font, size, 2 * PtPerMm, y + 1, "N " + fmt(n), 0);
            }
            pdf.Restore();
            pdf.EndLayer();
        }

        // ---- Frazionamento
        if (m.Frazionamento.Count > 0 || m.FrazionamentoTesti.Count > 0)
        {
            var l = pdf.Layer("Frazionamento");
            pdf.BeginLayer(l);
            pdf.Save();
            pdf.StrokeColor("#D01030"); pdf.LineWidth(0.35 * PtPerMm); pdf.NoDash();
            foreach (var (a, b) in m.Frazionamento) { var pa = P(a); var pb = P(b); pdf.MoveTo(pa.X, pa.Y); pdf.LineTo(pb.X, pb.Y); pdf.Stroke(); }
            string fr = pdf.Font("Helvetica-Bold");
            double sz = 2.5 * PtPerMm / 0.72;
            foreach (var (pos, t) in m.FrazionamentoTesti)
            {
                var pp = P(pos); double tw = PdfWriter.TextWidth("Helvetica-Bold", t, sz);
                pdf.Save(); pdf.SetGState(pdf.Opacity(0.8, 1)); pdf.FillColor("#FFFFFF");
                pdf.Rect(pp.X - tw / 2 - 2, pp.Y - sz * 0.45, tw + 4, sz * 1.25); pdf.Fill(); pdf.Restore();
                pdf.FillColor("#D01030");
                pdf.Text(fr, "Helvetica-Bold", sz, pp.X - tw / 2, pp.Y - sz * 0.3, t);
            }
            pdf.Restore();
            pdf.EndLayer();
        }

        // ---- Misure
        if (m.Misure.Count > 0)
        {
            var l = pdf.Layer("Misure");
            pdf.BeginLayer(l);
            pdf.Save();
            pdf.StrokeColor("#E06000"); pdf.LineWidth(0.3 * PtPerMm); pdf.NoDash();
            string fm = pdf.Font("Helvetica-Bold");
            double szm = 2.2 * PtPerMm / 0.72;
            foreach (var (punti, area, testo) in m.Misure)
            {
                if (punti.Count < 2) continue;
                var p0 = P(punti[0]); pdf.MoveTo(p0.X, p0.Y);
                foreach (var q in punti.Skip(1)) { var pq = P(q); pdf.LineTo(pq.X, pq.Y); }
                if (area) pdf.LineTo(p0.X, p0.Y);
                pdf.Stroke();
                var pl = P(punti[^1]);
                (double X, double Y) pos = area ? (punti.Average(q => P(q).X), punti.Average(q => P(q).Y)) : (pl.X, pl.Y);
                double tw = PdfWriter.TextWidth("Helvetica-Bold", testo, szm);
                pdf.Save(); pdf.SetGState(pdf.Opacity(0.85, 1)); pdf.FillColor("#FFFFFF");
                pdf.Rect(pos.X - tw / 2 - 2, pos.Y - szm * 0.45, tw + 4, szm * 1.25); pdf.Fill(); pdf.Restore();
                pdf.FillColor("#C05000");
                pdf.Text(fm, "Helvetica-Bold", szm, pos.X - tw / 2, pos.Y - szm * 0.3, testo);
            }
            pdf.Restore();
            pdf.EndLayer();
        }

        // ---- Rilievo DXF orientato
        if (m.RilievoLinee.Count > 0 || m.Appoggi.Count > 0)
        {
            var l = pdf.Layer("Rilievo");
            pdf.BeginLayer(l);
            pdf.Save();
            pdf.StrokeColor("#B000B0"); pdf.LineWidth(0.18 * PtPerMm); pdf.NoDash();
            foreach (var (pts, chiusa) in m.RilievoLinee)
            {
                if (pts.Count < 2) continue;
                var p0 = P(pts[0]); pdf.MoveTo(p0.X, p0.Y);
                foreach (var q in pts.Skip(1)) { var pq = P(q); pdf.LineTo(pq.X, pq.Y); }
                if (chiusa) pdf.ClosePath();
                pdf.Stroke();
            }
            string fr = pdf.Font("Helvetica");
            double sz = 1.6 * PtPerMm / 0.72;
            pdf.FillColor("#900090");
            foreach (var (pos, t) in m.RilievoTesti) { var pp = P(pos); pdf.Text(fr, "Helvetica", sz, pp.X, pp.Y, t); }
            pdf.StrokeColor("#008822"); pdf.LineWidth(0.3 * PtPerMm);
            string fb = pdf.Font("Helvetica-Bold");
            foreach (var (pos, n) in m.Appoggi)
            {
                var pp = P(pos); double r = 1.5 * PtPerMm;
                pdf.Rect(pp.X - r, pp.Y - r, 2 * r, 2 * r); pdf.Stroke();
                pdf.FillColor("#008822"); pdf.Text(fb, "Helvetica-Bold", sz * 1.2, pp.X + r + 1, pp.Y + r, n);
            }
            pdf.Restore();
            pdf.EndLayer();
        }

        // ---- Tabella delle superfici
        if (m.TabellaSuperfici.Count > 1) DrawTabella(pdf, m, wPt, hPt);

        // ---- Barra di scala e Nord
        DrawScalaENord(pdf, m, wPt, hPt);

        // ---- Cartiglio e attribuzioni
        DrawCartiglio(pdf, m, wPt, hPt);

        pdf.Restore();
    }

    /// <summary>Tabella delle superfici in alto a sinistra (in alto a destra se lì c'è il cartiglio), sotto le attribuzioni.</summary>
    private static void DrawTabella(PdfWriter pdf, ExportModel m, double wPt, double hPt)
    {
        var righe = m.TabellaSuperfici;
        int nc = righe.Max(r => r.Length);
        double sz = 2.0 * PtPerMm / 0.72, pad = 1.2 * PtPerMm, rh = sz * 1.45;
        var larg = new double[nc];
        foreach (var r in righe)
            for (int c = 0; c < r.Length; c++)
                larg[c] = Math.Max(larg[c], PdfWriter.TextWidth(c == 0 || r == righe[0] ? "Helvetica-Bold" : "Helvetica", r[c], sz) + 2 * pad);
        double w = larg.Sum(), h = rh * righe.Count + pad;
        double margin = 4 * PtPerMm;
        bool sinistra = !(m.CartiglioAttivo && m.AngoloCartiglio == AngoloCartiglio.AltoSinistra);
        double x0 = sinistra ? margin + 2 : wPt - margin - w - 2 - 12 * PtPerMm, top = hPt - margin - 2;
        var l = pdf.Layer("Tabella superfici");
        pdf.BeginLayer(l);
        pdf.Save();
        pdf.FillColor("#FFFFFF"); pdf.StrokeColor("#000000"); pdf.LineWidth(0.2 * PtPerMm); pdf.NoDash();
        pdf.Rect(x0, top - h, w, h); pdf.FillStroke();
        string fr = pdf.Font("Helvetica"), fb = pdf.Font("Helvetica-Bold");
        pdf.FillColor("#000000");
        for (int i = 0; i < righe.Count; i++)
        {
            double y = top - pad - rh * (i + 1) + sz * 0.35, x = x0;
            for (int c = 0; c < righe[i].Length; c++)
            {
                bool bold = i == 0 || c == 0;
                string t = righe[i][c];
                // numeri allineati a destra
                double tw = PdfWriter.TextWidth(bold ? "Helvetica-Bold" : "Helvetica", t, sz);
                double tx = c > 0 && i > 0 ? x + larg[c] - pad - tw : x + pad;
                pdf.Text(bold ? fb : fr, bold ? "Helvetica-Bold" : "Helvetica", sz, tx, y, t);
                x += larg[c];
            }
            if (i == 0) { pdf.MoveTo(x0, top - pad * 0.5 - rh); pdf.LineTo(x0 + w, top - pad * 0.5 - rh); pdf.Stroke(); }
        }
        pdf.Restore();
        pdf.EndLayer();
    }

    /// <summary>Barra di scala grafica (4 tratti alternati) e freccia del Nord, negli angoli lasciati liberi dal cartiglio.</summary>
    private static void DrawScalaENord(PdfWriter pdf, ExportModel m, double wPt, double hPt)
    {
        if (!m.BarraScala && !m.FrecciaNord) return;
        double margin = 4 * PtPerMm, attrSize = Math.Max(4, 1.6 * PtPerMm / 0.72);
        bool cartBassoDx = m.CartiglioAttivo && m.AngoloCartiglio == AngoloCartiglio.BassoDestra;
        bool cartBassoSx = m.CartiglioAttivo && m.AngoloCartiglio == AngoloCartiglio.BassoSinistra;
        bool cartAltoDx = m.CartiglioAttivo && m.AngoloCartiglio == AngoloCartiglio.AltoDestra;
        var l = pdf.Layer("Scala e Nord");
        pdf.BeginLayer(l);
        string fr = pdf.Font("Helvetica");
        double sz = 2.2 * PtPerMm / 0.72;
        if (m.BarraScala)
        {
            // lunghezza tonda tra 30 e 60 mm sulla carta
            double mPerMm = m.Scala / 1000.0;
            double[] tondi = { 1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000, 5000 };
            double lunM = tondi.FirstOrDefault(t => t / mPerMm >= 30, tondi[^1]);
            double lunPt = lunM / mPerMm * PtPerMm;
            if (lunPt < wPt - 2 * margin - 20)
            {
                double x0 = cartBassoSx ? wPt - margin - lunPt - 10 : margin + 4, y0 = margin + attrSize * 2.2, h = 1.6 * PtPerMm;
                pdf.Save();
                pdf.SetGState(pdf.Opacity(0.8, 1)); pdf.FillColor("#FFFFFF");
                pdf.Rect(x0 - 3, y0 - 3, lunPt + 16, h + sz * 2.6 + 4); pdf.Fill();
                pdf.Restore();
                pdf.Save();
                pdf.StrokeColor("#000000"); pdf.LineWidth(0.2 * PtPerMm); pdf.NoDash();
                for (int i = 0; i < 4; i++)
                {
                    double xi = x0 + lunPt * i / 4;
                    pdf.FillColor(i % 2 == 0 ? "#000000" : "#FFFFFF");
                    pdf.Rect(xi, y0, lunPt / 4, h); pdf.FillStroke();
                }
                pdf.FillColor("#000000");
                double ty = y0 + h + sz * 0.4;
                pdf.Text(fr, "Helvetica", sz, x0 - 1, ty, "0");
                string fine = lunM.ToString("0", CultureInfo.InvariantCulture) + " m";
                pdf.Text(fr, "Helvetica", sz, x0 + lunPt - PdfWriter.TextWidth("Helvetica", fine, sz) / 2, ty, fine);
                pdf.Text(fr, "Helvetica", sz, x0, ty + sz * 1.2, "Scala 1:" + m.Scala.ToString("N0", CultureInfo.GetCultureInfo("it-IT")));
                pdf.Restore();
            }
        }
        if (m.FrecciaNord)
        {
            double hA = 9 * PtPerMm, wA = 4 * PtPerMm;
            double cx = cartAltoDx ? margin + wA : wPt - margin - wA, top = hPt - margin - sz * 1.5;
            pdf.Save();
            pdf.SetGState(pdf.Opacity(0.8, 1)); pdf.FillColor("#FFFFFF");
            pdf.Rect(cx - wA - 2, top - hA - 2, 2 * wA + 4, hA + sz * 1.6 + 4); pdf.Fill();
            pdf.Restore();
            pdf.Save();
            pdf.StrokeColor("#000000"); pdf.LineWidth(0.25 * PtPerMm); pdf.NoDash();
            // metà sinistra piena, metà destra vuota
            pdf.FillColor("#000000");
            pdf.MoveTo(cx, top); pdf.LineTo(cx - wA / 2, top - hA); pdf.LineTo(cx, top - hA * 0.72); pdf.ClosePath(); pdf.FillStroke();
            pdf.FillColor("#FFFFFF");
            pdf.MoveTo(cx, top); pdf.LineTo(cx + wA / 2, top - hA); pdf.LineTo(cx, top - hA * 0.72); pdf.ClosePath(); pdf.FillStroke();
            pdf.FillColor("#000000");
            double sN = sz * 1.3;
            pdf.Text(fr, "Helvetica", sN, cx - PdfWriter.TextWidth("Helvetica", "N", sN) / 2, top + sz * 0.3, "N");
            pdf.Restore();
        }
        pdf.EndLayer();
    }

    private static void DrawPlaced(PdfWriter pdf, PlacedImage img, Func<PointD, (double X, double Y)> P)
    {
        string name = img.IsJpeg ? pdf.AddJpeg(img.Data, img.PixelWidth, img.PixelHeight) : pdf.AddRgba(img.Data, img.PixelWidth, img.PixelHeight);
        var tl = P(img.TopLeft); var tr = P(img.TopRight); var bl = P(img.BottomLeft);
        // lo spazio immagine PDF ha (0,0) in basso a sinistra e (1,1) in alto a destra
        double a = tr.X - tl.X, b = tr.Y - tl.Y;      // asse u (verso destra)
        double c = tl.X - bl.X, d = tl.Y - bl.Y;      // asse v (verso l'alto)
        pdf.DrawImage(name, a, b, c, d, bl.X, bl.Y);
    }

    private static void PolyPath(PdfWriter pdf, Polygon poly, Func<PointD, (double X, double Y)> P)
    {
        foreach (var ring in poly.Rings)
            pdf.Polyline(ring.Select(P).ToList(), true);
    }

    private static void Stroke(PdfWriter pdf, LayerStyle s, bool noDash = false)
    {
        pdf.StrokeColor(s.Colore);
        pdf.LineWidth(Math.Max(0.05, s.SpessoreMm) * PtPerMm);
        pdf.LineJoinRound();
        if (!noDash && s.Linea == TipoLinea.Tratteggiata) pdf.Dash(3 * PtPerMm, 1.5 * PtPerMm); else pdf.NoDash();
    }

    public static string FontName(string f) => f switch
    {
        "Times" or "Times-Roman" or "Times New Roman" => "Times-Roman",
        "Courier" or "Courier New" => "Courier",
        "Helvetica-Bold" => "Helvetica-Bold",
        _ => "Helvetica",
    };

    /// <summary>Riquadro del cartiglio in punti sulla pagina (x, y, larghezza, altezza), null se assente.</summary>
    public static (double X, double Y, double W, double H)? CartiglioBoxPt(ExportModel m)
    {
        if (!m.CartiglioAttivo || m.RigheCartiglio.Count == 0) return null;
        double wPt = m.PaperWidthMm * PtPerMm, hPt = m.PaperHeightMm * PtPerMm;
        var st = m.Stili.Cartiglio;
        string font = FontName(st.Font), bold = font == "Helvetica" ? "Helvetica-Bold" : font;
        double size = Math.Max(4, st.AltezzaTestoMm * PtPerMm / 0.72);
        double margin = 4 * PtPerMm, pad = 2 * PtPerMm, lead = size * 1.25;
        double attrSize = Math.Max(4, 1.6 * PtPerMm / 0.72);
        double maxW = 0;
        for (int i = 0; i < m.RigheCartiglio.Count; i++)
            maxW = Math.Max(maxW, PdfWriter.TextWidth(i == 0 ? bold : font, m.RigheCartiglio[i], size));
        double boxW = Math.Min(maxW + 2 * pad, wPt - 2 * margin);
        double boxH = m.RigheCartiglio.Count * lead + 2 * pad;
        bool right = m.AngoloCartiglio is AngoloCartiglio.BassoDestra or AngoloCartiglio.AltoDestra;
        bool top = m.AngoloCartiglio is AngoloCartiglio.AltoDestra or AngoloCartiglio.AltoSinistra;
        double bx = right ? wPt - margin - boxW : margin;
        double by = top ? hPt - margin - boxH : margin + attrSize * 1.6;
        return (bx, by, boxW, boxH);
    }

    /// <summary>Riquadro del cartiglio in coordinate UTM (per verificare se copre la selezione).</summary>
    public static BBox? CartiglioBoxUtm(ExportModel m)
    {
        var b = CartiglioBoxPt(m);
        if (b == null) return null;
        double mPerPt = m.Scala / 1000.0 / PtPerMm;
        var (x, y, w, h) = b.Value;
        return new BBox(m.Extent.MinX + x * mPerPt, m.Extent.MinY + y * mPerPt, m.Extent.MinX + (x + w) * mPerPt, m.Extent.MinY + (y + h) * mPerPt);
    }

    private static void DrawCartiglio(PdfWriter pdf, ExportModel m, double wPt, double hPt)
    {
        var st = m.Stili.Cartiglio;
        string font = FontName(st.Font), bold = font == "Helvetica" ? "Helvetica-Bold" : font;
        double size = Math.Max(4, st.AltezzaTestoMm * PtPerMm / 0.72);
        double margin = 4 * PtPerMm, pad = 2 * PtPerMm, lead = size * 1.25;
        double attrSize = Math.Max(4, 1.6 * PtPerMm / 0.72);

        var box = CartiglioBoxPt(m);
        bool showBox = box != null;
        double boxW = 0, boxH = 0, bx = 0, by = 0;
        if (showBox)
        {
            (bx, by, boxW, boxH) = box!.Value;
            var l = pdf.Layer("Cartiglio");
            pdf.BeginLayer(l);
            pdf.Save();
            if (m.CartiglioSemitrasparente) pdf.SetGState(pdf.Opacity(0.8, 1));
            pdf.FillColor("#FFFFFF");
            pdf.Rect(bx, by, boxW, boxH); pdf.Fill();
            pdf.Restore();
            pdf.Save();
            pdf.StrokeColor(st.Colore); pdf.LineWidth(Math.Max(0.05, st.SpessoreMm) * PtPerMm); pdf.NoDash();
            pdf.Rect(bx, by, boxW, boxH); pdf.Stroke();
            pdf.FillColor(st.Colore);
            string fr = pdf.Font(font), frb = pdf.Font(bold);
            // ritaglio del testo dentro il riquadro
            pdf.Rect(bx, by, boxW, boxH); pdf.Clip();
            double y = by + boxH - pad - size * 0.8;
            for (int i = 0; i < m.RigheCartiglio.Count; i++, y -= lead)
                pdf.Text(i == 0 ? frb : fr, i == 0 ? bold : font, size, bx + pad, y, m.RigheCartiglio[i]);
            pdf.Restore();
            pdf.EndLayer();
        }

        if (m.Attribuzioni.Count > 0)
        {
            var l = pdf.Layer("Attribuzioni");
            pdf.BeginLayer(l);
            string text = string.Join("  •  ", m.Attribuzioni);
            string fr = pdf.Font("Helvetica");
            double tw = PdfWriter.TextWidth("Helvetica", text, attrSize);
            bool cartiglioBassoSx = showBox && m.AngoloCartiglio == AngoloCartiglio.BassoSinistra;
            double x = cartiglioBassoSx ? wPt - margin - tw : margin;
            double y = margin * 0.5;
            pdf.Save();
            pdf.SetGState(pdf.Opacity(0.75, 1));
            pdf.FillColor("#FFFFFF");
            pdf.Rect(x - 1, y - attrSize * 0.3, tw + 2, attrSize * 1.3); pdf.Fill();
            pdf.Restore();
            pdf.Save();
            pdf.FillColor("#000000");
            pdf.Text(fr, "Helvetica", attrSize, x, y, text);
            pdf.Restore();
            pdf.EndLayer();
        }
    }
}
