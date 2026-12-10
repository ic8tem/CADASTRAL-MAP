using System.Text.Json;
using System.Text.Json.Nodes;

namespace CadastralMap.Core.Geo;

/// <summary>
/// File di un aggancio Cassini-Soldner, per passarlo a un collega o pubblicarlo nell'indice degli originali
/// (dati/originali/indice.json, campo "aggancio" di ogni comune). Contiene i punti con coordinate catastali e
/// geografiche oppure i parametri fissi di un aggancio calcolato da CXF.
/// </summary>
public static class AggancioFile
{
    public const string Estensione = ".aggancio.json";
    public const string Tipo = "aggancio Cassini-Soldner";

    /// <summary>L'oggetto "aggancio" come nell'indice degli originali (nome, fonte, punti e/o fissi).</summary>
    public static JsonObject ComeJson(AggancioCassini a)
    {
        var o = new JsonObject { ["nome"] = a.Nome };
        if (!string.IsNullOrEmpty(a.Fonte)) o["fonte"] = a.Fonte;
        var punti = new JsonArray();
        foreach (var p in a.Punti.Where(p => p.Completo))
        {
            var jp = new JsonObject { ["nome"] = p.Nome, ["csX"] = p.CsX, ["csY"] = p.CsY, ["lat"] = p.Lat!.Value, ["lon"] = p.Lon!.Value };
            if (!p.Usa) jp["usa"] = false;
            punti.Add(jp);
        }
        if (punti.Count > 0) o["punti"] = punti;
        if (a.Fissi is { Length: >= 7 } f) o["fissi"] = new JsonArray(f.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
        return o;
    }

    /// <summary>Testo del file: intestazione del programma, codice del comune e aggancio.</summary>
    public static string Scrivi(AggancioCassini a)
    {
        var o = new JsonObject
        {
            ["programma"] = "CADASTRAL-MAP",
            ["tipo"] = Tipo,
            ["versione"] = 1,
            ["comune"] = a.CodiceComune ?? "",
        };
        foreach (var kv in ComeJson(a)) o[kv.Key] = kv.Value?.DeepClone();
        return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Legge un file scritto da <see cref="Scrivi"/>; FormatException se non è un aggancio valido.</summary>
    public static AggancioCassini Leggi(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException ex) { throw new FormatException("il file non è un aggancio di CADASTRAL-MAP (" + ex.Message + ")."); }
        using (doc)
        {
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) throw new FormatException("il file non è un aggancio di CADASTRAL-MAP.");
            string comune = r.TryGetProperty("comune", out var jc) && jc.ValueKind == JsonValueKind.String ? jc.GetString() ?? "" : "";
            if (comune.Length != 4 || !comune.All(char.IsLetterOrDigit)) throw new FormatException("nel file manca il codice catastale del comune.");
            return DaJson(r, comune.ToUpperInvariant()) ?? throw new FormatException("nel file non ci sono almeno due punti completi né i parametri di un aggancio da CXF.");
        }
    }

    /// <summary>Aggancio da un oggetto JSON (file o indice); null se non ha almeno due punti completi né parametri fissi validi.</summary>
    public static AggancioCassini? DaJson(JsonElement ja, string comune)
    {
        if (ja.ValueKind != JsonValueKind.Object) return null;
        string? Str(string k) => ja.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var ag = new AggancioCassini { Nome = Str("nome") is { Length: > 0 } n ? n : comune, CodiceComune = comune, Fonte = Str("fonte") };
        if (ja.TryGetProperty("punti", out var jp) && jp.ValueKind == JsonValueKind.Array)
            foreach (var pt in jp.EnumerateArray())
            {
                if (pt.ValueKind != JsonValueKind.Object) continue;
                double D(string k) => pt.TryGetProperty(k, out var v) && v.TryGetDouble(out var x) && double.IsFinite(x) ? x : double.NaN;
                double csX = D("csX"), csY = D("csY"), lat = D("lat"), lon = D("lon");
                if (double.IsNaN(csX) || double.IsNaN(csY) || double.IsNaN(lat) || double.IsNaN(lon) || Math.Abs(lat) > 90 || Math.Abs(lon) > 180) continue;
                ag.Punti.Add(new PuntoAggancio
                {
                    Nome = pt.TryGetProperty("nome", out var pn) && pn.ValueKind == JsonValueKind.String ? pn.GetString() ?? "" : "",
                    CsX = csX, CsY = csY, Lat = lat, Lon = lon,
                    Usa = !(pt.TryGetProperty("usa", out var pu) && pu.ValueKind == JsonValueKind.False),
                });
            }
        if (ja.TryGetProperty("fissi", out var jf) && jf.ValueKind == JsonValueKind.Array)
        {
            var f = jf.EnumerateArray().Select(v => v.TryGetDouble(out var x) ? x : double.NaN).ToArray();
            if (f.Length >= 7 && f.All(double.IsFinite) && f[4] >= 1 && f[4] <= 60 && f[4] == Math.Floor(f[4]) && Math.Abs(f[0]) + Math.Abs(f[1]) > 0.5)
                ag.Fissi = f;
        }
        return ag.Fissi != null || ag.Punti.Count(p => p.Usa) >= 2 ? ag : null;
    }
}
