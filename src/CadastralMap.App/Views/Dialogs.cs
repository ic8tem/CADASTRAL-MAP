using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace CadastralMap.App.Views;

/// <summary>Finestre di messaggio e conferma.</summary>
public static class Dialogs
{
    public static Task<string?> Ask(Window owner, string title, string message, params string[] buttons) =>
        AskOpzioni(owner, title, message, true, null, buttons);

    /// <param name="attiva">false: la finestra si apre senza prendere la tastiera (messaggi non chiesti dall'utente).</param>
    /// <param name="predefinito">pulsante premuto con Invio (nessuno se null).</param>
    public static async Task<string?> AskOpzioni(Window owner, string title, string message, bool attiva, string? predefinito, params string[] buttons)
    {
        var w = new Window
        {
            Title = title,
            Width = 480,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            ShowActivated = attiva,
        };
        string? result = null;
        var panel = new StackPanel { Margin = new Thickness(18), Spacing = 14 };
        // testi lunghi: scorrono, così la finestra sta anche in uno schermo 1366×768
        panel.Children.Add(new ScrollViewer
        {
            MaxHeight = 520,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 14 },
        });
        // i pulsanti vanno a capo se sono tanti
        var row = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (buttons.Length == 0) buttons = new[] { "OK" };
        for (int i = 0; i < buttons.Length; i++)
        {
            var label = buttons[i];
            var b = new Button { Content = label, MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(4, 4, 0, 0) };
            if (i == 0) b.Classes.Add("accent");
            if (label == predefinito) b.IsDefault = true;
            b.Click += (_, _) => { result = label; w.Close(); };
            row.Children.Add(b);
        }
        panel.Children.Add(row);
        w.Content = panel;
        await w.ShowDialog(owner);
        return result;
    }

    /// <summary>
    /// Opzioni da spuntare (con un elenco a tendina facoltativo). Null se annullato; altrimenti lo stato delle caselle
    /// e la voce scelta nell'elenco (-1 se non c'è).
    /// </summary>
    public static async Task<(bool[] Scelte, int Voce)?> Scelte(Window owner, string title, string message,
        IReadOnlyList<(string Testo, bool Spuntata, bool Attiva)> caselle, string? etichettaElenco = null, IReadOnlyList<string>? voci = null, int voce = 0)
    {
        var w = new Window
        {
            Title = title, Width = 500, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        bool ok = false;
        var panel = new StackPanel { Margin = new Thickness(18), Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        var cb = caselle.Select(c => new CheckBox { Content = c.Testo, IsChecked = c.Spuntata && c.Attiva, IsEnabled = c.Attiva }).ToList();
        var elenco = new StackPanel { Spacing = 2 };
        foreach (var c in cb) elenco.Children.Add(c);
        panel.Children.Add(new ScrollViewer { Content = elenco, MaxHeight = 420 });
        ComboBox? combo = null;
        if (voci is { Count: > 0 })
        {
            combo = new ComboBox { ItemsSource = voci, SelectedIndex = Math.Clamp(voce, 0, voci.Count - 1), MinWidth = 260 };
            var riga = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (etichettaElenco != null) riga.Children.Add(new TextBlock { Text = etichettaElenco, VerticalAlignment = VerticalAlignment.Center });
            riga.Children.Add(combo);
            panel.Children.Add(riga);
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6 };
        var bOk = new Button { Content = "OK", MinWidth = 90, IsDefault = true, HorizontalContentAlignment = HorizontalAlignment.Center };
        bOk.Classes.Add("accent");
        var bNo = new Button { Content = "Annulla", MinWidth = 90, IsCancel = true, HorizontalContentAlignment = HorizontalAlignment.Center };
        bOk.Click += (_, _) => { ok = true; w.Close(); };
        bNo.Click += (_, _) => w.Close();
        row.Children.Add(bOk); row.Children.Add(bNo);
        panel.Children.Add(row);
        w.Content = panel;
        await w.ShowDialog(owner);
        if (!ok) return null;
        return (cb.Select(c => c.IsChecked == true).ToArray(), combo?.SelectedIndex ?? -1);
    }

    /// <summary>Chiede un testo (anche su più righe). Null se annullato.</summary>
    public static async Task<string?> Input(Window owner, string title, string message, string iniziale = "", bool multiriga = false)
    {
        var w = new Window
        {
            Title = title, Width = 560, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        string? result = null;
        var panel = new StackPanel { Margin = new Thickness(18), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 13 });
        var box = new TextBox { Text = iniziale, AcceptsReturn = multiriga, TextWrapping = multiriga ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = multiriga ? 110 : 0 };
        panel.Children.Add(box);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        var ok = new Button { Content = "OK", MinWidth = 90, IsDefault = !multiriga };
        ok.Classes.Add("accent");
        var no = new Button { Content = "Annulla", MinWidth = 90, IsCancel = true };
        ok.Click += (_, _) => { result = box.Text ?? ""; w.Close(); };
        no.Click += (_, _) => w.Close();
        row.Children.Add(ok); row.Children.Add(no);
        panel.Children.Add(row);
        w.Content = panel;
        w.Opened += (_, _) => box.Focus();
        await w.ShowDialog(owner);
        return result;
    }

    public static Task Info(Window owner, string title, string message) => Ask(owner, title, message, "OK");

    public static async Task<bool> Confirm(Window owner, string title, string message, string yes = "Continua", string no = "Annulla") =>
        await Ask(owner, title, message, yes, no) == yes;

    /// <summary>Riquadro "in rilievo" sopra la mappa.</summary>
    public static Border Card(Control content, double width) => new()
    {
        Child = content,
        Width = width,
        Background = new SolidColorBrush(Color.FromArgb(0xF5, 0xFF, 0xFF, 0xFF)),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(12),
        BoxShadow = BoxShadows.Parse("0 3 14 0 #55000000"),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)),
        BorderThickness = new Thickness(1),
    };

    public static TextBlock Title(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, FontSize = 15, Margin = new Thickness(0, 0, 0, 2) };
    public static TextBlock Label(string text) => new() { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0x5B, 0x66)) };
}
