using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Geo;
using CadastralMap.Core.Imagery;

namespace CadastralMap.App.Map;

/// <summary>Immagine posizionata con tre angoli in UTM (per riquadri ruotati o richieste WMS).</summary>
internal sealed class PlacedBitmap
{
    public required Bitmap Bitmap { get; init; }
    public required int Zone { get; init; }
    public PointD TL { get; init; }
    public PointD TR { get; init; }
    public PointD BL { get; init; }
}

/// <summary>Mappa a tutta finestra: fondo (foto/OSM), cartografia catastale WMS, particelle selezionate.</summary>
public sealed partial class MapControl : Control
{
    public MapView View { get; } = new();

    // ---- eventi verso la finestra
    public event Action? ViewChanged;          // a ogni movimento
    public event Action? ViewSettled;          // a movimento concluso (dopo una breve pausa)
    public event Action<double, double>? PointerGround; // E, N
    public event Action? PointerLeft;
    public event Action<double, double, bool>? GroundClicked; // E, N, ctrl
    public event Action<double, double>? GroundRightClicked;
    public event Action<string>? FondoCambiato; // nome della fonte effettivamente usata

    // ---- impostazioni
    public string FondoScelto { get; set; } = "auto"; // auto | esri | agea2012 | s2 | osm | none
    public double OpacitaCatasto { get; set; } = 0.85;
    public bool MostraCatasto { get; set; } = true;
    /// <summary>Toglie il riempimento crema delle particelle per vedere la foto sotto.</summary>
    public bool RimuoviRiempimento { get; set; } = true;
    /// <summary>Catasto attuale a sole linee (senza riempimenti), per vedere sotto l'originale d'impianto.</summary>
    public bool CatastoSoloLinee { get; set; }
    /// <summary>Con <see cref="CatastoSoloLinee"/>: linee del catasto in rosso.</summary>
    public bool LineeCatastoRosse { get; set; }
    /// <summary>Con <see cref="CatastoSoloLinee"/>: colore e opacità delle campiture dei fabbricati attuali (null = come la mappa a sole linee).</summary>
    public (byte R, byte G, byte B, byte A)? CampituraFabbricati { get; set; }
    public Func<string?> EsriKeyProvider { get; set; } = () => null;

    /// <summary>Particelle evidenziate (geometrie in lon/lat).</summary>
    public IReadOnlyList<CadFeature> Selezione { get; set; } = Array.Empty<CadFeature>();
    /// <summary>Particella identificata con un clic (contorno tratteggiato).</summary>
    public CadFeature? Identificata { get; set; }
    /// <summary>Punti fiduciali dai CXF caricati (rossi) e dalla TAF (arancio, solo quelli assenti nei CXF), mostrati sotto 1:10.000.</summary>
    public List<(string Nome, double Lat, double Lon, bool Taf)> Fiduciali { get; set; } = new();
    /// <summary>Forma del simbolo dei fiduciali: triangolo, cerchio, rombo o quadrato.</summary>
    public string SimboloFiduciale { get; set; } = "triangolo";
    /// <summary>Fattore di dimensione del simbolo dei fiduciali (0,5–3).</summary>
    public double DimensioneFiduciale { get; set; } = 1.0;
    /// <summary>Scarti tra i vertici dei CXF e quelli della mappa online (gradi, metri), per lo strato "scarti".</summary>
    public List<(double Lat, double Lon, double Scarto)> ScartiCxf { get; set; } = new();
    /// <summary>Geometria dei CXF in uso (mostrata sotto 1:5.000, testi sotto 1:2.000).</summary>
    public List<CxfGeo> Cxf { get; set; } = new();
    public bool MostraCxf { get; set; } = true;

    /// <summary>Originali d'impianto da disegnare (spigoli in gradi ETRF2000).</summary>
    public List<OiSullaMappa> Originali { get; set; } = new();
    public bool MostraOriginali { get; set; } = true;
    public double OpacitaOriginali { get; set; } = 0.7;
    private readonly Dictionary<string, Bitmap?> _oiBasso = new();
    private readonly Dictionary<string, Bitmap?> _oiAlto = new();
    private readonly List<string> _oiAltoOrdine = new();

    /// <summary>Punti di un rilievo rototraslato sui fiduciali (croci blu).</summary>
    public List<(string Nome, double Lat, double Lon)> Rilievo { get; set; } = new();
    /// <summary>Miglioria proposta da Claude: contorni della riga 7 del libretto (tipo di linea NC, NT, RC, RT, NP, RP).</summary>
    public List<(List<(double Lat, double Lon)> Punti, string Linea)> RilievoContorni { get; set; } = new();
    /// <summary>Linee di frazionamento (estremi in gradi) e numeri delle parti con la superficie.</summary>
    public List<((double Lat, double Lon) A, (double Lat, double Lon) B)> Frazionamento { get; set; } = new();
    public List<(string Testo, double Lat, double Lon)> FrazionamentoEtichette { get; set; } = new();
    /// <summary>Rilievo DXF sovrapposto, già trasformato in gradi (X = longitudine, Y = latitudine).</summary>
    public CadastralMap.Core.Export.DisegnoDxf? RilievoDxf { get; set; }
    /// <summary>Punti di appoggio: vertice del rilievo e vertice della mappa (gradi), con il numero.</summary>
    public List<(int N, (double Lat, double Lon) Rilievo, (double Lat, double Lon)? Mappa)> Appoggi { get; set; } = new();
    /// <summary>Vertici dei confini nella vista durante l'appoggio (triplici evidenziati).</summary>
    public List<(double Lat, double Lon, bool Triplice)> VerticiMappa { get; set; } = new();

    /// <summary>Misura in corso: vertici in UTM del fuso della vista.</summary>
    public bool MisuraAttiva { get; set; }
    public List<(double E, double N)> Misura { get; } = new();
    private Point? _cursoreMisura;

    public enum TipoMisura { Libera, Linea, Area }
    /// <summary>Misure finite che restano sulla mappa (gradi), con il loro testo.</summary>
    public List<(List<(double Lat, double Lon)> Punti, bool Area, string Testo)> MisureSalvate { get; set; } = new();
    public bool MostraMisure { get; set; } = true;
    /// <summary>Linea: solo lunghezze. Area: poligono con superficie e perimetro, chiusura agganciata al primo punto.</summary>
    public TipoMisura ModoMisura { get; set; } = TipoMisura.Libera;
    /// <summary>Aggancio facoltativo ai vertici della mappa catastale (e del rilievo, se c'è), in UTM del fuso della vista.</summary>
    public bool AgganciaMappa { get; set; }
    public List<(double E, double N)> VerticiAggancio { get; set; } = new();
    /// <summary>Aggancio sotto il cursore: 1 = primo punto (chiude l'area), 2 = vertice della mappa.</summary>
    private (double E, double N, int Tipo)? _aggancio;
    /// <summary>Lati per l'osnap (mappa dell'Agenzia, CXF, rilievo) in UTM del fuso della vista.</summary>
    public List<SegmentoOsnap> SegmentiOsnap { get; set; } = new();
    public ModoOsnap ModiOsnap { get; set; } = ModoOsnap.Tutti;
    public FonteOsnap FontiOsnap { get; set; } = FonteOsnap.Tutte;
    /// <summary>Vero quando si sta prendendo un punto (appoggi, riorientamento, sviluppi…): il segno dell'osnap segue il cursore.</summary>
    public Func<bool>? InPresa { get; set; }
    /// <summary>Punto precedente della presa in corso, per la perpendicolare.</summary>
    public (double E, double N)? PuntoPrecedente { get; set; }
    private PuntoOsnap? _osnapCorrente;

