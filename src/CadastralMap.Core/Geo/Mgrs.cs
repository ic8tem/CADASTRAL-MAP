using System.Text.RegularExpressions;

namespace CadastralMap.Core.Geo;

/// <summary>
/// Miglioria proposta da Claude: riferimento MGRS (Military Grid Reference System, quello delle carte IGM e della
/// protezione civile) da e verso coordinate geografiche, sul fuso UTM standard (ellissoide GRS80/WGS84). Schema delle
/// lettere dei quadrati di 100 km come nella libreria proj4js/mgrs (MIT); codice scritto da capo. Solo emisfero nord.
/// </summary>
public static class Mgrs
{
    private const string Bande = "CDEFGHJKLMNPQRSTUVWX";
    private const string Righe = "ABCDEFGHJKLMNPQRSTUV";
    private static readonly string[] Colonne = { "STUVWXYZ", "ABCDEFGH", "JKLMNPQR" }; // fuso % 3 = 0, 1, 2

    public static char Banda(double lat) => lat >= 84 || lat < -80 ? 'Z' : Bande[Math.Min(19, (int)Math.Floor((lat + 80) / 8))];

    /// <summary>Riferimento MGRS con <paramref name="cifre"/> cifre per coordinata (5 = metro, 0 = solo il quadrato di 100 km).</summary>
    public static string Da(double lat, double lon, int cifre = 5)
    {
        if (lat < 0 || lat >= 84) throw new ArgumentOutOfRangeException(nameof(lat), "MGRS gestito solo tra 0° e 84° nord.");
        int zona = Math.Clamp((int)Math.Floor((lon + 180) / 6) + 1, 1, 60);
        // eccezioni di Norvegia e Svalbard
        if (lat >= 56 && lat < 64 && lon >= 3 && lon < 12) zona = 32;
        if (lat >= 72 && lon >= 0 && lon < 42) zona = lon < 9 ? 31 : lon < 21 ? 33 : lon < 33 ? 35 : lon < 42 ? 37 : zona;
        var (e, n) = Crs.ToUtm(zona, lat, lon);
        e = Math.Floor(e); n = Math.Floor(n);
        int col = (int)Math.Floor(e / 100000), riga = (int)Math.Floor(n / 100000) % 20;
        char lc = Colonne[zona % 3][col - 1];
        char lr = Righe[(riga + (zona % 2 == 0 ? 5 : 0)) % 20];
        cifre = Math.Clamp(cifre, 0, 5);
        string Cf(double v) => cifre == 0 ? "" : ((int)(v % 100000)).ToString("D5")[..cifre];
        return $"{zona}{Banda(lat)}{lc}{lr}{Cf(e)}{Cf(n)}";
    }

    /// <summary>Centro del riquadro indicato da un riferimento MGRS (es. "33TVF 4520 2810" o "33TVF45202810"), o null.</summary>
    public static (double Lat, double Lon)? Leggi(string testo)
    {
        var m = Regex.Match(testo.Replace(" ", "").ToUpperInvariant(), @"^(\d{1,2})([C-HJ-NP-X])([A-HJ-NP-Z])([A-HJ-NP-V])(\d{0,10})$");
        if (!m.Success || m.Groups[5].Length % 2 != 0) return null;
        int zona = int.Parse(m.Groups[1].Value);
        if (zona < 1 || zona > 60) return null;
        char banda = m.Groups[2].Value[0];
        if (Bande.IndexOf(banda) < Bande.IndexOf('N')) return null; // solo emisfero nord
        int col = Colonne[zona % 3].IndexOf(m.Groups[3].Value[0]);
        if (col < 0) return null;
        int riga = (Righe.IndexOf(m.Groups[4].Value[0]) - (zona % 2 == 0 ? 5 : 0) + 20) % 20;
        string cf = m.Groups[5].Value;
        int k = cf.Length / 2;
        double passo = Math.Pow(10, 5 - k);
        double de = k == 0 ? 0 : int.Parse(cf[..k]) * passo, dn = k == 0 ? 0 : int.Parse(cf[k..]) * passo;
        double e = (col + 1) * 100000 + de + passo / 2;
        // il nord si ripete ogni 2000 km: si sceglie quello che cade nella banda di latitudine
        double latMin = (Bande.IndexOf(banda) * 8) - 80;
        double nMin = Crs.ToUtm(zona, latMin, zona * 6 - 183).N;
        double n = riga * 100000 + dn + passo / 2;
        while (n < nMin - 100000) n += 2_000_000;
        return Crs.FromUtm(zona, e, n);
    }
}
