using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Servizio pubblico "Interrogazione schede monografiche punti fiduciali" dell'Agenzia: elenco dei PDF di un foglio
/// (POST a risultato.php) e scarico (download.php). I nomi sono come B696-0040-12 (comune, foglio su 3 cifre + allegato, numero).
/// </summary>
public static class MonografieOnline
{
    public const string Base = "https://www1.agenziaentrate.gov.it/servizi/Monografie/";
    public const string UrlRisultato = Base + "risultato.php";

    /// <summary>Nome del file della monografia di un punto della TAF (es. B696-0040-12).</summary>
    public static string NomeFile(string comune, string sezione, int foglio, string allegato, int numero) =>
        $"{comune.ToUpperInvariant()}{sezione.Trim().ToUpperInvariant()}-{foglio:000}{(string.IsNullOrWhiteSpace(allegato) ? "0" : allegato.Trim().ToUpperInvariant())}-{numero:00}";

    /// <summary>Dati del modulo per l'elenco delle monografie di un foglio.</summary>
    public static Dictionary<string, string> Modulo(string comune, string sezione, int foglio) => new()
    {
        ["Risultato"] = "#", ["provincia"] = "", ["comune"] = "",
        ["co"] = comune.ToUpperInvariant() + sezione.Trim().ToUpperInvariant(), ["foglio"] = foglio.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>Dalla pagina dei risultati: nome del file → indirizzo assoluto di scarico.</summary>
    public static Dictionary<string, string> Collegamenti(string html)
    {
        var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Regex.Matches(html, @"href\s*=\s*[""']([^""']*download\.php\?[^""']*)[""']", RegexOptions.IgnoreCase))
        {
            string href = System.Net.WebUtility.HtmlDecode(m.Groups[1].Value);
            var n = Regex.Match(href, @"namefile=([^&]+)", RegexOptions.IgnoreCase);
            if (!n.Success) continue;
            res[Uri.UnescapeDataString(n.Groups[1].Value).ToUpperInvariant()] = new Uri(new Uri(Base), href).ToString();
        }
        return res;
    }

    /// <summary>Immagini JPEG contenute in un PDF (oggetti con filtro DCTDecode), nell'ordine del file; le piccole (loghi) escluse.</summary>
    public static List<byte[]> FotoDaPdf(byte[] pdf, int latoMinimo = 100)
    {
        var res = new List<byte[]>();
        string s = Encoding.Latin1.GetString(pdf);
        int pos = 0;
        while ((pos = s.IndexOf("/DCTDecode", pos, StringComparison.Ordinal)) >= 0)
        {
            int dict = s.LastIndexOf("<<", pos, StringComparison.Ordinal);
            int st = s.IndexOf("stream", pos, StringComparison.Ordinal);
            if (st < 0) break;
            int inizio = st + 6;
            if (inizio < s.Length && s[inizio] == '\r') inizio++;
            if (inizio < s.Length && s[inizio] == '\n') inizio++;
            int fine = s.IndexOf("endstream", inizio, StringComparison.Ordinal);
            if (fine < 0) break;
            string diz = dict >= 0 ? s.Substring(dict, st - dict) : "";
            var lm = Regex.Match(diz, @"/Length\s+(\d+)(?!\s+\d+\s+R)");
            int len = lm.Success ? int.Parse(lm.Groups[1].Value, CultureInfo.InvariantCulture) : fine - inizio;
            if (len <= 0 || inizio + len > pdf.Length) len = fine - inizio;
            var w = Regex.Match(diz, @"/Width\s+(\d+)"); var h = Regex.Match(diz, @"/Height\s+(\d+)");
            bool grande = !w.Success || !h.Success || (int.Parse(w.Groups[1].Value) >= latoMinimo && int.Parse(h.Groups[1].Value) >= latoMinimo);
            if (grande && len > 4 && pdf[inizio] == 0xFF && pdf[inizio + 1] == 0xD8)
            {
                var b = new byte[len];
                Array.Copy(pdf, inizio, b, 0, len);
                res.Add(b);
            }
            pos = fine;
        }
        return res;
    }
}

/// <summary>Una mutua distanza misurata tra due punti fiduciali (file DIS dell'Agenzia).</summary>
public sealed record DistanzaDis(string Comune1, int Foglio1, string Allegato1, int Numero1,
    string Comune2, int Foglio2, string Allegato2, int Numero2, string Protocollo, double Distanza, double? Sqm)
{
    public string Nome1 => $"PF{Numero1:00}/{Foglio1:000}{(Allegato1.Length == 0 ? "0" : Allegato1)}";
    public string Nome2 => $"PF{Numero2:00}/{Foglio2:000}{(Allegato2.Length == 0 ? "0" : Allegato2)}";
}

