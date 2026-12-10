using System.Text.Json;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Geo;

namespace CadastralMap.App;

/// <summary>
/// Archivio degli originali d'impianto, una cartella per comune: LocalAppData/CADASTRAL-MAP/oi/&lt;codice catastale&gt;/.
/// Gli originali si caricano dagli zip dell'Agenzia oppure si scaricano dal repository del programma (dati/originali),
/// che oggi contiene Capri. Dalla 1.4.0 nessun originale è più incluso nel programma: i file rimasti nella vecchia
/// cartella "oi" accanto all'eseguibile, o nella radice dell'archivio, vengono spostati nella cartella del loro comune.
/// </summary>
internal static class OriginaliService
{
    private static List<OriginaleImpianto>? _tutti;
    private static bool _migrato;

    /// <summary>Indirizzo della cartella dati/originali del repository (indice.json e una cartella per comune).</summary>
    public const string UrlRepository = "https://raw.githubusercontent.com/ic8tem/CADASTRAL-MAP/main/dati/originali/";

    public static string CartellaUtente => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CADASTRAL-MAP", "oi");
    /// <summary>Vecchia cartella degli originali inclusi nel programma (fino alla 1.3.0).</summary>
    private static string CartellaVecchia => Path.Combine(AppContext.BaseDirectory, "oi");
    /// <summary>Cartella degli originali senza comune riconosciuto.</summary>
    public const string SenzaComune = "_senza_comune";

    public static string CartellaComune(string codice) => Path.Combine(CartellaUtente, codice.Length > 0 ? codice.ToUpperInvariant() : SenzaComune);

