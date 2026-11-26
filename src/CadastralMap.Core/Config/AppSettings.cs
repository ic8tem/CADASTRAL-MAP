using System.Text.Json;
using System.Text.Json.Serialization;

namespace CadastralMap.Core.Config;

public enum AngoloCartiglio { BassoDestra, BassoSinistra, AltoDestra, AltoSinistra }
public enum OrigineDxf { BaricentroSelezione, Utm, GaussBoaga, CassiniSoldner }
public enum TipoLinea { Continua, Tratteggiata }

/// <summary>Stile di un livello di esportazione (PDF e DXF).</summary>
public sealed class LayerStyle
{
    public string Colore { get; set; } = "#000000";
    public double SpessoreMm { get; set; } = 0.13;
    public TipoLinea Linea { get; set; } = TipoLinea.Continua;
    public string Font { get; set; } = "Helvetica";
    public double AltezzaTestoMm { get; set; } = 2.0;
    public int TrasparenzaPercento { get; set; } = 0;

    public LayerStyle Clone() => (LayerStyle)MemberwiseClone();
}

/// <summary>Insieme di stili con nome (es. "Predefinito", "Bianco e nero").</summary>
public sealed class StyleSet
{
    public string Nome { get; set; } = "Predefinito";
    public LayerStyle Particelle { get; set; } = new() { Colore = "#000000", SpessoreMm = 0.13, AltezzaTestoMm = 1.8 };
    public LayerStyle Foglio { get; set; } = new() { Colore = "#D00000", SpessoreMm = 0.35 };
    public LayerStyle Numeri { get; set; } = new() { Colore = "#000000", AltezzaTestoMm = 1.8 };
    public LayerStyle Selezione { get; set; } = new() { Colore = "#0057D9", SpessoreMm = 0.50, TrasparenzaPercento = 75 };
    public LayerStyle Cartiglio { get; set; } = new() { Colore = "#000000", SpessoreMm = 0.25, AltezzaTestoMm = 2.5, TrasparenzaPercento = 0 };
    public LayerStyle Crocette { get; set; } = new() { Colore = "#0040A0", SpessoreMm = 0.18, AltezzaTestoMm = 1.6 };
    public LayerStyle Vestizioni { get; set; } = new() { TrasparenzaPercento = 0 };
    public LayerStyle Fondo { get; set; } = new() { TrasparenzaPercento = 0 };
    /// <summary>Passo delle crocette in metri (0 = automatico in base alla scala).</summary>
    public double PassoCrocetteM { get; set; } = 0;

    public StyleSet Clone(string? nome = null)
    {
        var json = JsonSerializer.Serialize(this, AppSettings.JsonOptions);
        var c = JsonSerializer.Deserialize<StyleSet>(json, AppSettings.JsonOptions)!;
        if (nome != null) c.Nome = nome;
        return c;
    }

    public static StyleSet Predefinito() => new();

    public static StyleSet BiancoNero()
    {
        var s = new StyleSet { Nome = "Bianco e nero" };
        s.Foglio.Colore = "#000000"; s.Selezione.Colore = "#000000"; s.Crocette.Colore = "#000000";
        return s;
    }
}

