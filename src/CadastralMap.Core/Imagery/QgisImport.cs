using System.Xml.Linq;

namespace CadastralMap.Core.Imagery;

/// <summary>Legge i livelli XYZ e WMS da un progetto QGIS (.qgs) per usarli come fondi.</summary>
public static class QgisImport
{
    public sealed record Livello(FonteUtente Fonte, string Descrizione);

    public static List<Livello> Leggi(string qgsXml)
    {
        var doc = XDocument.Parse(qgsXml);
        var res = new List<Livello>();
        var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ml in doc.Descendants("maplayer"))
        {
            if ((string?)ml.Element("provider") != "wms") continue;
            string ds = (string?)ml.Element("datasource") ?? "";
            string nome = ((string?)ml.Element("layername") ?? "").Trim();
            var p = Parametri(ds);
            if (!p.TryGetValue("url", out var url) || string.IsNullOrWhiteSpace(url)) continue;
            if (p.ContainsKey("tileMatrixSet")) continue; // WMTS: non gestito
            if (url.Contains("agenziaentrate.gov.it", StringComparison.OrdinalIgnoreCase)) continue; // già nel programma
            bool xyz = p.TryGetValue("type", out var t) && t.Equals("xyz", StringComparison.OrdinalIgnoreCase);
            p.TryGetValue("layers", out var layer);
            if (!xyz && string.IsNullOrWhiteSpace(layer)) continue;
            if (!visti.Add(url + "|" + layer)) continue;
            int zmax = p.TryGetValue("zmax", out var zm) && int.TryParse(zm, out var z) ? z : 20;
            string chiave = (nome + " " + layer + " " + url).ToLowerInvariant();
            bool foto = new[] { "orto", "foto", "satell", "agea", "worldview", "_rgb", "lyrs=s", "lyrs=y", "imagery" }.Any(chiave.Contains);
            var f = new FonteUtente
            {
                Nome = string.IsNullOrEmpty(nome) ? (layer ?? "Livello") : nome,
                Tipo = xyz ? SourceKind.Xyz : SourceKind.Wms,
                Url = url,
                Layer = xyz ? null : layer,
                MaxZoom = Math.Clamp(zmax, 1, 22),
                Foto = foto,
            };
            string host = Uri.TryCreate(url.Replace("{", "").Replace("}", ""), UriKind.Absolute, out var u) ? u.Host : url;
            res.Add(new Livello(f, (xyz ? "XYZ" : "WMS") + " – " + host + (xyz ? "" : " – " + layer)));
        }
        return res;
    }

    /// <summary>Scompone la stringa datasource di QGIS (chiave=valore separati da &amp;, valori codificati).</summary>
    public static Dictionary<string, string> Parametri(string ds)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in ds.Split('&'))
        {
            int i = part.IndexOf('=');
            string k = i < 0 ? part : part[..i];
            string v = i < 0 ? "" : part[(i + 1)..];
            try { v = Uri.UnescapeDataString(v); } catch { }
            if (k.Length > 0 && !d.ContainsKey(k)) d[k] = v;
        }
        return d;
    }

    /// <summary>Vero per i riquadri Google, usati fuori dalle condizioni d'uso di Google.</summary>
    public static bool IsGoogle(string url) =>
        url.Contains("google.com", StringComparison.OrdinalIgnoreCase) || url.Contains("googleapis.com", StringComparison.OrdinalIgnoreCase);
}
