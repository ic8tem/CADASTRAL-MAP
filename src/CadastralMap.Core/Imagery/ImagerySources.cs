using System.Globalization;
using System.Text.Json;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Imagery;

public enum SourceKind { Xyz, Wms }

/// <summary>Fonte del fondo mappa (foto aerea o mappa).</summary>
public sealed class ImagerySource
{
    public required string Id { get; init; }
    public required string Nome { get; init; }
    public required SourceKind Kind { get; init; }
    /// <summary>Per XYZ: {z} {x} {y} {key}. Per WMS: URL base del servizio.</summary>
    public required string Url { get; init; }
    public int MinZoom { get; init; } = 0;
    public int MaxZoom { get; init; } = 19;
    public bool RichiedeChiave { get; init; }
    public bool IsFoto { get; init; } = true;
    public required string Attribuzione { get; init; }
    /// <summary>Consentita come file immagine allegato al DXF.</summary>
    public bool ConsentitaInDxf { get; init; } = true;
    public string? WmsLayer32 { get; init; }
    public string? WmsLayer33 { get; init; }
    public string WmsVersion { get; init; } = "1.3.0";
    /// <summary>EPSG supportati per la richiesta WMS (UTM WGS84, simili a ETRS89 entro il metro).</summary>
    public int[] WmsUtmEpsg { get; init; } = Array.Empty<int>();
    public string Descrizione { get; init; } = "";
    /// <summary>Base EPSG per il fuso UTM: 32600 (WGS84) o 25800 (ETRS89).</summary>
    public int WmsEpsgBase { get; init; } = 32600;
    /// <summary>CRS geografico di ripiego quando il fuso UTM non è supportato (4258 o 4326, asse lat,lon).</summary>
    public int WmsEpsgGeo { get; init; } = 4258;
    /// <summary>Servizio ArcGIS ImageServer/MapServer (exportImage/export) invece di WMS.</summary>
    public bool ArcGisExport { get; init; }
    /// <summary>Copertura in lon/lat: fuori da qui la fonte è saltata nella scelta automatica.</summary>
    public BBox? Copertura { get; init; }
    /// <summary>Testo breve per la barra di stato.</summary>
    public string? TestoBarra { get; init; }
    /// <summary>Fonte aggiunta dall'utente (Opzioni → Fondi personalizzati).</summary>
    public bool Personalizzata { get; init; }

    public bool Copre(double lon, double lat) =>
        Copertura is not { } b || (lon >= b.MinX && lon <= b.MaxX && lat >= b.MinY && lat <= b.MaxY);

    public string TileUrl(int z, int x, int y, string? key) =>
        Url.Replace("{z}", z.ToString(CultureInfo.InvariantCulture))
           .Replace("{x}", x.ToString(CultureInfo.InvariantCulture))
           .Replace("{y}", y.ToString(CultureInfo.InvariantCulture))
           .Replace("{key}", Uri.EscapeDataString(key ?? ""));
}

public static class ImagerySources
{
    /// <summary>Esri World Imagery tramite ArcGIS Location Platform (serve la chiave API gratuita).</summary>
    public static readonly ImagerySource EsriWorldImagery = new()
    {
        Id = "esri", Nome = "Esri World Imagery", Kind = SourceKind.Xyz,
        Url = "https://ibasemaps-api.arcgis.com/arcgis/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}?token={key}",
        MaxZoom = 19, RichiedeChiave = true, ConsentitaInDxf = false,
        Attribuzione = "Foto: Esri, Vantor, Earthstar Geographics",
        Descrizione = "La più aggiornata. Richiede la chiave API gratuita di ArcGIS Location Platform.",
    };

    /// <summary>Ortofoto AGEA 2012 (Geoportale Nazionale MASE, servizio pubblico, citare la fonte).</summary>
    public static readonly ImagerySource Agea2012 = new()
    {
        Id = "agea2012", Nome = "Ortofoto AGEA 2012 (Geoportale Nazionale)", Kind = SourceKind.Wms,
        Url = "http://wms.pcn.minambiente.it/ogc?map=/ms_ogc/WMS_v1.3/raster/ortofoto_colore_12.map",
        WmsLayer32 = "OI.ORTOIMMAGINI.2012.32", WmsLayer33 = "OI.ORTOIMMAGINI.2012.33",
        WmsUtmEpsg = new[] { 32632, 32633 }, MaxZoom = 20,
        Attribuzione = "Ortofoto AGEA 2012 – Geoportale Nazionale (MASE)",
        Descrizione = "Foto aerea istituzionale del 2012, sempre disponibile.",
    };

    private static readonly BBox AreaNapoli = new(13.75, 40.48, 14.72, 41.10);
    private static readonly BBox AreaCampania = new(13.70, 39.95, 15.85, 41.55);

