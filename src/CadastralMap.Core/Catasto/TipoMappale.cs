using System.Globalization;
using System.Text;
using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Aiuto alla preparazione di un tipo mappale (nuovo fabbricato o ampliamento): confronto del contorno del fabbricato con la
/// particella, con i fabbricati già in mappa e con l'originale d'impianto, e bozza della riga 7 del libretto.
/// È solo una bozza di studio: l'atto valido è quello prodotto e controllato da Pregeo.
/// </summary>
public static class TipoMappale
{
    /// <summary>Soglia di superficie sotto la quale il fabbricato viene segnalato come di modesta entità.</summary>
    public const double SogliaModesta = 20.0;

    public sealed record Esito(
        double Area, double Perimetro,
        double AreaFuoriParticella, double AreaSuFabbricati,
        double? QuotaSullOriginale,
        IReadOnlyList<(PointD P, double DistanzaConfine)> Vertici)
    {
        public bool Modesta => Area < SogliaModesta;
        /// <summary>Natura dell'atto suggerita dal confronto: MA se il contorno si sovrappone a un fabbricato già in mappa, altrimenti MC.</summary>
        public string NaturaSuggerita => AreaSuFabbricati >= 0.5 ? "MA" : "MC";
    }

    /// <summary>
    /// Analizza il contorno (anello in metri, non chiuso) rispetto alla particella e ai fabbricati già in mappa (tutti nello stesso
    /// sistema metrico). <paramref name="originale"/>, se c'è, è l'indice dei tratti dell'originale d'impianto.
    /// </summary>
    public static Esito Analizza(PointD[] contorno, IReadOnlyList<PointD[]> particella, IEnumerable<IReadOnlyList<PointD[]>> fabbricati,
                                 RicalcoOi.IndiceSegmenti? originale = null)
    {
        var c = Pulisci(contorno);
        if (c.Length < 3) throw new ArgumentException("Il contorno del fabbricato deve avere almeno tre vertici.");
        double area = Math.Abs(Polygon.RingArea(c));
        double perim = 0;
        for (int i = 0, j = c.Length - 1; i < c.Length; j = i++) perim += Dist(c[j], c[i]);

        var fab = fabbricati.ToList();
        var bb = BBox.Of(c);
        // superfici per campionamento su griglia: abbastanza fitta da dare il decimetro quadrato sui fabbricati usuali
        double passo = Math.Clamp(Math.Sqrt(area) / 300, 0.02, 0.5);
        double cella = passo * passo;
        double fuori = 0, suFab = 0;
        for (double y = bb.MinY + passo / 2; y < bb.MaxY; y += passo)
            for (double x = bb.MinX + passo / 2; x < bb.MaxX; x += passo)
            {
                if (!Polygon.RingContains(c, x, y)) continue;
                if (!Dentro(particella, x, y)) fuori += cella;
                if (fab.Any(f => Dentro(f, x, y))) suFab += cella;
            }

        var lati = new List<(PointD, PointD)>();
        foreach (var r in particella)
            for (int i = 0, j = r.Length - 1; i < r.Length; j = i++) lati.Add((r[j], r[i]));
        var vertici = c.Select(p => (p, lati.Count == 0 ? double.NaN : lati.Min(s => RicalcoOi.DistanzaSegmento(p, s.Item1, s.Item2)))).ToList();

        double? quota = null;
        if (originale != null && perim > 0)
        {
            double vicino = 0, tot = 0;
            for (int i = 0, j = c.Length - 1; i < c.Length; j = i++)
            {
                double l = Dist(c[j], c[i]);
                int n = Math.Max(1, (int)Math.Ceiling(l / 0.25));
                for (int s = 0; s < n; s++)
                {
                    double t = (s + 0.5) / n;
                    var p = new PointD(c[j].X + (c[i].X - c[j].X) * t, c[j].Y + (c[i].Y - c[j].Y) * t);
                    tot += l / n;
                    if (!double.IsInfinity(originale.Distanza(p, 1.0))) vicino += l / n;
                }
            }
            quota = tot > 0 ? vicino / tot : 0;
        }
        return new Esito(area, perim, fuori, suFab, quota, vertici);
    }

