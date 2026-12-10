using System.Reflection;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace CadastralMap.App.Views;

/// <summary>
/// Manuale d'uso in PDF (A4) dai capitoli della guida: copertina, indice con i numeri di pagina, capitoli con titoli,
/// elenchi, grassetto, codice e immagini. Scritto con SkiaSharp (SKDocument), la libreria grafica già inclusa in Avalonia.
/// </summary>
internal static class ManualePdf
{
    private const float L = 595.28f, H = 841.89f, Margine = 56f, Larghezza = L - 2 * Margine;
    private const float Corpo = 10.5f, Interlinea = 1.45f;

    private sealed class Font
    {
        public SKTypeface Normale = null!, Grassetto = null!, Mono = null!;
    }

    /// <summary>Carattere Inter incluso in Avalonia (stesso aspetto su tutti i sistemi), altrimenti quello di sistema.</summary>
    private static SKTypeface Carattere(string[] nomi, string famiglia, SKFontStyle stile)
    {
        List<Uri> asset;
        try { asset = Avalonia.Platform.AssetLoader.GetAssets(new Uri("avares://Avalonia.Fonts.Inter/Assets"), null).ToList(); }
        catch (Exception) { asset = new(); }
        foreach (var nome in nomi)
        {
            var u = asset.FirstOrDefault(a => a.AbsolutePath.EndsWith("/" + nome, StringComparison.OrdinalIgnoreCase));
            if (u == null) continue;
            try
            {
                using var s = Avalonia.Platform.AssetLoader.Open(u);
                using var ms = new MemoryStream(); s.CopyTo(ms); ms.Position = 0;
                var t = SKTypeface.FromStream(ms);
                if (t != null) return t;
            }
            catch (Exception) { /* risorsa assente: si prova la successiva */ }
        }
        return SKTypeface.FromFamilyName(famiglia, stile) ?? SKTypeface.Default;
    }