    /// <summary>Osnap vicino al punto dello schermo (entro 12 pixel), con i modi e le fonti scelti.</summary>
    public PuntoOsnap? Osnap(Point pos, (double E, double N)? precedente = null)
    {
        if (!AgganciaMappa) return null;
        var (ge, gn) = View.ToGround(pos.X, pos.Y);
        double tol = 12 * View.Mpp;
        var fid = new List<(double E, double N)>();
        if (ModiOsnap.HasFlag(ModoOsnap.Fiduciale))
            foreach (var f in Fiduciali)
            {
                var (fe, fn) = Crs.ToUtm(View.Zone, f.Lat, f.Lon);
                if (Math.Abs(fe - ge) <= tol && Math.Abs(fn - gn) <= tol) fid.Add((fe, fn));
            }
        var p = CadastralMap.Core.Geo.Osnap.Cerca(SegmentiOsnap, fid, ge, gn, tol, ModiOsnap, FontiOsnap, precedente ?? PuntoPrecedente);
        if (p != null || SegmentiOsnap.Count > 0) return p;
        // senza lati (ancora da scaricare) restano i vertici
        double best = tol * tol; (double E, double N)? b = null;
        foreach (var v in VerticiAggancio)
        {
            double d = (v.E - ge) * (v.E - ge) + (v.N - gn) * (v.N - gn);
            if (d < best) { best = d; b = v; }
        }
        return b is { } q ? new PuntoOsnap(q.E, q.N, ModoOsnap.Vertice, FonteOsnap.Nessuna) : null;
    }

