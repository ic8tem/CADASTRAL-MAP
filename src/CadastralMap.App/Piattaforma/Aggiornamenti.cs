using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;

namespace CadastralMap.App;

/// <summary>Aggiornamenti dal repository GitHub ic8tem/CADASTRAL-MAP (pagina Releases).</summary>
internal static class Aggiornamenti
{
    public const string Repo = "ic8tem/CADASTRAL-MAP";
    public const string PaginaRelease = "https://github.com/" + Repo + "/releases/latest";

    public sealed record Release(string Versione, string Tag, string Note, string? UrlPacchetto, string NomePacchetto);

    private static readonly HttpClient Http = CreaClient();

    private static HttpClient CreaClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("CADASTRAL-MAP/" + AppServices.Version);
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    public static string Attuale => AppServices.Version;

    /// <summary>Vero su Windows se il programma è installato con l'installatore (non la copia portatile).</summary>
    public static bool Installato => OperatingSystem.IsWindows() && File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    /// <summary>Installatore già scaricato da avviare alla chiusura del programma (null se non c'è).</summary>
    public static string? DaInstallareAllaChiusura { get; set; }

    /// <summary>
    /// Avvia l'installazione silenziosa alla chiusura: l'installatore aspetta che il programma sia chiuso, si aggiorna e non lo riapre
    /// (con /NORIAPRI). Windows chiede comunque la conferma dell'amministratore.
    /// </summary>
    public static void InstallaAllaChiusura()
    {
        var f = DaInstallareAllaChiusura;
        DaInstallareAllaChiusura = null;
        if (f == null || !File.Exists(f) || !OperatingSystem.IsWindows()) return;
        try { Process.Start(new ProcessStartInfo(f, "/VERYSILENT /SP- /SUPPRESSMSGBOXES /CLOSEAPPLICATIONS /NORIAPRI") { UseShellExecute = true }); }
        catch (Exception ex) { CrashLog.Write(ex); }
    }

    /// <summary>Vero se la release è più nuova della versione in uso (1.0.3 &lt; 1.0.10, rc1 &lt; rc2 &lt; finale).</summary>
    public static bool PiuNuova(Release r) => CadastralMap.Core.Config.Versione.Confronta(r.Versione, Attuale) > 0;

    /// <summary>Ultima release pubblicata, o null se non raggiungibile.</summary>
    public static async Task<Release?> UltimaAsync(CancellationToken ct = default)
    {
        try
        {
            using var r = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct);
            if (!r.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            if (!CadastralMap.Core.Config.Versione.Valida(tag)) return null;
            string ver = tag.TrimStart('v', 'V');
            string note = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            string? url = null, nome = "";
            if (root.TryGetProperty("assets", out var assets))
                foreach (var a in assets.EnumerateArray())
                {
                    string n = a.GetProperty("name").GetString() ?? "";
                    if (!PacchettoAdatto(n)) continue;
                    url = a.GetProperty("browser_download_url").GetString();
                    nome = n;
                    break;
                }
            return new Release(ver, tag, note, url, nome);
        }
        catch { return null; }
    }

    /// <summary>Il pacchetto giusto per questo sistema.</summary>
    private static bool PacchettoAdatto(string n)
    {
        if (OperatingSystem.IsWindows()) return n.StartsWith("CADASTRAL-MAP-Setup-", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        if (OperatingSystem.IsMacOS())
            return n.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase) &&
                   n.Contains(System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "AppleSilicon" : "Intel");
        // Linux: .deb se il programma è installato in /opt, altrimenti l'archivio
        bool deb = AppContext.BaseDirectory.StartsWith("/opt/cadastral-map", StringComparison.Ordinal);
        return deb ? n.EndsWith("_amd64.deb", StringComparison.Ordinal) : n.EndsWith("-linux-x64.tar.gz", StringComparison.Ordinal);
    }

    /// <summary>Scarica il pacchetto nella cartella temporanea, con l'avanzamento in percentuale.</summary>
    public static async Task<string> ScaricaAsync(Release rel, IProgress<int> progress, CancellationToken ct)
    {
        if (rel.UrlPacchetto == null) throw new InvalidOperationException("Nessun pacchetto per questo sistema nella release.");
        string dest = Path.Combine(Path.GetTempPath(), rel.NomePacchetto);
        using var r = await Http.GetAsync(rel.UrlPacchetto, HttpCompletionOption.ResponseHeadersRead, ct);
        r.EnsureSuccessStatusCode();
        long total = r.Content.Headers.ContentLength ?? 0;
        await using var src = await r.Content.ReadAsStreamAsync(ct);
        await using var fs = File.Create(dest);
        var buf = new byte[81920];
        long done = 0; int read;
        while ((read = await src.ReadAsync(buf, ct)) > 0)
        {
            await fs.WriteAsync(buf.AsMemory(0, read), ct);
            done += read;
            if (total > 0) progress.Report((int)(done * 100 / total));
        }
        return dest;
    }

    /// <summary>
    /// Avvia l'installazione: su Windows l'installatore parte in modo silenzioso e il programma va chiuso;
    /// su macOS si apre il .dmg; su Linux il .deb si apre con il gestore dei pacchetti (o la cartella dell'archivio).
    /// Restituisce true se il programma deve chiudersi.
    /// </summary>
    public static bool Installa(string file)
    {
        if (OperatingSystem.IsWindows())
        {
            Process.Start(new ProcessStartInfo(file, "/SILENT /SP- /CLOSEAPPLICATIONS") { UseShellExecute = true });
            return true;
        }
        if (OperatingSystem.IsMacOS()) { Process.Start("open", file); return true; }
        if (file.EndsWith(".deb", StringComparison.Ordinal)) Process.Start("xdg-open", file);
        else Piattaforma.MostraFile(file);
        return false;
    }
}
