namespace CadastralMap.Core.Export;

public enum StatoFoglio { Ok, OltreA0, OltreLimite }

/// <summary>Dimensione del foglio in scala: area inquadrata (metri) / scala.</summary>
public static class PaperSize
{
    /// <summary>Lato lungo dell'A0 in cm.</summary>
    public const double A0LongCm = 118.9;
    public const double A0ShortCm = 84.1;
    /// <summary>Limite del formato PDF: 14400 punti = 200 pollici = 508 cm.</summary>
    public const double PdfMaxCm = 508.0;

    public static readonly int[] ScalePredefinite = { 1, 2, 5, 10, 20, 50, 100, 200, 250, 500, 1000, 2000, 2500, 5000 };
    public const int ScalaMin = 1;
    public const int ScalaMax = 5000;

    public static (double WCm, double HCm) Calcola(double groundWidthM, double groundHeightM, int scala) =>
        (groundWidthM / scala * 100.0, groundHeightM / scala * 100.0);

    public static StatoFoglio Stato(double wCm, double hCm)
    {
        double lung = Math.Max(wCm, hCm), corto = Math.Min(wCm, hCm);
        if (lung > PdfMaxCm) return StatoFoglio.OltreLimite;
        if (lung > A0LongCm || corto > A0ShortCm) return StatoFoglio.OltreA0;
        return StatoFoglio.Ok;
    }

    public static string Descrivi(double wCm, double hCm) =>
        $"{wCm.ToString(wCm < 100 ? "0.0" : "0")} × {hCm.ToString(hCm < 100 ? "0.0" : "0")} cm";

    /// <summary>Passo "tondo" delle crocette: circa ogni 5 cm sulla carta.</summary>
    public static double PassoCrocette(int scala)
    {
        double target = 0.05 * scala; // metri
        double[] nice = { 1, 2, 2.5, 5 };
        double best = 1;
        for (double mag = 0.01; mag <= 1e6; mag *= 10)
            foreach (var n in nice)
            {
                double v = n * mag;
                if (Math.Abs(Math.Log(v / target)) < Math.Abs(Math.Log(best / target))) best = v;
            }
        return best;
    }
}
