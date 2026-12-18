using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CadastralMap.Core.Config;
using CadastralMap.Core.Imagery;

namespace CadastralMap.App.Views;

/// <summary>Opzioni: generale, cartiglio, stili di esportazione, SISTER.</summary>
public sealed class OptionsWindow : Window
{
    private AppSettings S => AppServices.Settings;
    private readonly ComboBox _styleSel = new() { Width = 220 };
    private readonly StackPanel _styleRows = new() { Spacing = 6 };
    private readonly StylePreview _preview = new() { Height = 130 };
    private readonly NumericUpDown _passo = new() { Minimum = 0, Maximum = 10000, Increment = 5, FormatString = "0.##", Width = 140 };

    private static readonly string[] Fonts = { "Helvetica", "Times", "Courier" };

    public OptionsWindow()
    {
        Title = "Opzioni – CADASTRAL-MAP";
        Width = 860; Height = 640; MinWidth = 700; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Generale", Content = Scroll(BuildGenerale()) });
        tabs.Items.Add(new TabItem { Header = "Fondi personalizzati", Content = Scroll(BuildFondi()) });
        tabs.Items.Add(new TabItem { Header = "Cartiglio", Content = Scroll(BuildCartiglio()) });
        tabs.Items.Add(new TabItem { Header = "Stili di esportazione", Content = Scroll(BuildStili()) });
        tabs.Items.Add(new TabItem { Header = "SISTER", Content = Scroll(BuildSister()) });
        var close = new Button { Content = "Chiudi", MinWidth = 100, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12) };
        close.Classes.Add("accent");
        close.Click += (_, _) => Close();
        var dock = new DockPanel();
        DockPanel.SetDock(close, Dock.Bottom);
        dock.Children.Add(close);
        dock.Children.Add(tabs);
        Content = dock;
        Closing += (_, _) => S.Save();
    }

    private static ScrollViewer Scroll(Control c) => new() { Content = new Border { Padding = new Thickness(16), Child = c } };

    private static TextBlock H(string t) => new() { Text = t, FontWeight = FontWeight.SemiBold, FontSize = 14, Margin = new Thickness(0, 10, 0, 2) };
    private static TextBlock Note(string t) => new() { Text = t, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0x5B, 0x66)) };

    // ------------------------------------------------------------------ Generale

    private Control BuildGenerale()
    {
        var p = new StackPanel { Spacing = 6 };
        p.Children.Add(H("Aggiornamenti"));
        var agg = new CheckBox { Content = "Controlla all'avvio se c'è una versione nuova (su GitHub)", IsChecked = S.ControllaAggiornamenti };
        agg.IsCheckedChanged += (_, _) => S.ControllaAggiornamenti = agg.IsChecked == true;
        var ora = new Button { Content = "Controlla ora" };
        var aggStato = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Text = $"Versione installata: {AppServices.Version}" };
        ora.Click += async (_, _) => await AggiornamentiUi.ControllaAsync(this, true, t => aggStato.Text = t,
            () => { Close(); (Owner as Window)?.Close(); });
        var ra = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        ra.Children.Add(ora); ra.Children.Add(aggStato);
        var daSolo = new CheckBox { Content = "Scarica e installa gli aggiornamenti da solo, alla chiusura del programma (Windows, programma installato)", IsChecked = S.AggiornaDaSolo,
                                    IsEnabled = Aggiornamenti.Installato };
        daSolo.IsCheckedChanged += (_, _) => S.AggiornaDaSolo = daSolo.IsChecked == true;
        p.Children.Add(agg); p.Children.Add(daSolo); p.Children.Add(ra);
        p.Children.Add(Note(Aggiornamenti.Installato
            ? "La versione nuova si scarica mentre lavori e si installa quando chiudi CADASTRAL-MAP: Windows chiede solo la conferma dell'amministratore. Le impostazioni, gli archivi e i CXF restano."
            : "Con la copia portatile, su macOS e su Linux il programma avvisa della versione nuova e la scarica; l'installazione la completi tu."));

        p.Children.Add(H("Foto Esri World Imagery"));
        p.Children.Add(Note("Serve una chiave API gratuita di ArcGIS Location Platform (2 milioni di riquadri al mese gratis, pagamento a consumo disattivato in partenza). La chiave è salvata nel tuo profilo utente (su Windows cifrata)."));
        var key = new TextBox { PasswordChar = '•', Width = 420, Text = AppServices.EsriKey ?? "", Watermark = "Incolla qui la chiave API" };
        key.LostFocus += (_, _) => AppServices.EsriKey = key.Text;
        var show = new CheckBox { Content = "Mostra" };
        show.IsCheckedChanged += (_, _) => key.PasswordChar = show.IsChecked == true ? '\0' : '•';
        var link = new Button { Content = "Crea la chiave su location.arcgis.com" };
        link.Click += (_, _) => OpenUrl("https://location.arcgis.com/");
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(key); row.Children.Add(show);
        p.Children.Add(row);
        p.Children.Add(link);

        p.Children.Add(H("Cache"));
        var cacheOn = new CheckBox { Content = "Conserva su disco particelle, fogli e riquadri già scaricati", IsChecked = S.CacheAttiva };
        cacheOn.IsCheckedChanged += (_, _) => S.CacheAttiva = cacheOn.IsChecked == true;
        var days = new NumericUpDown { Minimum = 1, Maximum = 365, Increment = 1, Value = S.CacheGiorni, FormatString = "0", Width = 140 };
        days.ValueChanged += (_, _) => S.CacheGiorni = (int)(days.Value ?? 7);
        var size = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
        void UpdSize() => size.Text = $"Occupazione attuale: {AppServices.Cache.SizeBytes() / 1048576.0:0.0} MB";
        UpdSize();
        var clear = new Button { Content = "Svuota cache" };
        clear.Click += (_, _) => { AppServices.Cache.Clear(); UpdSize(); };
        var r2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        r2.Children.Add(new TextBlock { Text = "Durata (giorni):", VerticalAlignment = VerticalAlignment.Center });
        r2.Children.Add(days); r2.Children.Add(clear); r2.Children.Add(size);
        p.Children.Add(cacheOn); p.Children.Add(r2);
        p.Children.Add(Note("Le foto Esri non vengono mai salvate su disco, come richiedono le condizioni d'uso Esri."));

        p.Children.Add(H("Grigliato IGM per Gauss-Boaga"));
        p.Children.Add(Note("Senza grigliato la conversione Roma40 usa i 7 parametri ufficiali (precisione 1–3 m). Con un grigliato NTv2 (.gsb) Roma40 → ETRS89 la precisione diventa centimetrica."));
        var gridPath = new TextBlock { Text = string.IsNullOrEmpty(S.GrigliatoRoma40) ? "Nessun grigliato caricato" : S.GrigliatoRoma40, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var load = new Button { Content = "Carica grigliato…" };
        load.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Grigliato NTv2 Roma40",
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("Grigliato NTv2") { Patterns = new[] { "*.gsb" } } },
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (path == null) return;
            try
            {
                Core.Geo.Ntv2Grid.Load(path);
                S.GrigliatoRoma40 = path;
                gridPath.Text = path;
            }
            catch (Exception ex) { await Dialogs.Info(this, "Grigliato non valido", ex.Message); }
        };
        var remove = new Button { Content = "Rimuovi" };
        remove.Click += (_, _) => { S.GrigliatoRoma40 = null; gridPath.Text = "Nessun grigliato caricato"; };
        var r3 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        r3.Children.Add(load); r3.Children.Add(remove);
        p.Children.Add(gridPath); p.Children.Add(r3);

        var pref = new CheckBox { Content = "Usa per prima la copia del comune sul computer, senza aspettare l'Agenzia (se il comune è salvato)", IsChecked = S.PreferisciCopiaOffline };
        pref.IsCheckedChanged += (_, _) => S.PreferisciCopiaOffline = pref.IsChecked == true;
        p.Children.Add(pref);
        p.Children.Add(Note("Vale per particelle e fogli (ricerca, clic sulla mappa, CXF, frazionamento); la mappa a video resta quella online. La copia si fa da \"Copia sul computer…\": rifalla ogni tanto per avere le ultime variazioni."));

        p.Children.Add(H("Cartografia catastale a video"));
        var op = new Slider { Minimum = 0, Maximum = 100, Value = S.OpacitaCatastoPercento, Width = 260 };
        op.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) S.OpacitaCatastoPercento = (int)op.Value; };
        var r4 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        r4.Children.Add(new TextBlock { Text = "Opacità:", VerticalAlignment = VerticalAlignment.Center }); r4.Children.Add(op);
        p.Children.Add(r4);
        var fill = new CheckBox { Content = "Mostra la foto dentro le particelle (toglie il riempimento crema)", IsChecked = S.FotoSottoParticelle };
        fill.IsCheckedChanged += (_, _) => S.FotoSottoParticelle = fill.IsChecked == true;
        p.Children.Add(fill);

        p.Children.Add(H("Dimensione dell'interfaccia"));
        var scale = new[] { 0.0, 0.9, 1.0, 1.1, 1.25, 1.5 };
        var cbScala = new ComboBox { Width = 220, ItemsSource = new[] { "Come Windows", "90%", "100%", "110%", "125%", "150%" },
                                     SelectedIndex = Math.Max(0, Array.IndexOf(scale, S.ScalaInterfaccia)) };
        cbScala.SelectionChanged += (_, _) => { if (cbScala.SelectedIndex >= 0) S.ScalaInterfaccia = scale[cbScala.SelectedIndex]; };
        p.Children.Add(cbScala);
        p.Children.Add(Note("Caratteri, pulsanti e pannelli più piccoli o più grandi. Vale dal prossimo avvio del programma e sostituisce la scala impostata in Windows."));
        var taf = new CheckBox { Content = "Riscarica da sola ogni mese la TAF dei fiduciali delle province già scaricate", IsChecked = S.TafAutomatica };
        taf.IsCheckedChanged += (_, _) => S.TafAutomatica = taf.IsChecked == true;
        p.Children.Add(taf);

        p.Children.Add(H("Scala a video"));
        var pix = new NumericUpDown { Minimum = 0.10m, Maximum = 0.60m, Increment = 0.005m, Value = (decimal)S.PixelSchermoMm, FormatString = "0.000", Width = 120 };
        pix.ValueChanged += (_, _) => { if (pix.Value is decimal d) S.PixelSchermoMm = (double)d; };
        var r6 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        r6.Children.Add(new TextBlock { Text = "Pixel dello schermo (mm):", VerticalAlignment = VerticalAlignment.Center }); r6.Children.Add(pix);
        p.Children.Add(r6);
        p.Children.Add(Note("0,28 mm è il valore standard. Per tararlo: imposta la scala a video (clic sulla scala nella barra in basso), misura con un righello una distanza nota sullo schermo e correggi qui finché coincide."));

        p.Children.Add(H("Punti fiduciali sulla mappa"));
        var forme = new[] { "triangolo", "cerchio", "rombo", "quadrato" };
        var forma = new ComboBox { Width = 160, ItemsSource = forme.Select(f => char.ToUpper(f[0]) + f[1..]).ToList(), SelectedIndex = Math.Max(0, Array.IndexOf(forme, S.SimboloFiduciale)) };
        forma.SelectionChanged += (_, _) => { if (forma.SelectedIndex >= 0) S.SimboloFiduciale = forme[forma.SelectedIndex]; };
        var dim = new Slider { Minimum = 0.5, Maximum = 3, Value = Math.Clamp(S.DimensioneFiduciale, 0.5, 3), Width = 200, TickFrequency = 0.25, IsSnapToTickEnabled = true };
        var dimTxt = new TextBlock { Text = $"{S.DimensioneFiduciale:0.00}×", VerticalAlignment = VerticalAlignment.Center, Width = 50 };
        dim.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) { S.DimensioneFiduciale = dim.Value; dimTxt.Text = $"{dim.Value:0.00}×"; } };
        var r5 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        r5.Children.Add(new TextBlock { Text = "Simbolo:", VerticalAlignment = VerticalAlignment.Center }); r5.Children.Add(forma);
        r5.Children.Add(new TextBlock { Text = "Dimensione:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) }); r5.Children.Add(dim); r5.Children.Add(dimTxt);
        p.Children.Add(r5);
        p.Children.Add(Note("Rosso per i fiduciali dei CXF, arancio per quelli della TAF. Le etichette compaiono sotto 1:4.000."));
        return p;
    }

    // ------------------------------------------------------------------ Cartiglio

    private Control BuildCartiglio()
    {
        var p = new StackPanel { Spacing = 8 };
        var on = new CheckBox { Content = "Includi il cartiglio nelle esportazioni", IsChecked = S.CartiglioAttivo };
        on.IsCheckedChanged += (_, _) => S.CartiglioAttivo = on.IsChecked == true;
        p.Children.Add(on);
        p.Children.Add(H("Redatto da (facoltativo)"));
        var who = new TextBox { Text = S.RedattoDa, Width = 420, Watermark = "Nome e cognome – lascia vuoto per non stamparlo" };
        who.TextChanged += (_, _) => S.RedattoDa = who.Text ?? "";
        p.Children.Add(who);
        p.Children.Add(H("Intestazione (studio, tecnico, albo – una o più righe)"));
        var inte = new TextBox { Text = S.CartiglioIntestazione, Width = 420, Height = 70, AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        inte.TextChanged += (_, _) => S.CartiglioIntestazione = inte.Text ?? "";
        p.Children.Add(inte);
        TextBox Campo(string valore, string segnaposto, Action<string> salva)
        {
            var t = new TextBox { Text = valore, Width = 420, Watermark = segnaposto };
            t.TextChanged += (_, _) => salva(t.Text ?? "");
            return t;
        }
        p.Children.Add(H("Committente, pratica e note (restano finché non li cambi)"));
        p.Children.Add(Campo(S.CartiglioCommittente, "Committente – vuoto per non stamparlo", v => S.CartiglioCommittente = v));
        p.Children.Add(Campo(S.CartiglioPratica, "Numero o nome della pratica", v => S.CartiglioPratica = v));
        p.Children.Add(Campo(S.CartiglioNote, "Note", v => S.CartiglioNote = v));
        var leg = new CheckBox { Content = "Legenda degli elementi presenti nella tavola", IsChecked = S.CartiglioLegenda };
        leg.IsCheckedChanged += (_, _) => S.CartiglioLegenda = leg.IsChecked == true;
        p.Children.Add(leg);
        p.Children.Add(H("Posizione"));
        var corner = new ComboBox { Width = 220 };
        foreach (var t in new[] { "In basso a destra", "In basso a sinistra", "In alto a destra", "In alto a sinistra" }) corner.Items.Add(t);
        corner.SelectedIndex = (int)S.AngoloCartiglio;
        corner.SelectionChanged += (_, _) => { if (corner.SelectedIndex >= 0) S.AngoloCartiglio = (AngoloCartiglio)corner.SelectedIndex; };
        p.Children.Add(corner);
        var semi = new CheckBox { Content = "Fondo del cartiglio semitrasparente", IsChecked = S.CartiglioSemitrasparente };
        semi.IsCheckedChanged += (_, _) => S.CartiglioSemitrasparente = semi.IsChecked == true;
        p.Children.Add(semi);
        p.Children.Add(Note("Il cartiglio sta dentro la mappa e non cambia la misura del foglio. Le attribuzioni obbligatorie (Agenzia delle Entrate e fonte della foto) restano sempre stampate in basso, anche con il cartiglio spento."));
        return p;
    }

    // ------------------------------------------------------------------ Stili

    private Control BuildStili()
    {
        var p = new StackPanel { Spacing = 8 };
        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var dup = new Button { Content = "Duplica" };
        var del = new Button { Content = "Elimina" };
        var reset = new Button { Content = "Ripristina predefiniti" };
        top.Children.Add(new TextBlock { Text = "Insieme di stili:", VerticalAlignment = VerticalAlignment.Center });
        top.Children.Add(_styleSel); top.Children.Add(dup); top.Children.Add(del); top.Children.Add(reset);
        p.Children.Add(top);
        RefreshStyleList();
        _styleSel.SelectionChanged += (_, _) =>
        {
            if (_styleSel.SelectedItem is string name && name != S.StileAttivo) { S.StileAttivo = name; BuildStyleRows(); }
        };
        dup.Click += async (_, _) =>
        {
            string baseName = S.Stile.Nome, name = baseName + " (copia)";
            int i = 2;
            while (S.Stili.Any(s => s.Nome == name)) name = $"{baseName} ({i++})";
            S.Stili.Add(S.Stile.Clone(name));
            S.StileAttivo = name;
            RefreshStyleList(); BuildStyleRows();
            await Task.CompletedTask;
        };
        del.Click += async (_, _) =>
        {
            if (S.Stili.Count <= 1) { await Dialogs.Info(this, "Stili", "Deve restare almeno un insieme di stili."); return; }
            S.Stili.Remove(S.Stile);
            S.StileAttivo = S.Stili[0].Nome;
            RefreshStyleList(); BuildStyleRows();
        };
        reset.Click += async (_, _) =>
        {
            if (!await Dialogs.Confirm(this, "Ripristina", $"Riportare \"{S.Stile.Nome}\" ai valori predefiniti?", "Ripristina", "Annulla")) return;
            var nome = S.Stile.Nome;
            var idx = S.Stili.IndexOf(S.Stile);
            var fresh = nome == "Bianco e nero" ? StyleSet.BiancoNero() : StyleSet.Predefinito();
            fresh.Nome = nome;
            S.Stili[idx] = fresh;
            BuildStyleRows();
        };

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("130,170,90,120,110,90,90") };
        string[] cols = { "Livello", "Colore", "Spessore mm", "Linea", "Font", "Testo mm", "Trasp. %" };
        for (int i = 0; i < cols.Length; i++)
        {
            var t = new TextBlock { Text = cols[i], FontWeight = FontWeight.SemiBold, FontSize = 12 };
            Grid.SetColumn(t, i); header.Children.Add(t);
        }
        p.Children.Add(header);
        p.Children.Add(_styleRows);
        var passoRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        passoRow.Children.Add(new TextBlock { Text = "Passo delle crocette (m, 0 = automatico):", VerticalAlignment = VerticalAlignment.Center });
        passoRow.Children.Add(_passo);
        _passo.ValueChanged += (_, _) => { S.Stile.PassoCrocetteM = (double)(_passo.Value ?? 0); };
        p.Children.Add(passoRow);
        p.Children.Add(H("Anteprima"));
        p.Children.Add(new Border { Child = _preview, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1) });
        p.Children.Add(Note("Gli stessi stili valgono per PDF e DXF. Nel DXF l'altezza dei testi è convertita in metri reali secondo la scala, così in stampa esce della stessa misura; i colori diventano colori RGB di AutoCAD (colori standard per AutoCAD 2000)."));
        BuildStyleRows();
        return p;
    }

    private void RefreshStyleList()
    {
        _styleSel.Items.Clear();
        foreach (var s in S.Stili) _styleSel.Items.Add(s.Nome);
        _styleSel.SelectedItem = S.Stile.Nome;
    }

    private void BuildStyleRows()
    {
        _styleRows.Children.Clear();
        var st = S.Stile;
        _passo.Value = (decimal)st.PassoCrocetteM;
        void Row(string name, LayerStyle ls, bool line, bool text, bool transp)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("130,170,90,120,110,90,90") };
            g.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            var swatch = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(3), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
            var hex = new TextBox { Text = ls.Colore, Width = 100 };
            void UpdSwatch() { try { swatch.Background = new SolidColorBrush(Color.Parse(hex.Text ?? "#000000")); } catch { } }
            UpdSwatch();
            hex.TextChanged += (_, _) =>
            {
                try { Color.Parse(hex.Text ?? ""); ls.Colore = hex.Text!.Trim(); UpdSwatch(); _preview.InvalidateVisual(); } catch { }
            };
            var colPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            colPanel.Children.Add(swatch); colPanel.Children.Add(hex);
            if (name is "Fondo" or "Vestizioni") colPanel.IsVisible = false;
            Grid.SetColumn(colPanel, 1); g.Children.Add(colPanel);
            if (line)
            {
                var w = new NumericUpDown { Minimum = 0.05m, Maximum = 5m, Increment = 0.05m, Value = (decimal)ls.SpessoreMm, FormatString = "0.00", Width = 85 };
                w.ValueChanged += (_, _) => { ls.SpessoreMm = (double)(w.Value ?? 0.13m); _preview.InvalidateVisual(); };
                Grid.SetColumn(w, 2); g.Children.Add(w);
                var lt = new ComboBox { Width = 115 };
                lt.Items.Add("Continua"); lt.Items.Add("Tratteggiata");
                lt.SelectedIndex = (int)ls.Linea;
                lt.SelectionChanged += (_, _) => { ls.Linea = (TipoLinea)Math.Max(0, lt.SelectedIndex); _preview.InvalidateVisual(); };
                Grid.SetColumn(lt, 3); g.Children.Add(lt);
            }
            if (text)
            {
                var f = new ComboBox { Width = 105 };
                foreach (var fn in Fonts) f.Items.Add(fn);
                f.SelectedIndex = Math.Max(0, Array.IndexOf(Fonts, ls.Font.StartsWith("Times") ? "Times" : ls.Font.StartsWith("Courier") ? "Courier" : "Helvetica"));
                f.SelectionChanged += (_, _) => { if (f.SelectedItem is string s) ls.Font = s; _preview.InvalidateVisual(); };
                Grid.SetColumn(f, 4); g.Children.Add(f);
                var h = new NumericUpDown { Minimum = 0.5m, Maximum = 20m, Increment = 0.1m, Value = (decimal)ls.AltezzaTestoMm, FormatString = "0.0", Width = 85 };
                h.ValueChanged += (_, _) => { ls.AltezzaTestoMm = (double)(h.Value ?? 2m); _preview.InvalidateVisual(); };
                Grid.SetColumn(h, 5); g.Children.Add(h);
            }
            if (transp)
            {
                var tr = new NumericUpDown { Minimum = 0, Maximum = 95, Increment = 5, Value = ls.TrasparenzaPercento, FormatString = "0", Width = 85 };
                tr.ValueChanged += (_, _) => { ls.TrasparenzaPercento = (int)(tr.Value ?? 0); _preview.InvalidateVisual(); };
                Grid.SetColumn(tr, 6); g.Children.Add(tr);
            }
            _styleRows.Children.Add(g);
        }
        Row("Particelle", st.Particelle, true, false, false);
        Row("Foglio", st.Foglio, true, false, false);
        Row("Selezione", st.Selezione, true, false, true);
        Row("Numeri", st.Numeri, false, true, false);
        Row("Cartiglio", st.Cartiglio, true, true, false);
        Row("Crocette", st.Crocette, true, true, false);
        Row("Vestizioni", st.Vestizioni, false, false, true);
        Row("Fondo", st.Fondo, false, false, true);
        _preview.Stili = st;
        _preview.InvalidateVisual();
    }

    // ------------------------------------------------------------------ SISTER

    private Control BuildSister()
    {
        var p = new StackPanel { Spacing = 8 };
        if (!Piattaforma.Windows)
        {
            p.Children.Add(Note("Su macOS e Linux il portale SISTER si apre nel browser predefinito: il login lo fai con SPID o CIE e i dati dell'immobile vanno inseriti a mano (il programma li copia negli appunti)."));
            return p;
        }
        p.Children.Add(Note("Il modulo SISTER è facoltativo: apre il portale dell'Agenzia delle Entrate in una finestra del programma. Il login lo fai tu con SPID o CIE; il programma non vede e non salva le tue credenziali."));
        var keep = new CheckBox { Content = "Tieni aperta la sessione tra una visura e l'altra (finché il programma resta acceso)", IsChecked = S.SisterTieniSessione };
        keep.IsCheckedChanged += (_, _) => S.SisterTieniSessione = keep.IsChecked == true;
        p.Children.Add(keep);
        var status = new TextBlock { FontSize = 12 };
        var check = new Button { Content = "Controlla il componente WebView2" };
        check.Click += (_, _) =>
        {
            var v = Sister.WebView2Check.Version();
            status.Text = v != null ? $"WebView2 presente e funzionante (versione {v})." : "WebView2 non trovato o danneggiato: usa \"Ripara WebView2\".";
        };
        var repair = new Button { Content = "Ripara WebView2" };
        repair.Click += async (_, _) =>
        {
            status.Text = "Riparazione in corso…";
            var ok = await Task.Run(Sister.WebView2Check.Repair);
            status.Text = ok ? "WebView2 riparato." : "Riparazione non riuscita: apri Impostazioni → App → \"Microsoft Edge WebView2 Runtime\" → Modifica → Ripristina.";
            if (!ok) Sister.WebView2Check.OpenAppsSettings();
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(check); row.Children.Add(repair);
        p.Children.Add(row);
        p.Children.Add(status);
        return p;
    }

    // ------------------------------------------------------------------ Fondi personalizzati

    private readonly StackPanel _fontiList = new() { Spacing = 4 };
    private readonly StackPanel _importList = new() { Spacing = 2 };

    private Control BuildFondi()
    {
        var p = new StackPanel { Spacing = 6 };
        p.Children.Add(H("Fondi aggiunti"));
        p.Children.Add(Note("Google Satellite è già nell'elenco dei fondi, non serve aggiungerlo. I fondi aggiunti qui compaiono nell'elenco dei fondi (in alto a sinistra e nella barra in basso) con la stella ★. La scelta automatica non li usa: vanno selezionati a mano."));
        p.Children.Add(_fontiList);
        RefreshFonti();

        p.Children.Add(H("Importa da un progetto QGIS"));
        p.Children.Add(Note("Legge i livelli XYZ e WMS del progetto .qgs/.qgz; i servizi dell'Agenzia delle Entrate e i WMTS sono esclusi."));
        var imp = new Button { Content = "Apri progetto QGIS…" };
        imp.Click += async (_, _) => await ImportaQgis();
        p.Children.Add(imp);
        p.Children.Add(_importList);

        p.Children.Add(H("Aggiungi a mano"));
        var nome = new TextBox { Width = 420, Watermark = "Nome del fondo" };
        var tipo = new ComboBox { Width = 200, ItemsSource = new[] { "XYZ (riquadri {x} {y} {z})", "WMS" }, SelectedIndex = 0 };
        var url = new TextBox { Width = 620, Watermark = "https://…/{z}/{x}/{y}  oppure URL base del WMS" };
        var layer = new TextBox { Width = 300, Watermark = "Layer WMS (solo per WMS)" };
        var foto = new CheckBox { Content = "È una foto aerea (non una mappa)", IsChecked = true };
        var add = new Button { Content = "Aggiungi" };
        add.Click += async (_, _) =>
        {
            var f = new FonteUtente
            {
                Nome = string.IsNullOrWhiteSpace(nome.Text) ? "Fondo personalizzato" : nome.Text.Trim(),
                Tipo = tipo.SelectedIndex == 1 ? SourceKind.Wms : SourceKind.Xyz,
                Url = (url.Text ?? "").Trim(),
                Layer = string.IsNullOrWhiteSpace(layer.Text) ? null : layer.Text.Trim(),
                Foto = foto.IsChecked == true,
            };
            string? err = f.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? null : "L'indirizzo deve iniziare con http:// o https://.";
            if (err == null && f.Tipo == SourceKind.Xyz && !(f.Url.Contains("{x}") && f.Url.Contains("{y}") && f.Url.Contains("{z}")))
                err = "Per un XYZ l'indirizzo deve contenere {x}, {y} e {z}.";
            if (err == null && f.Tipo == SourceKind.Wms && f.Layer == null) err = "Per un WMS indica il layer.";
            if (err != null) { await Dialogs.Info(this, "Fondo non valido", err); return; }
            if (!await AvvisoGoogle(new[] { f })) return;
            S.FontiPersonalizzate.Add(f);
            S.Save();
            RefreshFonti();
            nome.Text = url.Text = layer.Text = "";
        };
        var r1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        r1.Children.Add(nome); r1.Children.Add(tipo);
        var r2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        r2.Children.Add(layer); r2.Children.Add(foto); r2.Children.Add(add);
        p.Children.Add(r1); p.Children.Add(url); p.Children.Add(r2);
        return p;
    }

    private void RefreshFonti()
    {
        _fontiList.Children.Clear();
        if (S.FontiPersonalizzate.Count == 0)
        {
            _fontiList.Children.Add(new TextBlock { Text = "Nessun fondo aggiunto.", FontSize = 12 });
            return;
        }
        foreach (var f in S.FontiPersonalizzate.ToList())
        {
            var row = new DockPanel();
            var del = new Button { Content = "Rimuovi", Margin = new Thickness(8, 0, 0, 0) };
            del.Click += (_, _) => { S.FontiPersonalizzate.Remove(f); S.Save(); RefreshFonti(); };
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);
            row.Children.Add(new TextBlock
            {
                Text = $"★ {f.Nome}  ({(f.Tipo == SourceKind.Xyz ? "XYZ" : "WMS " + f.Layer)}{(f.Foto ? ", foto" : ", mappa")})",
                VerticalAlignment = VerticalAlignment.Center, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            ToolTip.SetTip(row, f.Url);
            _fontiList.Children.Add(row);
        }
    }

    private async Task ImportaQgis()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Progetto QGIS",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Progetto QGIS") { Patterns = new[] { "*.qgs", "*.qgz" } } },
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path == null) return;
        List<QgisImport.Livello> livelli;
        try
        {
            string xml;
            if (path.EndsWith(".qgz", StringComparison.OrdinalIgnoreCase))
            {
                using var zip = System.IO.Compression.ZipFile.OpenRead(path);
                var e = zip.Entries.FirstOrDefault(x => x.FullName.EndsWith(".qgs", StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidDataException("Il file .qgz non contiene un progetto .qgs.");
                using var r = new StreamReader(e.Open());
                xml = await r.ReadToEndAsync();
            }
            else xml = await File.ReadAllTextAsync(path);
            livelli = QgisImport.Leggi(xml);
        }
        catch (Exception ex) { await Dialogs.Info(this, "Progetto non leggibile", ex.Message); return; }

        _importList.Children.Clear();
        var esistenti = new HashSet<string>(S.FontiPersonalizzate.Select(f => f.Url + "|" + f.Layer)
            .Concat(ImagerySources.Predefinite.Select(f => f.Url + "|")), StringComparer.OrdinalIgnoreCase);
        livelli = livelli.Where(l => !esistenti.Contains(l.Fonte.Url + "|" + l.Fonte.Layer)).ToList();
        if (livelli.Count == 0)
        {
            _importList.Children.Add(new TextBlock { Text = "Nessun nuovo livello XYZ o WMS utilizzabile nel progetto.", FontSize = 12 });
            return;
        }
        var checks = new List<(CheckBox Box, FonteUtente Fonte)>();
        foreach (var l in livelli.OrderByDescending(l => l.Fonte.Foto).ThenBy(l => l.Fonte.Nome))
        {
            var cb = new CheckBox { Content = $"{l.Fonte.Nome}   [{l.Descrizione}]", IsChecked = l.Fonte.Foto, FontSize = 12 };
            checks.Add((cb, l.Fonte));
            _importList.Children.Add(cb);
        }
        var ok = new Button { Content = "Aggiungi i livelli selezionati", Margin = new Thickness(0, 4, 0, 0) };
        ok.Click += async (_, _) =>
        {
            var scelti = checks.Where(c => c.Box.IsChecked == true).Select(c => c.Fonte).ToList();
            if (scelti.Count == 0) return;
            if (!await AvvisoGoogle(scelti)) return;
            S.FontiPersonalizzate.AddRange(scelti);
            S.Save();
            _importList.Children.Clear();
            _importList.Children.Add(new TextBlock { Text = $"Aggiunti {scelti.Count} fondi.", FontSize = 12 });
            RefreshFonti();
        };
        _importList.Children.Add(ok);
    }

    /// <summary>Avviso sulle condizioni d'uso per i riquadri Google presi senza chiave.</summary>
    private async Task<bool> AvvisoGoogle(IEnumerable<FonteUtente> fonti)
    {
        if (!fonti.Any(f => QgisImport.IsGoogle(f.Url))) return true;
        return await Dialogs.Confirm(this, "Riquadri Google",
            "L'indirizzo mt1.google.com/vt/… funziona senza chiave, ma Google non ne consente l'uso fuori dalle sue app: " +
            "può smettere di funzionare o essere bloccato in qualsiasi momento, e la responsabilità dell'uso è tua. " +
            "Nei PDF e nei DXF la foto riporterà l'attribuzione \"Immagini © Google\".",
            "Aggiungi comunque", "Annulla");
    }

    private static void OpenUrl(string url)
    {
        Piattaforma.ApriUrl(url);
    }
}

