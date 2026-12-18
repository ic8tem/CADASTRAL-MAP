using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace CadastralMap.App.Views;

public sealed class AboutWindow : Window
{
    public AboutWindow()
    {
        Title = "Informazioni – CADASTRAL-MAP";
        Width = 620; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var p = new StackPanel { Margin = new Thickness(20), Spacing = 8 };
        p.Children.Add(new TextBlock { Text = "CADASTRAL-MAP", FontSize = 22, FontWeight = FontWeight.Bold });
        p.Children.Add(new TextBlock { Text = $"Versione {AppServices.VersioneCompleta}" });
        p.Children.Add(new TextBlock { Text = "Autore: Costantino Cerrotta – ccerrotta@gmail.com" });
        p.Children.Add(new TextBlock { Text = "Mappa catastale con ricerca per comune, foglio e particella ed esportazione in scala (PDF vettoriale e DXF) per AutoCAD.", TextWrapping = TextWrapping.Wrap });
        p.Children.Add(new TextBlock { Text = "Dati e crediti", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        string[] crediti =
        {
            "Cartografia catastale: © Agenzia delle Entrate – Geoportale Cartografico Catastale, licenza CC BY 4.0.",
            "Ortofoto AGEA 2012: Geoportale Nazionale (Ministero dell'Ambiente e della Sicurezza Energetica).",
            "Esri World Imagery: © Esri, Vantor, Earthstar Geographics – tramite ArcGIS Location Platform (chiave dell'utente).",
            "Sentinel-2 cloudless: EOX IT Services GmbH (contiene dati Copernicus Sentinel modificati).",
            "Mappa: © OpenStreetMap contributors (ODbL).",
            "Elenco comuni: ISTAT (dataset matteocontrini/comuni-json, MIT). Confini: ISTAT tramite openpolis/geojson-italy (CC BY 4.0).",
            "Parametri Roma40: EPSG/PROJ. Librerie: Avalonia (MIT), SkiaSharp (MIT), Microsoft WebView2.",
            "Punti fiduciali: Tabella Attuale dei punti Fiduciali (TAF), Agenzia delle Entrate.",
            "Frazionamento: metodo del plugin QGIS \"Cadastral Divisions\" di Giulio Fattori (CC BY 4.0), codice scritto da capo. Libretti Pregeo: idee da topog4qgis (GPL v2+) e Convertitore-ProgPregeo (MIT). MGRS: schema di proj4js/mgrs (MIT). Archivi 7z e rar: SharpCompress (MIT). Posizione geografica nel DXF: schema XML del sistema di riferimento da ezdxf (M. Moitzi, MIT). Geoidi EGM96/EGM2008: NGA, griglie di GeographicLib (C. Karney). DEM: TINITALY 1.1 (INGV, CC BY 4.0), Copernicus DEM (ESA/UE), SRTM (NASA/USGS); codice sempre scritto da capo.",
            "Dati particella: API Zornade (zornade.com) con token dell'utente; fonti indicate sotto ogni risultato.",
            "Impostazioni che non perdono le voci sconosciute, controllo degli aggiornamenti e rotella sui campi: idee di Manoj Kumar R da JTDX-VU e MSHV per macOS (GPLv3); solo idee, codice scritto da capo.",
        };
        foreach (var c in crediti) p.Children.Add(new TextBlock { Text = "• " + c, TextWrapping = TextWrapping.Wrap, FontSize = 12 });
        p.Children.Add(new TextBlock { Text = "I dati mostrati non hanno valore legale: per usi ufficiali richiedere visura ed estratto di mappa all'Agenzia delle Entrate.", TextWrapping = TextWrapping.Wrap, FontSize = 12, FontStyle = FontStyle.Italic, Margin = new Thickness(0, 8, 0, 0) });
        var ok = new Button { Content = "Chiudi", MinWidth = 90 };
        ok.Click += (_, _) => Close();
        var segnala = new Button { Content = "Segnala un problema…" };
        ToolTip.SetTip(segnala, "Prepara uno zip con i registri degli errori e della rete e le impostazioni (senza i dati del cartiglio) da allegare a una segnalazione");
        segnala.Click += async (_, _) => await SegnalaProblema.Prepara(this);
        var riga = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        riga.Children.Add(segnala); riga.Children.Add(ok);
        p.Children.Add(riga);
        Content = new ScrollViewer { Content = p, MaxHeight = 680 };
    }
}
