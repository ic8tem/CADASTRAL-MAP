using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace CadastralMap.Core.Export;

/// <summary>
/// File KML / KMZ per Google Earth: particelle e fogli come poligoni, punti fiduciali come segnaposto, mappa catastale e
/// originali d'impianto come immagini sovrapposte (gx:LatLonQuad, così anche le immagini ruotate vanno al loro posto).
/// Coordinate in gradi ETRS89 (in Google Earth coincidono con WGS84 entro qualche decimetro, più che sufficiente a video).
/// </summary>
public static class KmlExport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public sealed record Poligono(string Nome, string? Descrizione, IReadOnlyList<IReadOnlyList<(double Lat, double Lon)>> Anelli);
    public sealed record Segnaposto(string Nome, double Lat, double Lon, string? Descrizione);
    /// <summary>Immagine sovrapposta: spigoli in senso antiorario dal basso a sinistra, come vuole gx:LatLonQuad.</summary>
    public sealed record Immagine(string Nome, string File, byte[] Dati,
        (double Lat, double Lon) BassoSinistra, (double Lat, double Lon) BassoDestra, (double Lat, double Lon) AltoDestra, (double Lat, double Lon) AltoSinistra,
        double Opacita = 1, int Ordine = 0);
    /// <summary>Cartella di poligoni con stile: colori in esadecimale RRGGBB, riempimento con trasparenza 0–1.</summary>
    public sealed record CartellaPoligoni(string Nome, string Linea, double Spessore, string Riempimento, double OpacitaRiempimento, IReadOnlyList<Poligono> Poligoni, bool Visibile = true);

    /// <summary>Colore KML (aabbggrr) da RRGGBB e opacità.</summary>
    public static string Colore(string rrggbb, double opacita)
    {
        var a = (int)Math.Round(Math.Clamp(opacita, 0, 1) * 255);
        return $"{a:x2}{rrggbb.Substring(4, 2)}{rrggbb.Substring(2, 2)}{rrggbb.Substring(0, 2)}".ToLowerInvariant();
    }

    private static string X(string s) => SecurityElement.Escape(s) ?? "";
    private static string C((double Lat, double Lon) p) => p.Lon.ToString("0.#########", Inv) + "," + p.Lat.ToString("0.#########", Inv) + ",0";

    public static string Kml(string titolo, string? descrizione, IReadOnlyList<CartellaPoligoni> cartelle, IReadOnlyList<Segnaposto> fiduciali,
        IReadOnlyList<Immagine> immagini, (double Lat, double Lon, double Distanza)? vista = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendLine("<kml xmlns=\"http://www.opengis.net/kml/2.2\" xmlns:gx=\"http://www.google.com/kml/ext/2.2\">");
        sb.AppendLine("<Document>");
        sb.AppendLine($"<name>{X(titolo)}</name>");
        if (!string.IsNullOrEmpty(descrizione)) sb.AppendLine($"<description>{X(descrizione)}</description>");
        if (vista is { } v)
            sb.AppendLine($"<LookAt><longitude>{v.Lon.ToString("0.#######", Inv)}</longitude><latitude>{v.Lat.ToString("0.#######", Inv)}</latitude><altitude>0</altitude><heading>0</heading><tilt>0</tilt><range>{v.Distanza.ToString("0", Inv)}</range><altitudeMode>relativeToGround</altitudeMode></LookAt>");
        for (int i = 0; i < cartelle.Count; i++)
        {
            var c = cartelle[i];
            sb.AppendLine($"<Style id=\"s{i}\"><LineStyle><color>{Colore(c.Linea, 1)}</color><width>{c.Spessore.ToString("0.#", Inv)}</width></LineStyle>" +
                          $"<PolyStyle><color>{Colore(c.Riempimento, c.OpacitaRiempimento)}</color>{(c.OpacitaRiempimento <= 0 ? "<fill>0</fill>" : "")}</PolyStyle>" +
                          "<LabelStyle><scale>0.8</scale></LabelStyle></Style>");
        }
        sb.AppendLine("<Style id=\"pf\"><IconStyle><color>ff2020e0</color><scale>0.8</scale><Icon><href>http://maps.google.com/mapfiles/kml/shapes/triangle.png</href></Icon></IconStyle><LabelStyle><scale>0.7</scale></LabelStyle></Style>");

        if (immagini.Count > 0)
        {
            sb.AppendLine("<Folder><name>Immagini</name>");
            foreach (var im in immagini)
            {
                sb.AppendLine("<GroundOverlay>");
                sb.AppendLine($"<name>{X(im.Nome)}</name>");
                sb.AppendLine($"<color>{Colore("ffffff", im.Opacita)}</color><drawOrder>{im.Ordine}</drawOrder>");
                sb.AppendLine($"<Icon><href>{X(im.File)}</href></Icon>");
                sb.AppendLine($"<gx:LatLonQuad><coordinates>{C(im.BassoSinistra)} {C(im.BassoDestra)} {C(im.AltoDestra)} {C(im.AltoSinistra)}</coordinates></gx:LatLonQuad>");
                sb.AppendLine("</GroundOverlay>");
            }
            sb.AppendLine("</Folder>");
        }
        for (int i = 0; i < cartelle.Count; i++)
        {
            var c = cartelle[i];
            if (c.Poligoni.Count == 0) continue;
            sb.AppendLine($"<Folder><name>{X(c.Nome)}</name>{(c.Visibile ? "" : "<visibility>0</visibility>")}");
            foreach (var p in c.Poligoni)
            {
                if (p.Anelli.Count == 0 || p.Anelli[0].Count < 3) continue;
                sb.Append($"<Placemark><name>{X(p.Nome)}</name>");
                if (!c.Visibile) sb.Append("<visibility>0</visibility>");
                if (!string.IsNullOrEmpty(p.Descrizione)) sb.Append($"<description>{X(p.Descrizione)}</description>");
                sb.Append($"<styleUrl>#s{i}</styleUrl><Polygon><tessellate>1</tessellate>");
                for (int r = 0; r < p.Anelli.Count; r++)
                {
                    var an = p.Anelli[r];
                    if (an.Count < 3) continue;
                    var chiuso = an[0] == an[^1] ? an : an.Append(an[0]).ToList();
                    sb.Append(r == 0 ? "<outerBoundaryIs>" : "<innerBoundaryIs>");
                    sb.Append("<LinearRing><coordinates>").Append(string.Join(" ", chiuso.Select(C))).Append("</coordinates></LinearRing>");
                    sb.Append(r == 0 ? "</outerBoundaryIs>" : "</innerBoundaryIs>");
                }
                sb.AppendLine("</Polygon></Placemark>");
            }
            sb.AppendLine("</Folder>");
        }
        if (fiduciali.Count > 0)
        {
            sb.AppendLine("<Folder><name>Punti fiduciali</name>");
            foreach (var f in fiduciali)
                sb.AppendLine($"<Placemark><name>{X(f.Nome)}</name>{(string.IsNullOrEmpty(f.Descrizione) ? "" : $"<description>{X(f.Descrizione)}</description>")}<styleUrl>#pf</styleUrl><Point><coordinates>{C((f.Lat, f.Lon))}</coordinates></Point></Placemark>");
            sb.AppendLine("</Folder>");
        }
        sb.AppendLine("</Document>");
        sb.AppendLine("</kml>");
        return sb.ToString();
    }

    /// <summary>KMZ: doc.kml più le immagini (nella cartella files/, come le cita il KML).</summary>
    public static byte[] Kmz(string kml, IReadOnlyList<Immagine> immagini)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            var e = zip.CreateEntry("doc.kml", CompressionLevel.Optimal);
            using (var s = e.Open()) { var b = new UTF8Encoding(false).GetBytes(kml); s.Write(b, 0, b.Length); }
            foreach (var im in immagini)
            {
                var ei = zip.CreateEntry(im.File, CompressionLevel.NoCompression);
                using var s = ei.Open();
                s.Write(im.Dati, 0, im.Dati.Length);
            }
        }
        return ms.ToArray();
    }
}
