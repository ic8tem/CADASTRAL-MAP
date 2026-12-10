using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace CadastralMap.App.Views;

/// <summary>
/// Guida del programma: capitoli in Markdown semplice (titoli, paragrafi, elenchi, grassetto, codice) inclusi nel programma,
/// con l'elenco dei capitoli a sinistra e la ricerca di una parola in tutti i capitoli.
/// </summary>
public sealed class GuidaWindow : Window
{
    private sealed record Capitolo(string Titolo, string Testo)
    {
        public override string ToString() => Titolo;
    }

    private readonly List<Capitolo> _capitoli;
    private readonly ListBox _elenco = new();
    private readonly StackPanel _pagina = new() { Spacing = 6, Margin = new Thickness(18, 10, 24, 24), MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ScrollViewer _scorri;
    private readonly TextBox _cerca = new() { Watermark = "Cerca nella guida…" };

    public GuidaWindow(string? capitolo = null)
    {
        Title = "Guida di CADASTRAL-MAP";
        Width = 1050; Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _capitoli = Carica();
        _elenco.ItemsSource = _capitoli;
        _elenco.SelectionChanged += (_, _) => { if (_elenco.SelectedItem is Capitolo c) Mostra(c, _cerca.Text); };
        _cerca.TextChanged += (_, _) => Filtra();
        _scorri = new ScrollViewer { Content = _pagina };
        var sinistra = new DockPanel { Width = 260, Margin = new Thickness(10) };
        DockPanel.SetDock(_cerca, Dock.Top);
        _cerca.Margin = new Thickness(0, 0, 0, 8);
        var bPdf = new Button { Content = "Manuale in PDF…", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 8) };
        ToolTip.SetTip(bPdf, "Tutta la guida in un PDF A4 da stampare o conservare: copertina, indice, capitoli e immagini");
        bPdf.Click += async (_, _) => await EsportaPdf();
        DockPanel.SetDock(bPdf, Dock.Top);
        sinistra.Children.Add(bPdf);
        sinistra.Children.Add(_cerca);
        sinistra.Children.Add(_elenco);
        var tutto = new DockPanel();
        DockPanel.SetDock(sinistra, Dock.Left);
        tutto.Children.Add(sinistra);
        tutto.Children.Add(_scorri);
        Content = tutto;
        var iniziale = _capitoli.FirstOrDefault(c => capitolo != null && c.Titolo.Contains(capitolo, StringComparison.OrdinalIgnoreCase)) ?? _capitoli.FirstOrDefault();
        if (iniziale != null) _elenco.SelectedItem = iniziale;
    }

