using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Copia sul computer delle particelle e dei fogli di un comune, presa dal download massivo dell'Agenzia
/// (CC BY 4.0, aggiornato ogni sei mesi). Serve quando il WFS non risponde.
/// </summary>
public sealed class CatastoOffline
{
    private readonly string _cartella;
    private readonly Dictionary<string, (List<CadFeature> Particelle, List<CadFeature> Fogli)> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public CatastoOffline(string cartella) { _cartella = cartella; }

    public string Cartella => _cartella;

    /// <summary>Codici dei comuni salvati.</summary>
    public IReadOnlyList<string> Comuni =>
        Directory.Exists(_cartella)
            ? Directory.GetDirectories(_cartella).Select(Path.GetFileName)
                .Where(n => n != null && (File.Exists(Path.Combine(_cartella, n, "particelle.gml")) || File.Exists(Path.Combine(_cartella, n, "particelle.json"))))
                .Select(n => n!).ToList()
            : new List<string>();

    public DateTime? DataComune(string codice)
    {
        var d = Path.Combine(_cartella, codice.ToUpperInvariant());
        foreach (var n in new[] { "particelle.json", "particelle.gml" })
            if (File.Exists(Path.Combine(d, n))) return File.GetLastWriteTime(Path.Combine(d, n));
        return null;
    }

