using System.Globalization;
using System.IO.Compression;
using System.Text;
using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

/// <summary>Sistema delle coordinate di un file CXF, riconosciuto dai valori.</summary>
public enum SistemaCxf { CatastaleLocale, Utm, GaussBoaga, Geografico }

public sealed class CxfBordo
{
    public string Codice { get; init; } = "";
    /// <summary>PARTICELLA, FABBRICATO (codice con "+"), STRADA, ACQUA o CONFINE (bordo del foglio).</summary>
    public string Tipo { get; init; } = "";
    public List<PointD[]> Anelli { get; } = new();
}

public sealed record CxfTesto(string Testo, double Dimensione, double Angolo, double X, double Y);
public sealed record CxfSimbolo(string Codice, double Angolo, double X, double Y);
public sealed record CxfLinea(string Tipo, PointD[] Punti);

public sealed class CxfFiduciale
{
    public string Numero { get; init; } = "";
    public string CodiceSimbolo { get; init; } = "";
    public double X { get; init; }
    public double Y { get; init; }
}

/// <summary>Foglio di mappa in formato CXF (Agenzia delle Entrate): bordi, testi, simboli, fiduciali, linee.</summary>
public sealed class CxfFoglio
{
    public string Intestazione { get; set; } = "";
    public string NomeMappa { get; set; } = "";
    public string ScalaOriginaria { get; set; } = "";
    public List<CxfBordo> Bordi { get; } = new();
    public List<CxfFiduciale> Fiduciali { get; } = new();
    public List<CxfTesto> TestiCxf { get; } = new();
    public List<CxfSimbolo> SimboliCxf { get; } = new();
    public List<CxfLinea> LineeCxf { get; } = new();
    public int Testi => TestiCxf.Count;
    public int Simboli => SimboliCxf.Count;
    public int Linee => LineeCxf.Count;
    /// <summary>Metadati (file TXT nello zip dell'Agenzia), se presenti.</summary>
    public string? Metadati { get; set; }
    public string? NomeFile { get; set; }

    public IEnumerable<CxfBordo> Particelle => Bordi.Where(b => b.Tipo == "PARTICELLA");

    /// <summary>Riferimento del foglio (es. B696_000400) e numero del foglio, se il nome segue lo schema catastale.</summary>
    public string CodiceComune => NomeMappa.Length >= 4 ? NomeMappa[..4] : "";
    public int? NumeroFoglio => NomeMappa.Length >= 9 && int.TryParse(NomeMappa.AsSpan(5, 4), out int f) ? f : null;

    public SistemaCxf Sistema
    {
        get
        {
            var p = Bordi.SelectMany(b => b.Anelli).SelectMany(r => r).Take(2000).ToList();
            if (p.Count == 0) p = Fiduciali.Select(f => new PointD(f.X, f.Y)).ToList();
            if (p.Count == 0) return SistemaCxf.CatastaleLocale;
            double mx = p.Average(q => q.X), my = p.Average(q => q.Y);
            if (Math.Abs(mx) <= 90 && Math.Abs(my) <= 90) return SistemaCxf.Geografico;
            bool nordY = my > 3.9e6 && my < 5.3e6, nordX = mx > 3.9e6 && mx < 5.3e6;
            double est = nordY ? mx : my;
            if ((nordY || nordX) && est > 1.0e6 && est < 2.7e6) return SistemaCxf.GaussBoaga;
            if ((nordY || nordX) && est > 1.0e5 && est < 9.0e5) return SistemaCxf.Utm;
            return SistemaCxf.CatastaleLocale;
        }
    }

    public static string NomeSistema(SistemaCxf s) => s switch
    {
        SistemaCxf.CatastaleLocale => "coordinate catastali (Cassini-Soldner)",
        SistemaCxf.Utm => "UTM",
        SistemaCxf.GaussBoaga => "Gauss-Boaga",
        _ => "coordinate geografiche",
    };

    /// <summary>Legge uno o più fogli da un file .cxf o da uno zip dell'Agenzia (con eventuale TXT di metadati).</summary>
    public static List<CxfFoglio> LeggiFile(string path)
    {
        var res = new List<CxfFoglio>();
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(path);
            string? meta = null;
            foreach (var e in zip.Entries.Where(e => e.FullName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
            {
                using var r = new StreamReader(e.Open(), Encoding.Latin1);
                meta = (meta == null ? "" : meta + "\n") + r.ReadToEnd();
            }
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith(".cxf", StringComparison.OrdinalIgnoreCase))
                {
                    using var r = new StreamReader(e.Open(), Encoding.Latin1);
                    var f = LeggiTesto(r.ReadToEnd());
                    f.Metadati = meta; f.NomeFile = Path.GetFileName(path) + " → " + e.Name;
                    res.Add(f);
                }
                else if (e.FullName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    // zip annidati
                    string tmp = Path.Combine(Path.GetTempPath(), "cadastral-map-" + Guid.NewGuid().ToString("N") + ".zip");
                    e.ExtractToFile(tmp, true);
                    try { res.AddRange(LeggiFile(tmp)); } finally { try { File.Delete(tmp); } catch { } }
                }
            }
        }
        else
        {
            var f = LeggiTesto(File.ReadAllText(path, Encoding.Latin1));
            f.NomeFile = Path.GetFileName(path);
            res.Add(f);
        }
        return res;
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Testo originale del file (per salvarne una copia).</summary>
    public string? Testo { get; set; }