/// <summary>Impostazioni salvate in %APPDATA%\CADASTRAL-MAP\impostazioni.json.</summary>
public sealed class AppSettings
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public int CacheGiorni { get; set; } = 7;
    public bool CacheAttiva { get; set; } = true;
    /// <summary>Chiave API Esri cifrata con DPAPI (base64).</summary>
    public string? EsriKeyProtetta { get; set; }
    public string FondoPreferito { get; set; } = "auto";
    /// <summary>Fondi aggiunti dall'utente (XYZ o WMS), anche importati da un progetto QGIS.</summary>
    public List<CadastralMap.Core.Imagery.FonteUtente> FontiPersonalizzate { get; set; } = new();
    public int OpacitaCatastoPercento { get; set; } = 85;
    /// <summary>Mostra la foto dentro le particelle (riempimento crema reso trasparente).</summary>
    public bool FotoSottoParticelle { get; set; } = true;
    public string RedattoDa { get; set; } = "";
    public bool CartiglioAttivo { get; set; } = true;
    public AngoloCartiglio AngoloCartiglio { get; set; } = AngoloCartiglio.BassoDestra;
    public bool CartiglioSemitrasparente { get; set; } = false;
    public string? GrigliatoRoma40 { get; set; }
    public string DxfVersione { get; set; } = "R2018";
    public OrigineDxf DxfOrigine { get; set; } = OrigineDxf.BaricentroSelezione;
    public string? CartellaEsportazione { get; set; }
    public string StileAttivo { get; set; } = "Predefinito";
    public List<StyleSet> Stili { get; set; } = new() { StyleSet.Predefinito(), StyleSet.BiancoNero() };
    public int ScalaEsportazione { get; set; } = 500;
    public double UltimoCentroLat { get; set; } = 40.5507;
    public double UltimoCentroLon { get; set; } = 14.2425;
    public double UltimiMetriPerPixel { get; set; } = 1.0;
    public bool SisterTieniSessione { get; set; } = true;
    /// <summary>Controlla all'avvio (una volta al giorno) se su GitHub c'è una versione nuova.</summary>
    public bool ControllaAggiornamenti { get; set; } = true;
    public DateTime UltimoControlloAggiornamenti { get; set; }
    /// <summary>Versione che l'utente ha scelto di saltare.</summary>
    public string? VersioneSaltata { get; set; }
    /// <summary>Agganci alle coordinate catastali Cassini-Soldner (uno per comune o gruppo di fogli).</summary>
    public List<CadastralMap.Core.Geo.AggancioCassini> AgganciCassini { get; set; } = new();
    public string? AggancioAttivo { get; set; }

    public CadastralMap.Core.Geo.AggancioCassini? Aggancio => AgganciCassini.FirstOrDefault(a => a.Nome == AggancioAttivo);

    /// <summary>Fogli CXF caricati dall'utente (facoltativi) e loro uso nella visualizzazione.</summary>
    public List<CxfImportato> FogliCxf { get; set; } = new();
    public bool MostraCxf { get; set; } = true;
    public bool DxfUsaCxf { get; set; } = true;
    /// <summary>Cartella con i PDF delle monografie dei punti fiduciali (es. B696-0040-12.pdf).</summary>
    public string? CartellaMonografie { get; set; }

    [JsonIgnore]
    public StyleSet Stile => Stili.FirstOrDefault(s => s.Nome == StileAttivo) ?? Stili.FirstOrDefault() ?? StyleSet.Predefinito();

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CADASTRAL-MAP");
    public static string CacheFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CADASTRAL-MAP", "cache");
    private static string FilePath => Path.Combine(Folder, "impostazioni.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions);
                if (s != null)
                {
                    if (s.Stili.Count == 0) s.Stili.Add(StyleSet.Predefinito());
                    return s;
                }
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(tmp, FilePath, true);
        }
        catch { }
    }
}

/// <summary>Foglio CXF analizzato: fiduciali, aggancio e dati per il controllo dell'aggiornamento.</summary>
public sealed class CxfImportato
{
    public string NomeMappa { get; set; } = "";
    public string Comune { get; set; } = "";
    public int Foglio { get; set; }
    public string? File { get; set; }
    public DateTime Caricato { get; set; } = DateTime.Now;
    public string Sistema { get; set; } = "";
    public bool Usa { get; set; } = true;
    public string? Aggancio { get; set; }
    public List<CadastralMap.Core.Catasto.FiducialeTrovato> Fiduciali { get; set; } = new();
    public List<string> Particelle { get; set; } = new();
    public CadastralMap.Core.Catasto.GeorefCxf? Georef { get; set; }
    /// <summary>Copia del CXF nella cartella dati del programma (per mappa e DXF).</summary>
    public string? FileSalvato { get; set; }
    public bool DaCoppia { get; set; }
    public DateTime UltimoControllo { get; set; }
    /// <summary>Differenze trovate con la mappa online all'ultimo controllo (vuoto = uguale).</summary>
    public string? Cambiamenti { get; set; }
}
