using System.Net.Http;
using System.Text;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Config;

namespace CadastralMap.App;

/// <summary>
/// Tabella Attuale dei punti Fiduciali (TAF): scarico gratuito dal sito dell'Agenzia, una provincia per file,
/// aggiornamento mensile e lettura dei punti di un comune.
/// </summary>
internal static class TafService
{
    private static AppSettings S => AppServices.Settings;
    private static readonly Dictionary<string, (DateTime Data, List<PuntoTaf> Punti)> _cache = new();

    public static string Cartella => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CADASTRAL-MAP", "taf");

    /// <summary>TAF salvata che contiene il comune, se c'è.</summary>
    public static TafProvinciale? Per(string comune) =>
        S.Taf.Where(t => t.Comuni.Contains(comune, StringComparer.OrdinalIgnoreCase) && File.Exists(t.File))
             .OrderByDescending(t => t.Aggiornata).FirstOrDefault();

    /// <summary>Punti della TAF di un comune (vuoto se la TAF della sua provincia non è stata scaricata).</summary>
    public static List<PuntoTaf> Punti(string comune)
    {
        var t = Per(comune);
        if (t == null) return new();
        lock (_cache)
        {
            string k = comune.ToUpperInvariant() + "|" + t.File;
            if (_cache.TryGetValue(k, out var c) && c.Data == t.Aggiornata) return c.Punti;
            List<PuntoTaf> l;
            try { l = Taf.LeggiFile(t.File, comune.ToUpperInvariant()); }
            catch (Exception ex) { CrashLog.Write(ex); l = new(); }
            _cache[k] = (t.Aggiornata, l);
            return l;
        }
    }

    private static List<string> ComuniDi(string testo) =>
        testo.Split('\n').Where(r => r.Length > 4).Select(r => r[..4].ToUpperInvariant()).Distinct().ToList();

    /// <summary>
    /// Scarica la TAF della provincia del comune dal sito dell'Agenzia (gratuito, senza registrazione).
    /// Restituisce la TAF salvata o un messaggio d'errore.
    /// </summary>
    public static async Task<(TafProvinciale? Taf, string? Errore)> ScaricaAsync(string comune, CancellationToken ct = default)
    {
        var c = AppServices.Comuni.ByCode(comune);
        if (c == null || string.IsNullOrEmpty(c.Sigla)) return (null, "Comune non riconosciuto.");
        string? ultimoErrore = null;
        foreach (var uff in Taf.UfficiPer(c.Sigla))
        {
            try
            {
                string url = Taf.UrlScarico(uff);
                HttpFetcher.Log?.Invoke($"TAF: scarico {url}");
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromMinutes(3));
                using var resp = await AppServices.Http.Raw.SendAsync(req, cts.Token);
                resp.EnsureSuccessStatusCode();
                var dati = await resp.Content.ReadAsByteArrayAsync(cts.Token);
                string testo = Taf.TestoDaScarico(dati);
                var comuni = ComuniDi(testo);
                HttpFetcher.Log?.Invoke($"TAF {uff}: {dati.Length} byte, {comuni.Count} comuni");
                if (comuni.Count == 0) { ultimoErrore = $"L'ufficio {uff} ha restituito una TAF vuota."; continue; }
                if (!comuni.Contains(comune.ToUpperInvariant())) { ultimoErrore = $"La TAF dell'ufficio {uff} non contiene {c.Nome}."; continue; }
                Directory.CreateDirectory(Cartella);
                string file = Path.Combine(Cartella, uff + ".taf");
                await File.WriteAllTextAsync(file, testo, Encoding.Latin1, ct);
                return (Registra(c.Sigla, uff, file, comuni), null);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                HttpFetcher.Log?.Invoke($"TAF {uff}: errore {ex.Message}");
                ultimoErrore = ex.Message;
            }
        }
        return (null, "Non sono riuscito a scaricare la TAF di " + c.Nome + ": " + (ultimoErrore ?? "errore sconosciuto") +
                      "\nPuoi scaricarla a mano dalla pagina dell'ufficio provinciale - Territorio dell'Agenzia e caricarla con \"Carica file TAF…\".");
    }

    /// <summary>Carica una TAF scaricata a mano (.taf o .zip).</summary>
    public static (TafProvinciale? Taf, string? Errore) CaricaFile(string path)
    {
        try
        {
            string testo = Taf.TestoDaScarico(File.ReadAllBytes(path));
            var comuni = ComuniDi(testo);
            var punti = Taf.Leggi(new StringReader(testo));
            if (punti.Count == 0) return (null, "Il file non sembra una TAF: nessun punto fiduciale letto.");
            Directory.CreateDirectory(Cartella);
            string nome = Path.GetFileNameWithoutExtension(path);
            string file = Path.Combine(Cartella, "file_" + new string(nome.Where(char.IsLetterOrDigit).ToArray()) + ".taf");
            File.WriteAllText(file, testo, Encoding.Latin1);
            string sigla = AppServices.Comuni.ByCode(comuni[0])?.Sigla ?? "";
            return (Registra(sigla, "", file, comuni), null);
        }
        catch (Exception ex) { return (null, ex.Message); }
    }

    private static TafProvinciale Registra(string sigla, string ufficio, string file, List<string> comuni)
    {
        S.Taf.RemoveAll(t => string.Equals(t.File, file, StringComparison.OrdinalIgnoreCase));
        var t = new TafProvinciale { Sigla = sigla, Ufficio = ufficio, File = file, Aggiornata = DateTime.Now, Comuni = comuni };
        S.Taf.Add(t);
        S.Save();
        lock (_cache) _cache.Clear();
        return t;
    }

    /// <summary>Riscarica le TAF scaricate dal sito che hanno più di 30 giorni. Vero se almeno una è cambiata.</summary>
    public static async Task<bool> AggiornaVecchieAsync(CancellationToken ct = default)
    {
        if (!S.AggiornaTaf) return false;
        bool cambiata = false;
        foreach (var t in S.Taf.Where(t => t.Ufficio.Length > 0 && DateTime.Now - t.Aggiornata > TimeSpan.FromDays(30)).ToList())
        {
            var comune = t.Comuni.FirstOrDefault();
            if (comune == null) continue;
            var (n, _) = await ScaricaAsync(comune, ct);
            cambiata |= n != null;
        }
        return cambiata;
    }
}
