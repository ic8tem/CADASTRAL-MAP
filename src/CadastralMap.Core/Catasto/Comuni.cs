using System.Globalization;
using System.Text;
using System.Text.Json;
using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

/// <summary>Comune italiano con codice catastale (Belfiore) e ingombro geografico.</summary>
public sealed record Comune(string Nome, string Codice, string Sigla, string Regione, BBox? Ingombro, string Provincia = "")
{
    public string Display => $"{Nome} ({Sigla})";
    public override string ToString() => Display;
}

/// <summary>
/// Elenco dei comuni (ISTAT, dataset matteocontrini/comuni-json, MIT) con ingombri
/// calcolati dai limiti comunali ISTAT (openpolis/geojson-italy, CC BY 4.0).
/// </summary>
public sealed class Comuni
{
    public IReadOnlyList<Comune> All { get; }
    private readonly Dictionary<string, Comune> _byCode;
    private readonly List<(string Key, Comune C)> _index;

    private Comuni(List<Comune> list)
    {
        All = list;
        _byCode = list.GroupBy(c => c.Codice).ToDictionary(g => g.Key, g => g.First());
        _index = list.Select(c => (Normalize(c.Nome), c)).ToList();
    }

    public static Comuni Load()
    {
        using var s = typeof(Comuni).Assembly.GetManifestResourceStream("CadastralMap.Core.Resources.comuni.json")
                      ?? throw new InvalidOperationException("Risorsa comuni mancante");
        using var doc = JsonDocument.Parse(s);
        var list = new List<Comune>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            BBox? b = null;
            if (e.TryGetProperty("b", out var bb) && bb.ValueKind == JsonValueKind.Array)
                b = new BBox(bb[0].GetDouble(), bb[1].GetDouble(), bb[2].GetDouble(), bb[3].GetDouble());
            list.Add(new Comune(e.GetProperty("n").GetString()!, e.GetProperty("c").GetString()!,
                e.GetProperty("p").GetString()!, e.GetProperty("r").GetString()!, b,
                e.TryGetProperty("pv", out var pv) ? pv.GetString() ?? "" : ""));
        }
        list.Sort((a, b) => string.Compare(a.Nome, b.Nome, StringComparison.CurrentCultureIgnoreCase));
        return new Comuni(list);
    }

    public Comune? ByCode(string code) => _byCode.TryGetValue(code.ToUpperInvariant(), out var c) ? c : null;

    /// <summary>Trova il comune dal testo dell'autocompletamento ("Capri (NA)" o "Capri").</summary>
    public Comune? Resolve(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        var exact = All.FirstOrDefault(c => string.Equals(c.Display, t, StringComparison.CurrentCultureIgnoreCase));
        if (exact != null) return exact;
        var key = Normalize(t);
        var same = _index.Where(x => x.Key == key).Select(x => x.C).ToList();
        if (same.Count == 1) return same[0];
        var byCode = ByCode(t);
        return byCode;
    }

    /// <summary>Suggerimenti: prima i nomi che iniziano con il testo, poi quelli che lo contengono.</summary>
    public IEnumerable<Comune> Suggest(string text, int max = 30)
    {
        var key = Normalize(text);
        if (key.Length == 0) return Enumerable.Empty<Comune>();
        var starts = _index.Where(x => x.Key.StartsWith(key, StringComparison.Ordinal)).Select(x => x.C);
        var contains = _index.Where(x => !x.Key.StartsWith(key, StringComparison.Ordinal) && x.Key.Contains(key, StringComparison.Ordinal)).Select(x => x.C);
        return starts.Concat(contains).Take(max);
    }

    public static string Normalize(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
