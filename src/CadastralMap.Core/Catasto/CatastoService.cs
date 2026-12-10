using System.Globalization;
using System.Text.Json;
using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Ricerca comune → foglio → particella. Il WFS dell'Agenzia accetta solo richieste per BBOX:
/// 1) ingombro del comune → fogli (CadastralZoning) → foglio richiesto;
/// 2) ingombro del foglio → particelle (CadastralParcel) → particella richiesta.
/// </summary>
public sealed class CatastoService
{
    private readonly AdeClient _ade;
    private readonly HttpFetcher _http;
    private readonly Dictionary<string, List<CadFeature>> _fogliCache = new();

    public CatastoService(AdeClient ade, HttpFetcher http) { _ade = ade; _http = http; }

    public AdeClient Ade => _ade;

    /// <summary>Ingombro del comune (dai dati interni o, in mancanza, da OpenStreetMap Nominatim).</summary>
    public async Task<BBox> IngombroComuneAsync(Comune c, CancellationToken ct)
    {
        if (c.Ingombro is { } b) return b.ExpandRel(0.03);
        string url = "https://nominatim.openstreetmap.org/search?format=jsonv2&limit=1&countrycodes=it&q=" +
                     Uri.EscapeDataString($"{c.Nome}, {c.Sigla}, Italia");
        var bytes = await _http.GetCachedAsync(url, ".json", ct, cacheDays: 3650);
        using var doc = JsonDocument.Parse(bytes);
        var first = doc.RootElement.EnumerateArray().FirstOrDefault();
        if (first.ValueKind != JsonValueKind.Object) throw new InvalidOperationException($"Ingombro del comune {c.Nome} non trovato.");
        var bb = first.GetProperty("boundingbox");
        double p(int i) => double.Parse(bb[i].GetString()!, CultureInfo.InvariantCulture);
        return new BBox(p(2), p(0), p(3), p(1)).ExpandRel(0.03);
    }

    /// <summary>Tutti i fogli del comune (filtrati per codice catastale).</summary>
    /// <summary>Errori recenti per comune: per qualche minuto non si richiede di nuovo, così il servizio non viene tempestato.</summary>
    private readonly Dictionary<string, (DateTime Quando, Exception Errore)> _fogliErrori = new();
    private static readonly TimeSpan PausaDopoErrore = TimeSpan.FromMinutes(3);

    public async Task<List<CadFeature>> FogliAsync(Comune c, CancellationToken ct, IProgress<string>? progress = null, bool bypassCache = false)
    {
        lock (_fogliCache)
        {
            if (!bypassCache && _fogliCache.TryGetValue(c.Codice, out var cached)) return cached;
            if (!bypassCache && _fogliErrori.TryGetValue(c.Codice, out var err) && DateTime.UtcNow - err.Quando < PausaDopoErrore)
                throw new IOException($"Elenco dei fogli di {c.Nome} non disponibile: il servizio dell'Agenzia ha appena dato errore ({err.Errore.Message}). Riprovo tra qualche minuto.", err.Errore);
        }
        progress?.Report($"Cerco i fogli di {c.Nome}…");
        var box = await IngombroComuneAsync(c, ct);
        List<CadFeature> feats;
        try { feats = await _ade.GetFeaturesAsync("CP:CadastralZoning", box, ct, progress: progress, bypassCache: bypassCache); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is IOException or HttpRequestException or GmlParser.WfsException or TaskCanceledException)
        {
            lock (_fogliCache) _fogliErrori[c.Codice] = (DateTime.UtcNow, ex);
            throw;
        }
        lock (_fogliCache) _fogliErrori.Remove(c.Codice);
        var list = feats.Where(f => f.Ref != null && f.Ref.CodiceComune == c.Codice)
                        .GroupBy(f => f.RefText).Select(g => g.First())
                        .OrderBy(f => f.Ref!.Sezione).ThenBy(f => f.Ref!.Foglio).ThenBy(f => f.Ref!.Allegato).ThenBy(f => f.Ref!.Sviluppo)
                        .ToList();
        lock (_fogliCache) _fogliCache[c.Codice] = list;
        return list;
    }

