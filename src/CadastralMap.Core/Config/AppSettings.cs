using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CadastralMap.Core.Config;

public enum AngoloCartiglio { BassoDestra, BassoSinistra, AltoDestra, AltoSinistra }
public enum OrigineDxf { BaricentroSelezione, Utm, GaussBoaga, CassiniSoldner }
public enum TipoLinea { Continua, Tratteggiata }

/// <summary>
/// Correzione a mano della posizione di un originale d'impianto: rototraslazione con scala in UTM del fuso
/// (Est' = A·Est − B·Nord + C, Nord' = B·Est + A·Nord + D), stimata su punti di appoggio.
/// </summary>
public sealed class CorrezioneOriginale
{
    public int Zona { get; set; }
    public double A { get; set; } = 1;
    public double B { get; set; }
    public double C { get; set; }
    public double D { get; set; }
    public int Punti { get; set; }
    public double ScartoQuadraticoMedio { get; set; }
    public DateTime Data { get; set; }
}

/// <summary>Stato di uno strato della mappa nel pannello dei layer.</summary>
/// <summary>
/// Sviluppo di un originale d'impianto rimesso al suo posto: riquadro dell'immagine originale (pixel del JPG) e posizione
/// dei suoi spigoli sulla mappa (gradi ETRS89), ricavata da punti di appoggio.
/// </summary>
public sealed class SviluppoApplicato
{
    public string NomeMappa { get; set; } = "";
    public int X0 { get; set; }
    public int Y0 { get; set; }
    public int X1 { get; set; }
    public int Y1 { get; set; }
    public double TLLat { get; set; }
    public double TLLon { get; set; }
    public double TRLat { get; set; }
    public double TRLon { get; set; }
    public double BLLat { get; set; }
    public double BLLon { get; set; }
    /// <summary>Descrizione dell'appoggio (punti, scala, scarti).</summary>
    public string? Nota { get; set; }
}

