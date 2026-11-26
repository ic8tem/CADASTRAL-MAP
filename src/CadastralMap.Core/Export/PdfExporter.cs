using System.Globalization;
using CadastralMap.Core.Config;
using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Export;

/// <summary>Esporta il modello in un PDF in scala: 1 mm sulla carta = Scala/1000 metri.</summary>
public static class PdfExporter
{
    private const double PtPerMm = 72.0 / 25.4;

    public static void Export(ExportModel m, Stream output)
    {
        double wPt = m.PaperWidthMm * PtPerMm, hPt = m.PaperHeightMm * PtPerMm;
        if (Math.Max(wPt, hPt) > 14400.0001) throw new InvalidOperationException("Il foglio supera il limite del formato PDF (508 cm).");
        var pdf = new PdfWriter(wPt, hPt) { Title = "Estratto cartografico catastale" };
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

        // ---- Cartiglio e attribuzioni
        DrawCartiglio(pdf, m, wPt, hPt);

        pdf.Restore();
        pdf.WriteTo(output);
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
