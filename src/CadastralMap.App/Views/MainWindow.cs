using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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

public sealed partial class MainWindow : Window
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private readonly CheckBox _chkCxfMappa = new() { Content = "Geometria dei fogli CXF sulla mappa", FontSize = 12 };
    private readonly CheckBox _chkOi = new() { Content = "Originali d'impianto sulla mappa", FontSize = 12 };
    private readonly Slider _opOi = new() { Minimum = 10, Maximum = 100, Width = 110, VerticalAlignment = VerticalAlignment.Center };
    private StratiWindow? _stratiWin;
    private readonly Panel _mapLayer = new();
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
    /// <summary>Cronometro dell'attesa delle risposte dell'Agenzia, aggiornato ogni secondo.</summary>
    private readonly TextBlock _attesaText = new() { FontSize = 12, IsVisible = false, Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0x60, 0x00)), Margin = new Thickness(8, 0, 0, 0) };
    private readonly DispatcherTimer _attesaTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private TimeSpan _attesaMassima;
    private Avalonia.Controls.Notifications.WindowNotificationManager? _notifiche;

    /// <summary>Avviso a fine di un'attesa lunga dell'Agenzia: notifica nella finestra e, se il programma non è in primo piano, lo segnala nella barra delle applicazioni.</summary>
    private void AvvisoFineAttesa()
    {
        _notifiche ??= new Avalonia.Controls.Notifications.WindowNotificationManager(this)
        { Position = Avalonia.Controls.Notifications.NotificationPosition.TopRight, MaxItems = 2 };
        _notifiche.Show(new Avalonia.Controls.Notifications.Notification("Agenzia delle Entrate",
            "L'attesa è finita: i dati richiesti sono arrivati.", Avalonia.Controls.Notifications.NotificationType.Information, TimeSpan.FromSeconds(8)));
        if (!IsActive) { try { Topmost = true; Topmost = false; } catch { } }
        _searchStatus.Text = "L'Agenzia ha risposto: i dati richiesti sono arrivati.";
    }
    private readonly Border _warn = new() { Background = new SolidColorBrush(Color.FromRgb(0xF2, 0x8C, 0x28)), Padding = new Thickness(8, 2), CornerRadius = new CornerRadius(4), IsVisible = false };
    private readonly TextBlock _warnText = new() { Foreground = Brushes.White, FontWeight = FontWeight.SemiBold, FontSize = 12 };

    // in alto a sinistra
    private readonly ComboBox _fondoBox = new() { Width = 410 };
    private readonly Slider _opacity = new() { Minimum = 0, Maximum = 100, Width = 120, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _btnMisura = new() { Content = "Misura" };

    private (string Id, string Nome)[] Fondi = Array.Empty<(string, string)>();

    private static (string Id, string Nome)[] ElencoFondi()
    {
        var l = new List<(string, string)> { ("auto", "Foto automatica (la più recente)"), ("impianto", "Mappa d'impianto (originali)") };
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
        Title = $"CADASTRAL-MAP {AppServices.VersioneCompleta}";
        Width = 1400; Height = 900; MinWidth = 900; MinHeight = 600;
        WindowState = WindowState.Maximized;
        try { Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://CADASTRAL-MAP/Assets/cadastral-map.ico"))); } catch { }
        // zip dell'Agenzia (originali d'impianto, CXF) trascinati sulla finestra
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            var paths = e.Data.GetFiles()?.Select(f => f.TryGetLocalPath()).Where(p => p != null).Select(p => p!).ToList();
            if (paths is { Count: > 0 }) _ = CaricaFile(paths);
        });

        // ---- mappa
        _map.EsriKeyProvider = () => AppServices.EsriKey;
        _map.FondoScelto = S.FondoPreferito;
        _map.OpacitaCatasto = S.OpacitaCatastoPercento / 100.0;
        ApplicaStrati();
        _map.RimuoviRiempimento = S.FotoSottoParticelle;
        _map.View.SetCenterLatLon(S.UltimoCentroLat, S.UltimoCentroLon);
        _map.View.SetMpp(S.UltimiMetriPerPixel);
        _map.ViewChanged += OnViewChanged;
        _map.ViewSettled += OnViewSettled;
        _map.PointerGround += OnPointerGround;
        _map.PointerLeft += () => { _utmText.Text = "UTM  —"; _gbText.Text = "Gauss-Boaga  —"; };
        _map.GroundClicked += (e, n, ctrl) => _ = OnMapClick(e, n, ctrl);
        AppServices.Ade.RiservaUsata += () => Dispatcher.UIThread.Post(() =>
        {
            // Agenzia ferma: avviso ben visibile, per un minuto
            _statoText.Text = "⚠ L'Agenzia non risponde: dati dalla copia del comune sul computer (possono non essere aggiornati)";
            _statoText.Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xE0, 0x60));
            DispatcherTimer.RunOnce(() => _statoText.Background = null, TimeSpan.FromSeconds(60));
        });
        AppServices.Ade.PreferitaUsata += () => Dispatcher.UIThread.Post(() =>
            _statoText.Text = "Catasto: particelle dalla copia sul computer");
        _map.GroundRightClicked += (e, n) => { if (_map.MisuraAttiva) FineMisura(); else MenuMappa(e, n); };
        _map.FondoCambiato += nome => UpdateFotoText(null);
        AppServices.Ade.StatoCambiato += s => Dispatcher.UIThread.Post(() => UpdateStato(s));

        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        var mapLayer = _mapLayer;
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
            Aggiornamenti.InstallaAllaChiusura();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.F1) { new GuidaWindow().Show(this); e.Handled = true; }
            else if (e.Key == Key.F3) { CambiaOsnap(); e.Handled = true; }
            else if (e.Key == Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { _ = SalvaProgetto(false); e.Handled = true; }
            else if (e.Key == Key.Escape && _presa != null) { AnnullaPresa(); e.Handled = true; }
            else if (e.Key == Key.Escape && _cattura != null) { AnnullaCattura(); e.Handled = true; }
            else if (e.Key == Key.Escape && _appoggio != null) { FineAppoggio(annulla: true); e.Handled = true; }
            else if (e.Key == Key.Escape && (_map.MisuraAttiva || _map.Misura.Count > 0)) { FineMisura(cancella: true); e.Handled = true; }
        };
        Opened += (_, _) =>
        {
            // schermi piccoli (es. 1366×768): la finestra non deve uscire dallo schermo
            var sc = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            if (sc != null)
            {
                var wa = sc.WorkingArea.Size.ToSize(sc.Scaling);
                if (Width > wa.Width || Height > wa.Height) WindowState = WindowState.Maximized;
            }
            _map.Refresh(); UpdatePaper(); _map.Focus();
            AggiornaCassini();
            AggiornaCxf();
            DispatcherTimer.RunOnce(() => _ = ControllaCxfAsync(), TimeSpan.FromSeconds(8));
            DispatcherTimer.RunOnce(() => _ = AggiornaTafAutomatica(), TimeSpan.FromSeconds(90));
            if (AppSettings.Ripristino is { } rip)
                DispatcherTimer.RunOnce(() => _ = Dialogs.Info(this, "Impostazioni ripristinate",
                    "Il file delle impostazioni era rovinato (forse per una chiusura improvvisa o un'interruzione di corrente). " +
                    (rip.DaCopia ? $"Il programma è ripartito dalla copia di sicurezza del {rip.DataCopia:dd/MM/yyyy HH:mm}: agganci, CXF, sviluppi e cartiglio sono quelli di quel momento."
                                 : "Non c'era una copia di sicurezza: il programma riparte con le impostazioni di serie.") +
                    $"\n\nIl file rovinato è stato messo da parte: {rip.FileRovinato}"), TimeSpan.FromSeconds(1.5));
            // fogli CXF rimasti senza aggancio perché l'Agenzia non rispondeva: si riprova dopo l'avvio e ogni 10 minuti
            DispatcherTimer.RunOnce(() => _ = RiprovaAgganciCxfAsync(), TimeSpan.FromSeconds(40));
            var tRiprova = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
            tRiprova.Tick += (_, _) => _ = RiprovaAgganciCxfAsync();
            tRiprova.Start();
            DispatcherTimer.RunOnce(async () =>
            {
                try { if (await TafService.AggiornaVecchieAsync()) { AggiornaFiduciali(); _searchStatus.Text = "Tabella dei punti fiduciali (TAF) aggiornata dal sito dell'Agenzia."; } }
                catch (Exception ex) { CrashLog.Write(ex); }
            }, TimeSpan.FromSeconds(12));
            // controllo degli aggiornamenti su GitHub (una volta al giorno, dopo qualche secondo)
            DispatcherTimer.RunOnce(() => _ = AggiornamentiUi.ControllaAsync(this, false, t => _exportStatus.Text = t, Close), TimeSpan.FromMinutes(1));
            // controllo degli aggiornamenti un minuto dopo l'avvio e poi ogni 30 minuti mentre il programma è aperto
            var tAgg = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
            tAgg.Tick += (_, _) => _ = AggiornamentiUi.ControllaAsync(this, false, t => _exportStatus.Text = t, Close);
            tAgg.Start();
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
            string prima = S.FondoPreferito;
            S.FondoPreferito = id;
            _map.FondoScelto = id;
            _map.ResetFonti();
            UpdateFotoText(null);
            _ = FondoImpianto(prima, id);
        };
        _opacity.Value = S.OpacitaCatastoPercento;
        _opacity.PropertyChanged += (_, e) =>
        {
            if (e.Property != Slider.ValueProperty) return;
            S.OpacitaCatastoPercento = (int)_opacity.Value;
            _map.OpacitaCatasto = _opacity.Value / 100.0;
            _map.InvalidateVisual();
            _stratiWin?.Ricarica();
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
        foreach (var (testo, url) in new[] { ("GitHub", "https://github.com/ic8tem/CADASTRAL-MAP"), ("♥ Ko-fi", "https://ko-fi.com/ic8tem") })
        {
            var bLink = new Button { Content = testo };
            ToolTip.SetTip(bLink, url);
            bLink.Click += (_, _) => Piattaforma.ApriUrl(url);
            row1.Children.Add(bLink);
        }
        var row2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row2.Children.Add(new TextBlock { Text = "Catasto:", VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        row2.Children.Add(_opacity);
        var bGuida = new Button { Content = "Guida" };
        ToolTip.SetTip(bGuida, "Guida del programma, per capitoli (F1)");
        bGuida.Click += (_, _) => new GuidaWindow().Show(this);
        var bProg = new Button { Content = "Progetto" };
        ToolTip.SetTip(bProg, "Salva o riapri il lavoro: particelle, vista, rilievo orientato, frazionamento, misure (Ctrl+S salva)");
        bProg.Click += (_, _) => MenuProgetto(bProg);
        var bDem = new Button { Content = "DEM" };
        ToolTip.SetTip(bDem, "Modello del terreno (TINITALY, Copernicus, SRTM): ombreggiatura, curve di livello, profilo e confronto tra modelli");
        bDem.Click += (_, _) => MenuDem(bDem);
        var bStrati = new Button { Content = "Strati" };
        ToolTip.SetTip(bStrati, "Pannello dei layer: accendi, spegni e regola l'opacità di foto, catasto, CXF, originali, DEM, rilievo, frazionamento e misure");
        bStrati.Click += (_, _) => ApriStrati();
        var bImpianto = new Button { Content = "Impianto" };
        ToolTip.SetTip(bImpianto, "Originali d'impianto (mappe storiche): carica zip, JPG o un'intera cartella, archivio per comune, riorientamento, confronto e ricalco. Gli zip si possono anche trascinare sulla finestra.");
        bImpianto.Click += (_, _) => _ = GestisciOriginali();
        var bCarica = new Button { Content = "Carica file…" };
        ToolTip.SetTip(bCarica, "Carica più file insieme, anche dentro archivi zip, 7z o rar: originali d'impianto, CXF, TAF, DIS, DEM, rilievi DXF/DWG, CSV o libretti Pregeo, progetti. Si possono anche trascinare sulla finestra.");
        bCarica.Click += (_, _) => _ = CaricaFileDialogo();
        row2.Children.Add(bCarica); row2.Children.Add(bStrati); row2.Children.Add(bImpianto); row2.Children.Add(bProg); row2.Children.Add(bDem); row2.Children.Add(bOpt); row2.Children.Add(bSister); row2.Children.Add(bGuida); row2.Children.Add(bInfo);
        _btnMisura.Click += (_, _) => AvviaMisura();
        ToolTip.SetTip(_btnMisura, "Distanza, area e perimetro con clic sulla mappa");
        var bVisura = new Button { Content = "Visura online" };
        ToolTip.SetTip(bVisura, "Visura catastale gratuita sul sito dell'Agenzia (SPID, CIE o CNS)");
        bVisura.Click += (_, _) => _ = VisuraOnline();
        var bOffline = new Button { Content = "Copia sul computer…" };
        ToolTip.SetTip(bOffline, "Particelle del comune salvate sul computer, usate quando il servizio dell'Agenzia non risponde");
        bOffline.Click += (_, _) => _ = GestisciOffline();
        var row3 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row3.Children.Add(new TextBlock { Text = "Strumenti:", VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        var bDxf = new Button { Content = "Rilievo DXF…" };
        ToolTip.SetTip(bDxf, "Sovrappone alla mappa un rilievo in DXF o DWG (coordinate locali, catastali o UTM) orientandolo su tre punti di appoggio, meglio se punti triplici");
        bDxf.Click += (_, _) => _ = RilievoDxf();
        row3.Children.Add(_btnMisura); row3.Children.Add(bVisura); row3.Children.Add(bOffline); row3.Children.Add(bDxf); row3.Children.Add(BottoneAiuto("Rilievo DXF"));
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(row1); panel.Children.Add(row2); panel.Children.Add(row3);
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
        var bFraz = new Button { Content = "Frazionamento…" };
        ToolTip.SetTip(bFraz, "Divide la particella scelta in parti uguali o di superficie assegnata, con linee parallele a una direzione tracciata sulla mappa");
        bFraz.Click += (_, _) => _ = AvviaFrazionamento();
        var bZrn = new Button { Content = "Dati particella…" };
        ToolTip.SetTip(bZrn, "Rischi, terreno, uso del suolo, quotazioni OMI, vincoli della particella (servizio gratuito Zornade, serve un token personale)");
        bZrn.Click += (_, _) => _ = DatiZornade();
        var selBtns = new WrapPanel { Orientation = Orientation.Horizontal };
        var bTm = new Button { Content = "Tipo mappale…" };
        ToolTip.SetTip(bTm, "Analizza il contorno di un fabbricato nuovo o ampliato rispetto alla particella scelta, ai fabbricati dei CXF e all'originale d'impianto; bozza della riga 7");
        bTm.Click += (_, _) => _ = AvviaTipoMappale();
        foreach (var b in new[] { bZoom, bZoomAll, bRemove, bClear, bFraz, BottoneAiuto("Frazionamento"), bTm, BottoneAiuto("Tipi mappali"), bZrn }) { b.Margin = new Thickness(0, 0, 6, 4); b.FontSize = 12; selBtns.Children.Add(b); }

        var p = new StackPanel { Spacing = 6 };
        p.Children.Add(Dialogs.Title("Ricerca catastale"));
        p.Children.Add(_comuneBox);
        p.Children.Add(fpRow);
        p.Children.Add(btnRow);
        // elenco di particelle, indirizzo, ricerche recenti, preferiti
        var bElenco = new Button { Content = "Elenco…", FontSize = 12 };
        ToolTip.SetTip(bElenco, "Incolla un elenco di particelle (es. 4/123, 4/124, 7/12) e selezionale tutte");
        bElenco.Click += (_, _) => _ = CercaElenco();
        var bIndirizzo = new Button { Content = "Indirizzo…", FontSize = 12 };
        ToolTip.SetTip(bIndirizzo, "Cerca una via e un civico e mostra la particella in quel punto (OpenStreetMap)");
        bIndirizzo.Click += (_, _) => _ = CercaIndirizzo();
        var bRecenti = new Button { Content = "Recenti", FontSize = 12 };
        ToolTip.SetTip(bRecenti, "Ultime particelle cercate");
        bRecenti.Click += (_, _) => MenuRecenti(bRecenti);
        var bPref = new Button { Content = "Preferiti", FontSize = 12 };
        ToolTip.SetTip(bPref, "Particelle e zone di lavoro salvate con un nome");
        bPref.Click += (_, _) => MenuPreferiti(bPref);
        var altriRow = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var b in new[] { bElenco, bIndirizzo, bRecenti, bPref }) { b.Margin = new Thickness(0, 0, 6, 0); altriRow.Children.Add(b); }
        p.Children.Add(altriRow);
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

        var exp = new Expander { Header = "Contenuto, originali ed esportazione", HorizontalAlignment = HorizontalAlignment.Stretch };
        var expPanel = new StackPanel { Spacing = 4 };
        foreach (var c in new[] { _chkFondo, _chkVest, _chkNum, _chkCroc, _chkCart }) { c.FontSize = 12; expPanel.Children.Add(c); }
        var chkCxfMappa = _chkCxfMappa;
        chkCxfMappa.IsChecked = S.MostraCxf;
        chkCxfMappa.IsCheckedChanged += (_, _) => { S.MostraCxf = chkCxfMappa.IsChecked == true; _map.MostraCxf = S.MostraCxf; _map.InvalidateVisual(); _stratiWin?.Ricarica(); };
        var chkCxfDxf = new CheckBox { Content = "Nel DXF la geometria dei fogli CXF (dove caricati)", IsChecked = S.DxfUsaCxf, FontSize = 12 };
        chkCxfDxf.IsCheckedChanged += (_, _) => S.DxfUsaCxf = chkCxfDxf.IsChecked == true;
        var chkTaf = new CheckBox { Content = "Fiduciali della TAF sulla mappa (arancio)", IsChecked = S.MostraTaf, FontSize = 12 };
        chkTaf.IsCheckedChanged += (_, _) => { S.MostraTaf = chkTaf.IsChecked == true; S.Save(); AggiornaFiduciali(); };
        expPanel.Children.Add(chkCxfMappa); expPanel.Children.Add(chkCxfDxf); expPanel.Children.Add(chkTaf);
        expPanel.Children.Add(Dialogs.Label("Versione DXF"));
        expPanel.Children.Add(_dxfVersion);
        expPanel.Children.Add(Dialogs.Label("Origine delle coordinate DXF"));
        expPanel.Children.Add(_dxfOrigin);
        expPanel.Children.Add(_dxfBaricentro);
        var chkGeo = new CheckBox { Content = "Posizione geografica nel DXF (GEOLOCALIZZAZIONE di AutoCAD, dal formato 2010)", IsChecked = S.DxfGeolocalizza, FontSize = 12 };
        ToolTip.SetTip(chkGeo, "Scrive nel DXF dove si trova il disegno sulla Terra (griglia locale su ETRS89 / UTM): AutoCAD 2024 la riconosce con il comando GEOLOCALIZZAZIONE e allinea da sola la mappa online di Autodesk.");
        chkGeo.IsCheckedChanged += (_, _) => { S.DxfGeolocalizza = chkGeo.IsChecked == true; S.Save(); };
        expPanel.Children.Add(chkGeo);
        var bCassini = new Button { Content = "Cassini-Soldner: punti fiduciali…", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        bCassini.Click += (_, _) => OpenCassini();
        expPanel.Children.Add(ConAiuto(bCassini, "Coordinate catastali"));
        var bCxf = new Button { Content = "Carica fogli CXF (facoltativo)…", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        ToolTip.SetTip(bCxf, "File CXF scaricati gratis dal servizio \"Consultazione dei fogli di mappa catastale\" dell'Agenzia delle Entrate: aggiungono i punti fiduciali e l'aggancio automatico alle coordinate catastali.");
        bCxf.Click += (_, _) => _ = CaricaCxf();
        expPanel.Children.Add(bCxf);
        var chkOi = _chkOi;
        chkOi.IsChecked = S.MostraOriginali;
        chkOi.IsCheckedChanged += (_, _) => { S.MostraOriginali = chkOi.IsChecked == true; S.Save(); _map.MostraOriginali = S.MostraOriginali; _map.InvalidateVisual(); _stratiWin?.Ricarica(); AggiornaModoCatasto(); };
        var opOi = _opOi;
        opOi.Value = S.OpacitaOriginaliPercento;
        ToolTip.SetTip(opOi, "Trasparenza degli originali d'impianto");
        opOi.PropertyChanged += (_, e) =>
        {
            if (e.Property != Slider.ValueProperty) return;
            S.OpacitaOriginaliPercento = (int)opOi.Value; _map.OpacitaOriginali = opOi.Value / 100.0; _map.InvalidateVisual(); _stratiWin?.Ricarica(); if (_bandaImpianto != null && !_bandaCarico) { _bandaCarico = true; _bandaOpacita.Value = opOi.Value; _bandaCarico = false; }
        };
        var rigaOi = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        rigaOi.Children.Add(chkOi); rigaOi.Children.Add(opOi);
        var chkOiRitaglio = new CheckBox { Content = "Originali ritagliati sul bordo del foglio", IsChecked = S.OriginaliRitaglio, FontSize = 12 };
        ToolTip.SetTip(chkOiRitaglio, "Ogni originale viene tagliato sul bordo del suo foglio (dal CXF caricato o dalla mappa attuale), con qualche metro di margine: i fogli vicini si affiancano invece di coprirsi. Vale anche per PDF e DXF.");
        chkOiRitaglio.IsCheckedChanged += (_, _) => { S.OriginaliRitaglio = chkOiRitaglio.IsChecked == true; S.Save(); _ = ElaboraOriginali(); };
        var chkOiCarta = new CheckBox { Content = "Carta degli originali trasparente (solo inchiostro)", IsChecked = S.OriginaliCartaTrasparente, FontSize = 12 };
        ToolTip.SetTip(chkOiCarta, "Il bianco della carta diventa trasparente: sotto si vede la foto o la mappa, e a bordo foglio l'inchiostro di entrambi i fogli. Vale anche per PDF e DXF.");
        chkOiCarta.IsCheckedChanged += (_, _) => { S.OriginaliCartaTrasparente = chkOiCarta.IsChecked == true; S.Save(); _ = ElaboraOriginali(); };
        expPanel.Children.Add(rigaOi);
        expPanel.Children.Add(chkOiRitaglio);
        expPanel.Children.Add(chkOiCarta);
        var chkOiBianca = new CheckBox { Content = "Carta degli originali bianca (via il giallo, il rosso dei fabbricati resta)", IsChecked = S.OriginaliCartaBianca, FontSize = 12 };
        ToolTip.SetTip(chkOiBianca, "Il giallo e le macchie del foglio antico diventano bianco, zona per zona; l'inchiostro e le campiture rosse dei fabbricati restano come sono. Con la carta trasparente il rosso resta pieno. Vale anche per PDF, DXF e Google Earth.");
        chkOiBianca.IsCheckedChanged += (_, _) => { S.OriginaliCartaBianca = chkOiBianca.IsChecked == true; S.Save(); _ = ElaboraOriginali(); };
        expPanel.Children.Add(chkOiBianca);
        var chkLinee = new CheckBox { Content = "Sopra gli originali, catasto attuale a sole linee", IsChecked = S.CatastoSoloLineeSuOriginali, FontSize = 12 };
        ToolTip.SetTip(chkLinee, "Con gli originali d'impianto sulla mappa, il catasto attuale perde i riempimenti (particelle, fabbricati, strade): restano confini, numeri e simboli sopra l'originale, per vedere cosa è cambiato e se gli allineamenti coincidono.");
        var chkRosse = new CheckBox { Content = "Linee del catasto attuale in rosso", IsChecked = S.CatastoLineeRosse, FontSize = 12, Margin = new Thickness(20, 0, 0, 0) };
        chkLinee.IsCheckedChanged += (_, _) => { S.CatastoSoloLineeSuOriginali = chkLinee.IsChecked == true; chkRosse.IsEnabled = S.CatastoSoloLineeSuOriginali; S.Save(); AggiornaModoCatasto(); };
        chkRosse.IsCheckedChanged += (_, _) => { S.CatastoLineeRosse = chkRosse.IsChecked == true; S.Save(); AggiornaModoCatasto(); };
        chkRosse.IsEnabled = S.CatastoSoloLineeSuOriginali;
        expPanel.Children.Add(chkLinee);
        expPanel.Children.Add(chkRosse);
        var voCamp = new[] { "azzurro", "verde", "viola", "grigio", "nessuna", "arancio" };
        var cbCamp = new ComboBox { ItemsSource = new[] { "azzurre", "verdi", "viola", "grigie", "nessuna campitura", "arancio (come la mappa)" }, SelectedIndex = Math.Max(0, Array.IndexOf(voCamp, S.CampituraFabbricatiAttuali)), FontSize = 12, MinWidth = 170 };
        cbCamp.SelectionChanged += (_, _) => { if (cbCamp.SelectedIndex >= 0) { S.CampituraFabbricatiAttuali = voCamp[cbCamp.SelectedIndex]; S.Save(); AggiornaModoCatasto(); } };
        var rigaCamp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(20, 0, 0, 0) };
        rigaCamp.Children.Add(new TextBlock { Text = "Campiture dei fabbricati attuali:", FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        rigaCamp.Children.Add(cbCamp);
        ToolTip.SetTip(rigaCamp, "Sopra gli originali, i fabbricati di oggi in un colore diverso dal rosso dei fabbricati dell'impianto");
        expPanel.Children.Add(rigaCamp);
        var chkOiDxf = new CheckBox { Content = "Nel DXF gli originali d'impianto (layer ORIGINALE_IMPIANTO)", IsChecked = S.OriginaliNelDxf, FontSize = 12 };
        chkOiDxf.IsCheckedChanged += (_, _) => { S.OriginaliNelDxf = chkOiDxf.IsChecked == true; S.Save(); };
        expPanel.Children.Add(chkOiDxf);
        var bOi = new Button { Content = "Originali d'impianto…", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        ToolTip.SetTip(bOi, "Mappe storiche dell'impianto (JPG + JGW dell'Agenzia): caricarle, vederle, nasconderle");
        bOi.Click += (_, _) => _ = GestisciOriginali();
        var wOi = ConAiuto(bOi, "Originali d'impianto");
        expPanel.Children.Add(wOi);
        var bRil = new Button { Content = "Rilievo sui punti fiduciali (CSV, Pregeo)…", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        ToolTip.SetTip(bRil, "Rototraslazione ai minimi quadrati di un rilievo sui fiduciali della TAF: CSV (nome;x;y;z;note) o libretto Pregeo (.dat, PDF di Pregeo)");
        bRil.Click += (_, _) => _ = RilievoSuFiduciali();
        var bTaf = new Button { Content = "Punti fiduciali TAF (Agenzia)…", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        ToolTip.SetTip(bTaf, "Tabella Attuale dei punti Fiduciali: le coordinate ufficiali di tutti i fiduciali della provincia, gratuita e aggiornata ogni mese dall'Agenzia delle Entrate.");
        bTaf.Click += (_, _) => _ = GestisciTaf();
        expPanel.Children.Add(ConAiuto(bTaf, "Punti fiduciali"));
        expPanel.Children.Add(ConAiuto(bRil, "Rilievo sui punti fiduciali"));
        // il pannello diviso in tre schede: Mappa, Originali d'impianto, Esportazione
        var inOriginali = new HashSet<Control> { rigaOi, chkOiRitaglio, chkOiCarta, chkOiBianca, chkLinee, chkRosse, rigaCamp, wOi };
        var inEsportazione = new HashSet<Control> { chkCxfDxf, _dxfVersion, _dxfOrigin, _dxfBaricentro, chkGeo, chkOiDxf };
        var figli = expPanel.Children.ToList();
        expPanel.Children.Clear();
        var pMappa = new StackPanel { Spacing = 4, Margin = new Thickness(0, 6, 0, 0) };
        var pOri = new StackPanel { Spacing = 4, Margin = new Thickness(0, 6, 0, 0) };
        var pEsp = new StackPanel { Spacing = 4, Margin = new Thickness(0, 6, 0, 0) };
        for (int i = 0; i < figli.Count; i++)
        {
            var c = figli[i];
            // un'etichetta va nella scheda del controllo che la segue
            var rif = c is TextBlock && i + 1 < figli.Count ? figli[i + 1] : c;
            (inOriginali.Contains(rif) ? pOri : inEsportazione.Contains(rif) ? pEsp : pMappa).Children.Add(c);
        }
        exp.Content = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = "Mappa", FontSize = 13, Content = pMappa },
                new TabItem { Header = "Originali", FontSize = 13, Content = pOri },
                new TabItem { Header = "Esportazione", FontSize = 13, Content = pEsp },
            },
        };

        var btns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 6 };
        btns.Children.Add(_btnPdf);
        Grid.SetColumn(_btnDxf, 1); btns.Children.Add(_btnDxf);
        var btnKmz = new Button { Content = "Esporta per Google Earth (KMZ)…", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(btnKmz, "Particelle, fogli, fiduciali, mappa catastale e originali della zona inquadrata in un file KMZ da aprire in Google Earth");
        btnKmz.Click += (_, _) => _ = ExportKmz();
        btns.RowDefinitions = new RowDefinitions("Auto,Auto"); btns.RowSpacing = 6;
        Grid.SetRow(btnKmz, 1); Grid.SetColumnSpan(btnKmz, 2); btns.Children.Add(btnKmz);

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
        // la scala a video si imposta con un clic sul suo testo
        var scalaBtn = new Button { Content = _scaleText, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(2, 0), Cursor = new Cursor(StandardCursorType.Hand) };
        ToolTip.SetTip(scalaBtn, "Clic per impostare la scala a video (per esempio 1:1000)");
        scalaBtn.Click += async (_, _) => await ImpostaScalaVideo();
        left.Children.Add(_csText); left.Children.Add(_csSep); left.Children.Add(scalaBtn);
        DockPanel.SetDock(left, Dock.Left);
        bar.Children.Add(left);
        _warn.Child = _warnText;
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(_warn);
        right.Children.Add(BuildFotoButton());
        right.Children.Add(Sep());
        right.Children.Add(_statoDot);
        right.Children.Add(_statoText);
        right.Children.Add(_attesaText);
        var interrompi = new Button { Content = "Interrompi", IsVisible = false, Padding = new Thickness(8, 1), FontSize = 12 };
        ToolTip.SetTip(interrompi, "Smette di aspettare l'Agenzia: il programma continua con i dati che ha (e con la copia sul computer, se c'è)");
        interrompi.Click += (_, _) =>
        {
            HttpFetcher.InterrompiTutto();
            _attesaMassima = TimeSpan.Zero;
            _searchStatus.Text = "Attesa dell'Agenzia interrotta: il programma continua con i dati che ha.";
        };
        right.Children.Add(interrompi);
        _attesaTimer.Tick += (_, _) =>
        {
            var (n, t) = HttpFetcher.InAttesa("agenziaentrate");
            interrompi.IsVisible = n > 0 && t.TotalSeconds >= 5;
            if (n > 0 && t > _attesaMassima) _attesaMassima = t;
            if (n == 0 && _attesaMassima.TotalSeconds >= 30)
            {
                // fine di un'attesa lunga: avviso, utile se nel frattempo si lavora in un'altra finestra
                _attesaMassima = TimeSpan.Zero;
                AvvisoFineAttesa();
            }
            if (n == 0 || t.TotalSeconds < 1.5) { _attesaText.IsVisible = false; return; }
            _attesaText.Text = $"⏱ attendo l'Agenzia da {t.TotalSeconds:0} s" + (n > 1 ? $" ({n} richieste)" : "") +
                               (t.TotalSeconds >= 20 ? " – il servizio è lento, riprovo da solo" : "");
            _attesaText.IsVisible = true;
        };
        _attesaTimer.Start();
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

    /// <summary>Chiede la scala a video e la applica lasciando fermo il centro della mappa.</summary>
    private async Task ImpostaScalaVideo()
    {
        var t = await Dialogs.Input(this, "Scala a video",
            "Scala a video 1: (per esempio 500, 1000, 2000). Lo schermo ha un pixel di " + S.PixelSchermoMm.ToString("0.000", It) +
            " mm: se con un righello la scala non torna, tarala in Opzioni → Generale.", RoundScale(_map.ScalaVideo).ToString("0", It));
        if (t == null) return;
        var s = t.Trim().Replace("1:", "").Replace(".", "").Replace(" ", "");
        if (!double.TryParse(s, NumberStyles.Float, It, out var v) || v < 50 || v > 5_000_000)
        {
            await Dialogs.Info(this, "Scala a video", "Scrivi una scala tra 1:50 e 1:5.000.000, per esempio 1000.");
            return;
        }
        _map.ImpostaScalaVideo(v);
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
        AggiornaModoCatasto(); // catasto a linee e banda del confronto solo dove ci sono originali sulla mappa
        if (_map.AgganciaMappa && (_map.MisuraAttiva || _presa != null || _appoggio != null)) _ = AggiornaVerticiAggancio(false);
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
        _fotoText.Text = _map.FondoScelto == "impianto" ? "Fondo: mappa d'impianto"
            : s == null ? "Fondo: nessuno"
            : s.Id == "esri" ? (_lastEsri != null ? $"Foto: Esri – {_lastEsri.Fornitore} {_lastEsri.Data}, {_lastEsri.Risoluzione}" : "Foto: Esri World Imagery")
            : s.TestoBarra != null ? s.TestoBarra
            : s.Id == "agea2012" ? "Foto: AGEA 2012 (Geoportale Nazionale)"
            : s.Id == "s2" ? "Foto: Sentinel-2 2025 (10 m)"
            : "Mappa: OpenStreetMap";
        _fotoText.Text += "  ▾";
    }

    private DateTime? _ultimaRispostaOk;

    /// <summary>Stato dei servizi dell'Agenzia nella barra in basso, con l'ora dell'ultima risposta riuscita (mai finestre per gli errori di rete).</summary>
    private void UpdateStato(StatoServizio s)
    {
        if (s == StatoServizio.Ok) _ultimaRispostaOk = DateTime.Now;
        string ultima = _ultimaRispostaOk is DateTime t ? $" – ultima risposta alle {t:HH:mm}" : "";
        (_statoDot.Fill, _statoText.Text) = s switch
        {
            StatoServizio.Ok => ((IBrush)new SolidColorBrush(Color.FromRgb(0x2E, 0xA0, 0x43)), "Catasto: in linea"),
            StatoServizio.Lento => (new SolidColorBrush(Color.FromRgb(0xE0, 0xA8, 0x00)), "Catasto: lento" + ultima),
            StatoServizio.NonRaggiungibile => (new SolidColorBrush(Color.FromRgb(0xD0, 0x30, 0x30)), "Catasto: non raggiungibile, riprovo da solo" + ultima),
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

    /// <summary>Miglioria proposta da Claude: coordinate del punto in tutti i sistemi, con l'ondulazione del geoide EGM2008.</summary>
    private async Task InfoPunto(double e, double n)
    {
        int z = _map.View.Zone;
        var (la, lo) = Crs.FromUtm(z, e, n);
        var inv = CultureInfo.InvariantCulture;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Gradi (ETRF2000): {la.ToString("0.000000", inv)}, {lo.ToString("0.000000", inv)}");
        sb.AppendLine($"UTM fuso {z} (ETRF2000): E {e.ToString("0.00", inv)}  N {n.ToString("0.00", inv)}");
        try { sb.AppendLine($"MGRS: {Mgrs.Da(la, lo)}"); } catch (ArgumentOutOfRangeException) { }
        var cache = new Dictionary<string, (Helmert2D, int)?>();
        if (_comune != null && int.TryParse(_foglioBox.Text?.Trim(), out var fg) && AggancioPer(_comune.Codice, fg, cache) is { } ag)
        {
            var (ue, un) = Crs.ToUtm(ag.Zona, la, lo); var (ec, nc) = ag.H.Applica(ue, un);
            sb.AppendLine($"Catastali (Cassini-Soldner, foglio {fg}): Y {ec.ToString("0.00", inv)}  X {nc.ToString("0.00", inv)}");
        }
        if (_map.Dem is { } dm && dm.Quota(la, lo) is double qd) sb.AppendLine($"Quota dal DEM {dm.Nome}: {qd.ToString("0.0", inv)} m ({Dem.NomeRiferimento(dm.Riferimento)})");
        var geo = GeoideService.Corrente;
        if (geo?.Ondulazione(la, lo) is double nGeo)
            sb.AppendLine($"\nOndulazione del geoide EGM2008: N = {nGeo.ToString("0.00", inv)} m\nquota sul livello del mare ≈ quota ellissoidica GNSS − {nGeo.ToString("0.00", inv)} m\n(il geoide ufficiale italiano ITALGEO2005 dell'IGM può differire di qualche decimetro)");
        else sb.AppendLine("\nGeoide EGM2008 non ancora scaricato.");
        var r = await Dialogs.Ask(this, "Coordinate del punto", sb.ToString(), "Copia", geo == null ? "Scarica il geoide EGM2008…" : "Carica un altro geoide (.pgm/.zip)…", "Chiudi");
        if (r == "Copia") { var cb = TopLevel.GetTopLevel(this)?.Clipboard; if (cb != null) await cb.SetTextAsync(sb.ToString()); }
        else if (r == "Scarica il geoide EGM2008…")
        {
            try
            {
                var g = await GeoideService.ScaricaEgm2008Async(new Progress<string>(x => _searchStatus.Text = x), CancellationToken.None);
                _searchStatus.Text = $"Geoide {g.Nome} pronto (ritaglio dell'Italia).";
                await InfoPunto(e, n);
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or IOException or InvalidDataException or TaskCanceledException)
            {
                _searchStatus.Text = "";
                await Dialogs.Info(this, "Geoide", "Download non riuscito: " + ex.Message + $"\n\nPuoi scaricare a mano egm2008-2_5.zip da GeographicLib ({GeoideService.UrlEgm2008}) e caricarlo da qui.");
            }
        }
        else if (r != null && r.StartsWith("Carica"))
        {
            var fs = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Geoide (grigliato PGM di GeographicLib)",
                FileTypeFilter = new[] { new FilePickerFileType("Geoide PGM") { Patterns = new[] { "*.pgm", "*.zip" } } },
            });
            var pth = fs.FirstOrDefault()?.TryGetLocalPath();
            if (pth == null) return;
            try { var g = await Task.Run(() => GeoideService.DaFile(pth)); _searchStatus.Text = $"Geoide {g.Nome} caricato."; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or EndOfStreamException) { await Dialogs.Info(this, "Geoide", "File non valido: " + ex.Message); }
        }
    }

    // ================================================================== ricerca

    private void SetComune(Comune c)
    {
        _comune = c;
        AggiornaFiduciali();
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
            RicordaRicerca(c.Codice, sez, foglioText, partText);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _searchStatus.Text = ex.Message;
        }
    }

    private void RicordaRicerca(string comune, string sez, string foglio, string part)
    {
        string k = $"{comune}|{sez}|{foglio.Trim()}|{part.Trim()}";
        S.UltimeRicerche.RemoveAll(x => string.Equals(x, k, StringComparison.OrdinalIgnoreCase));
        S.UltimeRicerche.Insert(0, k);
        if (S.UltimeRicerche.Count > 20) S.UltimeRicerche.RemoveRange(20, S.UltimeRicerche.Count - 20);
        S.Save();
    }

    /// <summary>Cerca più particelle dello stesso comune: "4/123, 4/124", una per riga o "foglio particella".</summary>
    private async Task CercaElenco()
    {
        var c = _comune ?? AppServices.Comuni.Resolve(_comuneBox.Text ?? "");
        if (c == null) { await Dialogs.Info(this, "Elenco di particelle", "Scegli prima il comune."); return; }
        var t = await Dialogs.Input(this, "Elenco di particelle",
            $"Particelle di {c.Nome}: foglio/particella separate da virgole o una per riga (es. 4/123, 4/124, 7/12). Per il foglio già scritto nella ricerca basta il numero di particella.",
            "", multiriga: true);
        if (string.IsNullOrWhiteSpace(t)) return;
        string sez = _sezioneBox.IsVisible ? (_sezioneBox.SelectedItem as string ?? "") : "";
        var voci = new List<(string F, string P)>();
        foreach (var tok in t.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var m = System.Text.RegularExpressions.Regex.Match(tok.Trim(), @"^(?:(\w+)\s*[/\- ]\s*)?(\w+)$");
            if (!m.Success) continue;
            string f = m.Groups[1].Success ? m.Groups[1].Value : (_foglioBox.Text ?? "").Trim();
            if (f.Length == 0) continue;
            voci.Add((f, m.Groups[2].Value));
        }
        if (voci.Count == 0) { await Dialogs.Info(this, "Elenco di particelle", "Nessuna particella riconosciuta (es. 4/123)."); return; }
        var ct = NewSearchCts();
        var trovate = new List<CadFeature>(); var errori = new List<string>();
        int i = 0;
        foreach (var (f, pa) in voci)
        {
            i++;
            _searchStatus.Text = $"Cerco {i}/{voci.Count}: foglio {f} particella {pa}…";
            try
            {
                var (p, _) = await Task.Run(() => AppServices.Catasto.TrovaParticellaAsync(c, sez, f, pa, ct, null, false), ct);
                AddSelection(p); trovate.Add(p); RicordaRicerca(c.Codice, sez, f, pa);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { errori.Add($"{f}/{pa}: {ex.Message}"); }
        }
        if (trovate.Count > 0) FitTo(trovate);
        _searchStatus.Text = $"Selezionate {trovate.Count} di {voci.Count} particelle.";
        if (errori.Count > 0) await Dialogs.Info(this, "Elenco di particelle", "Non trovate:\n" + string.Join("\n", errori.Take(30)));
    }

    private static readonly System.Net.Http.HttpClient Geocoder = CreaGeocoder();
    private static System.Net.Http.HttpClient CreaGeocoder()
    {
        var h = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("CADASTRAL-MAP/1.0 (+https://github.com/ic8tem/CADASTRAL-MAP)");
        return h;
    }

    /// <summary>Indirizzo → punto (Nominatim di OpenStreetMap) → particella in quel punto.</summary>
    private async Task CercaIndirizzo()
    {
        var c = _comune ?? AppServices.Comuni.Resolve(_comuneBox.Text ?? "");
        var t = await Dialogs.Input(this, "Ricerca per indirizzo", "Via e numero civico" + (c != null ? $" (nel comune di {c.Nome})" : ", comune") +
            ",\noppure coordinate in gradi (40.5506, 14.2426) o un riferimento MGRS (33TVE 35870 89146):", "");
        if (string.IsNullOrWhiteSpace(t)) return;
        (string Nome, double Lat, double Lon)? diretto = null;
        // Miglioria proposta da Claude: coordinate geografiche o MGRS al posto dell'indirizzo
        var mg = System.Text.RegularExpressions.Regex.Match(t.Trim(), @"^(-?\d{1,2}(?:\.\d+)?)\s*[,;\s]\s*(-?\d{1,3}(?:\.\d+)?)$");
        if (mg.Success) diretto = (t.Trim(), double.Parse(mg.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(mg.Groups[2].Value, CultureInfo.InvariantCulture));
        else if (Mgrs.Leggi(t) is { } pm) diretto = ("MGRS " + t.Trim().ToUpperInvariant(), pm.Lat, pm.Lon);
        if (diretto is { } dd) { await VaiAlPunto(dd); return; }
        string q = c != null && !t.Contains(c.Nome, StringComparison.OrdinalIgnoreCase) ? $"{t}, {c.Nome}" : t;
        _searchStatus.Text = "Cerco l'indirizzo (OpenStreetMap)…";
        var ris = new List<(string Nome, double Lat, double Lon)>();
        try
        {
            var url = "https://nominatim.openstreetmap.org/search?format=jsonv2&countrycodes=it&limit=6&q=" + Uri.EscapeDataString(q);
            using var doc = System.Text.Json.JsonDocument.Parse(await Geocoder.GetStringAsync(url));
            foreach (var el in doc.RootElement.EnumerateArray())
                ris.Add((el.GetProperty("display_name").GetString() ?? "",
                         double.Parse(el.GetProperty("lat").GetString()!, CultureInfo.InvariantCulture), double.Parse(el.GetProperty("lon").GetString()!, CultureInfo.InvariantCulture)));
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or FormatException)
        {
            _searchStatus.Text = "";
            await Dialogs.Info(this, "Ricerca per indirizzo", "Il servizio di ricerca degli indirizzi non risponde: riprova più tardi.");
            return;
        }
        _searchStatus.Text = "";
        if (ris.Count == 0) { await Dialogs.Info(this, "Ricerca per indirizzo", "Indirizzo non trovato."); return; }
        var scelta = ris[0];
        if (ris.Count > 1)
        {
            var nomi = ris.Select((r, i) => $"{i + 1}. {r.Nome}").ToList();
            var sc = await Dialogs.Scelte(this, "Ricerca per indirizzo", "Più risultati: scegli quello giusto.", Array.Empty<(string, bool, bool)>(), "Indirizzo:", nomi, 0);
            if (sc is not { } s0) return;
            scelta = ris[Math.Max(0, s0.Voce)];
        }
        await VaiAlPunto(scelta);
    }

    private async Task VaiAlPunto((string Nome, double Lat, double Lon) scelta)
    {
        _map.View.SetCenterLatLon(scelta.Lat, scelta.Lon);
        _map.View.SetMpp(0.25);
        _map.Refresh();
        _searchStatus.Text = "Identifico la particella…";
        var (p, _) = await Task.Run(() => AppServices.Ade.IdentifyAsync(scelta.Lon, scelta.Lat, CancellationToken.None));
        if (p == null) { _searchStatus.Text = "Indirizzo trovato, ma nessuna particella nel punto (può essere sulla strada): clicca sulla particella."; return; }
        _map.Identificata = p;
        _map.InvalidateVisual();
        _searchStatus.Text = $"{scelta.Nome}: Fg. {p.Ref?.FoglioLabel} part. {p.Label} (la posizione degli indirizzi è indicativa). Ctrl+clic per aggiungerla alla selezione.";
    }

    private void MenuRecenti(Control dove)
    {
        var voci = new List<Control>();
        foreach (var k in S.UltimeRicerche)
        {
            var c = k.Split('|');
            if (c.Length < 4) continue;
            var com = AppServices.Comuni.ByCode(c[0]);
            if (com == null) continue;
            var mi = new MenuItem { Header = $"{com.Nome} – Fg. {c[2]} part. {c[3]}" };
            mi.Click += (_, _) => { SetComune(com); _comuneBox.Text = com.Nome; _foglioBox.Text = c[2]; _partBox.Text = c[3]; _ = Search(add: false, bypass: false); };
            voci.Add(mi);
        }
        if (voci.Count == 0) voci.Add(new MenuItem { Header = "Nessuna ricerca recente", IsEnabled = false });
        else
        {
            var cancella = new MenuItem { Header = "Svuota l'elenco" };
            cancella.Click += (_, _) => { S.UltimeRicerche.Clear(); S.Save(); };
            voci.Add(new Separator()); voci.Add(cancella);
        }
        new ContextMenu { ItemsSource = voci, Placement = PlacementMode.Bottom }.Open(dove);
    }

    private void MenuPreferiti(Control dove)
    {
        var voci = new List<Control>();
        var salva = new MenuItem { Header = "Salva la selezione e la vista come preferito…" };
        salva.Click += async (_, _) =>
        {
            var nome = await Dialogs.Input(this, "Preferiti", "Nome del preferito (es. Pratica Rossi, Marina Grande):",
                _sel.Count > 0 ? $"Fg. {_sel[0].F.Ref?.FoglioLabel} part. {string.Join("-", _sel.Select(x => x.F.Label))}" : "");
            if (string.IsNullOrWhiteSpace(nome)) return;
            var (lat, lon) = _map.View.CenterLatLon;
            S.Preferiti.RemoveAll(x => string.Equals(x.Nome, nome.Trim(), StringComparison.OrdinalIgnoreCase));
            S.Preferiti.Add(new Preferito
            {
                Nome = nome.Trim(), Comune = _comune?.Codice ?? _sel.FirstOrDefault()?.F.Ref?.CodiceComune ?? "",
                Particelle = _sel.Select(x => $"{x.F.Ref?.Sezione}|{x.F.Ref?.FoglioLabel}|{x.F.Label}").ToList(),
                Lat = lat, Lon = lon, Mpp = _map.View.Mpp,
            });
            S.Save();
            _searchStatus.Text = $"Preferito \"{nome.Trim()}\" salvato.";
        };
        voci.Add(salva);
        if (S.Preferiti.Count > 0) voci.Add(new Separator());
        foreach (var pf in S.Preferiti.OrderBy(x => x.Nome, StringComparer.CurrentCulture).ToList())
        {
            var mi = new MenuItem { Header = pf.Nome + (pf.Particelle.Count > 0 ? $" ({pf.Particelle.Count} part.)" : "") };
            var apri = new MenuItem { Header = "Apri" };
            apri.Click += (_, _) => _ = ApriPreferito(pf);
            var togli = new MenuItem { Header = "Elimina" };
            togli.Click += (_, _) => { S.Preferiti.Remove(pf); S.Save(); };
            mi.ItemsSource = new Control[] { apri, togli };
            voci.Add(mi);
        }
        new ContextMenu { ItemsSource = voci, Placement = PlacementMode.Bottom }.Open(dove);
    }

    private async Task ApriPreferito(Preferito pf)
    {
        var com = AppServices.Comuni.ByCode(pf.Comune);
        if (com != null) { SetComune(com); _comuneBox.Text = com.Nome; }
        _map.View.SetCenterLatLon(pf.Lat, pf.Lon);
        if (pf.Mpp > 0) _map.View.SetMpp(pf.Mpp);
        _map.Refresh();
        if (com == null || pf.Particelle.Count == 0) return;
        _sel.Clear();
        var ct = NewSearchCts();
        foreach (var k in pf.Particelle)
        {
            var c = k.Split('|');
            if (c.Length < 3) continue;
            try { var (p, _) = await Task.Run(() => AppServices.Catasto.TrovaParticellaAsync(com, c[0], c[1], c[2], ct, null, false), ct); AddSelection(p); }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { CrashLog.Write(ex); }
        }
        _searchStatus.Text = $"Preferito \"{pf.Nome}\": {_sel.Count} particelle.";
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
        if (_presa != null) { await RisolviPresa(e, n); return; }
        if (_cattura != null) { await CatturaSuMappa(e, n); return; }
        if (_confrontoSuperfici) { _confrontoSuperfici = false; await ConfrontaSuperfici(e, n); return; }
        if (_appoggio != null) { await ClicAppoggio(e, n); return; }
        if (_map.MisuraAttiva)
        {
            // aggancio (osnap): primo punto per chiudere l'area, vertici della mappa se attivo
            if (_dopoMisura == null && _map.Aggancio(_map.SchermoDaUtm(e, n)) is { } ag)
            {
                if (ag.Tipo == 1) { FineMisura(); return; }
                (e, n) = (ag.E, ag.N);
            }
            _map.Misura.Add((e, n)); _map.InvalidateVisual();
            if (_dopoMisura == null && _map.AgganciaMappa) _ = AggiornaVerticiAggancio(false);
            if (_dopoMisura != null && _map.Misura.Count >= _puntiDopoMisura) { var k = _dopoMisura; _dopoMisura = null; FineMisura(); await k(); return; }
            AggiornaTestoMisura(); return;
        }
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
                _ = MostraDatiParticella(p);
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

    private ExportRequest? BuildRequest(int scala, BBox? estensione = null, StyleSet? stili = null, bool senzaImmagini = false)
    {
        var src = _map.SorgenteFondo();
        return new ExportRequest
        {
            Zone = _map.View.Zone,
            Extent = estensione ?? _map.View.Extent,
            Scala = scala,
            Stili = stili ?? S.Stile,
            Selezione = _sel.Select(s => s.F).ToList(),
            Fondo = src,
            FondoDescrizione = FondoDescrizione(),
            IncludiFondo = !senzaImmagini && _chkFondo.IsChecked == true && src != null,
            IncludiVestizioni = !senzaImmagini && _chkVest.IsChecked == true,
            Numeri = _chkNum.IsChecked == true,
            Crocette = _chkCroc.IsChecked == true,
            Cartiglio = _chkCart.IsChecked == true,
            Angolo = S.AngoloCartiglio,
            CartiglioSemitrasparente = S.CartiglioSemitrasparente,
            RedattoDa = S.RedattoDa,
            RigaSistemaCatastale = RigaSistemaCatastale(),
            Intestazione = S.CartiglioIntestazione,
            Committente = S.CartiglioCommittente,
            Pratica = S.CartiglioPratica,
            Note = S.CartiglioNote,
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
        if (!await SceltaStrati("PDF")) return;
        // estratto di mappa: elementi da aggiungere a richiesta e formato fisso del foglio
        bool oiInVista = S.MostraOriginali && OriginaliInVista();
        var opz = await Dialogs.Scelte(this, "Estratto di mappa in PDF", "Cosa aggiungere alla tavola:", new[]
        {
            ("Rilievo DXF orientato e punti di appoggio", _pdfRilievo, _rilievo != null),
            ("Tabella delle superfici (particelle selezionate e parti del frazionamento)", _pdfTabella, _sel.Count > 0 || _ultimoFraz != null),
            ("Formato fisso: la tavola ha la misura del foglio, centrata sulla vista", _pdfFormato, true),
            ("Tavola in più: originale d'impianto da solo", _pdfTavolaOi, oiInVista),
            ("Tavola in più: confronto (originale sotto, catasto attuale in rosso)", _pdfTavolaConfronto, oiInVista),
        }, "Formato:", FormatiFissi, _pdfFormatoVoce);
        if (opz is not { } o) return;
        (_pdfRilievo, _pdfTabella, _pdfFormato, _pdfFormatoVoce) = (o.Scelte[0] && _rilievo != null, o.Scelte[1], o.Scelte[2], Math.Max(0, o.Voce));
        (_pdfTavolaOi, _pdfTavolaConfronto) = (o.Scelte[3] && oiInVista, o.Scelte[4] && oiInVista);
        BBox? estFisso = null;
        if (_pdfFormato)
        {
            if (_pdfFormatoVoce >= MisureFormati.Length)
            {
                var t = await Dialogs.Input(this, "Formato su misura", "Larghezza × altezza del foglio in millimetri (per esempio 500 x 700):",
                    $"{_pdfSuMisura.W.ToString("0", It)} x {_pdfSuMisura.H.ToString("0", It)}");
                if (t == null) return;
                var pz = t.ToLowerInvariant().Replace("×", "x").Split('x', StringSplitOptions.TrimEntries);
                if (pz.Length != 2 || !double.TryParse(pz[0], NumberStyles.Float, It, out var lw) || !double.TryParse(pz[1], NumberStyles.Float, It, out var lh)
                    || lw < 50 || lh < 50 || lw > 5000 || lh > 5000)
                { await Dialogs.Info(this, "Formato su misura", "Scrivi due misure tra 50 e 5000 mm, per esempio 500 x 700."); return; }
                _pdfSuMisura = (lw, lh);
            }
            var (wmm, hmm) = _pdfFormatoVoce < MisureFormati.Length ? MisureFormati[_pdfFormatoVoce] : _pdfSuMisura;
            var ex = _map.View.Extent;
            double cxm = (ex.MinX + ex.MaxX) / 2, cym = (ex.MinY + ex.MaxY) / 2, wm = wmm / 1000 * scala.Value, hm = hmm / 1000 * scala.Value;
            estFisso = new BBox(cxm - wm / 2, cym - hm / 2, cxm + wm / 2, cym + hm / 2);
        }
        else if (!await PreChecks(scala.Value, pdf: true)) return;
        var req = BuildRequest(scala.Value, estFisso)!;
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
            AggiungiAlModelloPdf(model);
            AggiungiLegenda(model);
            var tavole = new List<ExportModel> { model };
            if (_pdfTavolaOi || _pdfTavolaConfronto)
            {
                ExportMsg("Preparo le tavole dell'originale d'impianto…");
                if (_pdfTavolaOi)
                {
                    var t2 = await Task.Run(() => ExportService.BuildModelAsync(BuildRequest(scala.Value, estFisso, null, true)!, true, progress, ct), ct);
                    t2.Particelle.Clear(); t2.LineeCxf.Clear(); t2.TestiCxf.Clear();
                    AggiungiAlModelloPdf(t2, soloOriginali: true);
                    t2.OpacitaOriginali = 1;
                    if (t2.RigheCartiglio.Count > 0) t2.RigheCartiglio[0] = "ORIGINALE D'IMPIANTO";
                    AggiungiLegenda(t2);
                    tavole.Add(t2);
                }
                if (_pdfTavolaConfronto)
                {
                    var rossi = S.Stile.Clone("Confronto");
                    rossi.Particelle.Colore = "#E00000"; rossi.Numeri.Colore = "#E00000";
                    var t3 = await Task.Run(() => ExportService.BuildModelAsync(BuildRequest(scala.Value, estFisso, rossi, true)!, true, progress, ct), ct);
                    AggiungiAlModelloPdf(t3, soloOriginali: true);
                    t3.OpacitaOriginali = 1;
                    if (t3.RigheCartiglio.Count > 0) t3.RigheCartiglio[0] = "CONFRONTO CON L'ORIGINALE D'IMPIANTO";
                    AggiungiLegenda(t3);
                    tavole.Add(t3);
                }
            }
            ExportMsg("Scrivo il PDF…");
            await Task.Run(() => { using var fs = File.Create(path); PdfExporter.Export(tavole, fs); }, ct);
            SetBusy(false, $"PDF salvato: {Path.GetFileName(path)}");
            var r = await Dialogs.Ask(this, "PDF esportato",
                $"Foglio {PaperSize.Descrivi(model.PaperWidthMm / 10, model.PaperHeightMm / 10)} in scala 1:{scala.Value.ToString("N0", It)}" +
                (tavole.Count > 1 ? $", {tavole.Count} tavole (una per pagina)" : "") + $".\n\n{path}\n\n" +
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

    private static readonly string[] FormatiFissi = { "A4 verticale", "A4 orizzontale", "A3 verticale", "A3 orizzontale",
        "A2 verticale", "A2 orizzontale", "A1 verticale", "A1 orizzontale", "A0 verticale", "A0 orizzontale", "Su misura (mm)…" };
    private static readonly (double W, double H)[] MisureFormati = { (210, 297), (297, 210), (297, 420), (420, 297), (420, 594), (594, 420), (594, 841), (841, 594), (841, 1189), (1189, 841) };
    private (double W, double H) _pdfSuMisura = (500, 700);
    private bool _pdfRilievo = true, _pdfTabella, _pdfFormato, _pdfTavolaOi, _pdfTavolaConfronto;
    private bool _espMisure = true, _espFrazionamento = true, _espOriginali = true;

    /// <summary>
    /// Prima di ogni esportazione: elenco degli strati da mettere, con la spunta dell'ultima volta. Le scelte aggiornano le caselle
    /// del pannello (fondo, vestizioni, numeri, crocette, cartiglio, CXF) e quelle dell'esportazione (originali, misure, frazionamento).
    /// </summary>
    private async Task<bool> SceltaStrati(string formato)
    {
        bool pdf = formato == "PDF";
        bool oi = S.MostraOriginali && _oiPosizionati.Count > 0;
        var voci = new (string, bool, bool)[]
        {
            ("Fondo (foto o mappa)", _chkFondo.IsChecked == true, _chkFondo.IsEnabled),
            ("Vestizioni catastali (fabbricati, strade, acque)", _chkVest.IsChecked == true, true),
            ("Numeri di particella", _chkNum.IsChecked == true, true),
            ("Crocette con le coordinate", _chkCroc.IsChecked == true, true),
            ("Cartiglio", _chkCart.IsChecked == true, true),
            ("Geometria dei CXF caricati", S.MostraCxf, S.FogliCxf.Count > 0),
            ("Originali d'impianto e sviluppi", pdf ? _espOriginali : S.OriginaliNelDxf, oi),
            ("Misure salvate", _espMisure, _map.MisureSalvate.Count > 0 && pdf),
            ("Frazionamento", _espFrazionamento, _map.Frazionamento.Count > 0),
        };
        var r = await Dialogs.Scelte(this, $"Esporta {formato}: cosa mettere", "Strati da esportare (la spunta è quella dell'ultima volta):", voci);
        if (r is not { } s) return false;
        var c = s.Scelte;
        _chkFondo.IsChecked = c[0]; _chkVest.IsChecked = c[1]; _chkNum.IsChecked = c[2]; _chkCroc.IsChecked = c[3]; _chkCart.IsChecked = c[4];
        if (S.FogliCxf.Count > 0 && S.MostraCxf != c[5]) _chkCxfMappa.IsChecked = c[5];
        if (oi) { if (pdf) _espOriginali = c[6]; else S.OriginaliNelDxf = c[6]; }
        if (pdf && _map.MisureSalvate.Count > 0) _espMisure = c[7];
        if (_map.Frazionamento.Count > 0) _espFrazionamento = c[8];
        S.Save();
        return true;
    }
    private int _pdfFormatoVoce;

    /// <summary>Estratto di mappa: originali d'impianto visibili sotto la mappa e linee di frazionamento sopra, rilievo e tabella a richiesta.</summary>
    private void AggiungiAlModelloPdf(ExportModel model, bool soloOriginali = false)
    {
        PointD U((double Lat, double Lon) g) { var (e, n) = Crs.ToUtm(model.Zone, g.Lat, g.Lon); return new PointD(e, n); }
        var it = CultureInfo.GetCultureInfo("it-IT");
        if (!soloOriginali)
        {
        if (_pdfRilievo && _rilievo is { } ril && _map.RilievoDxf is { } rd)
        {
            foreach (var l in rd.Linee) model.RilievoLinee.Add((l.Punti.Select(q => U((q.Y, q.X))).ToList(), l.Chiusa));
            foreach (var t in rd.Testi.Take(3000)) model.RilievoTesti.Add((U((t.P.Y, t.P.X)), t.Valore));
            for (int i = 0; i < ril.Coppie.Count; i++) model.Appoggi.Add((U(ril.Gradi(ril.Coppie[i].Mappa)), $"A{i + 1}"));
        }
        if (_pdfTabella)
        {
            model.TabellaSuperfici.Add(new[] { "Particella", "Superficie dalla mappa (m²)" });
            foreach (var sItem in _sel)
            {
                var polys = ExportService.ToUtm(sItem.F, model.Zone);
                if (polys.Count == 0) continue;
                double kk = MapControl.ScalaUtm(polys[0].Bounds.MinX);
                double area = polys.Sum(p => p.Area()) / (kk * kk);
                model.TabellaSuperfici.Add(new[] { $"Fg. {sItem.F.Ref?.FoglioLabel} part. {sItem.F.Label}", area.ToString("N2", it) });
            }
            if (_ultimoFraz is { } fz)
                foreach (var (n, a) in fz.Parti) model.TabellaSuperfici.Add(new[] { $"Part. {fz.Particella} – parte {n}", a.ToString("N2", it) });
        }
        }
        if (S.MostraOriginali && _espOriginali)
        {
            model.OpacitaOriginali = S.OpacitaOriginaliPercento / 100.0;
            foreach (var (o, m) in _oiPosizionati)
            {
                var tl = U(m.TL); var tr = U(m.TR); var bl = U(m.BL);
                var br = new PointD(tr.X + bl.X - tl.X, tr.Y + bl.Y - tl.Y);
                var b = new BBox(new[] { tl.X, tr.X, bl.X, br.X }.Min(), new[] { tl.Y, tr.Y, bl.Y, br.Y }.Min(), new[] { tl.X, tr.X, bl.X, br.X }.Max(), new[] { tl.Y, tr.Y, bl.Y, br.Y }.Max());
                if (!b.Intersects(model.Extent)) continue;
                try
                {
                    var im = ImmagineOriginale(o);
                    model.Originali.Add(im.Png
                        ? new PlacedImage { Data = RgbaDaPng(im.File), IsJpeg = false, PixelWidth = im.W, PixelHeight = im.H, TopLeft = tl, TopRight = tr, BottomLeft = bl }
                        : new PlacedImage { Data = File.ReadAllBytes(o.FileImmagine), IsJpeg = true, PixelWidth = o.Larghezza, PixelHeight = o.Altezza, TopLeft = tl, TopRight = tr, BottomLeft = bl });
                    model.Attribuzioni.Add($"Originale d'impianto {o.NomeMappa}: Agenzia delle Entrate");
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException) { CrashLog.Write(ex); }
            }
            foreach (var sm in SviluppiSullaMappa())
            {
                var tl = U(sm.TL); var tr = U(sm.TR); var bl = U(sm.BL);
                var br = new PointD(tr.X + bl.X - tl.X, tr.Y + bl.Y - tl.Y);
                var b = new BBox(new[] { tl.X, tr.X, bl.X, br.X }.Min(), new[] { tl.Y, tr.Y, bl.Y, br.Y }.Min(), new[] { tl.X, tr.X, bl.X, br.X }.Max(), new[] { tl.Y, tr.Y, bl.Y, br.Y }.Max());
                if (!b.Intersects(model.Extent)) continue;
                try { model.Originali.Add(new PlacedImage { Data = RgbaDaPng(sm.File), IsJpeg = false, PixelWidth = sm.W, PixelHeight = sm.H, TopLeft = tl, TopRight = tr, BottomLeft = bl }); }
                catch (Exception ex) when (ex is IOException or InvalidDataException) { CrashLog.Write(ex); }
            }
        }
        if (soloOriginali) return;
        if (_espFrazionamento)
        {
            foreach (var (a, b) in _map.Frazionamento) model.Frazionamento.Add((U(a), U(b)));
            foreach (var (t, lat, lon) in _map.FrazionamentoEtichette) model.FrazionamentoTesti.Add((U((lat, lon)), t));
        }
        if (_espMisure)
            foreach (var (punti, area, testo) in _map.MisureSalvate) model.Misure.Add((punti.Select(q => U(q)).ToList(), area, testo));
    }

    /// <summary>Legenda degli elementi davvero presenti nella tavola, in fondo al cartiglio (se richiesta).</summary>
    private void AggiungiLegenda(ExportModel m)
    {
        if (!S.CartiglioLegenda || m.RigheCartiglio.Count == 0) return;
        var voci = new List<string>();
        if (m.Fogli.Count > 0) voci.Add("limite di foglio");
        if (m.Particelle.Any(p => !p.Selezionata)) voci.Add(m.Stili.Particelle.Colore.Equals("#E00000", StringComparison.OrdinalIgnoreCase) ? "particelle attuali (rosso)" : "particelle");
        if (m.Particelle.Any(p => p.Selezionata)) voci.Add("particelle selezionate (campite)");
        if (m.Originali.Count > 0) voci.Add("originale d'impianto");
        if (m.Vestizioni.Count > 0) voci.Add("fabbricati, strade e acque");
        if (m.Fondo.Count > 0) voci.Add("fondo fotografico");
        if (m.LineeCxf.Count > 0) voci.Add("geometria CXF");
        if (m.Frazionamento.Count > 0) voci.Add("linee di frazionamento");
        if (m.RilievoLinee.Count > 0) voci.Add("rilievo (viola) e punti di appoggio (verde)");
        if (voci.Count > 0) m.RigheCartiglio.Insert(m.RigheCartiglio.Count - 1, "Legenda: " + string.Join(", ", voci));
    }

    private async Task ExportDxf()
    {
        var scala = CurrentScale();
        if (scala == null) { await Dialogs.Info(this, "Scala", "Inserisci una scala valida (da 1 a 5.000)."); return; }
        if (!await SceltaStrati("DXF")) return;
        if (!await PreChecks(scala.Value, pdf: false)) return;
        var req = BuildRequest(scala.Value)!;
        // coordinate del DXF: chieste a ogni esportazione, proposta l'ultima scelta
        var nomiOrig = new List<string> { "UTM ETRF2000 (coordinate reali)", "Gauss-Boaga (coordinate reali)", "Catastali Cassini-Soldner" + (S.Aggancio != null ? $" (aggancio «{S.Aggancio.Nome}»)" : " (serve un aggancio)"), "0,0 nel baricentro della selezione" };
        var valori = new[] { OrigineDxf.Utm, OrigineDxf.GaussBoaga, OrigineDxf.CassiniSoldner, OrigineDxf.BaricentroSelezione };
        var sco = await Dialogs.Scelte(this, "Coordinate del DXF", "In che coordinate scrivere il disegno?", Array.Empty<(string, bool, bool)>(), "Coordinate:", nomiOrig, Math.Max(0, Array.IndexOf(valori, S.DxfOrigine)));
        if (sco is not { Voce: >= 0 } so) return;
        S.DxfOrigine = valori[so.Voce]; S.Save();
        _dxfOrigin.SelectedIndex = (int)S.DxfOrigine;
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
        bool geoloc = S.DxfGeolocalizza;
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
            var res = await Task.Run(() => { using var fs = File.Create(path); return DxfExporter.Export(model, version, origine, fs, bar, null, cassini, nomeAggancio, geoloc); }, ct);
            var imgs = await Task.Run(() => ExportService.SaveDxfImagesAsync(req, path, origine, res.OffsetE, res.OffsetN, progress, ct, cassini), ct);
            try
            {
                foreach (var (img, file) in OriginaliPerDxf(req, path, origine, res.OffsetE, res.OffsetN, cassini))
                { imgs.Immagini.Insert(0, img); imgs.Files.Add(file); }
            }
            catch (Exception ex) { CrashLog.Write(ex); }
            if (imgs.Immagini.Count > 0)
            {
                // riscrive il DXF con le immagini collegate sotto alle linee
                ExportMsg("Collego le immagini al DXF…");
                res = await Task.Run(() => { using var fs = File.Create(path); return DxfExporter.Export(model, version, origine, fs, bar, imgs.Immagini, cassini, nomeAggancio, geoloc); }, ct);
            }
            // file .prj ufficiali IGM accanto al DXF e alle immagini (non per l'origine locale)
            bool prj = PrjIgm.ScriviAccanto(path, res.Epsg);
            foreach (var f in imgs.Files) PrjIgm.ScriviAccanto(f, res.Epsg);
            SetBusy(false, $"DXF salvato: {Path.GetFileName(path)}");
            string msg = $"Sistema: {res.Sistema}. Unità: metri (inserisci in AutoCAD in scala 1:1).\n\n{path}";
            if (prj) msg += $"\n\nSistema di riferimento salvato in {Path.GetFileName(Path.ChangeExtension(path, ".prj"))} (file .prj ufficiale IGM, EPSG {res.Epsg}).";
            if (origine == OrigineDxf.BaricentroSelezione)
                msg += $"\n\nOrigine 0,0 = UTM {req.Zone}N E {res.OffsetE.ToString("N2", It)} N {res.OffsetN.ToString("N2", It)} (riportata anche nel livello Cartiglio).";
            if (res.Geolocalizzato)
                msg += "\n\nPosizione geografica scritta nel DXF (griglia locale su ETRS89 / UTM " + req.Zone + "N): in AutoCAD il comando GEOLOCALIZZAZIONE la riconosce e la mappa online si allinea da sola.";
            else if (res.GeolocalizzazioneNonSupportata)
                msg += "\n\nPosizione geografica non scritta: serve il formato AutoCAD 2010 o successivo.";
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

    // ------------------------------------------------------------------ pannello dei layer

    /// <summary>Strati con visibilità e opacità salvate in <see cref="AppSettings.Strati"/> (gli altri hanno impostazioni proprie).</summary>
    private static readonly string[] StratiGenerici = { "fondo", "catasto", "dem", "cxf", "scarti", "fiduciali", "rilievo", "rilievodxf", "frazionamento", "misure", "confronto", "tipomappale", "riorienta" };

    private StatoStrato Strato(string id)
    {
        if (!S.Strati.TryGetValue(id, out var st))
        {
            st = new StatoStrato { OpacitaPercento = id == "dem" ? 55 : 100, Visibile = id != "scarti" };
            S.Strati[id] = st;
        }
        return st;
    }

    /// <summary>Porta sulla mappa lo stato degli strati salvato nelle impostazioni.</summary>
    private void ApplicaStrati()
    {
        foreach (var id in StratiGenerici)
        {
            var st = Strato(id);
            _map.Strati[id] = (st.Visibile, Math.Clamp(st.OpacitaPercento, 5, 100) / 100.0);
        }
        _map.OpacitaDem = Math.Clamp(Strato("dem").OpacitaPercento, 10, 100) / 100.0;
        _map.InvalidateVisual();
    }

    private VoceStrato VoceGenerica(string id, string nome, string nota) => new(nome, nota,
        () => Strato(id).Visibile,
        v => { Strato(id).Visibile = v; ApplicaStrati(); },
        () => Strato(id).OpacitaPercento,
        p => { Strato(id).OpacitaPercento = p; ApplicaStrati(); });

    private List<VoceStrato> VociStrati() => new()
    {
        VoceGenerica("fondo", "Foto aerea o mappa di fondo", "La fonte si sceglie nel menu Fondo o nella barra in basso"),
        new VoceStrato("Mappa catastale (Agenzia delle Entrate)", "Particelle, fabbricati, strade e acque dal servizio WMS dell'Agenzia",
            () => Strato("catasto").Visibile,
            v => { Strato("catasto").Visibile = v; ApplicaStrati(); },
            () => S.OpacitaCatastoPercento,
            p => _opacity.Value = p, // il cursore "Catasto" aggiorna impostazioni e mappa
            OpacitaMinima: 0, OpacitaPredefinita: 85),
        new VoceStrato("Originali d'impianto", "Le mappe storiche caricate dagli zip dell'Agenzia; i singoli fogli si nascondono da \"Originali d'impianto…\"",
            () => S.MostraOriginali,
            v => _chkOi.IsChecked = v,
            () => S.OpacitaOriginaliPercento,
            p => _opOi.Value = p,
            OpacitaPredefinita: 70),
        new VoceStrato("DEM: ombreggiatura e curve di livello", "Il modello del terreno caricato dal pulsante DEM",
            () => Strato("dem").Visibile,
            v => { Strato("dem").Visibile = v; ApplicaStrati(); },
            () => (int)Math.Round(_map.OpacitaDem * 100),
            p => { Strato("dem").OpacitaPercento = p; ApplicaStrati(); _map.InvalidaDem(); },
            OpacitaPredefinita: 55),
        new VoceStrato("Geometria dei fogli CXF", "Bordi, linee, testi e simboli dei CXF caricati (in blu)",
            () => S.MostraCxf,
            v => _chkCxfMappa.IsChecked = v,
            () => Strato("cxf").OpacitaPercento,
            p => { Strato("cxf").OpacitaPercento = p; ApplicaStrati(); }),
        VoceGenerica("scarti", "Scarti CXF / mappa online", "Vertici dei CXF catastali: verdi se coincidono con la mappa dell'Agenzia entro 10 cm, gialli fino a 30 cm, rossi oltre (visibili sotto 1:5.000)"),
        VoceGenerica("fiduciali", "Punti fiduciali", "Fiduciali dei CXF e della TAF (quelli della TAF si escludono anche nel pannello di esportazione)"),
        VoceGenerica("rilievo", "Rilievo sui punti fiduciali", "Punti del rilievo da CSV o libretto Pregeo e contorni della riga 7"),
        VoceGenerica("rilievodxf", "Rilievo DXF/DWG", "Il disegno del rilievo orientato sui punti di appoggio"),
        VoceGenerica("frazionamento", "Frazionamento", "Linee di taglio e superfici delle parti"),
        VoceGenerica("misure", "Misure salvate", "Le misure di lunghezza e di area rimaste sulla mappa"),
        VoceGenerica("confronto", "Confronto originale / mappa attuale", "Tratti dell'originale d'impianto: verdi se coincidono con la mappa attuale, rossi se se ne discostano"),
        VoceGenerica("tipomappale", "Tipo mappale", "Contorno del fabbricato analizzato, tratteggiato se di modesta entità"),
    };

    /// <summary>Apre (o porta davanti) il pannello dei layer.</summary>
    private void ApriStrati()
    {
        if (_stratiWin != null) { _stratiWin.Ricarica(); _stratiWin.Activate(); return; }
        _stratiWin = new StratiWindow(VociStrati());
        _stratiWin.Closed += (_, _) => { _stratiWin = null; S.Save(); };
        _stratiWin.Show(this);
    }

    // ================================================================== altre finestre

    private async Task ShowOptions()
    {
        var w = new OptionsWindow();
        await w.ShowDialog(this);
        AppServices.Cache.Days = S.CacheGiorni;
        AppServices.Cache.Enabled = S.CacheAttiva;
        AggiornaFiduciali();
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
        _map.Cxf = _cxfGeo.ToList();
        _map.MostraCxf = S.MostraCxf;
        AggiornaStratoScarti();
        AggiornaFiduciali();
        AggiornaOriginali();
    }

    // ------------------------------------------------------------------ originali d'impianto

    /// <summary>Da coordinate del file mondo di un originale a gradi ETRF2000 (null se manca l'aggancio per il Cassini-Soldner).</summary>
    /// <summary>Centro dell'originale nelle coordinate del suo file (Est, Nord).</summary>
    private static (double Est, double Nord) CentroOi(OriginaleImpianto o) =>
        ((o.AltoDestra.X + o.BassoSinistra.X) / 2, (o.AltoDestra.Y + o.BassoSinistra.Y) / 2);

    /// <summary>Per ogni originale posizionato in coordinate catastali: l'aggancio usato.</summary>
    private readonly Dictionary<string, AggancioCassini?> _oiAggancio = new(StringComparer.OrdinalIgnoreCase);

    private (double Lat, double Lon)? OiInGradi(OriginaleImpianto o, (double X, double Y) p, Dictionary<string, (Helmert2D, int)?> cache)
    {
        switch (o.Sistema)
        {
            case SistemaOi.CassiniSoldner:
                if (AggancioPer(o.Comune, o.Foglio, cache, CentroOi(o)) is not { } ag) return null;
                var (e, n) = ag.H.Inversa(p.X, p.Y);
                return Crs.FromUtm(ag.Zona, e, n);
            case SistemaOi.GaussBoagaOvest: return Crs.FromGaussBoaga(p.X, p.Y, Crs.Fuso.Ovest);
            case SistemaOi.GaussBoagaEst: return Crs.FromGaussBoaga(p.X, p.Y, Crs.Fuso.Est);
            case SistemaOi.UtmEtrf:
                var bb = AppServices.Comuni.ByCode(o.Comune)?.Ingombro;
                int z = bb is BBox b2 ? Crs.UtmZoneFor((b2.MinX + b2.MaxX) / 2) : _map.View.Zone;
                return Crs.FromUtm(z, p.X, p.Y);
            default: return (p.Y, p.X);
        }
    }

    private readonly List<(OriginaleImpianto Oi, OiSullaMappa Map)> _oiPosizionati = new();
    private readonly List<OriginaleImpianto> _oiSenzaAggancio = new();

    /// <summary>Posiziona sulla mappa gli originali d'impianto (incorporati e caricati) non nascosti.</summary>
    public void AggiornaOriginali()
    {
        _oiPosizionati.Clear(); _oiSenzaAggancio.Clear(); _oiAggancio.Clear();
        var cache = new Dictionary<string, (Helmert2D, int)?>();
        foreach (var o in OriginaliService.Tutti)
        {
            if (S.OriginaliNascosti.Contains(o.NomeMappa, StringComparer.OrdinalIgnoreCase)) continue;
            var tl = OiInGradi(o, o.AltoSinistra, cache); var tr = OiInGradi(o, o.AltoDestra, cache); var bl = OiInGradi(o, o.BassoSinistra, cache);
            if (tl == null || tr == null || bl == null) { _oiSenzaAggancio.Add(o); continue; }
            if (o.Sistema == SistemaOi.CassiniSoldner) _oiAggancio[o.NomeMappa] = ScegliAggancio(o.Comune, o.Foglio, CentroOi(o));
            if (S.CorrezioniOriginali.TryGetValue(o.NomeMappa, out var cor)) { tl = Corretto(cor, tl.Value); tr = Corretto(cor, tr.Value); bl = Corretto(cor, bl.Value); }
            _oiPosizionati.Add((o, new OiSullaMappa { File = o.FileImmagine, Nome = o.NomeMappa, W = o.Larghezza, H = o.Altezza, TL = tl.Value, TR = tr.Value, BL = bl.Value }));
        }
        _map.Originali = _oiPosizionati.Select(x => x.Map).ToList();
        _map.MostraOriginali = S.MostraOriginali;
        _map.OpacitaOriginali = S.OpacitaOriginaliPercento / 100.0;
        MettiElaboratiSullaMappa();
        _ = ElaboraOriginali();
        AggiornaModoCatasto();
    }

    /// <summary>Carica originali d'impianto (zip dell'Agenzia o JPG con JGW) e riepiloga.</summary>
    public async Task GestisciOriginali()
    {
        if (_oiSenzaAggancio.Count > 0 && !await AiutoSenzaAggancio(_oiSenzaAggancio.ToList())) return;
        var tutti = OriginaliService.Tutti;
        string elenco = tutti.Count == 0 ? "nessuno" : string.Join("\n", tutti.Select(o =>
            $"• {AppServices.Comuni.ByCode(o.Comune)?.Nome ?? (o.Comune.Length > 0 ? o.Comune : o.NomeComune)} foglio {o.Etichetta} – 1:{o.Scala}, {o.DescrizioneSistema}" +
            (o.ScartoMedio is double sm ? $", scarto medio della georeferenziazione {sm.ToString("0.00", It)} m" : "") +
            (S.OriginaliNascosti.Contains(o.NomeMappa, StringComparer.OrdinalIgnoreCase) ? " – nascosto" : "") +
            (_oiSenzaAggancio.Contains(o) ? " – manca l'aggancio Cassini-Soldner del comune" : "")));
        var r = await Dialogs.Ask(this, "Originali d'impianto",
            "Gli originali d'impianto sono le mappe disegnate a mano all'impianto del catasto. Si scaricano gratis con SPID o CIE dall'Area riservata " +
            "dell'Agenzia (\"Consultazione dei fogli di mappa catastale\" → \"Fogli Originali di Impianto\"): zip con immagine JPG, file JGW e metadati TXT. " +
            "Gli zip si caricano così come sono stati scaricati (anche più insieme, anche zip di zip o con dentro i CXF), oppure trascinandoli sulla finestra del programma.\n\n" +
            "Quelli in coordinate catastali si posizionano con l'aggancio Cassini-Soldner del comune (dai CXF, dai punti fiduciali o dall'origine catastale).\n\n" +
            "Ogni comune ha la sua cartella nell'archivio; da \"Archivio per comune…\" si scaricano i comuni pronti (oggi Capri) e si tolgono quelli che non servono.\n\n" +
            "Originali disponibili:\n" + elenco,
            new[] { "Carica zip o JPG…", "Carica una cartella…", "Archivio per comune…", "Altri comandi…", "OK" });
        if (r == "Archivio per comune…") await ArchivioOriginali();
        else if (r == "Carica una cartella…") await ImportaCartellaOriginali();
        else if (r == "Altri comandi…")
        {
            var comandi = new List<(string Testo, Func<Task> Azione)>();
            if (_oiSenzaAggancio.Count > 0) comandi.Add(("Aggancio automatico dei fogli senza aggancio", () => AgganciaOriginaliAutomatico(_oiSenzaAggancio.ToList())));
            comandi.Add(("Mostra o nascondi i fogli", MostraNascondiOriginali));
            comandi.Add(("Scheda dei metadati e centra su un foglio", SchedaOriginali));
            comandi.Add(("Riorienta un foglio su punti di appoggio", RiorientaOriginale));
            comandi.Add(("Confronto con la mappa attuale", ConfrontoOriginale));
            comandi.Add(("Ricalco del foglio in DXF", RicalcoOriginaleDxf));
            comandi.Add(("Applica uno sviluppo (rimetterlo al suo posto)", ApplicaSviluppo));
            if (S.BandaImpiantoChiusa)
                comandi.Add(("Mostra la banda del confronto", () => { S.BandaImpiantoChiusa = false; S.Save(); AggiornaBandaImpianto(); return Task.CompletedTask; }));
            var sc = await Dialogs.Scelte(this, "Originali d'impianto", "Scegli il comando.",
                Array.Empty<(string, bool, bool)>(), "Comando:", comandi.Select(c => c.Testo).ToList());
            if (sc is { Voce: >= 0 } v) await comandi[v.Voce].Azione();
        }
        else if (r == "Carica zip o JPG…")
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Originali d'impianto (zip dell'Agenzia o JPG con JGW)", AllowMultiple = true,
                FileTypeFilter = new[] { new FilePickerFileType("Originali d'impianto") { Patterns = new[] { "*.zip", "*.jpg", "*.jpeg" } }, FilePickerFileTypes.All },
            });
            var paths = files.Select(f => f.TryGetLocalPath()).Where(p => p != null).Select(p => p!).ToList();
            if (paths.Count == 0) return;
            await ImportaOriginali(paths);
        }
        else if (r == "Mostra/nascondi…") await MostraNascondiOriginali();
    }

    /// <summary>Nome leggibile di un originale: comune e foglio.</summary>
    private static string NomeOriginale(OriginaleImpianto o) =>
        $"{AppServices.Comuni.ByCode(o.Comune)?.Nome ?? (o.Comune.Length > 0 ? o.Comune : o.NomeComune)} – foglio {o.Etichetta} ({o.NomeMappa})";

    /// <summary>
    /// Mostra o nasconde gli originali con una casella per foglio (spuntata = visibile).
    /// I nomi nascosti che non corrispondono a nessun originale caricato restano nell'elenco, così non si perdono.
    /// </summary>
    private async Task MostraNascondiOriginali()
    {
        var tutti = OriginaliService.Tutti.OrderBy(o => o.Comune).ThenBy(o => o.Foglio).ThenBy(o => o.NomeMappa).ToList();
        if (tutti.Count == 0) { await Dialogs.Info(this, "Originali d'impianto", "Non ci sono originali caricati."); return; }
        bool Nascosto(OriginaleImpianto o) => S.OriginaliNascosti.Contains(o.NomeMappa, StringComparer.OrdinalIgnoreCase);
        var esito = await Dialogs.Scelte(this, "Mostra o nascondi gli originali",
            "Spunta i fogli da vedere sulla mappa (e nel DXF e nel PDF, se gli originali sono attivi). Quelli senza spunta restano caricati ma non vengono disegnati.",
            tutti.Select(o => (NomeOriginale(o), !Nascosto(o), true)).ToList());
        if (esito is not { } e) return;
        var caricati = new HashSet<string>(tutti.Select(o => o.NomeMappa), StringComparer.OrdinalIgnoreCase);
        var nascosti = S.OriginaliNascosti.Where(n => !caricati.Contains(n)).ToList();
        for (int i = 0; i < tutti.Count; i++)
            if (!e.Scelte[i]) nascosti.Add(tutti[i].NomeMappa.ToUpperInvariant());
        S.OriginaliNascosti = nascosti.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        S.Save();
        AggiornaOriginali();
        int visibili = tutti.Count(o => !Nascosto(o));
        _searchStatus.Text = $"Originali d'impianto: {visibili} visibili su {tutti.Count}.";
    }

    /// <summary>
    /// Scheda degli originali caricati, in tabella: i metadati dell'Agenzia (dal file TXT e dal JGW) e lo stato nel programma.
    /// Poi, a scelta, centra la mappa su un foglio.
    /// </summary>
    private async Task SchedaOriginali()
    {
        var tutti = OriginaliService.Tutti.OrderBy(o => o.Comune).ThenBy(o => o.Foglio).ThenBy(o => o.NomeMappa).ToList();
        if (tutti.Count == 0) { await Dialogs.Info(this, "Originali d'impianto", "Non ci sono originali caricati."); return; }
        string M(double? v) => v is double d ? d.ToString("0.00", It) : "–";
        string AggancioOi(OriginaleImpianto o)
        {
            if (o.Sistema != SistemaOi.CassiniSoldner) return "non serve (" + o.DescrizioneSistema + ")";
            if (!_oiPosizionati.Any(v => v.Oi.NomeMappa == o.NomeMappa)) return "–";
            if (!_oiAggancio.TryGetValue(o.NomeMappa, out var a) || a == null) return "origine catastale del comune";
            string t = a.Nome;
            if (a.Fissi is { Length: >= 7 } f) t += $", scarto medio {(f[5] * 100).ToString("0.#", It)} cm";
            else t += $", {a.Punti.Count(p => p.Usa && p.Completo)} punti";
            if (a.Fissi != null && !new System.Text.RegularExpressions.Regex($@"foglio\s+0*{o.Foglio}(\b|[^0-9])", System.Text.RegularExpressions.RegexOptions.IgnoreCase).IsMatch(a.Nome))
                t += " – di un altro foglio: possibili scarti di qualche decimetro";
            return t;
        }
        string StatoOi(OriginaleImpianto o) =>
            S.OriginaliNascosti.Contains(o.NomeMappa, StringComparer.OrdinalIgnoreCase) ? "nascosto"
            : _oiSenzaAggancio.Contains(o) ? "senza aggancio"
            : _oiPosizionati.Any(v => v.Oi.NomeMappa == o.NomeMappa) ? "sulla mappa" : "caricato";
        var righe = tutti.Select(o => new[]
        {
            AppServices.Comuni.ByCode(o.Comune)?.Nome ?? (o.Comune.Length > 0 ? o.Comune : o.NomeComune),
            o.Sezione.Length > 0 ? o.Sezione : "–",
            o.Etichetta,
            o.NomeMappa,
            o.Ufficio.Length > 0 ? o.Ufficio : "–",
            o.Scala > 0 ? "1:" + o.Scala.ToString("N0", It) : "–",
            o.DataOrientamento.Length > 0 ? o.DataOrientamento : "–",
            M(o.ScartoMedio),
            M(o.ScartoMassimo),
            o.DescrizioneSistema,
            o.DimensionePixel.ToString("0.000", It),
            $"{o.Larghezza} × {o.Altezza}",
            OriginaliService.PosizioneInArchivio(o),
            StatoOi(o),
            AggancioOi(o),
        }).ToList();
        new TabellaWindow("Originali d'impianto – scheda",
            "Metadati forniti dall'Agenzia con ogni foglio: data dell'orientamento e scarti (in metri) della georeferenziazione dell'immagine. " +
            "La dimensione del pixel è in metri sul terreno, nel sistema del file JGW.",
            new[] { "Comune", "Sez.", "Foglio", "Nome mappa", "Ufficio", "Scala", "Orientamento", "Scarto medio (m)", "Scarto max (m)", "Sistema", "Pixel (m)", "Immagine (px)", "File nell'archivio", "Stato", "Aggancio" },
            righe).Show(this);
        var posizionati = tutti.Where(o => _oiPosizionati.Any(v => v.Oi.NomeMappa == o.NomeMappa)).ToList();
        if (posizionati.Count == 0) return;
        var scelta = await Dialogs.Scelte(this, "Centra su un originale",
            "Su quale foglio centro la mappa? (Sono elencati solo quelli già posizionati sulla mappa.)",
            Array.Empty<(string, bool, bool)>(), "Foglio:", posizionati.Select(NomeOriginale).ToList());
        if (scelta is { Voce: >= 0 } s) CentraSuOriginale(posizionati[s.Voce]);
    }

    /// <summary>
    /// Importa gli originali d'impianto dai file (zip dell'Agenzia così come scaricati, anche annidati o insieme ai CXF, oppure JPG con JGW).
    /// Se negli stessi zip ci sono anche fogli CXF propone di caricarli: danno l'aggancio che serve per posizionare gli originali.
    /// </summary>
    /// <param name="cxfInArrivo">Vero se nello stesso caricamento ci sono anche CXF: l'aiuto sull'aggancio arriva dopo, con <see cref="DopoCxf"/>.</param>
    public async Task ImportaOriginali(IReadOnlyList<string> paths, bool cxfInArrivo = false)
    {
        Stato("Importo gli originali d'impianto…");
        var (letti, err) = await Task.Run(() => OriginaliService.Importa(paths));
        Stato("");
        foreach (var o in letti) S.OriginaliNascosti.RemoveAll(n => string.Equals(n, o.NomeMappa, StringComparison.OrdinalIgnoreCase));
        if (letti.Count > 0) { S.MostraOriginali = true; S.Save(); }
        AggiornaOriginali();
        string NomeOi(OriginaleImpianto o) => $"{(o.Comune.Length > 0 ? AppServices.Comuni.ByCode(o.Comune)?.Nome ?? o.Comune : o.NomeComune)} foglio {o.Etichetta}";
        var msg = letti.Count == 0 ? "Nessun originale d'impianto importato." : $"Caricati {letti.Count} originali: " + string.Join(", ", letti.Select(NomeOi)) + ".";
        var senzaComune = letti.Where(o => o.Comune.Length == 0).ToList();
        if (senzaComune.Count > 0) msg += "\n\nComune non riconosciuto per: " + string.Join(", ", senzaComune.Select(o => o.NomeMappa)) +
                                          ". Rinomina i file come li fornisce l'Agenzia (es. B696_000100.jpg) e ricaricali.";
        var senza = letti.Where(o => o.Comune.Length > 0 && _oiSenzaAggancio.Any(x => x.NomeMappa == o.NomeMappa)).ToList();
        if (senza.Count > 0) msg += "\n\nNon ancora sulla mappa (manca l'aggancio Cassini-Soldner del comune): " + string.Join(", ", senza.Select(o => o.NomeMappa)) +
                                    ".\nIl programma può agganciarli da solo sovrapponendoli alla mappa attuale (\"Aggancio automatico\"), oppure carica i CXF dei fogli o crea l'aggancio nella finestra \"Cassini-Soldner: punti fiduciali…\".";
        if (err.Count > 0) msg += "\n\nAvvisi:\n" + string.Join("\n", err.Take(15)) + (err.Count > 15 ? $"\n… e altri {err.Count - 15}" : "");
        var conCxf = paths.Where(p => p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                          .Where(p => { try { return OriginaleImpianto.Esamina(p).Cxf > 0; } catch { return false; } }).ToList();
        if (conCxf.Count == 0 && senza.Count > 0)
        {
            if (cxfInArrivo) { _searchStatus.Text = msg.Split('\n')[0] + " Carico ora i CXF per l'aggancio…"; return; }
            await Dialogs.Info(this, "Originali d'impianto", msg);
            await AiutoSenzaAggancio(senza);
            return;
        }
        if (conCxf.Count > 0)
        {
            var r = await Dialogs.Ask(this, "Originali d'impianto", msg + "\n\nNegli stessi zip ci sono anche fogli CXF: caricarli ora? Servono per l'aggancio e quindi per posizionare gli originali.",
                "Carica anche i CXF", "No");
            if (r == "Carica anche i CXF") { await CxfImport.ImportaAsync(this, this, conCxf); await DopoCxf(); }
        }
        else await Dialogs.Info(this, "Originali d'impianto", msg);
        if (letti.FirstOrDefault(o => _oiPosizionati.Any(x => x.Oi.NomeMappa == o.NomeMappa)) is { } primo)
            CentraSuOriginale(primo);
    }

    /// <summary>
    /// Aggancio automatico degli originali senza aggancio: i tratti scuri dell'immagine vengono sovrapposti ai lati delle particelle
    /// e al contorno del foglio scaricati dal servizio dell'Agenzia; se la sovrapposizione è netta, l'aggancio si salva per il comune.
    /// </summary>
    private async Task AgganciaOriginaliAutomatico(List<OriginaleImpianto> lista)
    {
        var fatti = new List<string>(); var falliti = new List<string>();
        foreach (var o in lista.Where(o => o.Comune.Length > 0 && o.Sistema == SistemaOi.CassiniSoldner))
        {
            if (AggancioPer(o.Comune, o.Foglio, new()) != null) { fatti.Add($"{o.NomeMappa}: aggancio del comune già presente"); continue; }
            var comune = AppServices.Comuni.ByCode(o.Comune);
            if (comune == null) { falliti.Add($"{o.NomeMappa}: comune {o.Comune} sconosciuto"); continue; }
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var progress = new Progress<string>(m => _searchStatus.Text = $"{o.NomeMappa}: {m}");
            try
            {
                _searchStatus.Text = $"{o.NomeMappa}: scarico il foglio {o.Etichetta} di {comune.Nome} dalla mappa attuale…";
                var fogli = await AppServices.Catasto.FogliAsync(comune, cts.Token);
                string mappa = o.NomeMappa.Length >= 11 ? o.NomeMappa[..11] : o.NomeMappa;
                var fg = fogli.FirstOrDefault(f => string.Equals(f.RefText, mappa, StringComparison.OrdinalIgnoreCase))
                         ?? fogli.FirstOrDefault(f => f.Ref is { } rf && rf.Foglio == o.Foglio && (rf.Sezione == o.Sezione || o.Sezione == "") && string.Equals(rf.Allegato, o.Allegato == "0" ? "" : o.Allegato, StringComparison.OrdinalIgnoreCase))
                         ?? fogli.FirstOrDefault(f => f.Ref is { } rf && rf.Foglio == o.Foglio);
                if (fg == null) { falliti.Add($"{o.NomeMappa}: foglio non trovato nella mappa attuale"); continue; }
                var bb = fg.Polygons.Select(p => p.Bounds).Aggregate((a, b) => a.Union(b));
                var particelle = await AppServices.Ade.GetFeaturesAsync("CP:CadastralParcel", bb, cts.Token);
                particelle = particelle.Where(p => p.Ref is { } rp && rp.CodiceComune == o.Comune && rp.Foglio == fg.Ref!.Foglio && rp.Allegato == fg.Ref.Allegato).ToList();
                int zona = Crs.UtmZoneFor((bb.MinX + bb.MaxX) / 2);
                var lati = new List<(PointD, PointD)>();
                foreach (var f in particelle.Append(fg))
                    foreach (var poly in f.Polygons)
                        foreach (var ring in poly.Rings)
                            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                            {
                                var (e1, n1) = Crs.ToUtm(zona, ring[j].Y, ring[j].X); var (e2, n2) = Crs.ToUtm(zona, ring[i].Y, ring[i].X);
                                lati.Add((new PointD(e1, n1), new PointD(e2, n2)));
                            }
                _searchStatus.Text = $"{o.NomeMappa}: leggo i tratti dell'originale…";
                var tratti = await Task.Run(() => TrattiOriginale(o), cts.Token);
                var es = await Task.Run(() => RegistrazioneOi.Allinea(tratti, lati, 350, progress, cts.Token), cts.Token);
                _searchStatus.Text = "";
                if (es == null) { falliti.Add($"{o.NomeMappa}: troppo pochi tratti o particelle per il confronto"); continue; }
                string qualita = $"{es.Coincidenti:P0} dei tratti dell'originale coincide con la mappa attuale entro 1 m (scarto medio {es.ScartoMedio.ToString("0.00", It)} m), " +
                                 $"rotazione {(es.T.Rotazione * 180 / Math.PI).ToString("0.000", It)}°, scala {es.T.Scala.ToString("0.00000", It)}";
                if (!es.Affidabile) { falliti.Add($"{o.NomeMappa}: sovrapposizione non netta ({qualita})"); continue; }
                var centro = new PointD((o.AltoSinistra.X + o.BassoDestra.X) / 2, (o.AltoSinistra.Y + o.BassoDestra.Y) / 2);
                var r = await Dialogs.Ask(this, "Aggancio automatico",
                    $"{comune.Nome}, foglio {o.Etichetta}: trovato l'aggancio sovrapponendo l'originale alla mappa attuale.\n\n{qualita}.\n\n" +
                    "La precisione è quella del disegno (in genere 1-2 m): va bene per vedere l'originale sulla mappa; per i lavori precisi " +
                    "conviene l'aggancio dai CXF o dai punti fiduciali, che quando c'è viene usato al posto di questo. Salvarlo per il comune?",
                    "Salva l'aggancio", "Non salvare");
                if (r != "Salva l'aggancio") continue;
                S.AgganciCassini.Add(new AggancioCassini
                {
                    Nome = $"{comune.Nome} foglio {o.Foglio} – automatico dall'originale d'impianto",
                    CodiceComune = o.Comune,
                    Fissi = es.Fissi(zona, centro),
                    Fonte = $"Originale d'impianto {o.NomeMappa} sovrapposto alla mappa attuale: {qualita}",
                });
                S.Save();
                fatti.Add($"{o.NomeMappa}: agganciato ({es.Coincidenti:P0} dei tratti coincidenti)");
                AggiornaOriginali();
                CentraSuOriginale(o);
            }
            catch (OperationCanceledException) { falliti.Add($"{o.NomeMappa}: tempo scaduto"); }
            catch (Exception ex) when (ex is IOException or System.Net.Http.HttpRequestException or GmlParser.WfsException or InvalidOperationException or InvalidDataException)
            {
                CrashLog.Write(ex);
                falliti.Add($"{o.NomeMappa}: {ex.Message}");
            }
            finally { _searchStatus.Text = ""; }
        }
        if (fatti.Count + falliti.Count == 0) { await Dialogs.Info(this, "Aggancio automatico", "Nessun originale in coordinate catastali da agganciare."); return; }
        if (falliti.Count > 0 || fatti.Count > 1)
            await Dialogs.Info(this, "Aggancio automatico", string.Join("\n", fatti.Concat(falliti)) +
                (falliti.Count > 0 ? "\n\nPer quelli non agganciati: carica il CXF di un foglio del comune o crea l'aggancio dai punti fiduciali (finestra Cassini-Soldner)." : ""));
    }

    /// <summary>Punti scuri dell'originale (inchiostro), in coordinate catastali, letti dall'immagine ridotta a circa 1 m per pixel.</summary>
    private static List<PointD> TrattiOriginale(OriginaleImpianto o)
    {
        using var codec = SkiaSharp.SKCodec.Create(o.FileImmagine) ?? throw new InvalidDataException("Immagine non leggibile: " + Path.GetFileName(o.FileImmagine));
        double mpp = Math.Sqrt(o.A * o.A + o.D * o.D);
        float fattore = (float)Math.Clamp(mpp / 1.0, 1.0 / 8, 1.0);
        var dim = codec.GetScaledDimensions(fattore);
        var info = new SkiaSharp.SKImageInfo(dim.Width, dim.Height, SkiaSharp.SKColorType.Gray8, SkiaSharp.SKAlphaType.Opaque);
        using var bmp = new SkiaSharp.SKBitmap(info);
        var res = codec.GetPixels(info, bmp.GetPixels());
        if (res is not (SkiaSharp.SKCodecResult.Success or SkiaSharp.SKCodecResult.IncompleteInput)) throw new InvalidDataException("Immagine non leggibile: " + res);
        var px = bmp.GetPixelSpan();
        // soglia: ben più scuro della carta (mediana)
        var ist = new int[256];
        foreach (var v in px) ist[v]++;
        int meta = px.Length / 2, acc = 0, mediana = 255;
        for (int i = 0; i < 256; i++) { acc += ist[i]; if (acc >= meta) { mediana = i; break; } }
        int soglia = Math.Max(20, mediana - 70);
        double sx = (double)o.Larghezza / dim.Width, sy = (double)o.Altezza / dim.Height;
        var pts = new List<PointD>();
        for (int j = 0; j < dim.Height; j++)
            for (int i = 0; i < dim.Width; i++)
                if (px[j * dim.Width + i] < soglia)
                {
                    var (x, y) = o.Punto((i + 0.5) * sx, (j + 0.5) * sy);
                    pts.Add(new PointD(x, y));
                }
        return pts;
    }

    /// <summary>
    /// File trascinati sulla finestra: gli zip e i JPG con gli originali d'impianto vanno agli originali, gli zip e i file con soli CXF
    /// all'importazione dei CXF (gli zip con entrambi passano da tutti e due).
    /// </summary>
    private async Task FileTrascinati(List<string> paths)
    {
        var oi = new List<string>(); var cxf = new List<string>(); var altri = new List<string>();
        foreach (var p in paths)
        {
            string e = Path.GetExtension(p).ToLowerInvariant();
            if (e == ".cxf") { cxf.Add(p); continue; }
            if (e is not (".zip" or ".jpg" or ".jpeg")) { altri.Add(Path.GetFileName(p)); continue; }
            OriginaleImpianto.Contenuto c;
            try { c = await Task.Run(() => OriginaleImpianto.Esamina(p)); } catch { altri.Add(Path.GetFileName(p)); continue; }
            if (c.Originali > 0) oi.Add(p);
            else if (c.Cxf > 0) cxf.Add(p);
            else altri.Add(Path.GetFileName(p));
        }
        if (oi.Count > 0) await ImportaOriginali(oi); // propone da sé i CXF degli stessi zip
        if (cxf.Count > 0) await CxfImport.ImportaAsync(this, this, cxf);
        if (altri.Count > 0)
            await Dialogs.Info(this, "File trascinati", "Non riconosciuti (servono zip dell'Agenzia con originali d'impianto o CXF, JPG con .jgw, file .cxf):\n" + string.Join("\n", altri));
    }

    private void CentraSuOriginale(OriginaleImpianto o)
    {
        var x = _oiPosizionati.FirstOrDefault(v => v.Oi.NomeMappa == o.NomeMappa).Map;
        if (x == null) return;
        _map.View.SetCenterLatLon((x.TR.Lat + x.BL.Lat) / 2, (x.TR.Lon + x.BL.Lon) / 2);
        _map.View.SetMpp(1.0);
        _map.Refresh();
    }

    /// <summary>Originali d'impianto che toccano l'area esportata, come immagini collegate al DXF (spigoli in UTM del fuso dell'esportazione).</summary>
    private List<(DxfImmagine Img, string File)> OriginaliPerDxf(ExportRequest req, string dxfPath, OrigineDxf origine, double offE, double offN, Helmert2D? cassini)
    {
        var res = new List<(DxfImmagine, string)>();
        if (!S.OriginaliNelDxf || !S.MostraOriginali) return res;
        string basePath = Path.Combine(Path.GetDirectoryName(dxfPath)!, Path.GetFileNameWithoutExtension(dxfPath));
        foreach (var (o, m) in _oiPosizionati)
        {
            var a = Crs.ToUtm(req.Zone, m.TL.Lat, m.TL.Lon); var b = Crs.ToUtm(req.Zone, m.TR.Lat, m.TR.Lon); var c = Crs.ToUtm(req.Zone, m.BL.Lat, m.BL.Lon);
            var box = new BBox(Math.Min(Math.Min(a.E, b.E), c.E), Math.Min(Math.Min(a.N, b.N), c.N),
                               Math.Max(Math.Max(a.E, b.E), b.E + c.E - a.E), Math.Max(Math.Max(a.N, b.N), b.N + c.N - a.N));
            if (!box.Intersects(req.Extent)) continue;
            var im = ImmagineOriginale(o);
            string nome = basePath + "_OI_" + o.NomeMappa + (im.Png ? ".png" : ".jpg");
            File.Copy(im.File, nome, true);
            (double X, double Y) T(double e, double n) => origine switch
            {
                OrigineDxf.GaussBoaga => ((Func<(double, double)>)(() => { var (la, lo) = Crs.FromUtm(req.Zone, e, n); var g = Crs.ToGaussBoaga(la, lo); return (g.E, g.N); }))(),
                OrigineDxf.BaricentroSelezione => (e - offE, n - offN),
                OrigineDxf.CassiniSoldner when cassini != null => cassini.Applica(e, n),
                _ => (e, n),
            };
            // file mondo nello stesso sistema del DXF; in catastale è quello originale dell'Agenzia
            string jgw = Path.ChangeExtension(nome, im.Png ? ".pgw" : ".jgw");
            if (!im.Png && origine == OrigineDxf.CassiniSoldner && o.Sistema == SistemaOi.CassiniSoldner) File.Copy(Path.ChangeExtension(o.FileImmagine, ".jgw"), jgw, true);
            else File.WriteAllText(jgw, DxfExporter.WorldFile(im.W, im.H, T(a.E, a.N), T(b.E, b.N), T(c.E, c.N)));
            res.Add((new DxfImmagine("ORIGINALE_IMPIANTO", Path.GetFileName(nome), im.W, im.H,
                new PointD(a.E, a.N), new PointD(b.E, b.N), new PointD(c.E, c.N), im.Png), nome));
        }
        // sviluppi rimessi al loro posto
        foreach (var sm in SviluppiSullaMappa())
        {
            var a = Crs.ToUtm(req.Zone, sm.TL.Lat, sm.TL.Lon); var b = Crs.ToUtm(req.Zone, sm.TR.Lat, sm.TR.Lon); var c = Crs.ToUtm(req.Zone, sm.BL.Lat, sm.BL.Lon);
            var box = new BBox(Math.Min(Math.Min(a.E, b.E), c.E), Math.Min(Math.Min(a.N, b.N), c.N),
                               Math.Max(Math.Max(a.E, b.E), b.E + c.E - a.E), Math.Max(Math.Max(a.N, b.N), b.N + c.N - a.N));
            if (!box.Intersects(req.Extent)) continue;
            string nome = basePath + "_OI_" + Path.GetFileNameWithoutExtension(sm.File) + ".png";
            File.Copy(sm.File, nome, true);
            (double X, double Y) T2(double e, double n) => origine switch
            {
                OrigineDxf.GaussBoaga => ((Func<(double, double)>)(() => { var (la, lo) = Crs.FromUtm(req.Zone, e, n); var g = Crs.ToGaussBoaga(la, lo); return (g.E, g.N); }))(),
                OrigineDxf.BaricentroSelezione => (e - offE, n - offN),
                OrigineDxf.CassiniSoldner when cassini != null => cassini.Applica(e, n),
                _ => (e, n),
            };
            File.WriteAllText(Path.ChangeExtension(nome, ".pgw"), DxfExporter.WorldFile(sm.W, sm.H, T2(a.E, a.N), T2(b.E, b.N), T2(c.E, c.N)));
            res.Add((new DxfImmagine("ORIGINALE_IMPIANTO", Path.GetFileName(nome), sm.W, sm.H,
                new PointD(a.E, a.N), new PointD(b.E, b.N), new PointD(c.E, c.N), true), nome));
        }
        return res;
    }

    // ------------------------------------------------------------------ misura, visura, copia sul computer

    /// <summary>Pulsante "?" che apre la guida al capitolo indicato.</summary>
    private Button BottoneAiuto(string capitolo)
    {
        var b = new Button { Content = "?", FontWeight = FontWeight.Bold, MinWidth = 28, Padding = new Thickness(6, 2), HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(b, "Guida: " + capitolo);
        b.Click += (_, _) => new GuidaWindow(capitolo).Show(this);
        return b;
    }

    /// <summary>Il controllo con accanto il pulsante "?" della guida.</summary>
    private Control ConAiuto(Control c, string capitolo)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var b = BottoneAiuto(capitolo);
        b.Margin = new Thickness(4, 0, 0, 0);
        Grid.SetColumn(b, 1);
        g.Children.Add(c); g.Children.Add(b);
        return g;
    }

    /// <summary>Contorni della riga 7 portati in gradi con le posizioni dei punti già calcolate (i vertici mancanti si saltano).</summary>
    private static List<(List<(double Lat, double Lon)> Punti, string Linea)> ContorniSullaMappa(List<Pregeo.Contorno> contorni, Dictionary<string, (double Lat, double Lon)> pos)
    {
        var l = new List<(List<(double Lat, double Lon)>, string)>();
        foreach (var c in contorni)
        {
            var pts = c.Vertici.Where(pos.ContainsKey).Select(v => pos[v]).ToList();
            if (pts.Count >= 2) l.Add((pts, c.Linea));
        }
        return l;
    }

    // ======================================================================= DEM (Miglioria proposta da Claude)

    private Dem? _dem2;

    private void MenuDem(Control dove)
    {
        var voci = new List<Control>();
        var carica = new MenuItem { Header = "Carica un DEM (TINITALY, Copernicus, SRTM, .asc/.tif/.hgt/.zip)…" };
        carica.Click += async (_, _) => { var d = await ScegliDem("Modello digitale del terreno"); if (d != null) { _map.Dem = d; _map.InvalidaDem(); _searchStatus.Text = DescriviDem(d); } };
        voci.Add(carica);
        if (_map.Dem is { } dem)
        {
            var ombra = new MenuItem { Header = "Ombreggiatura", ToggleType = MenuItemToggleType.CheckBox, IsChecked = _map.DemOmbra };
            ombra.Click += (_, _) => { _map.DemOmbra = !_map.DemOmbra; _map.InvalidaDem(); };
            var curve = new MenuItem { Header = $"Curve di livello (ogni {_map.EquidistanzaEffettiva():0.#} m, marcate ogni {_map.EquidistanzaEffettiva() * 5:0.#} m)", ToggleType = MenuItemToggleType.CheckBox, IsChecked = _map.DemCurve };
            curve.Click += (_, _) => { _map.DemCurve = !_map.DemCurve; _map.InvalidaDem(); };
            var eqm = new MenuItem { Header = "Equidistanza" };
            var eqv = new List<Control>();
            foreach (var v in new[] { 0.0, 1, 2, 5, 10, 25, 50, 100 })
            {
                var mi = new MenuItem { Header = v == 0 ? "Automatica secondo la scala" : $"{v} m", ToggleType = MenuItemToggleType.Radio, IsChecked = _map.DemEquidistanza == v };
                mi.Click += (_, _) => { _map.DemEquidistanza = v; _map.InvalidaDem(); };
                eqv.Add(mi);
            }
            eqm.ItemsSource = eqv;
            var opac = new MenuItem { Header = "Intensità dell'ombreggiatura" };
            opac.ItemsSource = new[] { 0.3, 0.55, 0.8 }.Select(v => { var mi = new MenuItem { Header = $"{v * 100:0}%", ToggleType = MenuItemToggleType.Radio, IsChecked = Math.Abs(_map.OpacitaDem - v) < 0.01 }; mi.Click += (_, _) => { _map.OpacitaDem = v; Strato("dem").OpacitaPercento = (int)Math.Round(v * 100); _map.InvalidaDem(); _stratiWin?.Ricarica(); }; return mi; }).ToList();
            var prof = new MenuItem { Header = "Profilo lungo l'ultima linea misurata", IsEnabled = _map.MisureSalvate.Any(m => !m.Area) };
            prof.Click += (_, _) => _ = ProfiloDem(false);
            var conf = new MenuItem { Header = _dem2 == null ? "Confronta con un secondo DEM…" : $"Confronta con {_dem2.Nome}" };
            conf.Click += (_, _) => _ = ConfrontaDem();
            var info = new MenuItem { Header = "Informazioni sul DEM…" };
            info.Click += (_, _) => _ = Dialogs.Info(this, "DEM", DescriviDem(dem) + (_dem2 != null ? "\n\nSecondo DEM: " + DescriviDem(_dem2) : "") + "\n\n" + CitazioniDem);
            var togli = new MenuItem { Header = "Togli il DEM" };
            togli.Click += (_, _) => { _map.Dem = null; _dem2 = null; _map.InvalidaDem(); };
            voci.AddRange(new Control[] { new Separator(), ombra, curve, eqm, opac, new Separator(), prof, conf, new Separator(), info, togli });
        }
        new ContextMenu { ItemsSource = voci, Placement = PlacementMode.Bottom }.Open(dove);
    }

    private const string CitazioniDem =
        "Citazioni: TINITALY – Tarquini S. et al. (2023), TINITALY, a digital elevation model of Italy with a 10 meters cell size (Version 1.1), INGV, " +
        "https://doi.org/10.13127/tinitaly/1.1 (CC BY 4.0). Copernicus DEM GLO-30 – © DLR e.V. 2010-2014 e © Airbus Defence and Space GmbH 2014-2018, " +
        "fornito nell'ambito del programma COPERNICUS dall'Unione europea e dall'ESA. SRTM – NASA/USGS. Geoidi EGM96 ed EGM2008 – NGA, griglie di GeographicLib.";

    private static string DescriviDem(Dem d)
    {
        var (lo0, la0, lo1, la1) = d.Ingombro();
        var inv = CultureInfo.InvariantCulture;
        int validi = d.Z.Count(v => !float.IsNaN(v));
        return $"{d.Nome}: {d.Nx}×{d.Ny} celle da {d.PassoMetri:0.#} m, " + (d.ZonaUtm > 0 ? $"UTM {d.ZonaUtm}N" : "coordinate geografiche") +
               $", {Dem.NomeRiferimento(d.Riferimento)}; da {la0.ToString("0.000", inv)},{lo0.ToString("0.000", inv)} a {la1.ToString("0.000", inv)},{lo1.ToString("0.000", inv)}" +
               (validi > 0 ? $"; quote da {d.Z.Where(v => !float.IsNaN(v)).Min():0.#} a {d.Z.Where(v => !float.IsNaN(v)).Max():0.#} m" : "; nessuna quota valida");
    }

    private async Task<Dem?> ScegliDem(string titolo, string? percorso = null)
    {
        string? path = percorso;
        if (path == null)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = titolo,
                FileTypeFilter = new[] { new FilePickerFileType("DEM (GeoTIFF, ESRI ASCII, SRTM .hgt, zip)") { Patterns = new[] { "*.tif", "*.tiff", "*.asc", "*.hgt", "*.zip" } } },
            });
            path = files.FirstOrDefault()?.TryGetLocalPath();
        }
        if (path == null) return null;
        Dem d;
        try { d = await Task.Run(() => Dem.Leggi(path, 32)); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or FormatException or ArgumentException or IndexOutOfRangeException)
        { await Dialogs.Info(this, "DEM", "File non letto: " + ex.Message); return null; }
        // riferimento delle quote: proposto dal tipo di file, modificabile
        var nomi = new[] { RiferimentoQuote.OrtometricaItalia, RiferimentoQuote.Egm2008, RiferimentoQuote.Egm96, RiferimentoQuote.Ellissoidica, RiferimentoQuote.Sconosciuto };
        var sc = await Dialogs.Scelte(this, "DEM", DescriviDem(d) + "\n\nA cosa sono riferite le quote? (TINITALY: ortometriche italiane; Copernicus: EGM2008; SRTM: EGM96)",
            Array.Empty<(string, bool, bool)>(), "Quote riferite a:", nomi.Select(Dem.NomeRiferimento).ToList(), Array.IndexOf(nomi, d.Riferimento));
        if (sc is not { } s) return null;
        d.Riferimento = nomi[Math.Max(0, s.Voce)];
        return d;
    }

    /// <summary>Quota ellissoidica (h = H + N del geoide del modello), o null se manca il geoide che serve.</summary>
    private static double? Ellissoidica(Dem d, double lat, double lon, double z)
    {
        string? mod = d.Riferimento switch
        {
            RiferimentoQuote.Egm96 => "egm96",
            RiferimentoQuote.Egm2008 or RiferimentoQuote.OrtometricaItalia => "egm2008",
            _ => null,
        };
        if (d.Riferimento == RiferimentoQuote.Ellissoidica) return z;
        if (mod == null) return null;
        return GeoideService.Modello(mod)?.Ondulazione(lat, lon) is double n ? z + n : null;
    }

    private async Task<bool> GeoidiPer(params Dem[] dem)
    {
        var servono = dem.Select(d => d.Riferimento switch { RiferimentoQuote.Egm96 => "egm96", RiferimentoQuote.Egm2008 or RiferimentoQuote.OrtometricaItalia => "egm2008", _ => null })
            .Where(m => m != null).Distinct().Where(m => GeoideService.Modello(m!) == null).ToList();
        if (servono.Count == 0) return true;
        if (!await Dialogs.Confirm(this, "Geoide", $"Per confrontare quote con riferimenti diversi servono i geoidi {string.Join(" e ", servono.Select(m => m!.ToUpperInvariant()))} (GeographicLib, da scaricare una volta). Scaricarli ora?", "Scarica", "Confronta senza correzione"))
            return false;
        foreach (var m in servono)
        {
            try { await GeoideService.ScaricaAsync(m!, new Progress<string>(x => _searchStatus.Text = x), CancellationToken.None); }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or IOException or InvalidDataException or TaskCanceledException)
            { await Dialogs.Info(this, "Geoide", $"Download di {m} non riuscito: {ex.Message}"); return false; }
        }
        _searchStatus.Text = "Geoidi pronti.";
        return true;
    }

    private async Task ProfiloDem(bool conSecondo)
    {
        if (_map.Dem is not { } dem) return;
        var linea = _map.MisureSalvate.LastOrDefault(m => !m.Area).Punti;
        if (linea == null || linea.Count < 2) { await Dialogs.Info(this, "Profilo", "Misura prima una linea (clic destro sulla mappa → Misura lunghezza) e salvala."); return; }
        double passo = Math.Max(1, dem.PassoMetri / 2);
        var p1 = dem.Profilo(linea, passo);
        var serie = new List<(string, Color, List<(double, double?)>)> { (dem.Nome, Color.FromRgb(0x10, 0x5E, 0xD0), p1.Select(p => (p.Distanza, p.Quota)).ToList()) };
        string nota = $"Profilo lungo {p1[^1].Distanza:0.0} m, un punto ogni {passo:0.#} m. Quote di {dem.Nome}: {Dem.NomeRiferimento(dem.Riferimento)}.";
        if (conSecondo && _dem2 is { } d2)
        {
            bool corr = d2.Riferimento != dem.Riferimento && await GeoidiPer(dem, d2);
            var p2 = d2.Profilo(linea, passo).Select(p =>
            {
                if (p.Quota is not double z) return (p.Distanza, (double?)null);
                if (!corr) return (p.Distanza, (double?)z);
                // porta la quota del secondo DEM nel riferimento del primo
                var h = Ellissoidica(d2, p.Lat, p.Lon, z);
                var n1 = Ellissoidica(dem, p.Lat, p.Lon, 0);
                return (p.Distanza, h != null && n1 != null ? h - n1 : (double?)z);
            }).ToList();
            serie.Add((d2.Nome + (corr ? " (riportato al riferimento del primo)" : ""), Color.FromRgb(0xC8, 0x50, 0x00), p2));
            var diff = p1.Zip(p2, (a, b) => a.Quota is double za && b.Item2 is double zb ? zb - za : (double?)null).Where(x => x != null).Select(x => x!.Value).ToList();
            if (diff.Count > 0)
                nota += $"\nDifferenza ({d2.Nome} − {dem.Nome}): media {diff.Average():0.00} m, scarto quadratico {Math.Sqrt(diff.Average(x => x * x)):0.00} m, da {diff.Min():0.00} a {diff.Max():0.00} m" +
                        (corr ? "" : (d2.Riferimento != dem.Riferimento ? " (riferimenti diversi, senza correzione del geoide)" : "")) + ".";
        }
        new ProfiloWindow("Profilo altimetrico", nota, serie).Show(this);
    }

    private async Task ConfrontaDem()
    {
        if (_map.Dem is not { } dem) return;
        if (_dem2 == null)
        {
            _dem2 = await ScegliDem("Secondo DEM da confrontare");
            if (_dem2 == null) return;
        }
        var d2 = _dem2;
        bool corr = d2.Riferimento != dem.Riferimento && await GeoidiPer(dem, d2);
        // statistica delle differenze sulla vista (griglia di 120×120 punti)
        var ext = _map.View.Extent; int z = _map.View.Zone;
        var diff = new List<double>();
        for (int j = 0; j < 120; j++)
            for (int i = 0; i < 120; i++)
            {
                double e = ext.MinX + (i + 0.5) / 120 * ext.Width, n = ext.MinY + (j + 0.5) / 120 * ext.Height;
                var (la, lo) = Crs.FromUtm(z, e, n);
                if (dem.Quota(la, lo) is not double z1 || d2.Quota(la, lo) is not double z2) continue;
                if (corr && Ellissoidica(dem, la, lo, z1) is double h1 && Ellissoidica(d2, la, lo, z2) is double h2) diff.Add(h2 - h1);
                else diff.Add(z2 - z1);
            }
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Primo: " + DescriviDem(dem));
        sb.AppendLine("Secondo: " + DescriviDem(d2));
        sb.AppendLine();
        if (diff.Count == 0) sb.AppendLine("I due DEM non si sovrappongono nella vista.");
        else
        {
            diff.Sort();
            double media = diff.Average(), sqm = Math.Sqrt(diff.Average(x => (x - media) * (x - media)));
            sb.AppendLine($"Differenze (secondo − primo) su {diff.Count} punti della vista" + (corr ? ", portate entrambe a quote ellissoidiche con i geoidi:" : (d2.Riferimento != dem.Riferimento ? ", SENZA correzione del geoide:" : ":")));
            sb.AppendLine($"  media {media:0.00} m, deviazione standard {sqm:0.00} m, mediana {diff[diff.Count / 2]:0.00} m");
            sb.AppendLine($"  5° percentile {diff[(int)(diff.Count * 0.05)]:0.00} m, 95° percentile {diff[(int)(diff.Count * 0.95)]:0.00} m, min {diff[0]:0.00}, max {diff[^1]:0.00} m");
            sb.AppendLine("\nNei DSM (Copernicus, SRTM) le quote comprendono alberi ed edifici: le differenze positive grandi rispetto a un DTM come TINITALY sono quasi sempre vegetazione o costruzioni.");
        }
        var r = await Dialogs.Ask(this, "Confronto tra DEM", sb.ToString(), "Profilo sull'ultima linea misurata", "Cambia il secondo DEM…", "Chiudi");
        if (r == "Profilo sull'ultima linea misurata") await ProfiloDem(true);
        else if (r == "Cambia il secondo DEM…") { _dem2 = null; await ConfrontaDem(); }
    }

    // ======================================================================= file progetto

    private string? _fileProgetto;
    private static readonly System.Text.Json.JsonSerializerOptions OpzioniProgetto = new() { WriteIndented = true };

    private void MenuProgetto(Control dove)
    {
        var nuovo = new MenuItem { Header = "Nuovo (svuota il lavoro)" };
        nuovo.Click += (_, _) => NuovoProgetto();
        var apri = new MenuItem { Header = "Apri progetto…" };
        apri.Click += (_, _) => _ = ApriProgetto();
        var salva = new MenuItem { Header = _fileProgetto != null ? $"Salva ({Path.GetFileName(_fileProgetto)})" : "Salva progetto…", InputGesture = new KeyGesture(Key.S, KeyModifiers.Control) };
        salva.Click += (_, _) => _ = SalvaProgetto(false);
        var salvaCome = new MenuItem { Header = "Salva con nome…" };
        salvaCome.Click += (_, _) => _ = SalvaProgetto(true);
        new ContextMenu { ItemsSource = new Control[] { nuovo, apri, new Separator(), salva, salvaCome }, Placement = PlacementMode.Bottom }.Open(dove);
    }

    private void NuovoProgetto()
    {
        _sel.Clear();
        _map.MisureSalvate = new(); _map.Frazionamento = new(); _map.FrazionamentoEtichette = new(); _ultimoFraz = null;
        FineAppoggio(annulla: true); _rilievo = null; _map.RilievoDxf = null; _map.Appoggi = new();
        _fileProgetto = null;
        _map.InvalidateVisual();
        _searchStatus.Text = "Nuovo progetto.";
    }

    private ProgettoDati DatiProgetto()
    {
        var (lat, lon) = _map.View.CenterLatLon;
        var d = new ProgettoDati
        {
            Comune = _comune?.Codice ?? "", Foglio = _foglioBox.Text ?? "", Lat = lat, Lon = lon, Mpp = _map.View.Mpp,
            Selezione = _sel.Where(x => x.F.Ref != null).Select(x => $"{x.F.Ref!.CodiceComune}|{x.F.Ref.Sezione}|{x.F.Ref.FoglioLabel}|{x.F.Label}").ToList(),
            Misure = _map.MisureSalvate.Select(m => new MisuraDati { Punti = m.Punti.Select(q => new[] { q.Lat, q.Lon }).ToList(), Area = m.Area, Testo = m.Testo }).ToList(),
            Frazionamento = _map.Frazionamento.Select(f => new[] { f.A.Lat, f.A.Lon, f.B.Lat, f.B.Lon }).ToList(),
            FrazionamentoTesti = _map.FrazionamentoEtichette.Select(t => new TestoDati { Testo = t.Testo, Lat = t.Lat, Lon = t.Lon }).ToList(),
            FrazParticella = _ultimoFraz?.Particella ?? "",
            FrazParti = _ultimoFraz?.Parti.Select(p => new[] { (double)p.Numero, p.Area }).ToList() ?? new(),
        };
        var nomiOi = _oiPosizionati.Select(p => p.Oi.NomeMappa).ToHashSet(StringComparer.OrdinalIgnoreCase);
        d.Originali = new OriginaliDati
        {
            Mostra = S.MostraOriginali, OpacitaPercento = S.OpacitaOriginaliPercento, Nascosti = S.OriginaliNascosti.ToList(),
            Ritaglio = S.OriginaliRitaglio, CartaTrasparente = S.OriginaliCartaTrasparente, CartaBianca = S.OriginaliCartaBianca,
            CatastoSoloLinee = S.CatastoSoloLineeSuOriginali, LineeRosse = S.CatastoLineeRosse, Campitura = S.CampituraFabbricatiAttuali,
            Sviluppi = S.SviluppiApplicati.Where(sv => nomiOi.Contains(sv.NomeMappa)).ToList(),
        };
        d.Stampa = new StampaDati
        {
            Scala = int.TryParse(_scaleBox.Text, out var sc) ? sc : S.ScalaEsportazione, FormatoFisso = _pdfFormato, FormatoVoce = _pdfFormatoVoce,
            SuMisuraW = _pdfSuMisura.W, SuMisuraH = _pdfSuMisura.H, TavolaOriginale = _pdfTavolaOi, TavolaConfronto = _pdfTavolaConfronto,
            Committente = S.CartiglioCommittente, Pratica = S.CartiglioPratica, Note = S.CartiglioNote,
        };
        if (_rilievo is { } r)
            d.Rilievo = new RilievoDati
            {
                Percorso = r.Percorso, Layer = r.Layer, SistemaFile = r.SistemaFile, LavoroCatastale = r.LavoroCatastale, Zona = r.Zona, ZonaFile = r.ZonaFile,
                ComuneAggancio = r.ComuneAggancio, FoglioAggancio = r.FoglioAggancio, PreOx = r.PreOx, PreOy = r.PreOy, PreCx = r.PreCx, PreCy = r.PreCy, PreK = r.PreK,
                ConScala = r.ConScala, Coppie = r.Coppie.Select(c => new[] { c.File.X, c.File.Y, c.Mappa.X, c.Mappa.Y }).ToList(),
                Triplici = r.Coppie.Select(c => c.Triplice).ToList(), Nomi = r.NomiCoppie.ToList(),
            };
        return d;
    }

    private async Task SalvaProgetto(bool chiediNome)
    {
        string? path = chiediNome ? null : _fileProgetto;
        if (path == null)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Salva progetto", SuggestedFileName = (_comune?.Nome ?? "progetto") + ".cmap", DefaultExtension = "cmap",
                FileTypeChoices = new[] { new FilePickerFileType("Progetto CADASTRAL-MAP") { Patterns = new[] { "*.cmap" } } },
            });
            path = file?.TryGetLocalPath();
            if (path == null) return;
        }
        await File.WriteAllTextAsync(path, System.Text.Json.JsonSerializer.Serialize(DatiProgetto(), OpzioniProgetto));
        _fileProgetto = path;
        _searchStatus.Text = $"Progetto salvato in {Path.GetFileName(path)}.";
    }

    private async Task ApriProgetto(string? path = null)
    {
        if (path == null)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Apri progetto",
                FileTypeFilter = new[] { new FilePickerFileType("Progetto CADASTRAL-MAP") { Patterns = new[] { "*.cmap" } } },
            });
            path = files.FirstOrDefault()?.TryGetLocalPath();
            if (path == null) return;
        }
        ProgettoDati? d;
        try { d = System.Text.Json.JsonSerializer.Deserialize<ProgettoDati>(await File.ReadAllTextAsync(path)); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException) { await Dialogs.Info(this, "Progetto", "Progetto non leggibile: " + ex.Message); return; }
        if (d == null) return;
        NuovoProgetto();
        _fileProgetto = path;
        var avvisi = new List<string>();
        var com = AppServices.Comuni.ByCode(d.Comune);
        if (com != null) { SetComune(com); _comuneBox.Text = com.Nome; }
        _foglioBox.Text = d.Foglio;
        _map.View.SetCenterLatLon(d.Lat, d.Lon);
        if (d.Mpp > 0) _map.View.SetMpp(d.Mpp);
        _map.Refresh();
        _map.MisureSalvate = d.Misure.Select(m => (m.Punti.Select(q => (q[0], q[1])).ToList(), m.Area, m.Testo)).ToList();
        _map.Frazionamento = d.Frazionamento.Where(f => f.Length >= 4).Select(f => ((f[0], f[1]), (f[2], f[3]))).ToList();
        _map.FrazionamentoEtichette = d.FrazionamentoTesti.Select(t => (t.Testo, t.Lat, t.Lon)).ToList();
        if (d.FrazParti.Count > 0) _ultimoFraz = (d.FrazParticella, d.FrazParti.Select(p => ((int)p[0], p[1])).ToList());
        if (d.Stampa is { } st)
        {
            if (st.Scala > 0) _scaleBox.Text = st.Scala.ToString(CultureInfo.InvariantCulture);
            (_pdfFormato, _pdfFormatoVoce, _pdfTavolaOi, _pdfTavolaConfronto) = (st.FormatoFisso, st.FormatoVoce, st.TavolaOriginale, st.TavolaConfronto);
            if (st.SuMisuraW > 0 && st.SuMisuraH > 0) _pdfSuMisura = (st.SuMisuraW, st.SuMisuraH);
            (S.CartiglioCommittente, S.CartiglioPratica, S.CartiglioNote) = (st.Committente, st.Pratica, st.Note);
        }
        if (d.Originali is { } od)
        {
            (S.OriginaliRitaglio, S.OriginaliCartaTrasparente, S.OriginaliCartaBianca) = (od.Ritaglio, od.CartaTrasparente, od.CartaBianca);
            (S.CatastoSoloLineeSuOriginali, S.CatastoLineeRosse, S.CampituraFabbricatiAttuali) = (od.CatastoSoloLinee, od.LineeRosse, od.Campitura);
            S.OpacitaOriginaliPercento = od.OpacitaPercento;
            S.OriginaliNascosti = od.Nascosti.ToList();
            foreach (var sv in od.Sviluppi)
            {
                S.SviluppiApplicati.RemoveAll(x => x.NomeMappa == sv.NomeMappa && x.X0 == sv.X0 && x.Y0 == sv.Y0);
                S.SviluppiApplicati.Add(sv);
            }
            S.MostraOriginali = od.Mostra;
            S.Save();
            _opOi.Value = od.OpacitaPercento;
            _chkOi.IsChecked = od.Mostra;
            AggiornaOriginali();
            _stratiWin?.Ricarica();
        }
        else S.Save();
        if (d.Rilievo is { } rd)
        {
            if (!File.Exists(rd.Percorso)) avvisi.Add($"Rilievo non trovato: {rd.Percorso}");
            else
            {
                try
                {
                    var dis = await Task.Run(() => rd.Percorso.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase) ? DwgLettore.Leggi(rd.Percorso) : DxfLettore.Leggi(rd.Percorso));
                    if (rd.Layer.Count > 0) { var tenuti = rd.Layer.ToHashSet(StringComparer.OrdinalIgnoreCase); dis = dis.Filtra(tenuti.Contains); }
                    var r = new RilievoCaricato
                    {
                        Originale = dis, Nome = Path.GetFileName(rd.Percorso), Percorso = rd.Percorso, Layer = rd.Layer, SistemaFile = rd.SistemaFile,
                        Zona = rd.Zona, ZonaFile = rd.ZonaFile, ComuneAggancio = rd.ComuneAggancio, FoglioAggancio = rd.FoglioAggancio,
                        PreOx = rd.PreOx, PreOy = rd.PreOy, PreCx = rd.PreCx, PreCy = rd.PreCy, PreK = rd.PreK, ConScala = rd.ConScala,
                    };
                    bool ok = true;
                    if (rd.LavoroCatastale)
                    {
                        var ag = AggancioPer(rd.ComuneAggancio, rd.FoglioAggancio, new());
                        if (ag is { } a) { r.LavoroCatastale = true; r.H = a.H; r.Zona = a.Zona; }
                        else { ok = false; avvisi.Add("Il rilievo era in coordinate catastali, ma l'aggancio del comune non c'è più."); }
                    }
                    if (ok)
                    {
                        r.ImpostaPre();
                        for (int i = 0; i < rd.Coppie.Count; i++)
                        {
                            var c = rd.Coppie[i];
                            r.Coppie.Add((new PointD(c[0], c[1]), new PointD(c[2], c[3]), i < rd.Triplici.Count && rd.Triplici[i]));
                            r.NomiCoppie.Add(i < rd.Nomi.Count ? rd.Nomi[i] : "");
                        }
                        if (r.Coppie.Count >= 2) CalcolaAppoggio(r);
                        _rilievo = r;
                        AggiornaRilievoSullaMappa();
                    }
                }
                catch (Exception ex) when (ex is InvalidDataException or IOException or FormatException) { avvisi.Add("Rilievo non letto: " + ex.Message); }
            }
        }
        if (com != null && d.Selezione.Count > 0)
        {
            var ct = NewSearchCts();
            foreach (var k in d.Selezione)
            {
                var c = k.Split('|');
                if (c.Length < 4) continue;
                var cm = AppServices.Comuni.ByCode(c[0]) ?? com;
                _searchStatus.Text = $"Riapro la particella {c[3]} del foglio {c[2]}…";
                try { var (p, _) = await Task.Run(() => AppServices.Catasto.TrovaParticellaAsync(cm, c[1], c[2], c[3], ct, null, false), ct); AddSelection(p); }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { avvisi.Add($"Particella {c[2]}/{c[3]}: {ex.Message}"); }
            }
        }
        _map.InvalidateVisual();
        _searchStatus.Text = $"Progetto {Path.GetFileName(path)} aperto.";
        if (avvisi.Count > 0) await Dialogs.Info(this, "Progetto", string.Join("\n", avvisi));
    }

    // ======================================================================= rilievo DXF e punti di appoggio

    /// <summary>
    /// Rilievo DXF caricato: disegno originale, sistema di lavoro (catastale del comune se c'è l'aggancio, altrimenti UTM della vista)
    /// e trasformazione dal file al sistema di lavoro.
    /// </summary>
    private sealed class RilievoCaricato
    {
        public DisegnoDxf Originale = new();
        public string Nome = "";
        public string SistemaFile = "";             // "locale", "catastale", "utm"
        public bool LavoroCatastale;                 // sistema di lavoro catastale (Cassini-Soldner) o UTM
        public int Zona;                             // fuso UTM (della vista o dell'aggancio)
        public Helmert2D? H;                         // UTM(Zona) → catastale
        public Func<PointD, PointD> Pre = p => p;    // dal file al sistema di lavoro, prima dell'appoggio
        public string Percorso = "";
        public List<string> Layer = new();
        /// <summary>Posa provvisoria del rilievo locale: origine nel sistema di lavoro, centro del disegno, fattore di scala.</summary>
        public double PreOx, PreOy, PreCx, PreCy, PreK = 1;
        public int ZonaFile;
        public string ComuneAggancio = "";
        public int FoglioAggancio;

        public void ImpostaPre()
        {
            if (SistemaFile == "locale") { double ox = PreOx, oy = PreOy, cx = PreCx, cy = PreCy, k = PreK; Pre = p => new PointD(ox + (p.X - cx) * k, oy + (p.Y - cy) * k); }
            else if (SistemaFile == "utm" && LavoroCatastale) { int zf = ZonaFile; Pre = p => { var (la, lo) = Crs.FromUtm(zf, p.X, p.Y); return DaGradi(la, lo); }; }
            else Pre = p => p;
        }
        public Rototraslazione.Esito? Appoggio;      // correzione stimata sui punti di appoggio
        public List<(PointD File, PointD Mappa, bool Triplice)> Coppie = new();
        /// <summary>Nome di ogni coppia (il fiduciale, o vuoto per i vertici di mappa), parallelo a <see cref="Coppie"/>.</summary>
        public List<string> NomiCoppie = new();
        public string NomeCoppia(int i) => i < NomiCoppie.Count && NomiCoppie[i].Length > 0 ? NomiCoppie[i] : Coppie[i].Triplice ? "triplice" : "vertice di mappa";
        public bool ConScala;

        public PointD InLavoro(PointD f)
        {
            if (SistemaFile == "locale")
            {
                if (Appoggio == null) return Pre(f);
                var (e, n) = Rototraslazione.Applica(Appoggio, Pre(f).X, Pre(f).Y);
                return new PointD(e, n);
            }
            var w = Pre(f);
            if (Appoggio == null) return w;
            var (e2, n2) = Rototraslazione.Applica(Appoggio, w.X, w.Y);
            return new PointD(e2, n2);
        }

        public (double Lat, double Lon) Gradi(PointD w)
        {
            if (LavoroCatastale) { var (e, n) = H!.Inversa(w.X, w.Y); return Crs.FromUtm(Zona, e, n); }
            return Crs.FromUtm(Zona, w.X, w.Y);
        }

        public PointD DaGradi(double lat, double lon)
        {
            var (e, n) = Crs.ToUtm(Zona, lat, lon);
            if (!LavoroCatastale) return new PointD(e, n);
            var (x, y) = H!.Applica(e, n);
            return new PointD(x, y);
        }

        public string NomeSistema => LavoroCatastale ? "catastali (Cassini-Soldner del comune): Y = Est, X = Nord" : $"UTM fuso {Zona} (ETRF2000)";
    }

    private RilievoCaricato? _rilievo;
    private bool _confrontoSuperfici;

    private static bool Dentro(IReadOnlyList<PointD> r, PointD p)
    {
        bool d = false;
        for (int i = 0, j = r.Count - 1; i < r.Count; j = i++)
            if ((r[i].Y > p.Y) != (r[j].Y > p.Y) && p.X < (r[j].X - r[i].X) * (p.Y - r[i].Y) / (r[j].Y - r[i].Y) + r[i].X) d = !d;
        return d;
    }

    /// <summary>
    /// Superficie di un contorno chiuso del rilievo orientato confrontata con quella della particella sotto il clic
    /// (dal CXF se caricato, altrimenti dalla mappa web).
    /// </summary>
    private async Task ConfrontaSuperfici(double e, double n)
    {
        if (_rilievo is not { } r) return;
        var (lat, lon) = Crs.FromUtm(_map.View.Zone, e, n);
        var pW = r.DaGradi(lat, lon);
        double kR = r.LavoroCatastale ? 1 : MapControl.ScalaUtm(pW.X), k2R = kR * kR;
        var chiusi = r.Originale.Linee
            .Where(l => l.Punti.Count >= 3 && (l.Chiusa || Math.Abs(l.Punti[0].X - l.Punti[^1].X) + Math.Abs(l.Punti[0].Y - l.Punti[^1].Y) < 1e-6))
            .Select(l => (Linea: l, W: l.Punti.Select(r.InLavoro).ToList()))
            .Where(x => Dentro(x.W, pW))
            .Select(x => (x.Linea, x.W, Area: Math.Abs(Frazionamento.Area(new List<PointD[]> { x.W.ToArray() })) / k2R))
            .OrderBy(x => x.Area).ToList();
        if (chiusi.Count == 0) { await Dialogs.Info(this, "Confronto superfici", "Nel punto cliccato non c'è un contorno chiuso del rilievo (serve una polilinea chiusa)."); return; }
        var c = chiusi[0];
        _searchStatus.Text = "Identifico la particella…";
        var (p, _) = await Task.Run(() => AppServices.Ade.IdentifyAsync(lon, lat, CancellationToken.None));
        _searchStatus.Text = "";
        var it = CultureInfo.GetCultureInfo("it-IT");
        var righe = new List<string[]> { new[] { $"Contorno del rilievo (layer {c.Linea.Layer})", c.Area.ToString("N2", it), "" } };
        if (p != null)
        {
            string fonte;
            double ap;
            if (FrazionamentoDaCxf(p) is { } cx) { ap = Frazionamento.Area(cx.Anelli) / cx.K2; fonte = "CXF " + cx.Nome; }
            else
            {
                int z = _map.View.Zone;
                var polys = ExportService.ToUtm(p, z);
                double kk = MapControl.ScalaUtm(polys[0].Bounds.MinX);
                ap = polys.Sum(q => q.Area()) / (kk * kk); fonte = "mappa web";
            }
            righe.Add(new[] { $"Particella {p.Label} (foglio {p.Ref?.FoglioLabel}) – {fonte}", ap.ToString("N2", it), "" });
            double d = c.Area - ap;
            righe.Add(new[] { "Differenza rilievo − mappa", d.ToString("+#,##0.00;-#,##0.00;0,00", it), (ap > 0 ? d / ap * 100 : 0).ToString("+0.0;-0.0;0.0", it) + " %" });
        }
        else righe.Add(new[] { "Nessuna particella nel punto cliccato", "", "" });
        new TabellaWindow("Confronto superfici",
            $"Superfici sul terreno (m²), rilievo orientato in coordinate {r.NomeSistema}. La differenza misura l'accordo con la mappa, che ha la sua tolleranza grafica: è un aiuto alla lettura, non la superficie da dichiarare.",
            new[] { "Elemento", "Superficie (m²)", "Differenza %" }, righe).Show(this);
    }
    /// <summary>Appoggio in corso: vertice del rilievo già scelto, in attesa del vertice di mappa.</summary>
    private sealed class StatoAppoggio { public PointD? FileScelto; }
    private StatoAppoggio? _appoggio;
    private List<PuntiTriplici.Vertice> _verticiLavoro = new();

    private async Task RilievoDxf(string? percorso = null)
    {
        if (_rilievo != null && percorso == null)
        {
            var r0 = await Dialogs.Ask(this, "Rilievo DXF", $"Rilievo caricato: {_rilievo.Nome}, in coordinate {_rilievo.NomeSistema}." +
                (_rilievo.Appoggio is { } ap ? $"\nOrientato su {ap.PuntiDoppi} punti di appoggio, scarto quadratico medio {ap.Sqm.ToString("0.000", It)} m." : "\nNon ancora orientato su punti di appoggio."),
                "Punti di appoggio…", "Scostamenti dalla mappa", "Confronto superfici", "Esporta DXF orientato…", "Togli il rilievo", "Carica un altro DXF…", "Chiudi");
            switch (r0)
            {
                case "Confronto superfici":
                    _confrontoSuperfici = true;
                    _searchStatus.Text = "Confronto superfici: clic dentro un contorno chiuso del rilievo (una polilinea chiusa), sopra la particella da confrontare.";
                    return;
                case "Punti di appoggio…": await AvviaAppoggio(); return;
                case "Scostamenti dalla mappa": await ScostamentiRilievo(); return;
                case "Esporta DXF orientato…": await EsportaRilievoOrientato(); return;
                case "Togli il rilievo": FineAppoggio(annulla: true); _rilievo = null; _map.RilievoDxf = null; _map.InvalidateVisual(); return;
                case "Carica un altro DXF…": break;
                default: return;
            }
        }
        string? path = percorso;
        if (path == null)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Rilievo in DXF o DWG (piano quotato, rilievo planimetrico)",
                FileTypeFilter = new[] { new FilePickerFileType("DXF o DWG") { Patterns = new[] { "*.dxf", "*.DXF", "*.dwg", "*.DWG" } } },
            });
            path = files.FirstOrDefault()?.TryGetLocalPath();
        }
        if (path == null) return;
        DisegnoDxf dis;
        try { dis = await Task.Run(() => path.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase) ? DwgLettore.Leggi(path) : DxfLettore.Leggi(path)); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or FormatException) { await Dialogs.Info(this, "Rilievo DXF", "DXF non letto: " + ex.Message); return; }
        if (dis.Linee.Count + dis.Punti.Count == 0) { await Dialogs.Info(this, "Rilievo DXF", "Nel disegno non ci sono linee né punti."); return; }
        // Miglioria proposta da Claude: scelta dei layer. Molti disegni contengono anche la mappa (blocchi, originale d'impianto)
        // in un'altra posizione: si propongono solo i layer che stanno attorno ai punti del rilievo.
        var layer = dis.Layer();
        if (layer.Count > 1)
        {
            var delRilievo = dis.LayerDelRilievo();
            var sc = await Dialogs.Scelte(this, "Rilievo DXF – layer",
                $"{Path.GetFileName(path)}: scegli i layer del rilievo. Quelli lontani dai punti del rilievo (di solito la mappa inserita nel disegno) sono già tolti.",
                layer.Select(l => ($"{l.Layer}  ({l.Entita})", delRilievo.Contains(l.Layer), true)).ToList());
            if (sc is not { } scelte) return;
            var tenuti = layer.Where((l, i) => scelte.Scelte[i]).Select(l => l.Layer).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (tenuti.Count == 0) return;
            dis = dis.Filtra(tenuti.Contains);
            if (dis.Linee.Count + dis.Punti.Count == 0) { await Dialogs.Info(this, "Rilievo DXF", "Nei layer scelti non ci sono linee né punti."); return; }
        }
        var bb = dis.Ingombro;
        double cx = (bb.MinX + bb.MaxX) / 2, cy = (bb.MinY + bb.MaxY) / 2;
        // suggerimento sul sistema dalle coordinate
        string ipotesi = cy > 3_000_000 && cx > 100_000 && cx < 900_000 ? "UTM" : Math.Abs(cx) < 100_000 && Math.Abs(cy) < 100_000 && (Math.Abs(cx) > 2000 || Math.Abs(cy) > 2000) ? "catastali" : "locali";
        var sist = await Dialogs.Ask(this, "Rilievo DXF",
            $"{Path.GetFileName(path)}: {dis.Linee.Count} linee, {dis.Punti.Count} punti, {dis.Testi.Count} testi; centro del disegno X {cx.ToString("0.00", It)}  Y {cy.ToString("0.00", It)} " +
            $"(sembrano coordinate {ipotesi}).\n\nIn che coordinate è il disegno? In ogni caso poi lo orienti riconoscendo tre punti di appoggio sui confini delle particelle, " +
            "meglio se punti triplici (dove si incontrano tre particelle).",
            "Locali dello strumento", "Catastali del comune", "UTM ETRF2000", "Annulla");
        if (sist is not ("Locali dello strumento" or "Catastali del comune" or "UTM ETRF2000")) return;

        var ril = new RilievoCaricato { Originale = dis, Nome = Path.GetFileName(path), Zona = _map.View.Zone, Percorso = path, ZonaFile = _map.View.Zone,
                                        Layer = dis.Layer().Select(l => l.Layer).ToList(), ComuneAggancio = _comune?.Codice ?? "" };
        ril.SistemaFile = sist == "Locali dello strumento" ? "locale" : sist == "Catastali del comune" ? "catastale" : "utm";
        // sistema di lavoro: catastale del comune scelto se c'è l'aggancio (sempre, se il file è catastale)
        int.TryParse(_foglioBox.Text?.Trim(), out var fg);
        var ag = _comune != null ? AggancioPer(_comune.Codice, fg, new()) : null;
        if (ril.SistemaFile == "catastale" && ag == null)
        {
            await Dialogs.Info(this, "Rilievo DXF", _comune == null ? "Scegli prima il comune nella ricerca: serve il suo aggancio Cassini-Soldner."
                : $"Per {_comune.Nome} manca l'aggancio Cassini-Soldner: carica un CXF del comune, crea l'aggancio dai punti fiduciali o agganciane un originale d'impianto.");
            return;
        }
        ril.FoglioAggancio = fg;
        if (ag is { } a)
        {
            ril.LavoroCatastale = true; ril.H = a.H; ril.Zona = a.Zona;
        }
        var (vlat, vlon) = _map.View.CenterLatLon;
        if (ril.SistemaFile == "locale")
        {
            // posa provvisoria al centro della vista, senza rotazione (in UTM con il fattore di scala della proiezione)
            var c = ril.DaGradi(vlat, vlon);
            (ril.PreOx, ril.PreOy, ril.PreCx, ril.PreCy) = (c.X, c.Y, cx, cy);
            ril.PreK = ril.LavoroCatastale ? 1 : MapControl.ScalaUtm(c.X);
        }
        else if (ril.SistemaFile == "utm" && !ril.LavoroCatastale) ril.Zona = _map.View.Zone;
        ril.ImpostaPre();
        _rilievo = ril;
        // Miglioria proposta da Claude: se nel disegno ci sono i fiduciali scritti (PF24/0020/B696...) e c'è la TAF del comune,
        // il rilievo si orienta subito sui fiduciali; poi si possono aggiungere i punti di appoggio sui confini.
        if (ril.SistemaFile == "locale" && _comune != null)
        {
            var pfDis = dis.Fiduciali();
            // fiduciali dalla TAF (coordinate catastali, servono l'aggancio) e dai CXF caricati del comune (coordinate del file)
            var taf = ril.LavoroCatastale ? TafService.Punti(_comune.Codice).Where(p => p.Sistema == SistemaTaf.CassiniSoldner).ToList() : new();
            var daTaf = new List<(string Nome, PointD File, PointD Mappa, string Info)>();
            var daCxf = new List<(string Nome, PointD File, PointD Mappa, string Info)>();
            var cacheCxf = new Dictionary<string, CxfFoglio?>();
            foreach (var (nome, pf) in pfDis)
            {
                if (Rototraslazione.NomeFiduciale(nome) is not { } nf) continue;
                int? fgp = nf.Foglio ?? (fg > 0 ? fg : null);
                if (fgp == null) continue;
                string all = nf.Allegato is null or "0" ? "" : nf.Allegato;
                var t = taf.FirstOrDefault(x => x.Numero == nf.Numero && x.Foglio == fgp && (x.Allegato == all || (x.Allegato == "0" && all == "")));
                if (t != null) daTaf.Add((nome, pf, new PointD(t.Est, t.Nord), $"attend. {t.Attendibilita}"));
                foreach (var c in S.FogliCxf.Where(c => c.Usa && c.Comune == _comune.Codice && c.Foglio == fgp && c.Georef != null && c.FileSalvato != null && File.Exists(c.FileSalvato)))
                {
                    if (!cacheCxf.TryGetValue(c.FileSalvato!, out var cf))
                    {
                        try { cf = CxfFoglio.LeggiFile(c.FileSalvato!).FirstOrDefault(); } catch (Exception ex) { CrashLog.Write(ex); cf = null; }
                        cacheCxf[c.FileSalvato!] = cf;
                    }
                    var fc = cf?.Fiduciali.FirstOrDefault(x => int.TryParse(x.Numero.Trim(), out var nx) && nx == nf.Numero);
                    if (fc == null || c.Georef!.Sistema == SistemaCxf.Geografico) continue;
                    var g = c.Georef;
                    var (la, lo) = g.ToLatLon(fc.X, fc.Y);
                    daCxf.Add((nome, pf, ril.DaGradi(la, lo), "CXF " + c.NomeMappa));
                    break;
                }
            }
            if (daTaf.Count >= 2 || daCxf.Count >= 2)
            {
                var testo = $"Nel disegno ci sono {pfDis.Count} punti fiduciali scritti.\n" +
                            (daTaf.Count > 0 ? $"Nella TAF di {_comune.Nome}: " + string.Join(", ", daTaf.Select(x => $"{x.Nome} ({x.Info})")) + ".\n" : "") +
                            (daCxf.Count > 0 ? "Nei CXF caricati (posizione disegnata sulla mappa): " + string.Join(", ", daCxf.Select(x => x.Nome)) + ".\n" : "") +
                            "\nOriento il rilievo sui fiduciali? Poi potrai aggiungere i punti di appoggio sui confini (punti triplici) e togliere i fiduciali con scarti grandi.";
                var bottoni = new List<string>();
                if (daTaf.Count >= 2) bottoni.Add("Fiduciali della TAF");
                if (daCxf.Count >= 2) bottoni.Add("Fiduciali dei CXF");
                bottoni.Add("Solo punti di appoggio");
                var ra = await Dialogs.Ask(this, "Rilievo DXF", testo, bottoni.ToArray());
                var scelti = ra == "Fiduciali della TAF" ? daTaf : ra == "Fiduciali dei CXF" ? daCxf : null;
                if (scelti != null)
                {
                    foreach (var x in scelti) { ril.Coppie.Add((x.File, x.Mappa, false)); ril.NomiCoppie.Add(x.Nome + (ra == "Fiduciali dei CXF" ? " (CXF)" : " (TAF)")); }
                    CalcolaAppoggio(ril);
                    AggiornaRilievoSullaMappa();
                    if (ril.Appoggio != null)
                    {
                        var g0 = ril.Gradi(ril.InLavoro(new PointD(cx, cy)));
                        _map.View.SetCenterLatLon(g0.Lat, g0.Lon);
                        _appoggio = new StatoAppoggio();
                        await CaricaVerticiMappa();
                        AggiornaRilievoSullaMappa();
                        await RiepilogoAppoggio(ril);
                        return;
                    }
                }
            }
            else if (pfDis.Count >= 2)
                _searchStatus.Text = $"Nel disegno ci sono {pfDis.Count} fiduciali scritti, ma non li trovo né nella TAF né nei CXF caricati di {_comune.Nome}: scarica la TAF o carica i CXF dei fogli.";
        }
        AggiornaRilievoSullaMappa();
        if (ril.SistemaFile != "locale")
        {
            var g = ril.Gradi(ril.InLavoro(new PointD(cx, cy)));
            _map.View.SetCenterLatLon(g.Lat, g.Lon);
        }
        _map.InvalidateVisual();
        await AvviaAppoggio();
    }

    private void AggiornaRilievoSullaMappa()
    {
        if (_rilievo is not { } r) { _map.RilievoDxf = null; return; }
        _map.RilievoDxf = r.Originale.Trasforma(p => { var g = r.Gradi(r.InLavoro(p)); return new PointD(g.Lon, g.Lat); });
        _map.Appoggi = r.Coppie.Select((c, i) => (i + 1, r.Gradi(r.InLavoro(c.File)), ((double, double)?)r.Gradi(c.Mappa))).ToList();
        _map.InvalidateVisual();
    }

    private async Task AvviaAppoggio()
    {
        if (_rilievo is not { } r) return;
        var scelta = await Dialogs.Ask(this, "Punti di appoggio",
            "Riconosci almeno tre punti di appoggio sui confini delle particelle:\n" +
            "1) clic su un vertice del rilievo (in viola);\n2) clic sul vertice corrispondente della mappa.\n\n" +
            "Meglio i punti triplici, dove si incontrano tre particelle (cerchi verdi): sono univoci e di solito materializzati. " +
            "Dopo tre punti il programma orienta il rilievo e mostra gli scarti; puoi aggiungerne altri. Esc per interrompere." +
            (r.SistemaFile == "locale" ? "\n\nIl disegno è provvisoriamente al centro della vista: spostati prima sulla zona del rilievo." : ""),
            "Inizia", "Ricomincia da capo", "Annulla");
        if (scelta == "Ricomincia da capo") { r.Coppie.Clear(); r.NomiCoppie.Clear(); r.Appoggio = null; }
        else if (scelta != "Inizia") return;
        _appoggio = new StatoAppoggio();
        await CaricaVerticiMappa();
        _map.AgganciaMappa = true; // durante gli appoggi l'osnap è sempre attivo (mappa dell'Agenzia e CXF)
        _ = AggiornaVerticiAggancio(true);
        AggiornaRilievoSullaMappa();
        TestoAppoggio();
    }

    private void TestoAppoggio()
    {
        if (_rilievo is not { } r || _appoggio == null) return;
        int n = r.Coppie.Count + 1;
        _searchStatus.Text = _appoggio.FileScelto == null
            ? $"Punto di appoggio {n}: clic su un vertice del rilievo (viola). " + (r.Coppie.Count >= 3 ? "Oppure Esc per finire." : "Esc per interrompere.")
            : $"Punto di appoggio {n}: ora clic sul vertice corrispondente della mappa (meglio un punto triplice, cerchio verde).";
    }

    /// <summary>Vertici dei confini nella vista, dal servizio dell'Agenzia, con i punti triplici.</summary>
    private async Task CaricaVerticiMappa()
    {
        _verticiLavoro = new();
        _map.VerticiMappa = new();
        if (_rilievo is not { } r) return;
        if (_map.ScalaVideo > 5000) { _searchStatus.Text = "Avvicinati (sotto 1:5.000) per vedere i punti triplici della mappa."; return; }
        try
        {
            _searchStatus.Text = "Scarico i confini delle particelle nella vista…";
            var vb = _map.View.ExtentLonLat;
            double mx = vb.Width * 0.2, my = vb.Height * 0.2;
            var feats = await AppServices.Ade.GetFeaturesAsync("CP:CadastralParcel", new BBox(vb.MinX - mx, vb.MinY - my, vb.MaxX + mx, vb.MaxY + my), CancellationToken.None);
            var parts = feats.Select(f => (f.RefText.Length > 0 ? f.RefText : f.Label, f.Polygons.SelectMany(p => p.Rings).Select(ring => ring.Select(q => r.DaGradi(q.Y, q.X)).ToArray())));
            // strade e acque non sono particelle: il vuoto attorno a un vertice conta come una particella in più
            _verticiLavoro = (await Task.Run(() => PuntiTriplici.Calcola(parts, 0.05)))
                .Where(v => { var g = r.Gradi(v.P); return g.Lon >= vb.MinX && g.Lon <= vb.MaxX && g.Lat >= vb.MinY && g.Lat <= vb.MaxY; }).ToList();
            _map.VerticiMappa = _verticiLavoro.Select(v => { var g = r.Gradi(v.P); return (g.Lat, g.Lon, v.Triplice); }).ToList();
        }
        catch (Exception ex) when (ex is IOException or System.Net.Http.HttpRequestException or TaskCanceledException or GmlParser.WfsException)
        {
            CrashLog.Write(ex);
            _searchStatus.Text = "Confini non scaricati: i vertici si cercano al clic.";
        }
        _map.InvalidateVisual();
    }

    private async Task ClicAppoggio(double e, double n)
    {
        if (_rilievo is not { } r || _appoggio is not { } st) return;
        var clic = _map.SchermoDaUtm(e, n);
        double Dist(double lat, double lon) { var s = _map.LonLatToScreen(lat, lon); return Math.Sqrt(Math.Pow(s.X - clic.X, 2) + Math.Pow(s.Y - clic.Y, 2)); }
        if (st.FileScelto == null)
        {
            // vertice del rilievo più vicino al clic (entro 15 pixel)
            PointD? best = null; double bd = 15;
            foreach (var v in r.Originale.Vertici())
            {
                var g = r.Gradi(r.InLavoro(v));
                double d = Dist(g.Lat, g.Lon);
                if (d < bd) { bd = d; best = v; }
            }
            if (best == null) { _searchStatus.Text = "Nessun vertice del rilievo vicino al clic: clicca su uno spigolo o un punto viola."; return; }
            st.FileScelto = best;
            var gs = r.Gradi(r.InLavoro(best.Value));
            _map.Appoggi = _map.Appoggi.Append((r.Coppie.Count + 1, gs, ((double, double)?)null)).ToList();
            _map.InvalidateVisual();
            TestoAppoggio();
            return;
        }
        // vertice di mappa: prima i triplici entro 15 pixel, poi gli altri entro 10, poi lo spigolo della particella cliccata
        PuntiTriplici.Vertice? vb = null; double vd = 15;
        foreach (var v in _verticiLavoro.Where(v => v.Triplice))
        {
            var g = r.Gradi(v.P); double d = Dist(g.Lat, g.Lon);
            if (d < vd) { vd = d; vb = v; }
        }
        if (vb == null)
        {
            vd = 10;
            foreach (var v in _verticiLavoro)
            {
                var g = r.Gradi(v.P); double d = Dist(g.Lat, g.Lon);
                if (d < vd) { vd = d; vb = v; }
            }
        }
        PointD mappa; bool triplice; string nota;
        if (vb != null) { mappa = vb.P; triplice = vb.Triplice; nota = (vb.Triplice ? "punto triplice" : "vertice") + " tra " + string.Join(", ", vb.Etichette.Select(x => x.Split('.').Last())); }
        else if (_map.Osnap(clic) is { } os && os.Fonte != FonteOsnap.Rilievo)
        {
            var (la, lo) = Crs.FromUtm(_map.View.Zone, os.E, os.N);
            mappa = r.DaGradi(la, lo); triplice = false; nota = Osnap.Descrivi(os).ToLowerInvariant();
        }
        else
        {
            var (lat, lon) = Crs.FromUtm(_map.View.Zone, e, n);
            var (p, _) = await Task.Run(() => AppServices.Ade.IdentifyAsync(lon, lat, CancellationToken.None));
            PointD? pb = null; double pd = 12;
            if (p != null)
                foreach (var ring in p.Polygons.SelectMany(q => q.Rings))
                    foreach (var q in ring) { double d = Dist(q.Y, q.X); if (d < pd) { pd = d; pb = r.DaGradi(q.Y, q.X); } }
            if (pb == null) { _searchStatus.Text = "Nessun vertice di mappa vicino al clic: clicca su uno spigolo di particella."; return; }
            mappa = pb.Value; triplice = false; nota = $"spigolo della particella {p!.Label}";
        }
        r.Coppie.Add((st.FileScelto.Value, mappa, triplice));
        while (r.NomiCoppie.Count < r.Coppie.Count - 1) r.NomiCoppie.Add("");
        r.NomiCoppie.Add("");
        st.FileScelto = null;
        if (r.Coppie.Count >= 2) CalcolaAppoggio(r);
        AggiornaRilievoSullaMappa();
        if (r.Coppie.Count < 3) { TestoAppoggio(); _searchStatus.Text = $"Punto {r.Coppie.Count} ({nota}). " + _searchStatus.Text; return; }
        await RiepilogoAppoggio(r);
    }

    /// <summary>Stima la rototraslazione (rigida o con scala) dai punti di appoggio, nel sistema di lavoro.</summary>
    private static void CalcolaAppoggio(RilievoCaricato r)
    {
        var pts = r.Coppie.Select((c, i) => { var w = r.Pre(c.File); return new PuntoRilievo { Nome = (i + 1).ToString(), X = w.X, Y = w.Y }; }).ToList();
        var doppi = r.Coppie.Select((c, i) => ((i + 1).ToString(), (c.Mappa.X, c.Mappa.Y))).ToDictionary(x => x.Item1, x => x.Item2);
        r.Appoggio = Rototraslazione.Calcola(pts, doppi, r.ConScala && r.Coppie.Count >= 3);
    }

    private async Task RiepilogoAppoggio(RilievoCaricato r)
    {
        var ap = r.Appoggio!;
        var it = CultureInfo.GetCultureInfo("it-IT");
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Rilievo orientato su {r.Coppie.Count} punti di appoggio ({r.Coppie.Count(c => c.Triplice)} triplici, {r.NomiCoppie.Count(n => n.Length > 0)} fiduciali), in coordinate {r.NomeSistema}.");
        sb.AppendLine($"Rotazione {ap.Rotazione.ToString("0.0000", It)}°, scala {(r.ConScala ? ap.Scala.ToString("0.000000", It) : "1 (rigida)")}, scarto quadratico medio {ap.Sqm.ToString("0.000", It)} m.");
        sb.AppendLine("\nScarti sui punti di appoggio (distanza tra il punto del rilievo orientato e il vertice di mappa o le coordinate TAF del fiduciale):");
        for (int i = 0; i < r.Coppie.Count; i++)
        {
            var w = r.InLavoro(r.Coppie[i].File); var m = r.Coppie[i].Mappa;
            double d = Math.Sqrt(Math.Pow(w.X - m.X, 2) + Math.Pow(w.Y - m.Y, 2));
            sb.AppendLine($"  {i + 1} ({r.NomeCoppia(i)}): {d.ToString("N2", it)} m");
        }
        sb.AppendLine("\nGli scarti misurano l'accordo tra rilievo e mappa: la mappa ha la sua tolleranza grafica (di solito decimetri o metri), " +
                      "quindi scarti grandi su un solo punto indicano più spesso un punto sbagliato che un rilievo sbagliato. " +
                      "È un aiuto alla lettura: l'inquadramento valido resta quello sui punti fiduciali in Pregeo.");
        var r1 = await Dialogs.Ask(this, "Punti di appoggio", sb.ToString(),
            "Aggiungi un punto", r.ConScala ? "Rototraslazione rigida" : "Con fattore di scala", "Togli un punto…", "Tabella…", "Accetta", "Ricomincia");
        switch (r1)
        {
            case "Tabella…":
            {
                var righeA = r.Coppie.Select((c, i) =>
                {
                    var w = r.InLavoro(c.File);
                    double d = Math.Sqrt(Math.Pow(w.X - c.Mappa.X, 2) + Math.Pow(w.Y - c.Mappa.Y, 2));
                    return new[] { (i + 1).ToString(), r.NomeCoppia(i), c.Mappa.X.ToString("0.000", It), c.Mappa.Y.ToString("0.000", It), w.X.ToString("0.000", It), w.Y.ToString("0.000", It), d.ToString("0.000", it) };
                }).ToList();
                new TabellaWindow("Punti di appoggio", $"Coordinate {r.NomeSistema}; scarto quadratico medio {ap.Sqm.ToString("0.000", It)} m.",
                    new[] { "N.", "Punto", "Mappa X", "Mappa Y", "Rilievo X", "Rilievo Y", "Scarto (m)" }, righeA).Show(this);
                await RiepilogoAppoggio(r);
                return;
            }
            case "Aggiungi un punto": TestoAppoggio(); return;
            case "Rototraslazione rigida": r.ConScala = false; CalcolaAppoggio(r); AggiornaRilievoSullaMappa(); await RiepilogoAppoggio(r); return;
            case "Con fattore di scala": r.ConScala = true; CalcolaAppoggio(r); AggiornaRilievoSullaMappa(); await RiepilogoAppoggio(r); return;
            case "Togli un punto…":
            {
                var tn = await Dialogs.Input(this, "Punti di appoggio", "Numero del punto da togliere:", r.Coppie.Count.ToString());
                if (!int.TryParse(tn?.Trim(), out var ix) || ix < 1 || ix > r.Coppie.Count) { await RiepilogoAppoggio(r); return; }
                r.Coppie.RemoveAt(ix - 1);
                if (ix - 1 < r.NomiCoppie.Count) r.NomiCoppie.RemoveAt(ix - 1);
                if (r.Coppie.Count >= 2) CalcolaAppoggio(r); else r.Appoggio = null;
                AggiornaRilievoSullaMappa();
                if (r.Coppie.Count >= 3) { await RiepilogoAppoggio(r); return; }
                TestoAppoggio(); return;
            }
            case "Ricomincia": r.Coppie.Clear(); r.NomiCoppie.Clear(); r.Appoggio = null; AggiornaRilievoSullaMappa(); TestoAppoggio(); return;
            case "Accetta":
                FineAppoggio(annulla: false);
                _searchStatus.Text = $"Rilievo orientato su {r.Coppie.Count} punti, sqm {ap.Sqm.ToString("0.000", It)} m. \"Rilievo DXF…\" per scostamenti ed esportazione.";
                return;
            default: TestoAppoggio(); return;
        }
    }

    private void FineAppoggio(bool annulla)
    {
        if (_appoggio == null) return;
        _appoggio = null;
        _map.VerticiMappa = new();
        _map.AgganciaMappa = _map.MisuraAttiva && S.AgganciaMappa;
        if (annulla) _searchStatus.Text = "Punti di appoggio interrotti.";
        AggiornaRilievoSullaMappa();
    }

    // Miglioria proposta da Claude: scostamenti tra i vertici del rilievo orientato e i vertici di mappa vicini,
    // per vedere dove il rilievo e la mappa non concordano (aiuto alla lettura, non un controllo di Pregeo).
    private async Task ScostamentiRilievo()
    {
        if (_rilievo is not { } r) return;
        if (_verticiLavoro.Count == 0) await CaricaVerticiMappa();
        if (_verticiLavoro.Count == 0) { await Dialogs.Info(this, "Scostamenti", "Vertici di mappa non disponibili: avvicinati alla zona del rilievo (sotto 1:5.000) e riprova."); return; }
        var ver = r.Originale.Vertici().Select(v => r.InLavoro(v)).ToList();
        var righe = new List<(double D, PuntiTriplici.Vertice V)>();
        foreach (var v in _verticiLavoro)
        {
            double best = double.MaxValue;
            foreach (var w in ver) { double d = Math.Sqrt(Math.Pow(w.X - v.P.X, 2) + Math.Pow(w.Y - v.P.Y, 2)); if (d < best) best = d; }
            if (best <= 3) righe.Add((best, v));
        }
        var it = CultureInfo.GetCultureInfo("it-IT");
        string nota = $"Vertici di mappa con un vertice del rilievo entro 3 m: {righe.Count} (di {_verticiLavoro.Count} nella vista)" +
                      (righe.Count > 0 ? $"; scostamento medio {righe.Average(x => x.D).ToString("N2", it)} m, massimo {righe.Max(x => x.D).ToString("N2", it)} m." : ".") +
                      " La mappa catastale ha una sua tolleranza: i numeri servono a capire dove rilievo e mappa divergono, non a validare l'atto.";
        var tab = righe.OrderByDescending(x => x.D).Select(x =>
        {
            var g = r.Gradi(x.V.P);
            return new[] { x.D.ToString("0.00", it), x.V.Triplice ? "triplice" : "vertice", string.Join(", ", x.V.Etichette.Select(q => q.Split('.').Last())),
                           x.V.P.X.ToString("0.00", It), x.V.P.Y.ToString("0.00", It) };
        }).ToList();
        new TabellaWindow("Scostamenti rilievo – mappa", nota, new[] { "Scostamento (m)", "Tipo", "Particelle", r.LavoroCatastale ? "Y (Est)" : "E", r.LavoroCatastale ? "X (Nord)" : "N" }, tab).Show(this);
    }

    // Miglioria proposta da Claude: esportazione del rilievo orientato in DXF, nel sistema di lavoro, con i punti di appoggio.
    private async Task EsportaRilievoOrientato()
    {
        if (_rilievo is not { } r) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Rilievo orientato in DXF", SuggestedFileName = Path.GetFileNameWithoutExtension(r.Nome) + (r.LavoroCatastale ? "_catastale.dxf" : "_utm.dxf"), DefaultExtension = "dxf",
            FileTypeChoices = new[] { new FilePickerFileType("DXF") { Patterns = new[] { "*.dxf" } } },
        });
        var path = file?.TryGetLocalPath();
        if (path == null) return;
        var w = new DxfWriter(S.DxfVersione);
        var layers = r.Originale.Linee.Select(l => l.Layer).Concat(r.Originale.Punti.Select(p => p.Layer)).Concat(r.Originale.Testi.Select(t => t.Layer)).Distinct().ToList();
        foreach (var l in layers) w.AddLayer(l, "#C000C0", 0.18, false);
        w.AddLayer("APPOGGI", "#008822", 0.35, false);
        foreach (var l in r.Originale.Linee) w.AddPolyline(l.Layer, l.Punti.Select(p => { var q = r.InLavoro(p); return (q.X, q.Y); }).ToList(), l.Chiusa);
        foreach (var p in r.Originale.Punti) { var q = r.InLavoro(p.P); w.AddLine(p.Layer, q.X - 0.15, q.Y, q.X + 0.15, q.Y); w.AddLine(p.Layer, q.X, q.Y - 0.15, q.X, q.Y + 0.15); }
        foreach (var t in r.Originale.Testi) { var q = r.InLavoro(t.P); w.AddText(t.Layer, q.X, q.Y, t.Altezza, t.Valore, 0, 0, t.Rotazione + (r.Appoggio?.Rotazione ?? 0)); }
        for (int i = 0; i < r.Coppie.Count; i++) w.AddText("APPOGGI", r.Coppie[i].Mappa.X + 0.3, r.Coppie[i].Mappa.Y + 0.3, 0.8, $"A{i + 1}{(r.Coppie[i].Triplice ? " triplice" : "")}");
        using (var fs = File.Create(path)) w.Save(fs);
        _searchStatus.Text = $"Rilievo orientato salvato in {Path.GetFileName(path)}, coordinate {r.NomeSistema}.";
    }

    /// <summary>Azione da eseguire quando la misura ha 2 punti (direzione del frazionamento).</summary>
    private Func<Task>? _dopoMisura;

    private SelItem? ParticellaScelta() => _selList.SelectedItem as SelItem ?? (_sel.Count == 1 ? _sel[0] : null);

    /// <summary>Frazionamento: la particella scelta nella lista, la direzione da 2 clic sulla mappa, poi parti uguali o superfici.</summary>
    private async Task AvviaFrazionamento()
    {
        var s = ParticellaScelta();
        if (s == null) { await Dialogs.Info(this, "Frazionamento", "Scegli nella lista la particella da frazionare (cercala, oppure Ctrl+clic sulla mappa)."); return; }
        var modo = await Dialogs.Ask(this, "Frazionamento",
            $"Particella {s.F.Label}: come vuoi tracciare le dividenti?\n\n" +
            "• Parallele a una direzione: 2 clic sulla mappa per la direzione; parti uguali o superfici assegnate.\n" +
            "• Per un punto fisso: 1° clic sul punto (es. uno spigolo), 2° clic verso dove va la dividente; superficie da staccare.\n" +
            "• Fascia di larghezza data: 1 clic vicino al lato (es. lungo la strada); larghezza della fascia.\n" +
            "• Perpendicolari a un lato: 1 clic vicino al lato; parti uguali o superfici a partire dal primo vertice del lato.",
            "Parallele a una direzione", "Per un punto fisso", "Fascia di larghezza data", "Perpendicolari a un lato", "Annulla");
        int clic = modo switch { "Parallele a una direzione" or "Per un punto fisso" => 2, "Fascia di larghezza data" or "Perpendicolari a un lato" => 1, _ => 0 };
        if (clic == 0) return;
        _map.Frazionamento = new(); _map.FrazionamentoEtichette = new();
        _map.Misura.Clear();
        _map.ModoMisura = MapControl.TipoMisura.Linea;
        _map.AgganciaMappa = false;
        _map.MisuraAttiva = true;
        _btnMisura.Content = "Annulla";
        _puntiDopoMisura = clic;
        _dopoMisura = () => CalcolaFrazionamento(s, modo!);
        _searchStatus.Text = $"Frazionamento della particella {s.F.Label} – " + modo switch
        {
            "Per un punto fisso" => "clic sul punto fisso (si aggancia allo spigolo vicino), poi clic verso dove deve andare la dividente.",
            "Fascia di larghezza data" => "clic vicino al lato lungo cui staccare la fascia.",
            "Perpendicolari a un lato" => "clic vicino al lato a cui le dividenti devono essere perpendicolari.",
            _ => "2 clic sulla mappa per la direzione delle dividenti; la prima parte è dal lato della linea tracciata.",
        } + " Esc per annullare.";
        _map.InvalidateVisual();
    }

    /// <summary>Clic richiesti prima di eseguire <see cref="_dopoMisura"/>.</summary>
    private int _puntiDopoMisura = 2;
    /// <summary>Ultimo frazionamento: particella e superfici delle parti (per la tabella del PDF).</summary>
    private (string Particella, List<(int Numero, double Area)> Parti)? _ultimoFraz;

    private async Task<List<double>?> ChiediAreeFrazionamento(List<PointD[]> anelli, double k2, string daDove)
    {
        var modo = await Dialogs.Ask(this, "Frazionamento", "Come la divido?", "Parti uguali", "Superfici assegnate", "Annulla");
        try
        {
            if (modo == "Parti uguali")
            {
                var t = await Dialogs.Input(this, "Frazionamento", "Numero di parti uguali:", "2");
                if (!int.TryParse(t?.Trim(), out var np) || np < 2 || np > 100) return null;
                return Frazionamento.PartiUguali(anelli, np);
            }
            if (modo == "Superfici assegnate")
            {
                var t = await Dialogs.Input(this, "Frazionamento",
                    $"Superfici delle parti in m², separate da punto e virgola, a partire {daDove} (es. 500; 320,5). L'ultima parte prende il resto:", "");
                if (string.IsNullOrWhiteSpace(t)) return null;
                return t.Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => NumeroItaliano(x) * k2).ToList();
            }
        }
        catch (FormatException) { await Dialogs.Info(this, "Frazionamento", "Valori non validi: scrivi numeri separati da punto e virgola (es. 500; 320,5)."); }
        return null;
    }

    private static double NumeroItaliano(string x)
    {
        var v = x.Trim().Replace(" ", "").Replace("m²", "").Replace("mq", "").Replace("m", "");
        if (v.Contains(',')) v = v.Replace(".", "").Replace(',', '.');
        return double.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private async Task CalcolaFrazionamento(SelItem s, string modoTaglio)
    {
        var f = s.F;
        var it = CultureInfo.GetCultureInfo("it-IT");
        int zv = _map.View.Zone;
        var clicGradi = _map.Misura.Select(m => Crs.FromUtm(zv, m.E, m.N)).ToList();
        _map.Misura.Clear();
        // coordinate di calcolo: catastali se c'è l'aggancio del comune, altrimenti UTM con il fattore di scala tolto dalle aree
        var ag = f.Ref is { } rf ? AggancioPer(rf.CodiceComune, rf.Foglio, new()) : null;
        int zona = ag?.Zona ?? zv;
        Func<double, double, PointD> daGradi = ag is { } a
            ? (lat, lon) => { var (e, n) = Crs.ToUtm(zona, lat, lon); var (x, y) = a.H.Applica(e, n); return new PointD(x, y); }
            : (lat, lon) => { var (e, n) = Crs.ToUtm(zona, lat, lon); return new PointD(e, n); };
        Func<PointD, (double Lat, double Lon)> inGradi = ag is { } a2
            ? p => { var (e, n) = a2.H.Inversa(p.X, p.Y); return Crs.FromUtm(zona, e, n); }
            : p => Crs.FromUtm(zona, p.X, p.Y);
        var poligono = f.Polygons.OrderByDescending(p => p.Area()).FirstOrDefault();
        if (poligono == null) return;
        var anelli = poligono.Rings.Select(r => r.Select(q => daGradi(q.Y, q.X)).ToArray()).ToList();
        double k2 = 1;
        if (ag == null) { double kk = MapControl.ScalaUtm(anelli[0].Average(q => q.X)); k2 = kk * kk; }
        string sist = ag != null ? "coordinate catastali (Cassini-Soldner del comune): Y = Est, X = Nord" : $"UTM fuso {zona} (ETRF2000)";
        string fonte = "dalla mappa";
        bool catastali = ag != null;
        // forma precisa: il contorno della particella nel CXF caricato, nelle sue coordinate
        if (FrazionamentoDaCxf(f) is { } cx)
        {
            anelli = cx.Anelli; daGradi = cx.DaGradi; inGradi = cx.InGradi; k2 = cx.K2; sist = cx.Sistema; catastali = cx.Catastali;
            fonte = "dal CXF " + cx.Nome;
        }
        double totale = Frazionamento.Area(anelli) / k2;
        var clicW = clicGradi.Select(g => daGradi(g.Lat, g.Lon)).ToList();
        if (clicW.Count == 0) return;
        double k = Math.Sqrt(k2);
        string intestazione = $"Particella {f.Label} (foglio {f.Ref?.FoglioLabel}): superficie {fonte} {totale.ToString("N2", it)} m².\n\n";

        Frazionamento.Esito es;
        string descrizione;
        try
        {
            switch (modoTaglio)
            {
                case "Per un punto fisso":
                {
                    // il punto fisso si aggancia al vertice più vicino entro 12 pixel
                    var p0 = clicW[0];
                    double tol = _map.View.Mpp * 12 * k;
                    var vv = anelli.SelectMany(r => r).OrderBy(v => Math.Pow(v.X - p0.X, 2) + Math.Pow(v.Y - p0.Y, 2)).First();
                    bool spigolo = Math.Sqrt(Math.Pow(vv.X - p0.X, 2) + Math.Pow(vv.Y - p0.Y, 2)) <= tol;
                    if (spigolo) p0 = vv;
                    if (clicW.Count < 2) return;
                    var t = await Dialogs.Input(this, "Frazionamento", intestazione + "Superficie da staccare con la dividente per il punto fisso (m²):", "");
                    if (string.IsNullOrWhiteSpace(t)) return;
                    double area;
                    try { area = NumeroItaliano(t); } catch (FormatException) { await Dialogs.Info(this, "Frazionamento", "Superficie non valida."); return; }
                    es = Frazionamento.PerPunto(anelli, p0, clicW[1], area * k2);
                    descrizione = $"Dividente per {(spigolo ? "lo spigolo" : "il punto")} cliccato; la parte 1 è quella di {area.ToString("N2", it)} m².";
                    break;
                }
                case "Fascia di larghezza data":
                {
                    var (la, lb) = Frazionamento.LatoVicino(anelli, clicW[0]);
                    var t = await Dialogs.Input(this, "Frazionamento", intestazione + $"Lato scelto lungo {(Math.Sqrt(Math.Pow(lb.X - la.X, 2) + Math.Pow(lb.Y - la.Y, 2)) / k).ToString("N2", it)} m. Larghezza della fascia (m):", "");
                    if (string.IsNullOrWhiteSpace(t)) return;
                    double larg;
                    try { larg = NumeroItaliano(t); } catch (FormatException) { await Dialogs.Info(this, "Frazionamento", "Larghezza non valida."); return; }
                    es = Frazionamento.Fascia(anelli, la, lb, larg * k);
                    descrizione = $"Fascia di {larg.ToString("N2", it)} m lungo il lato scelto (parte 1).";
                    break;
                }
                case "Perpendicolari a un lato":
                {
                    var (la, lb) = Frazionamento.LatoVicino(anelli, clicW[0]);
                    var aree = await ChiediAreeFrazionamento(anelli, k2, "dal primo vertice del lato");
                    if (aree == null) return;
                    var perp = new PointD(la.X - (lb.Y - la.Y), la.Y + (lb.X - la.X));
                    es = Frazionamento.Calcola(anelli, la, perp, aree);
                    descrizione = "Dividenti perpendicolari al lato scelto, a partire dal suo primo vertice.";
                    break;
                }
                default:
                {
                    if (clicW.Count < 2) return;
                    var aree = await ChiediAreeFrazionamento(anelli, k2, "dal lato della linea tracciata");
                    if (aree == null) return;
                    es = Frazionamento.Calcola(anelli, clicW[0], clicW[1], aree);
                    descrizione = "Dividenti parallele alla direzione tracciata; la prima parte è dal lato della linea.";
                    break;
                }
            }
        }
        catch (ArgumentException ex) { await Dialogs.Info(this, "Frazionamento", ex.Message.Replace("m²", "m² (coordinate di calcolo)")); return; }
        _ultimoFraz = (f.Label, es.Parti.Select(p => (p.Numero, p.Area / k2)).ToList());

        _map.Frazionamento = es.Tagli.SelectMany(t => t.Segmenti).Select(g => (inGradi(g.A), inGradi(g.B))).ToList();
        _map.FrazionamentoEtichette = es.Parti.Select(p => { var g = inGradi(p.Baricentro); return ($"{p.Numero}: {(p.Area / k2).ToString("N2", it)} m²", g.Lat, g.Lon); }).ToList();
        _map.InvalidateVisual();

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Particella {f.Label} (foglio {f.Ref?.FoglioLabel}), superficie {fonte} {totale.ToString("N2", it)} m².");
        sb.AppendLine(descrizione);
        foreach (var p in es.Parti) sb.AppendLine($"  Parte {p.Numero}: {(p.Area / k2).ToString("N2", it)} m²");
        sb.AppendLine($"\nLinee di taglio ({sist}):");
        int nt = 0;
        foreach (var t in es.Tagli)
        {
            nt++;
            foreach (var (a1, b1) in t.Segmenti)
                sb.AppendLine(catastali
                    ? $"  Taglio {nt}: da Y {a1.X.ToString("0.000", It)} X {a1.Y.ToString("0.000", It)} a Y {b1.X.ToString("0.000", It)} X {b1.Y.ToString("0.000", It)}"
                    : $"  Taglio {nt}: da E {a1.X.ToString("0.000", It)} N {a1.Y.ToString("0.000", It)} a E {b1.X.ToString("0.000", It)} N {b1.Y.ToString("0.000", It)}");
            sb.AppendLine($"    lunghezza {(t.Lunghezza / Math.Sqrt(k2)).ToString("N2", it)} m");
        }
        sb.AppendLine((fonte.StartsWith("dal CXF") ? "\nForma della particella dal CXF caricato (vertici della mappa catastale vettoriale)." :
                       "\nForma della particella dalla mappa dell'Agenzia: carica il CXF del foglio per usare i vertici della mappa vettoriale.") +
                      " Non è il rilievo: per l'atto di aggiornamento il frazionamento va rifatto in Pregeo sulle misure. Calcolo ispirato al plugin \"Cadastral Divisions\" di Giulio Fattori (CC BY 4.0).");
        var r = await Dialogs.Ask(this, "Frazionamento", sb.ToString(), "Tabella…", "Salva DXF…", "Copia il testo", "Togli le linee", "Chiudi");
        if (r == "Tabella…")
        {
            var righeF = es.Parti.Select(p => new[] { $"Parte {p.Numero}", (p.Area / k2).ToString("N2", it), "", "", "", "" }).ToList();
            int ntab = 0;
            foreach (var t in es.Tagli)
            {
                ntab++;
                foreach (var (a1, b1) in t.Segmenti)
                    righeF.Add(new[] { $"Dividente {ntab}", "", a1.X.ToString("0.000", It), a1.Y.ToString("0.000", It), b1.X.ToString("0.000", It), b1.Y.ToString("0.000", It) });
            }
            new TabellaWindow("Frazionamento " + f.Label, $"{descrizione} Coordinate {sist}. Studio, da rifare in Pregeo sulle misure.",
                new[] { "Elemento", "Superficie (m²)", "Da X", "Da Y", "A X", "A Y" }, righeF).Show(this);
        }
        else if (r == "Copia il testo") { var cb = TopLevel.GetTopLevel(this)?.Clipboard; if (cb != null) await cb.SetTextAsync(sb.ToString()); }
        else if (r == "Togli le linee") { _map.Frazionamento = new(); _map.FrazionamentoEtichette = new(); _map.InvalidateVisual(); }
        else if (r == "Salva DXF…")
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Frazionamento in DXF", SuggestedFileName = $"frazionamento_{f.Ref?.CodiceComune}_{f.Ref?.Foglio}_{f.Label}.dxf", DefaultExtension = "dxf",
                FileTypeChoices = new[] { new FilePickerFileType("DXF") { Patterns = new[] { "*.dxf" } } },
            });
            var path = file?.TryGetLocalPath();
            if (path == null) return;
            // in DXF X = Est (Y catastale), Y = Nord (X catastale), come le altre esportazioni
            var w = new DxfWriter(S.DxfVersione);
            w.AddLayer("PARTICELLA", "#000000", 0.35, false);
            w.AddLayer("FRAZIONAMENTO", "#D01030", 0.35, false);
            w.AddLayer("FRAZIONAMENTO_TESTI", "#D01030", 0.18, false);
            foreach (var ring in anelli) w.AddPolyline("PARTICELLA", ring.Select(q => (q.X, q.Y)).ToList(), true);
            nt = 0;
            foreach (var t in es.Tagli)
            {
                nt++;
                foreach (var (a1, b1) in t.Segmenti)
                {
                    w.AddLine("FRAZIONAMENTO", a1.X, a1.Y, b1.X, b1.Y);
                    w.AddText("FRAZIONAMENTO_TESTI", a1.X + 0.3, a1.Y + 0.3, 0.8, $"T{nt}a");
                    w.AddText("FRAZIONAMENTO_TESTI", b1.X + 0.3, b1.Y + 0.3, 0.8, $"T{nt}b");
                }
            }
            foreach (var p in es.Parti)
                w.AddText("FRAZIONAMENTO_TESTI", p.Baricentro.X, p.Baricentro.Y, 1.2, $"{p.Numero}: {(p.Area / k2).ToString("0.00", It)} m²", 1, 2);
            using (var fs = File.Create(path)) w.Save(fs);
            _searchStatus.Text = $"Frazionamento salvato in {Path.GetFileName(path)} ({sist}).";
        }
    }

    private sealed record FormaCxf(string Nome, List<PointD[]> Anelli, Func<double, double, PointD> DaGradi, Func<PointD, (double Lat, double Lon)> InGradi,
                                   double K2, string Sistema, bool Catastali);

    /// <summary>Contorno della particella nel CXF caricato del suo foglio, nelle coordinate del file (catastali, UTM o Gauss-Boaga).</summary>
    private FormaCxf? FrazionamentoDaCxf(CadFeature f)
    {
        if (f.Ref is not { } rc) return null;
        string mappa = f.RefText.Split('.')[0];
        foreach (var c in S.FogliCxf.Where(c => c.Usa && c.Georef != null && c.FileSalvato != null && File.Exists(c.FileSalvato)
                     && (string.Equals(c.NomeMappa, mappa, StringComparison.OrdinalIgnoreCase) || (c.Comune == rc.CodiceComune && c.Foglio == rc.Foglio))))
        {
            var g = c.Georef!;
            if (g.Sistema == SistemaCxf.Geografico || (g.Sistema == SistemaCxf.CatastaleLocale && g.Helmert == null)) continue;
            CxfBordo? b;
            try { b = CxfFoglio.LeggiFile(c.FileSalvato!)[0].Particelle.FirstOrDefault(x => string.Equals(x.Codice.Trim(), f.Label.Trim(), StringComparison.OrdinalIgnoreCase)); }
            catch (Exception ex) { CrashLog.Write(ex); continue; }
            if (b == null || b.Anelli.Count == 0) continue;
            var anelli = b.Anelli.Select(r => r.Select(p => { var (e, n) = g.Assi(p.X, p.Y); return new PointD(e, n); }).ToArray()).ToList();
            Func<PointD, (double, double)> inGradi = p => g.Scambio ? g.ToLatLon(p.Y, p.X) : g.ToLatLon(p.X, p.Y);
            double estMedia = anelli[0].Average(q => q.X);
            switch (g.Sistema)
            {
                case SistemaCxf.CatastaleLocale:
                {
                    var h = new Helmert2D { A = g.Helmert![0], B = g.Helmert[1], C = g.Helmert[2], D = g.Helmert[3] };
                    return new FormaCxf(c.NomeMappa, anelli, (lat, lon) => { var (e, n) = Crs.ToUtm(g.Zona, lat, lon); var (x, y) = h.Applica(e, n); return new PointD(x, y); },
                        inGradi, 1, "coordinate catastali del CXF (Cassini-Soldner): Y = Est, X = Nord", true);
                }
                case SistemaCxf.Utm:
                {
                    double k = MapControl.ScalaUtm(estMedia);
                    return new FormaCxf(c.NomeMappa, anelli, (lat, lon) => { var (e, n) = Crs.ToUtm(g.Zona, lat, lon); return new PointD(e, n); },
                        inGradi, k * k, $"UTM fuso {g.Zona} del CXF", false);
                }
                case SistemaCxf.GaussBoaga:
                {
                    var fuso = estMedia < 2.0e6 ? Crs.Fuso.Ovest : Crs.Fuso.Est;
                    double x0 = estMedia - (fuso == Crs.Fuso.Ovest ? 1500000 : 2520000), k = 0.9996 * (1 + x0 * x0 / (2 * 6381000.0 * 6381000.0));
                    return new FormaCxf(c.NomeMappa, anelli, (lat, lon) => { var r = Crs.ToGaussBoaga(lat, lon, fuso); return new PointD(r.E, r.N); },
                        inGradi, k * k, $"Gauss-Boaga fuso {(fuso == Crs.Fuso.Ovest ? "Ovest" : "Est")} del CXF", false);
                }
            }
        }
        return null;
    }

    /// <summary>Dati arricchiti della particella scelta (o identificata) dal servizio gratuito Zornade, con token personale.</summary>
    private async Task DatiZornade()
    {
        var f = ParticellaScelta()?.F ?? _map.Identificata;
        if (f == null) { await Dialogs.Info(this, "Dati particella", "Scegli una particella nella lista o fai clic su una particella della mappa."); return; }
        var token = AppServices.ZornadeToken;
        if (!ZornadeClient.TokenValido(token))
        {
            token = await ChiediTokenZornade();
            if (token == null) return;
        }
        var lp = f.Polygons.OrderByDescending(p => p.Area()).First().LabelPoint();
        _searchStatus.Text = $"Chiedo a Zornade i dati della particella {f.Label}…";
        string testo;
        try
        {
            using var doc = await new ZornadeClient(token!).DettaglioAsync(f.RefText, f.Label, lp.Y, lp.X);
            testo = ZornadeClient.Testo(doc);
            _searchStatus.Text = "";
        }
        catch (ZornadeClient.ZornadeException ex)
        {
            _searchStatus.Text = "";
            var r0 = await Dialogs.Ask(this, "Dati particella", ex.Message, "Cambia token…", "Chiudi");
            if (r0 == "Cambia token…" && await ChiediTokenZornade() != null) await DatiZornade();
            return;
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            _searchStatus.Text = "";
            await Dialogs.Info(this, "Dati particella", "Il servizio Zornade non risponde: riprova più tardi.");
            return;
        }
        var r = await Dialogs.Ask(this, "Dati particella (Zornade)", testo, "Copia", "Apri zornade.com", "Cambia token…", "Chiudi");
        if (r == "Copia") { var cb = TopLevel.GetTopLevel(this)?.Clipboard; if (cb != null) await cb.SetTextAsync(testo); }
        else if (r == "Apri zornade.com") Piattaforma.ApriUrl("https://zornade.com");
        else if (r == "Cambia token…") await ChiediTokenZornade();
    }

    private async Task<string?> ChiediTokenZornade()
    {
        while (true)
        {
            var r = await Dialogs.Ask(this, "Token Zornade",
                "I dati arricchiti delle particelle (rischio sismico, frane e alluvioni, subsidenza, quote e pendenze, uso del suolo, quotazioni OMI, " +
                "vincoli culturali, erosione costiera, potenziale fotovoltaico) vengono dal servizio Zornade, gratuito fino a 10.000 richieste all'ora.\n\n" +
                "Serve un token personale: registrati su app.zornade.com, crea un token con lo scope \"parcels:read\" e incollalo qui. " +
                "Il programma lo conserva cifrato nelle impostazioni e non lo scrive nei log.\n\n" +
                "I dati non vanno ridistribuiti; le fonti e la dicitura \"Dati elaborati da Zornade\" compaiono sotto ogni risultato.",
                "Incolla il token…", "Apri la pagina dei token", "Annulla");
            if (r == "Apri la pagina dei token") { Piattaforma.ApriUrl(ZornadeClient.PaginaToken); continue; }
            if (r != "Incolla il token…") return null;
            var t = await Dialogs.Input(this, "Token Zornade", "Token (inizia con zrn_):", "");
            if (t == null) return null;
            if (!ZornadeClient.TokenValido(t)) { await Dialogs.Info(this, "Token Zornade", "Il token deve essere \"zrn_\" seguito da 64 caratteri esadecimali."); continue; }
            AppServices.ZornadeToken = t.Trim();
            S.Save();
            return t.Trim();
        }
    }

    private void AvviaMisura() => AvviaMisura(MapControl.TipoMisura.Libera);

    private void AvviaMisura(MapControl.TipoMisura tipo)
    {
        if (_map.MisuraAttiva) { FineMisura(); return; }
        _map.Misura.Clear();
        _map.ModoMisura = tipo;
        _map.AgganciaMappa = S.AgganciaMappa;
        _map.MisuraAttiva = true;
        _btnMisura.Content = "Fine misura";
        _searchStatus.Text = tipo switch
        {
            MapControl.TipoMisura.Linea => "Misura lunghezza: clic sui punti; clic destro o \"Fine misura\" per finire, Esc per cancellare.",
            MapControl.TipoMisura.Area => "Misura area: clic sui vertici; clic sul primo punto (cerchio blu) o clic destro per chiudere, Esc per cancellare.",
            _ => "Misura: fai clic sui punti; clic destro o \"Fine misura\" per finire, Esc per cancellare. Con 3 o più punti si calcola anche l'area.",
        } + (S.AgganciaMappa ? " Aggancio ai vertici della mappa attivo (quadrato verde)." : "");
        if (S.AgganciaMappa) _ = AggiornaVerticiAggancio(true);
        _map.InvalidateVisual();
    }

    /// <summary>La misura appena finita resta sulla mappa con il suo valore, finché non si tolgono le misure.</summary>
    private void SalvaMisuraCorrente()
    {
        var m = _map.Misura.ToList();
        if (m.Count < 2) return;
        var it = CultureInfo.GetCultureInfo("it-IT");
        var (lung, _, area, perim) = MapControl.CalcolaMisura(m);
        bool comeArea = _map.ModoMisura == MapControl.TipoMisura.Area && area != null;
        string testo = comeArea ? $"{Math.Round(area!.Value).ToString("N0", it)} m² (perim. {perim!.Value.ToString("N2", it)} m)" : $"{lung.ToString("N2", it)} m";
        int z = _map.View.Zone;
        var punti = m.Select(q => Crs.FromUtm(z, q.E, q.N)).ToList();
        // facoltativo: quote dal DEM e dislivello tra primo e ultimo punto
        if (S.MisureConQuote && !comeArea && _map.Dem is { } dm && dm.Quota(punti[0].Item1, punti[0].Item2) is double q1 && dm.Quota(punti[^1].Item1, punti[^1].Item2) is double q2)
            testo += $" – quote {q1.ToString("0.0", it)} → {q2.ToString("0.0", it)} m, dislivello {(q2 - q1).ToString("+0.0;-0.0;0.0", it)} m";
        _map.MisureSalvate.Add((punti, comeArea, testo));
        _map.Misura.Clear();
        _map.InvalidateVisual();
        if (S.MisureConNome) _ = NominaUltimaMisura();
    }

    /// <summary>Nome facoltativo della misura appena salvata, messo davanti al suo valore.</summary>
    private async Task NominaUltimaMisura()
    {
        if (_map.MisureSalvate.Count == 0) return;
        var nome = await Dialogs.Input(this, "Nome della misura", "Nome della misura (per esempio \"distacco dal confine\"), vuoto per lasciarla senza nome:", "");
        if (string.IsNullOrWhiteSpace(nome)) return;
        var u = _map.MisureSalvate[^1];
        _map.MisureSalvate[^1] = (u.Punti, u.Area, nome.Trim() + ": " + u.Testo);
        _map.InvalidateVisual();
    }

    /// <summary>Elenco delle misure salvate con lunghezze, superfici e totali (esportabile in CSV).</summary>
    private void ElencoMisure()
    {
        int z = _map.View.Zone;
        var it = CultureInfo.GetCultureInfo("it-IT");
        double totL = 0, totA = 0;
        var righe = new List<string[]>();
        int k = 0;
        foreach (var (punti, area, testo) in _map.MisureSalvate)
        {
            var utm = punti.Select(p => Crs.ToUtm(z, p.Lat, p.Lon)).Select(p => (E: p.Item1, N: p.Item2)).ToList();
            var (lung, _, a, per) = MapControl.CalcolaMisura(utm);
            if (area && a != null) totA += a.Value; else totL += lung;
            righe.Add(new[] { (++k).ToString(it), testo, area ? "superficie" : "lunghezza", area ? (per ?? 0).ToString("N2", it) : lung.ToString("N2", it), area && a != null ? Math.Round(a.Value).ToString("N0", it) : "" });
        }
        righe.Add(new[] { "", "Totale", "", totL.ToString("N2", it), totA > 0 ? Math.Round(totA).ToString("N0", it) : "" });
        new TabellaWindow("Misure salvate", "Lunghezze in metri (per le superfici il perimetro) e superfici in m². Il totale delle lunghezze somma solo le misure lineari.",
            new[] { "N.", "Misura", "Tipo", "Lunghezza / perimetro (m)", "Superficie (m²)" }, righe).Show(this);
    }

    /// <summary>Esporta le misure in DXF: in coordinate catastali se il comune ha l'aggancio, altrimenti in UTM.</summary>
    private async Task EsportaMisure()
    {
        if (_map.MisureSalvate.Count == 0) return;
        int.TryParse(_foglioBox.Text?.Trim(), out var fg);
        var ag = _comune != null ? AggancioPer(_comune.Codice, fg, new()) : null;
        bool catastali = false;
        if (ag != null)
        {
            var r = await Dialogs.Ask(this, "Misure in DXF", $"In che coordinate scrivo le misure?", "Catastali di " + _comune!.Nome, "UTM", "Annulla");
            if (r == "Annulla" || r == null) return;
            catastali = r != "UTM";
        }
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Misure in DXF", SuggestedFileName = "misure.dxf", DefaultExtension = "dxf",
            FileTypeChoices = new[] { new FilePickerFileType("DXF") { Patterns = new[] { "*.dxf" } } },
        });
        var path = file?.TryGetLocalPath();
        if (path == null) return;
        int zona = catastali ? ag!.Value.Zona : _map.View.Zone;
        (double X, double Y) C((double Lat, double Lon) g)
        {
            var (e, n) = Crs.ToUtm(zona, g.Lat, g.Lon);
            return catastali ? ag!.Value.H.Applica(e, n) : (e, n);
        }
        var w = new DxfWriter(S.DxfVersione);
        w.AddLayer("MISURE_LINEE", "#C85000", 0.25, false);
        w.AddLayer("MISURE_AREE", "#C85000", 0.35, false);
        w.AddLayer("MISURE_TESTI", "#000000", 0.18, false);
        foreach (var (punti, area, testo) in _map.MisureSalvate)
        {
            var pts = punti.Select(C).ToList();
            w.AddPolyline(area ? "MISURE_AREE" : "MISURE_LINEE", pts, area);
            var pos = area ? (pts.Average(q => q.X), pts.Average(q => q.Y)) : pts[^1];
            w.AddText("MISURE_TESTI", pos.Item1, pos.Item2, 1.0, testo.Replace("²", "2"), area ? 1 : 0, area ? 2 : 0);
        }
        using (var fs = File.Create(path)) w.Save(fs);
        _searchStatus.Text = $"Misure salvate in {Path.GetFileName(path)} ({(catastali ? "coordinate catastali" : $"UTM fuso {zona}")}).";
    }

    /// <summary>Menu del clic destro sulla mappa: misure, aggancio ai vertici, coordinate.</summary>
    private void MenuMappa(double e, double n)
    {
        var mLinea = new MenuItem { Header = "Misura lunghezza" };
        mLinea.Click += (_, _) => AvviaMisura(MapControl.TipoMisura.Linea);
        var mArea = new MenuItem { Header = "Misura area" };
        mArea.Click += (_, _) => AvviaMisura(MapControl.TipoMisura.Area);
        var mSnap = MenuOsnap();
        var mCoord = new MenuItem { Header = "Copia le coordinate di questo punto" };
        mCoord.Click += (_, _) => _ = CopyCoords(e, n);
        var mInfo = new MenuItem { Header = "Coordinate di questo punto (gradi, UTM, MGRS, geoide)…" };
        mInfo.Click += (_, _) => _ = InfoPunto(e, n);
        var mDxf = new MenuItem { Header = $"Esporta le misure in DXF… ({_map.MisureSalvate.Count})", IsEnabled = _map.MisureSalvate.Count > 0 };
        mDxf.Click += (_, _) => _ = EsportaMisure();
        var mElenco = new MenuItem { Header = $"Elenco delle misure con i totali… ({_map.MisureSalvate.Count})", IsEnabled = _map.MisureSalvate.Count > 0 };
        mElenco.Click += (_, _) => ElencoMisure();
        var mNome = new MenuItem { Header = "Chiedi un nome a ogni misura", ToggleType = MenuItemToggleType.CheckBox, IsChecked = S.MisureConNome };
        mNome.Click += (_, _) => { S.MisureConNome = !S.MisureConNome; S.Save(); };
        var mQuote = new MenuItem { Header = "Quote e dislivello nelle misure (con il DEM)", ToggleType = MenuItemToggleType.CheckBox, IsChecked = S.MisureConQuote, IsEnabled = _map.Dem != null };
        mQuote.Click += (_, _) => { S.MisureConQuote = !S.MisureConQuote; S.Save(); };
        var mTogli = new MenuItem { Header = "Togli le misure dalla mappa", IsEnabled = _map.MisureSalvate.Count > 0 };
        mTogli.Click += (_, _) => { _map.MisureSalvate = new(); _map.InvalidateVisual(); };
        var mDati = new MenuItem { Header = "Dati della particella in questo punto" };
        mDati.Click += (_, _) => _ = DatiParticellaQui(e, n);
        var mPf = new MenuItem { Header = "Fiduciali vicini a questo punto", IsEnabled = _pfVisibili.Count > 0 };
        mPf.Click += (_, _) => FiducialiVicini(e, n);
        var menu = new ContextMenu { ItemsSource = new Control[] { mDati, mPf, new Separator(), mLinea, mArea, new Separator(), mSnap, new Separator(), mElenco, mNome, mQuote, mDxf, mTogli, new Separator(), mInfo, mCoord } };
        menu.Open(_map);
    }

    private BBox? _bboxAggancio;

    /// <summary>
    /// Vertici per l'aggancio: confini delle particelle nella vista (servizio dell'Agenzia), bordi dei CXF caricati
    /// (anche fabbricati) e vertici del rilievo DXF. Si ricaricano quando la vista esce dall'area già scaricata.
    /// </summary>
    private async Task AggiornaVerticiAggancio(bool forza)
    {
        var vb = _map.View.ExtentLonLat;
        if (!forza && _bboxAggancio is { } gia && vb.MinX >= gia.MinX && vb.MaxX <= gia.MaxX && vb.MinY >= gia.MinY && vb.MaxY <= gia.MaxY) return;
        int zona = _map.View.Zone;
        var vert = new HashSet<(long, long)>();
        var lista = new List<(double E, double N)>();
        void Add(double lat, double lon)
        {
            var (ee, nn) = Crs.ToUtm(zona, lat, lon);
            if (vert.Add(((long)Math.Round(ee * 100), (long)Math.Round(nn * 100)))) lista.Add((ee, nn));
        }
        double mx = vb.Width * 0.3, my = vb.Height * 0.3;
        var area = new BBox(vb.MinX - mx, vb.MinY - my, vb.MaxX + mx, vb.MaxY + my);
        var segmenti = new List<SegmentoOsnap>();
        void Linea(IReadOnlyList<PointD> pts, bool chiusa, FonteOsnap fonte)
        {
            int n = pts.Count;
            for (int i = 0; i + 1 < n || (chiusa && i < n && n > 2); i++)
            {
                var a = pts[i]; var b = pts[(i + 1) % n];
                if (Math.Max(a.X, b.X) < area.MinX || Math.Min(a.X, b.X) > area.MaxX || Math.Max(a.Y, b.Y) < area.MinY || Math.Min(a.Y, b.Y) > area.MaxY) continue;
                var (e1, n1) = Crs.ToUtm(zona, a.Y, a.X); var (e2, n2) = Crs.ToUtm(zona, b.Y, b.X);
                if (Math.Abs(e1 - e2) + Math.Abs(n1 - n2) > 1e-4) segmenti.Add(new SegmentoOsnap(e1, n1, e2, n2, fonte));
                if (i + 1 >= n) break;
            }
        }
        foreach (var g in _map.Cxf)
            if (g.Ingombro.Intersects(area))
            {
                foreach (var r in g.Bordi) { Linea(r, true, FonteOsnap.Cxf); foreach (var q in r) if (q.X >= area.MinX && q.X <= area.MaxX && q.Y >= area.MinY && q.Y <= area.MaxY) Add(q.Y, q.X); }
                foreach (var l in g.Linee) Linea(l, false, FonteOsnap.Cxf);
            }
        if (_map.RilievoDxf is { } rd)
        {
            foreach (var v in rd.Vertici()) Add(v.Y, v.X);
            foreach (var l in rd.Linee) Linea(l.Punti, l.Chiusa, FonteOsnap.Rilievo);
        }
        if (_map.ScalaVideo <= 5000)
        {
            try
            {
                var feats = await AppServices.Ade.GetFeaturesAsync("CP:CadastralParcel", area, CancellationToken.None);
                foreach (var f in feats) foreach (var poly in f.Polygons) foreach (var r in poly.Rings) { Linea(r, true, FonteOsnap.Mappa); foreach (var q in r) Add(q.Y, q.X); }
            }
            catch (Exception ex) when (ex is IOException or System.Net.Http.HttpRequestException or TaskCanceledException or GmlParser.WfsException) { CrashLog.Write(ex); }
        }
        _bboxAggancio = area;
        _map.VerticiAggancio = lista;
        _map.SegmentiOsnap = segmenti;
    }

    private void FineMisura(bool cancella = false)
    {
        bool frazionamento = _dopoMisura != null;
        _dopoMisura = null;
        _map.MisuraAttiva = false;
        if (frazionamento) { _map.Misura.Clear(); _btnMisura.Content = "Misura"; _searchStatus.Text = "Frazionamento annullato."; _map.InvalidateVisual(); return; }
        if (cancella) _map.Misura.Clear();
        _btnMisura.Content = "Misura";
        if (!cancella)
        {
            AggiornaTestoMisura();
            SalvaMisuraCorrente();
        }
        else _searchStatus.Text = "";
        _map.InvalidateVisual();
    }

    private void AggiornaTestoMisura()
    {
        if (_map.Misura.Count == 0) { _searchStatus.Text = ""; return; }
        var (lung, ultimo, area, perim) = MapControl.CalcolaMisura(_map.Misura);
        var it = CultureInfo.GetCultureInfo("it-IT");
        string t = _map.ModoMisura == MapControl.TipoMisura.Area
            ? (area is double aa ? $"Area: {aa.ToString("N2", it)} m² ({(aa / 10000).ToString("N4", it)} ha), perimetro {perim!.Value.ToString("N2", it)} m, {_map.Misura.Count} vertici" : $"Area: servono almeno 3 vertici ({_map.Misura.Count})")
            : $"Misura: {_map.Misura.Count} punti, lunghezza {lung.ToString("N2", it)} m (ultimo tratto {ultimo.ToString("N2", it)} m)";
        if (_map.ModoMisura == MapControl.TipoMisura.Libera && area is double a) t += $"; area {a.ToString("N1", it)} m² ({(a / 10000).ToString("N4", it)} ha), perimetro {perim!.Value.ToString("N2", it)} m";
        _searchStatus.Text = t + ". Distanze sul terreno (fattore di scala UTM tolto).";
    }

    /// <summary>Visura catastale gratuita sul sito dell'Agenzia (SPID/CIE): copia i dati dell'immobile e apre la pagina.</summary>
    private async Task VisuraOnline()
    {
        var target = _selList.SelectedItem as SelItem ?? _sel.FirstOrDefault();
        string testo = target?.F is { } f
            ? $"{AppServices.Comuni.ByCode(f.Ref?.CodiceComune ?? "")?.Nome ?? f.AdministrativeUnit} – foglio {f.Ref?.FoglioLabel} – particella {f.Label}"
            : _comune != null && !string.IsNullOrWhiteSpace(_foglioBox.Text) ? $"{_comune.Nome} – foglio {_foglioBox.Text} – particella {_partBox.Text}" : "";
        if (testo.Length > 0) { var cb = TopLevel.GetTopLevel(this)?.Clipboard; if (cb != null) await cb.SetTextAsync(testo); }
        var r = await Dialogs.Ask(this, "Visura catastale online",
            "Dal 1° gennaio 2025 la visura catastale online è gratuita anche per immobili di cui non sei intestatario. Si accede con SPID, CIE o CNS." +
            (testo.Length > 0 ? "\n\nDati dell'immobile copiati negli appunti:\n" + testo : "\n\nSeleziona prima una particella per copiarne i dati."),
            "Apri la pagina dell'Agenzia", "Chiudi");
        if (r == "Apri la pagina dell'Agenzia")
            Piattaforma.ApriUrl("https://www.agenziaentrate.gov.it/portale/web/guest/schede/fabbricatiterreni/visura-catastale/visura-catastale-online");
    }

    /// <summary>Copia delle particelle di un comune sul computer, usata quando il servizio dell'Agenzia non risponde.</summary>
    private async Task GestisciOffline()
    {
        var c = _comune;
        var salvati = AppServices.Offline.Comuni;
        string elenco = salvati.Count == 0 ? "nessuno" : string.Join(", ", salvati.Select(k => $"{AppServices.Comuni.ByCode(k)?.Nome ?? k} ({AppServices.Offline.DataComune(k):dd/MM/yyyy})"));
        if (c == null)
        {
            await Dialogs.Info(this, "Copia sul computer", "Scegli prima un comune nella ricerca.\n\nComuni già salvati: " + elenco);
            return;
        }
        var r = await Dialogs.Ask(this, "Copia del comune sul computer",
            $"Quando il servizio dell'Agenzia non risponde, il programma usa la copia salvata (la barra di stato lo segnala).\n\nComuni già salvati: {elenco}\n\n" +
            $"Per {c.Nome}:\n• \"Scarica dal servizio\": scarica ora particelle e fogli dal servizio online, a riquadri (per un comune grande ci vuole qualche minuto);\n" +
            "• \"Dal download massivo…\": usa lo zip regionale gratuito dell'Agenzia (CC BY 4.0, aggiornato ogni sei mesi) già scaricato.",
            "Scarica dal servizio", "Dal download massivo…", "Pagina del download massivo", "Elimina copia", "Chiudi");
        switch (r)
        {
            case "Scarica dal servizio": await ScaricaComuneOffline(c); break;
            case "Dal download massivo…":
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Zip del download massivo (regione, provincia o comune)",
                    FileTypeFilter = new[] { new FilePickerFileType("Zip") { Patterns = new[] { "*.zip" } } },
                });
                var path = files.FirstOrDefault()?.TryGetLocalPath();
                if (path == null) return;
                _searchStatus.Text = $"Cerco {c.Nome} nello zip (può richiedere qualche minuto)…";
                try
                {
                    var est = await Task.Run(() => { using var fs = File.OpenRead(path); return CatastoOffline.EstraiComune(fs, c.Codice, c.Sigla, c.Provincia); });
                    if (est == null) { _searchStatus.Text = ""; await Dialogs.Info(this, "Copia sul computer", $"Nello zip non c'è {c.Nome} ({c.Codice})."); return; }
                    AppServices.Offline.Salva(c.Codice, est.Value.Particelle, est.Value.Fogli);
                    var n = AppServices.Offline.Cerca("CP:CadastralParcel", c.Ingombro ?? new BBox(-180, -90, 180, 90))?.Count ?? 0;
                    _searchStatus.Text = $"Copia di {c.Nome} salvata: {n} particelle.";
                }
                catch (Exception ex) { _searchStatus.Text = ""; await Dialogs.Info(this, "Copia sul computer", "Zip non leggibile: " + ex.Message); }
                break;
            }
            case "Pagina del download massivo":
                var ds = CatastoOffline.DatasetRegione(c.Regione);
                await Dialogs.Info(this, "Download massivo", ds == null
                    ? "Per il Trentino-Alto Adige il catasto è delle Province autonome: il download massivo dell'Agenzia non lo comprende."
                    : $"Il file della regione è {ds} (può essere grande, centinaia di MB). Si apre il collegamento nel browser: salvalo e poi caricalo con \"Dal download massivo…\".");
                if (ds != null) Piattaforma.ApriUrl(CatastoOffline.UrlDataset(ds));
                break;
            case "Elimina copia":
                AppServices.Offline.Elimina(c.Codice);
                _searchStatus.Text = $"Copia di {c.Nome} eliminata.";
                break;
        }
    }

    private async Task ScaricaComuneOffline(Comune c)
    {
        var area = c.Ingombro;
        if (area is not BBox b) { await Dialogs.Info(this, "Copia sul computer", "Ingombro del comune non disponibile."); return; }
        const double passo = 0.01; // circa 1 km
        int nx = Math.Max(1, (int)Math.Ceiling((b.MaxX - b.MinX) / passo)), ny = Math.Max(1, (int)Math.Ceiling((b.MaxY - b.MinY) / passo));
        if (nx * ny > 300 && !await Dialogs.Confirm(this, "Copia sul computer", $"{c.Nome} richiede {nx * ny} riquadri: ci vorrà parecchio tempo. Continuare?")) return;
        var ct = NewSearchCts();
        var part = new Dictionary<string, CadFeature>(); var fogli = new Dictionary<string, CadFeature>();
        var riserva = AppServices.Ade.Riserva;
        var preferita = AppServices.Ade.Preferita;
        AppServices.Ade.Riserva = null; // la copia si fa solo dai dati online
        AppServices.Ade.Preferita = null;
        try
        {
            int k = 0;
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                {
                    ct.ThrowIfCancellationRequested();
                    k++;
                    _searchStatus.Text = $"Copia di {c.Nome}: riquadro {k} di {nx * ny}, {part.Count} particelle…";
                    var box = new BBox(b.MinX + i * passo, b.MinY + j * passo, Math.Min(b.MaxX, b.MinX + (i + 1) * passo), Math.Min(b.MaxY, b.MinY + (j + 1) * passo));
                    var pp = await Task.Run(() => AppServices.Ade.GetFeaturesAsync("CP:CadastralParcel", box, ct), ct);
                    foreach (var f in pp.Where(f => f.Ref?.CodiceComune == null || string.Equals(f.Ref.CodiceComune, c.Codice, StringComparison.OrdinalIgnoreCase))) part.TryAdd(f.RefText, f);
                    var zz = await Task.Run(() => AppServices.Ade.GetFeaturesAsync("CP:CadastralZoning", box, ct), ct);
                    foreach (var f in zz.Where(f => f.Ref?.CodiceComune == null || string.Equals(f.Ref.CodiceComune, c.Codice, StringComparison.OrdinalIgnoreCase))) fogli.TryAdd(f.RefText, f);
                }
            AppServices.Offline.SalvaElementi(c.Codice, part.Values, fogli.Values);
            _searchStatus.Text = $"Copia di {c.Nome} salvata sul computer: {part.Count} particelle, {fogli.Count} fogli.";
        }
        catch (OperationCanceledException) { _searchStatus.Text = "Copia interrotta."; }
        catch (Exception ex) { _searchStatus.Text = "Copia non riuscita: " + ex.Message; }
        finally { AppServices.Ade.Riserva = riserva; AppServices.Ade.Preferita = preferita; }
    }

    /// <summary>Punto fiduciale mostrabile: dal CXF (posizione in mappa), dalla TAF (coordinate ufficiali) o da entrambi.</summary>
    private sealed record VocePf(string Nome, string Comune, FiducialeTrovato? Cxf, PosizioneTaf? Taf);
    private readonly List<VocePf> _pfVisibili = new();

    /// <summary>Unisce i fiduciali dei CXF con quelli della TAF dei comuni in uso e li passa alla mappa.</summary>
    public void AggiornaFiduciali()
    {
        var voci = _fiduciali.Select(f => new VocePf(f.Pf.Nome, f.Comune, f.Pf, null)).ToList();
        var comuni = _fiduciali.Select(f => f.Comune).ToList();
        if (_comune != null) comuni.Add(_comune.Codice);
        foreach (var com in comuni.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            List<PuntoTaf> punti;
            try { punti = TafService.Punti(com); } catch (Exception ex) { CrashLog.Write(ex); continue; }
            if (punti.Count == 0) continue;
            var inMappa = new Dictionary<string, (double, double)>();
            foreach (var f in _fiduciali.Where(f => string.Equals(f.Comune, com, StringComparison.OrdinalIgnoreCase)))
                inMappa.TryAdd(f.Pf.Nome, (f.Pf.Lat, f.Pf.Lon));
            var agganci = new Dictionary<string, (Helmert2D, int)?>();
            foreach (var pos in TafPosizioni.Calcola(punti, p => AggancioPer(p, agganci), inMappa))
            {
                bool unito = false;
                for (int i = 0; i < voci.Count; i++)
                    if (voci[i].Cxf != null && voci[i].Nome == pos.Punto.Nome && string.Equals(voci[i].Comune, com, StringComparison.OrdinalIgnoreCase))
                    { voci[i] = voci[i] with { Taf = pos }; unito = true; }
                if (!unito) voci.Add(new VocePf(pos.Punto.Nome, com, null, pos));
            }
        }
        _pfVisibili.Clear();
        _pfVisibili.AddRange(voci.Where(v => v.Cxf != null || (S.MostraTaf && v.Taf?.Lat != null)));
        _map.PixelSchermoMm = Math.Clamp(S.PixelSchermoMm, 0.1, 0.6);
        _map.InPresa ??= () => _presa != null || _appoggio != null || _cattura != null;
        _map.ModiOsnap = (ModoOsnap)S.OsnapModi;
        _map.FontiOsnap = (FonteOsnap)S.OsnapFonti;
        _map.SimboloFiduciale = S.SimboloFiduciale;
        _map.DimensioneFiduciale = S.DimensioneFiduciale;
        _map.Fiduciali = _pfVisibili.Select(v => v.Cxf != null ? (v.Nome, v.Cxf.Lat, v.Cxf.Lon, false) : (v.Nome, v.Taf!.Lat!.Value, v.Taf.Lon!.Value, true)).ToList();
        _map.InvalidateVisual();
    }

    /// <summary>Distanza oltre la quale l'aggancio da CXF di un altro foglio non si preferisce a quello attivo del comune.</summary>
    private const double DistanzaAggancioVicino = 3000;

    /// <summary>
    /// Aggancio del comune da usare per un foglio: quello del foglio stesso; poi, se è noto un punto del foglio in coordinate
    /// catastali, l'aggancio da CXF col centro più vicino (entro 3 km); poi quello attivo; poi il primo del comune.
    /// Null se il comune non ha agganci (resta l'eventuale origine catastale).
    /// </summary>
    private AggancioCassini? ScegliAggancio(string comune, int foglio, (double Est, double Nord)? vicino = null)
    {
        var ags = S.AgganciCassini.Where(a => string.Equals(a.CodiceComune, comune, StringComparison.OrdinalIgnoreCase)).ToList();
        if (ags.Count == 0) return null;
        var rx = new System.Text.RegularExpressions.Regex($@"foglio\s+0*{foglio}(\b|[^0-9])", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (ags.FirstOrDefault(a => rx.IsMatch(a.Nome)) is { } delFoglio) return delFoglio;
        if (ags.FirstOrDefault(a => a.Nome.EndsWith("– tutti i fogli", StringComparison.Ordinal)) is { } delComune) return delComune;
        if (vicino is { } v)
        {
            AggancioCassini? best = null; double dmin = DistanzaAggancioVicino;
            foreach (var a in ags)
            {
                if (a.Fissi is not { Length: >= 9 } f) continue;
                var h = new Helmert2D { A = f[0], B = f[1], C = f[2], D = f[3] };
                var (est, nord) = h.Applica(f[7], f[8]); // centro del foglio del CXF in coordinate catastali
                double d = Math.Sqrt((est - v.Est) * (est - v.Est) + (nord - v.Nord) * (nord - v.Nord));
                if (d < dmin) { dmin = d; best = a; }
            }
            if (best != null) return best;
        }
        return ags.FirstOrDefault(a => a.Nome == S.AggancioAttivo) ?? ags.First();
    }

    /// <summary>Aggancio Cassini-Soldner da usare per un punto della TAF: quello del suo foglio, poi quello attivo, poi uno del comune.</summary>
    private (Helmert2D H, int Zona)? AggancioPer(PuntoTaf p, Dictionary<string, (Helmert2D, int)?> cache) => AggancioPer(p.Comune, p.Foglio, cache);

    /// <summary>
    /// Aggancio Cassini-Soldner per un foglio di un comune: quello del foglio, poi quello attivo, poi uno del comune;
    /// in mancanza, quello calcolato dall'origine catastale del comune se è stata inserita o importata.
    /// </summary>
    private (Helmert2D H, int Zona)? AggancioPer(string comune, int foglio, Dictionary<string, (Helmert2D, int)?> cache, (double Est, double Nord)? vicino = null)
    {
        var ag = ScegliAggancio(comune, foglio, vicino);
        var b = AppServices.Comuni.ByCode(comune)?.Ingombro;
        int zona = Crs.UtmZoneFor(b is BBox bb ? (bb.MinX + bb.MaxX) / 2 : 15);
        if (ag == null && b is BBox area && S.OriginiCassini.TryGetValue(comune, out var testoOrigine))
        {
            if (cache.TryGetValue("origine:" + comune, out var co)) return co;
            (Helmert2D, int)? ro = null;
            try { var h0 = OrigineCassini.Leggi(testoOrigine).Aggancio("origine", comune, area, zona).Calcola(zona); if (h0 != null) ro = (h0, zona); }
            catch (Exception ex) { CrashLog.Write(ex); }
            cache["origine:" + comune] = ro;
            return ro;
        }
        if (ag == null) return null;
        if (cache.TryGetValue(ag.Nome, out var c)) return c;
        Helmert2D? h = null;
        try { h = ag.Calcola(zona); } catch (Exception ex) { CrashLog.Write(ex); }
        (Helmert2D, int)? r = h != null && h.NumeroPunti >= 2 ? (h, zona) : null;
        cache[ag.Nome] = r;
        return r;
    }

    /// <summary>Scarico o caricamento della TAF della provincia del comune in uso.</summary>
    public async Task GestisciTaf()
    {
        string? com = _comune?.Codice ?? _fiduciali.Select(f => f.Comune).FirstOrDefault();
        if (com == null) { await Dialogs.Info(this, "Punti fiduciali TAF", "Scegli prima un comune nella ricerca."); return; }
        var c = AppServices.Comuni.ByCode(com);
        string nome = c?.Nome ?? com;
        var t = TafService.Per(com);
        string? r;
        if (t == null)
            r = await Dialogs.Ask(this, "Punti fiduciali TAF",
                $"La Tabella Attuale dei punti Fiduciali (TAF) è l'archivio ufficiale dell'Agenzia delle Entrate con le coordinate di tutti i punti fiduciali, " +
                $"anche di quelli che non compaiono nei CXF. È gratuita, si scarica senza registrazione e l'Agenzia la aggiorna ogni mese.\n\n" +
                $"Scarico ora la TAF della provincia di {c?.Provincia ?? c?.Sigla ?? ""} (qualche MB)? Il programma la riscaricherà da solo quando avrà più di 30 giorni.",
                "Scarica", "Carica file TAF…", "Annulla");
        else
            r = await Dialogs.Ask(this, "Punti fiduciali TAF",
                $"TAF {(t.Ufficio.Length > 0 ? "dell'ufficio " + t.Ufficio : "caricata da file")}, aggiornata il {t.Aggiornata:dd/MM/yyyy}: " +
                $"{TafService.Punti(com).Count} punti fiduciali per {nome}.\n\n" + RiepilogoTaf(com),
                "Riscarica ora", "Carica file TAF…", "Strumenti…", "OK");
        if (r == "Strumenti…")
        {
            var cmd = new[] { "Confronto TAF / CXF (tabella)", "Fiduciali per il rilievo delle particelle selezionate", "Mutue distanze (DIS)…", "Esporta CSV…", "Apri pagina dell'Agenzia" };
            var sc = await Dialogs.Scelte(this, "Punti fiduciali", "Scegli il comando.", Array.Empty<(string, bool, bool)>(), "Comando:", cmd.ToList());
            if (sc is not { Voce: >= 0 } sv) return;
            switch (sv.Voce)
            {
                case 0: await ConfrontoTafCxf(com); return;
                case 1: await FiducialiPerRilievo(); return;
                default: r = cmd[sv.Voce]; break;
            }
        }
        if (r is "Scarica" or "Riscarica ora")
        {
            _searchStatus.Text = "Scarico la TAF dal sito dell'Agenzia delle Entrate…";
            var (nt, err) = await TafService.ScaricaAsync(com);
            if (nt == null) { _searchStatus.Text = ""; await Dialogs.Info(this, "Punti fiduciali TAF", err ?? "Errore."); return; }
            AggiornaFiduciali();
            _searchStatus.Text = $"TAF scaricata: {TafService.Punti(com).Count} punti fiduciali per {nome}.";
            await Dialogs.Info(this, "Punti fiduciali TAF", $"TAF scaricata ({nt.Comuni.Count} comuni nel file).\n\n" + RiepilogoTaf(com));
        }
        else if (r == "Carica file TAF…")
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "File TAF dell'Agenzia (.taf o .zip)",
                FileTypeFilter = new[] { new FilePickerFileType("TAF") { Patterns = new[] { "*.taf", "*.TAF", "*.zip" } }, FilePickerFileTypes.All },
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (path == null) return;
            var (nt, err) = TafService.CaricaFile(path);
            if (nt == null) { await Dialogs.Info(this, "Punti fiduciali TAF", err ?? "Errore."); return; }
            AggiornaFiduciali();
            await Dialogs.Info(this, "Punti fiduciali TAF", $"TAF caricata ({nt.Comuni.Count} comuni nel file).\n\n" + RiepilogoTaf(com));
        }
        else if (r == "Apri pagina dell'Agenzia") Piattaforma.ApriUrl(Taf.PaginaInfo);
        else if (r == "Esporta CSV…") await EsportaTafCsv(com);
        else if (r == "Mutue distanze (DIS)…") await GestisciDis(com);
    }

    /// <summary>
    /// Rilievo locale (CSV nome;x;y;z;note) rototraslato ai minimi quadrati sui punti fiduciali della TAF del comune:
    /// i punti chiamati come i fiduciali (PF12/0040, oppure PF12 col foglio indicato) sono i punti doppi.
    /// </summary>
    private async Task RilievoSuFiduciali(string? percorso = null)
    {
        string? com = _comune?.Codice;
        if (com == null) { await Dialogs.Info(this, "Rilievo", "Scegli prima il comune nella ricerca."); return; }
        var taf = TafService.Punti(com).Where(p => p.Sistema == SistemaTaf.CassiniSoldner).ToList();
        string? path = percorso;
        if (path == null)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Rilievo (CSV nome;x;y;z;note, o libretto Pregeo .dat / PDF)",
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Rilievo (CSV, libretto Pregeo)") { Patterns = new[] { "*.csv", "*.txt", "*.dat", "*.pdf" } },
                    new FilePickerFileType("Tutti i file") { Patterns = new[] { "*" } },
                },
            });
            path = files.FirstOrDefault()?.TryGetLocalPath();
        }
        if (path == null) return;
        var dati = await File.ReadAllBytesAsync(path);
        List<PuntoRilievo> punti;
        string avvisiLibretto = "";
        List<Pregeo.Contorno> contorni = new();
        Dictionary<string, (double Lat, double Lon, double H)> geografiche = new();
        var righe = Pregeo.Righe(dati);
        bool libretto = righe != null && righe.Any(r => r.StartsWith("1|") || r.StartsWith("0|"));
        if (libretto)
        {
            var lp = Pregeo.Calcola(righe!);
            punti = lp.Punti;
            contorni = Pregeo.Contorni(righe!);
            geografiche = lp.Geografiche;
            avvisiLibretto = $"Libretto Pregeo: {lp.Stazioni} stazioni collegate." + (lp.Avvisi.Count > 0 ? "\n" + string.Join("\n", lp.Avvisi.Take(8)) : "") + "\n\n";
        }
        else if (dati.Length > 4 && System.Text.Encoding.ASCII.GetString(dati, 0, 4) == "%PDF")
        {
            await Dialogs.Info(this, "Rilievo", "Nel PDF non c'è il libretto delle misure di Pregeo (annotazione [TAG1000]).");
            return;
        }
        else punti = Rototraslazione.LeggiCsv(System.Text.Encoding.UTF8.GetString(dati));
        if (punti.Count == 0) { await Dialogs.Info(this, "Rilievo", "Nessun punto letto: il file deve avere righe nome;x;y[;z;note] oppure essere un libretto Pregeo."); return; }
        // Miglioria proposta da Claude: rilievo GNSS posizionato direttamente con le coordinate geografiche del libretto
        if (geografiche.Count >= 1)
        {
            var gq = GeoideService.Corrente;
            var quote = gq == null ? "" : "Quote sul geoide EGM2008 (h − N): " + string.Join(", ", geografiche.Take(6).Select(kv => gq.Ondulazione(kv.Value.Lat, kv.Value.Lon) is double ng
                ? $"{kv.Key} {(kv.Value.H - ng).ToString("0.00", It)} m" : $"{kv.Key} –")) + (geografiche.Count > 6 ? "…" : "") + "\n\n";
            var sg = await Dialogs.Ask(this, "Rilievo GNSS", avvisiLibretto + $"Il libretto ha {geografiche.Count} punti GNSS con coordinate geografiche (ETRF2000).\n" + quote + "\n" +
                "Posizionarlo direttamente con quelle coordinate, o inquadrarlo sui fiduciali come al solito?", "Posiziona con il GNSS", "Inquadra sui fiduciali", "Annulla");
            if (sg == "Annulla" || sg == null) return;
            if (sg == "Posiziona con il GNSS")
            {
                _map.Rilievo = geografiche.Select(kv => (kv.Key, kv.Value.Lat, kv.Value.Lon)).ToList();
                // i punti celerimetrici (non GNSS) si portano sul GNSS con i punti in comune
                int zg = _map.View.Zone;
                var utmG = geografiche.ToDictionary(kv => kv.Key, kv => { var (e, n) = Crs.ToUtm(zg, kv.Value.Lat, kv.Value.Lon); return (Est: e, Nord: n); }, StringComparer.OrdinalIgnoreCase);
                var esG = utmG.Count >= 2 ? Rototraslazione.Calcola(punti, utmG, false) : null;
                if (esG != null)
                {
                    _map.Rilievo = esG.Punti.Where(p => p.Est != null).Select(p => { var (la, lo) = Crs.FromUtm(zg, p.Est!.Value, p.Nord!.Value); return (p.Nome, la, lo); }).ToList();
                    var perNome = esG.Punti.Where(p => p.Est != null).ToDictionary(p => p.Nome, p => Crs.FromUtm(zg, p.Est!.Value, p.Nord!.Value), StringComparer.OrdinalIgnoreCase);
                    _map.RilievoContorni = ContorniSullaMappa(contorni, perNome);
                }
                _map.InvalidateVisual();
                if (_map.Rilievo.Count > 0) { _map.View.SetCenterLatLon(_map.Rilievo.Average(x => x.Lat), _map.Rilievo.Average(x => x.Lon)); _map.Refresh(); }
                await Dialogs.Info(this, "Rilievo GNSS", $"Rilievo posizionato con le coordinate GNSS: {_map.Rilievo.Count} punti" + (contorni.Count > 0 ? $", {contorni.Count} contorni" : "") +
                    (esG != null ? $".\nScarto del collegamento dei punti non GNSS: {esG.Sqm.ToString("0.000", It)} m." : ".") +
                    "\n\nÈ un aiuto alla lettura: le coordinate sono ellissoidiche ETRF2000 senza correzioni; l'inquadramento valido resta quello sui fiduciali in Pregeo.");
                return;
            }
        }
        // Miglioria proposta da Claude: coordinate dei fiduciali dalla TAF o dall'estratto di mappa digitale (.emp)
        var fonte = await Dialogs.Ask(this, "Rilievo", "Coordinate dei punti fiduciali da:", taf.Count > 0 ? "TAF del comune" : "TAF del comune (non scaricata)", "Estratto di mappa (.emp)…", "Annulla");
        if (fonte is null or "Annulla") return;
        if (fonte == "Estratto di mappa (.emp)…")
        {
            var fe = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Estratto di mappa digitale",
                FileTypeFilter = new[] { new FilePickerFileType("Estratto di mappa (.emp)") { Patterns = new[] { "*.emp", "*.edm", "*.txt" } } },
            });
            var pe = fe.FirstOrDefault()?.TryGetLocalPath();
            if (pe == null) return;
            var est = Pregeo.LeggiEstratto((await File.ReadAllTextAsync(pe, System.Text.Encoding.Latin1)).Split('\n').Select(x => x.TrimEnd('\r')));
            if (est.Fiduciali.Count == 0) { await Dialogs.Info(this, "Rilievo", "Nell'estratto non ci sono righe 8 con punti fiduciali."); return; }
            taf = est.Fiduciali.Select(f => (f, nf: Rototraslazione.NomeFiduciale(f.Nome))).Where(x => x.nf != null)
                .Select(x => new PuntoTaf { Comune = com, Foglio = x.nf!.Value.Foglio ?? 0, Allegato = x.nf.Value.Allegato ?? "", Numero = x.nf.Value.Numero, Est = x.f.Est, Nord = x.f.Nord }).ToList();
            var zona = est.Righe6.FirstOrDefault(x => x.Contains("ZONA", StringComparison.OrdinalIgnoreCase) || x.Contains("TOLLERANZ", StringComparison.OrdinalIgnoreCase));
            avvisiLibretto += $"Estratto di mappa: {est.Fiduciali.Count} fiduciali, {est.Vertici.Count} vertici" + (zona != null ? $"; {zona}" : "") + ".\n\n";
        }
        else if (taf.Count == 0) { await Dialogs.Info(this, "Rilievo", "Serve la TAF del comune: scaricala con \"Punti fiduciali TAF (Agenzia)…\", oppure usa l'estratto di mappa."); return; }
        int? foglioDefault = null;
        if (punti.Any(p => Rototraslazione.NomeFiduciale(p.Nome) is { Foglio: null }))
        {
            var f = await Dialogs.Input(this, "Rilievo", "Alcuni fiduciali non hanno il foglio nel nome (es. PF12). Di quale foglio sono?", _foglioBox.Text ?? "");
            if (int.TryParse(f?.Trim(), out var fv)) foglioDefault = fv;
        }
        var doppi = new Dictionary<string, (double Est, double Nord)>();
        foreach (var p in punti)
        {
            if (Rototraslazione.NomeFiduciale(p.Nome) is not { } nf) continue;
            int? fg = nf.Foglio ?? foglioDefault;
            var t = taf.FirstOrDefault(x => x.Numero == nf.Numero && x.Foglio == fg && (nf.Foglio == null || x.Allegato == (nf.Allegato ?? "")));
            if (t != null) doppi[p.Nome] = (t.Est, t.Nord);
        }
        if (doppi.Count < 2) { await Dialogs.Info(this, "Rilievo", $"Servono almeno 2 punti fiduciali riconosciuti nella TAF; trovati {doppi.Count}."); return; }
        var scelta = await Dialogs.Ask(this, "Rilievo", avvisiLibretto + $"Punti letti: {punti.Count}; fiduciali in comune con la TAF: {doppi.Count} ({string.Join(", ", doppi.Keys)}).\n\nTipo di trasformazione:",
            "Rototraslazione rigida", "Con fattore di scala", "Annulla");
        if (scelta is not ("Rototraslazione rigida" or "Con fattore di scala")) return;
        var es = Rototraslazione.Calcola(punti, doppi, scelta == "Con fattore di scala");
        if (es == null) return;
        // sulla mappa con l'aggancio Cassini-Soldner del comune
        var cache = new Dictionary<string, (Helmert2D, int)?>();
        int foglioAg = doppi.Keys.Select(k => Rototraslazione.NomeFiduciale(k)?.Foglio ?? foglioDefault).FirstOrDefault(x => x != null) ?? 0;
        var ag = AggancioPer(com, foglioAg, cache);
        _map.Rilievo = ag is { } a
            ? es.Punti.Where(p => p.Est != null).Select(p => { var (e, n) = a.H.Inversa(p.Est!.Value, p.Nord!.Value); var (la, lo) = Crs.FromUtm(a.Zona, e, n); return (p.Nome, la, lo); }).ToList()
            : new();
        _map.RilievoContorni = ContorniSullaMappa(contorni, _map.Rilievo.ToDictionary(x => x.Nome, x => (x.Lat, x.Lon), StringComparer.OrdinalIgnoreCase));
        _map.InvalidateVisual();
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Rotazione {es.Rotazione.ToString("0.00000", It)}°, scala {es.Scala.ToString("0.000000", It)}, traslazione Est {es.Tx.ToString("0.000", It)} Nord {es.Ty.ToString("0.000", It)}");
        sb.AppendLine($"Scarto quadratico medio sui {es.PuntiDoppi} fiduciali: {es.Sqm.ToString("0.000", It)} m");
        foreach (var p in es.Punti.Where(p => p.Scarto != null)) sb.AppendLine($"  {p.Nome}: scarto {p.Scarto!.Value.ToString("0.000", It)} m");
        if (ag == null) sb.AppendLine("\nPer vedere il rilievo sulla mappa serve l'aggancio Cassini-Soldner del comune.");
        // controllo dei fiduciali: distanze misurate confrontate con la TAF e con le mutue distanze (DIS)
        var dis = MonografieService.Distanze(com);
        var cf = ControlloFiduciali.Confronta(punti, taf, dis, com, foglioDefault);
        sb.AppendLine("\n" + RiepilogoFiduciali(cf, dis.Count > 0));
        var r = await Dialogs.Ask(this, "Rilievo rototraslato", sb.ToString(), "Tabella dei punti…", "Distanze tra fiduciali…", "Salva CSV…", "Salva DXF…", "Salva libretto Pregeo (.dat)…", "Chiudi");
        if (r == "Tabella dei punti…")
        {
            var itp = CultureInfo.GetCultureInfo("it-IT");
            new TabellaWindow("Rilievo rototraslato", $"Rotazione {es.Rotazione.ToString("0.00000", It)}°, scala {es.Scala.ToString("0.000000", It)}, sqm {es.Sqm.ToString("0.000", It)} m. Y = Est, X = Nord catastali.",
                new[] { "Punto", "x rilievo", "y rilievo", "Y (Est)", "X (Nord)", "Quota", "Scarto (m)", "Note" },
                es.Punti.Select(p => new[] { p.Nome, p.X.ToString("0.000", It), p.Y.ToString("0.000", It), p.Est?.ToString("0.000", It) ?? "", p.Nord?.ToString("0.000", It) ?? "",
                                             p.Z?.ToString("0.000", It) ?? "", p.Scarto?.ToString("0.000", itp) ?? "", p.Note }).ToList()).Show(this);
            return;
        }
        if (r == "Distanze tra fiduciali…") { MostraTabellaFiduciali(cf, dis.Count > 0); return; }
        if (r == "Salva libretto Pregeo (.dat)…") { await SalvaLibrettoPregeo(punti, path, com); return; }
        if (r is "Salva CSV…" or "Salva DXF…")
        {
            bool dxf = r == "Salva DXF…";
            var out1 = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Rilievo in coordinate catastali", SuggestedFileName = Path.GetFileNameWithoutExtension(path) + "_catastale" + (dxf ? ".dxf" : ".csv"),
                DefaultExtension = dxf ? "dxf" : "csv",
            });
            var op = out1?.TryGetLocalPath();
            if (op == null) return;
            if (!dxf)
            {
                var c = new System.Text.StringBuilder("Nome;Est_Y;Nord_X;Z;Note;Scarto\n");
                foreach (var p in es.Punti)
                    c.AppendLine($"{p.Nome};{p.Est?.ToString("0.000", It)};{p.Nord?.ToString("0.000", It)};{p.Z?.ToString("0.000", It)};{p.Note};{p.Scarto?.ToString("0.000", It)}");
                await File.WriteAllTextAsync(op, c.ToString());
            }
            else
            {
                // in DXF X = Est (Y catastale), Y = Nord (X catastale), come le altre esportazioni catastali
                var w = new DxfWriter(S.DxfVersione);
                w.AddLayer("RILIEVO", "#105ED0", 0.18, false);
                w.AddLayer("RILIEVO_NOMI", "#105ED0", 0.13, false);
                foreach (var p in es.Punti.Where(p => p.Est != null))
                {
                    double x = p.Est!.Value, y = p.Nord!.Value;
                    w.AddLine("RILIEVO", x - 0.3, y, x + 0.3, y); w.AddLine("RILIEVO", x, y - 0.3, x, y + 0.3);
                    w.AddText("RILIEVO_NOMI", x + 0.4, y + 0.2, 0.5, p.Nome);
                }
                using var fs = File.Create(op);
                w.Save(fs);
            }
            _searchStatus.Text = $"Rilievo salvato in {Path.GetFileName(op)}.";
        }
    }

    private static string F3(double? v) => v is double d ? d.ToString("+0.000;-0.000;0.000", CultureInfo.GetCultureInfo("it-IT")) : "";

    /// <summary>Sintesi del controllo dei fiduciali: le coppie con le differenze maggiori.</summary>
    private static string RiepilogoFiduciali(ControlloFiduciali.Esito cf, bool conDis)
    {
        var it = CultureInfo.GetCultureInfo("it-IT");
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Distanze tra i {cf.Fiduciali.Count} fiduciali misurati ({cf.Coppie.Count} coppie): misurata, differenza dalla TAF" + (conDis ? " e dalle mutue distanze DIS:" : ":"));
        foreach (var c in cf.Coppie.OrderByDescending(c => Math.Max(Math.Abs(c.DiffTaf ?? 0), Math.Abs(c.DiffDis ?? 0))).Take(8))
            sb.AppendLine($"  {c.Pf1} – {c.Pf2}: {c.Misurata.ToString("N3", it)} m" + (c.DiffTaf is double t ? $", TAF {F3(t)}" : ", non in TAF") +
                          (c.DiffDis is double d ? $", DIS {F3(d)}" + (c.SqmDis is double q ? $" (sqm {q.ToString("0.000", it)})" : "") : conDis ? ", nessuna mutua distanza" : ""));
        if (cf.NonInTaf.Count > 0) sb.AppendLine("Fiduciali non trovati nella TAF: " + string.Join(", ", cf.NonInTaf));
        if (!conDis) sb.AppendLine("Mutue distanze non caricate: \"Punti fiduciali TAF (Agenzia)…\" → \"Mutue distanze (DIS)…\".");
        sb.Append("Una coppia con differenza grande indica di solito un fiduciale sbagliato, spostato o confuso: è un aiuto prima di Pregeo, non il suo controllo di accettazione.");
        return sb.ToString();
    }

    private void MostraTabellaFiduciali(ControlloFiduciali.Esito cf, bool conDis)
    {
        var it = CultureInfo.GetCultureInfo("it-IT");
        var righe = cf.Coppie.Select(c => new[]
        {
            c.Pf1, c.Pf2, c.Misurata.ToString("0.000", it),
            c.Taf?.ToString("0.000", it) ?? "", F3(c.DiffTaf),
            c.Dis?.ToString("0.000", it) ?? "", F3(c.DiffDis), c.SqmDis?.ToString("0.000", it) ?? "",
        }).ToList();
        var w = new TabellaWindow("Distanze tra fiduciali",
            "Per ogni coppia di fiduciali misurati: distanza del rilievo, distanza dalle coordinate TAF e mutua distanza del file DIS, con le differenze (misurata − riferimento). " +
            (conDis ? "" : "Le mutue distanze DIS non sono caricate. ") + (cf.NonInTaf.Count > 0 ? "Non in TAF: " + string.Join(", ", cf.NonInTaf) + ". " : "") +
            "Aiuto alla verifica prima di Pregeo; non sostituisce i suoi controlli.",
            new[] { "Fiduciale 1", "Fiduciale 2", "Misurata (m)", "TAF (m)", "Diff. TAF", "DIS (m)", "Diff. DIS", "Sqm DIS" }, righe);
        w.Show(this);
    }

    /// <summary>
    /// Salva il rilievo come libretto delle misure di Pregeo: una stazione (il primo punto, o quello scelto) e i punti battuti
    /// ricavati dalle coordinate locali. I nomi dei fiduciali diventano PFnn/FFFA/comune come vuole Pregeo.
    /// </summary>
    private async Task SalvaLibrettoPregeo(List<PuntoRilievo> punti, string origine, string com)
    {
        var st = await Dialogs.Input(this, "Libretto Pregeo", "Punto di stazione (le misure si calcolano da qui):", punti[0].Nome);
        if (st == null) return;
        var part = await Dialogs.Input(this, "Libretto Pregeo", "Foglio e particella (es. 4 100), facoltativi:", _foglioBox.Text ?? "");
        var fp = (part ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var conNomi = punti.Select(p => Rototraslazione.NomeFiduciale(p.Nome) is { Foglio: int f } nf
            ? new PuntoRilievo { Nome = $"PF{nf.Numero:00}/{f:000}{(string.IsNullOrEmpty(nf.Allegato) ? "0" : nf.Allegato)}/{com}", X = p.X, Y = p.Y, Z = p.Z, Note = p.Note }
            : p).ToList();
        string stNome = conNomi[Math.Max(0, punti.FindIndex(p => string.Equals(p.Nome, st.Trim(), StringComparison.OrdinalIgnoreCase)))].Nome;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Libretto delle misure Pregeo", SuggestedFileName = Path.GetFileNameWithoutExtension(origine) + "_pregeo.dat", DefaultExtension = "dat",
            FileTypeChoices = new[] { new FilePickerFileType("Libretto Pregeo") { Patterns = new[] { "*.dat" } } },
        });
        var path = file?.TryGetLocalPath();
        if (path == null) return;
        var testo = Pregeo.Scrivi(conNomi, stNome, com, fp.ElementAtOrDefault(0) ?? "", fp.ElementAtOrDefault(1) ?? "", "", DateTime.Today);
        await File.WriteAllTextAsync(path, testo, System.Text.Encoding.Latin1);
        _searchStatus.Text = $"Libretto Pregeo salvato in {Path.GetFileName(path)}: controllalo in Pregeo prima dell'uso.";
    }

    /// <summary>Esporta i punti TAF del comune in CSV (tutti i campi, coordinate geografiche, nome della monografia).</summary>
    private async Task EsportaTafCsv(string com)
    {
        var punti = TafService.Punti(com);
        if (punti.Count == 0) return;
        var inMappa = new Dictionary<string, (double, double)>();
        foreach (var f in _fiduciali.Where(f => string.Equals(f.Comune, com, StringComparison.OrdinalIgnoreCase))) inMappa.TryAdd(f.Pf.Nome, (f.Pf.Lat, f.Pf.Lon));
        var ag = new Dictionary<string, (Helmert2D, int)?>();
        var pos = TafPosizioni.Calcola(punti, p => AggancioPer(p, ag), inMappa);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Esporta i punti fiduciali (CSV)", SuggestedFileName = $"TAF_{com}.csv", DefaultExtension = "csv",
            FileTypeChoices = new[] { new FilePickerFileType("CSV") { Patterns = new[] { "*.csv" } } },
        });
        var path = file?.TryGetLocalPath();
        if (path == null) return;
        await File.WriteAllTextAsync(path, TafCsv.Scrivi(pos), new System.Text.UTF8Encoding(true));
        _searchStatus.Text = $"Esportati {pos.Count} punti fiduciali in {Path.GetFileName(path)}.";
    }

    /// <summary>Mutue distanze dei fiduciali (DIS): scarico dal sito dell'Agenzia o caricamento di un file.</summary>
    private async Task GestisciDis(string com)
    {
        var c = AppServices.Comuni.ByCode(com);
        int n = MonografieService.Distanze(com).Count;
        var r = await Dialogs.Ask(this, "Mutue distanze (DIS)",
            "Il file DIS dell'Agenzia contiene le distanze misurate tra i punti fiduciali, con il loro scarto quadratico medio. " +
            "Nella scheda di ogni fiduciale il programma le mette a confronto con le distanze ricavate dalle coordinate della TAF.\n\n" +
            (MonografieService.DisPresente ? $"Distanze di {c?.Nome ?? com} già sul computer: {n}." : "Nessun DIS sul computer.") +
            "\n\nIl file della provincia può essere grande (decine di MB).",
            "Scarica dal sito", "Carica file DIS…", "Chiudi");
        if (r == "Scarica dal sito" && c != null)
        {
            _searchStatus.Text = "Scarico le mutue distanze (DIS) dal sito dell'Agenzia…";
            var err = await MonografieService.ScaricaDisAsync(c.Sigla);
            int m = MonografieService.Distanze(com).Count;
            _searchStatus.Text = err == null ? $"DIS scaricato: {m} distanze per {c.Nome}." : "";
            if (err != null) await Dialogs.Info(this, "Mutue distanze (DIS)", "Non sono riuscito a scaricare il DIS: " + err +
                "\nPuoi scaricarlo a mano dalla pagina dell'ufficio provinciale - Territorio (\"Download DIS\") e caricarlo con \"Carica file DIS…\".");
        }
        else if (r == "Carica file DIS…")
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "File DIS dell'Agenzia (.dis o .zip)",
                FileTypeFilter = new[] { new FilePickerFileType("DIS") { Patterns = new[] { "*.dis", "*.DIS", "*.zip" } }, FilePickerFileTypes.All },
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (path == null) return;
            var err = await Task.Run(() => MonografieService.CaricaDis(path));
            if (err != null) await Dialogs.Info(this, "Mutue distanze (DIS)", err);
            else _searchStatus.Text = $"DIS caricato: {MonografieService.Distanze(com).Count} distanze per {c?.Nome ?? com}.";
        }
    }

    /// <summary>Riepilogo dei punti TAF del comune: sistemi, posizione in mappa, differenze con i CXF.</summary>
    private string RiepilogoTaf(string com)
    {
        var punti = TafService.Punti(com);
        if (punti.Count == 0) return "Il comune non è presente nella TAF.";
        var inMappa = new Dictionary<string, (double, double)>();
        foreach (var f in _fiduciali.Where(f => string.Equals(f.Comune, com, StringComparison.OrdinalIgnoreCase))) inMappa.TryAdd(f.Pf.Nome, (f.Pf.Lat, f.Pf.Lon));
        var ag = new Dictionary<string, (Helmert2D, int)?>();
        var pos = TafPosizioni.Calcola(punti, p => AggancioPer(p, ag), inMappa);
        var sb = new System.Text.StringBuilder();
        int cs = punti.Count(p => p.Sistema == SistemaTaf.CassiniSoldner), gb = punti.Count(p => p.Sistema is SistemaTaf.GaussBoagaEst or SistemaTaf.GaussBoagaOvest);
        int nv = punti.Count - cs - gb;
        sb.AppendLine($"• {cs} in coordinate catastali Cassini-Soldner, {gb} in Gauss-Boaga" + (nv > 0 ? $", {nv} con coordinate non valide ({string.Join(", ", punti.Where(p => p.Sistema == SistemaTaf.NonValide).Select(p => p.Nome))})" : "") + ".");
        int sulla = pos.Count(p => p.Lat != null);
        sb.AppendLine($"• {sulla} posizionabili sulla mappa; quelli assenti dai CXF sono in arancio (sotto 1:10.000).");
        int senzaAg = pos.Count(p => p.Lat == null && p.Punto.Sistema == SistemaTaf.CassiniSoldner);
        if (senzaAg > 0) sb.AppendLine($"• {senzaAg} punti catastali restano fuori mappa finché non c'è un aggancio Cassini-Soldner del comune (dai CXF o con i punti presi a mano).");
        var conf = pos.Where(p => p.ScartoDaMappa != null).ToList();
        if (conf.Count > 0)
        {
            var sc = conf.Select(p => p.ScartoDaMappa!.Value).OrderBy(x => x).ToList();
            sb.AppendLine($"• Confronto con i fiduciali disegnati nei CXF ({conf.Count} in comune): differenza mediana {sc[sc.Count / 2].ToString("0.0", It)} m.");
            var anom = conf.Where(p => p.ScartoDaMappa > 10).OrderByDescending(p => p.ScartoDaMappa).ToList();
            if (anom.Count > 0)
                sb.AppendLine("• Differenze oltre 10 m (da verificare con la monografia): " +
                              string.Join(", ", anom.Select(p => $"{p.Punto.Nome} {p.ScartoDaMappa!.Value.ToString("0", It)} m")) + ".");
        }
        sb.Append("\nLe coordinate della TAF sono quelle ufficiali delle monografie; la posizione disegnata in mappa può differire di qualche metro.");
        return sb.ToString();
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
        if (i < 0 || i >= _pfVisibili.Count) return;
        var v = _pfVisibili[i];
        double lat = v.Cxf?.Lat ?? v.Taf!.Lat!.Value, lon = v.Cxf?.Lon ?? v.Taf!.Lon!.Value;
        var pf = v.Cxf ?? new FiducialeTrovato { Nome = v.Nome, Lat = lat, Lon = lon };
        string comune = v.Comune;
        int zone = Crs.UtmZoneFor(lon);
        var (e, n) = Crs.ToUtm(zone, lat, lon);
        var gb = Crs.ToGaussBoaga(lat, lon);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{v.Nome} – {AppServices.Comuni.ByCode(comune)?.Nome ?? comune}");
        sb.AppendLine();
        sb.AppendLine(v.Cxf != null ? "Posizione nella mappa (CXF del foglio):" : "Posizione dalla TAF (" + v.Taf!.Metodo + "):");
        if (pf.CsX is double x && pf.CsY is double y) sb.AppendLine($"Catastali (Cassini-Soldner):  X {x.ToString("N3", It)}   Y {y.ToString("N3", It)}");
        sb.AppendLine($"RDN2008 / UTM {zone}N (EPSG {PrjIgm.EpsgUtm(zone)}):  E {e.ToString("N2", It)}   N {n.ToString("N2", It)}");
        sb.AppendLine($"Gauss-Boaga {(gb.Fuso == Crs.Fuso.Est ? "Est" : "Ovest")} (EPSG {PrjIgm.EpsgGaussBoaga(gb.Fuso)}):  E {gb.E.ToString("N2", It)}   N {gb.N.ToString("N2", It)}" + (gb.Precise ? "" : "  (±1–3 m)"));
        sb.AppendLine($"Geografiche ETRF2000:  {lat.ToString("0.0000000", It)}°   {lon.ToString("0.0000000", It)}°");
        if (v.Taf != null)
        {
            var t = v.Taf.Punto;
            var taf = TafService.Per(comune);
            sb.AppendLine();
            sb.AppendLine($"Tabella Attuale dei punti Fiduciali (TAF{(taf != null ? " del " + taf.Aggiornata.ToString("dd/MM/yyyy") : "")}):");
            if (t.Sistema == SistemaTaf.CassiniSoldner)
                sb.AppendLine($"Catastali (Cassini-Soldner):  X {t.Nord.ToString("N3", It)}   Y {t.Est.ToString("N3", It)}");
            else if (t.Sistema != SistemaTaf.NonValide)
                sb.AppendLine($"{t.DescrizioneSistema}:  E {t.Est.ToString("N3", It)}   N {t.Nord.ToString("N3", It)}");
            else
                sb.AppendLine($"Coordinate non valide nella TAF: {t.Nord.ToString("0.000", It)}  {t.Est.ToString("0.000", It)}");
            sb.AppendLine($"Attendibilità planimetrica: {Taf.DescriviAttendibilita(t.Attendibilita)}");
            if (t.Particella.Length > 0) sb.AppendLine($"Particella: {t.Particella}");
            if (t.Monografia.Length > 0) sb.AppendLine($"Monografia: {t.Monografia}");
            if (t.Quota != null) sb.AppendLine($"Quota s.l.m.: {t.Quota.Value.ToString("0.000", It)} m" + (t.MonografiaAltimetrica.Length > 0 ? $" ({t.MonografiaAltimetrica})" : ""));
            if (t.Data != null) sb.AppendLine($"Ultima modifica: {t.Data:dd/MM/yyyy}" + (t.Causale.Length > 0 ? $" – {t.Causale}" : ""));
            if (v.Taf.ScartoDaMappa is double d)
                sb.AppendLine($"Distanza tra coordinate TAF e fiduciale disegnato in mappa: {d.ToString("0.00", It)} m" + (d > 10 ? "  ⚠ differenza anomala, verifica con la monografia" : ""));
        }
        // fiduciali più vicini, con distanza e direzione (dalle posizioni sulla mappa)
        var vicini = _pfVisibili.Where(o => o.Nome != v.Nome)
            .Select(o => (o.Nome, La: o.Cxf?.Lat ?? o.Taf?.Lat, Lo: o.Cxf?.Lon ?? o.Taf?.Lon)).Where(o => o.La != null && o.Lo != null)
            .Select(o => { var (e2, n2) = Crs.ToUtm(zone, o.La!.Value, o.Lo!.Value); return (o.Nome, D: Math.Sqrt((e2 - e) * (e2 - e) + (n2 - n) * (n2 - n)), Az: (Math.Atan2(e2 - e, n2 - n) * 180 / Math.PI + 360) % 360); })
            .OrderBy(o => o.D).Take(6).ToList();
        if (vicini.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Fiduciali più vicini (dalla mappa, distanza e direzione dal Nord):");
            foreach (var o in vicini) sb.AppendLine($"  {o.Nome,-12} {o.D.ToString("0", It),6} m   {o.Az.ToString("0", It),3}°");
        }
        sb.Append(v.Cxf != null ? "\nVerifica sempre con la monografia." : "\nPunto assente dai CXF caricati: verifica sempre con la monografia.");
        string testo = sb.ToString();

        // mutue distanze misurate (DIS), confrontate con le coordinate della TAF
        string? distanze = null;
        try
        {
            var dis = MonografieService.Distanze(comune).Where(d => d.Nome1 == v.Nome || d.Nome2 == v.Nome).ToList();
            if (dis.Count > 0)
            {
                var taf = TafService.Punti(comune).Where(p => p.Sistema == SistemaTaf.CassiniSoldner).GroupBy(p => p.Nome).ToDictionary(g => g.Key, g => g.First());
                var righe = new System.Text.StringBuilder();
                foreach (var d in dis.OrderBy(d => d.Nome1 == v.Nome ? d.Nome2 : d.Nome1))
                {
                    string altro = d.Nome1 == v.Nome ? d.Nome2 : d.Nome1;
                    righe.Append($"{altro,-11} {d.Distanza.ToString("0.000", It),10} m" + (d.Sqm is double q ? $" ±{q.ToString("0.000", It)}" : ""));
                    if (taf.TryGetValue(v.Nome, out var a1) && taf.TryGetValue(altro, out var a2))
                    {
                        double dc = Math.Sqrt(Math.Pow(a1.Nord - a2.Nord, 2) + Math.Pow(a1.Est - a2.Est, 2));
                        righe.Append($"   da TAF {dc.ToString("0.000", It)} m, differenza {((dc - d.Distanza) * 100).ToString("+0.0;-0.0", It)} cm");
                    }
                    righe.AppendLine();
                }
                distanze = righe.ToString().TrimEnd();
            }
        }
        catch (Exception ex) { CrashLog.Write(ex); }

        // monografia dal servizio pubblico dell'Agenzia
        Func<CancellationToken, Task<(string?, string?)>>? mono = null;
        if (v.Taf?.Punto is { } tp)
            mono = ct => MonografieService.OttieniAsync(tp.Comune, tp.Sezione, tp.Foglio, tp.Allegato, tp.Numero, ct);
        else if (Rototraslazione.NomeFiduciale(v.Nome) is { Foglio: int fg } nf)
            mono = ct => MonografieService.OttieniAsync(comune, "", fg, nf.Allegato ?? "", nf.Numero, ct);
        await new FiducialeWindow($"Punto fiduciale {v.Nome}", testo, distanze, mono).ShowDialog(this);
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

    public async Task CaricaCxf()
    {
        await CxfImport.ImportaAsync(this, this);
        await DopoCxf();
    }

    /// <summary>
    /// Dopo ogni caricamento di CXF: riposiziona gli originali d'impianto con gli agganci nuovi e, se quelli dei comuni
    /// dei CXF restano fuori dalla mappa, spiega perché e propone le soluzioni.
    /// </summary>
    public async Task DopoCxf()
    {
        AggiornaOriginali();
        var comuniCxf = S.FogliCxf.Select(f => f.Comune).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var senza = _oiSenzaAggancio.Where(o => comuniCxf.Contains(o.Comune)).ToList();
        if (senza.Count > 0) await AiutoSenzaAggancio(senza, dopoCxf: true);
        else if (S.MostraOriginali && _oiPosizionati.Any(p => comuniCxf.Contains(p.Oi.Comune)))
            _searchStatus.Text = $"Originali d'impianto agganciati: {_oiPosizionati.Count(p => comuniCxf.Contains(p.Oi.Comune))} fogli sulla mappa.";
    }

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
        // gli originali d'impianto e i fiduciali TAF dipendono dagli agganci
        AggiornaOriginali();
        AggiornaFiduciali();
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