    public static IReadOnlyList<OriginaleImpianto> Tutti
    {
        get
        {
            if (_tutti != null) return _tutti;
            if (!_migrato) { _migrato = true; try { Migra(); } catch (Exception ex) { CrashLog.Write(ex); } }
            var d = new Dictionary<string, OriginaleImpianto>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(CartellaUtente))
                foreach (var jpg in Directory.GetFiles(CartellaUtente, "*.jpg", SearchOption.AllDirectories))
                {
                    try { var o = OriginaleImpianto.Leggi(jpg); Completa(o); d[o.NomeMappa.Length > 0 ? o.NomeMappa : Path.GetFileNameWithoutExtension(jpg)] = o; }
                    catch (Exception ex) { CrashLog.Write(ex); }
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

    /// <summary>Percorso dell'originale relativo all'archivio, per le schede (es. "B696\B696_000400.jpg").</summary>
    public static string PosizioneInArchivio(OriginaleImpianto o) =>
        o.FileImmagine.StartsWith(CartellaUtente, StringComparison.OrdinalIgnoreCase)
            ? Path.GetRelativePath(CartellaUtente, o.FileImmagine) : o.FileImmagine;

    public static void Invalida() => _tutti = null;

    /// <summary>
    /// Mette ogni originale nella cartella del suo comune: i file nella radice dell'archivio (importati prima della 1.4.0)
    /// e quelli della vecchia cartella accanto al programma (copiati, perché lì di solito non si può scrivere).
    /// </summary>
    public static void Migra()
    {
        Directory.CreateDirectory(CartellaUtente);
        foreach (var (cartella, sposta) in new[] { (CartellaUtente, true), (CartellaVecchia, false) })
        {
            if (!Directory.Exists(cartella)) continue;
            foreach (var jpg in Directory.GetFiles(cartella, "*.jpg", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var o = OriginaleImpianto.Leggi(jpg); Completa(o);
                    string dest = CartellaComune(o.Comune);
                    Directory.CreateDirectory(dest);
                    foreach (var ext in new[] { ".jpg", ".jgw", ".txt" })
                    {
                        string src = Path.ChangeExtension(jpg, ext);
                        if (!File.Exists(src)) continue;
                        string dst = Path.Combine(dest, Path.GetFileName(src));
                        if (File.Exists(dst)) { if (sposta) File.Delete(src); continue; } // l'archivio vince sulla copia vecchia
                        if (sposta) File.Move(src, dst); else File.Copy(src, dst);
                    }
                }
                catch (Exception ex) { CrashLog.Write(ex); }
            }
        }
    }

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
        // l'importazione scrive nella radice dell'archivio: ogni foglio va nella cartella del suo comune
        try { Migra(); } catch (Exception ex) { CrashLog.Write(ex); }
        Invalida();
        var nomi = new HashSet<string>(letti.Select(o => o.NomeMappa), StringComparer.OrdinalIgnoreCase);
        return (Tutti.Where(o => nomi.Contains(o.NomeMappa)).ToList(), err);
    }

    public static void Elimina(OriginaleImpianto o)
    {
        foreach (var ext in new[] { ".jpg", ".jgw", ".txt" })
        {
            var f = Path.ChangeExtension(o.FileImmagine, ext);
            try { if (File.Exists(f)) File.Delete(f); } catch { }
        }
        Invalida();
    }

    // ------------------------------------------------------------------ archivio per comune

    /// <summary>Un comune nell'archivio: codice, nome, fogli e spazio occupato.</summary>
    public sealed record ComuneInArchivio(string Codice, string Nome, int Fogli, long Byte);

    public static List<ComuneInArchivio> ComuniInArchivio() =>
        Tutti.GroupBy(o => o.Comune.Length > 0 ? o.Comune : SenzaComune).Select(g =>
        {
            string nome = g.Key == SenzaComune ? "(comune non riconosciuto)" : AppServices.Comuni.ByCode(g.Key)?.Nome ?? g.First().NomeComune;
            long byteTot = g.Sum(o => new[] { ".jpg", ".jgw", ".txt" }.Select(e => Path.ChangeExtension(o.FileImmagine, e))
                                                                        .Where(File.Exists).Sum(f => new FileInfo(f).Length));
            return new ComuneInArchivio(g.Key, nome, g.Count(), byteTot);
        }).OrderBy(c => c.Nome).ToList();

    /// <summary>Toglie dall'archivio tutti gli originali di un comune.</summary>
    public static int EliminaComune(string codice)
    {
        var lista = Tutti.Where(o => string.Equals(o.Comune.Length > 0 ? o.Comune : SenzaComune, codice, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var o in lista) Elimina(o);
        try { var dir = CartellaComune(codice); if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
        Invalida();
        return lista.Count;
    }

    /// <summary>Comune scaricabile dal repository: codice, nome, provincia, fogli e file con la dimensione.</summary>
    public sealed record ComuneScaricabile(string Codice, string Nome, string Provincia, IReadOnlyList<string> Fogli, IReadOnlyList<(string Nome, long Byte)> File,
                                           AggancioCassini? Aggancio = null)
    {
        public long Byte => File.Sum(f => f.Byte);
    }

    /// <summary>Legge l'indice dei comuni scaricabili (dati/originali/indice.json sul repository).</summary>
    public static IReadOnlyList<ComuneScaricabile> LeggiIndice(string json)
    {
        var res = new List<ComuneScaricabile>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("comuni", out var comuni)) return res;
        foreach (var c in comuni.EnumerateObject())
        {
            string S(string k) => c.Value.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var fogli = c.Value.TryGetProperty("fogli", out var fg) ? fg.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList() : new List<string>();
            var file = new List<(string, long)>();
            if (c.Value.TryGetProperty("file", out var fl))
                foreach (var f in fl.EnumerateArray())
                {
                    string n = f.TryGetProperty("nome", out var nn) ? nn.GetString() ?? "" : "";
                    long b = f.TryGetProperty("byte", out var bb) && bb.TryGetInt64(out var x) ? x : 0;
                    // solo nomi semplici con le estensioni attese: niente percorsi
                    if (n.Length > 0 && n == Path.GetFileName(n) && new[] { ".jpg", ".jgw", ".txt" }.Contains(Path.GetExtension(n).ToLowerInvariant()))
                        file.Add((n, b));
                }
            // aggancio Cassini-Soldner del comune già pronto (punti con coordinate catastali e geografiche)
            AggancioCassini? ag = null;
            if (c.Value.TryGetProperty("aggancio", out var ja) && ja.ValueKind == JsonValueKind.Object && ja.TryGetProperty("punti", out var jp))
            {
                ag = new AggancioCassini
                {
                    Nome = ja.TryGetProperty("nome", out var jn) ? jn.GetString() ?? c.Name : c.Name,
                    CodiceComune = c.Name.ToUpperInvariant(),
                    Fonte = ja.TryGetProperty("fonte", out var jf) ? jf.GetString() : null,
                };
                foreach (var pt in jp.EnumerateArray())
                {
                    double D(string k) => pt.TryGetProperty(k, out var v) && v.TryGetDouble(out var x) ? x : double.NaN;
                    var pa = new PuntoAggancio { Nome = pt.TryGetProperty("nome", out var pn) ? pn.GetString() ?? "" : "", CsX = D("csX"), CsY = D("csY"), Lat = D("lat"), Lon = D("lon") };
                    if (!double.IsNaN(pa.CsX) && !double.IsNaN(pa.CsY) && !double.IsNaN(pa.Lat!.Value) && !double.IsNaN(pa.Lon!.Value)) ag.Punti.Add(pa);
                }
                if (ag.Punti.Count < 2) ag = null;
            }
            if (c.Name.Length == 4 && c.Name.All(char.IsLetterOrDigit))
                res.Add(new ComuneScaricabile(c.Name.ToUpperInvariant(), S("nome"), S("provincia"), fogli, file, ag));
        }
        return res;
    }

    public static async Task<IReadOnlyList<ComuneScaricabile>> IndiceRemoto(CancellationToken ct)
    {
        string json = await AppServices.Http.Raw.GetStringAsync(UrlRepository + "indice.json", ct);
        return LeggiIndice(json);
    }

    /// <summary>Scarica gli originali di un comune dal repository nella sua cartella dell'archivio.</summary>
    public static async Task<int> ScaricaComune(ComuneScaricabile c, IProgress<string>? avanzamento, CancellationToken ct)
    {
        string dest = CartellaComune(c.Codice);
        Directory.CreateDirectory(dest);
        int n = 0;
        foreach (var (nome, _) in c.File)
        {
            ct.ThrowIfCancellationRequested();
            avanzamento?.Report($"Scarico {nome} ({++n} di {c.File.Count})…");
            var dati = await AppServices.Http.Raw.GetByteArrayAsync(UrlRepository + c.Codice + "/" + Uri.EscapeDataString(nome), ct);
            string tmp = Path.Combine(dest, nome + ".part");
            await File.WriteAllBytesAsync(tmp, dati, ct);
            File.Move(tmp, Path.Combine(dest, nome), overwrite: true);
        }
        Invalida();
        return c.Fogli.Count;
    }
}
