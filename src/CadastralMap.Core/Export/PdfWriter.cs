using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace CadastralMap.Core.Export;

/// <summary>
/// Generatore PDF minimale a pagina singola, con livelli (Optional Content Groups) riconosciuti da
/// AutoCAD PDFIMPORT, tracciati vettoriali, testi con font standard e immagini JPEG/RGBA.
/// </summary>
public sealed class PdfWriter
{
    private readonly List<byte[]?> _objects = new() { null }; // indice 0 non usato
    private readonly Dictionary<string, int> _fonts = new();
    private readonly List<(string Name, int Obj)> _ocgs = new();
    private readonly List<(string Name, int Obj)> _images = new();
    private readonly Dictionary<string, (string Name, int Obj)> _gstates = new();
    private readonly StringBuilder _content = new();
    private readonly Dictionary<string, string> _nomiLivelli = new();
    public double WidthPt { get; private set; }
    public double HeightPt { get; private set; }
    private readonly List<(double W, double H, string Content)> _pagine = new();

    /// <summary>Chiude la pagina corrente e ne apre una nuova (risorse in comune: font, immagini, livelli).</summary>
    public void NuovaPagina(double widthPt, double heightPt)
    {
        _pagine.Add((WidthPt, HeightPt, _content.ToString()));
        _content.Clear();
        WidthPt = widthPt; HeightPt = heightPt;
    }
    public string Title { get; set; } = "";

