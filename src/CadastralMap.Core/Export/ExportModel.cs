using CadastralMap.Core.Config;
using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Export;

/// <summary>Immagine raster posizionata con i tre angoli in coordinate UTM (alto-sinistra, alto-destra, basso-sinistra).</summary>
public sealed class PlacedImage
{
    public required byte[] Data { get; init; }
    /// <summary>true = JPEG (inserito così com'è), false = pixel RGBA grezzi.</summary>
    public bool IsJpeg { get; init; }
    public int PixelWidth { get; init; }
    public int PixelHeight { get; init; }
    public PointD TopLeft { get; init; }
    public PointD TopRight { get; init; }
    public PointD BottomLeft { get; init; }
}

public sealed class ExportParcel
{
    public required string Ref { get; init; }
    public required string Label { get; init; }
    public required List<Polygon> Polygons { get; init; }
    public bool Selezionata { get; init; }
}

public sealed class ExportFoglio
{
    public required string Ref { get; init; }
    public required string Label { get; init; }
    public required List<Polygon> Polygons { get; init; }
}

/// <summary>Tutto il necessario per esportare (coordinate in metri ETRS89/UTM del fuso <see cref="Zone"/>).</summary>
public sealed class ExportModel
{
    public required int Zone { get; init; }
    public required BBox Extent { get; init; }
    public required int Scala { get; init; }
    public required StyleSet Stili { get; init; }
    public List<ExportParcel> Particelle { get; } = new();
    public List<ExportFoglio> Fogli { get; } = new();
    public List<PlacedImage> Fondo { get; } = new();
    public List<PlacedImage> Vestizioni { get; } = new();
    public bool MostraNumeri { get; init; } = true;
    public bool MostraCrocette { get; init; } = true;
    public bool CartiglioAttivo { get; init; } = true;
    public AngoloCartiglio AngoloCartiglio { get; init; } = AngoloCartiglio.BassoDestra;
    public bool CartiglioSemitrasparente { get; init; }
    public List<string> RigheCartiglio { get; } = new();
    /// <summary>Testi e linee dai fogli CXF caricati (UTM del fuso del modello; angolo in gradi antiorari).</summary>
    public List<(PointD Pos, string Testo, double AngoloGradi)> TestiCxf { get; } = new();
    public List<PointD[]> LineeCxf { get; } = new();
    /// <summary>Riferimenti dei fogli la cui geometria viene dal CXF (per la nota finale).</summary>
    public List<string> FogliDaCxf { get; } = new();
    /// <summary>Attribuzioni obbligatorie, sempre stampate.</summary>
    public List<string> Attribuzioni { get; } = new();
    /// <summary>Originali d'impianto sotto la mappa (JPEG originali, angoli in UTM) e loro opacità (0-1).</summary>
    public List<PlacedImage> Originali { get; } = new();
    public double OpacitaOriginali { get; set; } = 0.6;
    /// <summary>Linee di frazionamento (UTM) e superfici delle parti.</summary>
    public List<(PointD A, PointD B)> Frazionamento { get; } = new();
    public List<(PointD Pos, string Testo)> FrazionamentoTesti { get; } = new();
    /// <summary>Misure salvate da stampare: punti (UTM), area chiusa o linea, testo con il valore.</summary>
    public List<(List<PointD> Punti, bool Area, string Testo)> Misure { get; } = new();
    /// <summary>Barra di scala grafica e freccia del Nord (reticolo UTM) sulla tavola.</summary>
    public bool BarraScala { get; set; } = true;
    public bool FrecciaNord { get; set; } = true;
    /// <summary>Rilievo DXF orientato (UTM), testi e punti di appoggio.</summary>
    public List<(List<PointD> Punti, bool Chiusa)> RilievoLinee { get; } = new();
    public List<(PointD Pos, string Testo)> RilievoTesti { get; } = new();
    public List<(PointD Pos, string Numero)> Appoggi { get; } = new();
    /// <summary>Tabella delle superfici (prima riga = intestazione), in un angolo della tavola.</summary>
    public List<string[]> TabellaSuperfici { get; } = new();

    public double WidthM => Extent.Width;
    public double HeightM => Extent.Height;
    public double PaperWidthMm => Extent.Width / Scala * 1000.0;
    public double PaperHeightMm => Extent.Height / Scala * 1000.0;

    /// <summary>Metri reali corrispondenti a 1 mm sulla carta.</summary>
    public double MetersPerPaperMm => Scala / 1000.0;
}
