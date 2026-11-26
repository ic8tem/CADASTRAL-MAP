using System.Diagnostics;

namespace CadastralMap.App;

/// <summary>Operazioni che cambiano tra Windows, macOS e Linux.</summary>
internal static class Piattaforma
{
    public static bool Windows => OperatingSystem.IsWindows();

    public static void ApriUrl(string url)
    {
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS()) Process.Start("open", url);
            else Process.Start("xdg-open", url);
        }
        catch { }
    }

    /// <summary>Apre la cartella del file e, dove si può, lo seleziona.</summary>
    public static void MostraFile(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS()) Process.Start("open", new[] { "-R", path });
            else Process.Start("xdg-open", Path.GetDirectoryName(path) ?? ".");
        }
        catch { }
    }
}
