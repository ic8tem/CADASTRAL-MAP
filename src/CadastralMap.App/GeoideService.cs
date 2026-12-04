using System.Net.Http;
using System.IO.Compression;
using CadastralMap.Core.Geo;

namespace CadastralMap.App;

/// <summary>
/// Miglioria proposta da Claude: geoide EGM2008 (NGA, pubblico dominio) dal grigliato a 2,5' di GeographicLib, scaricato
/// una volta su richiesta e tenuto come ritaglio dell'Italia (pochi kB) nella cartella dei dati del programma.
/// </summary>
public static class GeoideService
{
    public static string Cartella => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CADASTRAL-MAP", "geoide");
    private static string FileRitaglio(string modello) => Path.Combine(Cartella, $"geoide_italia_{modello}.cmg");
    public const string UrlEgm2008 = "https://sourceforge.net/projects/geographiclib/files/geoids-distrib/egm2008-2_5.zip/download";
    public const string UrlEgm96 = "https://sourceforge.net/projects/geographiclib/files/geoids-distrib/egm96-5.zip/download";

    private static readonly Dictionary<string, Geoide?> _caricati = new();

    /// <summary>Il geoide EGM2008 (dal ritaglio salvato), o null se non è ancora stato scaricato.</summary>
    public static Geoide? Corrente => Modello("egm2008");

    /// <summary>Geoide "egm2008" o "egm96" dal ritaglio salvato, o null.</summary>
    public static Geoide? Modello(string modello)
    {
        if (_caricati.TryGetValue(modello, out var g)) return g;
        g = null;
        try { if (File.Exists(FileRitaglio(modello))) { using var f = File.OpenRead(FileRitaglio(modello)); g = Geoide.Leggi(f); } }
        catch (Exception ex) when (ex is IOException or InvalidDataException or EndOfStreamException) { g = null; }
        if (g != null) _caricati[modello] = g;
        return g;
    }

    /// <summary>Scarica il grigliato EGM2008 (zip di circa 75 MB) e ne tiene il ritaglio dell'Italia.</summary>
    public static Task<Geoide> ScaricaEgm2008Async(IProgress<string>? avanzamento, CancellationToken ct) => ScaricaAsync("egm2008", avanzamento, ct);

    /// <summary>Scarica il grigliato di GeographicLib del modello ("egm2008" a 2,5', "egm96" a 5') e ne tiene il ritaglio dell'Italia.</summary>
    public static async Task<Geoide> ScaricaAsync(string modello, IProgress<string>? avanzamento, CancellationToken ct)
    {
        string url = modello == "egm96" ? UrlEgm96 : UrlEgm2008;
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("CADASTRAL-MAP/1.0 (+https://github.com/ic8tem/CADASTRAL-MAP)");
        Directory.CreateDirectory(Cartella);
        var tmp = Path.Combine(Cartella, modello + ".zip.part");
        avanzamento?.Report($"Scarico il geoide {modello.ToUpperInvariant()} (GeographicLib)…");
        using (var risp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            risp.EnsureSuccessStatusCode();
            long? tot = risp.Content.Headers.ContentLength;
            await using var src = await risp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(tmp);
            var buf = new byte[1 << 16]; long letti = 0; int n; var ultimo = DateTime.MinValue;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                letti += n;
                if ((DateTime.Now - ultimo).TotalSeconds > 1) { ultimo = DateTime.Now; avanzamento?.Report(tot > 0 ? $"Geoide: {letti * 100 / tot}%" : $"Geoide: {letti / 1_000_000} MB"); }
            }
        }
        var g = await Task.Run(() => DaFile(tmp, modello), ct);
        try { File.Delete(tmp); } catch (IOException) { }
        return g;
    }

    /// <summary>Carica un grigliato PGM di GeographicLib (anche dentro uno zip) e ne salva il ritaglio dell'Italia.</summary>
    public static Geoide DaFile(string path, string? modello = null)
    {
        Geoide g;
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".zip.part", StringComparison.OrdinalIgnoreCase))
        {
            using var z = ZipFile.OpenRead(path);
            var e = z.Entries.FirstOrDefault(x => x.Name.EndsWith(".pgm", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException("Nello zip non c'è un grigliato .pgm.");
            using var s = new BufferedStream(e.Open(), 1 << 20);
            g = Geoide.DaPgm(s, Path.GetFileNameWithoutExtension(e.Name), Geoide.Italia);
        }
        else
        {
            using var s = new BufferedStream(File.OpenRead(path), 1 << 20);
            g = Geoide.DaPgm(s, Path.GetFileNameWithoutExtension(path), Geoide.Italia);
        }
        modello ??= g.Nome.StartsWith("egm96", StringComparison.OrdinalIgnoreCase) ? "egm96" : "egm2008";
        Directory.CreateDirectory(Cartella);
        using (var f = File.Create(FileRitaglio(modello))) g.Salva(f);
        _caricati[modello] = g;
        return g;
    }
}