    private static Font CaricaFont() => new()
    {
        Normale = Carattere(new[] { "Inter-Regular.ttf", "Inter-Regular.otf" }, "Segoe UI", SKFontStyle.Normal),
        Grassetto = Carattere(new[] { "Inter-SemiBold.ttf", "Inter-Bold.ttf", "Inter-SemiBold.otf", "Inter-Bold.otf" }, "Segoe UI", SKFontStyle.Bold),
        Mono = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Normal) ?? SKTypeface.FromFamilyName("monospace") ?? SKTypeface.Default,
    };

    /// <summary>Un pezzo di testo con il suo stile.</summary>
    private readonly record struct Pezzo(string Testo, int Stile); // 0 normale, 1 grassetto, 2 codice

    private static List<Pezzo> Pezzi(string s)
    {
        var r = new List<Pezzo>();
        foreach (Match m in Regex.Matches(s, @"\*\*(.+?)\*\*|`(.+?)`|[^*`]+|[*`]"))
        {
            if (m.Groups[1].Success) r.Add(new Pezzo(m.Groups[1].Value, 1));
            else if (m.Groups[2].Success) r.Add(new Pezzo(m.Groups[2].Value, 2));
            else r.Add(new Pezzo(m.Value, 0));
        }
        return r;
    }

    /// <summary>Impaginatore: scrive sulle pagine del documento, o conta soltanto le pagine se il documento è null.</summary>
    private sealed class Pagine : IDisposable
    {
        private readonly SKDocument? _doc;
        private readonly Font _f;
        private SKCanvas? _c;
        public int Numero { get; private set; }
        public float Y;
        public string Piede = "";

        public Pagine(SKDocument? doc, Font f) { _doc = doc; _f = f; }

        public SKCanvas? Canvas => _c;

        public void Nuova(bool numerata = true)
        {
            Fine();
            Numero++;
            _c = _doc?.BeginPage(L, H);
            Y = Margine;
            if (_c != null && numerata)
            {
                using var p = Pennello(_f.Normale, 8.5f, new SKColor(0x70, 0x70, 0x70));
                _c.DrawText(Piede, Margine, H - 30, p);
                string n = Numero.ToString();
                _c.DrawText(n, L - Margine - p.MeasureText(n), H - 30, p);
                using var lp = new SKPaint { Color = new SKColor(0xC8, 0xC8, 0xC8), StrokeWidth = 0.6f };
                _c.DrawLine(Margine, H - 42, L - Margine, H - 42, lp);
            }
        }

        public void Fine()
        {
            if (_c != null) { _doc!.EndPage(); _c = null; }
        }

        /// <summary>Va a pagina nuova se non c'è posto per <paramref name="altezza"/>.</summary>
        public void Spazio(float altezza) { if (Y + altezza > H - 60) Nuova(); }

        public void Dispose() => Fine();
    }

    private static SKPaint Pennello(SKTypeface t, float dim, SKColor colore) =>
        new() { Typeface = t, TextSize = dim, Color = colore, IsAntialias = true, SubpixelText = true };

    /// <summary>Scrive un paragrafo con a capo automatico; restituisce l'altezza usata.</summary>
    private static void Paragrafo(Pagine pg, Font f, string testo, float x, float larghezza, float dim, bool titolo, SKColor colore)
    {
        var pezzi = titolo ? new List<Pezzo> { new(testo.Replace("**", ""), 1) } : Pezzi(testo);
        // parole con il loro stile (gli spazi restano attaccati alla parola precedente)
        var parole = new List<(string T, int S)>();
        foreach (var p in pezzi)
            foreach (Match m in Regex.Matches(p.Testo, @"\S+\s*|\s+"))
                parole.Add((m.Value, p.Stile));
        using var pn = Pennello(f.Normale, dim, colore);
        using var pb = Pennello(f.Grassetto, dim, colore);
        using var pc = Pennello(f.Mono, dim * 0.92f, new SKColor(0x8A, 0x2B, 0x12));
        SKPaint P(int s) => s == 1 ? pb : s == 2 ? pc : pn;
        float riga = dim * Interlinea;
        var linea = new List<(string T, int S)>();
        float w = 0;
        void Scrivi()
        {
            if (linea.Count == 0) return;
            pg.Spazio(riga);
            float xx = x;
            if (pg.Canvas != null)
                foreach (var (t, s) in linea)
                {
                    pg.Canvas.DrawText(t, xx, pg.Y + dim, P(s));
                    xx += P(s).MeasureText(t);
                }
            pg.Y += riga;
            linea.Clear(); w = 0;
        }
        foreach (var (t, s) in parole)
        {
            float tw = P(s).MeasureText(t.TrimEnd());
            if (w > 0 && w + tw > larghezza) Scrivi();
            if (linea.Count == 0 && string.IsNullOrWhiteSpace(t)) continue;
            linea.Add((t, s));
            w += P(s).MeasureText(t);
        }
        Scrivi();
    }

    private static void Immagine(Pagine pg, byte[] dati)
    {
        using var bmp = SKBitmap.Decode(dati);
        if (bmp == null) return;
        float sc = Math.Min(1f, Math.Min(Larghezza / bmp.Width, (H - 2 * Margine - 60) / bmp.Height));
        float w = bmp.Width * sc, h = bmp.Height * sc;
        pg.Spazio(h + 8);
        pg.Canvas?.DrawBitmap(bmp, new SKRect(Margine, pg.Y + 4, Margine + w, pg.Y + 4 + h));
        pg.Y += h + 10;
    }

    /// <summary>Impagina tutto il manuale; con <paramref name="doc"/> null conta solo le pagine dei capitoli.</summary>
    private static List<int> Impagina(SKDocument? doc, Font f, IReadOnlyList<(string Titolo, string Testo)> capitoli, List<int>? pagineNote, string versione, out int totale)
    {
        var inizio = new List<int>();
        using var pg = new Pagine(doc, f) { Piede = $"CADASTRAL-MAP {versione} – Manuale d'uso" };
        var nero = new SKColor(0x20, 0x20, 0x20); var blu = new SKColor(0x1F, 0x4E, 0x8C);

        // copertina
        pg.Nuova(numerata: false);
        if (pg.Canvas != null)
        {
            using var fascia = new SKPaint { Color = blu };
            pg.Canvas.DrawRect(0, 250, L, 150, fascia);
            using var t1 = Pennello(f.Grassetto, 34, SKColors.White);
            using var t2 = Pennello(f.Normale, 16, SKColors.White);
            using var t3 = Pennello(f.Normale, 11, nero);
            pg.Canvas.DrawText("CADASTRAL-MAP", Margine, 315, t1);
            pg.Canvas.DrawText("Manuale d'uso", Margine, 350, t2);
            pg.Canvas.DrawText($"Versione {versione} – {DateTime.Now:dd/MM/yyyy}", Margine, 440, t3);
            pg.Canvas.DrawText("Mappa catastale, originali d'impianto, rilievo e frazionamento, esportazioni in scala", Margine, 460, t3);
            pg.Canvas.DrawText("Autore: Costantino Cerrotta", Margine, H - 90, t3);
            using var t4 = Pennello(f.Normale, 8.5f, new SKColor(0x70, 0x70, 0x70));
            pg.Canvas.DrawText("Dati cartografici © Agenzia delle Entrate (CC BY 4.0). Il programma non sostituisce Pregeo né i controlli dell'Agenzia.", Margine, H - 70, t4);
        }

        // indice (una pagina)
        pg.Nuova();
        Paragrafo(pg, f, "Indice", Margine, Larghezza, 22, true, blu);
        pg.Y += 10;
        using (var pn = Pennello(f.Normale, 11.5f, nero))
        using (var pu = Pennello(f.Normale, 11.5f, new SKColor(0xA0, 0xA0, 0xA0)))
            for (int i = 0; i < capitoli.Count; i++)
            {
                string t = $"{i + 1}. {capitoli[i].Titolo}";
                string n = pagineNote != null && i < pagineNote.Count ? pagineNote[i].ToString() : "";
                if (pg.Canvas != null)
                {
                    pg.Canvas.DrawText(t, Margine, pg.Y + 12, pn);
                    float xt = Margine + pn.MeasureText(t) + 6, xn = L - Margine - pn.MeasureText(n);
                    string punti = "";
                    while (xt + pu.MeasureText(punti + " .") < xn - 6) punti += " .";
                    pg.Canvas.DrawText(punti, xt, pg.Y + 12, pu);
                    pg.Canvas.DrawText(n, xn, pg.Y + 12, pn);
                }
                pg.Y += 21;
            }

        // capitoli
        for (int i = 0; i < capitoli.Count; i++)
        {
            pg.Nuova();
            inizio.Add(pg.Numero);
            bool inElenco = false;
            foreach (var r0 in capitoli[i].Testo.Split('\n'))
            {
                var riga = r0.TrimEnd();
                if (riga.Trim().Length == 0) { if (!inElenco) pg.Y += Corpo * 0.6f; inElenco = false; continue; }
                var img = Regex.Match(riga.Trim(), @"^!\[([^\]]*)\]\(([^)]+)\)$");
                if (img.Success)
                {
                    using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("guida." + img.Groups[2].Value);
                    if (s != null) { using var ms = new MemoryStream(); s.CopyTo(ms); Immagine(pg, ms.ToArray()); }
                    if (img.Groups[1].Value.Length > 0)
                        Paragrafo(pg, f, img.Groups[1].Value, Margine, Larghezza, 9, false, new SKColor(0x60, 0x60, 0x60));
                    continue;
                }
                if (riga.StartsWith("# "))
                {
                    Paragrafo(pg, f, $"{i + 1}. {riga[2..].Trim()}", Margine, Larghezza, 20, true, blu);
                    pg.Y += 6;
                    continue;
                }
                if (riga.StartsWith("## ") || riga.StartsWith("### "))
                {
                    bool h2 = riga.StartsWith("## ");
                    pg.Spazio(60); // il titolo non resta solo in fondo alla pagina
                    pg.Y += h2 ? 10 : 6;
                    Paragrafo(pg, f, riga.TrimStart('#').Trim(), Margine, Larghezza, h2 ? 14 : 12, true, h2 ? blu : nero);
                    pg.Y += 2;
                    continue;
                }
                var el = Regex.Match(riga, @"^(\s*)(-|\d+\.)\s+(.*)$");
                if (el.Success)
                {
                    float rientro = 14 + el.Groups[1].Value.Length / 2 * 14;
                    string segno = el.Groups[2].Value == "-" ? "•" : el.Groups[2].Value;
                    pg.Spazio(Corpo * Interlinea);
                    if (pg.Canvas != null)
                    {
                        using var pn = Pennello(f.Normale, Corpo, nero);
                        pg.Canvas.DrawText(segno, Margine + rientro - 12, pg.Y + Corpo, pn);
                    }
                    Paragrafo(pg, f, el.Groups[3].Value, Margine + rientro + (segno.Length > 1 ? 6 : 0), Larghezza - rientro - 6, Corpo, false, nero);
                    pg.Y += 2;
                    inElenco = true;
                    continue;
                }
                Paragrafo(pg, f, riga.Trim(), Margine, Larghezza, Corpo, false, nero);
            }
        }
        totale = pg.Numero;
        return inizio;
    }

    /// <summary>Carica i capitoli della guida inclusi nel programma.</summary>
    public static List<(string Titolo, string Testo)> Capitoli()
    {
        var asm = Assembly.GetExecutingAssembly();
        var res = new List<(string, string)>();
        foreach (var nome in asm.GetManifestResourceNames().Where(n => n.StartsWith("guida.", StringComparison.Ordinal) && n.EndsWith(".md", StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal))
        {
            using var s = asm.GetManifestResourceStream(nome)!;
            using var r = new StreamReader(s);
            var testo = r.ReadToEnd().Replace("\r\n", "\n");
            var titolo = testo.Split('\n').FirstOrDefault(l => l.StartsWith("# "))?[2..].Trim() ?? nome;
            res.Add((titolo, testo));
        }
        return res;
    }

    /// <summary>Crea il manuale in PDF nel percorso dato; restituisce il numero di pagine.</summary>
    public static int Crea(string percorso)
    {
        var capitoli = Capitoli();
        string versione = AppServices.Version;
        var f = CaricaFont();
        var pagine = Impagina(null, f, capitoli, null, versione, out _); // prima passata: numeri di pagina per l'indice
        string tmp = percorso + ".part";
        int totale;
        using (var fs = File.Create(tmp))
        using (var doc = SKDocument.CreatePdf(fs, new SKDocumentPdfMetadata
        {
            Title = "CADASTRAL-MAP – Manuale d'uso", Author = "Costantino Cerrotta", Subject = "Manuale d'uso di CADASTRAL-MAP " + versione,
            Creator = "CADASTRAL-MAP " + versione, Producer = "SkiaSharp", Creation = DateTime.Now, Modified = DateTime.Now, RasterDpi = 150,
        }))
        {
            Impagina(doc, f, capitoli, pagine, versione, out totale);
            doc.Close();
        }
        File.Move(tmp, percorso, overwrite: true);
        return totale;
    }
}
