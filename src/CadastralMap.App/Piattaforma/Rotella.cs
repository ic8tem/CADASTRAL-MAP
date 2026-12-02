using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace CadastralMap.App;

/// <summary>
/// La rotella cambia tendine e caselle numeriche solo dopo un clic sul campo: scorrendo una pagina non si cambia
/// niente per sbaglio (la pagina continua a scorrere). La mappa tiene la rotella per lo zoom.
/// </summary>
internal static class Rotella
{
    public static void SoloDopoClic()
    {
        InputElement.PointerWheelChangedEvent.AddClassHandler<ComboBox>(Gestisci, RoutingStrategies.Tunnel);
        InputElement.PointerWheelChangedEvent.AddClassHandler<NumericUpDown>(Gestisci, RoutingStrategies.Tunnel);
    }

    private static void Gestisci(Control c, PointerWheelEventArgs e)
    {
        if (c.IsKeyboardFocusWithin) return;
        if (c is ComboBox cb && cb.IsDropDownOpen) return;
        e.Handled = true;
        var sv = c.FindAncestorOfType<ScrollViewer>();
        if (sv != null) sv.Offset = new Vector(sv.Offset.X, Math.Max(0, sv.Offset.Y - e.Delta.Y * 50));
    }
}
