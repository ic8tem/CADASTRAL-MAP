using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

public enum StatoServizio { Sconosciuto, Ok, Lento, NonRaggiungibile }

/// <summary>
/// Client HTTP condiviso: tentativi ripetuti con attese crescenti, poche connessioni simultanee,
/// cache su disco e stato del servizio catastale per la barra in basso.
/// </summary>
public sealed class HttpFetcher
{
    public const string UserAgent = "CADASTRAL-MAP/1.0 (Windows; programma desktop)";
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate;
    public DiskCache Cache { get; }

    public HttpFetcher(DiskCache cache, int maxConcurrent = 6)
    {
        Cache = cache;
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            MaxConnectionsPerServer = maxConcurrent,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(90) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        _gate = new SemaphoreSlim(maxConcurrent);
    }

    public HttpClient Raw => _http;

    /// <summary>Registro facoltativo delle richieste (url, esito, byte, durata).</summary>
    public static Action<string>? Log { get; set; }

    /// <summary>Tempo massimo per singolo tentativo.</summary>
    public TimeSpan TimeoutTentativo { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Scarica con fino a <paramref name="attempts"/> tentativi (attese 1, 2, 4, 8 s).</summary>
    public async Task<byte[]> GetBytesAsync(string url, CancellationToken ct, int attempts = 4, Action<TimeSpan, bool>? report = null)
    {
        Exception? last = null;
        for (int i = 0; i < attempts; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (i > 0) await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, i - 1)), ct);
            await _gate.WaitAsync(ct);
            var sw = Stopwatch.StartNew();
            using var tcs = CancellationTokenSource.CreateLinkedTokenSource(ct);
            tcs.CancelAfter(TimeoutTentativo);
            try
            {
                using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseContentRead, tcs.Token);
                if ((int)resp.StatusCode >= 500 || resp.StatusCode == HttpStatusCode.TooManyRequests)
                    throw new HttpRequestException($"Errore {(int)resp.StatusCode} dal server");
                resp.EnsureSuccessStatusCode();
                var data = await resp.Content.ReadAsByteArrayAsync(tcs.Token);
                report?.Invoke(sw.Elapsed, true);
                Log?.Invoke($"OK  {(int)resp.StatusCode} {data.Length,9} byte {sw.ElapsedMilliseconds,6} ms  {Trim(url)}");
                return data;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                last = ex is OperationCanceledException ? new TimeoutException($"nessuna risposta in {TimeoutTentativo.TotalSeconds:0} s") : ex;
                report?.Invoke(sw.Elapsed, false);
                Log?.Invoke($"ERR tentativo {i + 1}/{attempts} {sw.ElapsedMilliseconds,6} ms  {last.Message}  {Trim(url)}");
            }
            finally { _gate.Release(); }
        }
        var host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "server";
        var req = System.Text.RegularExpressions.Regex.Match(url, @"REQUEST=(\w+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value;
        var type = System.Text.RegularExpressions.Regex.Match(url, @"(?:TYPENAMES|LAYERS)=([^&]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value;
        throw new HttpRequestException($"{host} non ha risposto dopo {attempts} tentativi ({req} {Uri.UnescapeDataString(type)}): {last?.Message}", last);
    }

    private static string Trim(string url)
    {
        int k = url.IndexOf("token=", StringComparison.OrdinalIgnoreCase);
        return k >= 0 ? url[..(k + 6)] + "…" : url; // la chiave Esri non va nel registro
    }

    public async Task<byte[]> GetCachedAsync(string url, string ext, CancellationToken ct, bool bypassCache = false, Action<TimeSpan, bool>? report = null, int? cacheDays = null)
    {
        if (!bypassCache)
        {
            var c = Cache.Get(url, ext, cacheDays);
            if (c != null) return c;
        }
        var data = await GetBytesAsync(url, ct, report: report);
        Cache.Put(url, data, ext);
        return data;
    }
}

/// <summary>Accesso ai servizi WMS/WFS del Geoportale Cartografico Catastale (Agenzia delle Entrate, CC BY 4.0).</summary>
public sealed class AdeClient
{
    public const string WmsUrl = "https://wms.cartografia.agenziaentrate.gov.it/inspire/wms/ows01.php";
    public const string WfsUrl = "https://wfs.cartografia.agenziaentrate.gov.it/inspire/wfs/owfs01.php";
    public const string Attribution = "© Agenzia delle Entrate – Cartografia catastale CC BY 4.0";

    /// <summary>Strati WMS usati come "vestizioni" (fabbricati, acque, strade, simboli).</summary>
    public const string LayersVestizioni = "acque,strade,fabbricati,vestizioni,simbolo_graffa";
    /// <summary>Strati WMS per la consultazione a video.</summary>
    public const string LayersVideo = "CP.CadastralZoning,acque,strade,CP.CadastralParcel,fabbricati,vestizioni,codice_plla,simbolo_graffa";

    private readonly HttpFetcher _http;
    public StatoServizio Stato { get; private set; } = StatoServizio.Sconosciuto;
    public event Action<StatoServizio>? StatoCambiato;

    public AdeClient(HttpFetcher http) { _http = http; }

    private void Report(TimeSpan t, bool ok)
    {
        var s = !ok ? StatoServizio.NonRaggiungibile : t.TotalSeconds > 8 ? StatoServizio.Lento : StatoServizio.Ok;
        if (s != Stato) { Stato = s; StatoCambiato?.Invoke(s); }
    }

    public void ReportWms(bool ok, TimeSpan t) => Report(t, ok);

    private static string F(double v) => v.ToString("0.0000000", CultureInfo.InvariantCulture);

