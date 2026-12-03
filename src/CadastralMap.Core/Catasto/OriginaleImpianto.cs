using System.Globalization;
using System.IO.Compression;

namespace CadastralMap.Core.Catasto;

/// <summary>Sistema di coordinate del file mondo (.jgw) di un originale d'impianto.</summary>
public enum SistemaOi { CassiniSoldner, GaussBoagaOvest, GaussBoagaEst, UtmEtrf, Geografico }

/// <summary>
/// Foglio Originale d'Impianto (immagine JPG georiferita con file mondo JGW e metadati TXT),
/// come lo fornisce il servizio "Consultazione dei fogli di mappa catastale" dell'Agenzia.
/// Nel JGW la prima coordinata è l'Est (Y catastale) e la seconda il Nord (X catastale).
/// </summary>
public sealed class OriginaleImpianto
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string NomeMappa { get; init; } = "";
    /// <summary>Codice catastale; vuoto se il nome del file non lo contiene (il programma lo ricava allora da <see cref="NomeComune"/>).</summary>
    public string Comune { get; set; } = "";
    public string NomeComune { get; init; } = "";
    /// <summary>Sezione censuaria (lettera), vuota se il comune non ne ha.</summary>
    public string Sezione { get; init; } = "";
    /// <summary>Sigla dell'ufficio provinciale dai metadati ("Codice Ufficio: NA"), utile per distinguere comuni omonimi.</summary>
    public string Ufficio { get; init; } = "";
    public int Foglio { get; init; }
    public string Allegato { get; init; } = "0";
    public string Sviluppo { get; init; } = "0";
    public int Scala { get; init; }
    public string DataOrientamento { get; init; } = "";
    public double? ScartoMedio { get; init; }
    public double? ScartoMassimo { get; init; }
    public string FileImmagine { get; init; } = "";
    public int Larghezza { get; init; }
    public int Altezza { get; init; }
    /// <summary>File mondo: dimensione del pixel in X, rotazioni, dimensione in Y (negativa), centro del pixel in alto a sinistra.</summary>
    public double A { get; init; }
    public double D { get; init; }
    public double B { get; init; }
    public double E { get; init; }
    public double C { get; init; }
    public double F { get; init; }

    /// <summary>Etichetta come nei CXF: "1", "4 Z", "12 A".</summary>
    public string Etichetta => Foglio + (Allegato != "0" ? " " + Allegato : "") + (Sviluppo != "0" ? " " + Sviluppo : "");

    /// <summary>Coordinate (Est, Nord nel sistema del file) dello spigolo di un pixel (bordo, non centro).</summary>
    public (double X, double Y) Punto(double px, double py)
    {
        // il file mondo riferisce il centro del pixel (0,0): lo spigolo è mezzo pixel prima
        double u = px - 0.5, v = py - 0.5;
        return (A * u + B * v + C, D * u + E * v + F);
    }

    public (double X, double Y) AltoSinistra => Punto(0, 0);
    public (double X, double Y) AltoDestra => Punto(Larghezza, 0);
    public (double X, double Y) BassoSinistra => Punto(0, Altezza);
    public (double X, double Y) BassoDestra => Punto(Larghezza, Altezza);

    public double DimensionePixel => Math.Sqrt(A * A + D * D);

    public SistemaOi Sistema
    {
        get
        {
            var (x, y) = Punto(Larghezza / 2.0, Altezza / 2.0);
            if (Math.Abs(x) <= 20 && y > 35 && y < 48) return SistemaOi.Geografico;
            if (y > 3_900_000 && y < 5_300_000)
            {
                if (x > 1_000_000 && x < 2_000_000) return SistemaOi.GaussBoagaOvest;
                if (x >= 2_000_000 && x < 3_000_000) return SistemaOi.GaussBoagaEst;
                return SistemaOi.UtmEtrf;
            }
            return SistemaOi.CassiniSoldner;
        }
    }

    public string DescrizioneSistema => Sistema switch
    {
        SistemaOi.CassiniSoldner => "Cassini-Soldner (originario catastale)",
        SistemaOi.GaussBoagaOvest => "Gauss-Boaga fuso Ovest",
        SistemaOi.GaussBoagaEst => "Gauss-Boaga fuso Est",
        SistemaOi.UtmEtrf => "UTM ETRF2000",
        _ => "geografiche",
    };

    /// <summary>Metadati del file TXT dell'Agenzia (riga dopo "Nome mappa|Comune|…").</summary>
    public sealed record Metadati(string NomeMappa, string NomeComune, string Sezione, int? Foglio, string Allegato, string Sviluppo,
                                  int Scala, string Data, double? ScartoMassimo, double? ScartoMedio, string Ufficio);

    /// <summary>
    /// Legge i metadati. Riga dati: Nome mappa|Comune|Sezione ("_" se assente)|Foglio|Allegato|Sviluppo|Scala|Data|Ricampionato|Coppie|Scarto max|Scarto medio|Dev. std
    /// (l'intestazione non elenca la sezione, che a volte manca anche nei dati). Null se il testo non è un file di metadati degli originali.
    /// </summary>
    public static Metadati? LeggiMetadati(IEnumerable<string> righe)
    {
        string ufficio = "";
        foreach (var riga in righe)
        {
            var u = System.Text.RegularExpressions.Regex.Match(riga, @"Codice\s+Ufficio\s*:\s*([A-Z]{2})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (u.Success) { ufficio = u.Groups[1].Value.ToUpperInvariant(); continue; }
            var c = riga.Split('|').Select(x => x.Trim()).ToArray();
            if (c.Length < 10 || c[0].StartsWith("Nome", StringComparison.OrdinalIgnoreCase)) continue;
            int off = int.TryParse(c[2], out _) ? 0 : 1;
            if (c.Length < 11 + off) continue;
            if (!int.TryParse(c[2 + off], NumberStyles.Integer, Inv, out var fg)) continue;
            int.TryParse(c[5 + off], NumberStyles.Integer, Inv, out var scala);
            double? D(string x) => double.TryParse(x.Replace(',', '.'), NumberStyles.Float, Inv, out var v) ? v : null;
            return new Metadati(c[0], c[1], off == 1 && c[2] != "_" ? c[2].ToUpperInvariant() : "", fg,
                c[3 + off].Length > 0 ? c[3 + off].ToUpperInvariant() : "0", c[4 + off].Length > 0 ? c[4 + off].ToUpperInvariant() : "0",
                scala, c[6 + off], D(c[9 + off]), D(c[10 + off]), ufficio);
        }
        return null;
    }

    /// <summary>Che cosa c'è in un file scaricato dall'Agenzia (anche negli zip annidati).</summary>
    public sealed record Contenuto(int Originali, int Cxf, int Pdf, int Tiff, int AltreImmagini)
    {
        public bool Vuoto => Originali + Cxf == 0;
    }

    public static Contenuto Esamina(string path)
    {
        int oi = 0, cxf = 0, pdf = 0, tif = 0, img = 0;
        void Conta(IEnumerable<string> nomi)
        {
            var l = nomi.ToList();
            foreach (var n in l)
            {
                string e = Path.GetExtension(n).ToLowerInvariant();
                if (e is ".jpg" or ".jpeg") { if (MondoPer(n, l) != null) oi++; else img++; }
                else if (e == ".cxf") cxf++;
                else if (e == ".pdf") pdf++;
                else if (e is ".tif" or ".tiff") tif++;
            }
        }
        void Zip(ZipArchive z, int livello)
        {
            Conta(z.Entries.Select(e => e.FullName));
            if (livello > 4) return;
            foreach (var e in z.Entries.Where(e => e.FullName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
            {
                try { using var ms = Copia(e); using var inner = new ZipArchive(ms, ZipArchiveMode.Read); Zip(inner, livello + 1); } catch { }
            }
        }
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { using var z = ZipFile.OpenRead(path); Zip(z, 0); }
        else Conta(Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(path))!).Where(f => string.Equals(f, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetFileNameWithoutExtension(f), Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase)));
        return new Contenuto(oi, cxf, pdf, tif, img);
    }

    private static MemoryStream Copia(ZipArchiveEntry e)
    {
        var ms = new MemoryStream();
        using (var s = e.Open()) s.CopyTo(ms);
        ms.Position = 0;
        return ms;
    }

    private static readonly string[] EstMondo = { ".jgw", ".jpgw", ".jpw", ".wld" };

    /// <summary>
    /// Il file mondo di un'immagine in un elenco di percorsi: stesso nome (anche "foto.jpg.jgw"); altrimenti, se nella cartella
    /// ci sono una sola immagine e un solo file mondo, quello.
    /// </summary>
    private static string? MondoPer(string jpg, IReadOnlyList<string> tutti)
    {
        string dir = Dir(jpg), b = Path.GetFileNameWithoutExtension(jpg);
        var stessaDir = tutti.Where(x => Dir(x) == dir).ToList();
        var mondi = stessaDir.Where(x => EstMondo.Contains(Path.GetExtension(x).ToLowerInvariant())).ToList();
        var m = mondi.FirstOrDefault(x => string.Equals(Path.GetFileNameWithoutExtension(x), b, StringComparison.OrdinalIgnoreCase))
             ?? mondi.FirstOrDefault(x => string.Equals(Path.GetFileNameWithoutExtension(x), Path.GetFileName(jpg), StringComparison.OrdinalIgnoreCase));
        if (m != null) return m;
        int immagini = stessaDir.Count(x => Path.GetExtension(x).ToLowerInvariant() is ".jpg" or ".jpeg");
        return immagini == 1 && mondi.Count == 1 ? mondi[0] : null;
    }

    private static string Dir(string p) => (Path.GetDirectoryName(p.Replace('\\', '/')) ?? "").Replace('\\', '/').ToLowerInvariant();

    private static string Pulito(string nome) => new string(nome.Where(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-').ToArray());

    private static readonly System.Text.RegularExpressions.Regex NomeStandard =
        new(@"^([A-Z]\d{3})([A-Z]?)_(\d{4})([0-9A-Z])([0-9A-Z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>Esito di un'importazione: originali copiati e messaggi su quello che non è stato importato.</summary>
    public sealed record EsitoImportazione(List<OriginaleImpianto> Letti, List<string> Avvisi);

    /// <summary>
    /// Copia in <paramref name="cartella"/> gli originali contenuti in uno zip dell'Agenzia (anche zip annidati, anche lo zip
    /// dei fogli vettoriali che porta con sé l'originale) o una coppia JPG+JGW, e li restituisce letti.
    /// </summary>
    public static List<OriginaleImpianto> Importa(string path, string cartella) => ImportaConAvvisi(path, cartella).Letti;

    public static EsitoImportazione ImportaConAvvisi(string path, string cartella)
    {
        Directory.CreateDirectory(cartella);
        var es = new EsitoImportazione(new(), new());
        string nomeFile = Path.GetFileName(path);
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var fs = File.OpenRead(path);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            EstraiDaZip(zip, cartella, es, nomeFile, 0);
            if (es.Letti.Count == 0 && es.Avvisi.Count == 0) es.Avvisi.Add($"{nomeFile}: nessun originale d'impianto (immagine JPG con file .jgw).");
            return es;
        }
        string jpg = path;
        string? jgw = TrovaAccanto(jpg, ".jgw") ?? TrovaAccanto(jpg, ".jpgw") ?? TrovaAccanto(jpg, ".jpw") ?? TrovaAccanto(jpg, ".wld")
                      ?? (File.Exists(jpg + "w") ? jpg + "w" : null);
        if (jgw == null) throw new InvalidDataException("Manca il file di georeferenziazione (.jgw) accanto all'immagine.");
        var txt = TrovaAccanto(jpg, ".txt");
        var meta = txt != null ? LeggiMetadati(File.ReadAllLines(txt, System.Text.Encoding.Latin1)) : null;
        string nome = NomeDestinazione(meta, Path.GetFileNameWithoutExtension(jpg));
        string dj = Path.Combine(cartella, nome + ".jpg");
        if (!string.Equals(Path.GetFullPath(dj), Path.GetFullPath(jpg), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(jpg, dj, true);
            File.Copy(jgw, Path.Combine(cartella, nome + ".jgw"), true);
            if (txt != null) File.Copy(txt, Path.Combine(cartella, nome + ".txt"), true);
        }
        es.Letti.Add(Leggi(dj));
        return es;
    }

    /// <summary>Nome del file copiato: il nome mappa dei metadati (B696_000100), o quello dell'immagine se è già nella forma standard.</summary>
    private static string NomeDestinazione(Metadati? meta, string nomeImmagine)
    {
        string img = Pulito(nomeImmagine), m = meta != null ? Pulito(meta.NomeMappa) : "";
        if (NomeStandard.IsMatch(img) && !NomeStandard.IsMatch(m)) return img;
        if (m.Length > 0) return m;
        return img.Length > 0 ? img : "originale_" + Guid.NewGuid().ToString("N")[..8];
    }

    private static string? TrovaAccanto(string file, string ext)
    {
        string p = Path.ChangeExtension(file, ext);
        if (File.Exists(p)) return p;
        string up = Path.ChangeExtension(file, ext.ToUpperInvariant());
        return File.Exists(up) ? up : null;
    }

    private static void EstraiDaZip(ZipArchive zip, string cartella, EsitoImportazione es, string nomeZip, int livello)
    {
        if (livello > 4) return;
        foreach (var e in zip.Entries.Where(e => e.FullName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                using var ms = Copia(e);
                using var inner = new ZipArchive(ms, ZipArchiveMode.Read);
                EstraiDaZip(inner, cartella, es, e.Name, livello + 1);
            }
            catch (InvalidDataException) { es.Avvisi.Add($"{e.Name}: zip interno non leggibile."); }
        }
        var nomi = zip.Entries.Where(e => e.Name.Length > 0).Select(e => e.FullName).ToList();
        ZipArchiveEntry Voce(string n) => zip.Entries.First(e => e.FullName == n);
        foreach (var n in nomi.Where(n => Path.GetExtension(n).ToLowerInvariant() is ".jpg" or ".jpeg"))
        {
            var mondo = MondoPer(n, nomi);
            if (mondo == null) { es.Avvisi.Add($"{nomeZip}: {Path.GetFileName(n)} senza file di georeferenziazione (.jgw), non importata."); continue; }
            // metadati: stesso nome, oppure l'unico TXT della cartella se è davvero un file di metadati degli originali
            string dir = Dir(n);
            var txts = nomi.Where(x => Dir(x) == dir && x.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)).ToList();
            var txt = txts.FirstOrDefault(x => string.Equals(Path.GetFileNameWithoutExtension(x), Path.GetFileNameWithoutExtension(n), StringComparison.OrdinalIgnoreCase));
            Metadati? meta = null; string[]? righeTxt = null;
            foreach (var t in txt != null ? new[] { txt } : txts.ToArray())
            {
                using var r = new StreamReader(Voce(t).Open(), System.Text.Encoding.Latin1);
                var righe = r.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
                var md = LeggiMetadati(righe);
                if (md == null) continue;
                if (txt == null && txts.Count > 1) continue;
                meta = md; righeTxt = righe; break;
            }
            string nome = NomeDestinazione(meta, Path.GetFileNameWithoutExtension(n));
            string dj = Path.Combine(cartella, nome + ".jpg");
            try
            {
                Voce(n).ExtractToFile(dj, true);
                using (var fsj = File.OpenRead(dj)) DimensioniJpeg(fsj);
            }
            catch (InvalidDataException ex)
            {
                try { File.Delete(dj); } catch { }
                es.Avvisi.Add($"{nomeZip}: {Path.GetFileName(n)} non è un JPEG leggibile ({ex.Message})");
                continue;
            }
            Voce(mondo).ExtractToFile(Path.Combine(cartella, nome + ".jgw"), true);
            string dt = Path.Combine(cartella, nome + ".txt");
            if (righeTxt != null) File.WriteAllLines(dt, righeTxt, System.Text.Encoding.Latin1);
            else if (File.Exists(dt)) File.Delete(dt);
            try { es.Letti.Add(Leggi(dj)); }
            catch (Exception ex) when (ex is InvalidDataException or FormatException) { es.Avvisi.Add($"{nomeZip}: {nome} non letto ({ex.Message})"); }
        }
        int pdf = nomi.Count(x => x.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
        if (pdf > 0) es.Avvisi.Add($"{nomeZip}: {pdf} PDF (estratto dell'originale d'impianto): non è georeferenziato, il programma non lo può posizionare. Per la mappa scarica il foglio intero (\"Scarica Foglio O.I.\").");
        int tif = nomi.Count(x => Path.GetExtension(x).ToLowerInvariant() is ".tif" or ".tiff");
        if (tif > 0) es.Avvisi.Add($"{nomeZip}: {tif} immagini TIFF: per ora il programma legge gli originali in JPG con .jgw.");
    }

    /// <summary>Legge un originale già sul disco (JPG con JGW e, se c'è, TXT accanto).</summary>
    public static OriginaleImpianto Leggi(string jpg)
    {
        string jgw = TrovaAccanto(jpg, ".jgw") ?? TrovaAccanto(jpg, ".jpgw") ?? TrovaAccanto(jpg, ".jpw") ?? TrovaAccanto(jpg, ".wld")
                     ?? throw new InvalidDataException("Manca il file .jgw di " + Path.GetFileName(jpg));
        var v = File.ReadAllLines(jgw).Select(l => l.Trim()).Where(l => l.Length > 0).Take(6)
                    .Select(l => double.Parse(l.Replace(',', '.'), NumberStyles.Float, Inv)).ToArray();
        if (v.Length < 6) throw new InvalidDataException("File .jgw non valido: " + Path.GetFileName(jgw));
        int w, h;
        using (var fs = File.OpenRead(jpg)) (w, h) = DimensioniJpeg(fs);

        var txt = TrovaAccanto(jpg, ".txt");
        var meta = txt != null ? LeggiMetadati(File.ReadAllLines(txt, System.Text.Encoding.Latin1)) : null;
        string nomeMappa = meta != null && meta.NomeMappa.Length > 0 ? meta.NomeMappa : Path.GetFileNameWithoutExtension(jpg);
        // nome come nei CXF: CCCC[S]_FFFFAS (comune, sezione, foglio su 4 cifre, allegato, sviluppo); altrimenti dal nome del file o dai metadati
        string comune = "", sezione = meta?.Sezione ?? "", allegato = meta?.Allegato ?? "0", sviluppo = meta?.Sviluppo ?? "0";
        int foglio = meta?.Foglio ?? 0;
        var m = NomeStandard.Match(nomeMappa);
        if (!m.Success) m = NomeStandard.Match(Path.GetFileNameWithoutExtension(jpg));
        if (m.Success)
        {
            comune = m.Groups[1].Value.ToUpperInvariant();
            if (m.Groups[2].Value.Length > 0) sezione = m.Groups[2].Value.ToUpperInvariant();
            foglio = int.Parse(m.Groups[3].Value, Inv);
            allegato = m.Groups[4].Value.ToUpperInvariant();
            sviluppo = m.Groups[5].Value.ToUpperInvariant();
            if (!NomeStandard.IsMatch(nomeMappa)) nomeMappa = Path.GetFileNameWithoutExtension(jpg);
        }
        return new OriginaleImpianto
        {
            NomeMappa = nomeMappa, Comune = comune, NomeComune = meta?.NomeComune ?? "", Sezione = sezione, Ufficio = meta?.Ufficio ?? "",
            Foglio = foglio, Allegato = allegato, Sviluppo = sviluppo,
            Scala = meta?.Scala ?? 0, DataOrientamento = meta?.Data ?? "", ScartoMedio = meta?.ScartoMedio, ScartoMassimo = meta?.ScartoMassimo,
            FileImmagine = jpg, Larghezza = w, Altezza = h,
            A = v[0], D = v[1], B = v[2], E = v[3], C = v[4], F = v[5],
        };
    }

    /// <summary>Larghezza e altezza di un JPEG letti dall'intestazione (marcatore SOF), senza decodificare l'immagine.</summary>
    public static (int W, int H) DimensioniJpeg(Stream s)
    {
        int b1 = s.ReadByte(), b2 = s.ReadByte();
        if (b1 != 0xFF || b2 != 0xD8) throw new InvalidDataException("Il file non è un JPEG.");
        while (true)
        {
            int ff = s.ReadByte();
            while (ff == 0xFF) { ff = s.ReadByte(); if (ff != 0xFF) break; }
            if (ff < 0) break;
            int marker = ff;
            if (marker is 0xD8 or 0x01 || (marker >= 0xD0 && marker <= 0xD7)) continue;
            int hi = s.ReadByte(), lo = s.ReadByte();
            if (hi < 0 || lo < 0) break;
            int len = (hi << 8) | lo;
            if (marker is >= 0xC0 and <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
            {
                s.ReadByte(); // precisione
                int h = (s.ReadByte() << 8) | s.ReadByte();
                int w = (s.ReadByte() << 8) | s.ReadByte();
                return (w, h);
            }
            s.Seek(len - 2, SeekOrigin.Current);
        }
        throw new InvalidDataException("Dimensioni del JPEG non trovate.");
    }
}