    public static IReadOnlyList<string> Sezioni(IEnumerable<CadFeature> fogli) =>
        fogli.Select(f => f.Ref!.Sezione).Where(s => s != "").Distinct().OrderBy(s => s).ToList();

    /// <summary>Cerca la particella. Restituisce la particella e il foglio che la contiene.</summary>
    public async Task<(CadFeature Particella, CadFeature Foglio)> TrovaParticellaAsync(Comune c, string sezione, string foglioText, string particella,
        CancellationToken ct, IProgress<string>? progress = null, bool bypassCache = false)
    {
        var pf = CadastralRef.ParseFoglio(foglioText) ?? throw new ArgumentException("Numero di foglio non valido.");
        string part = CadastralRef.NormalizeParticella(particella);
        if (part.Length == 0) throw new ArgumentException("Inserisci il numero di particella.");
        sezione = (sezione ?? "").Trim().ToUpperInvariant();

        var fogli = await FogliAsync(c, ct, progress, bypassCache);
        if (fogli.Count == 0) throw new InvalidOperationException($"Nessun foglio trovato per {c.Display}: il servizio potrebbe essere momentaneamente non disponibile, riprova tra poco.");
        var candidati = fogli.Where(f => f.Ref!.Foglio == pf.Foglio && f.Ref!.Sezione == sezione
                                          && (pf.Allegato == "" || f.Ref!.Allegato == pf.Allegato)
                                          && (pf.Sviluppo == "" || f.Ref!.Sviluppo == pf.Sviluppo)).ToList();
        if (candidati.Count == 0)
        {
            var sez = Sezioni(fogli);
            string extra = sez.Count > 0 && sezione == "" ? $" Il comune ha le sezioni {string.Join(", ", sez)}: indicane una." : "";
            throw new InvalidOperationException($"Foglio {foglioText}{(sezione != "" ? " sezione " + sezione : "")} non trovato a {c.Nome}.{extra}");
        }
        // prima il foglio "base" (senza allegato/sviluppo), poi gli altri
        candidati = candidati.OrderBy(f => f.Ref!.Allegato.Length + f.Ref.Sviluppo.Length).ToList();

        foreach (var foglio in candidati)
        {
            progress?.Report($"Scarico le particelle del foglio {foglio.Ref!.FoglioLabel}…");
            string target = $"{foglio.Ref!.FoglioRef}.{part}";
            bool Match(CadFeature f) => string.Equals(f.RefText, target, StringComparison.OrdinalIgnoreCase);
            var parcels = await _ade.GetFeaturesAsync("CP:CadastralParcel", foglio.Bounds, ct, Match, progress, bypassCache);
            var hit = parcels.FirstOrDefault(Match);
            if (hit != null) return (hit, foglio);
        }
        throw new InvalidOperationException($"Particella {part} non trovata nel foglio {foglioText} di {c.Nome}.");
    }

    /// <summary>Particelle e fogli che ricadono nell'area (per l'esportazione).</summary>
    public async Task<(List<CadFeature> Particelle, List<CadFeature> Fogli)> ContenutoAreaAsync(BBox lonLat, CancellationToken ct, IProgress<string>? progress = null)
    {
        progress?.Report("Scarico le particelle dell'area…");
        var parcels = await _ade.GetFeaturesAsync("CP:CadastralParcel", lonLat, ct, progress: progress);
        progress?.Report("Scarico i fogli dell'area…");
        var fogli = await _ade.GetFeaturesAsync("CP:CadastralZoning", lonLat, ct, progress: progress);
        return (parcels.GroupBy(p => p.RefText).Select(g => g.First()).ToList(),
                fogli.GroupBy(p => p.RefText).Select(g => g.First()).ToList());
    }
}
