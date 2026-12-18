using Avalonia.Platform.Storage;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CadastralMap.App.Export;
using CadastralMap.App.Map;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Geo;

namespace CadastralMap.App.Views;

// Scheda rapida della particella cliccata: superficie e perimetro della particella e dei corpi di fabbrica.
public sealed partial class MainWindow
{
    private Border? _infoParticella;
    private readonly TextBlock _infoTesto = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 };
    private int _infoGiro;
    private double _areaGrafica;

    /// <summary>Superficie di visura (dal PDF o scritta a mano) a confronto con la superficie grafica della particella.</summary>
    private async Task ConfrontaVisura()
    {
        if (_areaGrafica <= 0) return;
        var it = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
        double? sv = null; string come = "scritta a mano";
        var f = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "PDF della visura (Annulla per scrivere la superficie a mano)",
            FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Visura PDF") { Patterns = new[] { "*.pdf", "*.PDF" } } },
        });
        if (f.Count > 0 && f[0].TryGetLocalPath() is { } path)
        {
            try
            {
                var r = CadastralMap.Core.Catasto.VisuraPdf.Superficie(CadastralMap.Core.Catasto.VisuraPdf.EstraiTesto(await File.ReadAllBytesAsync(path)));
                if (r != null) { sv = r.Value.M2; come = r.Value.Come + " – " + Path.GetFileName(path); }
            }
            catch (Exception ex) { CrashLog.Write(ex); }
        }
        string iniz = sv?.ToString("0", it) ?? "";
        var testo = await Dialogs.Input(this, "Superficie di visura",
            sv != null ? $"Superficie letta dalla visura ({come}). Controllala e correggila se serve (m²):" : "Non ho trovato la superficie nel PDF (o non l'hai scelto). Scrivila in m² (per i terreni: 1025 per 10 are 25 ca):", iniz);
        if (string.IsNullOrWhiteSpace(testo) || !double.TryParse(testo.Replace("m²", "").Replace("mq", "").Trim(), System.Globalization.NumberStyles.Number, it, out var v) || v <= 0) return;
        if (sv == null || Math.Abs(v - sv.Value) > 0.5) come = "scritta a mano";
        double diff = _areaGrafica - v, perc = diff / v * 100;
        _infoTesto.Text = (_infoTesto.Text ?? "").Split("\nVisura:")[0]
            + $"\nVisura: {Math.Round(v).ToString("N0", it)} m² ({come})\nGrafica − visura: {Math.Round(diff).ToString("+#,##0;-#,##0;0", it)} m² ({perc.ToString("+0.0;-0.0;0.0", it)}%)";
    }

    private Border CreaInfoParticella()
    {
        var copia = new Button { Content = "Copia", FontSize = 11, Padding = new Thickness(6, 1) };
        copia.Click += async (_, _) => { var cb = TopLevel.GetTopLevel(this)?.Clipboard; if (cb != null) await cb.SetTextAsync(_infoTesto.Text ?? ""); };
        var visura = new Button { Content = "Confronta con la visura…", FontSize = 11, Padding = new Thickness(6, 1) };
        ToolTip.SetTip(visura, "Legge la superficie dal PDF della visura (o la scrivi tu) e la confronta con quella grafica");
        visura.Click += async (_, _) => await ConfrontaVisura();
        var chiudi = new Button { Content = "✕", FontSize = 11, Padding = new Thickness(6, 1) };
        chiudi.Click += (_, _) => { if (_infoParticella != null) _infoParticella.IsVisible = false; _map.Evidenze.Remove("corpi"); _map.InvalidateVisual(); };
        var pulsanti = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        pulsanti.Children.Add(visura); pulsanti.Children.Add(copia); pulsanti.Children.Add(chiudi);
        var sp = new StackPanel { Spacing = 4 };
        sp.Children.Add(pulsanti);
        sp.Children.Add(_infoTesto);
        return new Border
        {
            Child = sp,
            Background = new SolidColorBrush(Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 6), Margin = new Thickness(60, 12, 12, 40),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            IsVisible = false,
        };
    }

    /// <summary>Mostra superficie e perimetro della particella e dei corpi di fabbrica (dal CXF se c'è, altrimenti stimati dalla mappa WMS).</summary>
    private async Task MostraDatiParticella(CadFeature p)
    {
        if (_infoParticella == null)
        {
            _infoParticella = CreaInfoParticella();
            _mapLayer.Children.Add(_infoParticella);
        }
        int giro = ++_infoGiro;
        int zona = _map.View.Zone;
        var poligoni = ExportService.ToUtm(p, zona);
        if (poligoni.Count == 0) return;
        var bb = poligoni.Select(q => q.Bounds).Aggregate((a, b) => a.Union(b));
        // distanze e superfici sul terreno: tolgo il fattore di scala UTM
        double k = MapControl.ScalaUtm(bb.Center.X);
        double areaP = 0, perP = 0;
        foreach (var poly in poligoni) { var (a, pe) = CorpiFabbricati.Misura(poly.Rings); areaP += a; perP += pe; }
        areaP /= k * k; perP /= k;
        _areaGrafica = areaP;
        string intest = $"Particella {p.Label} – foglio {p.Ref?.FoglioLabel}\nSuperficie {M2(areaP)} · perimetro {M(perP)}";
        _infoTesto.Text = intest + "\nCostruito: calcolo in corso…";
        _infoParticella.IsVisible = true;

        List<CorpiFabbricati.Corpo>? corpi = null; string fonte = "";
        // 1) CXF caricato dello stesso foglio: bordi vettoriali dei fabbricati con il baricentro nella particella
        var cxf = _cxfGeo.Where(g => p.Ref != null && string.Equals(g.Comune, p.Ref.CodiceComune, StringComparison.OrdinalIgnoreCase) && g.Foglio == p.Ref.Foglio).ToList();
        if (cxf.Count > 0)
        {
            corpi = new();
            foreach (var f in cxf.SelectMany(g => g.Fabbricati))
            {
                var anelli = f.Select(r => r.Select(q => { var (e, n) = Crs.ToUtm(zona, q.Y, q.X); return new PointD(e, n); }).ToArray()).ToList();
                if (anelli.Count == 0) continue;
                var lp = new Polygon(anelli).LabelPoint();
                if (!poligoni.Any(pl => pl.Contains(lp.X, lp.Y))) continue;
                var (a, pe) = CorpiFabbricati.Misura(anelli);
                corpi.Add(new CorpiFabbricati.Corpo(a / (k * k), pe / k, anelli[0]));
            }
            corpi = corpi.OrderByDescending(c => c.Area).ToList();
            fonte = "dal CXF";
        }
        else
        {
            // 2) immagine dei fabbricati dal WMS, ritagliata sulla particella: stima
            try
            {
                var ext = bb.Expand(2);
                double mpp = Math.Max(0.05, Math.Max(ext.Width, ext.Height) / 2000);
                int w = Math.Clamp((int)Math.Ceiling(ext.Width / mpp), 1, 2048), h = Math.Clamp((int)Math.Ceiling(ext.Height / mpp), 1, 2048);
                var url = AdeClient.WmsGetMapUrl("fabbricati", zona, ext, w, h);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var png = await AppServices.Http.GetCachedAsync(url, "png", cts.Token);
                double sx = ext.Width / w, sy = ext.Height / h;
                PointD Angolo(double c, double r) => new(ext.MinX + c * sx, ext.MaxY - r * sy);
                corpi = await Task.Run(() =>
                {
                    using var codec = SkiaSharp.SKCodec.Create(new MemoryStream(png)) ?? throw new InvalidDataException("Immagine dei fabbricati non leggibile");
                    var info = new SkiaSharp.SKImageInfo(codec.Info.Width, codec.Info.Height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
                    using var bmp = new SkiaSharp.SKBitmap(info);
                    codec.GetPixels(info, bmp.GetPixels());
                    var px = bmp.Bytes;
                    int iw = info.Width, ih = info.Height;
                    var maschera = new bool[iw * ih];
                    for (int r = 0; r < ih; r++)
                        for (int c = 0; c < iw; c++)
                        {
                            if (px[4 * (r * iw + c) + 3] < 128) continue;
                            var cen = Angolo(c + 0.5, r + 0.5);
                            if (poligoni.Any(pl => pl.Contains(cen.X, cen.Y))) maschera[r * iw + c] = true;
                        }
                    return CorpiFabbricati.DaMaschera(maschera, iw, ih, Angolo, (int)Math.Ceiling(0.5 / (sx * sy)))
                        .Select(c => new CorpiFabbricati.Corpo(c.Area / (k * k), c.Perimetro / k, c.Contorno)).ToList();
                });
                fonte = "stima dalla mappa dell'Agenzia";
            }
            catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or OperationCanceledException or InvalidDataException or IOException)
            {
                corpi = null; fonte = ex.Message;
            }
        }
        if (giro != _infoGiro) return; // nel frattempo è stata cliccata un'altra particella

        var sb = new StringBuilder(intest);
        if (corpi == null) sb.Append("\nCostruito: non disponibile (").Append(fonte).Append(')');
        else if (corpi.Count == 0) sb.Append("\nCostruito: nessun fabbricato (").Append(fonte).Append(')');
        else
        {
            sb.Append($"\nCostruito ({fonte}): {corpi.Count} {(corpi.Count == 1 ? "corpo" : "corpi")}, superficie {M2(corpi.Sum(c => c.Area))}");
            for (int i = 0; i < corpi.Count; i++)
                sb.Append($"\n  • corpo {i + 1}: {M2(corpi[i].Area)} · perimetro {M(corpi[i].Perimetro)}");
            if (fonte.StartsWith("stima", StringComparison.Ordinal))
                sb.Append("\n  (superficie dai pixel, cortili esclusi; perimetro esterno; precisione di qualche decimetro: per i valori esatti carica il CXF del foglio)");
            var viola = Color.FromRgb(0x80, 0x20, 0xC0);
            _map.Evidenze["corpi"] = corpi.Select(c => new MapControl.LineaEvidenza(c.Contorno.Select(q => Crs.FromUtm(zona, q.X, q.Y)).ToList(), viola, 1.6, true, true)).ToList();
            _map.InvalidateVisual();
        }
        sb.Append("\nValori dal disegno della mappa catastale, non da un rilievo.");
        _infoTesto.Text = sb.ToString();
    }

    /// <summary>Superfici come in visura: al metro quadro intero.</summary>
    private static string M2(double v) => Math.Round(v).ToString("N0", It) + " m²";
    private static string M(double v) => v.ToString("N2", It) + " m";
}