    private async Task EsportaPdf()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = "Manuale d'uso in PDF", SuggestedFileName = $"CADASTRAL-MAP manuale {AppServices.Version}.pdf", DefaultExtension = "pdf",
            FileTypeChoices = new[] { new Avalonia.Platform.Storage.FilePickerFileType("PDF") { Patterns = new[] { "*.pdf" } } },
        });
        var path = file is null ? null : Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(file);
        if (path == null) return;
        try
        {
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Wait);
            int n = await Task.Run(() => ManualePdf.Crea(path));
            Cursor = Avalonia.Input.Cursor.Default;
            var r = await Dialogs.Ask(this, "Manuale in PDF", $"Manuale salvato: {Path.GetFileName(path)} ({n} pagine).", "Apri", "OK");
            if (r == "Apri") Piattaforma.ApriUrl(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Cursor = Avalonia.Input.Cursor.Default;
            await Dialogs.Info(this, "Manuale in PDF", "Non riuscito: " + ex.Message);
        }
    }

    private static List<Capitolo> Carica()
    {
        var asm = Assembly.GetExecutingAssembly();
        var res = new List<Capitolo>();
        foreach (var nome in asm.GetManifestResourceNames().Where(n => n.StartsWith("guida.", StringComparison.Ordinal) && n.EndsWith(".md", StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal))
        {
            using var s = asm.GetManifestResourceStream(nome)!;
            using var r = new StreamReader(s);
            var testo = r.ReadToEnd().Replace("\r\n", "\n");
            var titolo = testo.Split('\n').FirstOrDefault(l => l.StartsWith("# "))?[2..].Trim() ?? nome;
            res.Add(new Capitolo(titolo, testo));
        }
        if (res.Count == 0) res.Add(new Capitolo("Guida", "# Guida\n\nLa guida non è inclusa in questa copia del programma."));
        return res;
    }

    /// <summary>Con una parola nella ricerca restano solo i capitoli che la contengono.</summary>
    private void Filtra()
    {
        var q = _cerca.Text?.Trim() ?? "";
        var lista = q.Length < 2 ? _capitoli : _capitoli.Where(c => c.Testo.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        var prima = _elenco.SelectedItem as Capitolo;
        _elenco.ItemsSource = lista;
        _elenco.SelectedItem = prima != null && lista.Contains(prima) ? prima : lista.FirstOrDefault();
        if (_elenco.SelectedItem is Capitolo c) Mostra(c, q);
        else { _pagina.Children.Clear(); _pagina.Children.Add(new TextBlock { Text = "Nessun capitolo contiene \"" + q + "\"." }); }
    }

    private void Mostra(Capitolo c, string? evidenzia)
    {
        _pagina.Children.Clear();
        string q = evidenzia?.Trim() ?? "";
        var paragrafo = new List<string>();
        void Chiudi()
        {
            if (paragrafo.Count == 0) return;
            _pagina.Children.Add(Testo(string.Join(" ", paragrafo), 14, FontWeight.Normal, q));
            paragrafo.Clear();
        }
        foreach (var riga0 in c.Testo.Split('\n'))
        {
            var riga = riga0.TrimEnd();
            if (riga.Length == 0) { Chiudi(); continue; }
            var img = Regex.Match(riga.Trim(), @"^!\[([^\]]*)\]\(([^)]+)\)$");
            if (img.Success)
            {
                Chiudi();
                var bmp = Immagine(img.Groups[2].Value);
                if (bmp != null) _pagina.Children.Add(new Image { Source = bmp, MaxWidth = 720, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 6) });
                continue;
            }
            if (riga.StartsWith("# ")) { Chiudi(); var t = Testo(riga[2..], 24, FontWeight.SemiBold, q); t.Margin = new Thickness(0, 0, 0, 6); _pagina.Children.Add(t); continue; }
            if (riga.StartsWith("## ")) { Chiudi(); var t = Testo(riga[3..], 18, FontWeight.SemiBold, q); t.Margin = new Thickness(0, 12, 0, 2); _pagina.Children.Add(t); continue; }
            var el = Regex.Match(riga, @"^(\s*)(-|\d+\.)\s+(.*)$");
            if (el.Success)
            {
                Chiudi();
                string segno = el.Groups[2].Value == "-" ? "•" : el.Groups[2].Value;
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("28,*"), Margin = new Thickness(el.Groups[1].Value.Length * 8, 0, 0, 0) };
                var s = new TextBlock { Text = segno, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 8, 0) };
                var tb = Testo(el.Groups[3].Value, 14, FontWeight.Normal, q);
                Grid.SetColumn(tb, 1);
                g.Children.Add(s); g.Children.Add(tb);
                _pagina.Children.Add(g);
                continue;
            }
            paragrafo.Add(riga.Trim());
        }
        Chiudi();
        _scorri.Offset = new Vector(0, 0);
    }

    private static Avalonia.Media.Imaging.Bitmap? Immagine(string nome)
    {
        var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("guida." + nome);
        if (s == null) return null;
        using (s) return new Avalonia.Media.Imaging.Bitmap(s);
    }

    /// <summary>Testo con **grassetto** e `codice`, e la parola cercata evidenziata.</summary>
    private static SelectableTextBlock Testo(string s, double size, FontWeight peso, string evidenzia)
    {
        var tb = new SelectableTextBlock { FontSize = size, FontWeight = peso, TextWrapping = TextWrapping.Wrap };
        var inl = new InlineCollection();
        foreach (Match m in Regex.Matches(s, @"\*\*(.+?)\*\*|`(.+?)`|[^*`]+|[*`]"))
        {
            if (m.Groups[1].Success) Aggiungi(inl, m.Groups[1].Value, FontWeight.Bold, false, evidenzia);
            else if (m.Groups[2].Success) Aggiungi(inl, m.Groups[2].Value, peso, true, evidenzia);
            else Aggiungi(inl, m.Value, peso, false, evidenzia);
        }
        tb.Inlines = inl;
        return tb;
    }

    private static void Aggiungi(InlineCollection inl, string s, FontWeight peso, bool codice, string evidenzia)
    {
        var parti = evidenzia.Length >= 2 ? Regex.Split(s, "(" + Regex.Escape(evidenzia) + ")", RegexOptions.IgnoreCase) : new[] { s };
        foreach (var p in parti)
        {
            if (p.Length == 0) continue;
            var run = new Run(p) { FontWeight = peso };
            if (codice) { run.FontFamily = new FontFamily("Consolas, Menlo, monospace"); run.Background = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80)); }
            if (evidenzia.Length >= 2 && string.Equals(p, evidenzia, StringComparison.OrdinalIgnoreCase)) run.Background = new SolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xE0, 0x40));
            inl.Add(run);
        }
    }
}