    private void DrawOsnap(DrawingContext ctx)
    {
        if (_osnapCorrente is not { } o) return;
        var (x, y) = View.ToScreen(o.E, o.N);
        var c = new Point(x, y);
        var col = o.Modo == ModoOsnap.Fiduciale ? Color.FromRgb(0xE0, 0x20, 0x20) : Color.FromRgb(0x00, 0xA0, 0x30);
        var pen = new Pen(new SolidColorBrush(col), 2.5);
        const double r = 7;
        switch (o.Modo)
        {
            case ModoOsnap.Vertice: ctx.DrawRectangle(null, pen, new Rect(x - r, y - r, 2 * r, 2 * r)); break;
            case ModoOsnap.PuntoMedio:
                ctx.DrawLine(pen, new Point(x, y - r), new Point(x + r, y + r)); ctx.DrawLine(pen, new Point(x + r, y + r), new Point(x - r, y + r)); ctx.DrawLine(pen, new Point(x - r, y + r), new Point(x, y - r)); break;
            case ModoOsnap.Intersezione: ctx.DrawLine(pen, new Point(x - r, y - r), new Point(x + r, y + r)); ctx.DrawLine(pen, new Point(x - r, y + r), new Point(x + r, y - r)); break;
            case ModoOsnap.Vicino:
                ctx.DrawLine(pen, new Point(x - r, y - r), new Point(x + r, y - r)); ctx.DrawLine(pen, new Point(x + r, y - r), new Point(x - r, y + r));
                ctx.DrawLine(pen, new Point(x - r, y + r), new Point(x + r, y + r)); ctx.DrawLine(pen, new Point(x + r, y + r), new Point(x - r, y - r)); break;
            case ModoOsnap.Perpendicolare:
                ctx.DrawLine(pen, new Point(x - r, y + r), new Point(x + r, y + r)); ctx.DrawLine(pen, new Point(x - r, y + r), new Point(x - r, y - r));
                ctx.DrawLine(pen, new Point(x - r, y), new Point(x, y)); ctx.DrawLine(pen, new Point(x, y), new Point(x, y + r)); break;
            default: ctx.DrawEllipse(null, pen, c, r + 1, r + 1); break;
        }
        var ft = new FormattedText(CadastralMap.Core.Geo.Osnap.Descrivi(o), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI, Inter, sans-serif"), 11, Brushes.Black);
        var tp = new Point(x + 12, y + 10);
        ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xE0)), new Rect(tp.X - 3, tp.Y - 1, ft.Width + 6, ft.Height + 2), 3);
        ctx.DrawText(ft, tp);
    }

    /// <summary>Punto agganciato vicino al punto dello schermo (entro 12 pixel), se c'è.</summary>
    public (double E, double N, int Tipo)? Aggancio(Point pos)
    {
        if (ModoMisura == TipoMisura.Area && Misura.Count >= 3)
        {
            var (x0, y0) = View.ToScreen(Misura[0].E, Misura[0].N);
            if (Math.Abs(x0 - pos.X) <= 12 && Math.Abs(y0 - pos.Y) <= 12) return (Misura[0].E, Misura[0].N, 1);
        }
        var o = Osnap(pos, Misura.Count > 0 ? Misura[^1] : null);
        return o is { } q ? (q.E, q.N, 2) : null;
    }

    public Point SchermoDaUtm(double e, double n)
    {
        var (lat, lon) = Crs.FromUtm(View.Zone, e, n);
        return LonLatToScreen(lat, lon);
    }

    /// <summary>Fiduciale vicino al punto dello schermo (entro 10 pixel), se c'è.</summary>
    public int FiducialeVicino(Point p)
    {
        if (Fiduciali.Count == 0 || ScalaVideo > 10000) return -1;
        int best = -1; double bd = 100;
        for (int i = 0; i < Fiduciali.Count; i++)
        {
            var q = LonLatToScreen(Fiduciali[i].Lat, Fiduciali[i].Lon);
            double d = (q.X - p.X) * (q.X - p.X) + (q.Y - p.Y) * (q.Y - p.Y);
            if (d < bd) { bd = d; best = i; }
        }
        return best;
    }
    public Color ColoreSelezione { get; set; } = Color.FromRgb(0x00, 0x57, 0xD9);

    private readonly HashSet<string> _fontiGuaste = new();
    private readonly Dictionary<string, (int Ok, int Ko)> _statFonti = new();
    private string? _fonteAttiva;
    public ImagerySource? FonteAttiva => ImagerySources.ById(_fonteAttiva);

    // ---- riquadri XYZ
    private sealed class Tile { public Bitmap? Bmp; public bool Loading; public bool Failed; public long Used; }
    private readonly Dictionary<string, Tile> _tiles = new();
    private long _tick;
    private const int MaxTiles = 600;

    // ---- immagini a vista intera (WMS)
    private PlacedBitmap? _catasto;
    private PlacedBitmap? _wmsFondo;
    private CancellationTokenSource? _wmsCts;
    private readonly DispatcherTimer _settleTimer;

    // ---- interazione
    private Point? _dragStart;
    private Point _lastPos;
    private bool _dragged;

    public MapControl()
    {
        ClipToBounds = true;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        _settleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _settleTimer.Tick += (_, _) => { _settleTimer.Stop(); OnSettled(); };
    }

    private double Scaling => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;

    /// <summary>Scala a video secondo la convenzione OGC (pixel di 0,28 mm), usata anche dal WMS.</summary>
    public double ScalaVideo => View.Mpp / Scaling / (PixelSchermoMm / 1000);
    /// <summary>Dimensione di un pixel dello schermo in mm (taratura della scala a video).</summary>
    public double PixelSchermoMm { get; set; } = 0.28;

    /// <summary>Imposta la scala a video (1:scala) lasciando fermo il centro.</summary>
    public void ImpostaScalaVideo(double scala)
    {
        View.SetMpp(scala * Scaling * PixelSchermoMm / 1000);
        Refresh();
    }

    public void Refresh(bool settle = true)
    {
        InvalidateVisual();
        ViewChanged?.Invoke();
        if (settle) { _settleTimer.Stop(); _settleTimer.Start(); }
    }

    public void ResetFonti()
    {
        _fontiGuaste.Clear();
        _statFonti.Clear();
        _wmsFondo = null;
        Refresh();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        View.Width = Math.Max(1, e.NewSize.Width);
        View.Height = Math.Max(1, e.NewSize.Height);
        Refresh();
    }

    // ------------------------------------------------------------------ disegno

    public override void Render(DrawingContext ctx)
    {
        var bounds = new Rect(Bounds.Size);
        ctx.FillRectangle(new SolidColorBrush(Color.FromRgb(0xE8, 0xEC, 0xEF)), bounds);
        using (ctx.PushClip(bounds))
        {
            var src = SorgenteFondo();
            if (src != null)
                ConStrato(ctx, "fondo", () =>
                {
                    if (src.Kind == SourceKind.Xyz) DrawTiles(ctx, src);
                    else if (_wmsFondo != null) DrawPlaced(ctx, _wmsFondo, 1.0);
                });
            DrawOriginali(ctx);
            if (StratoVisibile("dem")) DrawDem(ctx);
            if (MostraCatasto && StratoVisibile("catasto") && _catasto != null) DrawPlaced(ctx, _catasto, OpacitaCatasto);
            ConStrato(ctx, "cxf", () => DrawCxf(ctx));
            ConStrato(ctx, "scarti", () => DrawScarti(ctx));
            DrawSelezione(ctx);
            ConStrato(ctx, "fiduciali", () => DrawFiduciali(ctx));
            ConStrato(ctx, "rilievo", () => DrawRilievo(ctx));
            ConStrato(ctx, "rilievodxf", () => DrawRilievoDxf(ctx));
            ConStrato(ctx, "frazionamento", () => DrawFrazionamento(ctx));
            ConStrato(ctx, "misure", () => DrawMisureSalvate(ctx));
            foreach (var (chiave, linee) in Evidenze)
                if (chiave != "sviluppi" || (MostraOriginali && Originali.Count > 0)) ConStrato(ctx, chiave, () => DrawEvidenze(ctx, linee));
            DrawMisura(ctx);
            DrawOsnap(ctx);
        }
    }

    // ------------------------------------------------------------------ evidenze (confronto originali, tipo mappale, riorientamento)

    /// <summary>Linea da evidenziare sulla mappa, in gradi.</summary>
    public sealed record LineaEvidenza(List<(double Lat, double Lon)> Punti, Color Colore, double Spessore, bool Tratteggiata = false, bool Chiusa = false);

    /// <summary>Gruppi di linee evidenziate, per strato ("confronto", "tipomappale", "riorienta").</summary>
    public Dictionary<string, List<LineaEvidenza>> Evidenze { get; } = new();

    private void DrawEvidenze(DrawingContext ctx, List<LineaEvidenza> linee)
    {
        if (linee.Count == 0 || ScalaVideo > 25000) return;
        var dash = new DashStyle(new double[] { 5, 3 }, 0);
        var penne = new Dictionary<(Color, double, bool), Pen>();
        foreach (var l in linee)
        {
            if (l.Punti.Count < 2) continue;
            if (!penne.TryGetValue((l.Colore, l.Spessore, l.Tratteggiata), out var pen))
                penne[(l.Colore, l.Spessore, l.Tratteggiata)] = pen = new Pen(new SolidColorBrush(l.Colore), l.Spessore) { DashStyle = l.Tratteggiata ? dash : null };
            var prec = LonLatToScreen(l.Punti[0].Lat, l.Punti[0].Lon);
            for (int i = 1; i < l.Punti.Count; i++)
            {
                var p = LonLatToScreen(l.Punti[i].Lat, l.Punti[i].Lon);
                ctx.DrawLine(pen, prec, p);
                prec = p;
            }
            if (l.Chiusa) ctx.DrawLine(pen, prec, LonLatToScreen(l.Punti[0].Lat, l.Punti[0].Lon));
        }
    }

    // ------------------------------------------------------------------ strati (pannello dei layer)

    /// <summary>
    /// Visibilità e opacità (0–1) degli strati senza una proprietà propria: fondo, catasto (solo visibilità), dem (solo visibilità),
    /// cxf (solo opacità), fiduciali, rilievo, rilievodxf, frazionamento, misure. Uno strato assente è visibile e opaco.
    /// </summary>
    public Dictionary<string, (bool Visibile, double Opacita)> Strati { get; } = new();

    public bool StratoVisibile(string id) => !Strati.TryGetValue(id, out var s) || s.Visibile;

    private void ConStrato(DrawingContext ctx, string id, Action disegna)
    {
        if (!Strati.TryGetValue(id, out var s)) { disegna(); return; }
        if (!s.Visibile) return;
        if (s.Opacita >= 0.999) { disegna(); return; }
        using (ctx.PushOpacity(Math.Clamp(s.Opacita, 0.05, 1))) disegna();
    }

    // ------------------------------------------------------------------ originali d'impianto

    private void DrawOriginali(DrawingContext ctx)
    {
        if (!MostraOriginali || Originali.Count == 0 || ScalaVideo > 25000) return;
        var schermo = new Rect(Bounds.Size);
        // fogli visibili, con la parte di schermo che occupano: il dettaglio va solo ai più grandi (al massimo MassimoAlto),
        // così i fogli non si scacciano a vicenda dalla memoria e non lampeggiano
        var visibili = new List<(OiSullaMappa O, Point TL, Point TR, Point BL, double Larghezza, double Area)>();
        foreach (var o in Originali)
        {
            var tl = LonLatToScreen(o.TL.Lat, o.TL.Lon); var tr = LonLatToScreen(o.TR.Lat, o.TR.Lon); var bl = LonLatToScreen(o.BL.Lat, o.BL.Lon);
            var br = new Point(tr.X + bl.X - tl.X, tr.Y + bl.Y - tl.Y);
            double x0 = Math.Min(Math.Min(tl.X, tr.X), Math.Min(bl.X, br.X)), x1 = Math.Max(Math.Max(tl.X, tr.X), Math.Max(bl.X, br.X));
            double y0 = Math.Min(Math.Min(tl.Y, tr.Y), Math.Min(bl.Y, br.Y)), y1 = Math.Max(Math.Max(tl.Y, tr.Y), Math.Max(bl.Y, br.Y));
            var r = new Rect(x0, y0, x1 - x0, y1 - y0);
            if (!r.Intersects(schermo)) continue;
            var vis = r.Intersect(schermo);
            visibili.Add((o, tl, tr, bl, Math.Sqrt((tr.X - tl.X) * (tr.X - tl.X) + (tr.Y - tl.Y) * (tr.Y - tl.Y)), vis.Width * vis.Height));
        }
        var dettaglio = new HashSet<string>(visibili.Where(v => v.Larghezza > 1500).OrderByDescending(v => v.Area).Take(MassimoAlto).Select(v => v.O.File));
        foreach (var (o, tl, tr, bl, _, _) in visibili)
        {
            var bmp = BitmapOi(o, dettaglio.Contains(o.File), dettaglio);
            if (bmp == null) continue;
            double w = bmp.PixelSize.Width, h = bmp.PixelSize.Height;
            var m = new Matrix((tr.X - tl.X) / w, (tr.Y - tl.Y) / w, (bl.X - tl.X) / h, (bl.Y - tl.Y) / h, tl.X, tl.Y);
            using (ctx.PushOpacity(OpacitaOriginali))
            using (ctx.PushTransform(m))
                ctx.DrawImage(bmp, new Rect(0, 0, w, h), new Rect(0, 0, w, h));
        }
    }

    /// <summary>Immagine dell'originale: anteprima (1600 px) sempre, piena risoluzione (fino a 6000 px) da vicino, al massimo 2 alla volta.</summary>
    /// <summary>Fogli tenuti in memoria a piena risoluzione contemporaneamente.</summary>
    private const int MassimoAlto = 4;
    private HashSet<string> _oiInUso = new();

    private Bitmap? BitmapOi(OiSullaMappa o, bool dettaglio, HashSet<string> inUso)
    {
        _oiInUso = inUso;
        if (dettaglio)
        {
            if (_oiAlto.TryGetValue(o.File, out var alto))
            {
                if (alto != null) { _oiAltoOrdine.Remove(o.File); _oiAltoOrdine.Add(o.File); return alto; }
            }
            else CaricaOi(o, true);
        }
        if (_oiBasso.TryGetValue(o.File, out var basso)) return basso;
        CaricaOi(o, false);
        return null;
    }

    private void CaricaOi(OiSullaMappa o, bool alto)
    {
        var d = alto ? _oiAlto : _oiBasso;
        d[o.File] = null; // segnaposto: caricamento in corso
        int larghezza = alto ? Math.Min(o.W, 5000) : Math.Min(o.W, 1600);
        Task.Run(() =>
        {
            Bitmap? b = null;
            try { using var fs = File.OpenRead(o.File); b = Bitmap.DecodeToWidth(fs, larghezza, BitmapInterpolationMode.HighQuality); }
            catch { }
            Dispatcher.UIThread.Post(() =>
            {
                if (b == null) { d.Remove(o.File); return; }
                d[o.File] = b;
                if (alto)
                {
                    _oiAltoOrdine.Remove(o.File); _oiAltoOrdine.Add(o.File);
                    // si tolgono i meno recenti, mai quelli che servono ora sullo schermo
                    while (_oiAltoOrdine.Count > MassimoAlto + 1)
                    {
                        var via = _oiAltoOrdine.FirstOrDefault(f => !_oiInUso.Contains(f));
                        if (via == null) break;
                        _oiAltoOrdine.Remove(via);
                        if (_oiAlto.TryGetValue(via, out var vb)) { _oiAlto.Remove(via); vb?.Dispose(); }
                    }
                }
                InvalidateVisual();
            });
        });
    }

    // ------------------------------------------------------------------ misura

    /// <summary>Fattore di scala UTM nel punto (per passare dalle distanze sulla carta a quelle sul terreno).</summary>
    public static double ScalaUtm(double e) { double x = e - 500000; return 0.9996 * (1 + x * x / (2 * 6381000.0 * 6381000.0)); }

    /// <summary>Lunghezza (m sul terreno) della spezzata e, con 3 o più punti, area e perimetro del poligono chiuso.</summary>
    public static (double Lunghezza, double Ultimo, double? Area, double? Perimetro) CalcolaMisura(IReadOnlyList<(double E, double N)> p)
    {
        double lung = 0, ultimo = 0;
        for (int i = 1; i < p.Count; i++)
        {
            double k = ScalaUtm((p[i].E + p[i - 1].E) / 2);
            ultimo = Math.Sqrt(Math.Pow(p[i].E - p[i - 1].E, 2) + Math.Pow(p[i].N - p[i - 1].N, 2)) / k;
            lung += ultimo;
        }
        if (p.Count < 3) return (lung, ultimo, null, null);
        double a = 0, em = p.Average(q => q.E);
        for (int i = 0; i < p.Count; i++) { var q1 = p[i]; var q2 = p[(i + 1) % p.Count]; a += q1.E * q2.N - q2.E * q1.N; }
        double k2 = ScalaUtm(em);
        double chiusura = Math.Sqrt(Math.Pow(p[0].E - p[^1].E, 2) + Math.Pow(p[0].N - p[^1].N, 2)) / k2;
        return (lung, ultimo, Math.Abs(a) / 2 / (k2 * k2), lung + chiusura);
    }

    private void DrawRilievoDxf(DrawingContext ctx)
    {
        var d = RilievoDxf;
        if (d != null)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xC0, 0x00, 0xC0)), 1.3);
            foreach (var l in d.Linee)
            {
                if (l.Punti.Count < 2) continue;
                var g = new StreamGeometry();
                using (var gc = g.Open())
                {
                    gc.BeginFigure(LonLatToScreen(l.Punti[0].Y, l.Punti[0].X), false);
                    foreach (var q in l.Punti.Skip(1)) gc.LineTo(LonLatToScreen(q.Y, q.X));
                    gc.EndFigure(l.Chiusa);
                }
                ctx.DrawGeometry(null, pen, g);
            }
            foreach (var p in d.Punti)
            {
                var s = LonLatToScreen(p.P.Y, p.P.X);
                ctx.DrawLine(pen, new Point(s.X - 3, s.Y), new Point(s.X + 3, s.Y));
                ctx.DrawLine(pen, new Point(s.X, s.Y - 3), new Point(s.X, s.Y + 3));
            }
            if (ScalaVideo <= 1000 && d.Testi.Count < 4000)
            {
                var tf = new Typeface(FontFamily.Default);
                var br = new SolidColorBrush(Color.FromRgb(0x90, 0x00, 0x90));
                foreach (var t in d.Testi)
                {
                    double px = Math.Clamp(t.Altezza / View.Mpp, 6, 18);
                    var ft = new FormattedText(t.Valore, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, px, br);
                    var s = LonLatToScreen(t.P.Y, t.P.X);
                    using (ctx.PushTransform(Matrix.CreateTranslation(-s.X, -s.Y) * Matrix.CreateRotation(-t.Rotazione * Math.PI / 180) * Matrix.CreateTranslation(s.X, s.Y)))
                        ctx.DrawText(ft, new Point(s.X, s.Y - ft.Height));
                }
            }
        }
        if (VerticiMappa.Count > 0 && ScalaVideo <= 5000)
        {
            var verde = new Pen(new SolidColorBrush(Color.FromRgb(0x00, 0x99, 0x33)), 2);
            var grigio = new Pen(new SolidColorBrush(Color.FromArgb(0xA0, 0x60, 0x60, 0x60)), 1);
            foreach (var (lat, lon, tri) in VerticiMappa)
            {
                var s = LonLatToScreen(lat, lon);
                if (tri) ctx.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x60, 0x00, 0xCC, 0x44)), verde, s, 6, 6);
                else ctx.DrawEllipse(null, grigio, s, 3, 3);
            }
        }
        if (Appoggi.Count > 0)
        {
            var rosso = new Pen(new SolidColorBrush(Color.FromRgb(0xE0, 0x10, 0x10)), 2);
            var verde = new Pen(new SolidColorBrush(Color.FromRgb(0x00, 0x88, 0x22)), 2);
            var tf = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
            foreach (var (n, r, m) in Appoggi)
            {
                var sr = LonLatToScreen(r.Lat, r.Lon);
                ctx.DrawEllipse(null, rosso, sr, 7, 7);
                if (m is { } mm)
                {
                    var sm = LonLatToScreen(mm.Lat, mm.Lon);
                    ctx.DrawLine(new Pen(Brushes.Black, 1, new DashStyle(new double[] { 3, 3 }, 0)), sr, sm);
                    ctx.DrawRectangle(null, verde, new Rect(sm.X - 6, sm.Y - 6, 12, 12));
                }
                var ft = new FormattedText(n.ToString(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 13, Brushes.Black);
                ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF)), new Rect(sr.X + 8, sr.Y - 20, ft.Width + 6, ft.Height + 2), 3);
                ctx.DrawText(ft, new Point(sr.X + 11, sr.Y - 19));
            }
        }
    }

    private void DrawFrazionamento(DrawingContext ctx)
    {
        if (Frazionamento.Count == 0 && FrazionamentoEtichette.Count == 0) return;
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xD0, 0x10, 0x30)), 2.2);
        foreach (var (a, b) in Frazionamento) ctx.DrawLine(pen, LonLatToScreen(a.Lat, a.Lon), LonLatToScreen(b.Lat, b.Lon));
        if (ScalaVideo > 5000) return;
        var tf = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        foreach (var (t, lat, lon) in FrazionamentoEtichette)
        {
            var p = LonLatToScreen(lat, lon);
            var ft = new FormattedText(t, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 12, Brushes.Black);
            var pos = new Point(p.X - ft.Width / 2, p.Y - ft.Height / 2);
            ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF)), new Rect(pos.X - 3, pos.Y - 1, ft.Width + 6, ft.Height + 2), 3);
            ctx.DrawText(ft, pos);
        }
    }

    private void DrawRilievo(DrawingContext ctx)
    {
        if (Rilievo.Count == 0 || ScalaVideo > 10000) return;
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x10, 0x5E, 0xD0)), 1.6);
        bool etichette = ScalaVideo <= 2000;
        var tf = new Typeface(FontFamily.Default);
        foreach (var (punti, linea) in RilievoContorni)
        {
            bool rosso = linea.StartsWith('R');
            var pc = new Pen(rosso ? Brushes.Red : new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)), 1.4)
            {
                DashStyle = linea.EndsWith('T') ? new DashStyle(new double[] { 6, 4 }, 0) : linea.EndsWith('P') ? new DashStyle(new double[] { 1.5, 3 }, 0) : null,
            };
            for (int i = 1; i < punti.Count; i++)
                ctx.DrawLine(pc, LonLatToScreen(punti[i - 1].Lat, punti[i - 1].Lon), LonLatToScreen(punti[i].Lat, punti[i].Lon));
        }
        foreach (var (nome, lat, lon) in Rilievo)
        {
            var p = LonLatToScreen(lat, lon);
            if (p.X < -20 || p.Y < -20 || p.X > Bounds.Width + 20 || p.Y > Bounds.Height + 20) continue;
            ctx.DrawLine(pen, new Point(p.X - 5, p.Y), new Point(p.X + 5, p.Y));
            ctx.DrawLine(pen, new Point(p.X, p.Y - 5), new Point(p.X, p.Y + 5));
            if (etichette)
                ctx.DrawText(new FormattedText(nome, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 11, pen.Brush), new Point(p.X + 6, p.Y - 14));
        }
    }

    private void DrawMisureSalvate(DrawingContext ctx)
    {
        if (!MostraMisure || MisureSalvate.Count == 0) return;
        var col = new SolidColorBrush(Color.FromRgb(0xC8, 0x50, 0x00));
        var pen = new Pen(col, 1.8);
        var tf = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        foreach (var (punti, area, testo) in MisureSalvate)
        {
            var pts = punti.Select(q => LonLatToScreen(q.Lat, q.Lon)).ToList();
            if (pts.Count < 2) continue;
            var g = new StreamGeometry();
            using (var gc = g.Open()) { gc.BeginFigure(pts[0], area); foreach (var q in pts.Skip(1)) gc.LineTo(q); gc.EndFigure(area); }
            ctx.DrawGeometry(area ? new SolidColorBrush(Color.FromArgb(0x28, 0xC8, 0x50, 0x00)) : null, pen, g);
            foreach (var q in pts) ctx.DrawEllipse(Brushes.White, pen, q, 3, 3);
            var pos = area ? new Point(pts.Average(q => q.X), pts.Average(q => q.Y)) : pts[^1];
            var ft = new FormattedText(testo, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 12, Brushes.Black);
            var tp = new Point(pos.X + (area ? -ft.Width / 2 : 8), pos.Y - (area ? ft.Height / 2 : 20));
            ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF)), new Rect(tp.X - 3, tp.Y - 1, ft.Width + 6, ft.Height + 2), 3);
            ctx.DrawText(ft, tp);
        }
    }

    private void DrawMisura(DrawingContext ctx)
    {
        // segno di aggancio (osnap): quadrato verde sul vertice di mappa, cerchio blu sul primo punto per chiudere l'area
        if (MisuraAttiva && _aggancio is { Tipo: 1 } ag)
        {
            var (ax, ay) = View.ToScreen(ag.E, ag.N);
            if (ag.Tipo == 1) ctx.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromRgb(0x00, 0x60, 0xE0)), 2.5), new Point(ax, ay), 9, 9);
            else ctx.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromRgb(0x00, 0xA0, 0x30)), 2.5), new Rect(ax - 7, ay - 7, 14, 14));
        }
        if (Misura.Count == 0) return;
        var col = new SolidColorBrush(Color.FromRgb(0xFF, 0x6A, 0x00));
        var pen = new Pen(col, 2);
        var pts = Misura.Select(q => { var (x, y) = View.ToScreen(q.E, q.N); return new Point(x, y); }).ToList();
        if (MisuraAttiva && _cursoreMisura is Point c) pts.Add(c);
        if (ModoMisura == TipoMisura.Area && pts.Count >= 3)
            ctx.DrawLine(new Pen(col, 1.2, new DashStyle(new double[] { 4, 4 }, 0)), pts[^1], pts[0]);
        if (pts.Count >= 3 && ModoMisura != TipoMisura.Linea)
        {
            var g = new StreamGeometry();
            using (var gc = g.Open()) { gc.BeginFigure(pts[0], true); foreach (var q in pts.Skip(1)) gc.LineTo(q); gc.EndFigure(true); }
            ctx.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0x6A, 0x00)), null, g);
        }
        for (int i = 1; i < pts.Count; i++) ctx.DrawLine(pen, pts[i - 1], pts[i]);
        foreach (var q in pts.Take(Misura.Count)) ctx.DrawEllipse(Brushes.White, pen, q, 4, 4);
        // lunghezza totale vicino all'ultimo punto
        var tutti = Misura.ToList();
        if (MisuraAttiva && _cursoreMisura is Point cc) { var (ge, gn) = View.ToGround(cc.X, cc.Y); tutti.Add((ge, gn)); }
        var (lung, ultimo, area, _) = CalcolaMisura(tutti);
        string t = ModoMisura == TipoMisura.Area
            ? (area is double ar2 ? $"{ar2.ToString("N2", CultureInfo.GetCultureInfo("it-IT"))} m²  ·  perimetro {(lung + Math.Sqrt(Math.Pow(tutti[0].E - tutti[^1].E, 2) + Math.Pow(tutti[0].N - tutti[^1].N, 2)) / ScalaUtm(tutti[0].E)).ToString("N2", CultureInfo.GetCultureInfo("it-IT"))} m" : $"{lung.ToString("N2", CultureInfo.GetCultureInfo("it-IT"))} m")
            : $"{lung.ToString("N2", CultureInfo.GetCultureInfo("it-IT"))} m" + (ModoMisura == TipoMisura.Libera && area is double ar ? $"  ·  {ar.ToString("N1", CultureInfo.GetCultureInfo("it-IT"))} m²" : "");
        var ft = new FormattedText(t, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), 13, Brushes.Black);
        var pos = new Point(pts[^1].X + 10, pts[^1].Y - 22);
        ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF)), new Rect(pos.X - 4, pos.Y - 2, ft.Width + 8, ft.Height + 4), 3);
        ctx.DrawText(ft, pos);
    }

    private void DrawCxf(DrawingContext ctx)
    {
        if (!MostraCxf || Cxf.Count == 0 || ScalaVideo > 5000) return;
        var blu = new SolidColorBrush(Color.FromRgb(0x1F, 0x3A, 0x93));
        var pen = new Pen(blu, 1.1);
        var penL = new Pen(blu, 0.9) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) };
        var vista = new Rect(-50, -50, Bounds.Width + 100, Bounds.Height + 100);
        var tf = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Normal);
        foreach (var g in Cxf)
        {
            // salta i fogli fuori dalla vista
            var a = LonLatToScreen(g.Ingombro.MinY, g.Ingombro.MinX); var b = LonLatToScreen(g.Ingombro.MaxY, g.Ingombro.MaxX);
            var rf = new Rect(new Point(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)), new Point(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));
            if (!rf.Intersects(vista)) continue;
            var gg = new StreamGeometry();
            using (var gc = gg.Open())
            {
                foreach (var r in g.Bordi)
                {
                    if (r.Length < 2) continue;
                    gc.BeginFigure(LonLatToScreen(r[0].Y, r[0].X), false);
                    for (int i = 1; i < r.Length; i++) gc.LineTo(LonLatToScreen(r[i].Y, r[i].X));
                    gc.EndFigure(true);
                }
            }
            ctx.DrawGeometry(null, pen, gg);
            var gl = new StreamGeometry();
            using (var gc = gl.Open())
                foreach (var r in g.Linee)
                {
                    if (r.Length < 2) continue;
                    gc.BeginFigure(LonLatToScreen(r[0].Y, r[0].X), false);
                    for (int i = 1; i < r.Length; i++) gc.LineTo(LonLatToScreen(r[i].Y, r[i].X));
                    gc.EndFigure(false);
                }
            ctx.DrawGeometry(null, penL, gl);
            foreach (var (pos, _) in g.Simboli)
            {
                var q = LonLatToScreen(pos.Y, pos.X);
                if (vista.Contains(q)) ctx.DrawEllipse(null, pen, q, 2.5, 2.5);
            }
            if (ScalaVideo > 2000) continue;
            double size = Math.Clamp(1.8 / View.Mpp, 9, 16);
            foreach (var (pos, testo, ang) in g.Testi)
            {
                var q = LonLatToScreen(pos.Y, pos.X);
                if (!vista.Contains(q) || string.IsNullOrWhiteSpace(testo)) continue;
                var t = new FormattedText(testo, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, size, blu);
                var m = Matrix.CreateTranslation(-t.Width / 2, -t.Height / 2) * Matrix.CreateRotation(-ang * Math.PI / 180) * Matrix.CreateTranslation(q.X, q.Y);
                using (ctx.PushTransform(m)) ctx.DrawText(t, new Point(0, 0));
            }
        }
    }

    /// <summary>Scarti CXF / mappa online: punti verdi entro 10 cm, gialli fino a 30 cm, rossi oltre.</summary>
    private void DrawScarti(DrawingContext ctx)
    {
        if (ScartiCxf.Count == 0 || ScalaVideo > 5000) return;
        var verde = new SolidColorBrush(Color.FromRgb(0x1E, 0xA0, 0x3C));
        var giallo = new SolidColorBrush(Color.FromRgb(0xF0, 0xC0, 0x00));
        var rosso = new SolidColorBrush(Color.FromRgb(0xE0, 0x20, 0x20));
        double rr = ScalaVideo <= 1000 ? 3.5 : 2.5;
        foreach (var (lat, lon, s) in ScartiCxf)
        {
            var p = LonLatToScreen(lat, lon);
            if (p.X < -5 || p.Y < -5 || p.X > Bounds.Width + 5 || p.Y > Bounds.Height + 5) continue;
            ctx.DrawEllipse(s <= 0.10 ? verde : s <= 0.30 ? giallo : rosso, null, new Point(p.X, p.Y), rr, rr);
        }
    }

    private void DrawFiduciali(DrawingContext ctx)
    {
        if (Fiduciali.Count == 0 || ScalaVideo > 10000) return;
        var rosso = new SolidColorBrush(Color.FromRgb(0xD0, 0x1C, 0x1C));
        var arancio = new SolidColorBrush(Color.FromRgb(0xE0, 0x7A, 0x00));
        var pen = new Pen(Brushes.White, 1.2);
        var tf = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        bool etichette = ScalaVideo <= 4000;
        foreach (var (nome, lat, lon, taf) in Fiduciali)
        {
            var red = taf ? arancio : rosso;
            var p = LonLatToScreen(lat, lon);
            if (p.X < -20 || p.Y < -20 || p.X > Bounds.Width + 20 || p.Y > Bounds.Height + 20) continue;
            double k = Math.Clamp(DimensioneFiduciale, 0.5, 3);
            if (SimboloFiduciale == "cerchio") ctx.DrawEllipse(red, pen, new Point(p.X, p.Y), 5.5 * k, 5.5 * k);
            else
            {
                var g = new StreamGeometry();
                using (var gc = g.Open())
                {
                    switch (SimboloFiduciale)
                    {
                        case "rombo":
                            gc.BeginFigure(new Point(p.X, p.Y - 7 * k), true);
                            gc.LineTo(new Point(p.X + 6 * k, p.Y)); gc.LineTo(new Point(p.X, p.Y + 7 * k)); gc.LineTo(new Point(p.X - 6 * k, p.Y));
                            break;
                        case "quadrato":
                            gc.BeginFigure(new Point(p.X - 5 * k, p.Y - 5 * k), true);
                            gc.LineTo(new Point(p.X + 5 * k, p.Y - 5 * k)); gc.LineTo(new Point(p.X + 5 * k, p.Y + 5 * k)); gc.LineTo(new Point(p.X - 5 * k, p.Y + 5 * k));
                            break;
                        default:
                            gc.BeginFigure(new Point(p.X, p.Y - 7 * k), true);
                            gc.LineTo(new Point(p.X + 6 * k, p.Y + 4 * k)); gc.LineTo(new Point(p.X - 6 * k, p.Y + 4 * k));
                            break;
                    }
                    gc.EndFigure(true);
                }
                ctx.DrawGeometry(red, pen, g);
            }
            if (!etichette) continue;
            var t = new FormattedText(nome, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 11, red);
            var r = new Rect(p.X + 2 + 6 * k, p.Y - t.Height / 2 - 1, t.Width + 6, t.Height + 2);
            ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(210, 255, 255, 255)), null, r, 2, 2);
            ctx.DrawText(t, new Point(r.X + 3, r.Y + 1));
        }
    }

    private void DrawPlaced(DrawingContext ctx, PlacedBitmap img, double opacity)
    {
        var tl = ToScreen(img.Zone, img.TL); var tr = ToScreen(img.Zone, img.TR); var bl = ToScreen(img.Zone, img.BL);
        double w = img.Bitmap.PixelSize.Width, h = img.Bitmap.PixelSize.Height;
        var m = new Matrix((tr.X - tl.X) / w, (tr.Y - tl.Y) / w, (bl.X - tl.X) / h, (bl.Y - tl.Y) / h, tl.X, tl.Y);
        using (ctx.PushOpacity(opacity))
        using (ctx.PushTransform(m))
            ctx.DrawImage(img.Bitmap, new Rect(0, 0, w, h), new Rect(0, 0, w, h));
    }

    private Point ToScreen(int zone, PointD p)
    {
        var (e, n) = zone == View.Zone ? (p.X, p.Y) : Crs.UtmToUtm(zone, View.Zone, p.X, p.Y);
        var (x, y) = View.ToScreen(e, n);
        return new Point(x, y);
    }

    public Point LonLatToScreen(double lat, double lon)
    {
        var (e, n) = Crs.ToUtm(View.Zone, lat, lon);
        var (x, y) = View.ToScreen(e, n);
        return new Point(x, y);
    }

    private void DrawTiles(DrawingContext ctx, ImagerySource src)
    {
        var (clat, _) = View.CenterLatLon;
        double physMpp = View.Mpp / Scaling;
        double ideal = Math.Log2(156543.03392 * Math.Cos(clat * Math.PI / 180) / physMpp);
        int z = (int)Math.Clamp(Math.Round(ideal), Math.Max(src.MinZoom, 1), src.MaxZoom);
        var ll = View.ExtentLonLat;
        var (x0, y0) = Crs.TileXY(z, ll.MaxY, ll.MinX);
        var (x1, y1) = Crs.TileXY(z, ll.MinY, ll.MaxX);
        int tx0 = (int)Math.Floor(x0), tx1 = (int)Math.Floor(x1), ty0 = (int)Math.Floor(y0), ty1 = (int)Math.Floor(y1);
        if ((tx1 - tx0 + 1) * (ty1 - ty0 + 1) > 300) return; // vista troppo ampia per questa fonte
        int n = 1 << z;
        for (int ty = ty0; ty <= ty1; ty++)
            for (int tx = tx0; tx <= tx1; tx++)
            {
                if (ty < 0 || ty >= n) continue;
                int wx = ((tx % n) + n) % n;
                var bmp = GetTile(src, z, wx, ty);
                if (bmp != null) DrawTile(ctx, bmp, z, tx, ty, new Rect(0, 0, bmp.PixelSize.Width, bmp.PixelSize.Height));
                else
                {
                    var fb = FallbackTile(src, z, wx, ty, out var sub);
                    if (fb != null) DrawTile(ctx, fb, z, tx, ty, sub);
                }
            }
        PruneTiles();
    }

    private void DrawTile(DrawingContext ctx, Bitmap bmp, int z, int tx, int ty, Rect sourceRect)
    {
        var (la0, lo0) = Crs.TileCorner(z, tx, ty);
        var (la1, lo1) = Crs.TileCorner(z, tx + 1, ty);
        var (la2, lo2) = Crs.TileCorner(z, tx, ty + 1);
        var tl = LonLatToScreen(la0, lo0); var tr = LonLatToScreen(la1, lo1); var bl = LonLatToScreen(la2, lo2);
        double w = sourceRect.Width, h = sourceRect.Height;
        // leggera sovrapposizione per evitare righe chiare tra i riquadri
        double ex = 0.6 / Math.Max(1, Math.Abs(tr.X - tl.X)) * w, ey = 0.6 / Math.Max(1, Math.Abs(bl.Y - tl.Y)) * h;
        var m = new Matrix((tr.X - tl.X) / w, (tr.Y - tl.Y) / w, (bl.X - tl.X) / h, (bl.Y - tl.Y) / h, tl.X, tl.Y);
        using (ctx.PushTransform(m))
            ctx.DrawImage(bmp, sourceRect, new Rect(-ex, -ey, w + 2 * ex, h + 2 * ey));
    }

    /// <summary>Mentre il riquadro si carica, usa una porzione ingrandita di quello del livello superiore.</summary>
    private Bitmap? FallbackTile(ImagerySource src, int z, int x, int y, out Rect sub)
    {
        sub = default;
        for (int dz = 1; dz <= 4 && z - dz >= 0; dz++)
        {
            int px = x >> dz, py = y >> dz;
            if (_tiles.TryGetValue(TileKey(src, z - dz, px, py), out var t) && t.Bmp != null)
            {
                int div = 1 << dz;
                double size = t.Bmp.PixelSize.Width / (double)div;
                sub = new Rect((x - (px << dz)) * size, (y - (py << dz)) * size, size, size);
                return t.Bmp;
            }
        }
        return null;
    }

    private static string TileKey(ImagerySource s, int z, int x, int y) => $"{s.Id}/{z}/{x}/{y}";

    private Bitmap? GetTile(ImagerySource src, int z, int x, int y)
    {
        string key = TileKey(src, z, x, y);
        if (_tiles.TryGetValue(key, out var t))
        {
            t.Used = ++_tick;
            return t.Bmp;
        }
        t = new Tile { Loading = true, Used = ++_tick };
        _tiles[key] = t;
        string url = src.TileUrl(z, x, y, EsriKeyProvider());
        bool diskCache = src.Id != "esri"; // le condizioni Esri non consentono archivi locali
        _ = Task.Run(async () =>
        {
            Bitmap? bmp = null;
            try
            {
                var data = diskCache
                    ? await AppServices.Http.GetCachedAsync(url, ".tile", CancellationToken.None)
                    : await AppServices.Http.GetBytesAsync(url, CancellationToken.None, attempts: 2);
                if (!ImageCodec.IsImage(data)) { AppServices.Http.Cache.Remove(url, ".tile"); throw new InvalidDataException("Risposta non valida"); }
                using var ms = new MemoryStream(data);
                bmp = new Bitmap(ms);
            }
            catch { }
            Dispatcher.UIThread.Post(() =>
            {
                t.Loading = false;
                t.Bmp = bmp;
                t.Failed = bmp == null;
                Statistica(src.Id, bmp != null);
                InvalidateVisual();
            });
        });
        return null;
    }

    private void Statistica(string id, bool ok)
    {
        var (o, k) = _statFonti.GetValueOrDefault(id);
        if (ok) o++; else k++;
        _statFonti[id] = (o, k);
        // fonte guasta: molti errori e nessun successo recente
        if (!ok && k >= 6 && o == 0 && FondoScelto == "auto" && _fontiGuaste.Add(id))
        {
            _wmsFondo = null;
            InvalidateVisual();
            _settleTimer.Stop(); _settleTimer.Start();
            NotifyFonte();
        }
    }

    private void PruneTiles()
    {
        if (_tiles.Count <= MaxTiles) return;
        foreach (var kv in _tiles.Where(k => !k.Value.Loading).OrderBy(k => k.Value.Used).Take(_tiles.Count - MaxTiles).ToList())
        {
            _tiles.Remove(kv.Key);
            kv.Value.Bmp?.Dispose();
        }
    }

    /// <summary>Fonte del fondo da usare ora (con la cascata automatica delle foto).</summary>
    public ImagerySource? SorgenteFondo()
    {
        if (FondoScelto is "none" or "impianto") return null; // con la mappa d'impianto il fondo sono gli originali
        if (FondoScelto != "auto")
        {
            var s = ImagerySources.ById(FondoScelto);
            if (s != null && s.RichiedeChiave && string.IsNullOrEmpty(EsriKeyProvider())) return ImagerySources.Agea2012;
            if (s == null) return ImagerySources.Agea2012; // fonte personalizzata rimossa
            return s;
        }
        var (cLat, cLon) = View.CenterLatLon;
        foreach (var s in ImagerySources.Foto)
        {
            if (_fontiGuaste.Contains(s.Id)) continue;
            if (!s.Copre(cLon, cLat)) continue;
            if (s.RichiedeChiave && string.IsNullOrEmpty(EsriKeyProvider())) continue;
            return s;
        }
        return ImagerySources.OpenStreetMap;
    }

    private void NotifyFonte()
    {
        var s = SorgenteFondo();
        string id = s?.Id ?? "none";
        if (id != _fonteAttiva)
        {
            _fonteAttiva = id;
            FondoCambiato?.Invoke(s?.Nome ?? "nessuno");
        }
    }

    private void DrawSelezione(DrawingContext ctx)
    {
        var c = ColoreSelezione;
        var fill = new SolidColorBrush(Color.FromArgb(70, c.R, c.G, c.B));
        var pen = new Pen(new SolidColorBrush(c), 2.5);
        foreach (var f in Selezione) DrawFeature(ctx, f, fill, pen);
        if (Identificata != null)
        {
            var penId = new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0x8C, 0x00)), 2.5) { DashStyle = new DashStyle(new double[] { 3, 2 }, 0) };
            DrawFeature(ctx, Identificata, null, penId);
        }
        // etichette delle particelle selezionate
        var tf = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);
        foreach (var f in Selezione)
        {
            var poly = f.Polygons.OrderByDescending(p => p.Area()).FirstOrDefault();
            if (poly == null) continue;
            var lp = poly.LabelPoint();
            var pt = LonLatToScreen(lp.Y, lp.X);
            var text = new FormattedText(f.Label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 13, Brushes.White);
            var r = new Rect(pt.X - text.Width / 2 - 4, pt.Y - text.Height / 2 - 1, text.Width + 8, text.Height + 2);
            ctx.DrawRectangle(new SolidColorBrush(c), null, r, 3, 3);
            ctx.DrawText(text, new Point(r.X + 4, r.Y + 1));
        }
    }

    private void DrawFeature(DrawingContext ctx, CadFeature f, IBrush? fill, IPen pen)
    {
        var g = new StreamGeometry();
        using (var gc = g.Open())
        {
            gc.SetFillRule(FillRule.EvenOdd);
            foreach (var poly in f.Polygons)
                foreach (var ring in poly.Rings)
                {
                    if (ring.Length < 3) continue;
                    gc.BeginFigure(LonLatToScreen(ring[0].Y, ring[0].X), true);
                    for (int i = 1; i < ring.Length; i++) gc.LineTo(LonLatToScreen(ring[i].Y, ring[i].X));
                    gc.EndFigure(true);
                }
        }
        ctx.DrawGeometry(fill, pen, g);
    }

    // ------------------------------------------------------------------ immagini WMS a vista intera

    private void OnSettled()
    {
        NotifyFonte();
        AggiornaDem();
        ViewSettled?.Invoke();
        _wmsCts?.Cancel();
        _wmsCts = new CancellationTokenSource();
        var ct = _wmsCts.Token;
        double scaling = Scaling;
        int zone = View.Zone;
        var ext = View.Extent;
        int pw = (int)Math.Ceiling(View.Width * scaling), ph = (int)Math.Ceiling(View.Height * scaling);
        double f = Math.Min(1.0, 2048.0 / Math.Max(pw, ph));
        pw = Math.Max(1, (int)(pw * f)); ph = Math.Max(1, (int)(ph * f));

        if (MostraCatasto && ScalaVideo <= 220_000)
        {
            string url = AdeClient.WmsGetMapUrl(AdeClient.LayersVideo, zone, ext, pw, ph);
            _ = LoadWms(url, zone, ext, ct, img => { _catasto = img; }, catasto: true);
        }
        var src = SorgenteFondo();
        if (src is { Kind: SourceKind.Wms })
        {
            string url = WmsFondoUrl(src, zone, ext, pw, ph, out var corners);
            _ = LoadWms(url, zone, ext, ct, img => { _wmsFondo = img; }, catasto: false, corners, src.Id);
        }
    }

    /// <summary>URL WMS del fondo: nel fuso UTM se supportato, altrimenti in lon/lat con angoli approssimati.</summary>
    public static string WmsFondoUrl(ImagerySource src, int zone, BBox ext, int pw, int ph, out (PointD TL, PointD TR, PointD BL)? corners, string format = "image/jpeg")
    {
        string F(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
        int epsg = src.WmsEpsgBase + zone;
        string layer = Uri.EscapeDataString((zone <= 32 ? src.WmsLayer32 : src.WmsLayer33) ?? src.WmsLayer33 ?? src.WmsLayer32 ?? "");
        string sep = !src.Url.Contains('?') ? "?" : src.Url.EndsWith('?') || src.Url.EndsWith('&') ? "" : "&";
        corners = null;
        if (src.ArcGisExport)
        {
            // ArcGIS ImageServer: i fusi 32/33/34 ETRS89 sono sempre accettati
            string fmt = format.Contains("png") ? "png" : "jpg";
            return $"{src.Url}{sep}bbox={F(ext.MinX)},{F(ext.MinY)},{F(ext.MaxX)},{F(ext.MaxY)}&bboxSR={epsg}&imageSR={epsg}&size={pw},{ph}&format={fmt}&f=image";
        }
        if (src.WmsUtmEpsg.Contains(epsg))
            return $"{src.Url}{sep}SERVICE=WMS&VERSION=1.3.0&REQUEST=GetMap&LAYERS={layer}&STYLES=&CRS=EPSG:{epsg}&BBOX={F(ext.MinX)},{F(ext.MinY)},{F(ext.MaxX)},{F(ext.MaxY)}&WIDTH={pw}&HEIGHT={ph}&FORMAT={format}";
        // fuso non supportato: richiesta in coordinate geografiche (asse lat,lon in WMS 1.3.0)
        var (la0, lo0) = Crs.FromUtm(zone, ext.MinX, ext.MaxY);
        var (la1, lo1) = Crs.FromUtm(zone, ext.MaxX, ext.MinY);
        double minLat = Math.Min(la0, la1), maxLat = Math.Max(la0, la1), minLon = Math.Min(lo0, lo1), maxLon = Math.Max(lo0, lo1);
        var tl = Crs.ToUtm(zone, maxLat, minLon); var tr = Crs.ToUtm(zone, maxLat, maxLon); var bl = Crs.ToUtm(zone, minLat, minLon);
        corners = (new PointD(tl.E, tl.N), new PointD(tr.E, tr.N), new PointD(bl.E, bl.N));
        return $"{src.Url}{sep}SERVICE=WMS&VERSION=1.3.0&REQUEST=GetMap&LAYERS={layer}&STYLES=&CRS=EPSG:{src.WmsEpsgGeo}&BBOX={F(minLat)},{F(minLon)},{F(maxLat)},{F(maxLon)}&WIDTH={pw}&HEIGHT={ph}&FORMAT={format}";
    }

    private async Task LoadWms(string url, int zone, BBox ext, CancellationToken ct, Action<PlacedBitmap> set, bool catasto,
        (PointD TL, PointD TR, PointD BL)? corners = null, string? sourceId = null)
    {
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var data = await Task.Run(() => AppServices.Http.GetBytesAsync(url, ct, attempts: 3), ct);
            if (catasto) AppServices.Ade.ReportWms(ImageCodec.IsImage(data), sw.Elapsed);
            if (!ImageCodec.IsImage(data)) throw new InvalidDataException("Il servizio non ha restituito un'immagine");
            if (catasto && CatastoSoloLinee) data = ImageCodec.SoloLinee(data, LineeCatastoRosse, campitura: CampituraFabbricati);
            else if (catasto && RimuoviRiempimento) data = ImageCodec.RemoveDominantFill(data);
            Bitmap bmp;
            using (var ms = new MemoryStream(data)) bmp = new Bitmap(ms);
            if (ct.IsCancellationRequested) { bmp.Dispose(); return; }
            var c = corners ?? (new PointD(ext.MinX, ext.MaxY), new PointD(ext.MaxX, ext.MaxY), new PointD(ext.MinX, ext.MinY));
            var img = new PlacedBitmap { Bitmap = bmp, Zone = zone, TL = c.TL, TR = c.TR, BL = c.BL };
            Dispatcher.UIThread.Post(() =>
            {
                set(img);
                if (sourceId != null) Statistica(sourceId, true);
                InvalidateVisual();
            });
        }
        catch (OperationCanceledException) { }
        catch
        {
            if (catasto) AppServices.Ade.ReportWms(false, TimeSpan.Zero);
            if (sourceId != null)
                Dispatcher.UIThread.Post(() =>
                {
                    // una richiesta WMS fallita vale come più riquadri falliti
                    for (int i = 0; i < 6; i++) Statistica(sourceId, false);
                });
        }
    }

    // ------------------------------------------------------------------ mouse

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetCurrentPoint(this);
        if (p.Properties.IsLeftButtonPressed)
        {
            _dragStart = e.GetPosition(this);
            _lastPos = _dragStart.Value;
            _dragged = false;
            e.Pointer.Capture(this);
        }
        else if (p.Properties.IsRightButtonPressed)
        {
            var pos = e.GetPosition(this);
            var (ge, gn) = View.ToGround(pos.X, pos.Y);
            GroundRightClicked?.Invoke(ge, gn);
        }
        Focus();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);
        if (_dragStart != null)
        {
            double dx = pos.X - _lastPos.X, dy = pos.Y - _lastPos.Y;
            if (!_dragged && Math.Abs(pos.X - _dragStart.Value.X) + Math.Abs(pos.Y - _dragStart.Value.Y) > 4) _dragged = true;
            if (_dragged)
            {
                View.Pan(dx, dy);
                Refresh();
            }
            _lastPos = pos;
        }
        var (ge, gn) = View.ToGround(pos.X, pos.Y);
        PointerGround?.Invoke(ge, gn);
        if (MisuraAttiva)
        {
            _aggancio = Aggancio(pos);
            _osnapCorrente = _aggancio is { Tipo: 2 } ? Osnap(pos, Misura.Count > 0 ? Misura[^1] : null) : null;
            _cursoreMisura = _aggancio is { } a ? new Point(View.ToScreen(a.E, a.N).X, View.ToScreen(a.E, a.N).Y) : pos;
            InvalidateVisual();
        }
        else if (InPresa?.Invoke() == true && AgganciaMappa)
        {
            _osnapCorrente = Osnap(pos);
            InvalidateVisual();
        }
        else if (_osnapCorrente != null) { _osnapCorrente = null; InvalidateVisual(); }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragStart != null && e.InitialPressMouseButton == MouseButton.Left)
        {
            if (!_dragged)
            {
                var pos = e.GetPosition(this);
                var (ge, gn) = View.ToGround(pos.X, pos.Y);
                GroundClicked?.Invoke(ge, gn, e.KeyModifiers.HasFlag(KeyModifiers.Control));
            }
            _dragStart = null;
            e.Pointer.Capture(null);
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        PointerLeft?.Invoke();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var pos = e.GetPosition(this);
        double factor = Math.Pow(1.25, e.Delta.Y);
        View.ZoomAt(factor, pos.X, pos.Y);
        Refresh();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        double step = 80;
        switch (e.Key)
        {
            case Key.Left: View.Pan(step, 0); break;
            case Key.Right: View.Pan(-step, 0); break;
            case Key.Up: View.Pan(0, step); break;
            case Key.Down: View.Pan(0, -step); break;
            case Key.Add: case Key.OemPlus: View.ZoomAt(1.5, View.Width / 2, View.Height / 2); break;
            case Key.Subtract: case Key.OemMinus: View.ZoomAt(1 / 1.5, View.Width / 2, View.Height / 2); break;
            default: return;
        }
        Refresh();
        e.Handled = true;
    }

    public void ZoomBy(double factor)
    {
        View.ZoomAt(factor, View.Width / 2, View.Height / 2);
        Refresh();
    }
}

/// <summary>Originale d'impianto posizionato sulla mappa: tre spigoli (alto a sinistra, alto a destra, basso a sinistra) in gradi.</summary>
public sealed class OiSullaMappa
{
    public required string File { get; init; }
    public required string Nome { get; init; }
    public int W { get; init; }
    public int H { get; init; }
    public (double Lat, double Lon) TL { get; init; }
    public (double Lat, double Lon) TR { get; init; }
    public (double Lat, double Lon) BL { get; init; }
}
