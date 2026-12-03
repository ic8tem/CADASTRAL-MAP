using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Dati arricchiti di una particella dalle API v2 di Zornade (https://api.zornade.com/api/v2): rischi, subsidenza, terreno,
/// uso del suolo, quotazioni OMI, vincoli culturali, erosione costiera, potenziale fotovoltaico.
/// Serve un token personale gratuito (app.zornade.com/api, scope parcels:read), mai scritto nei log.
/// I dati non vanno ridistribuiti; vanno mostrate le attribuzioni delle fonti e, sul piano gratuito, "Dati elaborati da Zornade".
/// </summary>
public sealed class ZornadeClient
{
    public const string UrlBase = "https://api.zornade.com/api/v2";
    public const string PaginaToken = "https://app.zornade.com/api";
    public const string Sezioni = "cadastral,address,risk,subsidence,terrain,land_cover,land_use,valuation,coastal_erosion,cultural_heritage,solar,buildings";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(40) };
    private readonly string _token;

    public ZornadeClient(string token) => _token = token.Trim();

    public static bool TokenValido(string? t) => t != null && System.Text.RegularExpressions.Regex.IsMatch(t.Trim(), "^zrn_[0-9a-fA-F]{64}$");

    public sealed class ZornadeException : Exception
    {
        public ZornadeException(string m) : base(m) { }
    }

    private async Task<JsonDocument> GetAsync(string percorso, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, UrlBase + percorso);
        req.Headers.Add("x-api-key", _token);
        using var r = await Http.SendAsync(req, ct).ConfigureAwait(false);
        string testo = await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!r.IsSuccessStatusCode)
        {
            string codice = "", msg = "";
            try { using var e = JsonDocument.Parse(testo); codice = e.RootElement.GetProperty("error").GetString() ?? ""; msg = e.RootElement.TryGetProperty("message", out var m) ? m.GetString() ?? "" : ""; } catch { }
            throw new ZornadeException(codice switch
            {
                "API_KEY_REQUIRED" or "INVALID_API_KEY" => "Token Zornade non valido o scaduto: generane uno nuovo su app.zornade.com/api.",
                "INSUFFICIENT_SCOPE" => "Il token Zornade non ha lo scope \"parcels:read\".",
                "RATE_LIMITED" => "Limite di richieste Zornade raggiunto (10.000 all'ora): riprova più tardi.",
                "TOO_MANY_ATTEMPTS" => "Troppi tentativi con token errato: Zornade blocca per 15 minuti.",
                "NOT_FOUND" => "Particella non trovata nei dati Zornade.",
                _ => $"Errore Zornade ({(int)r.StatusCode} {codice}) {msg}".Trim(),
            });
        }
        return JsonDocument.Parse(testo);
    }

    /// <summary>
    /// Dettaglio della particella. Si prova con l'identificativo INSPIRE (CadastralParcel.IT.AGE.PLA. + riferimento, es. B696_000400.123),
    /// poi con le coordinate di un punto interno scegliendo la particella con la stessa etichetta.
    /// </summary>
    public async Task<JsonDocument> DettaglioAsync(string riferimento, string etichetta, double lat, double lon, CancellationToken ct = default)
    {
        if (riferimento.Length > 0)
        {
            try { return await GetAsync($"/parcels/{Uri.EscapeDataString("CadastralParcel.IT.AGE.PLA." + riferimento)}?include={Sezioni}", ct).ConfigureAwait(false); }
            catch (ZornadeException ex) when (ex.Message.StartsWith("Particella non trovata", StringComparison.Ordinal)) { }
        }
        using var loc = await GetAsync(string.Format(CultureInfo.InvariantCulture, "/parcels/locate?lat={0:0.0000000}&lng={1:0.0000000}&limit=10", lat, lon), ct).ConfigureAwait(false);
        long? fid = null;
        foreach (var p in loc.RootElement.GetProperty("data").EnumerateArray())
        {
            string lab = p.TryGetProperty("label", out var l) ? l.ToString() : "";
            fid ??= p.GetProperty("fid").GetInt64();
            if (string.Equals(lab, etichetta, StringComparison.OrdinalIgnoreCase)) { fid = p.GetProperty("fid").GetInt64(); break; }
        }
        if (fid == null) throw new ZornadeException("Nessuna particella Zornade in questo punto.");
        return await GetAsync($"/parcels/{fid}?include={Sezioni}", ct).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- testo in italiano

    private static string? S(JsonElement o, string k) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(k, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            ? (v.ValueKind == JsonValueKind.Number ? v.GetDouble().ToString("0.##", CultureInfo.GetCultureInfo("it-IT")) : v.ToString())
            : null;

    private static JsonElement O(JsonElement o, string k) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(k, out var v) ? v : default;

    private static void Riga(StringBuilder sb, string nome, string? valore, string unita = "")
    {
        if (!string.IsNullOrWhiteSpace(valore)) sb.AppendLine($"  {nome}: {valore}{unita}");
    }

    /// <summary>Riepilogo leggibile del dettaglio, con le attribuzioni richieste in fondo.</summary>
    public static string Testo(JsonDocument doc)
    {
        var d = doc.RootElement.GetProperty("data");
        var meta = O(doc.RootElement, "meta");
        var sb = new StringBuilder();
        var mun = O(d, "municipality");
        sb.AppendLine($"{S(mun, "name")} – foglio {S(O(d, "cadastral"), "foglio") ?? "?"} particella {S(d, "label")}  (superficie {S(d, "area_m2")} m²)");
        var ind = O(d, "address");
        if (S(ind, "street") is string via) sb.AppendLine($"Indirizzo: {via} {S(ind, "number")}".TrimEnd());

        var r = O(d, "risk");
        if (r.ValueKind == JsonValueKind.Object)
        {
            sb.AppendLine("\nRischi");
            Riga(sb, "Zona sismica", S(r, "seismic_zone"));
            Riga(sb, "Accelerazione massima al suolo (PGA)", S(r, "pga"), " g");
            Riga(sb, "Pericolosità idraulica ISPRA", S(r, "flood_level") switch { "HPH" => "elevata (HPH)", "MPH" => "media (MPH)", "LPH" => "bassa (LPH)", var x => x });
            Riga(sb, "Pericolosità da frana ISPRA", S(r, "landslide_level") switch { "P4" => "molto elevata (P4)", "P3" => "elevata (P3)", "P2" => "media (P2)", "P1" => "moderata (P1)", "AA" => "area di attenzione (AA)", var x => x });
        }
        var sub = O(d, "subsidence");
        if (sub.ValueKind == JsonValueKind.Object && S(sub, "velocity_mm_year") != null)
        {
            sb.AppendLine("\nMovimenti del suolo (EGMS)");
            Riga(sb, "Velocità media", S(sub, "velocity_mm_year"), " mm/anno (negativo = abbassamento)");
            Riga(sb, "Classe", S(sub, "risk_label"));
            Riga(sb, "Tendenza", S(sub, "trend"));
        }
        var t = O(d, "terrain");
        if (t.ValueKind == JsonValueKind.Object)
        {
            sb.AppendLine("\nTerreno (DEM TINITALY)");
            Riga(sb, "Quota min / media / max", S(t, "elevation_min") is string a ? $"{a} / {S(t, "elevation_mean")} / {S(t, "elevation_max")}" : null, " m s.l.m.");
            Riga(sb, "Pendenza media / massima", S(t, "slope_mean") is string b ? $"{b} / {S(t, "slope_max")}" : null, "°");
            Riga(sb, "Esposizione prevalente", S(t, "aspect_predominant"));
        }
        var lc = O(d, "land_cover");
        if (S(lc, "description") is string clc) { sb.AppendLine("\nUso del suolo"); Riga(sb, "CORINE 2018", $"{clc} ({S(lc, "code")})"); }
        var lu = O(d, "land_use");
        if (S(lu, "class") is string ua) { if (S(lc, "description") == null) sb.AppendLine("\nUso del suolo"); Riga(sb, "Urban Atlas 2018", ua); }

        var v = O(d, "valuation");
        if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0)
        {
            var z = v[0];
            sb.AppendLine($"\nQuotazioni OMI – zona {S(z, "zone")} {S(z, "zone_description")} (fascia {S(z, "fascia")})");
            foreach (var q in v.EnumerateArray().Take(12))
            {
                var c = O(q, "purchase"); var l = O(q, "rental");
                sb.AppendLine($"  {S(q, "property_type")} ({S(q, "condition")?.ToLowerInvariant()}): vendita {S(c, "min_eur_m2")}–{S(c, "max_eur_m2")} €/m²" +
                              (S(l, "min_eur_m2") is string lm ? $", affitto {lm}–{S(l, "max_eur_m2")} €/m² al mese" : ""));
            }
        }
        var ch = O(d, "cultural_heritage");
        if (ch.ValueKind == JsonValueKind.Array && ch.GetArrayLength() > 0)
        {
            sb.AppendLine("\nBeni culturali tutelati sulla particella");
            foreach (var b in ch.EnumerateArray()) sb.AppendLine($"  {S(b, "name") ?? "bene"} – {S(b, "type")} {S(b, "class")}".TrimEnd());
        }
        var ce = O(d, "coastal_erosion");
        if (ce.ValueKind == JsonValueKind.Array && ce.GetArrayLength() > 0)
        {
            var e = ce[0];
            sb.AppendLine("\nErosione costiera (ISPRA, tratto più vicino)");
            Riga(sb, "Dinamica 2006-2020", S(e, "dynamic"));
            Riga(sb, "Variazione media", S(e, "avg_change_m_year"), " m/anno");
            Riga(sb, "Distanza", S(e, "distance_m"), " m");
        }
        var bu = O(d, "buildings");
        if (S(bu, "count") is string nb && nb != "0") { sb.AppendLine("\nEdifici (OpenStreetMap)"); Riga(sb, "Numero", nb); Riga(sb, "Superficie coperta", S(bu, "footprint_m2"), " m²"); }
        var so = O(d, "solar");
        if (so.ValueKind == JsonValueKind.Object && so.TryGetProperty("available", out var av) && av.ValueKind == JsonValueKind.True)
        {
            sb.AppendLine("\nPotenziale fotovoltaico (stima)");
            Riga(sb, "Potenza installabile", S(so, "kwp_max_total"), " kWp");
            Riga(sb, "Produzione annua", S(so, "pvout_modern_kwh_year_total"), " kWh");
            Riga(sb, "Tempo di ritorno", S(so, "payback_years_simple_avg"), " anni");
        }

        // attribuzioni obbligatorie
        var fonti = new List<string>();
        var lic = O(meta, "licenses");
        if (lic.ValueKind == JsonValueKind.Object)
            foreach (var p in lic.EnumerateObject())
                if (S(p.Value, "attribution") is string at) fonti.Add($"{at} ({S(p.Value, "name")})");
        sb.AppendLine("\nFonti: " + (fonti.Count > 0 ? string.Join("; ", fonti.Distinct()) : "vedi app.zornade.com"));
        bool zornade = !(meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("zornade_attribution_required", out var za) && za.ValueKind == JsonValueKind.False);
        if (zornade) sb.AppendLine("Dati elaborati da Zornade – https://zornade.com");
        return sb.ToString();
    }
}
