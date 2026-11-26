using CadastralMap.Core.Catasto;

namespace CadastralMap.App.Sister;

/// <summary>
/// Ospita la finestra SISTER (WinForms + WebView2) su un thread STA dedicato con il proprio ciclo di messaggi,
/// separato da quello di Avalonia.
/// </summary>
public static class SisterHost
{
    private static SisterForm? _form;
    private static Thread? _thread;
    private static readonly object Lock = new();
    private static bool _dpiSet;

    public static void Open(CadFeature? feature, bool keepSession)
    {
        lock (Lock)
        {
            if (_form != null && !_form.IsDisposed)
            {
                var f = _form;
                try { f.BeginInvoke(new Action(() => f.SetTarget(feature))); } catch { }
                return;
            }
            _thread = new Thread(() =>
            {
                try
                {
                    if (!_dpiSet)
                    {
                        System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);
                        System.Windows.Forms.Application.EnableVisualStyles();
                        _dpiSet = true;
                    }
                    var form = new SisterForm(feature, keepSession);
                    lock (Lock) _form = form;
                    System.Windows.Forms.Application.Run(form);
                }
                catch (Exception ex) { CrashLog.Write(ex); }
                finally { lock (Lock) _form = null; }
            })
            { IsBackground = true, Name = "SISTER" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }
    }

    public static void Close()
    {
        SisterForm? f;
        lock (Lock) f = _form;
        if (f == null || f.IsDisposed) return;
        try { f.BeginInvoke(new Action(() => f.Close())); } catch { }
    }
}
