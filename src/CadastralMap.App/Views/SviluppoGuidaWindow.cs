using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace CadastralMap.App.Views;

/// <summary>
/// Procedura guidata per applicare uno sviluppo: finestra accanto alla mappa (non blocca la mappa) con il passo corrente,
/// la spiegazione, l'immagine dello sviluppo (cliccabile quando servono i punti) e i pulsanti del passo.
/// </summary>
internal sealed class SviluppoGuidaWindow : Window
{
    private readonly TextBlock _passo = new() { FontSize = 12, Foreground = Brushes.Gray };
    private readonly TextBlock _titolo = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly SelectableTextBlock _testo = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _barra = new() { Minimum = 0, Maximum = 100, Height = 6, IsVisible = false };
    private readonly Canvas _tela = new() { Background = Brushes.White, Cursor = new Cursor(StandardCursorType.Arrow) };
    private readonly Image _img = new() { Stretch = Stretch.Fill };
    private readonly ScrollViewer _scroll;
    private readonly Slider _zoom = new() { Minimum = 0.1, Maximum = 3, Value = 1, Width = 160 };
    private readonly StackPanel _rigaOpacita = new() { Orientation = Orientation.Horizontal, Spacing = 8, IsVisible = false };
    private readonly Slider _opacita = new() { Minimum = 0.1, Maximum = 1, Value = 0.8, Width = 200 };
    private readonly WrapPanel _pulsanti = new() { Orientation = Orientation.Horizontal };
    private readonly List<(double X, double Y, string T)> _segni = new();
    private Bitmap? _bmp;
    private bool _cliccabile;

    /// <summary>Clic sull'immagine dello sviluppo (coordinate in pixel del riquadro).</summary>
    public event Action<double, double>? ImmagineCliccata;
    /// <summary>Opacità dello sviluppo provvisorio sulla mappa.</summary>
    public event Action<double>? OpacitaCambiata;
    /// <summary>La finestra è stata chiusa dall'utente.</summary>
    public event Action? Chiusa;

    public SviluppoGuidaWindow(string titolo)
    {
        Title = titolo;
        Width = 520; Height = 720; MinWidth = 420; MinHeight = 480;
        ShowInTaskbar = false;
        _tela.Children.Add(_img);
        _tela.PointerPressed += (_, e) =>
        {
            if (!_cliccabile || _bmp == null) return;
            var p = e.GetPosition(_tela);
            double z = _zoom.Value;
            ImmagineCliccata?.Invoke(p.X / z, p.Y / z);
        };
        _scroll = new ScrollViewer { Content = _tela, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Height = 330 };
        _zoom.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) Ridisegna(); };
        _opacita.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) OpacitaCambiata?.Invoke(_opacita.Value); };
        var rigaZoom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        rigaZoom.Children.Add(new TextBlock { Text = "Ingrandimento dello sviluppo:", VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        rigaZoom.Children.Add(_zoom);
        _rigaOpacita.Children.Add(new TextBlock { Text = "Trasparenza dello sviluppo sulla mappa:", VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        _rigaOpacita.Children.Add(_opacita);
        var corpo = new StackPanel { Spacing = 8, Margin = new Thickness(14) };
        corpo.Children.Add(_passo); corpo.Children.Add(_titolo); corpo.Children.Add(_testo); corpo.Children.Add(_barra);
        corpo.Children.Add(_scroll); corpo.Children.Add(rigaZoom); corpo.Children.Add(_rigaOpacita);
        var dock = new DockPanel();
        _pulsanti.Margin = new Thickness(14, 4, 14, 12);
        DockPanel.SetDock(_pulsanti, Dock.Bottom);
        dock.Children.Add(_pulsanti);
        dock.Children.Add(new ScrollViewer { Content = corpo });
        Content = dock;
        Closed += (_, _) => Chiusa?.Invoke();
    }

    /// <summary>Mostra un passo: numero, titolo, spiegazione e pulsanti (il primo con <c>true</c> è quello principale).</summary>
    public void Passo(string numero, string titolo, string testo, params (string Testo, Action Azione, bool Principale)[] pulsanti)
    {
        _passo.Text = numero; _titolo.Text = titolo; _testo.Text = testo;
        _pulsanti.Children.Clear();
        foreach (var (t, a, principale) in pulsanti)
        {
            var b = new Button { Content = t, Margin = new Thickness(0, 4, 8, 0) };
            if (principale) b.Classes.Add("accent");
            b.Click += (_, _) => a();
            _pulsanti.Children.Add(b);
        }
        Activate();
    }

    public void Testo(string testo) => _testo.Text = testo;
    public void Progresso(int? perc) { _barra.IsVisible = perc != null; if (perc != null) _barra.Value = perc.Value; }
    public void MostraOpacita(bool si, double valore) { _rigaOpacita.IsVisible = si; _opacita.Value = valore; }

    public void Immagine(string file)
    {
        _bmp?.Dispose();
        _bmp = new Bitmap(file);
        _zoom.Value = Math.Clamp(480.0 / Math.Max(1, _bmp.PixelSize.Width), 0.1, 3);
        Ridisegna();
    }

    /// <summary>Con l'immagine cliccabile il cursore diventa una croce.</summary>
    public void Cliccabile(bool si)
    {
        _cliccabile = si;
        _tela.Cursor = new Cursor(si ? StandardCursorType.Cross : StandardCursorType.Arrow);
    }

    public void Segni(IEnumerable<(double X, double Y, string T)> segni) { _segni.Clear(); _segni.AddRange(segni); Ridisegna(); }

    private void Ridisegna()
    {
        if (_bmp == null) return;
        double z = _zoom.Value;
        _img.Source = _bmp;
        _img.Width = _bmp.PixelSize.Width * z; _img.Height = _bmp.PixelSize.Height * z;
        _tela.Width = _img.Width; _tela.Height = _img.Height;
        for (int i = _tela.Children.Count - 1; i >= 1; i--) _tela.Children.RemoveAt(i);
        foreach (var (x, y, t) in _segni)
        {
            var c = new Ellipse { Width = 14, Height = 14, Stroke = Brushes.Red, StrokeThickness = 2.5, Fill = new SolidColorBrush(Color.FromArgb(60, 255, 0, 0)) };
            Canvas.SetLeft(c, x * z - 7); Canvas.SetTop(c, y * z - 7);
            var l = new Border { Background = Brushes.Red, CornerRadius = new CornerRadius(3), Padding = new Thickness(3, 0), Child = new TextBlock { Text = t, Foreground = Brushes.White, FontWeight = FontWeight.Bold, FontSize = 12 } };
            Canvas.SetLeft(l, x * z + 9); Canvas.SetTop(l, y * z - 9);
            _tela.Children.Add(c); _tela.Children.Add(l);
        }
    }
}