    /// <summary>Salva i GML di un comune (testo delle particelle e dei fogli).</summary>
    public void Salva(string codice, string particelleGml, string? fogliGml)
    {
        var d = Path.Combine(_cartella, codice.ToUpperInvariant());
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "particelle.gml"), particelleGml, Encoding.UTF8);
        if (fogliGml != null) File.WriteAllText(Path.Combine(d, "fogli.gml"), fogliGml, Encoding.UTF8);
        lock (_lock) _cache.Remove(codice);
    }

    /// <summary>Salva elementi già letti (es. scaricati dal WFS a tasselli) in un JSON compatto.</summary>
    public void SalvaElementi(string codice, IEnumerable<CadFeature> particelle, IEnumerable<CadFeature> fogli)
    {
        var d = Path.Combine(_cartella, codice.ToUpperInvariant());
        Directory.CreateDirectory(d);
        foreach (var n in new[] { "particelle.gml", "fogli.gml" }) { var f = Path.Combine(d, n); if (File.Exists(f)) File.Delete(f); }
        File.WriteAllText(Path.Combine(d, "particelle.json"), System.Text.Json.JsonSerializer.Serialize(particelle.Select(Dto.Da).ToList()));
        File.WriteAllText(Path.Combine(d, "fogli.json"), System.Text.Json.JsonSerializer.Serialize(fogli.Select(Dto.Da).ToList()));
        lock (_lock) _cache.Remove(codice);
    }

    /// <summary>Forma salvata di un elemento: riferimento, etichetta, unità amministrativa, anelli (lon, lat).</summary>
    public sealed class Dto
    {
        public string R { get; set; } = "";
        public string L { get; set; } = "";
        public string U { get; set; } = "";
        public bool Z { get; set; }
        /// <summary>Poligoni → anelli → punti [lon, lat].</summary>
        public List<List<List<double[]>>> P { get; set; } = new();

        public static Dto Da(CadFeature f) => new()
        {
            R = f.RefText, L = f.Label, U = f.AdministrativeUnit, Z = f.IsZoning,
            P = f.Polygons.Select(p => p.Rings.Select(r => r.Select(q => new[] { Math.Round(q.X, 7), Math.Round(q.Y, 7) }).ToList()).ToList()).ToList(),
        };

        public CadFeature A()
        {
            var f = new CadFeature { Id = R, RefText = R, Ref = CadastralRef.Parse(R), Label = L, AdministrativeUnit = U, IsZoning = Z };
            foreach (var p in P.Where(p => p.Count > 0))
                f.Polygons.Add(new Polygon(p.Select(r => r.Select(q => new PointD(q[0], q[1])).ToArray())));
            return f;
        }
    }

    public void Elimina(string codice)
    {
        var d = Path.Combine(_cartella, codice.ToUpperInvariant());
        if (Directory.Exists(d)) Directory.Delete(d, true);
        lock (_lock) _cache.Remove(codice);
    }

    private (List<CadFeature> Particelle, List<CadFeature> Fogli) Carica(string codice)
    {
        lock (_lock)
        {
            if (_cache.TryGetValue(codice, out var c)) return c;
            var d = Path.Combine(_cartella, codice.ToUpperInvariant());
            List<CadFeature> Json(string n) => System.Text.Json.JsonSerializer.Deserialize<List<Dto>>(File.ReadAllText(Path.Combine(d, n)))?.Select(x => x.A()).ToList() ?? new();
            var p = File.Exists(Path.Combine(d, "particelle.json")) ? Json("particelle.json")
                  : File.Exists(Path.Combine(d, "particelle.gml")) ? GmlLibero.Leggi(File.ReadAllText(Path.Combine(d, "particelle.gml")), false) : new List<CadFeature>();
            var f = File.Exists(Path.Combine(d, "fogli.json")) ? Json("fogli.json")
                  : File.Exists(Path.Combine(d, "fogli.gml")) ? GmlLibero.Leggi(File.ReadAllText(Path.Combine(d, "fogli.gml")), true) : new List<CadFeature>();
            c = (p, f);
            _cache[codice] = c;
            return c;
        }
    }

    /// <summary>Elementi salvati che toccano l'area (come il WFS: CP:CadastralParcel o CP:CadastralZoning); null se nessun comune salvato copre l'area.</summary>
    /// <summary>
    /// Come <see cref="Cerca"/>, ma solo se il centro dell'area cade dentro un foglio di un comune salvato (la copia lo copre davvero);
    /// altrimenti null, e si usa il servizio online.
    /// </summary>
    public List<CadFeature>? CercaSeCoperta(string typeName, BBox lonLat)
    {
        var c = lonLat.Center;
        foreach (var cod in Comuni)
        {
            var (_, f) = Carica(cod);
            if (f.Any(z => z.Bounds.Contains(c.X, c.Y) && z.Contains(c.X, c.Y))) return Cerca(typeName, lonLat);
        }
        return null;
    }

    public List<CadFeature>? Cerca(string typeName, BBox lonLat)
    {
        bool fogli = typeName.Contains("Zoning", StringComparison.OrdinalIgnoreCase);
        List<CadFeature>? res = null;
        foreach (var cod in Comuni)
        {
            var (p, f) = Carica(cod);
            var l = fogli ? f : p;
            if (l.Count == 0) continue;
            var tutti = l.Aggregate(BBox.Empty, (b, x) => b.Union(x.Bounds));
            if (!tutti.Intersects(lonLat)) continue;
            res ??= new List<CadFeature>();
            res.AddRange(l.Where(x => x.Bounds.Intersects(lonLat)));
        }
        return res;
    }

    // ------------------------------------------------------------------ download massivo

    /// <summary>Nome del file regionale del download massivo (es. CAMPANIA.zip) per la regione del comune.</summary>
    public static string? DatasetRegione(string regione)
    {
        string r = regione.ToUpperInvariant();
        if (r.StartsWith("VALLE")) return "VALLE-AOSTA.zip";
        if (r.StartsWith("EMILIA")) return "EMILIA-ROMAGNA.zip";
        if (r.StartsWith("FRIULI")) return "FRIULI-VENEZIA-GIULIA.zip";
        if (r.StartsWith("TRENTINO")) return null; // catasto delle Province autonome
        return new string(r.Where(char.IsLetter).ToArray()) + ".zip";
    }

    public static string UrlDataset(string dataset) =>
        "https://wfs.cartografia.agenziaentrate.gov.it/inspire/wfs/GetDataset.php?dataset=" + Uri.EscapeDataString(dataset);

    /// <summary>
    /// Estrae dai file annidati (regione → provincia → comune) i GML del comune cercato: restituisce (particelle, fogli).
    /// <paramref name="regione"/> è lo zip regionale già sul disco o uno stream con accesso casuale.
    /// </summary>
    public static (string Particelle, string? Fogli)? EstraiComune(Stream regione, string codice, string? sigla, string? provincia)
    {
        using var zip = new ZipArchive(regione, ZipArchiveMode.Read, leaveOpen: true);
        return CercaNelloZip(zip, codice.ToUpperInvariant(), sigla, provincia, 0);
    }

    private static (string Particelle, string? Fogli)? CercaNelloZip(ZipArchive zip, string codice, string? sigla, string? provincia, int livello)
    {
        // il comune: un file GML (o uno zip) che porta il codice catastale nel nome
        var gml = zip.Entries.Where(e => e.Name.EndsWith(".gml", StringComparison.OrdinalIgnoreCase)).ToList();
        if (gml.Count > 0)
        {
            bool tuttoComune = gml.All(e => e.FullName.Contains(codice, StringComparison.OrdinalIgnoreCase)) || livello >= 2;
            var mie = gml.Where(e => e.FullName.Contains(codice, StringComparison.OrdinalIgnoreCase)).ToList();
            if (mie.Count == 0 && tuttoComune) mie = gml;
            var part = mie.FirstOrDefault(e => e.Name.Contains("ple", StringComparison.OrdinalIgnoreCase) || e.Name.Contains("Parcel", StringComparison.OrdinalIgnoreCase));
            var fogli = mie.FirstOrDefault(e => e.Name.Contains("_map", StringComparison.OrdinalIgnoreCase) || e.Name.Contains("Zoning", StringComparison.OrdinalIgnoreCase));
            if (part != null) return (LeggiTesto(part), fogli != null ? LeggiTesto(fogli) : null);
        }
        var zips = zip.Entries.Where(e => e.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList();
        // prima il comune, poi la provincia (per sigla o nome), poi tutti
        var ordine = zips.Where(e => e.Name.Contains(codice, StringComparison.OrdinalIgnoreCase))
            .Concat(zips.Where(e => (sigla != null && SoloNome(e.Name).Equals(sigla, StringComparison.OrdinalIgnoreCase))
                                 || (provincia != null && SoloNome(e.Name).Contains(Normalizza(provincia), StringComparison.OrdinalIgnoreCase))))
            .Concat(zips).Distinct().ToList();
        foreach (var e in ordine)
        {
            if (livello >= 3) break;
            using var s = e.Open();
            // gli zip interni si aprono da un file temporaneo: possono essere grandi
            string tmp = Path.Combine(Path.GetTempPath(), "cm-zip-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                using (var fs = File.Create(tmp)) s.CopyTo(fs);
                using var fz = File.OpenRead(tmp);
                using var inner = new ZipArchive(fz, ZipArchiveMode.Read);
                // nel livello del comune lo zip deve portare il codice
                if (inner.Entries.Any(x => x.Name.EndsWith(".gml", StringComparison.OrdinalIgnoreCase)) && !e.Name.Contains(codice, StringComparison.OrdinalIgnoreCase)
                    && !inner.Entries.Any(x => x.FullName.Contains(codice, StringComparison.OrdinalIgnoreCase)))
                    continue;
                var r = CercaNelloZip(inner, codice, sigla, provincia, livello + 1);
                if (r != null) return r;
            }
            finally { try { File.Delete(tmp); } catch { } }
        }
        return null;
    }

    private static string SoloNome(string n) => Normalizza(Path.GetFileNameWithoutExtension(n));
    private static string Normalizza(string s) => new string(s.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static string LeggiTesto(ZipArchiveEntry e)
    {
        using var r = new StreamReader(e.Open(), Encoding.UTF8, true);
        return r.ReadToEnd();
    }
}

/// <summary>
/// Lettore GML tollerante (GML 3.1 o 3.2, membri wfs:member, gml:featureMember o gml:featureMembers,
/// coordinate in ordine lat lon o lon lat): per i file del download massivo.
/// </summary>
public static class GmlLibero
{
    public static List<CadFeature> Leggi(string xml, bool fogli)
    {
        var res = new List<CadFeature>();
        var doc = new XmlDocument { XmlResolver = null };
        doc.LoadXml(xml);
        var root = doc.DocumentElement;
        if (root == null) return res;
        var feats = new List<XmlElement>();
        foreach (XmlElement m in root.GetElementsByTagName("*"))
        {
            if (m.LocalName is "member" or "featureMember")
            {
                if (m.ChildNodes.OfType<XmlElement>().FirstOrDefault() is { } f) feats.Add(f);
            }
            else if (m.LocalName == "featureMembers")
                feats.AddRange(m.ChildNodes.OfType<XmlElement>());
        }
        bool? latPrima = null;
        foreach (var feat in feats)
        {
            var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var polys = new List<Polygon>();
            foreach (XmlNode child in feat.ChildNodes)
            {
                if (child is not XmlElement ce) continue;
                var pol = ce.GetElementsByTagName("*").OfType<XmlElement>().Where(x => x.LocalName == "Polygon").ToList();
                if (pol.Count > 0)
                {
                    foreach (var p in pol)
                    {
                        var poly = new Polygon();
                        foreach (var ring in p.GetElementsByTagName("*").OfType<XmlElement>().Where(x => x.LocalName is "exterior" or "interior" or "outerBoundaryIs" or "innerBoundaryIs"))
                        {
                            var pts = Coordinate(ring, ref latPrima);
                            if (pts.Length < 3) continue;
                            if (ring.LocalName is "exterior" or "outerBoundaryIs") poly.Rings.Insert(0, pts); else poly.Rings.Add(pts);
                        }
                        if (poly.Rings.Count > 0) polys.Add(poly);
                    }
                    continue;
                }
                if (!ce.HasChildNodes || ce.ChildNodes.OfType<XmlElement>().Any()) continue;
                props[ce.LocalName] = ce.InnerText.Trim();
            }
            string refText = props.GetValueOrDefault("NATIONALCADASTRALREFERENCE") ?? props.GetValueOrDefault("NATIONALCADASTRALZONINGREFERENCE") ?? "";
            if (refText.Length == 0 || polys.Count == 0) continue;
            var f = new CadFeature
            {
                Id = feat.GetAttribute("gml:id") is { Length: > 0 } id ? id : refText,
                RefText = refText,
                Ref = CadastralRef.Parse(refText),
                Label = props.GetValueOrDefault("LABEL") ?? "",
                AdministrativeUnit = props.GetValueOrDefault("ADMINISTRATIVEUNIT") ?? "",
                IsZoning = fogli || feat.LocalName.Contains("Zoning", StringComparison.OrdinalIgnoreCase),
            };
            foreach (var kv in props) f.Props[kv.Key.ToUpperInvariant()] = kv.Value;
            f.Polygons.AddRange(polys);
            res.Add(f);
        }
        return res;
    }

    private static PointD[] Coordinate(XmlElement ring, ref bool? latPrima)
    {
        var el = ring.GetElementsByTagName("*").OfType<XmlElement>().FirstOrDefault(x => x.LocalName is "posList" or "coordinates");
        string testo;
        if (el != null) testo = el.InnerText.Replace(',', ' ');
        else testo = string.Join(" ", ring.GetElementsByTagName("*").OfType<XmlElement>().Where(x => x.LocalName == "pos").Select(x => x.InnerText));
        var parti = testo.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var v = parti.Select(p => double.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        int n = v.Length / 2;
        // in Italia la latitudine (35-48) è sempre maggiore della longitudine (6-19)
        latPrima ??= n > 0 && v[0] > v[1];
        var pts = new PointD[n];
        for (int i = 0; i < n; i++)
            pts[i] = latPrima.Value ? new PointD(v[2 * i + 1], v[2 * i]) : new PointD(v[2 * i], v[2 * i + 1]);
        return pts;
    }
}