public sealed class StatoStrato
{
    public bool Visibile { get; set; } = true;
    public int OpacitaPercento { get; set; } = 100;
}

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

    /// <summary>
    /// Voci del file che questa versione non conosce (scritte da una versione più nuova o più vecchia):
    /// vengono rilette e riscritte così come sono, senza perderle.
    /// </summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Altre { get; set; }

    /// <summary>Contenuto del file com'era all'ultima lettura o scrittura: al salvataggio si scrivono solo le voci cambiate.</summary>
    [JsonIgnore] private JsonObject? _letto;

    /// <summary>Voci di serie (es. "stile:Bianco e nero") già proposte: non vengono rimesse se l'utente le ha cancellate.</summary>
    public List<string>? VociDiSerieProposte { get; set; }

    public int CacheGiorni { get; set; } = 7;
    public bool CacheAttiva { get; set; } = true;
    /// <summary>Chiave API Esri cifrata con DPAPI (base64).</summary>
    public string? EsriKeyProtetta { get; set; }
    /// <summary>Token Zornade (dati arricchiti delle particelle) cifrato con DPAPI su Windows (base64).</summary>
    public string? ZornadeTokenProtetto { get; set; }
    public string FondoPreferito { get; set; } = "auto";
    /// <summary>Fondi aggiunti dall'utente (XYZ o WMS), anche importati da un progetto QGIS.</summary>
    public List<CadastralMap.Core.Imagery.FonteUtente> FontiPersonalizzate { get; set; } = new();
    public int OpacitaCatastoPercento { get; set; } = 85;
    /// <summary>Mostra la foto dentro le particelle (riempimento crema reso trasparente).</summary>
    public bool FotoSottoParticelle { get; set; } = true;
    public string RedattoDa { get; set; } = "";
    /// <summary>Intestazione del cartiglio (studio, tecnico, albo…), una o più righe.</summary>
    public string CartiglioIntestazione { get; set; } = "";
    public string CartiglioCommittente { get; set; } = "";
    public string CartiglioPratica { get; set; } = "";
    public string CartiglioNote { get; set; } = "";
    /// <summary>Legenda degli elementi presenti nella tavola, in fondo al cartiglio.</summary>
    public bool CartiglioLegenda { get; set; } = true;
    public bool CartiglioAttivo { get; set; } = true;
    public AngoloCartiglio AngoloCartiglio { get; set; } = AngoloCartiglio.BassoDestra;
    public bool CartiglioSemitrasparente { get; set; } = false;
    public string? GrigliatoRoma40 { get; set; }
    /// <summary>L'avviso sul grigliato Roma40 per i fogli in Gauss-Boaga è già stato mostrato.</summary>
    public bool AvvisoGrigliatoMostrato { get; set; }
    /// <summary>Scala dell'interfaccia (1 = 100%); 0 = quella di Windows. Vale dal riavvio.</summary>
    public double ScalaInterfaccia { get; set; }
    /// <summary>Riscarica da sola ogni mese le TAF scaricate dal sito dell'Agenzia.</summary>
    public bool TafAutomatica { get; set; } = true;
    /// <summary>Alla fine di ogni misura chiede un nome (per esempio "distacco dal confine").</summary>
    public bool MisureConNome { get; set; }
    /// <summary>Con un DEM caricato: quote degli estremi e dislivello nel testo della misura.</summary>
    public bool MisureConQuote { get; set; }
    /// <summary>Originali d'impianto con la carta sbiancata: via il giallo del foglio antico, il rosso dei fabbricati resta.</summary>
    public bool OriginaliCartaBianca { get; set; }
    /// <summary>Con il catasto a sole linee sopra gli originali: colore delle campiture dei fabbricati attuali (azzurro, verde, viola, grigio, nessuna, arancio).</summary>
    public string CampituraFabbricatiAttuali { get; set; } = "azzurro";
    /// <summary>Sviluppi degli originali d'impianto rimessi al loro posto.</summary>
    public List<SviluppoApplicato> SviluppiApplicati { get; set; } = new();
    /// <summary>La banda del confronto con l'impianto è stata chiusa con "Va bene, chiudi": resta nascosta finché non la si richiama da Impianto.</summary>
    public bool BandaImpiantoChiusa { get; set; }
    /// <summary>Simbolo dei punti fiduciali sulla mappa: triangolo, cerchio, rombo o quadrato.</summary>
    public string SimboloFiduciale { get; set; } = "triangolo";
    /// <summary>Dimensione del simbolo dei fiduciali (1 = normale, da 0,5 a 3).</summary>
    public double DimensioneFiduciale { get; set; } = 1.0;
    public string DxfVersione { get; set; } = "R2018";
    public OrigineDxf DxfOrigine { get; set; } = OrigineDxf.BaricentroSelezione;
    /// <summary>Scrive nel DXF la posizione geografica per il comando GEOLOCALIZZAZIONE di AutoCAD (dal formato 2010).</summary>
    public bool DxfGeolocalizza { get; set; }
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
    /// <summary>Su Windows (programma installato): scarica gli aggiornamenti in sottofondo e li installa alla chiusura, senza chiedere.</summary>
    public bool AggiornaDaSolo { get; set; } = true;
    /// <summary>Dimensione di un pixel dello schermo in mm, per la scala a video (0,28 = valore standard OGC; si tara con un righello).</summary>
    public double PixelSchermoMm { get; set; } = 0.28;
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
    /// <summary>Ultime particelle cercate: "codice comune|sezione|foglio|particella" (le più recenti prima).</summary>
    public List<string> UltimeRicerche { get; set; } = new();
    /// <summary>Preferiti: particelle e zone di lavoro con un nome.</summary>
    public List<Preferito> Preferiti { get; set; } = new();
    /// <summary>Misura: aggancio ai vertici della mappa catastale (facoltativo).</summary>
    public bool AgganciaMappa { get; set; }
    /// <summary>Modi dell'osnap (vertici, punti medi, intersezioni, linea, fiduciali, perpendicolare).</summary>
    public int OsnapModi { get; set; } = 63;
    /// <summary>Fonti dell'osnap: 1 mappa dell'Agenzia, 2 CXF, 4 rilievo.</summary>
    public int OsnapFonti { get; set; } = 7;
    public bool DxfUsaCxf { get; set; } = true;
    /// <summary>Cartella con i PDF delle monografie dei punti fiduciali (es. B696-0040-12.pdf).</summary>
    public string? CartellaMonografie { get; set; }
    /// <summary>Tabelle Attuali dei punti Fiduciali (TAF) provinciali scaricate dal sito dell'Agenzia o caricate da file.</summary>
    public List<TafProvinciale> Taf { get; set; } = new();
    /// <summary>Riscarica da sola la TAF quando ha più di 30 giorni (l'Agenzia la aggiorna ogni mese).</summary>
    public bool AggiornaTaf { get; set; } = true;
    /// <summary>Mostra sulla mappa i punti fiduciali della TAF che non sono nei CXF caricati.</summary>
    public bool MostraTaf { get; set; } = true;
    /// <summary>Originali d'impianto sulla mappa (quelli incorporati e quelli caricati).</summary>
    public bool MostraOriginali { get; set; } = true;
    /// <summary>Originali d'impianto ritagliati sul bordo del loro foglio (mappa attuale o CXF), per affiancare i fogli vicini.</summary>
    public bool OriginaliRitaglio { get; set; } = true;
    /// <summary>Margine del ritaglio oltre il bordo del foglio, in metri.</summary>
    public double OriginaliMargineRitaglio { get; set; } = 5;
    /// <summary>Carta degli originali trasparente: resta solo l'inchiostro, a bordo foglio si vedono entrambi i fogli.</summary>
    public bool OriginaliCartaTrasparente { get; set; }
    /// <summary>Con gli originali d'impianto sulla mappa, il catasto attuale si disegna a sole linee sopra di loro.</summary>
    public bool CatastoSoloLineeSuOriginali { get; set; } = true;
    /// <summary>Linee del catasto attuale in rosso sopra gli originali.</summary>
    public bool CatastoLineeRosse { get; set; } = true;
    /// <summary>Pannello dei layer: visibilità e opacità degli strati che non hanno un'impostazione propria (fondo, dem, cxf, fiduciali, rilievo…).</summary>
    public Dictionary<string, StatoStrato> Strati { get; set; } = new();
    /// <summary>Correzioni a mano della posizione degli originali d'impianto, per nome della mappa (es. B696_000400).</summary>
    public Dictionary<string, CorrezioneOriginale> CorrezioniOriginali { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int OpacitaOriginaliPercento { get; set; } = 70;
    /// <summary>Originali d'impianto collegati nel DXF (layer ORIGINALE_IMPIANTO).</summary>
    public bool OriginaliNelDxf { get; set; } = true;
    /// <summary>Originali nascosti dall'utente (nome mappa, es. B696_000100).</summary>
    public List<string> OriginaliNascosti { get; set; } = new();
    /// <summary>Origini Cassini-Soldner per comune (codice → stringa PROJ o WKT), inserite o importate dall'utente.</summary>
    public Dictionary<string, string> OriginiCassini { get; set; } = new();
    /// <summary>Usa la copia sul computer quando il WFS dell'Agenzia non risponde.</summary>
    public bool UsaCopiaOffline { get; set; } = true;
    /// <summary>Usa la copia del comune sul computer per prima, senza aspettare l'Agenzia (la mappa a video resta online).</summary>
    public bool PreferisciCopiaOffline { get; set; } = true;

    [JsonIgnore]
    public StyleSet Stile => Stili.FirstOrDefault(s => s.Nome == StileAttivo) ?? Stili.FirstOrDefault() ?? StyleSet.Predefinito();

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CADASTRAL-MAP");
    public static string CacheFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CADASTRAL-MAP", "cache");
    private static string FilePath => Path.Combine(Folder, "impostazioni.json");

    private static string FileCopia => Path.Combine(Folder, "impostazioni.copia.json");

    /// <summary>
    /// Se all'avvio il file delle impostazioni era rovinato: dove è stato messo da parte e se le impostazioni vengono dalla
    /// copia di sicurezza (null se tutto bene). La finestra principale lo segnala.
    /// </summary>
    [JsonIgnore] public static (string FileRovinato, bool DaCopia, DateTime? DataCopia)? Ripristino { get; private set; }

    private static AppSettings? Leggi(string percorso)
    {
        string testo = File.ReadAllText(percorso);
        if (string.IsNullOrWhiteSpace(testo)) throw new JsonException("file vuoto");
        var s = JsonSerializer.Deserialize<AppSettings>(testo, JsonOptions) ?? throw new JsonException("contenuto non valido");
        try { s._letto = JsonNode.Parse(testo) as JsonObject; } catch { }
        if (s.Stili.Count == 0) s.Stili.Add(StyleSet.Predefinito());
        return s;
    }

    /// <summary>
    /// Legge le impostazioni. Copia di sicurezza: a ogni lettura riuscita il file viene copiato in impostazioni.copia.json;
    /// se il file principale non si legge (vuoto, troncato, rovinato) lo si mette da parte con data e ora e si riparte dalla copia.
    /// </summary>
    public static AppSettings Load()
    {
        AppSettings? s = null;
        if (File.Exists(FilePath))
        {
            try
            {
                s = Leggi(FilePath);
                try { File.Copy(FilePath, FileCopia, true); } catch { }
            }
            catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException or InvalidOperationException or UnauthorizedAccessException)
            {
                string rovinato = Path.Combine(Folder, $"impostazioni.rovinato-{DateTime.Now:yyyyMMdd-HHmmss}.json");
                try { File.Move(FilePath, rovinato); } catch { rovinato = FilePath; }
                AppSettings? c = null;
                if (File.Exists(FileCopia)) { try { c = Leggi(FileCopia); } catch { } }
                if (c != null)
                {
                    c._letto = null; // il file principale non c'è più: al primo salvataggio si riscrive tutto
                    s = c;
                    try { File.Copy(FileCopia, FilePath, true); } catch { }
                }
                Ripristino = (rovinato, c != null, c != null ? File.GetLastWriteTime(FileCopia) : null);
            }
        }
        bool nuovo = s == null;
        s ??= new AppSettings();
        s.AggiungiVociDiSerie(nuovo);
        return s;
    }

    /// <summary>Stili di serie: ognuno aggiunto una sola volta; se l'utente lo cancella non torna.</summary>
    private void AggiungiVociDiSerie(bool nuovo)
    {
        var serie = new[] { StyleSet.Predefinito(), StyleSet.BiancoNero() };
        if (VociDiSerieProposte == null)
        {
            // primo avvio di una versione che tiene l'elenco: le voci di serie di oggi si considerano già viste
            VociDiSerieProposte = serie.Select(x => "stile:" + x.Nome).ToList();
            return;
        }
        foreach (var st in serie)
        {
            string k = "stile:" + st.Nome;
            if (VociDiSerieProposte.Contains(k)) continue;
            if (!Stili.Any(x => x.Nome == st.Nome)) Stili.Add(st);
            VociDiSerieProposte.Add(k);
        }
    }

    /// <summary>
    /// Salva le impostazioni. Se il file è stato cambiato da un'altra copia del programma dopo l'ultima lettura,
    /// si scrivono solo le voci cambiate da questa copia e si tengono le altre come sono sul disco.
    /// </summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var nostro = JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();
            JsonObject finale = nostro;
            if (_letto != null && File.Exists(FilePath))
            {
                JsonObject? disco = null;
                try { disco = JsonNode.Parse(File.ReadAllText(FilePath)) as JsonObject; } catch { }
                if (disco != null && !JsonNode.DeepEquals(disco, _letto))
                {
                    finale = disco;
                    foreach (var (k, v) in nostro.ToList())
                    {
                        bool cambiataQui = !JsonNode.DeepEquals(v, _letto[k]);
                        if (cambiataQui || !finale.ContainsKey(k)) finale[k] = v?.DeepClone();
                    }
                }
            }
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, finale.ToJsonString(JsonOptions));
            File.Move(tmp, FilePath, true);
            _letto = finale.DeepClone().AsObject();
        }
        catch { }
    }
}

