using System.Globalization;
using System.Text.RegularExpressions;

namespace CadastralMap.Core.Config;

/// <summary>
/// Confronto tra numeri di versione come "1.0.10", "v1.0.18-rc2", "1.1.0-beta1": i numeri si confrontano come numeri
/// (1.0.3 &lt; 1.0.10) e una versione con suffisso viene prima della finale (alpha &lt; beta &lt; rc1 &lt; rc2 &lt; finale).
/// </summary>
public static class Versione
{
    private static readonly Regex Rx = new(@"^[vV]?(?<num>\d+(\.\d+)*)(?:[-_. ]?(?<tipo>alpha|a|beta|b|rc|pre)\.?(?<n>\d*))?", RegexOptions.IgnoreCase);

    private static (int[] Num, int Tipo, int N) Analizza(string s)
    {
        var m = Rx.Match(s.Trim());
        if (!m.Success) return (Array.Empty<int>(), 3, 0);
        var num = m.Groups["num"].Value.Split('.').Select(p => int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0).ToArray();
        int tipo = m.Groups["tipo"].Value.ToLowerInvariant() switch
        {
            "alpha" or "a" => 0,
            "beta" or "b" => 1,
            "rc" or "pre" => 2,
            _ => 3,
        };
        int n = int.TryParse(m.Groups["n"].Value, out var k) ? k : 0;
        return (num, tipo, n);
    }

    /// <summary>Negativo se a &lt; b, zero se uguali, positivo se a &gt; b.</summary>
    public static int Confronta(string a, string b)
    {
        var x = Analizza(a); var y = Analizza(b);
        int len = Math.Max(x.Num.Length, y.Num.Length);
        for (int i = 0; i < len; i++)
        {
            int c = (i < x.Num.Length ? x.Num[i] : 0).CompareTo(i < y.Num.Length ? y.Num[i] : 0);
            if (c != 0) return c;
        }
        int t = x.Tipo.CompareTo(y.Tipo);
        return t != 0 ? t : x.N.CompareTo(y.N);
    }

    public static bool Valida(string s) => Rx.IsMatch(s.Trim());
}