    /// <summary>Mosaico WorldView-3 2025 della Città Metropolitana di Napoli (GeoServer pubblico, nessun vincolo dichiarato).</summary>
    public static readonly ImagerySource CmNapoli2025 = new()
    {
        Id = "cmna2025", Nome = "WorldView-3 2025 (Città Metropolitana di Napoli)", Kind = SourceKind.Wms,
        Url = "https://sit.cittametropolitana.na.it/geoserver/raster/ows?",
        WmsLayer32 = "raster:2025_RGB", WmsLayer33 = "raster:2025_RGB",
        WmsUtmEpsg = new[] { 25832, 25833 }, WmsEpsgBase = 25800, MaxZoom = 20, Copertura = AreaNapoli,
        Attribuzione = "Mosaico WorldView-3 2025 – SIT Città Metropolitana di Napoli",
        TestoBarra = "Foto: WorldView-3 2025 (Città Metrop. Napoli)",
        Descrizione = "Satellitare 2025 ad alta risoluzione, solo area metropolitana di Napoli.",
    };

    /// <summary>Ortofoto AGEA 2023 pubblicata dalla Città Metropolitana di Napoli.</summary>
    public static readonly ImagerySource CmNapoli2023 = new()
    {
        Id = "cmna2023", Nome = "Ortofoto AGEA 2023 (Città Metropolitana di Napoli)", Kind = SourceKind.Wms,
        Url = "https://sit.cittametropolitana.na.it/geoserver/raster/ows?",
        WmsLayer32 = "raster:2023_AGEA", WmsLayer33 = "raster:2023_AGEA",
        WmsUtmEpsg = new[] { 25832, 25833 }, WmsEpsgBase = 25800, MaxZoom = 20, Copertura = AreaNapoli,
        Attribuzione = "Ortofoto AGEA 2023 – SIT Città Metropolitana di Napoli",
        TestoBarra = "Foto: AGEA 2023 (Città Metrop. Napoli)",
        Descrizione = "Ortofoto 2023, solo area metropolitana di Napoli.",
    };

    /// <summary>Ortofoto AGEA 2020 a 20 cm della Regione Campania (ArcGIS ImageServer).</summary>
    public static readonly ImagerySource Agea2020Campania = new()
    {
        Id = "agea2020cam", Nome = "Ortofoto AGEA 2020 (Regione Campania, 20 cm)", Kind = SourceKind.Wms, ArcGisExport = true,
        Url = "https://geomaps.regione.campania.it/server/rest/services/AGEA/sinfonia_ambiente_sde_agea_2020/ImageServer/exportImage",
        WmsUtmEpsg = new[] { 25832, 25833 }, WmsEpsgBase = 25800, MaxZoom = 21, Copertura = AreaCampania,
        Attribuzione = "Ortofoto AGEA 2020 – Regione Campania",
        TestoBarra = "Foto: AGEA 2020 (Regione Campania)",
        Descrizione = "Ortofoto 2020 a 20 cm, solo Campania.",
    };

    /// <summary>Sentinel-2 cloudless 2025 di EOX (10 m, solo come ripiego).</summary>
    public static readonly ImagerySource Sentinel2 = new()
    {
        Id = "s2", Nome = "Sentinel-2 cloudless 2025 (EOX)", Kind = SourceKind.Xyz,
        Url = "https://tiles.maps.eox.at/wmts/1.0.0/s2cloudless-2025_3857/default/GoogleMapsCompatible/{z}/{y}/{x}.jpg",
        MaxZoom = 15,
        Attribuzione = "Sentinel-2 cloudless 2025 by EOX IT Services GmbH (Contains modified Copernicus Sentinel data 2025)",
        Descrizione = "Immagine satellitare a 10 m: copre tutto ma è poco dettagliata.",
    };

    /// <summary>Google Satellite (riquadri XYZ senza chiave, fuori dalle condizioni d'uso di Google: solo su scelta dell'utente).</summary>
    public static readonly ImagerySource GoogleSatellite = new()
    {
        Id = "google", Nome = "Google Satellite", Kind = SourceKind.Xyz,
        Url = "https://mt1.google.com/vt/lyrs=s&x={x}&y={y}&z={z}",
        MaxZoom = 20,
        Attribuzione = "Immagini © Google",
        TestoBarra = "Foto: Google Satellite",
        Descrizione = "Riquadri Google senza chiave: possono smettere di funzionare in qualsiasi momento.",
    };

    public static readonly ImagerySource OpenStreetMap = new()
    {
        Id = "osm", Nome = "OpenStreetMap", Kind = SourceKind.Xyz,
        Url = "https://tile.openstreetmap.org/{z}/{x}/{y}.png",
        MaxZoom = 19, IsFoto = false,
        Attribuzione = "© OpenStreetMap contributors (ODbL)",
        Descrizione = "Mappa stradale.",
    };

