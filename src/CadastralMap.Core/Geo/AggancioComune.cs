using System.Globalization;

namespace CadastralMap.Core.Geo;

/// <summary>Scarto tra l'aggancio del singolo foglio e quello unico del comune, sui punti del foglio.</summary>
public sealed record ScartoFoglio(string Foglio, int Punti, double Medio, double Massimo);

/// <summary>Risultato dell'aggancio unico di un comune calcolato da tutti i suoi CXF catastali.</summary>
public sealed class EsitoAggancioComune
{
    public required AggancioCassini Aggancio { get; init; }
    public required List<ScartoFoglio> Fogli { get; init; }
    public double ScartoMedio { get; init; }
    public double ScartoMassimo { get; init; }
    /// <summary>Origine Cassini-Soldner stimata (null se la stima non converge).</summary>
    public OrigineCassini? Origine { get; init; }
    public double OrigineMedio { get; init; }
    public double OrigineMassimo { get; init; }
    /// <summary>Vero se l'origine riproduce i punti abbastanza bene da usarla per le conversioni (scarto medio entro 25 cm).</summary>
    public bool OrigineAffidabile => Origine != null && OrigineMedio <= SogliaOrigine;
    public const double SogliaOrigine = 0.25;
}

/// <summary>
/// Aggancio unico di un comune: tutti i fogli CXF catastali dello stesso comune sono nello stesso sistema Cassini-Soldner,
/// quindi una sola trasformazione li porta sulla mappa in modo coerente sui confini tra i fogli. Dalla stessa base si stima
/// anche l'origine del sistema (latitudine e longitudine del punto 0,0 sull'ellissoide di Bessel), che permette la
/// conversione diretta tra coordinate catastali, Gauss-Boaga ed ETRS89 senza la mappa online.
/// </summary>
public static class AggancioComune
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const string Marcatore = "+title=CADASTRAL-MAP_stima";

    /// <summary>Nome dell'aggancio unico di un comune.</summary>
    public static string NomeAggancio(string nomeComune) => $"CXF {nomeComune} – tutti i fogli";

    /// <param name="fogli">Per ogni foglio: nome e punti con coordinate ETRS89 (gradi) e catastali (Est, Nord) dall'aggancio del foglio.</param>
    public static EsitoAggancioComune? Calcola(string codiceComune, string nomeComune,
        IReadOnlyList<(string Foglio, IReadOnlyList<(double Lat, double Lon, double Est, double Nord)> Punti)> fogli, int zona)
    {
        var tutti = new List<(double E, double N, double Est, double Nord, int F)>();
        for (int f = 0; f < fogli.Count; f++)
            foreach (var p in fogli[f].Punti)
            {
                var (e, n) = Crs.ToUtm(zona, p.Lat, p.Lon);
                tutti.Add((e, n, p.Est, p.Nord, f));
            }
        if (tutti.Count < 3) return null;
        var h = Helmert2D.Stima(tutti.Select(t => (t.E, t.N, t.Est, t.Nord)).ToList());
        if (h == null) return null;

        var scarti = new List<ScartoFoglio>();
        double somma = 0, mx = 0;
        for (int f = 0; f < fogli.Count; f++)
        {
            var d = tutti.Where(t => t.F == f).Select(t => { var (x, y) = h.Applica(t.E, t.N); return Math.Sqrt((x - t.Est) * (x - t.Est) + (y - t.Nord) * (y - t.Nord)); }).ToList();
            if (d.Count == 0) continue;
            scarti.Add(new ScartoFoglio(fogli[f].Foglio, d.Count, d.Average(), d.Max()));
            somma += d.Sum(); mx = Math.Max(mx, d.Max());
        }
        double ec = tutti.Average(t => t.E), nc = tutti.Average(t => t.N);
        double medio = somma / tutti.Count;

        // origine: il punto catastale (0,0) riportato in gradi è la stima iniziale; poi si affinano latitudine e longitudine
        var (e0, n0) = h.Inversa(0, 0);
        var (lat0, lon0) = Crs.FromUtm(zona, e0, n0);
        var campione = tutti.Where((t, i) => i % Math.Max(1, tutti.Count / 1500) == 0)
                            .Select(t => { var (la, lo) = Crs.FromUtm(zona, t.E, t.N); return (la, lo, t.Est, t.Nord); }).ToList();
        var (orig, om, omx) = StimaOrigine(campione, lat0, lon0);

        var ag = new AggancioCassini
        {
            Nome = NomeAggancio(nomeComune), CodiceComune = codiceComune,
            Fissi = new[] { h.A, h.B, h.C, h.D, zona, medio, tutti.Count, ec, nc },
            Fonte = $"{fogli.Count} fogli CXF insieme, {tutti.Count.ToString("N0", CultureInfo.GetCultureInfo("it-IT"))} punti, " +
                    $"scarto medio dagli agganci dei singoli fogli {(medio * 100).ToString("0.#", Inv)} cm (massimo {(mx * 100).ToString("0.#", Inv)} cm)",
        };
        return new EsitoAggancioComune
        {
            Aggancio = ag, Fogli = scarti, ScartoMedio = medio, ScartoMassimo = mx,
            Origine = orig, OrigineMedio = om, OrigineMassimo = omx,
        };
    }

    /// <summary>Testo PROJ di un'origine stimata (ellissoide di Bessel, nessuno spostamento di datum: lo assorbe la posizione dell'origine).</summary>
    public static string TestoProj(double lat0, double lon0) =>
        $"+proj=cass +lat_0={lat0.ToString("0.#########", Inv)} +lon_0={lon0.ToString("0.#########", Inv)} +x_0=0 +y_0=0 +ellps=bessel +towgs84=0,0,0,0,0,0,0 +units=m +no_defs {Marcatore}";

    /// <summary>Vero se il testo di un'origine è stato scritto da <see cref="TestoProj"/> (e quindi si può ricalcolare).</summary>
    public static bool Stimata(string? testo) => testo != null && testo.Contains(Marcatore, StringComparison.Ordinal);

    /// <summary>Minimi quadrati (Gauss-Newton) su latitudine e longitudine dell'origine; restituisce scarto medio e massimo in metri.</summary>
    public static (OrigineCassini? Origine, double Medio, double Massimo) StimaOrigine(
        IReadOnlyList<(double Lat, double Lon, double Est, double Nord)> punti, double lat0, double lon0)
    {
        if (punti.Count < 2) return (null, double.NaN, double.NaN);
        OrigineCassini O(double la, double lo) => OrigineCassini.Leggi(TestoProj(la, lo));
        double[] Residui(OrigineCassini o)
        {
            var r = new double[punti.Count * 2];
            for (int i = 0; i < punti.Count; i++)
            {
                var (x, y) = o.DaEtrf(punti[i].Lat, punti[i].Lon);
                r[2 * i] = x - punti[i].Est; r[2 * i + 1] = y - punti[i].Nord;
            }
            return r;
        }
        const double passo = 1e-6;
        for (int it = 0; it < 12; it++)
        {
            var r = Residui(O(lat0, lon0));
            var ra = Residui(O(lat0 + passo, lon0));
            var rb = Residui(O(lat0, lon0 + passo));
            double a11 = 0, a12 = 0, a22 = 0, b1 = 0, b2 = 0;
            for (int i = 0; i < r.Length; i++)
            {
                double ja = (ra[i] - r[i]) / passo, jb = (rb[i] - r[i]) / passo;
                a11 += ja * ja; a12 += ja * jb; a22 += jb * jb; b1 += ja * r[i]; b2 += jb * r[i];
            }
            double det = a11 * a22 - a12 * a12;
            if (Math.Abs(det) < 1e-12) break;
            double dla = -(a22 * b1 - a12 * b2) / det, dlo = -(a11 * b2 - a12 * b1) / det;
            lat0 += dla; lon0 += dlo;
            if (Math.Abs(dla) < 1e-11 && Math.Abs(dlo) < 1e-11) break;
        }
        if (!double.IsFinite(lat0) || !double.IsFinite(lon0) || Math.Abs(lat0) > 90 || Math.Abs(lon0) > 180) return (null, double.NaN, double.NaN);
        var fin = O(lat0, lon0);
        var res = Residui(fin);
        var d = Enumerable.Range(0, punti.Count).Select(i => Math.Sqrt(res[2 * i] * res[2 * i] + res[2 * i + 1] * res[2 * i + 1])).ToList();
        return (fin, d.Average(), d.Max());
    }
}
