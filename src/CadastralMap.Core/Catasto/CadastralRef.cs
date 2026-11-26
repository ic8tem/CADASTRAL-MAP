using System.Text.RegularExpressions;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Riferimento catastale nazionale come esposto dall'Agenzia delle Entrate:
/// <c>CCCC[S]_FFFFAS.PPPP</c> — codice Belfiore, sezione opzionale, foglio a 4 cifre,
/// allegato e sviluppo ("0" = assente), particella dopo il punto.
/// </summary>
public sealed partial record CadastralRef(string CodiceComune, string Sezione, int Foglio, string Allegato, string Sviluppo, string? Particella)
{
    [GeneratedRegex(@"^([A-Z]\d{3})([A-Z]?)_(\d{4})(\S)(\S)(?:\.(.+))?$", RegexOptions.IgnoreCase)]
    private static partial Regex RefRegex();

    public static CadastralRef? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var m = RefRegex().Match(s.Trim());
        if (!m.Success) return null;
        string all = m.Groups[4].Value == "0" ? "" : m.Groups[4].Value.ToUpperInvariant();
        string svi = m.Groups[5].Value == "0" ? "" : m.Groups[5].Value.ToUpperInvariant();
        return new CadastralRef(m.Groups[1].Value.ToUpperInvariant(), m.Groups[2].Value.ToUpperInvariant(),
            int.Parse(m.Groups[3].Value), all, svi, m.Groups[6].Success ? m.Groups[6].Value.Trim() : null);
    }

    /// <summary>Riferimento del foglio, es. "B696_000700".</summary>
    public string FoglioRef => $"{CodiceComune}{Sezione}_{Foglio:D4}{(Allegato == "" ? "0" : Allegato)}{(Sviluppo == "" ? "0" : Sviluppo)}";

    public string FullRef => Particella == null ? FoglioRef : $"{FoglioRef}.{Particella}";

    /// <summary>Etichetta leggibile del foglio, es. "12", "12A", "12_B".</summary>
    public string FoglioLabel => $"{Foglio}{Allegato}{(Sviluppo != "" ? "_" + Sviluppo : "")}";

    public override string ToString() => FullRef;

    /// <summary>Normalizza la particella digitata (toglie gli zeri iniziali dei numeri puri).</summary>
    public static string NormalizeParticella(string p)
    {
        var s = p.Trim().ToUpperInvariant();
        return s.Length > 0 && s.All(char.IsDigit) ? int.Parse(s).ToString() : s;
    }

    /// <summary>
    /// Interpreta il foglio digitato: "12", "12A" (allegato), "12_B" o "12AB" (allegato+sviluppo).
    /// </summary>
    public static (int Foglio, string Allegato, string Sviluppo)? ParseFoglio(string text)
    {
        var m = Regex.Match(text.Trim(), @"^(\d+)\s*([A-Z])?(?:_?([A-Z]))?$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        return (int.Parse(m.Groups[1].Value), m.Groups[2].Value.ToUpperInvariant(), m.Groups[3].Value.ToUpperInvariant());
    }
}
