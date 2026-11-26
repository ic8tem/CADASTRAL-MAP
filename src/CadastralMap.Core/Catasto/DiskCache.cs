using System.Security.Cryptography;
using System.Text;

namespace CadastralMap.Core.Catasto;

/// <summary>Cache su disco delle risposte (particelle, fogli, riquadri) con scadenza in giorni.</summary>
public sealed class DiskCache
{
    public string Folder { get; }
    public int Days { get; set; }
    public bool Enabled { get; set; } = true;

    public DiskCache(string folder, int days)
    {
        Folder = folder; Days = days;
        Directory.CreateDirectory(folder);
    }

    private string PathFor(string key, string ext)
    {
        var h = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
        return System.IO.Path.Combine(Folder, h[..2], h + ext);
    }

    public byte[]? Get(string key, string ext = ".bin", int? daysOverride = null)
    {
        if (!Enabled) return null;
        var p = PathFor(key, ext);
        try
        {
            if (!File.Exists(p)) return null;
            int days = daysOverride ?? Days;
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(p) > TimeSpan.FromDays(days)) { File.Delete(p); return null; }
            return File.ReadAllBytes(p);
        }
        catch { return null; }
    }

    public void Put(string key, byte[] data, string ext = ".bin")
    {
        if (!Enabled) return;
        try
        {
            var p = PathFor(key, ext);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
            var tmp = p + ".tmp";
            File.WriteAllBytes(tmp, data);
            File.Move(tmp, p, true);
        }
        catch { /* la cache è facoltativa */ }
    }

    public void Remove(string key, string ext = ".bin")
    {
        try { var p = PathFor(key, ext); if (File.Exists(p)) File.Delete(p); } catch { }
    }

    public long SizeBytes()
    {
        try { return new DirectoryInfo(Folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length); }
        catch { return 0; }
    }

    public void Clear()
    {
        try
        {
            foreach (var d in Directory.EnumerateDirectories(Folder)) Directory.Delete(d, true);
            foreach (var f in Directory.EnumerateFiles(Folder)) File.Delete(f);
        }
        catch { }
    }

    /// <summary>Rimuove i file scaduti (chiamato all'avvio).</summary>
    public void Purge()
    {
        try
        {
            var limit = DateTime.UtcNow - TimeSpan.FromDays(Math.Max(Days, 1));
            foreach (var f in new DirectoryInfo(Folder).EnumerateFiles("*", SearchOption.AllDirectories))
                if (f.LastWriteTimeUtc < limit && !f.Name.StartsWith("permanent_", StringComparison.Ordinal)) f.Delete();
        }
        catch { }
    }
}