/// <summary>File DIS (Mutue DIStanze dei punti fiduciali): stesso scarico della TAF con tipofile=DIS.</summary>
public static class Dis
{
    public static string UrlScarico(string ufficio) =>
        "https://www1.agenziaentrate.gov.it/servizi/TafDis/download.php?tipofile=DIS&iduff=" + Uri.EscapeDataString(ufficio);

    /// <summary>Riga a posizioni fisse: comune, sezione, foglio, allegato, numero (×2), protocollo, distanza, s.q.m.</summary>
    public static DistanzaDis? LeggiRiga(string l)
    {
        if (l.Length < 62) return null;
        string S(int a, int b) => l.Length > a ? l.Substring(a, Math.Min(b, l.Length) - a).Trim() : "";
        int I(int a, int b) => int.TryParse(S(a, b), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
        double? D(int a, int b) => double.TryParse(S(a, b).Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
        string c1 = S(0, 4), c2 = S(18, 22);
        if (c1.Length != 4 || c2.Length != 4) return null;
        var dist = D(46, 62);
        if (dist == null) return null;
        return new DistanzaDis(c1.ToUpperInvariant(), I(6, 10), S(10, 11), I(11, 17), c2.ToUpperInvariant(), I(24, 28), S(28, 29), I(29, 35),
            S(36, 46), dist.Value, D(62, 75));
    }

    public static List<DistanzaDis> Leggi(TextReader r, string? comune = null)
    {
        var res = new List<DistanzaDis>();
        string? l;
        while ((l = r.ReadLine()) != null)
        {
            if (comune != null && !l.StartsWith(comune, StringComparison.OrdinalIgnoreCase) &&
                !(l.Length > 22 && l.Substring(18, 4).Equals(comune, StringComparison.OrdinalIgnoreCase))) continue;
            if (LeggiRiga(l) is { } d) res.Add(d);
        }
        return res;
    }
}

/// <summary>Esportazione della TAF di un comune in CSV (UTF-8, separatore ';' o ','), con coordinate geografiche se note.</summary>
public static class TafCsv
{
    public static string Scrivi(IEnumerable<PosizioneTaf> punti, char sep = ';')
    {
        var inv = CultureInfo.InvariantCulture;
        string Q(string s) => s.Contains(sep) || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(sep, "Nome", "Comune", "Sezione", "Foglio", "Allegato", "Numero", "Particella", "Monografia", "Nord", "Est", "Sistema",
            "Attendibilita", "FoglioOrigine", "NumeroOrigine", "Data", "Causale", "MonografiaAltimetrica", "AttendibilitaAltimetrica", "Quota",
            "Lat_ETRF2000", "Lon_ETRF2000", "DistanzaDaMappa_m", "FileMonografia"));
        foreach (var p in punti)
        {
            var t = p.Punto;
            sb.AppendLine(string.Join(sep,
                Q(t.Nome), t.Comune, Q(t.Sezione), t.Foglio.ToString(inv), Q(t.Allegato), t.Numero.ToString(inv), Q(t.Particella), Q(t.Monografia),
                t.Nord.ToString("0.000", inv), t.Est.ToString("0.000", inv), Q(t.DescrizioneSistema), t.Attendibilita.ToString(inv),
                t.FoglioOrigine.ToString(inv), t.NumeroOrigine.ToString(inv), t.Data?.ToString("yyyy-MM-dd", inv) ?? "", Q(t.Causale),
                Q(t.MonografiaAltimetrica), t.AttendibilitaAltimetrica?.ToString(inv) ?? "", t.Quota?.ToString("0.000", inv) ?? "",
                p.Lat?.ToString("0.00000000", inv) ?? "", p.Lon?.ToString("0.00000000", inv) ?? "", p.ScartoDaMappa?.ToString("0.000", inv) ?? "",
                MonografieOnline.NomeFile(t.Comune, t.Sezione, t.Foglio, t.Allegato, t.Numero) + ".pdf"));
        }
        return sb.ToString();
    }
}

/// <summary>Punto di un rilievo (nome; x; y; z; note) da rototraslare sui punti fiduciali.</summary>
public sealed class PuntoRilievo
{
    public string Nome { get; init; } = "";
    public double X { get; init; }
    public double Y { get; init; }
    public double? Z { get; init; }
    public string Note { get; init; } = "";
    /// <summary>Coordinate dopo la rototraslazione (Est, Nord nel sistema dei fiduciali).</summary>
    public double? Est { get; set; }
    public double? Nord { get; set; }
    /// <summary>Scarto sul fiduciale (m), se il punto è un fiduciale usato.</summary>
    public double? Scarto { get; set; }
}

/// <summary>
/// Rototraslazione ai minimi quadrati di un rilievo locale sui punti fiduciali (coordinate TAF): rigida (solo rotazione
/// e traslazione) o con fattore di scala. I punti del rilievo con nome di fiduciale (es. PF12/0040 o PF12) sono i punti doppi.
/// </summary>
public static class Rototraslazione
{
    public sealed record Esito(double Rotazione, double Scala, double Tx, double Ty, double Sqm, int PuntiDoppi, List<PuntoRilievo> Punti);

