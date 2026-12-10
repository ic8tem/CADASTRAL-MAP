namespace CadastralMap.Core.Catasto;

/// <summary>Fiduciale candidato attorno alla zona del rilievo: distanza e direzione dal centro della zona.</summary>
public sealed record CandidatoPf(string Nome, double E, double N, double Distanza, double Azimut, bool Scelto);

/// <summary>
/// Proposta dei punti fiduciali per un rilievo: tra i più vicini si sceglie il gruppo che circonda meglio la zona
/// (il varco angolare più ampio tra due punti consecutivi visti dal centro è il più piccolo possibile), a parità di
/// distribuzione preferendo i più vicini. È un aiuto: la scelta definitiva resta del tecnico, con le monografie.
/// </summary>
public static class SceltaFiduciali
{
    /// <param name="pf">Fiduciali con coordinate piane (metri).</param>
    /// <param name="ce">Est del centro della zona.</param>
    /// <param name="cn">Nord del centro della zona.</param>
    /// <param name="quanti">Quanti fiduciali proporre (3 di solito).</param>
    /// <param name="candidati">Fra quanti più vicini cercare.</param>
    public static List<CandidatoPf> Proponi(IReadOnlyList<(string Nome, double E, double N)> pf, double ce, double cn, int quanti = 3, int candidati = 8)
    {
        var vicini = pf.Select(p =>
        {
            double de = p.E - ce, dn = p.N - cn;
            double az = (Math.Atan2(de, dn) * 180 / Math.PI + 360) % 360; // dal Nord in senso orario
            return (p.Nome, p.E, p.N, D: Math.Sqrt(de * de + dn * dn), Az: az);
        }).OrderBy(p => p.D).ToList();
        var testa = vicini.Take(Math.Max(quanti, candidati)).ToList();
        var migliori = new HashSet<int>();
        if (testa.Count <= quanti) for (int i = 0; i < testa.Count; i++) migliori.Add(i);
        else
        {
            double best = double.MaxValue;
            foreach (var comb in Combinazioni(testa.Count, quanti))
            {
                var az = comb.Select(i => testa[i].Az).OrderBy(a => a).ToList();
                double varco = 0;
                for (int i = 0; i < az.Count; i++)
                {
                    double g = (i + 1 < az.Count ? az[i + 1] : az[0] + 360) - az[i];
                    varco = Math.Max(varco, g);
                }
                double media = comb.Average(i => testa[i].D);
                // un varco sotto 180° vuol dire che la zona sta dentro il poligono dei fiduciali; 100 m pesano come 10°
                double punteggio = varco + 0.1 * media + (varco >= 180 ? 1000 : 0);
                if (punteggio < best) { best = punteggio; migliori = comb.ToHashSet(); }
            }
        }
        return vicini.Select((p, i) => new CandidatoPf(p.Nome, p.E, p.N, p.D, p.Az, i < testa.Count && migliori.Contains(i))).ToList();
    }

    /// <summary>Varco angolare più ampio (gradi) fra le direzioni dei fiduciali scelti, visti dal centro.</summary>
    public static double VarcoMassimo(IEnumerable<CandidatoPf> scelti)
    {
        var az = scelti.Select(s => s.Azimut).OrderBy(a => a).ToList();
        if (az.Count < 2) return 360;
        double v = 0;
        for (int i = 0; i < az.Count; i++) v = Math.Max(v, (i + 1 < az.Count ? az[i + 1] : az[0] + 360) - az[i]);
        return v;
    }

    private static IEnumerable<int[]> Combinazioni(int n, int k)
    {
        var c = Enumerable.Range(0, k).ToArray();
        while (true)
        {
            yield return (int[])c.Clone();
            int i = k - 1;
            while (i >= 0 && c[i] == n - k + i) i--;
            if (i < 0) yield break;
            c[i]++;
            for (int j = i + 1; j < k; j++) c[j] = c[j - 1] + 1;
        }
    }
}
