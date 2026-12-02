using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace CadastralMap.Core.Catasto;

/// <summary>Sistema delle coordinate di un punto della TAF.</summary>
public enum SistemaTaf { CassiniSoldner, GaussBoagaOvest, GaussBoagaEst, NonValide }

/// <summary>
/// Un punto fiduciale della Tabella Attuale dei punti Fiduciali (TAF) dell'Agenzia delle Entrate.
/// Le coordinate sono quelle ufficiali (le stesse della monografia), non la posizione disegnata in mappa.
/// </summary>
public sealed class PuntoTaf
{
    public string Comune { get; init; } = "";
    public string Sezione { get; init; } = "";
    public int Foglio { get; init; }
    /// <summary>Allegato del foglio ("" se assente, cioè allegato 0).</summary>
    public string Allegato { get; init; } = "";
    public int Numero { get; init; }
    public string Particella { get; init; } = "";
    public string Monografia { get; init; } = "";
    /// <summary>Coordinata Nord (Cassini-Soldner: X; Gauss-Boaga: N).</summary>
    public double Nord { get; init; }
    /// <summary>Coordinata Est (Cassini-Soldner: Y; Gauss-Boaga: E).</summary>
    public double Est { get; init; }
    public int Attendibilita { get; init; }
    public int FoglioOrigine { get; init; }
    public int NumeroOrigine { get; init; }
    public DateTime? Data { get; init; }
    public string Causale { get; init; } = "";
    public string MonografiaAltimetrica { get; init; } = "";
    public int? AttendibilitaAltimetrica { get; init; }
    /// <summary>Quota sul livello del mare (null se "da determinare", 9999).</summary>
    public double? Quota { get; init; }

    /// <summary>Nome come nei CXF e nelle monografie: PF12/0040 (foglio su 3 cifre + allegato).</summary>
    public string Nome => $"PF{Numero:00}/{Foglio:000}{(Allegato.Length == 0 ? "0" : Allegato)}";

    /// <summary>Vero se le coordinate catastali sono lontanissime da quelle degli altri punti del comune (dato errato nella TAF).</summary>
    public bool FuoriZona { get; set; }

    public SistemaTaf Sistema => FuoriZona ? SistemaTaf.NonValide : Taf.SistemaDi(Nord, Est);

    public string DescrizioneSistema => FuoriZona ? "coordinate fuori zona rispetto agli altri punti del comune" : Sistema switch
    {
        SistemaTaf.CassiniSoldner => "Cassini-Soldner (catastali)",
        SistemaTaf.GaussBoagaOvest => "Gauss-Boaga fuso Ovest",
        SistemaTaf.GaussBoagaEst => "Gauss-Boaga fuso Est",
        _ => "coordinate non valide",
    };
}

