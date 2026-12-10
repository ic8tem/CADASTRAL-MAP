using System.IO.Compression;
using SharpCompress.Archives;

namespace CadastralMap.App;

/// <summary>
/// Caricamento di più file insieme: apre gli archivi (zip, 7z, rar, tar, gz, anche uno dentro l'altro) in una cartella di lavoro
/// e divide i file per tipo, così ognuno va alla funzione giusta del programma.
/// </summary>
internal static class CaricamentoFile
{
    public enum Tipo { Originale, Cxf, Taf, Dis, Dxf, Dem, Rilievo, Progetto, Estratto, Altro }

    public sealed record Esito(Dictionary<Tipo, List<string>> File, List<string> Archivi, List<string> Avvisi, string CartellaLavoro);

    private static readonly string[] EstArchivi = { ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".xz" };
    private const long MassimoTotale = 8L * 1024 * 1024 * 1024; // 8 GB estratti al massimo
    private const int ProfonditaMassima = 6;

    public static string CartellaBase => Path.Combine(Path.GetTempPath(), "CADASTRAL-MAP", "caricamento");

    public static bool Archivio(string f) => EstArchivi.Contains(Path.GetExtension(f).ToLowerInvariant());

    /// <summary>Apre gli archivi e classifica i file. I file non in archivio restano dove sono.</summary>
    public static Esito Prepara(IEnumerable<string> percorsi, IProgress<string>? avanzamento = null, CancellationToken ct = default)
    {
        PulisciVecchie();
        string lavoro = Path.Combine(CartellaBase, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
        var file = new List<string>(); var archivi = new List<string>(); var avvisi = new List<string>();
        long totale = 0;
        int n = 0;

        void Visita(string p, int profondita, string nomeVisibile)
        {
            ct.ThrowIfCancellationRequested();
            if (Directory.Exists(p))
            {
                foreach (var f in Directory.EnumerateFiles(p, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                    Visita(f, profondita, Path.GetRelativePath(Path.GetDirectoryName(p) ?? p, f));
                return;
            }
            if (!File.Exists(p)) { avvisi.Add($"{nomeVisibile}: non trovato."); return; }
            if (!Archivio(p)) { file.Add(p); return; }
            if (profondita >= ProfonditaMassima) { avvisi.Add($"{nomeVisibile}: troppi archivi uno dentro l'altro, saltato."); return; }
            string dest = Path.Combine(lavoro, (++n).ToString("000") + "_" + Sicuro(Path.GetFileNameWithoutExtension(p)));
            avanzamento?.Report("Apro " + nomeVisibile + "…");
            try
            {
                totale += Estrai(p, dest, MassimoTotale - totale, ct);
                archivi.Add(nomeVisibile);
                foreach (var f in Directory.EnumerateFiles(dest, "*", SearchOption.AllDirectories))
                    Visita(f, profondita + 1, nomeVisibile + " › " + Path.GetRelativePath(dest, f));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or InvalidOperationException
                                       or UnauthorizedAccessException or SharpCompress.Common.ArchiveException or ArgumentException)
            {
                avvisi.Add($"{nomeVisibile}: archivio non aperto ({ex.Message}).");
            }
        }

        foreach (var p in percorsi) Visita(p, 0, Path.GetFileName(p.TrimEnd(Path.DirectorySeparatorChar)));
        var perTipo = new Dictionary<Tipo, List<string>>();
        foreach (var f in file)
        {
            var t = Classifica(f);
            if (!perTipo.TryGetValue(t, out var l)) perTipo[t] = l = new();
            l.Add(f);
        }
        return new Esito(perTipo, archivi, avvisi, lavoro);
    }

    /// <summary>Tipo di un file dal nome e, per i casi dubbi, dal contenuto.</summary>
    public static Tipo Classifica(string f)
    {
        string e = Path.GetExtension(f).ToLowerInvariant();
        switch (e)
        {
            case ".jpg" or ".jpeg":
                return File.Exists(Path.ChangeExtension(f, ".jgw")) || File.Exists(Path.ChangeExtension(f, ".JGW")) ? Tipo.Originale : Tipo.Altro;
            case ".cxf": return Tipo.Cxf;
            case ".taf": return Tipo.Taf;
            case ".dis": return Tipo.Dis;
            case ".dxf" or ".dwg": return Tipo.Dxf;
            case ".tif" or ".tiff" or ".asc" or ".hgt": return Tipo.Dem;
            case ".dat" or ".csv": return Tipo.Rilievo;
            case ".cmap": return Tipo.Progetto;
            case ".emp" or ".edm": return Tipo.Estratto;
            case ".pdf":
                // un PDF di Pregeo con il libretto delle misure dentro va al rilievo; gli altri PDF no
                try
                {
                    var righe = Core.Catasto.Pregeo.Righe(File.ReadAllBytes(f));
                    if (righe != null && righe.Any(r => r.StartsWith("1|") || r.StartsWith("0|"))) return Tipo.Rilievo;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
                return Tipo.Altro;
            default: return Tipo.Altro;
        }
    }

    /// <summary>Estrae un archivio nella cartella; restituisce i byte scritti. Nomi ripuliti: niente percorsi fuori dalla cartella.</summary>
    private static long Estrai(string archivio, string dest, long massimo, CancellationToken ct)
    {
        Directory.CreateDirectory(dest);
        string radice = Path.GetFullPath(dest) + Path.DirectorySeparatorChar;
        long scritti = 0;
        string Destinazione(string nome)
        {
            var parti = nome.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).Where(x => x != "." && x != "..").Select(Sicuro).ToArray();
            if (parti.Length == 0) parti = new[] { "file" };
            string d = Path.GetFullPath(Path.Combine(new[] { dest }.Concat(parti).ToArray()));
            if (!d.StartsWith(radice, StringComparison.Ordinal)) throw new InvalidDataException("percorso non valido nell'archivio");
            return d;
        }
        if (Path.GetExtension(archivio).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var z = ZipFile.OpenRead(archivio);
            foreach (var en in z.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (en.FullName.EndsWith('/') || en.Length == 0 && en.Name.Length == 0) continue;
                scritti += en.Length;
                if (scritti > massimo) throw new InvalidDataException("contenuto troppo grande");
                string d = Destinazione(en.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(d)!);
                en.ExtractToFile(d, overwrite: true);
            }
            return scritti;
        }
        // 7z, rar, tar, gz…: SharpCompress
        using var a = ArchiveFactory.Open(archivio);
        foreach (var en in a.Entries.Where(x => !x.IsDirectory))
        {
            ct.ThrowIfCancellationRequested();
            scritti += Math.Max(0, en.Size);
            if (scritti > massimo) throw new InvalidDataException("contenuto troppo grande");
            string nome = en.Key ?? Path.GetFileNameWithoutExtension(archivio);
            string d = Destinazione(nome);
            Directory.CreateDirectory(Path.GetDirectoryName(d)!);
            using var src = en.OpenEntryStream();
            using var fs = File.Create(d);
            src.CopyTo(fs);
        }
        return scritti;
    }

    private static string Sicuro(string nome)
    {
        var invalidi = Path.GetInvalidFileNameChars();
        var s = new string(nome.Select(c => invalidi.Contains(c) ? '_' : c).ToArray()).Trim();
        return s.Length == 0 ? "_" : s.Length > 120 ? s[..120] : s;
    }

    /// <summary>Cancella le cartelle di lavoro più vecchie di due giorni.</summary>
    private static void PulisciVecchie()
    {
        try
        {
            if (!Directory.Exists(CartellaBase)) return;
            foreach (var d in Directory.GetDirectories(CartellaBase))
                if (Directory.GetCreationTimeUtc(d) < DateTime.UtcNow.AddDays(-2)) Directory.Delete(d, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
