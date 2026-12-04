namespace CadastralMap.App;

/// <summary>
/// File progetto (.cmap, JSON): comune, vista, particelle selezionate, misure, frazionamento e rilievo orientato
/// (il disegno resta nel suo file: il progetto ne ricorda il percorso, i layer e i punti di appoggio).
/// </summary>
public sealed class ProgettoDati
{
    public int Versione { get; set; } = 1;
    public string Programma { get; set; } = "CADASTRAL-MAP";
    public string Comune { get; set; } = "";
    public string Foglio { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
    public double Mpp { get; set; }
    /// <summary>Particelle selezionate: "codice comune|sezione|foglio|particella".</summary>
    public List<string> Selezione { get; set; } = new();
    public List<MisuraDati> Misure { get; set; } = new();
    /// <summary>Dividenti del frazionamento: lat1, lon1, lat2, lon2.</summary>
    public List<double[]> Frazionamento { get; set; } = new();
    public List<TestoDati> FrazionamentoTesti { get; set; } = new();
    public string FrazParticella { get; set; } = "";
    public List<double[]> FrazParti { get; set; } = new();
    public RilievoDati? Rilievo { get; set; }
}

public sealed class MisuraDati
{
    public List<double[]> Punti { get; set; } = new();
    public bool Area { get; set; }
    public string Testo { get; set; } = "";
}

public sealed class TestoDati
{
    public string Testo { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
}

public sealed class RilievoDati
{
    public string Percorso { get; set; } = "";
    public List<string> Layer { get; set; } = new();
    public string SistemaFile { get; set; } = "";
    public bool LavoroCatastale { get; set; }
    public int Zona { get; set; }
    public int ZonaFile { get; set; }
    public string ComuneAggancio { get; set; } = "";
    public int FoglioAggancio { get; set; }
    public double PreOx { get; set; }
    public double PreOy { get; set; }
    public double PreCx { get; set; }
    public double PreCy { get; set; }
    public double PreK { get; set; } = 1;
    public bool ConScala { get; set; }
    /// <summary>Punti di appoggio: x, y nel file; x, y nel sistema di lavoro.</summary>
    public List<double[]> Coppie { get; set; } = new();
    public List<bool> Triplici { get; set; } = new();
    public List<string> Nomi { get; set; } = new();
}