    public PdfWriter(double widthPt, double heightPt)
    {
        WidthPt = widthPt; HeightPt = heightPt;
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string N(double v) => Math.Abs(v) < 1e-9 ? "0" : v.ToString("0.####", Inv);

    private int Reserve() { _objects.Add(null); return _objects.Count - 1; }
    private void Set(int id, string s) => _objects[id] = Encoding.Latin1.GetBytes(s);
    private void Set(int id, byte[] b) => _objects[id] = b;
    private int Add(string s) { int id = Reserve(); Set(id, s); return id; }

    private static byte[] Deflate(byte[] data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(data, 0, data.Length);
        return ms.ToArray();
    }

    private int AddStream(string dict, byte[] data)
    {
        var head = Encoding.Latin1.GetBytes($"<< {dict} /Length {data.Length} >>\nstream\n");
        var tail = Encoding.Latin1.GetBytes("\nendstream");
        var all = new byte[head.Length + data.Length + tail.Length];
        Buffer.BlockCopy(head, 0, all, 0, head.Length);
        Buffer.BlockCopy(data, 0, all, head.Length, data.Length);
        Buffer.BlockCopy(tail, 0, all, head.Length + data.Length, tail.Length);
        int id = Reserve(); Set(id, all); return id;
    }

    // ------------------------------------------------------------------ risorse

    /// <summary>Registra un livello (OCG) e restituisce il nome di risorsa da usare in BeginLayer.</summary>
    public string Layer(string nome)
    {
        // un livello con lo stesso nome vale per tutte le pagine
        if (_nomiLivelli.TryGetValue(nome, out var gia)) return gia;
        int id = Add($"<< /Type /OCG /Name {PdfString(nome)} >>");
        string res = "OC" + (_ocgs.Count + 1);
        _ocgs.Add((res, id));
        _nomiLivelli[nome] = res;
        return res;
    }

    public string Font(string baseFont)
    {
        if (!_fonts.TryGetValue(baseFont, out var id))
        {
            id = Add($"<< /Type /Font /Subtype /Type1 /BaseFont /{baseFont} /Encoding /WinAnsiEncoding >>");
            _fonts[baseFont] = id;
        }
        return "F" + id;
    }

    /// <summary>Stato grafico per l'opacità (0–1) di riempimento e contorno.</summary>
    public string Opacity(double fill, double stroke)
    {
        string key = $"{fill:0.###}_{stroke:0.###}";
        if (!_gstates.TryGetValue(key, out var g))
        {
            int id = Add($"<< /Type /ExtGState /ca {N(fill)} /CA {N(stroke)} >>");
            g = ("GS" + (_gstates.Count + 1), id);
            _gstates[key] = g;
        }
        return g.Name;
    }

    public string AddJpeg(byte[] jpeg, int w, int h)
    {
        bool gray = IsGrayJpeg(jpeg);
        int id = AddStream($"/Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /{(gray ? "DeviceGray" : "DeviceRGB")} /BitsPerComponent 8 /Filter /DCTDecode", jpeg);
        string name = "Im" + (_images.Count + 1);
        _images.Add((name, id));
        return name;
    }

    public string AddRgba(byte[] rgba, int w, int h)
    {
        var rgb = new byte[w * h * 3];
        var alpha = new byte[w * h];
        bool anyAlpha = false;
        for (int i = 0, n = w * h; i < n; i++)
        {
            rgb[3 * i] = rgba[4 * i]; rgb[3 * i + 1] = rgba[4 * i + 1]; rgb[3 * i + 2] = rgba[4 * i + 2];
            alpha[i] = rgba[4 * i + 3];
            if (alpha[i] != 255) anyAlpha = true;
        }
        string smask = "";
        if (anyAlpha)
        {
            int sid = AddStream($"/Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode", Deflate(alpha));
            smask = $" /SMask {sid} 0 R";
        }
        int id = AddStream($"/Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode{smask}", Deflate(rgb));
        string name = "Im" + (_images.Count + 1);
        _images.Add((name, id));
        return name;
    }

    private static bool IsGrayJpeg(byte[] j)
    {
        // cerca il marcatore SOF e legge il numero di componenti
        for (int i = 2; i + 9 < j.Length;)
        {
            if (j[i] != 0xFF) { i++; continue; }
            byte m = j[i + 1];
            if (m is >= 0xC0 and <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC) return j[i + 9] == 1;
            int len = (j[i + 2] << 8) | j[i + 3];
            i += 2 + len;
        }
        return false;
    }

    // ------------------------------------------------------------------ contenuto

    public PdfWriter Raw(string op) { _content.Append(op).Append('\n'); return this; }
    public void BeginLayer(string res) => Raw($"/OC /{res} BDC");
    public void EndLayer() => Raw("EMC");
    public void Save() => Raw("q");
    public void Restore() => Raw("Q");
    public void SetGState(string name) => Raw($"/{name} gs");

    public void StrokeColor(string hex) { var (r, g, b) = Rgb(hex); Raw($"{N(r)} {N(g)} {N(b)} RG"); }
    public void FillColor(string hex) { var (r, g, b) = Rgb(hex); Raw($"{N(r)} {N(g)} {N(b)} rg"); }
    public void LineWidth(double pt) => Raw($"{N(pt)} w");
    public void Dash(double onPt, double offPt) => Raw($"[{N(onPt)} {N(offPt)}] 0 d");
    public void NoDash() => Raw("[] 0 d");
    public void LineJoinRound() => Raw("1 j 1 J");

    public void MoveTo(double x, double y) => Raw($"{N(x)} {N(y)} m");
    public void LineTo(double x, double y) => Raw($"{N(x)} {N(y)} l");
    public void ClosePath() => Raw("h");
    public void Stroke() => Raw("S");
    public void Fill() => Raw("f*");
    public void FillStroke() => Raw("B*");
    public void Rect(double x, double y, double w, double h) => Raw($"{N(x)} {N(y)} {N(w)} {N(h)} re");
    public void Clip() => Raw("W n");

    public void Polyline(IReadOnlyList<(double X, double Y)> pts, bool close)
    {
        if (pts.Count < 2) return;
        var sb = new StringBuilder();
        sb.Append(N(pts[0].X)).Append(' ').Append(N(pts[0].Y)).Append(" m\n");
        for (int i = 1; i < pts.Count; i++) sb.Append(N(pts[i].X)).Append(' ').Append(N(pts[i].Y)).Append(" l\n");
        if (close) sb.Append("h\n");
        _content.Append(sb);
    }

    /// <summary>Disegna un'immagine mappando il quadrato unitario con la matrice affine (a b c d e f).</summary>
    public void DrawImage(string name, double a, double b, double c, double d, double e, double f) =>
        Raw($"q {N(a)} {N(b)} {N(c)} {N(d)} {N(e)} {N(f)} cm /{name} Do Q");

    /// <summary>Testo; align 0 = sinistra, 1 = centro, 2 = destra (larghezza stimata con le metriche Helvetica).</summary>
    public void Text(string fontRes, string baseFont, double sizePt, double x, double y, string text, int align = 0, double angleDeg = 0)
    {
        double w = TextWidth(baseFont, text, sizePt);
        double dx = align == 1 ? -w / 2 : align == 2 ? -w : 0;
        double rad = angleDeg * Math.PI / 180, cos = Math.Cos(rad), sin = Math.Sin(rad);
        double tx = x + dx * cos, ty = y + dx * sin;
        Raw($"BT /{fontRes} {N(sizePt)} Tf {N(cos)} {N(sin)} {N(-sin)} {N(cos)} {N(tx)} {N(ty)} Tm {PdfString(text)} Tj ET");
    }

    // ------------------------------------------------------------------ scrittura

    public void WriteTo(Stream output)
    {
        var pagine = _pagine.Append((WidthPt, HeightPt, _content.ToString())).ToList();
        var contenuti = pagine.Select(p => AddStream("/Filter /FlateDecode", Deflate(Encoding.Latin1.GetBytes(ToWinAnsi(p.Item3))))).ToList();
        var res = new StringBuilder("<< ");
        if (_fonts.Count > 0) res.Append("/Font << ").Append(string.Join(" ", _fonts.Select(f => $"/F{f.Value} {f.Value} 0 R"))).Append(" >> ");
        if (_images.Count > 0) res.Append("/XObject << ").Append(string.Join(" ", _images.Select(i => $"/{i.Name} {i.Obj} 0 R"))).Append(" >> ");
        if (_gstates.Count > 0) res.Append("/ExtGState << ").Append(string.Join(" ", _gstates.Values.Select(g => $"/{g.Name} {g.Obj} 0 R"))).Append(" >> ");
        if (_ocgs.Count > 0) res.Append("/Properties << ").Append(string.Join(" ", _ocgs.Select(o => $"/{o.Name} {o.Obj} 0 R"))).Append(" >> ");
        res.Append(">>");

        int pagesId = Reserve();
        int resId = Add(res.ToString());
        var kids = new List<int>();
        for (int i = 0; i < pagine.Count; i++)
            kids.Add(Add($"<< /Type /Page /Parent {pagesId} 0 R /MediaBox [0 0 {N(pagine[i].Item1)} {N(pagine[i].Item2)}] /Resources {resId} 0 R /Contents {contenuti[i]} 0 R >>"));
        Set(pagesId, $"<< /Type /Pages /Kids [{string.Join(" ", kids.Select(k => $"{k} 0 R"))}] /Count {kids.Count} >>");
        string ocProps = "";
        if (_ocgs.Count > 0)
        {
            string refs = string.Join(" ", _ocgs.Select(o => $"{o.Obj} 0 R"));
            ocProps = $" /OCProperties << /OCGs [{refs}] /D << /Order [{refs}] /ON [{refs}] /BaseState /ON >> >>";
        }
        int catalogId = Add($"<< /Type /Catalog /Pages {pagesId} 0 R{ocProps} >>");
        int infoId = Add($"<< /Producer (CADASTRAL-MAP) /Creator (CADASTRAL-MAP) /Title {PdfString(Title)} /CreationDate (D:{DateTime.Now:yyyyMMddHHmmss}) >>");

        var offsets = new long[_objects.Count];
        void W(string s) { var b = Encoding.Latin1.GetBytes(s); output.Write(b, 0, b.Length); }
        long start = output.Position;
        W("%PDF-1.6\n%âãÏÓ\n");
        for (int i = 1; i < _objects.Count; i++)
        {
            offsets[i] = output.Position - start;
            W($"{i} 0 obj\n");
            var b = _objects[i] ?? Encoding.Latin1.GetBytes("null");
            output.Write(b, 0, b.Length);
            W("\nendobj\n");
        }
        long xref = output.Position - start;
        W($"xref\n0 {_objects.Count}\n0000000000 65535 f \n");
        for (int i = 1; i < _objects.Count; i++) W($"{offsets[i]:D10} 00000 n \n");
        W($"trailer\n<< /Size {_objects.Count} /Root {catalogId} 0 R /Info {infoId} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }

    // ------------------------------------------------------------------ utilità

    public static (double R, double G, double B) Rgb(string hex)
    {
        var h = hex.TrimStart('#');
        if (h.Length == 8) h = h[2..]; // #AARRGGBB
        if (h.Length != 6) return (0, 0, 0);
        return (Convert.ToInt32(h[..2], 16) / 255.0, Convert.ToInt32(h.Substring(2, 2), 16) / 255.0, Convert.ToInt32(h.Substring(4, 2), 16) / 255.0);
    }

    /// <summary>Stringa PDF letterale; i caratteri non WinAnsi diventano "?".</summary>
    public static string PdfString(string s)
    {
        var sb = new StringBuilder("(");
        foreach (char ch in s)
        {
            if (ch is '(' or ')' or '\\') sb.Append('\\').Append(ch);
            else if (ch < 32) sb.Append(' ');
            else sb.Append(ch);
        }
        return sb.Append(')').ToString();
    }

    /// <summary>Converte in byte WinAnsi (Latin-1 per le lettere accentate italiane; trattini e virgolette tipografiche mappati).</summary>
    private static string ToWinAnsi(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char ch in s)
        {
            sb.Append(ch switch
            {
                '–' => '\u0096', '—' => '\u0097', '‘' => '\u0091', '’' => '\u0092', '“' => '\u0093', '”' => '\u0094',
                '€' => '\u0080', '•' => '\u0095', '…' => '\u0085', '×' => '×',
                _ => ch <= 255 ? ch : '?'
            });
        }
        return sb.ToString();
    }

    // larghezze Helvetica (1/1000 em) per i caratteri 32..126
    private static readonly int[] HelvW =
    {
        278,278,355,556,556,889,667,191,333,333,389,584,278,333,278,278,556,556,556,556,556,556,556,556,556,556,278,278,584,584,584,556,
        1015,667,667,722,722,667,611,778,722,278,500,667,556,833,722,778,667,778,722,667,611,722,667,944,667,667,611,278,278,278,469,556,
        333,556,556,500,556,556,278,556,556,222,222,500,222,833,556,556,556,556,333,500,278,556,500,722,500,500,500,334,260,334,584
    };

    public static double TextWidth(string baseFont, string text, double sizePt)
    {
        if (baseFont.StartsWith("Courier", StringComparison.Ordinal)) return text.Length * 0.6 * sizePt;
        double factor = baseFont.StartsWith("Times", StringComparison.Ordinal) ? 0.92 : baseFont.Contains("Bold") ? 1.06 : 1.0;
        double w = 0;
        foreach (char ch in text)
        {
            int c = ch;
            if (c is >= 32 and <= 126) w += HelvW[c - 32];
            else w += 556; // lettere accentate e simboli: come una minuscola media
        }
        return w / 1000.0 * sizePt * factor;
    }
}