    /// <summary>Legge un CSV nome;x;y;z;note (separatore ; , o tab, decimali col punto o con la virgola se il separatore è ;).</summary>
    public static List<PuntoRilievo> LeggiCsv(string testo)
    {
        var res = new List<PuntoRilievo>();
        foreach (var raw in testo.Split('\n'))
        {
            var l = raw.Trim();
            if (l.Length == 0 || l.StartsWith('#')) continue;
            char sep = l.Contains(';') ? ';' : l.Contains('\t') ? '\t' : ',';
            var c = l.Split(sep).Select(x => x.Trim()).ToArray();
            if (c.Length < 3) continue;
            double? N(string s) => double.TryParse(sep == ';' ? s.Replace(',', '.') : s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
            var x = N(c[1]); var y = N(c[2]);
            if (x == null || y == null) continue; // intestazione o riga non valida
            res.Add(new PuntoRilievo { Nome = c[0], X = x.Value, Y = y.Value, Z = c.Length > 3 ? N(c[3]) : null, Note = c.Length > 4 ? c[4] : "" });
        }
        return res;
    }

    /// <summary>Numero e foglio da un nome di punto: "PF12/0040" o "PF12/0040/B696" (Pregeo) → (12, 4, ""); "PF12" → (12, null, null).</summary>
    public static (int Numero, int? Foglio, string? Allegato)? NomeFiduciale(string nome)
    {
        var m = Regex.Match(nome.Trim(), @"^PF\s*0*(\d+)(?:\s*/\s*0*(\d+?)([0-9A-Z])(?:\s*/\s*[A-Z]\d{3})?)?$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        int n = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        if (!m.Groups[2].Success) return (n, null, null);
        string all = m.Groups[3].Value.ToUpperInvariant();
        return (n, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), all == "0" ? "" : all);
    }

    /// <summary>
    /// Calcola la trasformazione. <paramref name="doppi"/>: per ogni nome di punto del rilievo, le coordinate (Est, Nord) del fiduciale.
    /// Con <paramref name="conScala"/> falso la scala è 1 (rototraslazione rigida).
    /// </summary>
    /// <summary>Applica la trasformazione calcolata a un punto qualsiasi.</summary>
    public static (double Est, double Nord) Applica(Esito es, double x, double y)
    {
        double r = es.Rotazione * Math.PI / 180, a = es.Scala * Math.Cos(r), b = es.Scala * Math.Sin(r);
        return (a * x - b * y + es.Tx, b * x + a * y + es.Ty);
    }

    public static Esito? Calcola(List<PuntoRilievo> punti, IReadOnlyDictionary<string, (double Est, double Nord)> doppi, bool conScala)
    {
        var c = punti.Where(p => doppi.ContainsKey(p.Nome)).ToList();
        if (c.Count < 2) return null;
        double xm = c.Average(p => p.X), ym = c.Average(p => p.Y);
        double em = c.Average(p => doppi[p.Nome].Est), nm = c.Average(p => doppi[p.Nome].Nord);
        double sxx = 0, sxy = 0, ss = 0;
        foreach (var p in c)
        {
            double dx = p.X - xm, dy = p.Y - ym, de = doppi[p.Nome].Est - em, dn = doppi[p.Nome].Nord - nm;
            sxx += dx * de + dy * dn;  // a
            sxy += dx * dn - dy * de;  // b
            ss += dx * dx + dy * dy;
        }
        double rot = Math.Atan2(sxy, sxx);
        double scala = conScala ? Math.Sqrt(sxx * sxx + sxy * sxy) / ss : 1.0;
        double a = scala * Math.Cos(rot), b = scala * Math.Sin(rot);
        double tx = em - (a * xm - b * ym), ty = nm - (b * xm + a * ym);
        double sq = 0;
        foreach (var p in punti)
        {
            p.Est = a * p.X - b * p.Y + tx;
            p.Nord = b * p.X + a * p.Y + ty;
            if (doppi.TryGetValue(p.Nome, out var d))
            {
                p.Scarto = Math.Sqrt(Math.Pow(p.Est.Value - d.Est, 2) + Math.Pow(p.Nord.Value - d.Nord, 2));
                sq += p.Scarto.Value * p.Scarto.Value;
            }
        }
        int gdl = 2 * c.Count - (conScala ? 4 : 3);
        double sqm = gdl > 0 ? Math.Sqrt(sq / gdl) : 0;
        return new Esito(rot * 180 / Math.PI, scala, tx, ty, sqm, c.Count, punti);
    }
}

/// <summary>
/// Controllo dei punti fiduciali di un rilievo: per ogni coppia di fiduciali misurati, la distanza del rilievo confrontata con
/// quella ricavata dalle coordinate TAF e con la mutua distanza del file DIS dell'Agenzia. È un aiuto a individuare un fiduciale
/// sbagliato o spostato prima di elaborare il libretto in Pregeo, non il controllo di accettazione di Pregeo.
/// </summary>
public static class ControlloFiduciali
{
    public sealed record Coppia(string Pf1, string Pf2, double Misurata, double? Taf, double? Dis, double? SqmDis)
    {
        public double? DiffTaf => Taf is double t ? Misurata - t : null;
        public double? DiffDis => Dis is double d ? Misurata - d : null;
    }