/// <summary>TAF di una provincia salvata sul computer.</summary>
/// <summary>Particelle o zona di lavoro salvate con un nome.</summary>
public sealed class Preferito
{
    public string Nome { get; set; } = "";
    public string Comune { get; set; } = "";
    /// <summary>Particelle come "sezione|foglio|particella".</summary>
    public List<string> Particelle { get; set; } = new();
    public double Lat { get; set; }
    public double Lon { get; set; }
    public double Mpp { get; set; }
}

public sealed class TafProvinciale
{
    /// <summary>Sigla della provincia del comune per cui è stata presa (es. NA).</summary>
    public string Sigla { get; set; } = "";
    /// <summary>Ufficio da cui è stata scaricata (es. NA1), vuoto se caricata da file.</summary>
    public string Ufficio { get; set; } = "";
    public string File { get; set; } = "";
    public DateTime Aggiornata { get; set; }
    /// <summary>Codici dei comuni presenti nel file.</summary>
    public List<string> Comuni { get; set; } = new();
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
    /// <summary>
    /// CXF in coordinate catastali senza aggancio perché la mappa online non ha risposto: il programma riprova da solo
    /// (all'avvio e ogni 10 minuti) finché l'aggancio non si calcola.
    /// </summary>
    public bool AggancioDaRifare { get; set; }
}
