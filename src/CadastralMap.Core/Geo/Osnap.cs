namespace CadastralMap.Core.Geo;

/// <summary>Modi di aggancio (osnap), come nei programmi CAD.</summary>
[Flags]
public enum ModoOsnap
{
    Nessuno = 0,
    Vertice = 1,
    PuntoMedio = 2,
    Intersezione = 4,
    Vicino = 8,
    Fiduciale = 16,
    Perpendicolare = 32,
    Tutti = Vertice | PuntoMedio | Intersezione | Vicino | Fiduciale | Perpendicolare,
}

/// <summary>Da dove viene la geometria agganciata.</summary>
[Flags]
public enum FonteOsnap
{
    Nessuna = 0,
    /// <summary>Particelle e fogli del servizio dell'Agenzia (la stessa geometria della mappa a video).</summary>
    Mappa = 1,
    Cxf = 2,
    Rilievo = 4,
    Tutte = Mappa | Cxf | Rilievo,
}

public readonly record struct SegmentoOsnap(double E1, double N1, double E2, double N2, FonteOsnap Fonte);
public sealed record PuntoOsnap(double E, double N, ModoOsnap Modo, FonteOsnap Fonte);

/// <summary>
/// Ricerca del punto di aggancio vicino al cursore: vertici, punti medi, intersezioni, fiduciali, piede della perpendicolare
/// dal punto precedente e, se nient'altro è vicino, il punto più vicino sulla linea. Coordinate piane (UTM, metri).
/// </summary>
public static class Osnap
{
    private static string NomeFonte(FonteOsnap f) => f switch { FonteOsnap.Mappa => "mappa dell'Agenzia", FonteOsnap.Cxf => "CXF", FonteOsnap.Rilievo => "rilievo", _ => "" };

    public static string Descrivi(PuntoOsnap p)
    {
        string m = p.Modo switch
        {
            ModoOsnap.Vertice => "Vertice", ModoOsnap.PuntoMedio => "Punto medio", ModoOsnap.Intersezione => "Intersezione",
            ModoOsnap.Vicino => "Sulla linea", ModoOsnap.Fiduciale => "Fiduciale", ModoOsnap.Perpendicolare => "Perpendicolare", _ => "",
        };
        string f = NomeFonte(p.Fonte);
        return f.Length > 0 ? $"{m} · {f}" : m;
    }

    /// <param name="precedente">Punto precedente (per la perpendicolare), se c'è.</param>
    public static PuntoOsnap? Cerca(IReadOnlyList<SegmentoOsnap> segmenti, IReadOnlyList<(double E, double N)> fiduciali,
        double e, double n, double tol, ModoOsnap modi, FonteOsnap fonti, (double E, double N)? precedente = null)
    {
        if (modi == ModoOsnap.Nessuno) return null;
        double t2 = tol * tol;
        PuntoOsnap? best = null; double bd = double.MaxValue;
        // a parità di posizione vale il modo più significativo: fiduciale, vertice, intersezione, punto medio, perpendicolare, linea
        static int Rango(ModoOsnap m) => m switch { ModoOsnap.Fiduciale => 0, ModoOsnap.Vertice => 1, ModoOsnap.Intersezione => 2, ModoOsnap.PuntoMedio => 3, ModoOsnap.Perpendicolare => 4, _ => 5 };
        void Prova(double x, double y, ModoOsnap m, FonteOsnap f)
        {
            double d = (x - e) * (x - e) + (y - n) * (y - n);
            if (d > t2) return;
            if (d < bd - 1e-9 || (d <= bd + 1e-9 && best != null && Rango(m) < Rango(best.Modo))) { bd = d; best = new PuntoOsnap(x, y, m, f); }
        }
        if (modi.HasFlag(ModoOsnap.Fiduciale)) foreach (var (x, y) in fiduciali) Prova(x, y, ModoOsnap.Fiduciale, FonteOsnap.Nessuna);

        var vicini = new List<SegmentoOsnap>();
        foreach (var s in segmenti)
        {
            if ((s.Fonte & fonti) == 0) continue;
            if (Math.Min(s.E1, s.E2) - tol > e || Math.Max(s.E1, s.E2) + tol < e || Math.Min(s.N1, s.N2) - tol > n || Math.Max(s.N1, s.N2) + tol < n) continue;
            vicini.Add(s);
        }
        foreach (var s in vicini)
        {
            if (modi.HasFlag(ModoOsnap.Vertice)) { Prova(s.E1, s.N1, ModoOsnap.Vertice, s.Fonte); Prova(s.E2, s.N2, ModoOsnap.Vertice, s.Fonte); }
            if (modi.HasFlag(ModoOsnap.PuntoMedio)) Prova((s.E1 + s.E2) / 2, (s.N1 + s.N2) / 2, ModoOsnap.PuntoMedio, s.Fonte);
            if (modi.HasFlag(ModoOsnap.Perpendicolare) && precedente is { } p0 && Piede(s, p0.E, p0.N) is { } pp) Prova(pp.E, pp.N, ModoOsnap.Perpendicolare, s.Fonte);
        }
        if (modi.HasFlag(ModoOsnap.Intersezione) && vicini.Count <= 400)
            for (int i = 0; i < vicini.Count; i++)
                for (int j = i + 1; j < vicini.Count; j++)
                    if (Intersezione(vicini[i], vicini[j]) is { } q) Prova(q.E, q.N, ModoOsnap.Intersezione, vicini[i].Fonte);
        if (best != null || !modi.HasFlag(ModoOsnap.Vicino)) return best;
        foreach (var s in vicini)
        {
            var (x, y) = PiuVicino(s, e, n);
            Prova(x, y, ModoOsnap.Vicino, s.Fonte);
        }
        return best;
    }

    public static (double E, double N) PiuVicino(SegmentoOsnap s, double e, double n)
    {
        double dx = s.E2 - s.E1, dy = s.N2 - s.N1, l2 = dx * dx + dy * dy;
        if (l2 < 1e-12) return (s.E1, s.N1);
        double t = Math.Clamp(((e - s.E1) * dx + (n - s.N1) * dy) / l2, 0, 1);
        return (s.E1 + t * dx, s.N1 + t * dy);
    }

    /// <summary>Piede della perpendicolare da un punto sul segmento (null se cade fuori).</summary>
    public static (double E, double N)? Piede(SegmentoOsnap s, double e, double n)
    {
        double dx = s.E2 - s.E1, dy = s.N2 - s.N1, l2 = dx * dx + dy * dy;
        if (l2 < 1e-12) return null;
        double t = ((e - s.E1) * dx + (n - s.N1) * dy) / l2;
        if (t <= 0.001 || t >= 0.999) return null;
        return (s.E1 + t * dx, s.N1 + t * dy);
    }

    /// <summary>Intersezione propria di due segmenti (non agli estremi in comune).</summary>
    public static (double E, double N)? Intersezione(SegmentoOsnap a, SegmentoOsnap b)
    {
        double d1x = a.E2 - a.E1, d1y = a.N2 - a.N1, d2x = b.E2 - b.E1, d2y = b.N2 - b.N1;
        double den = d1x * d2y - d1y * d2x;
        if (Math.Abs(den) < 1e-12) return null;
        double t = ((b.E1 - a.E1) * d2y - (b.N1 - a.N1) * d2x) / den;
        double u = ((b.E1 - a.E1) * d1y - (b.N1 - a.N1) * d1x) / den;
        if (t < -1e-9 || t > 1 + 1e-9 || u < -1e-9 || u > 1 + 1e-9) return null;
        return (a.E1 + t * d1x, a.N1 + t * d1y);
    }
}