    /// <summary>Ordine della cascata delle foto aeree.</summary>
    public static readonly ImagerySource[] Foto = { CmNapoli2025, EsriWorldImagery, CmNapoli2023, Agea2020Campania, Agea2012, Sentinel2 };
    public static readonly ImagerySource[] Predefinite = { CmNapoli2025, EsriWorldImagery, GoogleSatellite, CmNapoli2023, Agea2020Campania, Agea2012, Sentinel2, OpenStreetMap };

    /// <summary>Fonti aggiunte dall'utente (impostate all'avvio e dalle Opzioni).</summary>
    public static IReadOnlyList<ImagerySource> Personalizzate { get; set; } = Array.Empty<ImagerySource>();

    public static IEnumerable<ImagerySource> Tutte => Predefinite.Concat(Personalizzate);

    public static ImagerySource? ById(string? id) => Tutte.FirstOrDefault(s => s.Id == id);

    /// <summary>Crea una fonte da una definizione dell'utente.</summary>
    public static ImagerySource DaUtente(FonteUtente f) => new()
    {
        Id = f.Id, Nome = f.Nome, Kind = f.Tipo, Url = f.Url, Personalizzata = true,
        WmsLayer32 = f.Layer, WmsLayer33 = f.Layer, WmsEpsgGeo = 4326,
        MaxZoom = f.MaxZoom, IsFoto = f.Foto,
        Attribuzione = !string.IsNullOrWhiteSpace(f.Attribuzione) ? f.Attribuzione
            : QgisImport.IsGoogle(f.Url) ? "Immagini © Google" : f.Nome,
        TestoBarra = (f.Foto ? "Foto: " : "Mappa: ") + f.Nome,
        Descrizione = "Fonte personalizzata.",
    };
}

/// <summary>Fonte del fondo definita dall'utente (salvata nelle impostazioni).</summary>
public sealed class FonteUtente
{
    public string Id { get; set; } = "u_" + Guid.NewGuid().ToString("N")[..8];
    public string Nome { get; set; } = "";
    public SourceKind Tipo { get; set; } = SourceKind.Xyz;
    /// <summary>XYZ: modello con {x} {y} {z}. WMS: URL base del servizio.</summary>
    public string Url { get; set; } = "";
    public string? Layer { get; set; }
    public int MaxZoom { get; set; } = 20;
    public bool Foto { get; set; } = true;
    public string? Attribuzione { get; set; }
}

/// <summary>Data e fonte della foto Esri in un punto (servizio metadati di World Imagery).</summary>
public sealed record EsriImageryInfo(string Data, string Risoluzione, string Fornitore);

public static class EsriMetadata
{
    private const string ConfigUrl = "https://s3-us-west-2.amazonaws.com/config.maptiles.arcgis.com/waybackconfig.json";
    private static string? _metadataUrl;

    public static async Task<EsriImageryInfo?> QueryAsync(HttpFetcher http, double lat, double lon, CancellationToken ct)
    {
        try
        {
            if (_metadataUrl == null)
            {
                var cfg = await http.GetCachedAsync(ConfigUrl, ".json", ct, cacheDays: 7);
                using var doc = JsonDocument.Parse(cfg);
                _metadataUrl = doc.RootElement.EnumerateObject()
                    .Select(p => (Title: p.Value.GetProperty("itemTitle").GetString() ?? "", Url: p.Value.GetProperty("metadataLayerUrl").GetString() ?? ""))
                    .OrderByDescending(t => t.Title, StringComparer.Ordinal).First().Url;
            }
            string F(double v) => v.ToString("0.000000", CultureInfo.InvariantCulture);
            string url = $"{_metadataUrl}/identify?geometry={F(lon)},{F(lat)}&geometryType=esriGeometryPoint&sr=4326&layers=all" +
                         $"&tolerance=1&mapExtent={F(lon - 0.01)},{F(lat - 0.01)},{F(lon + 0.01)},{F(lat + 0.01)}&imageDisplay=400,400,96&returnGeometry=false&f=json";
            var bytes = await http.GetBytesAsync(url, ct, attempts: 2);
            using var d = JsonDocument.Parse(bytes);
            foreach (var r in d.RootElement.GetProperty("results").EnumerateArray())
            {
                var a = r.GetProperty("attributes");
                string date = a.TryGetProperty("SRC_DATE2", out var sd) ? sd.GetString() ?? "" : "";
                if (date is "" or "Null") continue;
                // SRC_DATE2 è nel formato mese/giorno/anno
                if (DateTime.TryParseExact(date, "M/d/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                    date = dt.ToString("dd/MM/yyyy");
                string res = a.TryGetProperty("SRC_RES", out var sr) ? sr.GetString() ?? "" : "";
                string prov = a.TryGetProperty("NICE_DESC", out var nd) ? nd.GetString() ?? "" : "";
                if (double.TryParse(res, NumberStyles.Float, CultureInfo.InvariantCulture, out var rm))
                    res = rm < 1 ? $"{rm * 100:0} cm" : $"{rm:0.#} m";
                return new EsriImageryInfo(date, res, prov);
            }
        }
        catch { }
        return null;
    }
}
