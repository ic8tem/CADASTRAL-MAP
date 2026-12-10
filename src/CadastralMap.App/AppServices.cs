using System.Security.Cryptography;
using System.Text;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Config;
using CadastralMap.Core.Geo;

namespace CadastralMap.App;

/// <summary>Servizi condivisi dall'intera applicazione.</summary>
public static class AppServices
{
    public static AppSettings Settings { get; private set; } = new();
    public static DiskCache Cache { get; private set; } = null!;
    public static HttpFetcher Http { get; private set; } = null!;
    public static AdeClient Ade { get; private set; } = null!;
    public static CatastoService Catasto { get; private set; } = null!;
    public static Comuni Comuni { get; private set; } = null!;
    public static Confini Confini { get; private set; } = null!;
    /// <summary>Copie dei comuni sul computer (riserva quando il WFS non risponde).</summary>
    public static CatastoOffline Offline { get; private set; } = null!;
    public static string Version => typeof(AppServices).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    /// <summary>Numero della compilazione su GitHub Actions; null per le copie compilate a mano o in Debug.</summary>
    public static string? NumeroCompilazione
    {
        get
        {
#if DEBUG
            return null;
#else
            foreach (var a in typeof(AppServices).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false))
                if (a is System.Reflection.AssemblyMetadataAttribute m && m.Key == "NumeroCompilazione" && !string.IsNullOrEmpty(m.Value)) return m.Value;
            return null;
#endif
        }
    }

    /// <summary>Versione esatta, con il numero della compilazione (per titolo e Informazioni).</summary>
    public static string VersioneCompleta => Version + (NumeroCompilazione is string n ? $" (compilazione {n})" : " (compilazione locale)");

    public static void Init()
    {
        Settings = AppSettings.Load();
        // Google Satellite ora è tra i fondi di serie: tolgo eventuali copie importate dalla 1.0.7
        var dopp = Settings.FontiPersonalizzate.Where(f => string.Equals(f.Url.Trim(), CadastralMap.Core.Imagery.ImagerySources.GoogleSatellite.Url, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var f in dopp)
        {
            if (Settings.FondoPreferito == f.Id) Settings.FondoPreferito = "google";
            Settings.FontiPersonalizzate.Remove(f);
        }
        AggiornaFontiPersonalizzate();
        Cache = new DiskCache(AppSettings.CacheFolder, Settings.CacheGiorni) { Enabled = Settings.CacheAttiva };
        _ = Task.Run(() => Cache.Purge());
        Http = new HttpFetcher(Cache);
        HttpFetcher.Log = NetLog.Write;
        Ade = new AdeClient(Http);
        Catasto = new CatastoService(Ade, Http);
        Offline = new CatastoOffline(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CADASTRAL-MAP", "offline"));
        Ade.Riserva = (tipo, area) => Settings.UsaCopiaOffline ? Offline.Cerca(tipo, area) : null;
        Ade.Preferita = (tipo, area) => Settings.UsaCopiaOffline && Settings.PreferisciCopiaOffline ? Offline.CercaSeCoperta(tipo, area) : null;
        Comuni = Comuni.Load();
        Confini = Confini.Load();
        LoadGrid();
    }

    public static void LoadGrid()
    {
        Crs.Roma40Grid = null;
        var path = Settings.GrigliatoRoma40;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) path = GrigliatoTrovato();
        if (path == null) return;
        try { Crs.Roma40Grid = Ntv2Grid.Load(path); }
        catch (Exception ex) { CrashLog.Write(ex); }
    }

    /// <summary>
    /// Grigliato NTv2 (.gsb) messo dall'utente in una cartella nota, usato senza doverlo scegliere nelle Opzioni:
    /// "griglie" accanto al programma, Documenti/CADASTRAL-MAP o la cartella dei dati del programma.
    /// </summary>
    public static string? GrigliatoTrovato()
    {
        var cartelle = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "griglie"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CADASTRAL-MAP"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CADASTRAL-MAP", "griglie"),
        };
        foreach (var c in cartelle)
        {
            if (!Directory.Exists(c)) continue;
            var f = Directory.GetFiles(c, "*.gsb").OrderBy(x => x).FirstOrDefault();
            if (f != null) return f;
        }
        return null;
    }

    public static void Shutdown()
    {
        Settings.Save();
        Sister.SisterHost.Close();
    }

    // ------------------------------------------------------------------ chiave Esri cifrata con DPAPI

    public static void AggiornaFontiPersonalizzate() =>
        CadastralMap.Core.Imagery.ImagerySources.Personalizzate =
            Settings.FontiPersonalizzate.Where(f => !string.IsNullOrWhiteSpace(f.Url))
                .Select(CadastralMap.Core.Imagery.ImagerySources.DaUtente).ToList();

    public static string? EsriKey
    {
        get
        {
            if (string.IsNullOrEmpty(Settings.EsriKeyProtetta)) return null;
            try
            {
#if WINDOWS
                var data = ProtectedData.Unprotect(Convert.FromBase64String(Settings.EsriKeyProtetta), Entropy, DataProtectionScope.CurrentUser);
#else
                var data = Convert.FromBase64String(Settings.EsriKeyProtetta);
#endif
                return Encoding.UTF8.GetString(data);
            }
            catch { return null; }
        }
        set
        {
            if (string.IsNullOrWhiteSpace(value)) { Settings.EsriKeyProtetta = null; return; }
#if WINDOWS
            var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), Entropy, DataProtectionScope.CurrentUser);
#else
            // macOS/Linux: niente DPAPI, la chiave resta nel file delle impostazioni del profilo utente
            var data = Encoding.UTF8.GetBytes(value.Trim());
#endif
            Settings.EsriKeyProtetta = Convert.ToBase64String(data);
        }
    }

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CADASTRAL-MAP/esri");
    private static readonly byte[] EntropyZornade = Encoding.UTF8.GetBytes("CADASTRAL-MAP/zornade");

    /// <summary>Token personale Zornade, cifrato come la chiave Esri; mai scritto nei log.</summary>
    public static string? ZornadeToken
    {
        get
        {
            if (string.IsNullOrEmpty(Settings.ZornadeTokenProtetto)) return null;
            try
            {
#if WINDOWS
                var data = ProtectedData.Unprotect(Convert.FromBase64String(Settings.ZornadeTokenProtetto), EntropyZornade, DataProtectionScope.CurrentUser);
#else
                var data = Convert.FromBase64String(Settings.ZornadeTokenProtetto);
#endif
                return Encoding.UTF8.GetString(data);
            }
            catch { return null; }
        }
        set
        {
            if (string.IsNullOrWhiteSpace(value)) { Settings.ZornadeTokenProtetto = null; return; }
#if WINDOWS
            var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), EntropyZornade, DataProtectionScope.CurrentUser);
#else
            var data = Encoding.UTF8.GetBytes(value.Trim());
#endif
            Settings.ZornadeTokenProtetto = Convert.ToBase64String(data);
        }
    }
}
