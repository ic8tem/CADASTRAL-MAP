using System.Globalization;
using System.Xml;
using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

/// <summary>Particella o foglio letto dal WFS (geometria in lon/lat ETRS89).</summary>
public sealed class CadFeature
{
    public string Id { get; init; } = "";
    public string RefText { get; init; } = "";
    public CadastralRef? Ref { get; init; }
    public string Label { get; init; } = "";
    public string AdministrativeUnit { get; init; } = "";
    public bool IsZoning { get; init; }
    public Dictionary<string, string> Props { get; } = new();
    public List<Polygon> Polygons { get; } = new();

    public BBox Bounds => Polygons.Aggregate(BBox.Empty, (b, p) => b.Union(p.Bounds));

    public bool Contains(double lon, double lat) => Polygons.Any(p => p.Contains(lon, lat));

    /// <summary>Strade e acque compaiono come "particelle" con etichetta STRADA/ACQUA.</summary>
    public bool IsStradaOAcqua => Label.Contains("STRADA", StringComparison.OrdinalIgnoreCase) || Label.Contains("ACQUA", StringComparison.OrdinalIgnoreCase);
}

public sealed class FeaturePage
{
    public List<CadFeature> Features { get; } = new();
    public string? NextUrl { get; set; }
    public int NumberReturned { get; set; }
    /// <summary>Elementi in tutto per la richiesta (attributo numberMatched), se il servizio lo dice.</summary>
    public int? NumberMatched { get; set; }
}

/// <summary>Lettore della FeatureCollection GML 3.2 del WFS AdE (coordinate EPSG:6706 in ordine lat lon).</summary>
public static class GmlParser
{
    private const string GmlNs = "http://www.opengis.net/gml/3.2";
    private const string WfsNs = "http://www.opengis.net/wfs/2.0";

    public sealed class WfsException(string message) : Exception(message);

    public static FeaturePage Parse(string xml)
    {
        var page = new FeaturePage();
        if (xml.Contains("ExceptionReport", StringComparison.Ordinal) || xml.Contains("ServiceException", StringComparison.Ordinal))
        {
            var msg = System.Text.RegularExpressions.Regex.Match(xml, @"<(?:\w+:)?ExceptionText>([\s\S]*?)</").Groups[1].Value;
            throw new WfsException(string.IsNullOrWhiteSpace(msg) ? "Errore del servizio WFS" : msg.Trim());
        }
        var doc = new XmlDocument { XmlResolver = null };
        doc.LoadXml(xml);
        var root = doc.DocumentElement ?? throw new WfsException("Risposta WFS vuota");
        page.NextUrl = root.GetAttribute("next") is { Length: > 0 } n ? n : null;
        if (int.TryParse(root.GetAttribute("numberReturned"), out var nr)) page.NumberReturned = nr;
        if (int.TryParse(root.GetAttribute("numberMatched"), out var nm)) page.NumberMatched = nm;

        foreach (XmlNode member in root.ChildNodes)
        {
            if (member is not XmlElement me || me.LocalName != "member" || me.NamespaceURI != WfsNs) continue;
            var feat = me.ChildNodes.OfType<XmlElement>().FirstOrDefault();
            if (feat == null) continue;
            var f = ParseFeature(feat);
            if (f != null) page.Features.Add(f);
        }
        return page;
    }

    private static CadFeature? ParseFeature(XmlElement feat)
    {
        bool zoning = feat.LocalName == "CadastralZoning";
        var props = new Dictionary<string, string>();
        var polys = new List<Polygon>();
        foreach (XmlNode child in feat.ChildNodes)
        {
            if (child is not XmlElement ce) continue;
            if (ce.NamespaceURI == GmlNs) continue; // boundedBy
            if (ce.LocalName == "msGeometry")
            {
                foreach (XmlElement poly in ce.GetElementsByTagName("Polygon", GmlNs)) polys.Add(ParsePolygon(poly));
                continue;
            }
            props[ce.LocalName] = ce.InnerText.Trim();
        }
        if (polys.Count == 0) return null;
        string refText = props.GetValueOrDefault("NATIONALCADASTRALREFERENCE")
                         ?? props.GetValueOrDefault("NATIONALCADASTRALZONINGREFERENCE") ?? "";
        var f = new CadFeature
        {
            Id = feat.GetAttribute("id", GmlNs),
            RefText = refText,
            Ref = CadastralRef.Parse(refText),
            Label = props.GetValueOrDefault("LABEL") ?? "",
            AdministrativeUnit = props.GetValueOrDefault("ADMINISTRATIVEUNIT") ?? "",
            IsZoning = zoning,
        };
        foreach (var kv in props) f.Props[kv.Key] = kv.Value;
        f.Polygons.AddRange(polys);
        return f;
    }

    private static Polygon ParsePolygon(XmlElement poly)
    {
        var p = new Polygon();
        foreach (XmlNode n in poly.ChildNodes)
        {
            if (n is not XmlElement e) continue;
            if (e.LocalName != "exterior" && e.LocalName != "interior") continue;
            var pos = e.GetElementsByTagName("posList", GmlNs).OfType<XmlElement>().FirstOrDefault();
            if (pos == null) continue;
            var ring = ParsePosList(pos.InnerText);
            if (e.LocalName == "exterior") p.Rings.Insert(0, ring); else p.Rings.Add(ring);
        }
        return p;
    }

    private static PointD[] ParsePosList(string text)
    {
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var pts = new PointD[parts.Length / 2];
        for (int i = 0; i < pts.Length; i++)
        {
            double lat = double.Parse(parts[2 * i], CultureInfo.InvariantCulture);
            double lon = double.Parse(parts[2 * i + 1], CultureInfo.InvariantCulture);
            pts[i] = new PointD(lon, lat);
        }
        return pts;
    }
}
