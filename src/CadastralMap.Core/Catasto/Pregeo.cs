using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Libretto delle misure di Pregeo (righe con campi separati da "|"):
/// 0 intestazione, 1 stazione celerimetrica (nome|altezza strumento|note), 2 punto battuto
/// (nome|direzione azimutale|zenitale|distanza inclinata|altezza prisma|note, oppure nome|azimutale|distanza ridotta|note),
/// 4 allineamento (p0|p1), 5 punto per allineamento e squadro (nome|ascissa|ordinata|note).
/// Le righe GPS (componenti con la virgola) non sono trattate. Codice scritto da capo; idee dal plugin topog4qgis.
/// </summary>
public static class Pregeo
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public sealed record Esito(List<PuntoRilievo> Punti, List<string> Avvisi, int Stazioni);

    private static double? N(string s) =>
        double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, Inv, out var v) ? v : null;

    /// <summary>Righe del libretto da un file .dat (o .txt) oppure dal PDF di Pregeo; null se il PDF non contiene il libretto.</summary>
    public static List<string>? Righe(byte[] dati)
    {
        if (dati.Length > 4 && Encoding.ASCII.GetString(dati, 0, 4) == "%PDF") return RigheDaPdf(dati);
        string t;
        try { t = new UTF8Encoding(false, true).GetString(dati); } catch { t = Encoding.Latin1.GetString(dati); }
        return Taglia(t.Split('\n').Select(l => l.TrimEnd('\r')).ToList());
    }

    /// <summary>Il libretto finisce alla riga 6 della relazione tecnica.</summary>
    private static List<string> Taglia(List<string> righe)
    {
        int fine = righe.FindIndex(l => l.StartsWith("6|") && l.ToUpperInvariant().Contains("RELAZIONE") && l.ToUpperInvariant().Contains("TECNICA"));
        return fine >= 0 ? righe.Take(fine).ToList() : righe;
    }

    /// <summary>
    /// Nel PDF di Pregeo il libretto è il testo di un'annotazione tra [TAG1000] e [/TAG1000], con le righe separate da &lt;nr&gt;.
    /// Si cerca nel file così com'è e negli stream compressi.
    /// </summary>
    public static List<string>? RigheDaPdf(byte[] pdf)
    {
        foreach (var testo in TestiPdf(pdf))
        {
            int a = testo.IndexOf("[TAG1000]", StringComparison.Ordinal);
            if (a < 0) continue;
            int b = testo.IndexOf("[/TAG1000]", a, StringComparison.Ordinal);
            string corpo = b > a ? testo.Substring(a + 9, b - a - 9) : testo[(a + 9)..];
            corpo = SenzaEscape(corpo);
            var righe = corpo.Split("<nr>").Select(r => r.Trim('\r', '\n')).Where(r => r.Length > 0).ToList();
            if (righe.Count > 0) return Taglia(righe);
        }
        return null;
    }

    private static IEnumerable<string> TestiPdf(byte[] pdf)
    {
        string grezzo = Encoding.Latin1.GetString(pdf);
        yield return grezzo;
        // stringhe esadecimali UTF-16 (<FEFF…>) nelle annotazioni
        foreach (Match m in Regex.Matches(grezzo, @"<FEFF([0-9A-Fa-f\s]+)>"))
        {
            var hex = Regex.Replace(m.Groups[1].Value, @"\s", "");
            if (hex.Length % 4 != 0) continue;
            var b = Convert.FromHexString(hex);
            yield return Encoding.BigEndianUnicode.GetString(b);
        }
        int pos = 0;
        while ((pos = grezzo.IndexOf("stream", pos, StringComparison.Ordinal)) >= 0)
        {
            int inizio = pos + 6;
            if (inizio < grezzo.Length && grezzo[inizio] == '\r') inizio++;
            if (inizio < grezzo.Length && grezzo[inizio] == '\n') inizio++;
            int fine = grezzo.IndexOf("endstream", inizio, StringComparison.Ordinal);
            if (fine < 0) yield break;
            pos = fine + 9;
            string? s = null;
            try
            {
                using var ms = new MemoryStream(pdf, inizio, fine - inizio);
                using var z = new ZLibStream(ms, CompressionMode.Decompress);
                using var o = new MemoryStream();
                z.CopyTo(o);
                s = Encoding.Latin1.GetString(o.ToArray());
            }
            catch { }
            if (s != null && s.Contains("TAG1000")) yield return s;
        }
    }

    /// <summary>Toglie gli escape delle stringhe PDF (\( \) \\ \n \r \t) e il BOM UTF-16 se presente.</summary>
    private static string SenzaEscape(string s)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\\' && i + 1 < s.Length)
            {
                char d = s[++i];
                sb.Append(d switch { 'n' => '\n', 'r' => '\r', 't' => '\t', _ => d });
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Calcola le coordinate locali del rilievo. La prima stazione fa da riferimento (origine nella stazione,
    /// direzione zero dell'azimutale sull'asse x, angoli in senso orario); le altre stazioni si collegano con
    /// una rototraslazione rigida sui punti in comune (la stazione stessa conta come punto in comune).
    /// </summary>
    public static Esito Calcola(IEnumerable<string> righe, double giro = 400)
    {
        var avvisi = new List<string>();
        var stazioni = new List<(string Nome, double Hs, List<(string Nome, double X, double Y, double? Z, string Note)> Punti)>();
        var allineamenti = new List<(string P, string P0, string P1, double A, double S, string Note)>();
        string? p0 = null, p1 = null;
        int gps = 0;
        foreach (var r in righe)
        {
            var c = r.Split('|');
            if (c.Length < 2) continue;
            switch (c[0].Trim())
            {
                case "1":
                    if (c.Length > 2 && c[2].Contains(',')) { gps++; break; }
                    stazioni.Add((c[1].Trim(), N(c.ElementAtOrDefault(2) ?? "") ?? 0, new()));
                    break;
                case "2":
                {
                    if (c.Length > 2 && c[2].Contains(',')) { gps++; break; }
                    if (stazioni.Count == 0) { avvisi.Add("Punto battuto prima di una stazione: " + r); break; }
                    var campi = c.Skip(1).ToList();
                    if (campi.Count > 0 && campi[^1].Length == 0) campi.RemoveAt(campi.Count - 1);
                    string nome = campi[0].Trim();
                    double? az = N(campi.ElementAtOrDefault(1) ?? "");
                    if (az == null) { avvisi.Add("Riga non letta: " + r); break; }
                    double dr; double? z = null; string note;
                    double? zen = N(campi.ElementAtOrDefault(2) ?? ""), d3 = N(campi.ElementAtOrDefault(3) ?? "");
                    if (campi.Count >= 5 && zen != null && d3 != null)
                    {
                        // con altimetria: azimutale, zenitale, distanza inclinata, altezza prisma
                        double av = zen.Value / giro * 2 * Math.PI;
                        dr = d3.Value * Math.Abs(Math.Sin(av));
                        double hp = N(campi.ElementAtOrDefault(4) ?? "") ?? 0;
                        z = stazioni[^1].Hs + d3.Value * Math.Cos(av) - hp;
                        note = campi.ElementAtOrDefault(5) ?? "";
                    }
                    else if (zen != null)
                    {
                        dr = zen.Value; // senza altimetria: il terzo campo è la distanza ridotta
                        note = campi.ElementAtOrDefault(3) ?? "";
                    }
                    else { avvisi.Add("Riga non letta: " + r); break; }
                    double ah = -az.Value / giro * 2 * Math.PI;
                    stazioni[^1].Punti.Add((nome, dr * Math.Cos(ah), dr * Math.Sin(ah), z, note.Trim()));
                    break;
                }
                case "4":
                    p0 = c[1].Trim(); p1 = c.Length > 2 ? c[2].Trim() : null;
                    break;
                case "5":
                    if (p0 != null && p1 != null && c.Length > 3 && N(c[2]) is double a && N(c[3]) is double s)
                        allineamenti.Add((c[1].Trim(), p0, p1, a, s, c.ElementAtOrDefault(4)?.Trim() ?? ""));
                    break;
            }
        }
        if (gps > 0) avvisi.Add($"{gps} righe GPS non trattate.");

        // collegamento delle stazioni
        var coord = new Dictionary<string, (double X, double Y, double? Z, string Note, int Volte)>(StringComparer.OrdinalIgnoreCase);
        void Aggiungi(string n, double x, double y, double? z, string note)
        {
            if (coord.TryGetValue(n, out var v))
                coord[n] = ((v.X * v.Volte + x) / (v.Volte + 1), (v.Y * v.Volte + y) / (v.Volte + 1), v.Z ?? z, v.Note.Length > 0 ? v.Note : note, v.Volte + 1);
            else coord[n] = (x, y, z, note, 1);
        }
        var risolte = new HashSet<int>();
        if (stazioni.Count > 0)
        {
            var s0 = stazioni[0];
            Aggiungi(s0.Nome, 0, 0, 0, "stazione");
            foreach (var p in s0.Punti) Aggiungi(p.Nome, p.X, p.Y, p.Z, p.Note);
            risolte.Add(0);
        }
        bool avanti = true;
        while (avanti)
        {
            avanti = false;
            for (int i = 0; i < stazioni.Count; i++)
            {
                if (risolte.Contains(i)) continue;
                var st = stazioni[i];
                var locali = st.Punti.Select(p => new PuntoRilievo { Nome = p.Nome, X = p.X, Y = p.Y, Z = p.Z, Note = p.Note }).ToList();
                locali.Insert(0, new PuntoRilievo { Nome = st.Nome, X = 0, Y = 0, Z = 0, Note = "stazione" });
                var doppi = locali.Where(p => coord.ContainsKey(p.Nome)).GroupBy(p => p.Nome, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => (coord[g.Key].X, coord[g.Key].Y), StringComparer.OrdinalIgnoreCase);
                if (doppi.Count < 2) continue;
                var es = Rototraslazione.Calcola(locali, doppi, false);
                if (es == null) continue;
                if (es.Sqm > 0.10) avvisi.Add($"Stazione {st.Nome}: collegamento con scarto {es.Sqm.ToString("0.000", Inv)} m sui punti in comune.");
                double dz = 0;
                var conZ = locali.Where(p => p.Z != null && coord.TryGetValue(p.Nome, out var cz) && cz.Z != null).ToList();
                if (conZ.Count > 0) dz = conZ.Average(p => coord[p.Nome].Z!.Value - p.Z!.Value);
                foreach (var p in locali) Aggiungi(p.Nome, p.Est!.Value, p.Nord!.Value, p.Z + dz, p.Note);
                risolte.Add(i); avanti = true;
            }
        }
        foreach (var i in Enumerable.Range(0, stazioni.Count).Where(i => !risolte.Contains(i)))
            avvisi.Add($"Stazione {stazioni[i].Nome}: meno di 2 punti in comune con le altre, non collegata.");

        // allineamenti e squadri: ascissa lungo p0→p1, ordinata positiva a destra
        foreach (var al in allineamenti)
        {
            if (!coord.TryGetValue(al.P0, out var a) || !coord.TryGetValue(al.P1, out var b)) { avvisi.Add($"Allineamento {al.P0}-{al.P1}: estremi non noti."); continue; }
            double lx = b.X - a.X, ly = b.Y - a.Y, l = Math.Sqrt(lx * lx + ly * ly);
            if (l < 1e-9) continue;
            double ux = lx / l, uy = ly / l;
            Aggiungi(al.P, a.X + ux * al.A + uy * al.S, a.Y + uy * al.A - ux * al.S, null, al.Note);
        }

        var punti = coord.Select(kv => new PuntoRilievo { Nome = kv.Key, X = kv.Value.X, Y = kv.Value.Y, Z = kv.Value.Z, Note = kv.Value.Note }).ToList();
        return new Esito(punti, avvisi, risolte.Count);
    }

    /// <summary>
    /// Scrive un libretto Pregeo con una stazione e i punti battuti ricavati dalle coordinate (azimutale in gradi centesimali,
    /// orario dall'asse x; zenitale 100 se manca la quota). Va controllato in Pregeo prima dell'uso.
    /// </summary>
    public static string Scrivi(IReadOnlyList<PuntoRilievo> punti, string stazione, string comune, string foglio, string particella, string tecnico, DateTime data)
    {
        var s = punti.FirstOrDefault(p => string.Equals(p.Nome, stazione, StringComparison.OrdinalIgnoreCase)) ?? punti[0];
        var sb = new StringBuilder();
        sb.Append($"0|{data:dd/MM/yyyy}||{comune}|{foglio}|{particella}|{tecnico}|||\r\n");
        sb.Append($"1|{s.Nome}|0.000|stazione da coordinate|\r\n");
        foreach (var p in punti)
        {
            if (ReferenceEquals(p, s)) continue;
            double dx = p.X - s.X, dy = p.Y - s.Y, dr = Math.Sqrt(dx * dx + dy * dy);
            double az = -Math.Atan2(dy, dx) * 200 / Math.PI;
            az = ((az % 400) + 400) % 400;
            if (p.Z != null && s.Z != null)
            {
                double dz = p.Z.Value - s.Z.Value, di = Math.Sqrt(dr * dr + dz * dz);
                double zen = Math.Atan2(dr, dz) * 200 / Math.PI;
                sb.Append($"2|{p.Nome}|{az.ToString("0.0000", Inv)}|{zen.ToString("0.0000", Inv)}|{di.ToString("0.000", Inv)}|0.000|{p.Note}|\r\n");
            }
            else sb.Append($"2|{p.Nome}|{az.ToString("0.0000", Inv)}|{dr.ToString("0.000", Inv)}|{p.Note}|\r\n");
        }
        return sb.ToString();
    }
}