    public static string WfsBboxUrl(string typeName, BBox lonLat, int count = 500) =>
        $"{WfsUrl}?SERVICE=WFS&VERSION=2.0.0&REQUEST=GetFeature&TYPENAMES={typeName}" +
        $"&BBOX={F(lonLat.MinY)},{F(lonLat.MinX)},{F(lonLat.MaxY)},{F(lonLat.MaxX)}&COUNT={count}";

    /// <summary>URL GetMap WMS 1.3.0 in ETRS89/UTM (asse E,N).</summary>
    public static string WmsGetMapUrl(string layers, int zone, BBox utm, int width, int height)
    {
        string f(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        return $"{WmsUrl}?SERVICE=WMS&VERSION=1.3.0&REQUEST=GetMap&LAYERS={layers}&STYLES=&CRS=EPSG:{Crs.EtrsUtmEpsg(zone)}" +
               $"&BBOX={f(utm.MinX)},{f(utm.MinY)},{f(utm.MaxX)},{f(utm.MaxY)}&WIDTH={width}&HEIGHT={height}&FORMAT=image/png&TRANSPARENT=TRUE";
    }

    /// <summary>
    /// Scarica tutte le pagine di un GetFeature per BBOX. Il callback <paramref name="stop"/> permette di
    /// interrompere appena trovata la feature cercata.
    /// </summary>
    public async Task<List<CadFeature>> GetFeaturesAsync(string typeName, BBox lonLat, CancellationToken ct,
        Func<CadFeature, bool>? stop = null, IProgress<string>? progress = null, bool bypassCache = false, int maxPages = 200)
    {
        try { return await GetFeaturesOnlineAsync(typeName, lonLat, ct, stop, progress, bypassCache, maxPages); }
        catch (Exception ex) when (!ct.IsCancellationRequested && Riserva != null && ex is IOException or HttpRequestException or TaskCanceledException or GmlParser.WfsException)
        {
            List<CadFeature>? r = null;
            try { r = Riserva(typeName, lonLat); } catch { }
            if (r == null) throw;
            HttpFetcher.Log?.Invoke($"WFS non disponibile ({ex.Message}): uso la copia sul computer, {r.Count} elementi");
            RiservaUsata?.Invoke();
            return r;
        }
    }

    /// <summary>Copia sul computer da usare quando il WFS non risponde (null se non copre l'area).</summary>
    public Func<string, BBox, List<CadFeature>?>? Riserva { get; set; }
    /// <summary>Avvisa che è stata usata la copia sul computer.</summary>
    public event Action? RiservaUsata;

    private async Task<List<CadFeature>> GetFeaturesOnlineAsync(string typeName, BBox lonLat, CancellationToken ct,
        Func<CadFeature, bool>? stop, IProgress<string>? progress, bool bypassCache, int maxPages)
    {
        var all = new List<CadFeature>();
        string? url = WfsBboxUrl(typeName, lonLat);
        int pageNo = 0;
        while (url != null && pageNo < maxPages)
        {
            pageNo++;
            FeaturePage? page = null;
            // il WFS dell'Agenzia a volte risponde 200 con un testo di poche centinaia di byte invece della FeatureCollection:
            // non va messo in cache (altrimenti l'area resta vuota per giorni) e la richiesta va ripetuta
            for (int tentativo = 1; ; tentativo++)
            {
                var bytes = await _http.GetCachedAsync(url, ".gml", ct, bypassCache || tentativo > 1, Report);
                string text = Encoding.UTF8.GetString(bytes);
                bool valida = text.Contains("FeatureCollection", StringComparison.Ordinal) && !text.Contains("ExceptionReport", StringComparison.Ordinal);
                if (valida)
                {
                    try { page = GmlParser.Parse(text); }
                    catch { valida = false; }
                }
                if (!valida)
                {
                    _http.Cache.Remove(url, ".gml");
                    string pezzo = new string(text.Take(160).Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
                    HttpFetcher.Log?.Invoke($"WFS anomalo ({bytes.Length} byte, tentativo {tentativo}): {pezzo}");
                    if (tentativo >= 4)
                        throw new IOException($"Il servizio WFS dell'Agenzia delle Entrate ha risposto in modo anomalo ({bytes.Length} byte) per 4 volte: riprova tra qualche minuto.");
                    await Task.Delay(1000 * tentativo, ct);
                    continue;
                }
                if (page!.Features.Count == 0)
                {
                    // una pagina vuota non resta in cache; alla prima pagina si riprova una volta, per sicurezza
                    _http.Cache.Remove(url, ".gml");
                    if (tentativo == 1 && pageNo == 1) { await Task.Delay(800, ct); continue; }
                }
                break;
            }
            all.AddRange(page!.Features);
            progress?.Report($"{all.Count} elementi scaricati (pagina {pageNo})…");
            if (stop != null && page.Features.Any(stop)) break;
            url = page.Features.Count == 0 ? null : page.NextUrl;
        }
        return all;
    }

    /// <summary>Particelle (e foglio) sotto un punto.</summary>
    public async Task<(CadFeature? Particella, CadFeature? Foglio)> IdentifyAsync(double lon, double lat, CancellationToken ct)
    {
        const double h = 0.00012;
        var box = new BBox(lon - h, lat - h, lon + h, lat + h);
        var parcels = await GetFeaturesAsync("CP:CadastralParcel", box, ct);
        var p = parcels.FirstOrDefault(f => f.Contains(lon, lat));
        CadFeature? z = null;
        try
        {
            var zon = await GetFeaturesAsync("CP:CadastralZoning", box, ct);
            z = zon.FirstOrDefault(f => f.Contains(lon, lat));
        }
        catch { /* il foglio è facoltativo */ }
        return (p, z);
    }
}
