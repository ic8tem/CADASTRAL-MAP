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
    private static string FileRitaglio => Path.Combine(Cartella, "geoide_italia.cmg");
    public const string UrlEgm2008 = "https://sourceforge.net/projects/geographiclib/files/geoids-distrib/egm2008-2_5.zip/download";

    private static Geoide? _corrente;
    private static bool _provato;

    /// <summary>Il geoide caricato (dal ritaglio salvato), o null se non è ancora stato scaricato.</summary>
    public static Geoide? Corrente
    {
        get
        {
            if (_corrente != null || _provato) return _corrente;
            _provato = true;
            try { if (File.Exists(FileRitaglio)) { using var f = File.OpenRead(FileRitaglio); _corrente = Geoide.Leggi(f); } }
            catch (Exception ex) when (ex is IOException or InvalidDataException or EndOfStreamException) { _corrente = null; }
            return _corrente;
        }
    }

    /// <summary>Scarica il grigliato EGM2008 (zip di circa 75 MB) e ne tiene il ritaglio dell'Italia.</summary>
    public static async Task<Geoide> ScaricaEgm2008Async(IProgress<string>? avanzamento, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("CADASTRAL-MAP/1.0 (+https://github.com/ic8tem/CADASTRAL-MAP)");
        Directory.CreateDirectory(Cartella);
        var tmp = Path.Combine(Cartella, "egm2008-2_5.zip.part");
        avanzamento?.Report("Scarico il geoide EGM2008 (GeographicLib, circa 75 MB)…");
        using (var risp = await http.GetAsync(UrlEgm2008, HttpCompletionOption.ResponseHeadersRead, ct))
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
        var g = await Task.Run(() => DaFile(tmp), ct);
        try { File.Delete(tmp); } catch (IOException) { }
        return g;
    }

    /// <summary>Carica un grigliato PGM di GeographicLib (anche dentro uno zip) e ne salva il ritaglio dell'Italia.</summary>
    public static Geoide DaFile(string path)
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
        Directory.CreateDirectory(Cartella);
        using (var f = File.Create(FileRitaglio)) g.Salva(f);
        _corrente = g; _provato = true;
        return g;
    }
}
