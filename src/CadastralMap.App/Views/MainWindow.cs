using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CadastralMap.App.Export;
using CadastralMap.App.Map;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Config;
using CadastralMap.Core.Export;
using CadastralMap.Core.Geo;
using CadastralMap.Core.Imagery;

namespace CadastralMap.App.Views;

/// <summary>Particella nell'elenco della selezione.</summary>
public sealed class SelItem
{
    public required CadFeature F { get; init; }
    public double AreaM2 { get; init; }
    public override string ToString()
    {
        var nome = AppServices.Comuni.ByCode(F.Ref?.CodiceComune ?? "")?.Nome ?? F.AdministrativeUnit;
        string sez = F.Ref?.Sezione is { Length: > 0 } s ? $"Sez. {s} " : "";
        return $"{nome} – {sez}Fg. {F.Ref?.FoglioLabel} part. {F.Label}  ({AreaM2.ToString("N0", CultureInfo.CurrentCulture)} m²)";
    }
}

public sealed class MainWindow : Window
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private AppSettings S => AppServices.Settings;

    private readonly MapControl _map = new();
    private readonly ObservableCollection<SelItem> _sel = new();

    // ricerca
    private readonly AutoCompleteBox _comuneBox = new() { Watermark = "Comune (es. Capri)", FilterMode = AutoCompleteFilterMode.None, MinimumPrefixLength = 2, MaxDropDownHeight = 320 };
    private readonly ComboBox _sezioneBox = new() { PlaceholderText = "Sez.", Width = 70, IsVisible = false };
    private readonly AutoCompleteBox _foglioBox = new() { Watermark = "Foglio", FilterMode = AutoCompleteFilterMode.StartsWith, MinimumPrefixLength = 0, MaxDropDownHeight = 260 };
    private readonly TextBox _partBox = new() { Watermark = "Particella" };
    private readonly TextBlock _searchStatus = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly ListBox _selList = new() { MaxHeight = 150, FontSize = 12 };
    private readonly TextBlock _selTotal = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private Comune? _comune;
    // aggancio Cassini-Soldner
    private readonly TextBlock _csText = new() { FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace"), FontSize = 13, IsVisible = false };
    private Helmert2D? _cassini;
    private int _cassiniZona;
    private Action<double, double, string>? _cattura;
    private Action<string>? _catturaStato;
    private CassiniWindow? _cassiniWin;
    private List<CadFeature> _fogli = new();
    private CancellationTokenSource? _searchCts;

    // scala ed esportazione
    private readonly TextBox _scaleBox = new() { Width = 90 };
    private readonly ComboBox _scalePresets = new() { Width = 120, PlaceholderText = "predefinite" };
    private readonly TextBlock _paperText = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox _chkFondo = new() { Content = "Fondo (foto/mappa)", IsChecked = false };
    private readonly CheckBox _chkVest = new() { Content = "Vestizioni catastali (fabbricati, strade, acque)", IsChecked = true };
    private readonly CheckBox _chkNum = new() { Content = "Numeri di particella", IsChecked = true };
    private readonly CheckBox _chkCroc = new() { Content = "Crocette con coordinate", IsChecked = true };
    private readonly CheckBox _chkCart = new() { Content = "Cartiglio" };
    private readonly ComboBox _dxfVersion = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _dxfOrigin = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _dxfBaricentro = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _btnPdf = new() { Content = "Esporta PDF…", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly Button _btnDxf = new() { Content = "Esporta DXF…", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly Button _btnCancel = new() { Content = "Annulla", IsVisible = false };
    private readonly TextBlock _exportStatus = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private CancellationTokenSource? _exportCts;
    private readonly System.Diagnostics.Stopwatch _exportSw = new();
    private DispatcherTimer? _exportTimer;
    private string _exportMsg = "";

    // barra in basso
    private readonly TextBlock _utmText = new() { FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace"), FontSize = 13 };
    private readonly TextBlock _gbText = new() { FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace"), FontSize = 13 };
    private readonly TextBlock _scaleText = new() { FontSize = 13 };
    private readonly TextBlock _fotoText = new() { FontSize = 12 };
    private readonly Avalonia.Controls.Shapes.Ellipse _statoDot = new() { Width = 11, Height = 11, Fill = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _statoText = new() { FontSize = 12, Text = "Catasto: …" };
    private readonly Border _warn = new() { Background = new SolidColorBrush(Color.FromRgb(0xF2, 0x8C, 0x28)), Padding = new Thickness(8, 2), CornerRadius = new CornerRadius(4), IsVisible = false };
    private readonly TextBlock _warnText = new() { Foreground = Brushes.White, FontWeight = FontWeight.SemiBold, FontSize = 12 };

    // in alto a sinistra
    private readonly ComboBox _fondoBox = new() { Width = 410 };
    private readonly Slider _opacity = new() { Minimum = 0, Maximum = 100, Width = 120, VerticalAlignment = VerticalAlignment.Center };

    private (string Id, string Nome)[] Fondi = Array.Empty<(string, string)>();

    private static (string Id, string Nome)[] ElencoFondi()
    {
        var l = new List<(string, string)> { ("auto", "Foto automatica (la più recente)") };
        foreach (var s in ImagerySources.Predefinite)
            l.Add((s.Id, s.Id == "esri" ? "Esri World Imagery (chiave API)" : s.Nome));
        foreach (var s in ImagerySources.Personalizzate) l.Add((s.Id, "★ " + s.Nome));
        l.Add(("none", "Nessun fondo"));
        return l.ToArray();
    }

    /// <summary>Ricarica l'elenco dei fondi (dopo le Opzioni) mantenendo la scelta.</summary>
    private void RicaricaFondi()
    {
        _aggiornandoFondi = true;
        Fondi = ElencoFondi();
        _fondoBox.Items.Clear();
        foreach (var f in Fondi) _fondoBox.Items.Add(f.Nome);
        int i = Array.FindIndex(Fondi, f => f.Id == S.FondoPreferito);
        if (i < 0) { S.FondoPreferito = "auto"; i = 0; }
        _fondoBox.SelectedIndex = i;
        _aggiornandoFondi = false;
        _map.FondoScelto = S.FondoPreferito;
        _map.ResetFonti();
        UpdateFotoText(null);
    }
    private bool _aggiornandoFondi;

    public MainWindow()
    {
        Title = $"CADASTRAL-MAP {AppServices.Version}";
        Width = 1400; Height = 900; MinWidth = 900; MinHeight = 600;
        WindowState = WindowState.Maximized;
        try { Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://CADASTRAL-MAP/Assets/cadastral-map.ico"))); } catch { }

        // ---- mappa
        _map.EsriKeyProvider = () => AppServices.EsriKey;
        _map.FondoScelto = S.FondoPreferito;
        _map.OpacitaCatasto = S.OpacitaCatastoPercento / 100.0;
        _map.RimuoviRiempimento = S.FotoSottoParticelle;
        _map.View.SetCenterLatLon(S.UltimoCentroLat, S.UltimoCentroLon);
        _map.View.SetMpp(S.UltimiMetriPerPixel);
        _map.ViewChanged += OnViewChanged;
        _map.ViewSettled += OnViewSettled;
        _map.PointerGround += OnPointerGround;
        _map.PointerLeft += () => { _utmText.Text = "UTM  —"; _gbText.Text = "Gauss-Boaga  —"; };
        _map.GroundClicked += (e, n, ctrl) => _ = OnMapClick(e, n, ctrl);
        _map.GroundRightClicked += (e, n) => _ = CopyCoords(e, n);
        _map.FondoCambiato += nome => UpdateFotoText(null);
        AppServices.Ade.StatoCambiato += s => Dispatcher.UIThread.Post(() => UpdateStato(s));

        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        var mapLayer = new Panel();
        mapLayer.Children.Add(_map);
        mapLayer.Children.Add(BuildTopLeft());
        mapLayer.Children.Add(BuildRightColumn());
        mapLayer.Children.Add(BuildZoomButtons());
        root.Children.Add(mapLayer);
        var status = BuildStatusBar();
        Grid.SetRow(status, 1);
        root.Children.Add(status);
        Content = root;

        Closing += (_, _) =>
        {
            var (lat, lon) = _map.View.CenterLatLon;
            S.UltimoCentroLat = lat; S.UltimoCentroLon = lon; S.UltimiMetriPerPixel = _map.View.Mpp;
            S.Save();
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape && _cattura != null) { AnnullaCattura(); e.Handled = true; } };
        Opened += (_, _) =>
        {
            _map.Refresh(); UpdatePaper(); _map.Focus();
            AggiornaCassini();
            AggiornaCxf();
            DispatcherTimer.RunOnce(() => _ = ControllaCxfAsync(), TimeSpan.FromSeconds(8));
            // controllo degli aggiornamenti su GitHub (una volta al giorno, dopo qualche secondo)
            DispatcherTimer.RunOnce(() => _ = AggiornamentiUi.ControllaAsync(this, false, t => _exportStatus.Text = t, Close), TimeSpan.FromSeconds(4));
        };
    }

    // ================================================================== costruzione interfaccia

    private Control BuildTopLeft()
    {
        Fondi = ElencoFondi();
        foreach (var f in Fondi) _fondoBox.Items.Add(f.Nome);
        _fondoBox.SelectedIndex = Math.Max(0, Array.FindIndex(Fondi, f => f.Id == S.FondoPreferito));
        _fondoBox.SelectionChanged += (_, _) =>
        {
            if (_aggiornandoFondi || _fondoBox.SelectedIndex < 0) return;
            var id = Fondi[_fondoBox.SelectedIndex].Id;
            if (id == "esri" && string.IsNullOrEmpty(AppServices.EsriKey))
                _ = Dialogs.Info(this, "Chiave Esri mancante", "Per le foto Esri serve la chiave API gratuita di ArcGIS Location Platform: inseriscila in Opzioni → Generale. Nel frattempo uso l'ortofoto AGEA.");
            S.FondoPreferito = id;
            _map.FondoScelto = id;
            _map.ResetFonti();
            UpdateFotoText(null);
        };
        _opacity.Value = S.OpacitaCatastoPercento;
        _opacity.PropertyChanged += (_, e) =>
        {
            if (e.Property != Slider.ValueProperty) return;
            S.OpacitaCatastoPercento = (int)_opacity.Value;
            _map.OpacitaCatasto = _opacity.Value / 100.0;
            _map.InvalidateVisual();
        };
        var bOpt = new Button { Content = "Opzioni" };
        bOpt.Click += async (_, _) => await ShowOptions();
        var bSister = new Button { Content = "Visura SISTER" };
        bSister.Click += (_, _) => OpenSister();
        var bInfo = new Button { Content = "Informazioni" };
        bInfo.Click += async (_, _) => await new AboutWindow().ShowDialog(this);

        var row1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row1.Children.Add(new TextBlock { Text = "Fondo:", VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        row1.Children.Add(_fondoBox);
        var row2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row2.Children.Add(new TextBlock { Text = "Catasto:", VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        row2.Children.Add(_opacity);
        row2.Children.Add(bOpt); row2.Children.Add(bSister); row2.Children.Add(bInfo);
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(row1); panel.Children.Add(row2);
        var card = Dialogs.Card(panel, double.NaN);
        card.Padding = new Thickness(10, 8);
        card.HorizontalAlignment = HorizontalAlignment.Left;
        card.VerticalAlignment = VerticalAlignment.Top;
        card.Margin = new Thickness(12);
        return card;
    }

    private Control BuildRightColumn()
    {
        var col = new StackPanel { Spacing = 10, Margin = new Thickness(12) };
        col.Children.Add(BuildSearchCard());
        col.Children.Add(BuildScaleCard());
        return new ScrollViewer
        {
            Content = col,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
    }

    private Control BuildSearchCard()
    {
        _comuneBox.AsyncPopulator = (text, ct) => Task.FromResult<IEnumerable<object>>(AppServices.Comuni.Suggest(text ?? "", 40).Cast<object>().ToList());
        _comuneBox.SelectionChanged += (_, _) => { if (_comuneBox.SelectedItem is Comune c) SetComune(c); };
        _comuneBox.LostFocus += (_, _) =>
        {
            var c = AppServices.Comuni.Resolve(_comuneBox.Text ?? "");
            if (c != null && c != _comune) SetComune(c);
        };
        _comuneBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) _foglioBox.Focus(); };
        _foglioBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) _partBox.Focus(); };
        _partBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) _ = Search(add: false, bypass: false); };

        var bFind = new Button { Content = "Trova", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        bFind.Classes.Add("accent");
        bFind.Click += (_, _) => _ = Search(add: false, bypass: false);
        var bAdd = new Button { Content = "Aggiungi", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        bAdd.Click += (_, _) => _ = Search(add: true, bypass: false);
        var bReload = new Button { Content = "↻", FontSize = 14 };
        ToolTip.SetTip(bReload, "Ricarica da server (ignora la cache)");
        bReload.Click += (_, _) => _ = Search(add: false, bypass: true);

        var fpRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,*"), ColumnSpacing = 6 };
        fpRow.Children.Add(_sezioneBox);
        Grid.SetColumn(_foglioBox, 1); fpRow.Children.Add(_foglioBox);
        Grid.SetColumn(_partBox, 2); fpRow.Children.Add(_partBox);

        var btnRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,Auto"), ColumnSpacing = 6 };
        btnRow.Children.Add(bFind);
        Grid.SetColumn(bAdd, 1); btnRow.Children.Add(bAdd);
        Grid.SetColumn(bReload, 2); btnRow.Children.Add(bReload);

        _selList.ItemsSource = _sel;
        _sel.CollectionChanged += (_, _) => OnSelectionChanged();
        var bZoom = new Button { Content = "Inquadra" };
        bZoom.Click += (_, _) => { if (_selList.SelectedItem is SelItem s) FitTo(new[] { s.F }); };
        var bZoomAll = new Button { Content = "Inquadra tutte" };
        bZoomAll.Click += (_, _) => { if (_sel.Count > 0) FitTo(_sel.Select(x => x.F)); };
        var bRemove = new Button { Content = "Rimuovi" };
        bRemove.Click += (_, _) => { if (_selList.SelectedItem is SelItem s) _sel.Remove(s); };
        var bClear = new Button { Content = "Svuota" };
        bClear.Click += (_, _) => _sel.Clear();
        var selBtns = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { bZoom, bZoomAll, bRemove, bClear }) { b.Margin = new Thickness(0, 0, 6, 4); b.FontSize = 12; selBtns.Children.Add(b); }

        var p = new StackPanel { Spacing = 6 };
        p.Children.Add(Dialogs.Title("Ricerca catastale"));
        p.Children.Add(_comuneBox);
        p.Children.Add(fpRow);
        p.Children.Add(btnRow);
        p.Children.Add(_searchStatus);
        p.Children.Add(new Separator());
        p.Children.Add(Dialogs.Label("Particelle selezionate (Ctrl+clic sulla mappa per aggiungere o togliere)"));
        p.Children.Add(_selList);
        p.Children.Add(_selTotal);
        p.Children.Add(selBtns);
        return Dialogs.Card(p, 360);
    }

    private Control BuildScaleCard()
    {
        _scaleBox.Text = S.ScalaEsportazione.ToString(CultureInfo.InvariantCulture);
        _scaleBox.TextChanged += (_, _) => UpdatePaper();
        foreach (var sc in PaperSize.ScalePredefinite) _scalePresets.Items.Add($"1:{sc.ToString("N0", It)}");
        _scalePresets.SelectionChanged += (_, _) =>
        {
            if (_scalePresets.SelectedIndex >= 0) _scaleBox.Text = PaperSize.ScalePredefinite[_scalePresets.SelectedIndex].ToString(CultureInfo.InvariantCulture);
        };
        _chkCart.IsChecked = S.CartiglioAttivo;
        _chkCart.IsCheckedChanged += (_, _) => { S.CartiglioAttivo = _chkCart.IsChecked == true; };

        foreach (var v in DxfWriter.Versioni) _dxfVersion.Items.Add(v.Nome);
        _dxfVersion.SelectedIndex = Math.Max(0, Array.FindIndex(DxfWriter.Versioni, v => v.Id == S.DxfVersione));
        _dxfVersion.SelectionChanged += (_, _) => { if (_dxfVersion.SelectedIndex >= 0) S.DxfVersione = DxfWriter.Versioni[_dxfVersion.SelectedIndex].Id; };
        _dxfOrigin.Items.Add("0,0 nel baricentro");
        _dxfOrigin.Items.Add("UTM RDN2008 (reali)");
        _dxfOrigin.Items.Add("Gauss-Boaga (reali)");
        _dxfOrigin.Items.Add("Cassini-Soldner catastale (aggancio su punti fiduciali)");
        _dxfOrigin.SelectedIndex = (int)S.DxfOrigine;
        _dxfOrigin.SelectionChanged += (_, _) =>
        {
            if (_dxfOrigin.SelectedIndex >= 0) S.DxfOrigine = (OrigineDxf)_dxfOrigin.SelectedIndex;
            _dxfBaricentro.IsVisible = S.DxfOrigine == OrigineDxf.BaricentroSelezione;
        };
        _dxfBaricentro.IsVisible = S.DxfOrigine == OrigineDxf.BaricentroSelezione;
        RefreshBaricentroChoices();

        _btnPdf.Classes.Add("accent");
        _btnPdf.Click += (_, _) => _ = ExportPdf();
        _btnDxf.Click += (_, _) => _ = ExportDxf();
        _btnCancel.Click += (_, _) => _exportCts?.Cancel();

        var scaleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        scaleRow.Children.Add(new TextBlock { Text = "1 :", VerticalAlignment = VerticalAlignment.Center, FontSize = 15, FontWeight = FontWeight.SemiBold });
        scaleRow.Children.Add(_scaleBox);
        scaleRow.Children.Add(_scalePresets);

        var exp = new Expander { Header = "Contenuto ed esportazione DXF", HorizontalAlignment = HorizontalAlignment.Stretch };
        var expPanel = new StackPanel { Spacing = 4 };
        foreach (var c in new[] { _chkFondo, _chkVest, _chkNum, _chkCroc, _chkCart }) { c.FontSize = 12; expPanel.Children.Add(c); }
        var chkCxfMappa = new CheckBox { Content = "Geometria dei fogli CXF sulla mappa", IsChecked = S.MostraCxf, FontSize = 12 };
        chkCxfMappa.IsCheckedChanged += (_, _) => { S.MostraCxf = chkCxfMappa.IsChecked == true; _map.MostraCxf = S.MostraCxf; _map.InvalidateVisual(); };
        var chkCxfDxf = new CheckBox { Content = "Nel DXF la geometria dei fogli CXF (dove caricati)", IsChecked = S.DxfUsaCxf, FontSize = 12 };
        chkCxfDxf.IsCheckedChanged += (_, _) => S.DxfUsaCxf = chkCxfDxf.IsChecked == true;
        expPanel.Children.Add(chkCxfMappa); expPanel.Children.Add(chkCxfDxf);
        expPanel.Children.Add(Dialogs.Label("Versione DXF"));
        expPanel.Children.Add(_dxfVersion);
        expPanel.Children.Add(Dialogs.Label("Origine delle coordinate DXF"));
        expPanel.Children.Add(_dxfOrigin);
        expPanel.Children.Add(_dxfBaricentro);
        var bCassini = new Button { Content = "Cassini-Soldner: punti fiduciali…", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        bCassini.Click += (_, _) => OpenCassini();
        expPanel.Children.Add(bCassini);
        var bCxf = new Button { Content = "Carica fogli CXF (facoltativo)…", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        ToolTip.SetTip(bCxf, "File CXF scaricati gratis dal servizio \"Consultazione dei fogli di mappa catastale\" dell'Agenzia delle Entrate: aggiungono i punti fiduciali e l'aggancio automatico alle coordinate catastali.");
        bCxf.Click += (_, _) => _ = CaricaCxf();
        expPanel.Children.Add(bCxf);
        exp.Content = expPanel;

        var btns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 6 };
        btns.Children.Add(_btnPdf);
        Grid.SetColumn(_btnDxf, 1); btns.Children.Add(_btnDxf);

        var p = new StackPanel { Spacing = 6 };
        p.Children.Add(Dialogs.Title("Scala di esportazione"));
        p.Children.Add(scaleRow);
        p.Children.Add(_paperText);
        p.Children.Add(Dialogs.Label("L'area esportata è quella visibile nella finestra; la scala decide la misura del foglio."));
        p.Children.Add(exp);
        p.Children.Add(btns);
        p.Children.Add(_btnCancel);
        p.Children.Add(_exportStatus);
        return Dialogs.Card(p, 360);
    }

    private Control BuildZoomButtons()
    {
        var plus = new Button { Content = "+", Width = 36, Height = 36, FontSize = 18, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        var minus = new Button { Content = "−", Width = 36, Height = 36, FontSize = 18, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
        plus.Click += (_, _) => _map.ZoomBy(1.5);
        minus.Click += (_, _) => _map.ZoomBy(1 / 1.5);
        var sp = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 12, 12, 40) };
        sp.Children.Add(plus); sp.Children.Add(minus);
        return sp;
    }

    private Control BuildStatusBar()
    {
        var bar = new DockPanel { LastChildFill = false, Margin = new Thickness(10, 4) };
        _utmText.Text = "UTM  —"; _gbText.Text = "Gauss-Boaga  —";
        Control Sep() => new Border { Width = 1, Background = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)), Margin = new Thickness(10, 2) };
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(_utmText); left.Children.Add(Sep()); left.Children.Add(_gbText); left.Children.Add(Sep());
        left.Children.Add(_csText); left.Children.Add(_csSep); left.Children.Add(_scaleText);
        DockPanel.SetDock(left, Dock.Left);
        bar.Children.Add(left);
        _warn.Child = _warnText;
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(_warn);
        right.Children.Add(BuildFotoButton());
        right.Children.Add(Sep());
        right.Children.Add(_statoDot);
        right.Children.Add(_statoText);
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        return new Border
        {
            Child = bar,
            Background = new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xF7)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)),
            BorderThickness = new Thickness(0, 1, 0, 0),
        };
    }

    /// <summary>La scritta della foto nella barra in basso: un clic apre l'elenco dei fondi.</summary>
    private Control BuildFotoButton()
    {
        var btn = new Button
        {
            Content = _fotoText,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(6, 1),
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(btn, "Clic per cambiare il fondo (foto o mappa)");
        var menu = new MenuFlyout();
        void Fill()
        {
            menu.Items.Clear();
            for (int i = 0; i < Fondi.Length; i++)
            {
                int idx = i;
                var mi = new MenuItem { Header = (_fondoBox.SelectedIndex == i ? "✓  " : "     ") + Fondi[i].Nome };
                mi.Click += (_, _) => _fondoBox.SelectedIndex = idx;
                menu.Items.Add(mi);
            }
        }
        Fill();
        menu.Opening += (_, _) => Fill();
        btn.Flyout = menu;
        return btn;
    }

    // ================================================================== mappa e barra in basso

    private readonly Border _csSep = new() { Width = 1, Margin = new Thickness(8, 2), Background = new SolidColorBrush(Color.FromRgb(0xC8, 0xCC, 0xD2)), IsVisible = false };

    private void OnPointerGround(double e, double n)
    {
        if (_cassini != null)
        {
            var (ce, cn) = _map.View.Zone == _cassiniZona ? (e, n) : Crs.UtmToUtm(_map.View.Zone, _cassiniZona, e, n);
            var (cy, cx) = _cassini.Applica(ce, cn);
            _csText.Text = $"Cassini  X {cx.ToString("N2", It)}  Y {cy.ToString("N2", It)}";
        }
        int zone = _map.View.Zone;
        _utmText.Text = $"UTM {zone}N RDN2008  E {e.ToString("N2", It)}  N {n.ToString("N2", It)}";
        var (lat, lon) = Crs.FromUtm(zone, e, n);
        var gb = Crs.ToGaussBoaga(lat, lon);
        string fuso = gb.Fuso == Crs.Fuso.Est ? "Est" : "Ovest";
        _gbText.Text = $"Gauss-Boaga {fuso}  E {gb.E.ToString("N2", It)}  N {gb.N.ToString("N2", It)}" + (gb.Precise ? "" : "  (≈1-3 m)");
    }

    private void OnViewChanged()
    {
        double sc = _map.ScalaVideo;
        _scaleText.Text = $"Scala a video ≈ 1:{RoundScale(sc).ToString("N0", It)}" + (sc > 5000 ? "  (particelle visibili sotto 1:5.000)" : "");
        UpdatePaper();
    }

    private static double RoundScale(double s)
    {
        double mag = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(s, 1))) - 1);
        return Math.Round(s / mag) * mag;
    }

    private CancellationTokenSource? _esriCts;

    private void OnViewSettled()
    {
        var (lat, lon) = _map.View.CenterLatLon;
        var (pos, nome) = AppServices.Confini.Classifica(lon, lat);
        if (pos == PosizioneTerritorio.Italia) _warn.IsVisible = false;
        else
        {
            _warnText.Text = pos == PosizioneTerritorio.Escluso
                ? $"{nome}: territorio non coperto dal catasto italiano"
                : "Fuori dal territorio nazionale: cartografia catastale non disponibile";
            _warn.IsVisible = true;
        }
        UpdateFotoText(null);
        if (_map.FonteAttiva?.Id == "esri" || _map.SorgenteFondo()?.Id == "esri")
        {
            _esriCts?.Cancel();
            _esriCts = new CancellationTokenSource();
            var ct = _esriCts.Token;
            _ = Task.Run(async () =>
            {
                var info = await EsriMetadata.QueryAsync(AppServices.Http, lat, lon, ct);
                if (!ct.IsCancellationRequested) Dispatcher.UIThread.Post(() => UpdateFotoText(info));
            });
        }
    }

    private EsriImageryInfo? _lastEsri;

    private string FondoDescrizione()
    {
        var s = _map.SorgenteFondo();
        if (s == null) return "";
        if (s.Id == "esri" && _lastEsri != null) return $"Esri World Imagery ({_lastEsri.Fornitore}, {_lastEsri.Data}, {_lastEsri.Risoluzione})";
        return s.Nome;
    }

    private void UpdateFotoText(EsriImageryInfo? info)
    {
        if (info != null) _lastEsri = info;
        var s = _map.SorgenteFondo();
        _fotoText.Text = s == null ? "Fondo: nessuno"
            : s.Id == "esri" ? (_lastEsri != null ? $"Foto: Esri – {_lastEsri.Fornitore} {_lastEsri.Data}, {_lastEsri.Risoluzione}" : "Foto: Esri World Imagery")
            : s.TestoBarra != null ? s.TestoBarra
            : s.Id == "agea2012" ? "Foto: AGEA 2012 (Geoportale Nazionale)"
            : s.Id == "s2" ? "Foto: Sentinel-2 2025 (10 m)"
            : "Mappa: OpenStreetMap";
        _fotoText.Text += "  ▾";
    }

    private void UpdateStato(StatoServizio s)
    {
        (_statoDot.Fill, _statoText.Text) = s switch
        {
            StatoServizio.Ok => ((IBrush)new SolidColorBrush(Color.FromRgb(0x2E, 0xA0, 0x43)), "Catasto: in linea"),
            StatoServizio.Lento => (new SolidColorBrush(Color.FromRgb(0xE0, 0xA8, 0x00)), "Catasto: lento"),
            StatoServizio.NonRaggiungibile => (new SolidColorBrush(Color.FromRgb(0xD0, 0x30, 0x30)), "Catasto: non raggiungibile"),
            _ => (Brushes.Gray, "Catasto: …"),
        };
    }

    private async Task CopyCoords(double e, double n)
    {
        string text = e.ToString("0.00", CultureInfo.InvariantCulture) + ";" + n.ToString("0.00", CultureInfo.InvariantCulture);
        var cb = TopLevel.GetTopLevel(this)?.Clipboard;
        if (cb != null) await cb.SetTextAsync(text);
        _searchStatus.Text = $"Coordinate UTM copiate negli appunti: {text}";
    }

    // ================================================================== ricerca

    private void SetComune(Comune c)
    {
        _comune = c;
        _fogli = new();
        _foglioBox.ItemsSource = null;
        _sezioneBox.Items.Clear();
        _sezioneBox.IsVisible = false;
        _searchStatus.Text = $"Carico l'elenco dei fogli di {c.Nome}…";
        var ct = NewSearchCts();
        _ = Task.Run(async () =>
        {
            try
            {
                var fogli = await AppServices.Catasto.FogliAsync(c, ct);
                Dispatcher.UIThread.Post(() =>
                {
                    if (_comune != c) return;
                    _fogli = fogli;
                    var sez = CatastoService.Sezioni(fogli);
                    _sezioneBox.Items.Clear();
                    if (sez.Count > 0)
                    {
                        _sezioneBox.Items.Add("");
                        foreach (var s in sez) _sezioneBox.Items.Add(s);
                        _sezioneBox.IsVisible = true;
                    }
                    _foglioBox.ItemsSource = fogli.Select(f => f.Ref!.FoglioLabel).Distinct().ToList();
                    _searchStatus.Text = fogli.Count > 0
                        ? $"{c.Nome}: {fogli.Count} fogli" + (sez.Count > 0 ? $", sezioni {string.Join(", ", sez)}" : "")
                        : $"Nessun foglio ricevuto per {c.Nome}: il servizio potrebbe essere lento, riprova con ↻.";
                });
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Dispatcher.UIThread.Post(() => _searchStatus.Text = "Elenco dei fogli non disponibile: " + ex.Message);
            }
        });
    }

    private CancellationToken NewSearchCts()
    {
        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        return _searchCts.Token;
    }

    private async Task Search(bool add, bool bypass)
    {
        var c = _comune ?? AppServices.Comuni.Resolve(_comuneBox.Text ?? "");
        if (c == null) { _searchStatus.Text = "Scegli il comune dall'elenco."; return; }
        if (string.IsNullOrWhiteSpace(_foglioBox.Text)) { _searchStatus.Text = "Inserisci il foglio."; return; }
        if (string.IsNullOrWhiteSpace(_partBox.Text)) { _searchStatus.Text = "Inserisci la particella."; return; }
        string sez = _sezioneBox.IsVisible ? (_sezioneBox.SelectedItem as string ?? "") : "";
        string foglioText = _foglioBox.Text!, partText = _partBox.Text!;
        var ct = NewSearchCts();
        var progress = new Progress<string>(m => _searchStatus.Text = m);
        _searchStatus.Text = "Ricerca in corso…";
        try
        {
            var (p, foglio) = await Task.Run(() => AppServices.Catasto.TrovaParticellaAsync(c, sez, foglioText, partText, ct, progress, bypass), ct);
            if (!add) _sel.Clear();
            AddSelection(p);
            _map.Identificata = null;
            FitTo(new[] { p });
            _searchStatus.Text = $"Trovata: {c.Nome} Fg. {foglio.Ref!.FoglioLabel} part. {p.Label}";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _searchStatus.Text = ex.Message;
        }
    }

    private void AddSelection(CadFeature f)
    {
        if (_sel.Any(s => string.Equals(s.F.RefText, f.RefText, StringComparison.OrdinalIgnoreCase))) return;
        double area = f.Polygons.Sum(p => p.Transform(q => { var (e, n) = Crs.ToUtm(Crs.UtmZoneFor(q.X), q.Y, q.X); return new PointD(e, n); }).Area());
        _sel.Add(new SelItem { F = f, AreaM2 = area });
    }

    private void OnSelectionChanged()
    {
        _map.Selezione = _sel.Select(s => s.F).ToList();
        _map.InvalidateVisual();
        double tot = _sel.Sum(s => s.AreaM2);
        _selTotal.Text = _sel.Count == 0 ? "" : $"{_sel.Count} {(_sel.Count == 1 ? "particella" : "particelle")} – superficie geometrica totale {tot.ToString("N0", It)} m² (indicativa, non è la superficie catastale)";
        RefreshBaricentroChoices();
    }

    private void RefreshBaricentroChoices()
    {
        int idx = _dxfBaricentro.SelectedIndex;
        _dxfBaricentro.Items.Clear();
        _dxfBaricentro.Items.Add("Di tutte le selezionate");
        foreach (var s in _sel) _dxfBaricentro.Items.Add($"Fg. {s.F.Ref?.FoglioLabel} part. {s.F.Label}");
        _dxfBaricentro.SelectedIndex = idx >= 0 && idx < _dxfBaricentro.Items.Count ? idx : 0;
    }

    private void FitTo(IEnumerable<CadFeature> feats)
    {
        var list = feats.ToList();
        if (list.Count == 0) return;
        var ll = list.Aggregate(BBox.Empty, (b, f) => b.Union(f.Bounds));
        _map.View.SetCenterLatLon(ll.Center.Y, ll.Center.X);
        int zone = _map.View.Zone;
        var utm = list.SelectMany(f => ExportService.ToUtm(f, zone)).Aggregate(BBox.Empty, (b, p) => b.Union(p.Bounds));
        _map.View.Fit(utm, 0.6, 0.05);
        _map.Refresh();
    }

    private async Task OnMapClick(double e, double n, bool ctrl)
    {
        if (_cattura != null) { await CatturaSuMappa(e, n); return; }
        if (_map.FiducialeVicino(_map.SchermoDaUtm(e, n)) is int ipf and >= 0) { await MostraFiduciale(ipf); return; }
        var (lat, lon) = Crs.FromUtm(_map.View.Zone, e, n);
        if (_map.ScalaVideo > 20000) { _searchStatus.Text = "Avvicinati per identificare le particelle (sotto 1:20.000)."; return; }
        _searchStatus.Text = "Identifico la particella…";
        var ct = NewSearchCts();
        try
        {
            var (p, z) = await Task.Run(() => AppServices.Ade.IdentifyAsync(lon, lat, ct), ct);
            if (p == null) { _searchStatus.Text = "Nessuna particella in questo punto."; _map.Identificata = null; _map.InvalidateVisual(); return; }
            var nome = AppServices.Comuni.ByCode(p.Ref?.CodiceComune ?? "")?.Nome ?? p.AdministrativeUnit;
            if (ctrl)
            {
                var existing = _sel.FirstOrDefault(s => string.Equals(s.F.RefText, p.RefText, StringComparison.OrdinalIgnoreCase));
                if (existing != null) { _sel.Remove(existing); _searchStatus.Text = $"Tolta: {nome} Fg. {p.Ref?.FoglioLabel} part. {p.Label}"; }
                else { AddSelection(p); _searchStatus.Text = $"Aggiunta: {nome} Fg. {p.Ref?.FoglioLabel} part. {p.Label}"; }
                _map.Identificata = null;
            }
            else
            {
                _map.Identificata = p;
                _searchStatus.Text = $"{nome} – Fg. {p.Ref?.FoglioLabel} part. {p.Label}  (Ctrl+clic per aggiungerla alla selezione)";
                // compila la ricerca con i dati della particella
                var com = AppServices.Comuni.ByCode(p.Ref?.CodiceComune ?? "");
                if (com != null && com != _comune) { _comuneBox.Text = com.Display; SetComune(com); }
                _foglioBox.Text = p.Ref?.FoglioLabel;
                _partBox.Text = p.Label;
            }
            _map.InvalidateVisual();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _searchStatus.Text = "Identificazione non riuscita: " + ex.Message; }
    }

    // ================================================================== scala e foglio

    private int? CurrentScale()
    {
        var t = (_scaleBox.Text ?? "").Replace(".", "").Replace(" ", "").Trim();
        if (t.StartsWith("1:")) t = t[2..];
        if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v >= PaperSize.ScalaMin && v <= PaperSize.ScalaMax) return v;
        return null;
    }

    private void UpdatePaper()
    {
        var sc = CurrentScale();
        if (sc == null)
        {
            _paperText.Text = $"Scala non valida: inserisci un numero da {PaperSize.ScalaMin} a {PaperSize.ScalaMax.ToString("N0", It)}.";
            _paperText.Foreground = Brushes.DarkRed;
            return;
        }
        S.ScalaEsportazione = sc.Value;
        var ext = _map.View.Extent;
        var (w, h) = PaperSize.Calcola(ext.Width, ext.Height, sc.Value);
        var st = PaperSize.Stato(w, h);
        string txt = $"1:{sc.Value.ToString("N0", It)} → foglio {PaperSize.Descrivi(w, h)}";
        switch (st)
        {
            case StatoFoglio.Ok:
                _paperText.Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x6B, 0x2E)); break;
            case StatoFoglio.OltreA0:
                txt += "\n⚠ Oltre l'A0: molte stampanti e plotter non lo gestiscono.";
                _paperText.Foreground = new SolidColorBrush(Color.FromRgb(0xA8, 0x6A, 0x00)); break;
            default:
                txt += "\n⛔ Oltre il limite del PDF (508 cm): riduci l'area, scegli una scala più piccola o usa il DXF.";
                _paperText.Foreground = Brushes.DarkRed; break;
        }
        _paperText.Text = txt;
    }

    // ================================================================== esportazione

    private ExportRequest? BuildRequest(int scala)
    {
        var src = _map.SorgenteFondo();
        return new ExportRequest
        {
            Zone = _map.View.Zone,
            Extent = _map.View.Extent,
            Scala = scala,
            Stili = S.Stile,
            Selezione = _sel.Select(s => s.F).ToList(),
            Fondo = src,
            FondoDescrizione = FondoDescrizione(),
            IncludiFondo = _chkFondo.IsChecked == true && src != null,
            IncludiVestizioni = _chkVest.IsChecked == true,
            Numeri = _chkNum.IsChecked == true,
            Crocette = _chkCroc.IsChecked == true,
            Cartiglio = _chkCart.IsChecked == true,
            Angolo = S.AngoloCartiglio,
            CartiglioSemitrasparente = S.CartiglioSemitrasparente,
            RedattoDa = S.RedattoDa,
            EsriKey = AppServices.EsriKey,
        };
    }

    private async Task<bool> PreChecks(int scala, bool pdf)
    {
        var ext = _map.View.Extent;
        var (w, h) = PaperSize.Calcola(ext.Width, ext.Height, scala);
        var st = PaperSize.Stato(w, h);
        if (pdf && st == StatoFoglio.OltreLimite)
        {
            await Dialogs.Info(this, "Foglio troppo grande",
                $"Alla scala 1:{scala.ToString("N0", It)} il foglio misurerebbe {PaperSize.Descrivi(w, h)}, oltre il limite del formato PDF (508 cm per lato).\n\nRiduci l'area inquadrata, scegli una scala più piccola oppure esporta in DXF, che non ha limiti di dimensione.");
            return false;
        }
        if (pdf && st == StatoFoglio.OltreA0 &&
            !await Dialogs.Confirm(this, "Foglio oltre l'A0", $"Il foglio misurerà {PaperSize.Descrivi(w, h)}, oltre l'A0: molte stampanti e plotter non lo gestiscono. Vuoi continuare?"))
            return false;
        if (_warn.IsVisible &&
            !await Dialogs.Confirm(this, "Area fuori dall'Italia", "Il centro della vista è fuori dal territorio coperto dal catasto italiano: nelle zone esterne non ci saranno particelle. Continuare?"))
            return false;
        if (ext.Width * ext.Height > 4_000_000 &&
            !await Dialogs.Confirm(this, "Area molto ampia", $"L'area inquadrata è di circa {(ext.Width * ext.Height / 1e6).ToString("N1", It)} km²: scaricare tutte le particelle può richiedere diversi minuti e pesare sul servizio dell'Agenzia. Continuare?"))
            return false;
        return true;
    }

    private void SetBusy(bool busy, string msg = "")
    {
        _btnPdf.IsEnabled = _btnDxf.IsEnabled = !busy;
        _btnCancel.IsVisible = busy;
        _exportMsg = msg;
        _exportStatus.Text = msg;
        if (busy)
        {
            _exportSw.Restart();
            _exportTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
                _exportStatus.Text = $"{_exportMsg}  ({_exportSw.Elapsed.TotalSeconds:0} s)");
            _exportTimer.Start();
        }
        else
        {
            _exportTimer?.Stop();
            _exportSw.Stop();
        }
    }

    private void ExportMsg(string m) { _exportMsg = m; _exportStatus.Text = $"{m}  ({_exportSw.Elapsed.TotalSeconds:0} s)"; }

    private async Task<string?> AskSavePath(string title, string ext, string suggested)
    {
        var sp = StorageProvider;
        IStorageFolder? start = null;
        if (!string.IsNullOrEmpty(S.CartellaEsportazione) && Directory.Exists(S.CartellaEsportazione))
            start = await sp.TryGetFolderFromPathAsync(S.CartellaEsportazione);
        var file = await sp.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggested + "." + ext,
            DefaultExtension = ext,
            SuggestedStartLocation = start,
            ShowOverwritePrompt = true,
            FileTypeChoices = new[] { new FilePickerFileType(ext.ToUpperInvariant()) { Patterns = new[] { "*." + ext } } },
        });
        var path = file?.TryGetLocalPath();
        if (path != null) S.CartellaEsportazione = Path.GetDirectoryName(path);
        return path;
    }

    private async Task<bool> CheckCartiglioOverlap(ExportModel m)
    {
        var box = PdfExporter.CartiglioBoxUtm(m);
        if (box == null) return true;
        var coperte = m.Particelle.Where(p => p.Selezionata && p.Polygons.Any(poly => poly.Bounds.Intersects(box.Value))).Select(p => p.Label).ToList();
        if (coperte.Count == 0) return true;
        return await Dialogs.Confirm(this, "Il cartiglio copre la selezione",
            $"Il cartiglio copre la particella {string.Join(", ", coperte)}. Puoi continuare, oppure annullare e scegliere un altro angolo in Opzioni → Cartiglio (o spostare la mappa).",
            "Continua comunque", "Annulla");
    }

    private async Task ExportPdf()
    {
        var scala = CurrentScale();
        if (scala == null) { await Dialogs.Info(this, "Scala", "Inserisci una scala valida (da 1 a 5.000)."); return; }
        if (!await PreChecks(scala.Value, pdf: true)) return;
        var req = BuildRequest(scala.Value)!;
        var path = await AskSavePath("Esporta PDF in scala", "pdf", ExportService.NomeSuggerito(req.Selezione, scala.Value));
        if (path == null) return;
        _exportCts = new CancellationTokenSource();
        var ct = _exportCts.Token;
        SetBusy(true, "Preparazione…");
        var progress = new Progress<string>(ExportMsg);
        try
        {
            var model = await Task.Run(() => ExportService.BuildModelAsync(req, true, progress, ct), ct);
            if (!await CheckCartiglioOverlap(model)) { SetBusy(false, "Esportazione annullata."); return; }
            ExportMsg("Scrivo il PDF…");
            await Task.Run(() => { using var fs = File.Create(path); PdfExporter.Export(model, fs); }, ct);
            SetBusy(false, $"PDF salvato: {Path.GetFileName(path)}");
            var r = await Dialogs.Ask(this, "PDF esportato",
                $"Foglio {PaperSize.Descrivi(model.PaperWidthMm / 10, model.PaperHeightMm / 10)} in scala 1:{scala.Value.ToString("N0", It)}.\n\n{path}\n\n" +
                "In AutoCAD usa PDFIMPORT con l'opzione dei livelli PDF: le particelle diventano polilinee in scala sulla carta (1 unità = 1 mm a 1:" + scala.Value.ToString("N0", It) + ").",
                "Apri cartella", "OK");
            if (r == "Apri cartella") OpenFolder(path);
        }
        catch (OperationCanceledException) { SetBusy(false, "Esportazione annullata."); }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            SetBusy(false, "Errore: " + ex.Message);
            await Dialogs.Info(this, "Esportazione non riuscita", ex.Message + $"\n\nDettaglio delle richieste: {NetLog.PathFile}");
        }
    }

    private async Task ExportDxf()
    {
        var scala = CurrentScale();
        if (scala == null) { await Dialogs.Info(this, "Scala", "Inserisci una scala valida (da 1 a 5.000)."); return; }
        if (!await PreChecks(scala.Value, pdf: false)) return;
        var req = BuildRequest(scala.Value)!;
        var origine = S.DxfOrigine;
        if (origine == OrigineDxf.BaricentroSelezione && req.Selezione.Count == 0 &&
            !await Dialogs.Confirm(this, "Nessuna particella selezionata", "Senza particelle selezionate l'origine 0,0 sarà al centro della vista. Continuare?"))
            return;
        Helmert2D? cassini = null;
        string? nomeAggancio = S.Aggancio?.Nome;
        if (origine == OrigineDxf.CassiniSoldner)
        {
            cassini = S.Aggancio?.Calcola(req.Zone);
            if (cassini == null)
            {
                if (await Dialogs.Confirm(this, "Cassini-Soldner", "Per esportare in coordinate catastali serve un aggancio con almeno 2 punti fiduciali presi sulla mappa. Aprire la finestra dei punti fiduciali?", "Apri", "Annulla"))
                    OpenCassini();
                return;
            }
        }
        var path = await AskSavePath("Esporta DXF", "dxf", ExportService.NomeSuggerito(req.Selezione, scala.Value));
        if (path == null) return;
        string version = S.DxfVersione;
        int bIdx = _dxfBaricentro.SelectedIndex;
        _exportCts = new CancellationTokenSource();
        var ct = _exportCts.Token;
        SetBusy(true, "Preparazione…");
        var progress = new Progress<string>(ExportMsg);
        try
        {
            var model = await Task.Run(() => ExportService.BuildModelAsync(req, false, progress, ct), ct);
            if (S.DxfUsaCxf && _cxfGeo.Count > 0) ApplicaCxf(model);
            if (!await CheckCartiglioOverlap(model)) { SetBusy(false, "Esportazione annullata."); return; }
            PointD? bar = null;
            var selFeat = bIdx > 0 && bIdx - 1 < req.Selezione.Count ? new[] { req.Selezione[bIdx - 1] } : req.Selezione.ToArray();
            if (selFeat.Length > 0) bar = Polygon.Centroid(selFeat.SelectMany(f => ExportService.ToUtm(f, req.Zone)));
            ExportMsg("Scrivo il DXF…");
            var res = await Task.Run(() => { using var fs = File.Create(path); return DxfExporter.Export(model, version, origine, fs, bar, null, cassini, nomeAggancio); }, ct);
            var imgs = await Task.Run(() => ExportService.SaveDxfImagesAsync(req, path, origine, res.OffsetE, res.OffsetN, progress, ct, cassini), ct);
            if (imgs.Immagini.Count > 0)
            {
                // riscrive il DXF con le immagini collegate sotto alle linee
                ExportMsg("Collego le immagini al DXF…");
                res = await Task.Run(() => { using var fs = File.Create(path); return DxfExporter.Export(model, version, origine, fs, bar, imgs.Immagini, cassini, nomeAggancio); }, ct);
            }
            // file .prj ufficiali IGM accanto al DXF e alle immagini (non per l'origine locale)
            bool prj = PrjIgm.ScriviAccanto(path, res.Epsg);
            foreach (var f in imgs.Files) PrjIgm.ScriviAccanto(f, res.Epsg);
            SetBusy(false, $"DXF salvato: {Path.GetFileName(path)}");
            string msg = $"Sistema: {res.Sistema}. Unità: metri (inserisci in AutoCAD in scala 1:1).\n\n{path}";
            if (prj) msg += $"\n\nSistema di riferimento salvato in {Path.GetFileName(Path.ChangeExtension(path, ".prj"))} (file .prj ufficiale IGM, EPSG {res.Epsg}).";
            if (origine == OrigineDxf.BaricentroSelezione)
                msg += $"\n\nOrigine 0,0 = UTM {req.Zone}N E {res.OffsetE.ToString("N2", It)} N {res.OffsetN.ToString("N2", It)} (riportata anche nel livello Cartiglio).";
            if (res.ColoriConvertiti) msg += "\n\nIl formato AutoCAD 2000 non supporta i colori RGB: sono stati convertiti nei colori standard di AutoCAD più vicini.";
            if (imgs.Files.Count > 0)
                msg += "\n\nImmagini già collegate nel DXF, sui layer " + string.Join(", ", imgs.Immagini.Select(i => i.Layer).Distinct()) +
                       ". Tienile nella stessa cartella del DXF:\n" + string.Join("\n", imgs.Files.Select(f => Path.GetFileName(f)));
            if (imgs.Note != null) msg += "\n\n" + imgs.Note;
            if (model.FogliDaCxf.Count > 0)
                msg += "\n\nGeometria originale dai fogli CXF: " + string.Join(", ", model.FogliDaCxf) + " (testi e linee sui layer \"Testi CXF\" e \"Linee CXF\").";
            var r = await Dialogs.Ask(this, "DXF esportato", msg, "Apri cartella", "OK");
            if (r == "Apri cartella") OpenFolder(path);
        }
        catch (OperationCanceledException) { SetBusy(false, "Esportazione annullata."); }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            SetBusy(false, "Errore: " + ex.Message);
            await Dialogs.Info(this, "Esportazione non riuscita", ex.Message + $"\n\nDettaglio delle richieste: {NetLog.PathFile}");
        }
    }

    private static void OpenFolder(string path)
    {
        Piattaforma.MostraFile(path);
    }

    // ================================================================== altre finestre

    private async Task ShowOptions()
    {
        var w = new OptionsWindow();
        await w.ShowDialog(this);
        AppServices.Cache.Days = S.CacheGiorni;
        AppServices.Cache.Enabled = S.CacheAttiva;
        _map.OpacitaCatasto = S.OpacitaCatastoPercento / 100.0;
        _map.RimuoviRiempimento = S.FotoSottoParticelle;
        _opacity.Value = S.OpacitaCatastoPercento;
        _chkCart.IsChecked = S.CartiglioAttivo;
        var c = S.Stile.Selezione.Colore;
        try { _map.ColoreSelezione = Color.Parse(c); } catch { }
        AppServices.LoadGrid();
        AppServices.AggiornaFontiPersonalizzate();
        RicaricaFondi();
        _map.ResetFonti();
        S.Save();
    }

    public string? ComuneCorrente => _comune?.Codice;

    public void Stato(string testo) => _searchStatus.Text = testo;

    private readonly List<(FiducialeTrovato Pf, string Comune)> _fiduciali = new();
    private readonly List<CxfGeo> _cxfGeo = new();

    /// <summary>Ricarica la geometria e i punti fiduciali dei CXF in uso.</summary>
    public void AggiornaCxf()
    {
        _fiduciali.Clear(); _cxfGeo.Clear();
        foreach (var f in S.FogliCxf.Where(f => f.Usa))
        {
            _fiduciali.AddRange(f.Fiduciali.Select(p => (p, f.Comune)));
            if (f.Georef == null || f.FileSalvato == null || !File.Exists(f.FileSalvato)) continue;
            try { _cxfGeo.Add(CxfGeo.Converti(CxfFoglio.LeggiFile(f.FileSalvato)[0], f.Georef)); }
            catch (Exception ex) { CrashLog.Write(ex); }
        }
        _map.Fiduciali = _fiduciali.Select(x => (x.Pf.Nome, x.Pf.Lat, x.Pf.Lon)).ToList();
        _map.Cxf = _cxfGeo.ToList();
        _map.MostraCxf = S.MostraCxf;
        _map.InvalidateVisual();
    }

    /// <summary>Nel modello DXF sostituisce le particelle dei fogli CXF in uso con la loro geometria originale e aggiunge testi e linee.</summary>
    private void ApplicaCxf(ExportModel model)
    {
        int z = model.Zone;
        PointD U(PointD lonlat) { var (e, n) = Crs.ToUtm(z, lonlat.Y, lonlat.X); return new PointD(e, n); }
        var ext = model.Extent;
        foreach (var g in _cxfGeo)
        {
            var b = g.Ingombro;
            var (e0, n0) = Crs.ToUtm(z, b.MinY, b.MinX); var (e1, n1) = Crs.ToUtm(z, b.MaxY, b.MaxX);
            if (e1 < ext.MinX || e0 > ext.MaxX || n1 < ext.MinY || n0 > ext.MaxY) continue;
            bool usato = false;
            for (int i = 0; i < model.Particelle.Count; i++)
            {
                var p = model.Particelle[i];
                var rf = CadastralRef.Parse(p.Ref);
                if (rf == null || rf.CodiceComune != g.Comune || rf.Foglio != g.Foglio) continue;
                string k = p.Label.Trim().TrimEnd('+').TrimStart('0').ToUpperInvariant();
                if (!g.Particelle.TryGetValue(k, out var anelli)) continue;
                model.Particelle[i] = new ExportParcel { Ref = p.Ref, Label = p.Label, Selezionata = p.Selezionata,
                    Polygons = new List<Polygon> { new Polygon(anelli.Select(r => r.Select(U).ToArray())) } };
                usato = true;
            }
            foreach (var l in g.Linee) model.LineeCxf.Add(l.Select(U).ToArray());
            foreach (var (pos, t, a) in g.Testi) model.TestiCxf.Add((U(pos), t, a));
            if (usato || g.Linee.Count > 0) model.FogliDaCxf.Add(g.NomeMappa);
        }
    }

    private async Task ControllaCxfAsync()
    {
        if (!S.FogliCxf.Any(f => f.Usa)) return;
        var cambiati = await CxfImport.ControllaAggiornamentiAsync();
        if (cambiati.Count == 0) return;
        string elenco = string.Join("\n", cambiati.Select(c => $"• {AppServices.Comuni.ByCode(c.Comune)?.Nome ?? c.Comune} foglio {c.Foglio}: {c.Cambiamenti}"));
        var r = await Dialogs.Ask(this, "Fogli CXF da aggiornare",
            "La mappa online è cambiata rispetto ai fogli CXF caricati:\n\n" + elenco +
            "\n\nRiscarica questi fogli dal servizio \"Consultazione dei fogli di mappa catastale\" dell'Agenzia (Area riservata, gratuito) e ricaricali qui. " +
            "Fino ad allora fiduciali e geometria CXF possono non corrispondere alla mappa attuale.",
            "Carica i fogli aggiornati…", "Apri il sito dell'Agenzia", "Più tardi");
        if (r == "Carica i fogli aggiornati…") await CaricaCxf();
        else if (r == "Apri il sito dell'Agenzia") Piattaforma.ApriUrl(CxfImport.PaginaServizio);
    }

    private async Task MostraFiduciale(int i)
    {
        var (pf, comune) = _fiduciali[i];
        int zone = Crs.UtmZoneFor(pf.Lon);
        var (e, n) = Crs.ToUtm(zone, pf.Lat, pf.Lon);
        var gb = Crs.ToGaussBoaga(pf.Lat, pf.Lon);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{pf.Nome} – {AppServices.Comuni.ByCode(comune)?.Nome ?? comune}");
        sb.AppendLine();
        if (pf.CsX is double x && pf.CsY is double y) sb.AppendLine($"Catastali (Cassini-Soldner):  X {x.ToString("N3", It)}   Y {y.ToString("N3", It)}");
        sb.AppendLine($"RDN2008 / UTM {zone}N (EPSG {PrjIgm.EpsgUtm(zone)}):  E {e.ToString("N2", It)}   N {n.ToString("N2", It)}");
        sb.AppendLine($"Gauss-Boaga {(gb.Fuso == Crs.Fuso.Est ? "Est" : "Ovest")} (EPSG {PrjIgm.EpsgGaussBoaga(gb.Fuso)}):  E {gb.E.ToString("N2", It)}   N {gb.N.ToString("N2", It)}" + (gb.Precise ? "" : "  (±1–3 m)"));
        sb.AppendLine($"Geografiche ETRF2000:  {pf.Lat.ToString("0.0000000", It)}°   {pf.Lon.ToString("0.0000000", It)}°");
        sb.Append("\nPosizione dal CXF del foglio: verifica sempre con la monografia.");
        string testo = sb.ToString();
        var r = await Dialogs.Ask(this, $"Punto fiduciale {pf.Nome}", testo, "Copia", "Apri monografia", "OK");
        if (r == "Copia")
        {
            var cb = TopLevel.GetTopLevel(this)?.Clipboard;
            if (cb != null) await cb.SetTextAsync(testo);
            _searchStatus.Text = $"Coordinate di {pf.Nome} copiate negli appunti.";
        }
        else if (r == "Apri monografia") await ApriMonografia(pf, comune);
    }

    private async Task ApriMonografia(FiducialeTrovato pf, string comune)
    {
        if (string.IsNullOrEmpty(S.CartellaMonografie) || !Directory.Exists(S.CartellaMonografie))
        {
            var dirs = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Cartella con le monografie dei punti fiduciali (PDF)" });
            var d = dirs.FirstOrDefault()?.TryGetLocalPath();
            if (d == null) return;
            S.CartellaMonografie = d; S.Save();
        }
        // PF12/0040 di B696 → file come B696-0040-12.pdf (separatori qualsiasi)
        var m = System.Text.RegularExpressions.Regex.Match(pf.Nome, @"PF0*(\d+)/(\w+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) { await Dialogs.Info(this, "Monografia", "Nome del fiduciale non riconosciuto."); return; }
        string Norm(string t) => new string(t.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        string num = int.Parse(m.Groups[1].Value).ToString("00");
        string chiave = Norm(comune + m.Groups[2].Value + num);
        var file = Directory.EnumerateFiles(S.CartellaMonografie!, "*.pdf", SearchOption.AllDirectories)
            .FirstOrDefault(f => Norm(Path.GetFileNameWithoutExtension(f)).Contains(chiave));
        if (file == null)
        {
            var r = await Dialogs.Ask(this, "Monografia non trovata",
                $"Nella cartella {S.CartellaMonografie} non c'è un PDF con nome tipo {comune}-{m.Groups[2].Value}-{num}.pdf.", "Cambia cartella", "OK");
            if (r == "Cambia cartella") { S.CartellaMonografie = null; await ApriMonografia(pf, comune); }
            return;
        }
        Piattaforma.ApriUrl(file);
    }

    public Task CaricaCxf() => CxfImport.ImportaAsync(this, this);

    /// <summary>Il prossimo clic sulla mappa prende un punto, agganciato allo spigolo di particella più vicino.</summary>
    public void CatturaPunto(Action<double, double, string> fatto, Action<string> stato)
    {
        _cattura = fatto; _catturaStato = stato;
        _searchStatus.Text = "Fai clic sul punto fiduciale nella mappa (Esc per annullare).";
        _map.Cursor = new Cursor(StandardCursorType.Cross);
    }

    public void AnnullaCattura()
    {
        if (_cattura == null) return;
        _cattura = null; _catturaStato = null;
        _map.Cursor = Cursor.Default;
        _searchStatus.Text = "";
    }

    /// <summary>Ricalcola l'aggancio attivo e mostra o nasconde le coordinate catastali nella barra.</summary>
    public void AggiornaCassini()
    {
        var ag = S.Aggancio;
        var primo = ag?.Punti.FirstOrDefault(p => p.Usa && p.Completo);
        _cassiniZona = primo != null ? Crs.UtmZoneFor(primo.Lon!.Value) : _map.View.Zone;
        _cassini = ag?.Calcola(_cassiniZona);
        _csText.IsVisible = _csSep.IsVisible = _cassini != null;
        if (_cassini != null) _csText.Text = "Cassini  —";
    }

    private async Task CatturaSuMappa(double e, double n)
    {
        var fatto = _cattura!; var stato = _catturaStato;
        int zone = _map.View.Zone;
        var (lat, lon) = Crs.FromUtm(zone, e, n);
        string nota = "punto cliccato";
        try
        {
            stato?.Invoke("Cerco lo spigolo di particella più vicino…");
            var (p, _) = await Task.Run(() => AppServices.Ade.IdentifyAsync(lon, lat, CancellationToken.None));
            if (p != null)
            {
                double best = double.MaxValue; (double E, double N) bp = (e, n);
                foreach (var poly in ExportService.ToUtm(p, zone))
                    foreach (var ring in poly.Rings)
                        foreach (var v in ring)
                        {
                            double d = Math.Sqrt((v.X - e) * (v.X - e) + (v.Y - n) * (v.Y - n));
                            if (d < best) { best = d; bp = (v.X, v.Y); }
                        }
                // aggancio allo spigolo se entro ~12 pixel dal clic
                if (best <= Math.Max(0.5, _map.View.Mpp * 12))
                {
                    (lat, lon) = Crs.FromUtm(zone, bp.E, bp.N);
                    nota = $"spigolo della particella {p.Label} (foglio {p.Ref?.FoglioLabel}), a {best:0.0} m dal clic";
                }
            }
        }
        catch { }
        AnnullaCattura();
        _searchStatus.Text = "Punto preso: " + nota + ".";
        fatto(lat, lon, nota);
        _cassiniWin?.Activate();
    }

    private void OpenCassini()
    {
        if (_cassiniWin != null) { _cassiniWin.Activate(); return; }
        _cassiniWin = new CassiniWindow(this);
        _cassiniWin.Closed += (_, _) => { _cassiniWin = null; AggiornaCassini(); };
        _cassiniWin.Show(this);
    }

    private void OpenSister()
    {
        var target = _selList.SelectedItem as SelItem ?? _sel.FirstOrDefault();
        if (!Piattaforma.Windows && target?.F is { } f)
        {
            // fuori da Windows SISTER si apre nel browser: copio i dati da inserire
            string testo = $"{AppServices.Comuni.ByCode(f.Ref?.CodiceComune ?? "")?.Nome ?? f.AdministrativeUnit} – foglio {f.Ref?.FoglioLabel} – particella {f.Label}";
            var cbs = TopLevel.GetTopLevel(this)?.Clipboard; if (cbs != null) _ = cbs.SetTextAsync(testo);
            _ = Dialogs.Info(this, "Visura SISTER", "SISTER si apre nel browser: accedi con SPID o CIE e inserisci i dati dell'immobile (copiati negli appunti):\n\n" + testo);
        }
        Sister.SisterHost.Open(target?.F, S.SisterTieniSessione);
    }
}
