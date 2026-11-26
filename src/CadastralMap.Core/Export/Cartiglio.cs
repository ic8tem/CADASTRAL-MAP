using System.Globalization;
using CadastralMap.Core.Catasto;
using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Export;

/// <summary>Testi del cartiglio.</summary>
public static class Cartiglio
{
    /// <summary>
    /// Raggruppa le particelle per comune e foglio: "Capri – Fg. 12 part. 200, 201; Fg. 13 part. 41".
    /// </summary>
    public static List<string> RigheParticelle(IEnumerable<CadastralRef> refs, Comuni comuni)
    {
        var righe = new List<string>();
        foreach (var gc in refs.GroupBy(r => r.CodiceComune).OrderBy(g => g.Key))
        {
            var nome = comuni.ByCode(gc.Key)?.Nome ?? gc.Key;
            var parti = gc.GroupBy(r => (r.Sezione, r.FoglioLabel, r.Foglio))
                          .OrderBy(g => g.Key.Sezione).ThenBy(g => g.Key.Foglio).ThenBy(g => g.Key.FoglioLabel)
                          .Select(g => $"{(g.Key.Sezione != "" ? "Sez. " + g.Key.Sezione + " " : "")}Fg. {g.Key.FoglioLabel} part. " +
                                       string.Join(", ", g.Select(r => r.Particella).Distinct().OrderBy(p => p, ParticellaComparer.Instance)));
            righe.Add($"{nome} – {string.Join("; ", parti)}");
        }
        return righe;
    }

    public static List<string> Costruisci(IEnumerable<CadastralRef> selezione, Comuni comuni, int scala, int zone,
        string fondo, string redattoDa, DateTime data)
    {
        var r = new List<string> { "ESTRATTO CARTOGRAFICO CATASTALE" };
        var sel = selezione.ToList();
        if (sel.Count > 0) r.AddRange(RigheParticelle(sel, comuni));
        r.Add($"Scala 1:{scala.ToString("N0", CultureInfo.GetCultureInfo("it-IT"))}");
        r.Add($"Coordinate: ETRS89/RDN2008 UTM {zone}N (EPSG:{Crs.EtrsUtmEpsg(zone)})");
        r.Add($"Data: {data:dd/MM/yyyy}");
        if (!string.IsNullOrWhiteSpace(fondo)) r.Add($"Fondo: {fondo}");
        if (!string.IsNullOrWhiteSpace(redattoDa)) r.Add($"Redatto da: {redattoDa.Trim()}");
        r.Add("Documento senza valore legale – per usi ufficiali richiedere l'estratto di mappa all'Agenzia delle Entrate");
        return r;
    }

    private sealed class ParticellaComparer : IComparer<string?>
    {
        public static readonly ParticellaComparer Instance = new();
        public int Compare(string? a, string? b)
        {
            bool na = int.TryParse(a, out var ia), nb = int.TryParse(b, out var ib);
            if (na && nb) return ia.CompareTo(ib);
            if (na) return -1;
            if (nb) return 1;
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