    public static CxfFoglio LeggiTesto(string testo)
    {
        var f = Leggi(new StringReader(testo));
        f.Testo = testo;
        return f;
    }

    public static CxfFoglio Leggi(TextReader r)
    {
        var f = new CxfFoglio();
        string? Next()
        {
            string? l;
            while ((l = r.ReadLine()) != null)
            {
                l = l.Trim().TrimEnd('\\').Trim();
                if (l.Length > 0) return l;
            }
            return null;
        }
        string Req() => Next() ?? throw new InvalidDataException("File CXF troncato.");
        double D() => double.Parse(Req().Replace(',', '.'), NumberStyles.Float, Inv);
        int I() => (int)Math.Round(D());

        f.Intestazione = Req();
        if (!f.Intestazione.StartsWith("MAPPA", StringComparison.OrdinalIgnoreCase) && !f.Intestazione.StartsWith("QUADRO", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Non è un file CXF del catasto (manca l'intestazione MAPPA).");
        f.NomeMappa = Req();
        f.ScalaOriginaria = Req();

        string? tag;
        while ((tag = Next()) != null)
        {
            switch (tag.ToUpperInvariant())
            {
                case "BORDO":
                {
                    string codice = Req();
                    Req(); Req(); Req(); Req(); Req(); Req(); // dimensione, angolo, posizione testo, punto interno
                    int isole = I();
                    int nv = I();
                    var dimIsole = new List<int>();
                    for (int i = 0; i < isole; i++) dimIsole.Add(I());
                    var pts = new PointD[nv];
                    for (int i = 0; i < nv; i++) { double x = D(), y = D(); pts[i] = new PointD(x, y); }
                    var b = new CxfBordo { Codice = codice, Tipo = TipoBordo(codice, f.NomeMappa) };
                    int nExt = nv - dimIsole.Sum();
                    if (nExt < 0) nExt = nv;
                    b.Anelli.Add(pts[..nExt]);
                    int k = nExt;
                    foreach (int n in dimIsole)
                    {
                        if (k + n > nv) break;
                        b.Anelli.Add(pts[k..(k + n)]);
                        k += n;
                    }
                    f.Bordi.Add(b);
                    break;
                }
                case "TESTO":
                {
                    string t = Req(); double dim = D(), ang = D(), x = D(), y = D();
                    f.TestiCxf.Add(new CxfTesto(t, dim, ang, x, y));
                    break;
                }
                case "SIMBOLO":
                {
                    string c = Req(); double ang = D(), x = D(), y = D();
                    f.SimboliCxf.Add(new CxfSimbolo(c, ang, x, y));
                    break;
                }
                case "FIDUCIALE":
                {
                    string num = Req(), sim = Req();
                    double x = D(), y = D();
                    Req(); Req(); // punto di rappresentazione
                    f.Fiduciali.Add(new CxfFiduciale { Numero = num, CodiceSimbolo = sim, X = x, Y = y });
                    break;
                }
                case "LINEA":
                {
                    string tipo = Req();
                    int nv = I();
                    var pts = new PointD[nv];
                    for (int i = 0; i < nv; i++) { double x = D(), y = D(); pts[i] = new PointD(x, y); }
                    f.LineeCxf.Add(new CxfLinea(tipo, pts));
                    break;
                }
                case "EOF": return f;
                default: throw new InvalidDataException($"Elemento CXF sconosciuto: {tag}");
            }
        }
        return f;
    }

    private static string TipoBordo(string codice, string nomeMappa)
    {
        if (codice.Length == 11 || codice.Equals(nomeMappa, StringComparison.OrdinalIgnoreCase)) return "CONFINE";
        if (codice.Equals("STRADA", StringComparison.OrdinalIgnoreCase)) return "STRADA";
        if (codice.Equals("ACQUA", StringComparison.OrdinalIgnoreCase)) return "ACQUA";
        if (codice.EndsWith('+')) return "FABBRICATO";
        return "PARTICELLA";
    }

    /// <summary>Nome del fiduciale come nelle monografie: PF12/0040.</summary>
    public string NomeFiduciale(CxfFiduciale pf)
    {
        string n = pf.Numero.Trim();
        // il codice del foglio nei fiduciali è il foglio su 3 cifre seguito dall'allegato: B696_000400 → 0040
        if (int.TryParse(n, out int k) && NumeroFoglio is int fg && NomeMappa.Length >= 10) return $"PF{k:00}/{fg:000}{NomeMappa[9]}";
        return n.StartsWith("PF", StringComparison.OrdinalIgnoreCase) ? n : "PF" + n;
    }
}
