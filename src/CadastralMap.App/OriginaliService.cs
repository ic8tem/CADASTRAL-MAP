using CadastralMap.Core.Catasto;

namespace CadastralMap.App;

/// <summary>
/// Originali d'impianto: quelli incorporati nel programma (cartella "oi" accanto all'eseguibile, oggi Capri)
/// e quelli caricati dall'utente (copiati in LocalAppData/CADASTRAL-MAP/oi). A parità di nome vince la copia dell'utente.
/// </summary>
internal static class OriginaliService
{
    private static List<OriginaleImpianto>? _tutti;

    public static string CartellaUtente => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CADASTRAL-MAP", "oi");
    public static string CartellaIncorporati => Path.Combine(AppContext.BaseDirectory, "oi");

    public static IReadOnlyList<OriginaleImpianto> Tutti
    {
        get
        {
            if (_tutti != null) return _tutti;
            var d = new Dictionary<string, OriginaleImpianto>(StringComparer.OrdinalIgnoreCase);
            foreach (var cartella in new[] { CartellaIncorporati, CartellaUtente })
            {
                if (!Directory.Exists(cartella)) continue;
                foreach (var jpg in Directory.GetFiles(cartella, "*.jpg"))
                {
                    try { var o = OriginaleImpianto.Leggi(jpg); Completa(o); d[o.NomeMappa.Length > 0 ? o.NomeMappa : Path.GetFileNameWithoutExtension(jpg)] = o; }
                    catch (Exception ex) { CrashLog.Write(ex); }
                }
            }
            _tutti = d.Values.OrderBy(o => o.Comune).ThenBy(o => o.Foglio).ThenBy(o => o.Allegato).ToList();
            return _tutti;
        }
    }

    /// <summary>Se il nome del file non ha il codice del comune, lo ricava dal nome nei metadati (e dalla provincia dell'ufficio, per gli omonimi).</summary>
    private static void Completa(OriginaleImpianto o)
    {
        if (o.Comune.Length > 0 || o.NomeComune.Length == 0) return;
        var key = Comuni.Normalize(o.NomeComune);
        var cand = AppServices.Comuni.All.Where(c => Comuni.Normalize(c.Nome) == key).ToList();
        if (cand.Count > 1 && o.Ufficio.Length > 0) cand = cand.Where(c => string.Equals(c.Sigla, o.Ufficio, StringComparison.OrdinalIgnoreCase)).ToList();
        if (cand.Count == 1) o.Comune = cand[0].Codice;
    }

    public static bool Incorporato(OriginaleImpianto o) =>
        o.FileImmagine.StartsWith(CartellaIncorporati, StringComparison.OrdinalIgnoreCase);

    public static void Invalida() => _tutti = null;

    /// <summary>Importa zip o JPG con JGW; restituisce gli originali letti e gli avvisi (file non letti, estratti PDF, TIFF…).</summary>
    public static (List<OriginaleImpianto> Letti, List<string> Errori) Importa(IEnumerable<string> percorsi)
    {
        var letti = new List<OriginaleImpianto>(); var err = new List<string>();
        foreach (var p in percorsi)
        {
            try
            {
                var es = OriginaleImpianto.ImportaConAvvisi(p, CartellaUtente);
                foreach (var o in es.Letti) Completa(o);
                letti.AddRange(es.Letti); err.AddRange(es.Avvisi);
            }
            catch (Exception ex) { err.Add(Path.GetFileName(p) + ": " + ex.Message); }
        }
        Invalida();
        return (letti, err);
    }

    public static void Elimina(OriginaleImpianto o)
    {
        if (Incorporato(o)) return;
        foreach (var ext in new[] { ".jpg", ".jgw", ".txt" })
        {
            var f = Path.ChangeExtension(o.FileImmagine, ext);
            try { if (File.Exists(f)) File.Delete(f); } catch { }
        }
        Invalida();
    }
}