/// <summary>Anteprima degli stili: alcune particelle, il foglio, la selezione e i testi.</summary>
internal sealed class StylePreview : Control
{
    public StyleSet? Stili { get; set; }

    public override void Render(DrawingContext ctx)
    {
        var st = Stili;
        if (st == null) return;
        double w = Bounds.Width, h = Bounds.Height;
        ctx.FillRectangle(Brushes.White, new Rect(0, 0, w, h));
        const double pxPerMm = 3.78;
        IBrush B(string hex, int alpha = 255) { try { var c = Color.Parse(hex); return new SolidColorBrush(Color.FromArgb((byte)alpha, c.R, c.G, c.B)); } catch { return Brushes.Black; } }
        Pen P(LayerStyle s) => new(B(s.Colore), Math.Max(0.5, s.SpessoreMm * pxPerMm)) { DashStyle = s.Linea == TipoLinea.Tratteggiata ? new DashStyle(new double[] { 3 / Math.Max(0.1, s.SpessoreMm), 1.5 / Math.Max(0.1, s.SpessoreMm) }, 0) : null };
        var sel = new Rect(150, 25, 120, 70);
        ctx.DrawRectangle(B(st.Selezione.Colore, (int)(255 * (1 - st.Selezione.TrasparenzaPercento / 100.0))), P(st.Selezione), sel);
        var pp = P(st.Particelle);
        for (int i = 0; i < 6; i++) ctx.DrawLine(pp, new Point(20 + i * 70, 10), new Point(40 + i * 70, h - 10));
        ctx.DrawLine(pp, new Point(10, 60), new Point(w - 10, 55));
        ctx.DrawRectangle(null, P(st.Foglio), new Rect(10, 8, w - 20, h - 16));
        var tf = new Typeface(st.Numeri.Font.StartsWith("Times") ? "Times New Roman" : st.Numeri.Font.StartsWith("Courier") ? "Courier New" : "Arial");
        var num = new FormattedText("1234", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, st.Numeri.AltezzaTestoMm * pxPerMm / 0.72, B(st.Numeri.Colore));
        ctx.DrawText(num, new Point(60, 30));
        var cp = P(st.Crocette);
        ctx.DrawLine(cp, new Point(w - 60, 100), new Point(w - 40, 100));
        ctx.DrawLine(cp, new Point(w - 50, 90), new Point(w - 50, 110));
        var cart = new FormattedText("Cartiglio – Scala 1:500", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, st.Cartiglio.AltezzaTestoMm * pxPerMm / 0.72, B(st.Cartiglio.Colore));
        var cr = new Rect(w - cart.Width - 30, h - cart.Height - 22, cart.Width + 12, cart.Height + 8);
        ctx.DrawRectangle(Brushes.White, P(st.Cartiglio), cr);
        ctx.DrawText(cart, new Point(cr.X + 6, cr.Y + 4));
    }
}
