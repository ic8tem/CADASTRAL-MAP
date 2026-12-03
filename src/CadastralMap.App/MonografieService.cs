using System.Net.Http;
using System.Text;
using CadastralMap.Core.Catasto;

namespace CadastralMap.App;

/// <summary>
/// Monografie dei punti fiduciali dal servizio pubblico dell'Agenzia (senza accesso) e mutue distanze (DIS).
/// I PDF scaricati restano in LocalAppData/CADASTRAL-MAP/monografie.
/// </summary>
internal static class MonografieService
{
    public static string Cartella => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CADASTRAL-MAP", "monografie");
    public static string CartellaDis => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CADASTRAL-MAP", "dis");

    /// <summary>PDF della monografia già sul computer (cartella scelta dall'utente o scaricato prima), altrimenti null.</summary>
    public static string? Locale(string nomeFile)
    {
        string Norm(string t) => new string(t.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        string chiave = Norm(nomeFile);
        var f = Path.Combine(Cartella, nomeFile + ".pdf");
        if (File.Exists(f)) return f;
        var c = AppServices.Settings.CartellaMonografie;
        if (!string.IsNullOrEmpty(c) && Directory.Exists(c))
        {
            try
            {
                return Directory.EnumerateFiles(c, "*.pdf", SearchOption.AllDirectories)
                    .FirstOrDefault(x => Norm(Path.GetFileNameWithoutExtension(x)).Contains(chiave));
            }
            catch { }
        }
        return null;
    }

    /// <summary>Scarica (o trova sul computer) la monografia; restituisce il percorso del PDF o un errore.</summary>
    public static async Task<(string? Pdf, string? Errore)> OttieniAsync(string comune, string sezione, int foglio, string allegato, int numero, CancellationToken ct = default)
    {
        string nome = MonografieOnline.NomeFile(comune, sezione, foglio, allegato, numero);
        if (Locale(nome) is string l) return (l, null);
        try
        {
            using var form = new FormUrlEncodedContent(MonografieOnline.Modulo(comune, sezione, foglio));
            using var req = new HttpRequestMessage(HttpMethod.Post, MonografieOnline.UrlRisultato) { Content = form };
            req.Headers.Referrer = new Uri(MonografieOnline.Base + "ricerca.php");
            HttpFetcher.Log?.Invoke($"Monografie: elenco del foglio {foglio} di {comune}");
            using var resp = await AppServices.Http.Raw.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
            var html = await resp.Content.ReadAsStringAsync(ct);
            var link = MonografieOnline.Collegamenti(html);
            if (!link.TryGetValue(nome, out var url))
                return (null, $"Sul sito dell'Agenzia non c'è la monografia {nome}" + (link.Count > 0 ? $" (per questo foglio ce ne sono {link.Count})." : "."));
            await Task.Delay(500, ct); // il servizio è pubblico: niente raffiche di richieste
            var pdf = await AppServices.Http.Raw.GetByteArrayAsync(url, ct);
            if (pdf.Length < 5 || Encoding.ASCII.GetString(pdf, 0, 4) != "%PDF") return (null, "Il sito dell'Agenzia non ha restituito un PDF.");
            Directory.CreateDirectory(Cartella);
            var f = Path.Combine(Cartella, nome + ".pdf");
            await File.WriteAllBytesAsync(f, pdf, ct);
            return (f, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { return (null, "Monografia non scaricata: " + ex.Message); }
    }

    /// <summary>La foto più grande della monografia (JPEG), se c'è.</summary>
    public static byte[]? Foto(string pdf)
    {
        try { return MonografieOnline.FotoDaPdf(File.ReadAllBytes(pdf)).OrderByDescending(b => b.Length).FirstOrDefault(); }
        catch { return null; }
    }

    // ------------------------------------------------------------------ DIS

    private static readonly Dictionary<string, List<DistanzaDis>> _dis = new(StringComparer.OrdinalIgnoreCase);

    private static string FileDis(string ufficio) => Path.Combine(CartellaDis, ufficio + ".dis");

    /// <summary>Mutue distanze del comune (vuoto se il DIS della provincia non è stato scaricato).</summary>
    public static List<DistanzaDis> Distanze(string comune)
    {
        lock (_dis)
        {
            if (_dis.TryGetValue(comune, out var c)) return c;
            var res = new List<DistanzaDis>();
            if (Directory.Exists(CartellaDis))
                foreach (var f in Directory.GetFiles(CartellaDis, "*.dis"))
                {
                    try { using var r = new StreamReader(f, Encoding.Latin1); res.AddRange(Dis.Leggi(r, comune)); }
                    catch (Exception ex) { CrashLog.Write(ex); }
                }
            _dis[comune] = res;
            return res;
        }
    }

    public static bool DisPresente => Directory.Exists(CartellaDis) && Directory.GetFiles(CartellaDis, "*.dis").Length > 0;

    /// <summary>Scarica il DIS dello stesso ufficio della TAF (file grande: alcuni minuti).</summary>
    public static async Task<string?> ScaricaDisAsync(string sigla, CancellationToken ct = default)
    {
        string? errore = null;
        foreach (var uff in Taf.UfficiPer(sigla))
        {
            try
            {
                HttpFetcher.Log?.Invoke($"DIS: scarico {Dis.UrlScarico(uff)}");
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromMinutes(10));
                var dati = await AppServices.Http.Raw.GetByteArrayAsync(Dis.UrlScarico(uff), cts.Token);
                string testo;
                if (dati.Length > 4 && dati[0] == 'P' && dati[1] == 'K')
                {
                    using var ms = new MemoryStream(dati);
                    using var zip = new System.IO.Compression.ZipArchive(ms);
                    var e = zip.Entries.FirstOrDefault(x => x.Name.EndsWith(".dis", StringComparison.OrdinalIgnoreCase)) ?? zip.Entries.First();
                    using var sr = new StreamReader(e.Open(), Encoding.Latin1);
                    testo = await sr.ReadToEndAsync(ct);
                }
                else testo = Encoding.Latin1.GetString(dati);
                if (testo.Contains("<html", StringComparison.OrdinalIgnoreCase)) { errore = $"L'ufficio {uff} non ha restituito un DIS."; continue; }
                Directory.CreateDirectory(CartellaDis);
                await File.WriteAllTextAsync(FileDis(uff), testo, Encoding.Latin1, ct);
                lock (_dis) _dis.Clear();
                return null;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { errore = ex.Message; HttpFetcher.Log?.Invoke($"DIS {uff}: errore {ex.Message}"); }
        }
        return errore ?? "errore sconosciuto";
    }

    /// <summary>Carica un DIS scaricato a mano (.dis o .zip).</summary>
    public static string? CaricaDis(string path)
    {
        try
        {
            Directory.CreateDirectory(CartellaDis);
            var dati = File.ReadAllBytes(path);
            string testo;
            if (dati.Length > 4 && dati[0] == 'P' && dati[1] == 'K')
            {
                using var ms = new MemoryStream(dati);
                using var zip = new System.IO.Compression.ZipArchive(ms);
                var e = zip.Entries.FirstOrDefault(x => x.Name.EndsWith(".dis", StringComparison.OrdinalIgnoreCase)) ?? zip.Entries.First();
                using var sr = new StreamReader(e.Open(), Encoding.Latin1);
                testo = sr.ReadToEnd();
            }
            else testo = Encoding.Latin1.GetString(dati);
            int n = Dis.Leggi(new StringReader(testo)).Count;
            if (n == 0) return "Il file non sembra un DIS: nessuna distanza letta.";
            File.WriteAllText(Path.Combine(CartellaDis, "file_" + new string(Path.GetFileNameWithoutExtension(path).Where(char.IsLetterOrDigit).ToArray()) + ".dis"), testo, Encoding.Latin1);
            lock (_dis) _dis.Clear();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }
}
