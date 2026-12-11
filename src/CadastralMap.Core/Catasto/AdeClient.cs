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

    /// <summary>Richieste in corso: identificativo → (host, inizio). Serve al cronometro dell'attesa nella barra in basso.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (string Host, DateTime Inizio)> _inCorso = new();
    private static long _prossima;

    /// <summary>Quante richieste verso un host (o parte del nome) sono in corso, e da quanto aspetta la più vecchia.</summary>
    public static (int Numero, TimeSpan Attesa) InAttesa(string host)
    {
        var l = _inCorso.Values.Where(v => v.Host.Contains(host, StringComparison.OrdinalIgnoreCase)).ToList();
        return l.Count == 0 ? (0, TimeSpan.Zero) : (l.Count, DateTime.UtcNow - l.Min(v => v.Inizio));
    }

    private static CancellationTokenSource _interruzione = new();

    /// <summary>Interrompe tutte le richieste in corso (pulsante "Interrompi" della barra in basso): chi aspettava riceve un annullamento.</summary>
    public static void InterrompiTutto()
    {
        var vecchia = Interlocked.Exchange(ref _interruzione, new CancellationTokenSource());
        try { vecchia.Cancel(); } catch (AggregateException) { }
        Log?.Invoke("Attese interrotte dall'utente");
    }

    /// <summary>Registro facoltativo delle richieste (url, esito, byte, durata).</summary>
    public static Action<string>? Log { get; set; }

    /// <summary>Tempo massimo per singolo tentativo.</summary>
    public TimeSpan TimeoutTentativo { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Scarica con fino a <paramref name="attempts"/> tentativi (attese 1, 2, 4, 8 s).</summary>
    public async Task<byte[]> GetBytesAsync(string url, CancellationToken ct, int attempts = 4, Action<TimeSpan, bool>? report = null)
    {
        using var conInterruzione = CancellationTokenSource.CreateLinkedTokenSource(ct, _interruzione.Token);
        ct = conInterruzione.Token;
        Exception? last = null;
        for (int i = 0; i < attempts; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (i > 0) await Task.Delay(TimeSpan.FromSeconds(Math.Pow(2, i - 1)), ct);
            long idRichiesta = Interlocked.Increment(ref _prossima);
            _inCorso[idRichiesta] = (Uri.TryCreate(url, UriKind.Absolute, out var uh) ? uh.Host : "", DateTime.UtcNow);
            try { await _gate.WaitAsync(ct); }
            catch { _inCorso.TryRemove(idRichiesta, out _); throw; }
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
            finally { _gate.Release(); _inCorso.TryRemove(idRichiesta, out _); }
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
        // copia del comune sul computer da usare per prima (più veloce dell'Agenzia), se copre l'area
        if (!bypassCache && Preferita != null)
        {
            List<CadFeature>? pr = null;
            try { pr = Preferita(typeName, lonLat); } catch { }
            if (pr is { Count: > 0 })
            {
                PreferitaUsata?.Invoke();
                return pr;
            }
        }
        try { return await GetFeaturesSuddivisoAsync(typeName, lonLat, ct, stop, progress, bypassCache, maxPages, 0); }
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

    /// <summary>
    /// Il WFS dell'Agenzia rifiuta alcune richieste con un errore di servizio (ServiceException "InvalidFormat", per esempio
    /// su aree estese): ripetere la stessa richiesta non serve. In quel caso l'area viene divisa in quattro e i pezzi uniti
    /// (al massimo due livelli), togliendo i doppioni.
    /// </summary>
    private async Task<List<CadFeature>> GetFeaturesSuddivisoAsync(string typeName, BBox b, CancellationToken ct,
        Func<CadFeature, bool>? stop, IProgress<string>? progress, bool bypassCache, int maxPages, int livello)
    {
        try { return await GetFeaturesOnlineAsync(typeName, b, ct, stop, progress, bypassCache, maxPages); }
        catch (RichiestaRifiutataException ex) when (!ct.IsCancellationRequested && (b.MaxX - b.MinX) < 0.002 && (b.MaxY - b.MinY) < 0.002)
        {
            // su un'area piccola (un clic sulla mappa) il servizio risponde così quando lì non c'è niente, per esempio in mare
            HttpFetcher.Log?.Invoke($"WFS: richiesta rifiutata su un'area piccola ({ex.Message}): nessun elemento");
            return new List<CadFeature>();
        }
        catch (RichiestaRifiutataException ex) when (livello < 2 && !ct.IsCancellationRequested)
        {
            HttpFetcher.Log?.Invoke($"WFS: richiesta rifiutata ({ex.Message}), divido l'area in quattro (livello {livello + 1})");
            double mx = (b.MinX + b.MaxX) / 2, my = (b.MinY + b.MaxY) / 2;
            var pezzi = new[] { new BBox(b.MinX, b.MinY, mx, my), new BBox(mx, b.MinY, b.MaxX, my), new BBox(b.MinX, my, mx, b.MaxY), new BBox(mx, my, b.MaxX, b.MaxY) };
            var tutti = new List<CadFeature>();
            var visti = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pz in pezzi)
            {
                foreach (var f in await GetFeaturesSuddivisoAsync(typeName, pz, ct, stop, progress, bypassCache, maxPages, livello + 1))
                    if (visti.Add(f.Id.Length > 0 ? f.Id : f.RefText)) tutti.Add(f);
                if (stop != null && tutti.Any(stop)) break;
            }
            return tutti;
        }
    }

    /// <summary>Il WFS ha rifiutato la richiesta con un errore di servizio: ripeterla uguale non serve.</summary>
    public sealed class RichiestaRifiutataException(string message) : IOException(message);

    /// <summary>Copia sul computer da usare quando il WFS non risponde (null se non copre l'area).</summary>
    public Func<string, BBox, List<CadFeature>?>? Riserva { get; set; }
    /// <summary>Copia sul computer da usare prima del servizio online (null se non copre l'area o se non va usata).</summary>
    public Func<string, BBox, List<CadFeature>?>? Preferita { get; set; }
    /// <summary>Avvisa che i dati vengono dalla copia sul computer usata per prima.</summary>
    public event Action? PreferitaUsata;
    /// <summary>Avvisa che è stata usata la copia sul computer.</summary>
    public event Action? RiservaUsata;

    private async Task<List<CadFeature>> GetFeaturesOnlineAsync(string typeName, BBox lonLat, CancellationToken ct,
        Func<CadFeature, bool>? stop, IProgress<string>? progress, bool bypassCache, int maxPages)
    {
        var all = new List<CadFeature>();
        string? url = WfsBboxUrl(typeName, lonLat);
        int pageNo = 0;
        int? totale = null;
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
                    bool rifiutata = text.Contains("ServiceException", StringComparison.Ordinal);
                    // pagina successiva rifiutata: se il servizio aveva detto quanti sono e li abbiamo tutti, è finita
                    if (rifiutata && pageNo > 1 && totale is int tot && all.Count >= tot)
                    {
                        HttpFetcher.Log?.Invoke($"WFS: pagina {pageNo} rifiutata ma i {tot} elementi sono già tutti scaricati");
                        page = null;
                        break;
                    }
                    // le pagine successive alla prima a volte vengono rifiutate e poco dopo accettate: si aspetta e si riprova
                    // (non si ricomincia tutto da capo); per la prima pagina, al secondo errore uguale non si insiste
                    if (rifiutata && (pageNo == 1 ? tentativo >= 2 : tentativo >= 4))
                    {
                        var m = System.Text.RegularExpressions.Regex.Match(text, @"CDATA\[(.*?)\]\]", System.Text.RegularExpressions.RegexOptions.Singleline);
                        throw new RichiestaRifiutataException(m.Success ? m.Groups[1].Value.Trim() : "richiesta rifiutata dal servizio");
                    }
                    if (tentativo >= 4)
                        throw new IOException($"Il servizio WFS dell'Agenzia delle Entrate ha risposto in modo anomalo ({bytes.Length} byte) per 4 volte: riprova tra qualche minuto.");
                    await Task.Delay(rifiutata && pageNo > 1 ? 3000 * tentativo : 1000 * tentativo, ct);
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
            if (page == null) break;
            totale ??= page.NumberMatched;
            all.AddRange(page.Features);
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
