using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CadastralMap.Core.Config;
using CadastralMap.Core.Geo;

namespace CadastralMap.App.Views;

/// <summary>
/// Aggancio alle coordinate catastali Cassini-Soldner: punti fiduciali con le coordinate della monografia,
/// presi sulla mappa con un clic (agganciati allo spigolo di particella più vicino).
/// </summary>
internal sealed class CassiniWindow : Window
{
    private static AppSettings S => AppServices.Settings;
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    private readonly MainWindow _main;
    private readonly ComboBox _agganci = new() { Width = 260 };
    private readonly TextBox _nome = new() { Width = 260, Watermark = "Nome (es. Capri – fogli 1-5)" };
    private readonly StackPanel _righe = new() { Spacing = 4 };
    private readonly TextBlock _esito = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private AggancioCassini? _ag;

    public CassiniWindow(MainWindow main)
    {
        _main = main;
        Title = "Coordinate catastali Cassini-Soldner – CADASTRAL-MAP";
        Width = 900; Height = 620; MinWidth = 760; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var p = new StackPanel { Spacing = 8, Margin = new Thickness(16) };
        p.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontSize = 12,
            Text = "Inserisci le coordinate Cassini-Soldner dei punti fiduciali (X e Y come nella monografia), poi per ognuno premi \"Prendi sulla mappa\" e " +
                   "fai clic sul punto: il programma si aggancia allo spigolo di particella più vicino. Con 2 punti l'aggancio è esatto, con 3 o più " +
                   "vengono mostrati gli scarti. Usa punti ben distribuiti attorno alla zona da esportare e scarta quelli \"da non utilizzare\".",
        });

        var cxfRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var bCxf = new Button { Content = "Carica fogli CXF (facoltativo)…" };
        bCxf.Click += async (_, _) => { await CxfImport.ImportaAsync(this, _main); RicaricaElenco(); };
        cxfRow.Children.Add(bCxf);
        cxfRow.Children.Add(new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center, FontSize = 11, TextWrapping = TextWrapping.Wrap, MaxWidth = 560,
            Text = "In alternativa ai punti presi a mano: con il CXF del foglio, scaricato gratis dall'Area riservata dell'Agenzia (\"Consultazione dei fogli di mappa catastale\", sistema catastale), l'aggancio si calcola da solo su tutti gli spigoli.",
        });
        p.Children.Add(cxfRow);

        var origRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var bOrig = new Button { Content = "Da origine catastale…" };
        ToolTip.SetTip(bOrig, "Aggancio calcolato dall'origine Cassini-Soldner del comune (stringa PROJ o WKT), senza punti presi a mano");
        bOrig.Click += async (_, _) => await DaOrigine();
        var bTab = new Button { Content = "Importa tabella origini…" };
        ToolTip.SetTip(bTab, "CSV con codice catastale (es. CodCata) e stringa PROJ o WKT (es. srtext) per molti comuni");
        bTab.Click += async (_, _) => await ImportaTabellaOrigini();
        origRow.Children.Add(bOrig); origRow.Children.Add(bTab);
        origRow.Children.Add(new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center, FontSize = 11, TextWrapping = TextWrapping.Wrap, MaxWidth = 520,
            Text = "Con l'origine catastale del comune l'aggancio si calcola con la proiezione Cassini-Soldner rigorosa; " +
                   "le origini non sono pubblicate dall'Agenzia in un elenco libero, quindi vanno inserite o importate.",
        });
        p.Children.Add(origRow);

        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var nuovo = new Button { Content = "Nuovo aggancio" };
        var elimina = new Button { Content = "Elimina" };
        top.Children.Add(new TextBlock { Text = "Aggancio:", VerticalAlignment = VerticalAlignment.Center });
        top.Children.Add(_agganci); top.Children.Add(nuovo); top.Children.Add(elimina);
        top.Children.Add(new TextBlock { Text = "Nome:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) });
        top.Children.Add(_nome);
        p.Children.Add(top);

        var head = Riga("Punto", "X catastale (Nord)", "Y catastale (Est)", "Sulla mappa", "Scarto", bold: true);
        p.Children.Add(head);
        p.Children.Add(new ScrollViewer { Content = _righe, MaxHeight = 300 });

        var bottom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var add = new Button { Content = "Aggiungi punto" };
        var calc = new Button { Content = "Calcola" };
        calc.Classes.Add("accent");
        var daTaf = new Button { Content = "Coordinate dalla TAF" };
        ToolTip.SetTip(daTaf, "Scrive X e Y dei punti chiamati come nella monografia (es. PF12/0040) prendendoli dalla Tabella Attuale dei punti Fiduciali dell'Agenzia.");
        daTaf.Click += async (_, _) => await CoordinateDaTaf();
        bottom.Children.Add(add); bottom.Children.Add(daTaf); bottom.Children.Add(calc);
        p.Children.Add(bottom);
        p.Children.Add(_esito);

        var close = new Button { Content = "Chiudi", MinWidth = 100, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();
        p.Children.Add(close);
        Content = new ScrollViewer { Content = p };

        nuovo.Click += (_, _) =>
        {
            int n = S.AgganciCassini.Count + 1;
            var ag = new AggancioCassini { Nome = $"Aggancio {n}", CodiceComune = main.ComuneCorrente };
            S.AgganciCassini.Add(ag);
            S.AggancioAttivo = ag.Nome;
            S.Save();
            RicaricaElenco();
        };
        elimina.Click += async (_, _) =>
        {
            if (_ag == null) return;
            if (!await Dialogs.Confirm(this, "Elimina aggancio", $"Eliminare l'aggancio «{_ag.Nome}» con i suoi punti?", "Elimina", "Annulla")) return;
            S.AgganciCassini.Remove(_ag);
            S.AggancioAttivo = S.AgganciCassini.FirstOrDefault()?.Nome;
            S.Save();
            RicaricaElenco();
        };
        _agganci.SelectionChanged += (_, _) =>
        {
            if (_agganci.SelectedIndex < 0 || _agganci.SelectedIndex >= S.AgganciCassini.Count) return;
            _ag = S.AgganciCassini[_agganci.SelectedIndex];
            S.AggancioAttivo = _ag.Nome;
            _nome.Text = _ag.Nome;
            RicaricaRighe();
        };
        _nome.LostFocus += (_, _) =>
        {
            if (_ag == null || string.IsNullOrWhiteSpace(_nome.Text) || _nome.Text == _ag.Nome) return;
            string nn = _nome.Text.Trim();
            if (S.AgganciCassini.Any(a => a != _ag && a.Nome == nn)) { _nome.Text = _ag.Nome; return; }
            _ag.Nome = nn; S.AggancioAttivo = nn; S.Save();
            int i = _agganci.SelectedIndex; RicaricaElenco(); _agganci.SelectedIndex = i;
        };
        add.Click += (_, _) =>
        {
            if (_ag == null)
            {
                var ag = new AggancioCassini { Nome = $"Aggancio {S.AgganciCassini.Count + 1}", CodiceComune = main.ComuneCorrente };
                S.AgganciCassini.Add(ag); S.AggancioAttivo = ag.Nome; RicaricaElenco();
            }
            if (_ag == null) return;
            _ag.Punti.Add(new PuntoAggancio { Nome = $"PF{_ag.Punti.Count + 1:00}" });
            S.Save();
            RicaricaRighe();
        };
        calc.Click += (_, _) => { S.Save(); Calcola(); };
        Closing += (_, _) => { _main.AnnullaCattura(); S.Save(); };

        if (S.AgganciCassini.Count == 0)
        {
            var ag = new AggancioCassini { Nome = "Aggancio 1", CodiceComune = main.ComuneCorrente };
            S.AgganciCassini.Add(ag);
            S.AggancioAttivo = ag.Nome;
        }
        RicaricaElenco();
    }

    /// <summary>Crea un aggancio dall'origine Cassini-Soldner del comune in uso (stringa PROJ o WKT).</summary>
    private async Task DaOrigine()
    {
        string? com = _main.ComuneCorrente;
        if (com == null) { await Dialogs.Info(this, "Origine catastale", "Scegli prima un comune nella ricerca."); return; }
        var comune = AppServices.Comuni.ByCode(com);
        S.OriginiCassini.TryGetValue(com, out var esistente);
        var testo = await Dialogs.Input(this, "Origine catastale",
            $"Origine Cassini-Soldner di {comune?.Nome ?? com}: stringa PROJ (es. +proj=cass +lat_0=… +lon_0=… +x_0=… +y_0=… +ellps=bessel +towgs84=…) " +
            "oppure WKT. Senza +towgs84 la precisione è di qualche metro.", esistente ?? "", multiriga: true);
        if (string.IsNullOrWhiteSpace(testo)) return;
        try
        {
            var o = OrigineCassini.Leggi(testo);
            var area = comune?.Ingombro ?? throw new InvalidOperationException("Ingombro del comune non disponibile.");
            int zona = Crs.UtmZoneFor((area.MinX + area.MaxX) / 2);
            string nome = $"Origine {comune?.Nome ?? com}";
            var ag = o.Aggancio(nome, com, area, zona);
            S.OriginiCassini[com] = testo.Trim();
            S.AgganciCassini.RemoveAll(a => a.Nome == nome);
            S.AgganciCassini.Add(ag); S.AggancioAttivo = nome; S.Save();
            RicaricaElenco();
            _main.AggiornaCassini();
            await Dialogs.Info(this, "Origine catastale", $"Aggancio \"{nome}\" creato: {ag.Fonte}.");
        }
        catch (Exception ex) { await Dialogs.Info(this, "Origine catastale", "Origine non valida: " + ex.Message); }
    }

    /// <summary>Importa una tabella CSV di origini comunali (codice catastale + stringa PROJ o WKT).</summary>
    private async Task ImportaTabellaOrigini()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Tabella delle origini Cassini-Soldner (CSV)",
            FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("CSV") { Patterns = new[] { "*.csv", "*.txt" } } },
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path == null) return;
        try
        {
            var t = CadastralMap.Core.Geo.TabellaOrigini.Leggi(await File.ReadAllTextAsync(path));
            int valide = 0; var errate = new List<string>();
            foreach (var (k, v) in t)
            {
                try { OrigineCassini.Leggi(v); S.OriginiCassini[k] = v; valide++; }
                catch { errate.Add(k); }
            }
            S.Save();
            _main.AggiornaCassini();
            await Dialogs.Info(this, "Tabella delle origini", $"Origini importate: {valide}." +
                (errate.Count > 0 ? $"\nNon valide: {string.Join(", ", errate.Take(20))}{(errate.Count > 20 ? "…" : "")}." : "") +
                "\n\nPer i comuni senza CXF né punti fiduciali, originali d'impianto e fiduciali TAF si posizionano ora dall'origine.");
        }
        catch (Exception ex) { await Dialogs.Info(this, "Tabella delle origini", ex.Message); }
    }

    /// <summary>Riempie X e Y dei punti dell'aggancio con le coordinate catastali della TAF (per nome PFnn/FFFA).</summary>
    private async Task CoordinateDaTaf()
    {
        if (_ag == null) return;
        string? com = _ag.CodiceComune ?? _main.ComuneCorrente;
        if (com == null) { await Dialogs.Info(this, "Coordinate dalla TAF", "L'aggancio non è legato a un comune: scegli prima un comune nella ricerca."); return; }
        var punti = TafService.Punti(com);
        if (punti.Count == 0)
        {
            await Dialogs.Info(this, "Coordinate dalla TAF", "La TAF di questo comune non è ancora sul computer: scaricala con \"Punti fiduciali TAF (Agenzia)…\" nel riquadro dell'esportazione DXF.");
            return;
        }
        int fatti = 0; var mancanti = new List<string>(); var nonCs = new List<string>();
        foreach (var pt in _ag.Punti)
        {
            var m = System.Text.RegularExpressions.Regex.Match(pt.Nome, @"PF\s*0*(\d+)\s*/\s*0*(\d+?)([0-9A-Z])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success) { mancanti.Add(pt.Nome); continue; }
            int num = int.Parse(m.Groups[1].Value), fg = int.Parse(m.Groups[2].Value);
            string all = m.Groups[3].Value.ToUpperInvariant() == "0" ? "" : m.Groups[3].Value.ToUpperInvariant();
            var t = punti.FirstOrDefault(p => p.Numero == num && p.Foglio == fg && string.Equals(p.Allegato, all, StringComparison.OrdinalIgnoreCase));
            if (t == null) { mancanti.Add(pt.Nome); continue; }
            if (t.Sistema != CadastralMap.Core.Catasto.SistemaTaf.CassiniSoldner) { nonCs.Add($"{pt.Nome} ({t.DescrizioneSistema})"); continue; }
            pt.CsX = t.Nord; pt.CsY = t.Est; fatti++;
        }
        S.Save();
        RicaricaRighe();
        var msg = $"Coordinate scritte per {fatti} punti.";
        if (nonCs.Count > 0) msg += "\n\nNella TAF non sono in coordinate catastali: " + string.Join(", ", nonCs) + ".";
        if (mancanti.Count > 0) msg += "\n\nNon trovati nella TAF (il nome deve essere come PF12/0040): " + string.Join(", ", mancanti) + ".";
        await Dialogs.Info(this, "Coordinate dalla TAF", msg);
    }

    private void RicaricaElenco()
    {
        _agganci.Items.Clear();
        foreach (var a in S.AgganciCassini) _agganci.Items.Add(a.Nome);
        int i = S.AgganciCassini.FindIndex(a => a.Nome == S.AggancioAttivo);
        _agganci.SelectedIndex = S.AgganciCassini.Count == 0 ? -1 : Math.Max(0, i);
        if (S.AgganciCassini.Count == 0) { _ag = null; _nome.Text = ""; RicaricaRighe(); }
    }

    private static Grid Riga(string a, string b, string c, string d, string e, bool bold = false)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("110,150,150,*,90,60"), ColumnSpacing = 6 };
        string[] t = { a, b, c, d, e };
        for (int i = 0; i < t.Length; i++)
        {
            var tb = new TextBlock { Text = t[i], FontSize = 12, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(tb, i); g.Children.Add(tb);
        }
        return g;
    }

    private static double? Num(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim().Replace(" ", "");
        // la monografia può usare sia il punto sia la virgola come separatore decimale
        if (s.Count(ch => ch == ',') == 1 && !s.Contains('.')) s = s.Replace(',', '.');
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private void RicaricaRighe(Helmert2D? h = null)
    {
        _righe.Children.Clear();
        if (_ag == null) return;
        if (_ag.Fissi != null)
        {
            var hf = _ag.Calcola((int)_ag.Fissi[4]);
            _righe.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, FontSize = 12,
                Text = $"Aggancio automatico da {_ag.Fonte}." + (hf != null ? $" Rotazione {hf.RotazioneGradi.ToString("0.0000", It)}°, scala {((hf.Scala - 1) * 1e6).ToString("+0;-0", It)} ppm." : "") +
                       " È già pronto: nell'esportazione DXF scegli l'origine \"Cassini-Soldner catastale\". Per aggiornarlo ricarica il CXF del foglio.",
            });
            _esito.Text = "";
            return;
        }
        var usati = _ag.Punti.Where(q => q.Usa && q.Completo).ToList();
        foreach (var pt in _ag.Punti.ToList())
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("110,150,150,*,90,60"), ColumnSpacing = 6 };
            var nome = new TextBox { Text = pt.Nome, FontSize = 12 };
            var x = new TextBox { Text = pt.CsX != 0 ? pt.CsX.ToString("0.000", CultureInfo.InvariantCulture) : "", FontSize = 12, Watermark = "es. 4714.600" };
            var y = new TextBox { Text = pt.CsY != 0 ? pt.CsY.ToString("0.000", CultureInfo.InvariantCulture) : "", FontSize = 12, Watermark = "es. 4008.010" };
            nome.LostFocus += (_, _) => { pt.Nome = nome.Text ?? ""; };
            x.LostFocus += (_, _) => { if (Num(x.Text) is double v) pt.CsX = v; };
            y.LostFocus += (_, _) => { if (Num(y.Text) is double v) pt.CsY = v; };

            var mappa = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            var prendi = new Button { Content = pt.Completo ? "Riprendi" : "Prendi sulla mappa", FontSize = 12, Padding = new Thickness(8, 2) };
            var info = new TextBlock { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0x5B, 0x66)) };
            if (pt.Completo)
            {
                var (e, n) = pt.Utm(Crs.UtmZoneFor(pt.Lon!.Value));
                info.Text = $"E {e.ToString("N2", It)}  N {n.ToString("N2", It)}";
            }
            else info.Text = "—";
            prendi.Click += (_, _) =>
            {
                info.Text = "Fai clic sul punto nella mappa…";
                _main.CatturaPunto((lat, lon, nota) =>
                {
                    pt.Lat = lat; pt.Lon = lon; pt.Note = nota;
                    S.Save();
                    RicaricaRighe();
                    if (_ag.Punti.Count(q => q.Usa && q.Completo) >= 2) Calcola();
                }, t => info.Text = t);
                _main.Activate();
            };
            mappa.Children.Add(prendi); mappa.Children.Add(info);

            int idx = usati.IndexOf(pt);
            string scarto = h != null && idx >= 0 && idx < h.Scarti.Count ? $"{h.Scarti[idx]:0.00} m" : "";
            var sc = new TextBlock { Text = scarto, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                Foreground = h != null && idx >= 0 && idx < h.Scarti.Count && h.Scarti[idx] > 1.5 ? Brushes.Firebrick : Brushes.Black };
            var usa = new CheckBox { IsChecked = pt.Usa, Content = "usa" };
            usa.IsCheckedChanged += (_, _) => { pt.Usa = usa.IsChecked == true; S.Save(); };
            var del = new Button { Content = "✕", FontSize = 11, Padding = new Thickness(6, 1) };
            del.Click += (_, _) => { _ag.Punti.Remove(pt); S.Save(); RicaricaRighe(); };
            var ult = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            ult.Children.Add(usa); ult.Children.Add(del);

            Grid.SetColumn(x, 1); Grid.SetColumn(y, 2); Grid.SetColumn(mappa, 3); Grid.SetColumn(sc, 4); Grid.SetColumn(ult, 5);
            g.Children.Add(nome); g.Children.Add(x); g.Children.Add(y); g.Children.Add(mappa); g.Children.Add(sc); g.Children.Add(ult);
            _righe.Children.Add(g);
        }
    }

    private void Calcola()
    {
        if (_ag == null) return;
        var pts = _ag.Punti.Where(q => q.Usa && q.Completo).ToList();
        if (pts.Count < 2) { _esito.Text = "Servono almeno 2 punti con le coordinate catastali e la posizione sulla mappa."; RicaricaRighe(); return; }
        int zona = Crs.UtmZoneFor(pts[0].Lon!.Value);
        var h = _ag.Calcola(zona);
        if (h == null) { _esito.Text = "I punti coincidono: scegline di più distanti."; RicaricaRighe(); return; }
        double ppm = (h.Scala - 1) * 1e6;
        string t = $"Aggancio calcolato su {h.NumeroPunti} punti. Rotazione {h.RotazioneGradi.ToString("0.0000", It)}°, " +
                   $"scala {h.Scala.ToString("0.000000", It)} ({ppm.ToString("+0;-0", It)} ppm).";
        if (h.NumeroPunti >= 3)
            t += $" Scarto quadratico medio {h.ScartoQuadraticoMedio.ToString("0.00", It)} m, massimo {h.Scarti.Max().ToString("0.00", It)} m.";
        else t += " Con 2 punti non ci sono controlli: aggiungine un terzo per verificare l'aggancio.";
        if (Math.Abs(ppm) > 3000) t += "\n⚠ La scala è molto lontana da 1: controlla di aver scritto X e Y nell'ordine giusto e di aver preso i punti giusti.";
        if (h.NumeroPunti >= 3 && h.Scarti.Max() > 1.5) t += "\n⚠ Uno o più punti hanno scarti alti (in rosso): ricontrolla il punto o escludilo togliendo \"usa\".";
        t += "\nPer usarlo, nell'esportazione DXF scegli l'origine \"Cassini-Soldner catastale\".";
        _esito.Text = t;
        RicaricaRighe(h);
        _main.AggiornaCassini();
    }
}
