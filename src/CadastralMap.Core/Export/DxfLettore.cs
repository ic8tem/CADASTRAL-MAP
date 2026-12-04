using System.Globalization;
using System.Text;
using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Export;

/// <summary>
/// Lettura di un DXF di rilievo (formato testo, AutoCAD R12-2018): linee, polilinee (anche con archi), cerchi e archi,
/// punti, testi (quote, nomi dei punti) e blocchi inseriti (esplosi, col punto d'inserimento come punto).
/// Le coordinate restano quelle del file (locali dello strumento, catastali o UTM). I DXF binari e i DWG non sono letti.
/// </summary>
public sealed class DisegnoDxf
{
    public sealed record Linea(string Layer, List<PointD> Punti, bool Chiusa);
    public sealed record Punto(string Layer, PointD P, double Z, string Nome);
    public sealed record Testo(string Layer, PointD P, double Altezza, string Valore, double Rotazione);

    public List<Linea> Linee { get; } = new();
    public List<Punto> Punti { get; } = new();
    public List<Testo> Testi { get; } = new();

    public BBox Ingombro
    {
        get
        {
            var b = BBox.Empty;
            foreach (var l in Linee) foreach (var p in l.Punti) b = b.Union(new BBox(p.X, p.Y, p.X, p.Y));
            foreach (var p in Punti) b = b.Union(new BBox(p.P.X, p.P.Y, p.P.X, p.P.Y));
            return b;
        }
    }

    /// <summary>Vertici agganciabili: vertici delle linee e punti, senza doppioni (entro 1 mm).</summary>
    public List<PointD> Vertici()
    {
        var visti = new HashSet<(long, long)>();
        var res = new List<PointD>();
        void Add(PointD p) { if (visti.Add(((long)Math.Round(p.X * 1000), (long)Math.Round(p.Y * 1000)))) res.Add(p); }
        foreach (var p in Punti) Add(p.P);
        foreach (var l in Linee) foreach (var p in l.Punti) Add(p);
        return res;
    }

    /// <summary>Solo le entità dei layer scelti.</summary>
    public DisegnoDxf Filtra(Func<string, bool> layerTenuto)
    {
        var d = new DisegnoDxf();
        d.Linee.AddRange(Linee.Where(l => layerTenuto(l.Layer)));
        d.Punti.AddRange(Punti.Where(p => layerTenuto(p.Layer)));
        d.Testi.AddRange(Testi.Where(t => layerTenuto(t.Layer)));
        return d;
    }

