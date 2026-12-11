using Avalonia.Controls;
using CadastralMap.Core.Geo;

namespace CadastralMap.App.Views;

// Osnap: modi e fonti di aggancio, menu del clic destro e tasto F3.
public partial class MainWindow
{
    /// <summary>Applica alla mappa modi e fonti dell'osnap scelti.</summary>
    private void ApplicaOsnap()
    {
        _map.ModiOsnap = (ModoOsnap)S.OsnapModi;
        _map.FontiOsnap = (FonteOsnap)S.OsnapFonti;
        if (_map.MisuraAttiva) _map.AgganciaMappa = S.AgganciaMappa;
        _map.InvalidateVisual();
    }

    /// <summary>F3: accende o spegne l'osnap (durante appoggi e prese di punti resta comunque attivo).</summary>
    private void CambiaOsnap()
    {
        S.AgganciaMappa = !S.AgganciaMappa; S.Save();
        ApplicaOsnap();
        if (S.AgganciaMappa) _ = AggiornaVerticiAggancio(true);
        _searchStatus.Text = S.AgganciaMappa ? "Osnap attivo (F3 per spegnerlo): vertici, punti medi, intersezioni e linee della mappa, dei CXF e del rilievo." : "Osnap spento (F3 per riaccenderlo).";
    }

    private MenuItem MenuOsnap()
    {
        var radice = new MenuItem { Header = "Osnap (aggancio ai punti) – F3" };
        var att = new MenuItem { Header = "Osnap attivo nelle misure", ToggleType = MenuItemToggleType.CheckBox, IsChecked = S.AgganciaMappa };
        att.Click += (_, _) => CambiaOsnap();
        var voci = new List<object> { att, new Separator() };
        foreach (var (m, t) in new[] { (ModoOsnap.Vertice, "Vertici (spigoli)"), (ModoOsnap.PuntoMedio, "Punti medi"), (ModoOsnap.Intersezione, "Intersezioni"),
                                       (ModoOsnap.Perpendicolare, "Perpendicolare dal punto precedente"), (ModoOsnap.Vicino, "Sulla linea (punto più vicino)"), (ModoOsnap.Fiduciale, "Punti fiduciali") })
        {
            var mi = new MenuItem { Header = t, ToggleType = MenuItemToggleType.CheckBox, IsChecked = ((ModoOsnap)S.OsnapModi).HasFlag(m) };
            mi.Click += (_, _) => { S.OsnapModi ^= (int)m; S.Save(); ApplicaOsnap(); };
            voci.Add(mi);
        }
        voci.Add(new Separator());
        foreach (var (f, t) in new[] { (FonteOsnap.Mappa, "Sulla mappa dell'Agenzia (WMS)"), (FonteOsnap.Cxf, "Sui CXF caricati"), (FonteOsnap.Rilievo, "Sul rilievo DXF") })
        {
            var mi = new MenuItem { Header = t, ToggleType = MenuItemToggleType.CheckBox, IsChecked = ((FonteOsnap)S.OsnapFonti).HasFlag(f) };
            mi.Click += (_, _) => { S.OsnapFonti ^= (int)f; S.Save(); ApplicaOsnap(); };
            voci.Add(mi);
        }
        radice.ItemsSource = voci;
        return radice;
    }
}
