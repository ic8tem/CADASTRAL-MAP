using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace CadastralMap.App.Views;

/// <summary>
/// Scheda di un punto fiduciale: coordinate (mappa e TAF), mutue distanze (DIS), foto della monografia scaricata
/// dal servizio pubblico dell'Agenzia e apertura del PDF.
/// </summary>
internal sealed class FiducialeWindow : Window
{
    private readonly Image _foto = new() { Stretch = Stretch.Uniform, MaxHeight = 300, MaxWidth = 420 };
    private readonly TextBlock _statoFoto = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray };
    private string? _pdf;

    public FiducialeWindow(string titolo, string testo, string? distanze, Func<CancellationToken, Task<(string? Pdf, string? Errore)>>? monografia)
    {
        Title = titolo;
        Width = 900; Height = 620; MinWidth = 600; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var sinistra = new StackPanel { Spacing = 10 };
        sinistra.Children.Add(new SelectableTextBlock { Text = testo, TextWrapping = TextWrapping.Wrap, FontSize = 13 });
        if (!string.IsNullOrEmpty(distanze))
        {
            sinistra.Children.Add(new TextBlock { Text = "Mutue distanze misurate (DIS)", FontWeight = FontWeight.SemiBold, FontSize = 13, Margin = new Thickness(0, 6, 0, 0) });
            sinistra.Children.Add(new SelectableTextBlock { Text = distanze, TextWrapping = TextWrapping.Wrap, FontSize = 12, FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace") });
        }
        var destra = new StackPanel { Spacing = 6, Width = 430 };
        destra.Children.Add(new TextBlock { Text = "Monografia", FontWeight = FontWeight.SemiBold, FontSize = 13 });
        destra.Children.Add(_foto);
        destra.Children.Add(_statoFoto);

        var bCopia = new Button { Content = "Copia" };
        bCopia.Click += async (_, _) =>
        {
            var cb = GetTopLevel(this)?.Clipboard;
            if (cb != null) await cb.SetTextAsync(testo + (string.IsNullOrEmpty(distanze) ? "" : "\n\nMutue distanze (DIS):\n" + distanze));
        };
        var bPdf = new Button { Content = "Apri monografia (PDF)", IsEnabled = false };
        bPdf.Click += (_, _) => { if (_pdf != null) Piattaforma.ApriUrl(_pdf); };
        var bChiudi = new Button { Content = "Chiudi", IsCancel = true, IsDefault = true };
        bChiudi.Classes.Add("accent");
        bChiudi.Click += (_, _) => Close();
        var bottoni = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        bottoni.Children.Add(bCopia); bottoni.Children.Add(bPdf); bottoni.Children.Add(bChiudi);

        var griglia = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(16) };
        var sv = new ScrollViewer { Content = sinistra, Margin = new Thickness(0, 0, 16, 0) };
        griglia.Children.Add(sv);
        Grid.SetColumn(destra, 1);
        griglia.Children.Add(destra);
        var dock = new DockPanel();
        DockPanel.SetDock(bottoni, Dock.Bottom);
        bottoni.Margin = new Thickness(16, 0, 16, 14);
        dock.Children.Add(bottoni);
        dock.Children.Add(griglia);
        Content = dock;

        if (monografia == null) { _statoFoto.Text = "Monografia non disponibile per questo punto."; return; }
        _statoFoto.Text = "Cerco la monografia sul sito dell'Agenzia…";
        var cts = new CancellationTokenSource();
        Closed += (_, _) => cts.Cancel();
        Opened += async (_, _) =>
        {
            try
            {
                var (pdf, err) = await monografia(cts.Token);
                if (pdf == null) { _statoFoto.Text = err ?? "Monografia non trovata."; return; }
                _pdf = pdf; bPdf.IsEnabled = true;
                var foto = await Task.Run(() => MonografieService.Foto(pdf));
                if (foto == null) { _statoFoto.Text = "Monografia scaricata (senza foto): " + Path.GetFileName(pdf); return; }
                using var ms = new MemoryStream(foto);
                _foto.Source = new Bitmap(ms);
                _statoFoto.Text = "Foto dalla monografia " + Path.GetFileName(pdf);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { _statoFoto.Text = "Monografia non disponibile: " + ex.Message; }
        };
    }
}
