using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace CadastralMap.App.Views;

/// <summary>Miglioria proposta da Claude: profilo altimetrico (una o più serie) con assi, e tabella dei valori.</summary>
public sealed class ProfiloWindow : Window
{
    public ProfiloWindow(string titolo, string nota, List<(string Nome, Color Colore, List<(double D, double? Z)> Punti)> serie)
    {
        Title = titolo;
        Width = 900; Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var grafico = new GraficoProfilo(serie);
        var tabella = new Button { Content = "Tabella dei valori…" };
        tabella.Click += (_, _) =>
        {
            var it = CultureInfo.GetCultureInfo("it-IT");
            var dist = serie.SelectMany(s => s.Punti.Select(p => p.D)).Distinct().OrderBy(x => x).ToList();
            var righe = dist.Select(d => new[] { d.ToString("0.0", it) }.Concat(serie.Select(s => s.Punti.FirstOrDefault(p => Math.Abs(p.D - d) < 1e-6).Z?.ToString("0.00", it) ?? "")).ToArray()).ToList();
            new TabellaWindow(titolo, nota, new[] { "Distanza (m)" }.Concat(serie.Select(s => s.Nome + " (m)")).ToArray(), righe).Show(this);
        };
        var chiudi = new Button { Content = "Chiudi" };
        chiudi.Click += (_, _) => Close();
        var basso = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        basso.Children.Add(tabella); basso.Children.Add(chiudi);
        var testa = new TextBlock { Text = nota, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        var dock = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(testa, Dock.Top); DockPanel.SetDock(basso, Dock.Bottom);
        dock.Children.Add(testa); dock.Children.Add(basso); dock.Children.Add(grafico);
        Content = dock;
    }

    private sealed class GraficoProfilo : Control
    {
        private readonly List<(string Nome, Color Colore, List<(double D, double? Z)> Punti)> _serie;
        public GraficoProfilo(List<(string Nome, Color Colore, List<(double D, double? Z)> Punti)> serie) { _serie = serie; }

        public override void Render(DrawingContext ctx)
        {
            var b = Bounds;
            ctx.FillRectangle(Brushes.White, new Rect(b.Size));
            var tutti = _serie.SelectMany(s => s.Punti).Where(p => p.Z != null).ToList();
            if (tutti.Count < 2) return;
            double dMax = tutti.Max(p => p.D), zMin = tutti.Min(p => p.Z!.Value), zMax = tutti.Max(p => p.Z!.Value);
            if (zMax - zMin < 1) { zMax += 0.5; zMin -= 0.5; }
            double ml = 60, mr = 16, mt = 12, mb = 36;
            double W = b.Width - ml - mr, H = b.Height - mt - mb;
            if (W <= 10 || H <= 10 || dMax <= 0) return;
            Point P(double d, double z) => new(ml + d / dMax * W, mt + (zMax - z) / (zMax - zMin) * H);
            var tf = new Typeface(FontFamily.Default);
            var assi = new Pen(Brushes.Gray, 1);
            var griglia = new Pen(new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xE4)), 1);
            var it = CultureInfo.GetCultureInfo("it-IT");
            double Passo(double campo) { double r = campo / 6, p = Math.Pow(10, Math.Floor(Math.Log10(r))); return r / p < 2 ? p * 2 : r / p < 5 ? p * 5 : p * 10; }
            double pz = Passo(zMax - zMin), pd = Passo(dMax);
            for (double z = Math.Ceiling(zMin / pz) * pz; z <= zMax; z += pz)
            {
                ctx.DrawLine(griglia, P(0, z), P(dMax, z));
                ctx.DrawText(new FormattedText(z.ToString("0.#", it), it, FlowDirection.LeftToRight, tf, 11, Brushes.Black), new Point(4, P(0, z).Y - 7));
            }
            for (double d = 0; d <= dMax + 1e-9; d += pd)
            {
                ctx.DrawLine(griglia, P(d, zMin), P(d, zMax));
                ctx.DrawText(new FormattedText(d.ToString("0.#", it), it, FlowDirection.LeftToRight, tf, 11, Brushes.Black), new Point(P(d, zMin).X - 10, mt + H + 4));
            }
            ctx.DrawText(new FormattedText("distanza (m)", it, FlowDirection.LeftToRight, tf, 11, Brushes.Gray), new Point(ml + W - 70, mt + H + 18));
            ctx.DrawLine(assi, P(0, zMin), P(dMax, zMin)); ctx.DrawLine(assi, P(0, zMin), P(0, zMax));
            double ly = mt + 4;
            foreach (var (nome, col, punti) in _serie)
            {
                var pen = new Pen(new SolidColorBrush(col), 1.8);
                for (int i = 1; i < punti.Count; i++)
                    if (punti[i - 1].Z is double z0 && punti[i].Z is double z1) ctx.DrawLine(pen, P(punti[i - 1].D, z0), P(punti[i].D, z1));
                ctx.DrawLine(pen, new Point(ml + W - 180, ly + 7), new Point(ml + W - 160, ly + 7));
                ctx.DrawText(new FormattedText(nome, it, FlowDirection.LeftToRight, tf, 11, Brushes.Black), new Point(ml + W - 155, ly));
                ly += 16;
            }
        }
    }
}
