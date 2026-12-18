using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Lettura "alla buona" della superficie da una visura catastale in PDF (SISTER / Agenzia):
/// estrae il testo dei flussi del PDF e cerca la superficie della particella (terreni: ha are ca;
/// fabbricati: superficie catastale totale). Se non la trova restituisce null e la si scrive a mano.
/// </summary>
public static class VisuraPdf
{
    public static string EstraiTesto(byte[] pdf)
    {
        var sb = new StringBuilder();
        var latin = Encoding.Latin1;
        string tutto = latin.GetString(pdf);
        int pos = 0;
        while ((pos = tutto.IndexOf("stream", pos, StringComparison.Ordinal)) >= 0)
        {
            int inizio = pos + 6;
            if (inizio < tutto.Length && tutto[inizio] == '\r') inizio++;
            if (inizio < tutto.Length && tutto[inizio] == '\n') inizio++;
            int fine = tutto.IndexOf("endstream", inizio, StringComparison.Ordinal);
            if (fine < 0) break;
            // il dizionario prima di "stream" dice se il flusso è compresso
            int d = tutto.LastIndexOf("<<", pos, Math.Min(pos, 400), StringComparison.Ordinal);
            string diz = d >= 0 ? tutto[d..pos] : "";
            var dati = new byte[fine - inizio];
            Array.Copy(pdf, inizio, dati, 0, dati.Length);
            if (diz.Contains("/FlateDecode")) dati = Inflate(dati) ?? Array.Empty<byte>();
            else if (diz.Contains("/Filter")) dati = Array.Empty<byte>();
            if (dati.Length > 0) TestoDaContenuto(latin.GetString(dati), sb);
            pos = fine + 9;
        }
        return sb.ToString();
    }

    private static byte[]? Inflate(byte[] d)
    {
        try
        {
            using var z = new ZLibStream(new MemoryStream(d), CompressionMode.Decompress);
            using var o = new MemoryStream();
            z.CopyTo(o);
            return o.ToArray();
        }
        catch { return null; }
    }

    /// <summary>Testo delle stringhe dei comandi Tj/TJ/' /", con spazi e a capo ai cambi di posizione.</summary>
    private static void TestoDaContenuto(string c, StringBuilder sb)
    {
        if (!c.Contains("BT")) return;
        for (int i = 0; i < c.Length; i++)
        {
            char ch = c[i];
            if (ch == '(')
            {
                int livello = 1; i++;
                while (i < c.Length && livello > 0)
                {
                    char x = c[i];
                    if (x == '\\' && i + 1 < c.Length)
                    {
                        char e = c[++i];
                        switch (e)
                        {
                            case 'n': sb.Append(' '); break;
                            case 'r': case 't': sb.Append(' '); break;
                            case '(': case ')': case '\\': sb.Append(e); break;
                            default:
                                if (e >= '0' && e <= '7')
                                {
                                    int v = e - '0', k = 0;
                                    while (k < 2 && i + 1 < c.Length && c[i + 1] >= '0' && c[i + 1] <= '7') { v = v * 8 + (c[++i] - '0'); k++; }
                                    sb.Append((char)v);
                                }
                                break;
                        }
                    }
                    else if (x == '(') { livello++; sb.Append(x); }
                    else if (x == ')') { if (--livello > 0) sb.Append(x); }
                    else sb.Append(x);
                    i++;
                }
                i--;
            }
            else if (ch == '<' && i + 1 < c.Length && c[i + 1] != '<')
            {
                int f = c.IndexOf('>', i);
                if (f < 0) break;
                var hex = new string(c[(i + 1)..f].Where(Uri.IsHexDigit).ToArray());
                if (hex.Length % 2 == 1) hex += "0";
                // stringhe a 2 byte (font Identity-H) senza tabella: si prendono solo se sembrano ASCII
                var b = Enumerable.Range(0, hex.Length / 2).Select(k => Convert.ToByte(hex.Substring(k * 2, 2), 16)).ToArray();
                if (b.Length >= 2 && b.Where((_, k) => k % 2 == 0).All(x => x == 0)) b = b.Where((_, k) => k % 2 == 1).ToArray();
                foreach (var x in b) sb.Append((char)x);
                i = f;
            }
            else if (ch == '<' && i + 1 < c.Length && c[i + 1] == '<') i++;
            else if (ch == 'T' && i + 1 < c.Length && (c[i + 1] == 'd' || c[i + 1] == 'D' || c[i + 1] == '*' || c[i + 1] == 'm')) sb.Append(' ');
            else if (ch == 'E' && i + 1 < c.Length && c[i + 1] == 'T') sb.Append('\n');
            else if (ch == ']' ) sb.Append(' ');
        }
    }

    /// <summary>Superficie in m² trovata nel testo della visura, con una breve descrizione di dove è stata letta.</summary>
    public static (double M2, string Come)? Superficie(string testo)
    {
        string t = Regex.Replace(testo, @"[ \t]+", " ");
        var it = CultureInfo.GetCultureInfo("it-IT");
        // fabbricati: "Superficie catastale ... Totale: 85 m²" oppure "Totale: 85 m2"
        var m = Regex.Match(t, @"Totale\s*:?\s*([\d\.]+(?:,\d+)?)\s*m(?:²|2|q)", RegexOptions.IgnoreCase);
        if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Number, it, out var tot))
            return (tot, "superficie catastale totale del fabbricato");
        // terreni: "ha are ca" con i valori dopo (es. "10 25" = 10 are 25 ca; "1 02 50" = 1 ha 02 are 50 ca)
        m = Regex.Match(t, @"ha\s*are\s*ca\b(.{0,200})", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (m.Success)
        {
            // la superficie sta subito prima del reddito ("Euro"); prima ci possono essere qualità e classe
            var n = Regex.Match(m.Groups[1].Value, @"(?:([A-Za-zÀ-ú\.]{3,})\s+)?((?:\d{1,4}\s+){1,3}\d{2})(?=\s*(?:Euro|€|L\.))");
            if (!n.Success) n = Regex.Match(m.Groups[1].Value, @"(?:([A-Za-zÀ-ú\.]{3,})\s+)?((?:\d{1,4}\s+){1,3}\d{2})(?![\d,\.])");
            if (n.Success)
            {
                var v = n.Groups[2].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToList();
                // dopo la qualità il primo numero è la classe (3 numeri: classe are ca; 4: classe ha are ca)
                // (l'ente urbano e i fabbricati da accertare non hanno classe)
                bool senzaClasse = n.Groups[1].Value.ToUpperInvariant() is "URBANO" or "ACCERT" or "ACCERT.";
                if (n.Groups[1].Success && !senzaClasse && v.Count >= 3) v.RemoveAt(0);
                double ca = v[^1], are = v[^2], ha = v.Count >= 3 ? v[^3] : 0;
                return (ha * 10000 + are * 100 + ca, "superficie della particella (ha are ca)");
            }
        }
        // "Superficie 1.025 m²" / "Superficie (m²) 1025"
        m = Regex.Match(t, @"Superficie[^\d]{0,40}?([\d\.]+(?:,\d+)?)\s*(?:m²|m2|mq)?", RegexOptions.IgnoreCase);
        if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Number, it, out var s) && s > 0)
            return (s, "voce «Superficie» della visura");
        return null;
    }
}