    /// <summary>Per ogni layer: numero di entità e ingombro.</summary>
    public List<(string Layer, int Entita, BBox Ingombro)> Layer()
    {
        var m = new Dictionary<string, (int N, BBox B)>(StringComparer.OrdinalIgnoreCase);
        void Add(string l, IEnumerable<PointD> pts)
        {
            var b = m.TryGetValue(l, out var v) ? v.B : BBox.Empty;
            foreach (var p in pts) b = b.Union(new BBox(p.X, p.Y, p.X, p.Y));
            m[l] = (v.N + 1, b);
        }
        foreach (var l in Linee) Add(l.Layer, l.Punti);
        foreach (var p in Punti) Add(p.Layer, new[] { p.P });
        foreach (var t in Testi) Add(t.Layer, new[] { t.P });
        return m.Select(kv => (kv.Key, kv.Value.N, kv.Value.B)).OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Layer che sembrano del rilievo: quelli che si sovrappongono all'ingombro del layer con più punti (allargato della metà).
    /// Nei disegni che contengono anche la mappa in un'altra posizione, i layer della mappa restano fuori.
    /// </summary>
    public HashSet<string> LayerDelRilievo()
    {
        var layer = Layer();
        var rif = Punti.GroupBy(p => p.Layer, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
        if (rif == null) return layer.Select(l => l.Layer).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var b = layer.First(l => string.Equals(l.Layer, rif, StringComparison.OrdinalIgnoreCase)).Ingombro;
        double mx = Math.Max(b.Width, 20) * 0.5, my = Math.Max(b.Height, 20) * 0.5;
        var area = new BBox(b.MinX - mx, b.MinY - my, b.MaxX + mx, b.MaxY + my);
        return layer.Where(l => l.Ingombro.Intersects(area)).Select(l => l.Layer).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Punti fiduciali scritti nel disegno (testi "PF24/0020/B696", "PF12/0040"...): posizione del testo agganciata al vertice
    /// o punto più vicino entro <paramref name="raggio"/>, come nei disegni prodotti dai programmi di topografia.
    /// </summary>
    public List<(string Nome, PointD P)> Fiduciali(double raggio = 1.0)
    {
        var rx = new System.Text.RegularExpressions.Regex(@"^PF\s*\d{1,2}\s*/\s*\d{3,4}[0-9A-Z]?(\s*/\s*[A-Z]\d{3})?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var vert = Vertici();
        var res = new List<(string, PointD)>();
        foreach (var t in Testi)
        {
            var v = t.Valore.Trim();
            if (!rx.IsMatch(v)) continue;
            PointD best = t.P; double bd = raggio;
            foreach (var q in vert) { double d = Math.Sqrt(Math.Pow(q.X - t.P.X, 2) + Math.Pow(q.Y - t.P.Y, 2)); if (d < bd) { bd = d; best = q; } }
            if (!res.Any(r => string.Equals(r.Item1, v, StringComparison.OrdinalIgnoreCase))) res.Add((v.ToUpperInvariant().Replace(" ", ""), best));
        }
        return res;
    }

    /// <summary>Lo stesso disegno con tutte le coordinate trasformate.</summary>
    public DisegnoDxf Trasforma(Func<PointD, PointD> f)
    {
        var d = new DisegnoDxf();
        foreach (var l in Linee) d.Linee.Add(l with { Punti = l.Punti.Select(f).ToList() });
        foreach (var p in Punti) d.Punti.Add(p with { P = f(p.P) });
        foreach (var t in Testi) d.Testi.Add(t with { P = f(t.P) });
        return d;
    }
}

public static class DxfLettore
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private sealed class Entita
    {
        public string Tipo = "";
        public List<(int Codice, string Valore)> G = new();
        public string Layer => Val(8) ?? "0";
        public string? Val(int c) { foreach (var (k, v) in G) if (k == c) return v; return null; }
        public double D(int c, double def = 0) => double.TryParse(Val(c), NumberStyles.Float, Inv, out var v) ? v : def;
        public int I(int c, int def = 0) => int.TryParse(Val(c)?.Trim(), out var v) ? v : def;
    }

    private sealed class Blocco { public double Bx, By; public List<Entita> Entita = new(); }

    public static DisegnoDxf Leggi(string path) => Leggi(File.ReadAllBytes(path));

    public static DisegnoDxf Leggi(byte[] dati)
    {
        if (dati.Length > 22 && Encoding.ASCII.GetString(dati, 0, 22) == "AutoCAD Binary DXF\r\n\u001a\0")
            throw new InvalidDataException("DXF binario: salvalo da AutoCAD come DXF di testo (ASCII).");
        if (dati.Length > 6 && Encoding.ASCII.GetString(dati, 0, 4) == "AC10")
            throw new InvalidDataException("È un file DWG: esportalo da AutoCAD come DXF.");
        string testo;
        try { testo = new UTF8Encoding(false, true).GetString(dati); }
        catch (DecoderFallbackException) { testo = Encoding.Latin1.GetString(dati); }
        var righe = testo.Split('\n');
        var coppie = new List<(int, string)>(righe.Length / 2);
        for (int i = 0; i + 1 < righe.Length; i += 2)
        {
            if (!int.TryParse(righe[i].Trim(), out var c)) throw new InvalidDataException($"DXF non valido alla riga {i + 1}.");
            coppie.Add((c, righe[i + 1].TrimEnd('\r')));
        }

        // sezioni BLOCKS ed ENTITIES
        var blocchi = new Dictionary<string, Blocco>(StringComparer.OrdinalIgnoreCase);
        var entita = new List<Entita>();
        string sezione = "";
        Blocco? bloccoCorrente = null; string? nomeBlocco = null;
        Entita? cur = null;
        void Chiudi()
        {
            if (cur == null) return;
            if (sezione == "BLOCKS" && bloccoCorrente != null && cur.Tipo is not ("BLOCK" or "ENDBLK")) bloccoCorrente.Entita.Add(cur);
            else if (sezione == "ENTITIES") entita.Add(cur);
            cur = null;
        }
        for (int i = 0; i < coppie.Count; i++)
        {
            var (c, v) = coppie[i];
            if (c == 0)
            {
                Chiudi();
                string t = v.Trim();
                if (t == "SECTION" && i + 1 < coppie.Count && coppie[i + 1].Item1 == 2) { sezione = coppie[i + 1].Item2.Trim(); i++; continue; }
                if (t == "ENDSEC") { sezione = ""; continue; }
                if (t == "EOF") break;
                if (sezione == "BLOCKS" && t == "BLOCK")
                {
                    var b = new Entita { Tipo = "BLOCK" };
                    int j = i + 1;
                    for (; j < coppie.Count && coppie[j].Item1 != 0; j++) b.G.Add(coppie[j]);
                    nomeBlocco = b.Val(2)?.Trim();
                    bloccoCorrente = new Blocco { Bx = b.D(10), By = b.D(20) };
                    if (nomeBlocco != null) blocchi[nomeBlocco] = bloccoCorrente;
                    i = j - 1;
                    continue;
                }
                if (sezione == "BLOCKS" && t == "ENDBLK") { bloccoCorrente = null; continue; }
                if (sezione is "ENTITIES" or "BLOCKS") cur = new Entita { Tipo = t };
                continue;
            }
            cur?.G.Add((c, v));
        }
        Chiudi();

        var d = new DisegnoDxf();
        Aggiungi(d, entita, blocchi, (x, y) => new PointD(x, y), 0, null, 0);
        return d;
    }

    private static void Aggiungi(DisegnoDxf d, List<Entita> lista, Dictionary<string, Blocco> blocchi, Func<double, double, PointD> T,
                                 double rotBase, string? layerBlocco, int livello)
    {
        for (int k = 0; k < lista.Count; k++)
        {
            var e = lista[k];
            string layer = e.Layer == "0" && layerBlocco != null ? layerBlocco : e.Layer;
            switch (e.Tipo)
            {
                case "LINE":
                    d.Linee.Add(new(layer, new() { T(e.D(10), e.D(20)), T(e.D(11), e.D(21)) }, false));
                    break;
                case "LWPOLYLINE":
                {
                    var pts = new List<(double X, double Y, double Bulge)>();
                    foreach (var (c, v) in e.G)
                    {
                        if (c == 10) pts.Add((double.Parse(v, NumberStyles.Float, Inv), 0, 0));
                        else if (c == 20 && pts.Count > 0) pts[^1] = (pts[^1].X, double.Parse(v, NumberStyles.Float, Inv), 0);
                        else if (c == 42 && pts.Count > 0) pts[^1] = (pts[^1].X, pts[^1].Y, double.Parse(v, NumberStyles.Float, Inv));
                    }
                    bool chiusa = (e.I(70) & 1) == 1;
                    d.Linee.Add(new(layer, ConArchi(pts, chiusa).Select(p => T(p.X, p.Y)).ToList(), chiusa));
                    break;
                }
                case "POLYLINE":
                {
                    bool chiusa = (e.I(70) & 1) == 1;
                    var pts = new List<(double X, double Y, double Bulge)>();
                    int j = k + 1;
                    for (; j < lista.Count && lista[j].Tipo != "SEQEND"; j++)
                        if (lista[j].Tipo == "VERTEX") pts.Add((lista[j].D(10), lista[j].D(20), lista[j].D(42)));
                    k = j;
                    if (pts.Count > 1) d.Linee.Add(new(layer, ConArchi(pts, chiusa).Select(p => T(p.X, p.Y)).ToList(), chiusa));
                    break;
                }
                case "CIRCLE":
                case "ARC":
                {
                    double cx = e.D(10), cy = e.D(20), r = e.D(40);
                    double a0 = e.Tipo == "ARC" ? e.D(50) : 0, a1 = e.Tipo == "ARC" ? e.D(51) : 360;
                    if (a1 <= a0) a1 += 360;
                    int n = Math.Max(8, (int)((a1 - a0) / 10));
                    var p = Enumerable.Range(0, n + 1).Select(i => { double a = (a0 + (a1 - a0) * i / n) * Math.PI / 180; return T(cx + r * Math.Cos(a), cy + r * Math.Sin(a)); }).ToList();
                    d.Linee.Add(new(layer, p, e.Tipo == "CIRCLE"));
                    break;
                }
                case "POINT":
                    d.Punti.Add(new(layer, T(e.D(10), e.D(20)), e.D(30), ""));
                    break;
                case "TEXT":
                case "ATTRIB":
                case "MTEXT":
                {
                    string s = e.Tipo == "MTEXT" ? PulisciMtext(string.Concat(e.G.Where(g => g.Codice == 3).Select(g => g.Valore)) + (e.Val(1) ?? "")) : e.Val(1) ?? "";
                    if (string.IsNullOrWhiteSpace(s)) break;
                    bool allineato = e.Tipo != "MTEXT" && (e.I(72) != 0 || e.I(73) != 0) && e.Val(11) != null;
                    double x = allineato ? e.D(11) : e.D(10), y = allineato ? e.D(21) : e.D(20);
                    d.Testi.Add(new(layer, T(x, y), e.D(40, 1), s.Trim(), e.D(50) + rotBase));
                    break;
                }
                case "INSERT":
                {
                    string nome = e.Val(2)?.Trim() ?? "";
                    double ix = e.D(10), iy = e.D(20), sx = e.D(41, 1), sy = e.D(42, 1), rot = e.D(50) * Math.PI / 180;
                    var pIns = T(ix, iy);
                    // attributi che seguono l'inserimento (nome del punto, quota)
                    var attr = new List<Entita>();
                    int j = k + 1;
                    if (e.I(66) == 1)
                    {
                        for (; j < lista.Count && lista[j].Tipo != "SEQEND"; j++) if (lista[j].Tipo == "ATTRIB") attr.Add(lista[j]);
                        k = j;
                    }
                    string nomePunto = attr.Select(a => a.Val(1)?.Trim()).FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? "";
                    d.Punti.Add(new(layer, pIns, e.D(30), nomePunto));
                    Aggiungi(d, attr, blocchi, T, rotBase, layer, livello + 1);
                    if (livello < 4 && blocchi.TryGetValue(nome, out var b))
                    {
                        double c = Math.Cos(rot), s = Math.Sin(rot);
                        Func<double, double, PointD> Tb = (x, y) =>
                        {
                            double lx = (x - b.Bx) * sx, ly = (y - b.By) * sy;
                            return T(ix + c * lx - s * ly, iy + s * lx + c * ly);
                        };
                        // i punti dentro i blocchi-simbolo non servono: si tengono solo linee e testi
                        var conta = d.Punti.Count;
                        Aggiungi(d, b.Entita, blocchi, Tb, rotBase + e.D(50), layer, livello + 1);
                        if (d.Punti.Count > conta) d.Punti.RemoveRange(conta, d.Punti.Count - conta);
                    }
                    break;
                }
            }
        }
    }

    /// <summary>Vertici con gli archi (bulge) spezzati in tratti di 10°.</summary>
    private static List<PointD> ConArchi(List<(double X, double Y, double Bulge)> v, bool chiusa)
    {
        var res = new List<PointD>();
        int n = v.Count;
        for (int i = 0; i < n; i++)
        {
            res.Add(new PointD(v[i].X, v[i].Y));
            if (Math.Abs(v[i].Bulge) < 1e-9 || (!chiusa && i == n - 1)) continue;
            var a = v[i]; var b = v[(i + 1) % n];
            double theta = 4 * Math.Atan(a.Bulge), dx = b.X - a.X, dy = b.Y - a.Y, ch = Math.Sqrt(dx * dx + dy * dy);
            if (ch < 1e-12) continue;
            double r = ch / (2 * Math.Sin(theta / 2));
            double mx = (a.X + b.X) / 2, my = (a.Y + b.Y) / 2, h = r * Math.Cos(theta / 2);
            double cx = mx - h * dy / ch, cy = my + h * dx / ch;
            double a0 = Math.Atan2(a.Y - cy, a.X - cx);
            int m = Math.Max(2, (int)(Math.Abs(theta) * 180 / Math.PI / 10));
            for (int j = 1; j < m; j++)
            {
                double ang = a0 + theta * j / m;
                res.Add(new PointD(cx + Math.Abs(r) * Math.Cos(ang), cy + Math.Abs(r) * Math.Sin(ang)));
            }
        }
        return res;
    }

    private static string PulisciMtext(string s)
    {
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\\[A-Za-z][^;\\]*;", "");
        return s.Replace("\\P", " ").Replace("{", "").Replace("}", "");
    }
}
