using Avalonia;

namespace CadastralMap.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { CrashLog.Write(e.Exception); e.SetObserved(); };
        // uso da riga di comando: CADASTRAL-MAP --manuale-pdf <file.pdf> crea il manuale d'uso senza aprire la finestra
        if (args.Length >= 2 && args[0] == "--manuale-pdf")
        {
            int n = Views.ManualePdf.Crea(args[1]);
            Console.WriteLine($"Manuale d'uso: {args[1]} ({n} pagine)");
            return;
        }
        // scala dell'interfaccia scelta in Opzioni (sostituisce quella di Windows; 0 = quella di Windows)
        try
        {
            double k = AppServices.Settings.ScalaInterfaccia;
            if (k >= 0.75 && k <= 2.5) Environment.SetEnvironmentVariable("AVALONIA_GLOBAL_SCALE_FACTOR", k.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch { }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}

internal static class CrashLog
{
    public static void Write(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            var dir = Core.Config.AppSettings.Folder;
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "errori.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\r\n\r\n");
        }
        catch { }
    }
}

/// <summary>Registro delle richieste di rete in %APPDATA%\CADASTRAL-MAP\rete.log (max 2 MB).</summary>
internal static class NetLog
{
    private static readonly object Lock = new();
    public static string PathFile => Path.Combine(Core.Config.AppSettings.Folder, "rete.log");

    public static void Write(string line)
    {
        try
        {
            lock (Lock)
            {
                Directory.CreateDirectory(Core.Config.AppSettings.Folder);
                var fi = new FileInfo(PathFile);
                if (fi.Exists && fi.Length > 2_000_000) File.Move(PathFile, PathFile + ".old", true);
                File.AppendAllText(PathFile, $"[{DateTime.Now:HH:mm:ss}] {line}\r\n");
            }
        }
        catch { }
    }
}
