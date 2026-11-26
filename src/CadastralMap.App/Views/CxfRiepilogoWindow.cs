using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CadastralMap.Core.Catasto;

namespace CadastralMap.App.Views;

/// <summary>
/// Riepilogo dei fogli CXF analizzati (anche tutti i fogli di uno zip): per ognuno cosa si ottiene,
/// con la scelta di quali usare nella visualizzazione e nel DXF.
/// </summary>
internal sealed class CxfRiepilogoWindow : Window
{
    public sealed record Voce(CxfFoglio Cxf, CxfEsito? Esito, Comune? Comune, int Foglio, string Testo, bool Utilizzabile);

    public CxfRiepilogoWindow(List<Voce> voci)
    {
        Title = "Fogli CXF – cosa si ottiene";
        Width = 820; Height = 640; MinWidth = 640; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        int usabili = voci.Count(v => v.Utilizzabile);
        int pf = voci.Where(v => v.Utilizzabile).Sum(v => v.Esito!.Fiduciali.Count);
        int cs = voci.Count(v => v.Utilizzabile && v.Esito!.Aggancio != null);
        var head = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(16, 14, 16, 6),
            Text = $"Fogli analizzati: {voci.Count}, utilizzabili {usabili}. In totale {pf} punti fiduciali" +
                   (cs > 0 ? $" e coordinate catastali automatiche per {cs} fogli." : ".") +
                   "\nScegli quali fogli usare nella visualizzazione (fiduciali e geometria del foglio) e nel DXF. Apri un foglio per i dettagli.",
        };

        var list = new StackPanel { Spacing = 6, Margin = new Thickness(16, 4, 16, 8) };
        var checks = new List<(CheckBox Cb, Voce V)>();
        foreach (var v in voci)
        {
            string[] righe = v.Testo.Split('\n');
            var cb = new CheckBox { IsChecked = v.Utilizzabile, IsEnabled = v.Utilizzabile, VerticalAlignment = VerticalAlignment.Top };
            string sintesi = v.Esito == null ? "" :
                $"{v.Esito.ParticelleCxf} particelle, {v.Esito.Fiduciali.Count} fiduciali" +
                (v.Esito.Aggancio != null ? $", coordinate catastali (scarto {(v.Esito.ScartoMedio * 100):0.#} cm)" : "") +
                (v.Esito.SpostamentoMediano is double d ? $", scostamento dalla mappa online {d:0.00} m" : "") +
                (v.Esito.SoloCxf.Count + v.Esito.SoloOnline.Count > 0 ? $", {v.Esito.SoloCxf.Count + v.Esito.SoloOnline.Count} particelle diverse" : "");
            var exp = new Expander
            {
                Header = new TextBlock { Text = righe[0] + (sintesi.Length > 0 ? "  ·  " + sintesi : ""), TextWrapping = TextWrapping.Wrap, FontSize = 12 },
                Content = new TextBlock { Text = string.Join("\n", righe.Skip(1)), TextWrapping = TextWrapping.Wrap, FontSize = 12 },
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var row = new DockPanel();
            DockPanel.SetDock(cb, Dock.Left);
            row.Children.Add(cb); row.Children.Add(exp);
            list.Children.Add(row);
            checks.Add((cb, v));
        }

        var tutti = new Button { Content = "Seleziona tutti" };
        tutti.Click += (_, _) => { foreach (var (cb, v) in checks) if (v.Utilizzabile) cb.IsChecked = true; };
        var nessuno = new Button { Content = "Nessuno" };
        nessuno.Click += (_, _) => { foreach (var (cb, _) in checks) cb.IsChecked = false; };
        var usa = new Button { Content = "Usa i selezionati", MinWidth = 140 };
        usa.Classes.Add("accent");
        usa.Click += (_, _) => Close(checks.Where(c => c.Cb.IsChecked == true).Select(c => c.V.Cxf.NomeMappa).ToHashSet());
        var annulla = new Button { Content = "Non usare", MinWidth = 100 };
        annulla.Click += (_, _) => Close(new HashSet<string>());

        var bottom = new DockPanel { Margin = new Thickness(16, 8, 16, 14) };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        left.Children.Add(tutti); left.Children.Add(nessuno);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        right.Children.Add(annulla); right.Children.Add(usa);
        DockPanel.SetDock(left, Dock.Left);
        bottom.Children.Add(left); bottom.Children.Add(right);

        var root = new DockPanel();
        DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(head); root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer { Content = list });
        Content = root;
    }
}
