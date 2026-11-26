namespace CadastralMap.Core.Geo;

/// <summary>Punto fiduciale (o altro punto noto) con coordinate catastali Cassini-Soldner e posizione sulla mappa.</summary>
public sealed class PuntoAggancio
{
    public string Nome { get; set; } = "";
    /// <summary>Coordinata catastale X (verso Nord), come nella monografia.</summary>
    public double CsX { get; set; }
    /// <summary>Coordinata catastale Y (verso Est), come nella monografia.</summary>
    public double CsY { get; set; }
    /// <summary>Posizione sulla mappa (ETRS89/RDN2008, gradi); null finché non è presa.</summary>
    public double? Lat { get; set; }
    public double? Lon { get; set; }
    public bool Usa { get; set; } = true;
    public string? Note { get; set; }

    public bool Completo => Lat.HasValue && Lon.HasValue;

    public (double E, double N) Utm(int zona) => Crs.ToUtm(zona, Lat!.Value, Lon!.Value);
}

/// <summary>Aggancio alle coordinate catastali Cassini-Soldner di un comune, calcolato sui punti fiduciali.</summary>
public sealed class AggancioCassini
{
    public string Nome { get; set; } = "";
    public string? CodiceComune { get; set; }
    public List<PuntoAggancio> Punti { get; set; } = new();

    /// <summary>Aggancio automatico da CXF: parametri fissi [A, B, C, D, zona, scarto medio, spigoli usati, E centro, N centro]; null se a punti.</summary>
    public double[]? Fissi { get; set; }
    /// <summary>Descrizione della provenienza (es. "CXF B696_000400, 1.234 spigoli").</summary>
    public string? Fonte { get; set; }

    /// <summary>Calcola la trasformazione dal fuso UTM indicato alle coordinate catastali.</summary>
    public Helmert2D? Calcola(int zona)
    {
        if (Fissi is { Length: >= 7 } f)
        {
            var h = new Helmert2D { A = f[0], B = f[1], C = f[2], D = f[3], NumeroPunti = (int)f[6], ScartoQuadraticoMedio = f[5] };
            int z0 = (int)f[4];
            if (z0 == zona) return h;
            // altro fuso: ristimo su una griglia di punti attorno al centro del foglio
            var pts = new List<(double, double, double, double)>();
            double c0e = f.Length >= 9 ? f[7] : h.Inversa(0, 0).E, c0n = f.Length >= 9 ? f[8] : h.Inversa(0, 0).N;
            foreach (var de in new[] { -2000.0, 0, 2000 })
                foreach (var dn in new[] { -2000.0, 0, 2000 })
                {
                    double e = c0e + de, n = c0n + dn;
                    var (cy, cx) = h.Applica(e, n);
                    var (e2, n2) = Crs.UtmToUtm(z0, zona, e, n);
                    pts.Add((e2, n2, cy, cx));
                }
            return Helmert2D.Stima(pts);
        }
        return Helmert2D.Stima(Punti.Where(p => p.Usa && p.Completo).Select(p => { var (e, n) = p.Utm(zona); return (e, n, p.CsY, p.CsX); }).ToList());
    }
}

/// <summary>
/// Trasformazione conforme piana a 4 parametri (traslazione, rotazione, scala) da UTM a Cassini-Soldner:
/// Est_cs = a·E − b·N + c ;  Nord_cs = b·E + a·N + d. Con 2 punti è esatta, con 3 o più ai minimi quadrati.
/// </summary>
public sealed class Helmert2D
{
    public double A { get; init; }
    public double B { get; init; }
    public double C { get; init; }
    public double D { get; init; }
    public int NumeroPunti { get; init; }
    /// <summary>Scarti sui punti usati (metri, nel sistema catastale), nello stesso ordine.</summary>
    public IReadOnlyList<double> Scarti { get; init; } = Array.Empty<double>();
    public double ScartoQuadraticoMedio { get; init; }

    public double Scala => Math.Sqrt(A * A + B * B);
    public double RotazioneGradi => Math.Atan2(B, A) * 180 / Math.PI;

    /// <summary>Da UTM (E, N) a catastale: restituisce (Est = Y catastale, Nord = X catastale).</summary>
    public (double Est, double Nord) Applica(double e, double n) => (A * e - B * n + C, B * e + A * n + D);

    public (double E, double N) Inversa(double est, double nord)
    {
        double x = est - C, y = nord - D, q = A * A + B * B;
        return ((A * x + B * y) / q, (-B * x + A * y) / q);
    }

    /// <summary>Stima ai minimi quadrati; null con meno di 2 punti o punti coincidenti.</summary>
    public static Helmert2D? Stima(IReadOnlyList<(double E, double N, double Est, double Nord)> p)
    {
        if (p.Count < 2) return null;
        // coordinate ridotte al baricentro per stabilità numerica
        double me = p.Average(q => q.E), mn = p.Average(q => q.N), mx = p.Average(q => q.Est), my = p.Average(q => q.Nord);
        double sxx = 0, sab = 0, sbb = 0;
        foreach (var q in p)
        {
            double e = q.E - me, n = q.N - mn, x = q.Est - mx, y = q.Nord - my;
            sxx += e * e + n * n;
            sab += e * x + n * y;
            sbb += e * y - n * x;
        }
        if (sxx < 1e-6) return null;
        double a = sab / sxx, b = sbb / sxx;
        double c = mx - (a * me - b * mn), d = my - (b * me + a * mn);
        var res = p.Select(q =>
        {
            double ex = a * q.E - b * q.N + c - q.Est, ny = b * q.E + a * q.N + d - q.Nord;
            return Math.Sqrt(ex * ex + ny * ny);
        }).ToList();
        int dof = Math.Max(1, 2 * p.Count - 4);
        double rms = p.Count > 2 ? Math.Sqrt(res.Sum(r => r * r) / dof) : 0;
        return new Helmert2D { A = a, B = b, C = c, D = d, NumeroPunti = p.Count, Scarti = res, ScartoQuadraticoMedio = rms };
    }
}