/// <summary>Lettura e scarico della TAF (file provinciale gratuito, aggiornato ogni mese dall'Agenzia).</summary>
public static class Taf
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Pagina dell'Agenzia che descrive la TAF e il suo tracciato.</summary>
    public const string PaginaInfo = "https://www.agenziaentrate.gov.it/portale/schede/fabbricatiterreni/punti-fiduciali/tabella-attuale-dei-punti-fiduciali-professionisti";

    /// <summary>Indirizzo di scarico della TAF di un ufficio provinciale (es. NA1 per Napoli).</summary>
    public static string UrlScarico(string ufficio) =>
        "https://www1.agenziaentrate.gov.it/servizi/TafDis/download.php?tipofile=TAF&iduff=" + Uri.EscapeDataString(ufficio);

    /// <summary>
    /// Uffici da cui provare a scaricare la TAF di una provincia: la sigla seguita da 1, e per le province nate
    /// dopo l'impianto del catasto anche quelle da cui sono state staccate.
    /// </summary>
    public static IReadOnlyList<string> UfficiPer(string sigla)
    {
        sigla = sigla.Trim().ToUpperInvariant();
        var l = new List<string> { sigla + "1" };
        string[] extra = sigla switch
        {
            "MB" => new[] { "MI" },
            "BT" => new[] { "BA", "FG" },
            "FM" => new[] { "AP" },
            "SU" => new[] { "CA", "OR" },
            "CI" or "VS" => new[] { "CA" },
            "OG" => new[] { "NU" },
            "OT" => new[] { "SS" },
            _ => Array.Empty<string>(),
        };
        l.AddRange(extra.Select(e => e + "1"));
        return l;
    }

    public static SistemaTaf SistemaDi(double nord, double est)
    {
        if (double.IsNaN(nord) || double.IsNaN(est)) return SistemaTaf.NonValide;
        if (nord > 3_900_000 && nord < 5_300_000)
        {
            if (est > 1_000_000 && est < 2_000_000) return SistemaTaf.GaussBoagaOvest;
            if (est >= 2_000_000 && est < 3_000_000) return SistemaTaf.GaussBoagaEst;
            return SistemaTaf.NonValide;
        }
        // Cassini-Soldner: distanze dall'origine del sistema catastale, entro qualche centinaio di km
        if (Math.Abs(nord) < 400_000 && Math.Abs(est) < 400_000 && !(nord == 0 && est == 0)) return SistemaTaf.CassiniSoldner;
        return SistemaTaf.NonValide;
    }

    /// <summary>Legge un file TAF (.taf o zip che lo contiene). Con <paramref name="comune"/> tiene solo quel comune.</summary>
    public static List<PuntoTaf> LeggiFile(string path, string? comune = null)
    {
        using var fs = File.OpenRead(path);
        var head = new byte[4];
        int n = fs.Read(head, 0, 4);
        fs.Position = 0;
        if (n == 4 && head[0] == 'P' && head[1] == 'K')
        {
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            var e = zip.Entries.FirstOrDefault(x => x.Name.EndsWith(".taf", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException("Lo zip non contiene un file .taf.");
            using var r = new StreamReader(e.Open(), Encoding.Latin1);
            return Leggi(r, comune);
        }
        using var tr = new StreamReader(fs, Encoding.Latin1);
        return Leggi(tr, comune);
    }

    /// <summary>Estrae il testo .taf da uno zip scaricato (o restituisce il testo se non è uno zip).</summary>
    public static string TestoDaScarico(byte[] dati)
    {
        if (dati.Length > 4 && dati[0] == 'P' && dati[1] == 'K')
        {
            using var ms = new MemoryStream(dati);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            var e = zip.Entries.FirstOrDefault(x => x.Name.EndsWith(".taf", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException("Lo zip scaricato non contiene un file .taf.");
            using var r = new StreamReader(e.Open(), Encoding.Latin1);
            return r.ReadToEnd();
        }
        string t = Encoding.Latin1.GetString(dati);
        if (t.Contains("<html", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Il sito dell'Agenzia non ha restituito una TAF per questo ufficio.");
        return t;
    }

    public static List<PuntoTaf> Leggi(TextReader r, string? comune = null)
    {
        var res = new List<PuntoTaf>();
        string? riga;
        while ((riga = r.ReadLine()) != null)
        {
            if (riga.Length < 129) continue;
            if (comune != null && !riga.StartsWith(comune, StringComparison.OrdinalIgnoreCase)) continue;
            var p = LeggiRiga(riga);
            if (p != null) res.Add(p);
        }
        SegnaFuoriZona(res);
        return res;
    }

    /// <summary>
    /// Segna i punti catastali di un comune molto lontani dagli altri (es. coordinate rimaste in un altro sistema):
    /// oltre 5 volte la distanza mediana dal centro e comunque oltre 3 km.
    /// </summary>
    public static void SegnaFuoriZona(List<PuntoTaf> punti)
    {
        foreach (var g in punti.Where(p => Taf.SistemaDi(p.Nord, p.Est) == SistemaTaf.CassiniSoldner).GroupBy(p => p.Comune))
        {
            var l = g.ToList();
            if (l.Count < 5) continue;
            double mn = Mediana(l.Select(p => p.Nord)), me = Mediana(l.Select(p => p.Est));
            var d = l.Select(p => Math.Sqrt(Math.Pow(p.Nord - mn, 2) + Math.Pow(p.Est - me, 2))).ToList();
            double soglia = Math.Max(3000, 5 * Mediana(d));
            for (int i = 0; i < l.Count; i++) l[i].FuoriZona = d[i] > soglia;
        }
    }

    private static double Mediana(IEnumerable<double> v)
    {
        var a = v.OrderBy(x => x).ToArray();
        return a.Length == 0 ? 0 : a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2;
    }

    private static string Campo(string s, int da, int a)
    {
        // posizioni del tracciato contate da 1, estremi inclusi
        if (s.Length < da) return "";
        int len = Math.Min(a, s.Length) - da + 1;
        return len <= 0 ? "" : s.Substring(da - 1, len).Trim();
    }

    private static double Num(string s) => double.TryParse(s.Replace(',', '.'), NumberStyles.Float, Inv, out var v) ? v : double.NaN;
    private static int Int(string s) => int.TryParse(s, NumberStyles.Integer, Inv, out var v) ? v : 0;

    /// <summary>Legge una riga del tracciato TAF (posizioni fisse, separate da spazi).</summary>
    public static PuntoTaf? LeggiRiga(string s)
    {
        string comune = Campo(s, 1, 4);
        if (comune.Length != 4) return null;
        int foglio = Int(Campo(s, 7, 10));
        int numero = Int(Campo(s, 14, 17));
        if (foglio <= 0 || numero <= 0) return null;
        DateTime? data = null;
        var d = Campo(s, 143, 148);
        if (d.Length == 6 && DateTime.TryParseExact(d, "ddMMyy", Inv, DateTimeStyles.None, out var dt)) data = dt;
        // parte altimetrica: in alcuni file sfasata di un carattere, quindi la quota si prende dal fondo
        double? quota = null;
        string coda = s.Length > 166 ? s[165..].TrimEnd() : "";
        int? attAlt = null;
        if (coda.Length > 0)
        {
            var pezzi = coda.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (pezzi.Length > 0 && double.TryParse(pezzi[^1], NumberStyles.Float, Inv, out var q) && q < 9998) quota = q;
            if (pezzi.Length > 1 && int.TryParse(pezzi[^2], out var aa) && aa < 100) attAlt = aa;
        }
        string monoAlt = s.Length > 166 ? Campo(s, 166, 235) : "";
        return new PuntoTaf
        {
            Comune = comune.ToUpperInvariant(),
            Sezione = Campo(s, 5, 5),
            Foglio = foglio,
            Allegato = Campo(s, 12, 12),
            Numero = numero,
            Particella = Campo(s, 19, 29),
            Monografia = Campo(s, 31, 100),
            Nord = Num(Campo(s, 102, 113)),
            Est = Num(Campo(s, 115, 126)),
            Attendibilita = Int(Campo(s, 128, 129)),
            FoglioOrigine = Int(Campo(s, 131, 134)),
            NumeroOrigine = Int(Campo(s, 138, 141)),
            Data = data,
            Causale = Campo(s, 150, 164),
            MonografiaAltimetrica = monoAlt,
            AttendibilitaAltimetrica = attAlt,
            Quota = quota,
        };
    }

    /// <summary>Descrizione breve del codice di attendibilità planimetrica.</summary>
    public static string DescriviAttendibilita(int a) => a switch
    {
        >= 1 and <= 12 => $"{a} (categorie della circolare 2/1988)",
        20 or 21 => $"{a} (punto fotografico, progetto TAF 2.0)",
        _ => a.ToString(Inv),
    };
}

/// <summary>Posizione sulla mappa (ETRF2000) di un punto della TAF.</summary>
public sealed class PosizioneTaf
{
    public PuntoTaf Punto { get; init; } = null!;
    public double? Lat { get; set; }
    public double? Lon { get; set; }
    /// <summary>Come è stata calcolata la posizione (testo per l'utente).</summary>
    public string Metodo { get; set; } = "";
    /// <summary>Distanza (m) tra la posizione TAF e il fiduciale disegnato nel CXF, se entrambi noti.</summary>
    public double? ScartoDaMappa { get; set; }
}

public static class TafPosizioni
{
    /// <summary>
    /// Porta i punti della TAF sulla mappa. I punti Cassini-Soldner usano l'aggancio (UTM → catastali) se c'è;
    /// quelli in Gauss-Boaga si convertono da Roma40 e, se nel CXF ci sono fiduciali comuni, si correggono con lo
    /// spostamento mediano rispetto a questi (la conversione con i 7 parametri sbaglia di 1-3 m).
    /// </summary>
    public static List<PosizioneTaf> Calcola(IEnumerable<PuntoTaf> punti, Func<PuntoTaf, (CadastralMap.Core.Geo.Helmert2D H, int Zona)?> aggancio,
        IReadOnlyDictionary<string, (double Lat, double Lon)> fiducialiCxf)
    {
        var res = new List<PosizioneTaf>();
        var gb = new List<(PosizioneTaf P, double Lat, double Lon)>();
        foreach (var p in punti)
        {
            var pos = new PosizioneTaf { Punto = p };
            switch (p.Sistema)
            {
                case SistemaTaf.CassiniSoldner:
                    if (aggancio(p) is { } ag)
                    {
                        var (e, n) = ag.H.Inversa(p.Est, p.Nord);
                        var (la, lo) = CadastralMap.Core.Geo.Crs.FromUtm(ag.Zona, e, n);
                        pos.Lat = la; pos.Lon = lo; pos.Metodo = "dalle coordinate catastali con l'aggancio Cassini-Soldner";
                    }
                    else pos.Metodo = "manca un aggancio Cassini-Soldner per questo comune: carica i CXF o crea l'aggancio";
                    break;
                case SistemaTaf.GaussBoagaOvest:
                case SistemaTaf.GaussBoagaEst:
                {
                    var fuso = p.Sistema == SistemaTaf.GaussBoagaEst ? CadastralMap.Core.Geo.Crs.Fuso.Est : CadastralMap.Core.Geo.Crs.Fuso.Ovest;
                    var (la, lo) = CadastralMap.Core.Geo.Crs.FromGaussBoaga(p.Est, p.Nord, fuso);
                    pos.Lat = la; pos.Lon = lo; pos.Metodo = "da Gauss-Boaga (Roma40), precisione 1-3 m";
                    gb.Add((pos, la, lo));
                    break;
                }
                default:
                    pos.Metodo = p.FuoriZona ? "coordinate della TAF fuori zona (dato da verificare)" : "coordinate della TAF non valide";
                    break;
            }
            res.Add(pos);
        }

        // correzione locale dei punti Gauss-Boaga sui fiduciali comuni con il CXF
        var diff = new List<(double DLat, double DLon)>();
        foreach (var (pp, la, lo) in gb)
            if (fiducialiCxf.TryGetValue(pp.Punto.Nome, out var c)) diff.Add((c.Lat - la, c.Lon - lo));
        if (diff.Count > 0)
        {
            double dLat = Mediana(diff.Select(d => d.DLat)), dLon = Mediana(diff.Select(d => d.DLon));
            double m = Math.Sqrt(Math.Pow(dLat * 111_000, 2) + Math.Pow(dLon * 111_000 * Math.Cos(gb[0].Lat * Math.PI / 180), 2));
            if (m < 15)
                foreach (var (pp, _, _) in gb)
                {
                    pp.Lat += dLat; pp.Lon += dLon;
                    pp.Metodo = $"da Gauss-Boaga, corretto sui {diff.Count} fiduciali in comune con il CXF";
                }
        }

        foreach (var pos in res)
            if (pos.Lat is double la && pos.Lon is double lo && fiducialiCxf.TryGetValue(pos.Punto.Nome, out var c))
                pos.ScartoDaMappa = Distanza(la, lo, c.Lat, c.Lon);
        return res;
    }

    private static double Mediana(IEnumerable<double> v)
    {
        var a = v.OrderBy(x => x).ToArray();
        return a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2;
    }

    public static double Distanza(double lat1, double lon1, double lat2, double lon2)
    {
        double dy = (lat2 - lat1) * 111_132.95;
        double dx = (lon2 - lon1) * 111_319.49 * Math.Cos((lat1 + lat2) / 2 * Math.PI / 180);
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
