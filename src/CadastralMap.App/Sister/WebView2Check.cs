using System.Diagnostics;
using Microsoft.Web.WebView2.Core;

namespace CadastralMap.App.Sister;

/// <summary>Verifica e riparazione del componente Microsoft Edge WebView2.</summary>
public static class WebView2Check
{
    /// <summary>Versione installata, oppure null se manca o non risponde.</summary>
    public static string? Version()
    {
        try { return CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch { return null; }
    }

    /// <summary>Percorso del programma d'installazione Microsoft incluso nel setup.</summary>
    public static string BootstrapperPath => Path.Combine(AppContext.BaseDirectory, "redist", "MicrosoftEdgeWebview2Setup.exe");

    /// <summary>Rilancia l'installatore ufficiale (installa o ripara). Restituisce true se dopo WebView2 risponde.</summary>
    public static bool Repair()
    {
        try
        {
            if (File.Exists(BootstrapperPath))
            {
                using var p = Process.Start(new ProcessStartInfo(BootstrapperPath, "/silent /install") { UseShellExecute = true, Verb = "runas" });
                p?.WaitForExit(10 * 60 * 1000);
            }
            else
            {
                // senza il file incluso: pagina ufficiale di download
                Process.Start(new ProcessStartInfo("https://go.microsoft.com/fwlink/p/?LinkId=2124703") { UseShellExecute = true });
                return false;
            }
        }
        catch { return false; }
        return Version() != null;
    }

    public static void OpenAppsSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute = true }); } catch { }
    }
}
