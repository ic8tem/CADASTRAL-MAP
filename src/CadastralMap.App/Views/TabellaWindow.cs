using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace CadastralMap.App.Views;

/// <summary>Tabella semplice: clic sull'intestazione per ordinare (numeri come numeri), esportazione in CSV con il punto e virgola.</summary>
public sealed class TabellaWindow : Window
{
    private readonly string[] _intestazione;
    private List<string[]> _righe;
    private readonly Grid _griglia = new();
    private int _colonna = -1;
    private bool _crescente = true;

    public TabellaWindow(string titolo, string nota, string[] intestazione, List<string[]> righe)
    {
        Title = titolo;
        Width = 900; Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _intestazione = intestazione;
        _righe = righe;
        var esporta = new Button { Content = "Esporta CSV…" };
        esporta.Click += async (_, _) => await Esporta();
        var chiudi = new Button { Content = "Chiudi" };
        chiudi.Click += (_, _) => Close();
        var basso = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        basso.Children.Add(esporta); basso.Children.Add(chiudi);
        var dock = new DockPanel { Margin = new Thickness(12) };
        var testa = new TextBlock { Text = nota, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(testa, Dock.Top); DockPanel.SetDock(basso, Dock.Bottom);
        dock.Children.Add(testa); dock.Children.Add(basso);
        dock.Children.Add(new ScrollViewer { Content = _griglia, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 8) });
        Content = dock;
        Riempi();
    }

    private static double? Num(string s)
    {
        var v = s.Replace("m", "").Trim();
        if (v.Contains(',')) v = v.Replace(".", "").Replace(',', '.');
        return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    private void Ordina(int c)
    {
        _crescente = _colonna == c ? !_crescente : true;
        _colonna = c;
        IEnumerable<string[]> o = _righe.All(r => c >= r.Length || r[c].Length == 0 || Num(r[c]) != null)
            ? (_crescente ? _righe.OrderBy(r => c < r.Length ? Num(r[c]) ?? double.MinValue : double.MinValue) : _righe.OrderByDescending(r => c < r.Length ? Num(r[c]) ?? double.MinValue : double.MinValue))
            : (_crescente ? _righe.OrderBy(r => c < r.Length ? r[c] : "", StringComparer.CurrentCulture) : _righe.OrderByDescending(r => c < r.Length ? r[c] : "", StringComparer.CurrentCulture));
        _righe = o.ToList();
        Riempi();
    }

    private void Riempi()
    {
        _griglia.Children.Clear();
        _griglia.ColumnDefinitions.Clear();
        _griglia.RowDefinitions.Clear();
        for (int c = 0; c < _intestazione.Length; c++) _griglia.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        for (int r = 0; r <= _righe.Count; r++) _griglia.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (int c = 0; c < _intestazione.Length; c++)
        {
            int col = c;
            string freccia = _colonna == c ? (_crescente ? " ▲" : " ▼") : "";
            var b = new Button { Content = _intestazione[c] + freccia, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 2, 4), HorizontalAlignment = HorizontalAlignment.Stretch };
            b.Click += (_, _) => Ordina(col);
            Grid.SetColumn(b, c); Grid.SetRow(b, 0);
            _griglia.Children.Add(b);
        }
        for (int r = 0; r < _righe.Count; r++)
            for (int c = 0; c < _intestazione.Length && c < _righe[r].Length; c++)
            {
                var t = new SelectableTextBlock
                {
                    Text = _righe[r][c], Margin = new Thickness(6, 2, 10, 2),
                    HorizontalAlignment = c > 0 && Num(_righe[r][c]) != null ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                };
                Grid.SetColumn(t, c); Grid.SetRow(t, r + 1);
                _griglia.Children.Add(t);
            }
    }

    private async Task Esporta()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Esporta CSV", SuggestedFileName = Title + ".csv", DefaultExtension = "csv",
            FileTypeChoices = new[] { new FilePickerFileType("CSV") { Patterns = new[] { "*.csv" } } },
        });
        var path = file?.TryGetLocalPath();
        if (path == null) return;
        static string Q(string s) => s.Contains(';') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        var righe = new List<string> { string.Join(";", _intestazione.Select(Q)) };
        righe.AddRange(_righe.Select(r => string.Join(";", r.Select(Q))));
        await File.WriteAllLinesAsync(path, righe, new System.Text.UTF8Encoding(true));
    }
}