    public sealed record Esito(List<Coppia> Coppie, List<string> NonInTaf, List<string> Fiduciali);

    /// <param name="foglioPredefinito">foglio per i fiduciali chiamati solo PFnn</param>
    public static Esito Confronta(IReadOnlyList<PuntoRilievo> punti, IReadOnlyList<PuntoTaf> taf, IReadOnlyList<DistanzaDis> dis, string comune, int? foglioPredefinito)
    {
        var pf = new List<(PuntoRilievo P, int Numero, int Foglio, string Allegato, PuntoTaf? T)>();
        var nonInTaf = new List<string>();
        foreach (var p in punti)
        {
            if (Rototraslazione.NomeFiduciale(p.Nome) is not { } nf) continue;
            int? fg = nf.Foglio ?? foglioPredefinito;
            if (fg == null) { nonInTaf.Add(p.Nome + " (foglio sconosciuto)"); continue; }
            string all = nf.Allegato ?? "";
            if (all == "0") all = "";
            var t = taf.FirstOrDefault(x => x.Comune == comune && x.Numero == nf.Numero && x.Foglio == fg && (x.Allegato == all || (x.Allegato == "0" && all == "")));
            if (t == null) nonInTaf.Add(p.Nome);
            if (pf.Any(x => x.Numero == nf.Numero && x.Foglio == fg && x.Allegato == all)) continue;
            pf.Add((p, nf.Numero, fg.Value, all, t));
        }
        static string A(string a) => a == "0" ? "" : a;
        var coppie = new List<Coppia>();
        for (int i = 0; i < pf.Count; i++)
            for (int j = i + 1; j < pf.Count; j++)
            {
                var a = pf[i]; var b = pf[j];
                double dm = Math.Sqrt(Math.Pow(a.P.X - b.P.X, 2) + Math.Pow(a.P.Y - b.P.Y, 2));
                double? dt = a.T != null && b.T != null ? Math.Sqrt(Math.Pow(a.T.Est - b.T.Est, 2) + Math.Pow(a.T.Nord - b.T.Nord, 2)) : null;
                bool Uguale(DistanzaDis d, bool inverso) => inverso
                    ? d.Numero1 == b.Numero && d.Foglio1 == b.Foglio && A(d.Allegato1) == b.Allegato && d.Numero2 == a.Numero && d.Foglio2 == a.Foglio && A(d.Allegato2) == a.Allegato
                    : d.Numero1 == a.Numero && d.Foglio1 == a.Foglio && A(d.Allegato1) == a.Allegato && d.Numero2 == b.Numero && d.Foglio2 == b.Foglio && A(d.Allegato2) == b.Allegato;
                var dd = dis.FirstOrDefault(d => d.Comune1 == comune && d.Comune2 == comune && (Uguale(d, false) || Uguale(d, true)));
                string n1 = $"PF{a.Numero:00}/{a.Foglio:000}{(a.Allegato.Length == 0 ? "0" : a.Allegato)}", n2 = $"PF{b.Numero:00}/{b.Foglio:000}{(b.Allegato.Length == 0 ? "0" : b.Allegato)}";
                coppie.Add(new Coppia(n1, n2, dm, dt, dd?.Distanza, dd?.Sqm));
            }
        return new Esito(coppie, nonInTaf, pf.Select(x => x.P.Nome).ToList());
    }
}
