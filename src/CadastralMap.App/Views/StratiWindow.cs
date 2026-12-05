using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace CadastralMap.App.Views;

/// <summary>Uno strato della mappa nel pannello dei layer: come leggerne e cambiarne visibilità e opacità (in %).</summary>
public sealed record VoceStrato(
    string Nome, string Nota,
    Func<bool> Visibile, Action<bool> ImpostaVisibile,
    Func<int> Opacita, Action<int> ImpostaOpacita,
    int OpacitaMinima = 10, int OpacitaPredefinita = 100);

/// <summary>
/// Pannello dei layer: per ogni strato una casella (visibile o no) e un cursore di opacità.
/// Finestra non modale: le modifiche si vedono subito sulla mappa e restano nelle impostazioni.
/// </summary>
public sealed class StratiWindow : Window
{
    private readonly List<(VoceStrato Voce, CheckBox Casella, Slider Cursore, TextBlock Valore)> _righe = new();
    private bool _carico;

    public StratiWindow(IReadOnlyList<VoceStrato> voci)
    {
        Title = "Strati della mappa";
        Width = 520; SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var griglia = new Grid { ColumnDefinitions = new ColumnDefinitions("*,170,48"), ColumnSpacing = 10, RowSpacing = 4 };
        int r = 0;
        griglia.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        AggiungiCella(griglia, new TextBlock { Text = "Strato", FontWeight = FontWeight.SemiBold }, r, 0);
        AggiungiCella(griglia, new TextBlock { Text = "Opacità", FontWeight = FontWeight.SemiBold }, r, 1);
        foreach (var v in voci)
        {
            r++;
            griglia.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var casella = new CheckBox { Content = v.Nome, FontSize = 13 };
            if (v.Nota.Length > 0) ToolTip.SetTip(casella, v.Nota);
            var cursore = new Slider { Minimum = v.OpacitaMinima, Maximum = 100, VerticalAlignment = VerticalAlignment.Center };
            var valore = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            casella.IsCheckedChanged += (_, _) =>
            {
                if (_carico) return;
                v.ImpostaVisibile(casella.IsChecked == true);
                cursore.IsEnabled = casella.IsChecked == true;
            };
            cursore.PropertyChanged += (_, e) =>
            {
                if (e.Property != Slider.ValueProperty) return;
                int p = (int)Math.Round(cursore.Value);
                valore.Text = p + "%";
                if (!_carico) v.ImpostaOpacita(p);
            };
            AggiungiCella(griglia, casella, r, 0);
            AggiungiCella(griglia, cursore, r, 1);
            AggiungiCella(griglia, valore, r, 2);
            _righe.Add((v, casella, cursore, valore));
        }

        var tutti = new Button { Content = "Tutti visibili" };
        tutti.Click += (_, _) => { foreach (var x in _righe) x.Casella.IsChecked = true; };
        var ripristina = new Button { Content = "Ripristina" };
        ToolTip.SetTip(ripristina, "Tutti gli strati visibili, con l'opacità di partenza");
        ripristina.Click += (_, _) =>
        {
            foreach (var x in _righe) { x.Casella.IsChecked = true; x.Cursore.Value = x.Voce.OpacitaPredefinita; }
        };
        var chiudi = new Button { Content = "Chiudi", IsCancel = true };
        chiudi.Click += (_, _) => Close();
        var pulsanti = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        pulsanti.Children.Add(tutti); pulsanti.Children.Add(ripristina); pulsanti.Children.Add(chiudi);

        var pannello = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        pannello.Children.Add(new TextBlock
        {
            Text = "Spunta gli strati da vedere sulla mappa e regola la loro opacità. Le scelte valgono per la mappa a video e restano alla riapertura del programma; " +
                   "per il PDF e il DXF contano le caselle del pannello di esportazione.",
            TextWrapping = TextWrapping.Wrap, FontSize = 12,
        });
        pannello.Children.Add(griglia);
        pannello.Children.Add(pulsanti);
        Content = new ScrollViewer { Content = pannello, MaxHeight = 680 };
        Ricarica();
    }

    private static void AggiungiCella(Grid g, Control c, int riga, int colonna)
    {
        Grid.SetRow(c, riga); Grid.SetColumn(c, colonna);
        g.Children.Add(c);
    }

    /// <summary>Rilegge lo stato degli strati (quando cambia da un altro comando del programma).</summary>
    public void Ricarica()
    {
        _carico = true;
        try
        {
            foreach (var (v, casella, cursore, valore) in _righe)
            {
                bool vis = v.Visibile();
                int op = Math.Clamp(v.Opacita(), v.OpacitaMinima, 100);
                casella.IsChecked = vis;
                cursore.Value = op;
                cursore.IsEnabled = vis;
                valore.Text = op + "%";
            }
        }
        finally { _carico = false; }
    }
}
