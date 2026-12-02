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
    public string Comune { get; init; } = "";
    public string NomeComune { get; init; } = "";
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

    /// <summary>
    /// Copia in <paramref name="cartella"/> gli originali contenuti in uno zip (anche con zip annidati) o una coppia JPG+JGW,
    /// e li restituisce letti.
    /// </summary>
    public static List<OriginaleImpianto> Importa(string path, string cartella)
    {
        Directory.CreateDirectory(cartella);
        var res = new List<OriginaleImpianto>();
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var fs = File.OpenRead(path);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            EstraiDaZip(zip, cartella, res, 0);
        }
        else
        {
            string jpg = path;
            string? jgw = TrovaAccanto(jpg, ".jgw") ?? TrovaAccanto(jpg, ".jpw") ?? TrovaAccanto(jpg, ".wld");
            if (jgw == null) throw new InvalidDataException("Manca il file di georeferenziazione (.jgw) accanto all'immagine.");
            string nome = Path.GetFileNameWithoutExtension(jpg);
            string dj = Path.Combine(cartella, nome + ".jpg");
            if (!string.Equals(Path.GetFullPath(dj), Path.GetFullPath(jpg), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(jpg, dj, true);
                File.Copy(jgw, Path.Combine(cartella, nome + ".jgw"), true);
                var txt = TrovaAccanto(jpg, ".txt");
                if (txt != null) File.Copy(txt, Path.Combine(cartella, nome + ".txt"), true);
            }
            res.Add(Leggi(dj));
        }
        return res;
    }

    private static string? TrovaAccanto(string file, string ext)
    {
        string p = Path.ChangeExtension(file, ext);
        if (File.Exists(p)) return p;
        string up = Path.ChangeExtension(file, ext.ToUpperInvariant());
        return File.Exists(up) ? up : null;
    }

    private static void EstraiDaZip(ZipArchive zip, string cartella, List<OriginaleImpianto> res, int livello)
    {
        if (livello > 4) return;
        foreach (var e in zip.Entries)
        {
            if (e.FullName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var ms = new MemoryStream();
                using (var s = e.Open()) s.CopyTo(ms);
                ms.Position = 0;
                using var inner = new ZipArchive(ms, ZipArchiveMode.Read);
                EstraiDaZip(inner, cartella, res, livello + 1);
            }
        }
        var jpgs = zip.Entries.Where(e => e.Name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var j in jpgs)
        {
            string nome = Path.GetFileNameWithoutExtension(j.Name);
            // nomi puliti: niente percorsi dallo zip
            nome = new string(nome.Where(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-').ToArray());
            if (nome.Length == 0) continue;
            var w = zip.Entries.FirstOrDefault(x => string.Equals(Path.GetFileNameWithoutExtension(x.Name), Path.GetFileNameWithoutExtension(j.Name), StringComparison.OrdinalIgnoreCase)
                                                 && (x.Name.EndsWith(".jgw", StringComparison.OrdinalIgnoreCase) || x.Name.EndsWith(".jpw", StringComparison.OrdinalIgnoreCase) || x.Name.EndsWith(".wld", StringComparison.OrdinalIgnoreCase)));
            if (w == null) continue;
            var t = zip.Entries.FirstOrDefault(x => string.Equals(Path.GetFileNameWithoutExtension(x.Name), Path.GetFileNameWithoutExtension(j.Name), StringComparison.OrdinalIgnoreCase)
                                                 && x.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));
            string dj = Path.Combine(cartella, nome + ".jpg");
            j.ExtractToFile(dj, true);
            w.ExtractToFile(Path.Combine(cartella, nome + ".jgw"), true);
            if (t != null) t.ExtractToFile(Path.Combine(cartella, nome + ".txt"), true);
            res.Add(Leggi(dj));
        }
    }

    /// <summary>Legge un originale già sul disco (JPG con JGW e, se c'è, TXT accanto).</summary>
    public static OriginaleImpianto Leggi(string jpg)
    {
        string jgw = TrovaAccanto(jpg, ".jgw") ?? TrovaAccanto(jpg, ".jpw") ?? TrovaAccanto(jpg, ".wld")
                     ?? throw new InvalidDataException("Manca il file .jgw di " + Path.GetFileName(jpg));
        var v = File.ReadAllLines(jgw).Select(l => l.Trim()).Where(l => l.Length > 0)
                    .Select(l => double.Parse(l.Replace(',', '.'), NumberStyles.Float, Inv)).ToArray();
        if (v.Length < 6) throw new InvalidDataException("File .jgw non valido: " + Path.GetFileName(jgw));
        int w, h;
        using (var fs = File.OpenRead(jpg)) (w, h) = DimensioniJpeg(fs);

        string nomeMappa = Path.GetFileNameWithoutExtension(jpg);
        string nomeComune = "";
        int scala = 0; string data = ""; double? medio = null, massimo = null;
        var txt = TrovaAccanto(jpg, ".txt");
        if (txt != null)
        {
            foreach (var riga in File.ReadAllLines(txt, System.Text.Encoding.Latin1))
            {
                var c = riga.Split('|');
                if (c.Length < 10 || c[0].StartsWith("Nome", StringComparison.OrdinalIgnoreCase)) continue;
                // Nome mappa|Comune|Sezione|Foglio|Allegato|Sviluppo|Scala|Data|Ricampionato|Coppie|Scarto max|Scarto medio|Dev. std
                nomeMappa = c[0].Trim();
                nomeComune = c[1].Trim();
                int off = int.TryParse(c[2].Trim(), out _) ? 0 : 1; // la sezione ("_" se assente) può mancare
                int.TryParse(c[5 + off].Trim(), out scala);
                data = c[6 + off].Trim();
                if (double.TryParse(c[9 + off].Trim(), NumberStyles.Float, Inv, out var mx)) massimo = mx;
                if (double.TryParse(c[10 + off].Trim(), NumberStyles.Float, Inv, out var md)) medio = md;
                break;
            }
        }
        // nome come nei CXF: CCCC_FFFFAS (comune, foglio su 4 cifre, allegato, sviluppo)
        string comune = "", allegato = "0", sviluppo = "0"; int foglio = 0;
        var m = System.Text.RegularExpressions.Regex.Match(nomeMappa, @"^([A-Z]\d{3})[A-Z]?_(\d{4})([0-9A-Z])([0-9A-Z])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success)
        {
            comune = m.Groups[1].Value.ToUpperInvariant();
            foglio = int.Parse(m.Groups[2].Value, Inv);
            allegato = m.Groups[3].Value.ToUpperInvariant();
            sviluppo = m.Groups[4].Value.ToUpperInvariant();
        }
        return new OriginaleImpianto
        {
            NomeMappa = nomeMappa, Comune = comune, NomeComune = nomeComune, Foglio = foglio, Allegato = allegato, Sviluppo = sviluppo,
            Scala = scala, DataOrientamento = data, ScartoMedio = medio, ScartoMassimo = massimo,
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