    /// <summary>
    /// Tratteggio di un anello: segmenti paralleli inclinati di <paramref name="angoloGradi"/> ogni <paramref name="passo"/>,
    /// tagliati sul contorno (vale anche per i contorni concavi).
    /// </summary>
    public static List<(PointD A, PointD B)> Tratteggio(PointD[] anello, double passo, double angoloGradi = 45)
    {
        var res = new List<(PointD, PointD)>();
        var c = Pulisci(anello);
        if (c.Length < 3 || passo <= 0) return res;
        double t = angoloGradi * Math.PI / 180, cs = Math.Cos(t), sn = Math.Sin(t);
        // ruoto il contorno in modo che le linee del tratteggio diventino orizzontali
        var r = c.Select(p => new PointD(p.X * cs + p.Y * sn, -p.X * sn + p.Y * cs)).ToArray();
        double y0 = r.Min(p => p.Y), y1 = r.Max(p => p.Y);
        if ((y1 - y0) / passo > 5000) return res;
        PointD Indietro(double x, double y) => new(x * cs - y * sn, x * sn + y * cs);
        for (double y = Math.Floor(y0 / passo) * passo + passo / 2; y < y1; y += passo)
        {
            var xs = new List<double>();
            for (int i = 0, j = r.Length - 1; i < r.Length; j = i++)
            {
                var a = r[j]; var b = r[i];
                if ((a.Y > y) == (b.Y > y)) continue;
                xs.Add(a.X + (y - a.Y) * (b.X - a.X) / (b.Y - a.Y));
            }
            xs.Sort();
            for (int k = 0; k + 1 < xs.Count; k += 2) res.Add((Indietro(xs[k], y), Indietro(xs[k + 1], y)));
        }
        return res;
    }

    /// <summary>Anello senza punto di chiusura ripetuto né vertici doppi.</summary>
    public static PointD[] Pulisci(PointD[] r)
    {
        var l = new List<PointD>();
        foreach (var p in r)
            if (l.Count == 0 || Dist(l[^1], p) > 1e-4) l.Add(p);
        if (l.Count > 1 && Dist(l[0], l[^1]) <= 1e-4) l.RemoveAt(l.Count - 1);
        return l.ToArray();
    }

    /// <summary>Punto dentro un poligono con fori (primo anello esterno, gli altri fori).</summary>
    private static bool Dentro(IReadOnlyList<PointD[]> anelli, double x, double y)
    {
        if (anelli.Count == 0 || !Polygon.RingContains(anelli[0], x, y)) return false;
        for (int k = 1; k < anelli.Count; k++) if (Polygon.RingContains(anelli[k], x, y)) return false;
        return true;
    }

    private static double Dist(PointD a, PointD b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>
    /// Bozza della riga 7 (contorno) e dell'elenco dei vertici, da riportare e controllare in Pregeo. I vertici si chiamano
    /// <paramref name="prefisso"/>01, 02…; le coordinate (Est, Nord) servono solo a riconoscerli nel rilievo.
    /// </summary>
    public static string BozzaRiga7(PointD[] contorno, string particella, string sistema, string prefisso = "P", string linea = "NC")
    {
        var c = Pulisci(contorno);
        var ci = CultureInfo.InvariantCulture;
        var nomi = c.Select((_, i) => prefisso + (i + 1).ToString("00", ci)).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("BOZZA DI STUDIO - non valida per la presentazione, da verificare ed elaborare in Pregeo");
        sb.AppendLine("Preparata con CADASTRAL-MAP dal contorno disegnato sulla mappa; i nomi dei vertici vanno sostituiti con quelli dei punti rilevati.");
        sb.AppendLine("I vertici sono nell'ordine in cui sono stati presi: verso del contorno e tipo di linea vanno controllati in Pregeo.");
        sb.AppendLine();
        sb.Append("7|").Append(c.Length.ToString(ci)).Append('|').Append(string.Join("|", nomi)).Append('|').Append(linea).Append('|');
        if (particella.Length > 0) sb.Append(particella).Append('|');
        sb.AppendLine();
        sb.AppendLine();
        sb.AppendLine($"Vertici ({sistema}, metri):");
        for (int i = 0; i < c.Length; i++)
            sb.AppendLine($"{nomi[i]}  E {c[i].X.ToString("0.00", ci)}  N {c[i].Y.ToString("0.00", ci)}");
        sb.AppendLine();
        sb.AppendLine($"Superficie del contorno: {Math.Abs(Polygon.RingArea(c)).ToString("0.00", ci)} m²");
        return sb.ToString();
    }
}
