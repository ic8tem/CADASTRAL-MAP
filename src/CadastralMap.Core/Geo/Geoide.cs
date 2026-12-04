using System.Globalization;
using System.Text;

namespace CadastralMap.Core.Geo;

/// <summary>
/// Miglioria proposta da Claude: ondulazione del geoide N (m) per passare dalla quota ellissoidica h (GNSS, WGS84/ETRF2000)
/// alla quota sul livello del mare H = h − N. Legge i grigliati PGM di GeographicLib (egm96-5, egm2008-2_5, …: modelli
/// EGM dell'NGA, di pubblico dominio) e ne tiene solo un ritaglio (di norma l'Italia). Interpolazione bilineare.
/// Non è il geoide ufficiale italiano ITALGEO2005 (IGM): le differenze sono dell'ordine dei decimetri.
/// Formato PGM descritto nella documentazione di GeographicLib (C. Karney); codice scritto da capo.
/// </summary>
public sealed class Geoide
{
    public string Nome { get; private set; } = "";
    public double LatNord { get; private set; }
    public double LonOvest { get; private set; }
    public double Passo { get; private set; }
    public int Colonne { get; private set; }
    public int Righe { get; private set; }
    private float[] _n = Array.Empty<float>();

    /// <summary>Ritaglio predefinito: Italia con margine.</summary>
    public static readonly (double LatMin, double LatMax, double LonMin, double LonMax) Italia = (35.0, 48.0, 6.0, 19.5);

    /// <summary>Ondulazione N (m) nel punto, o null se fuori dal ritaglio.</summary>
    public double? Ondulazione(double lat, double lon)
    {
        double fy = (LatNord - lat) / Passo, fx = (lon - LonOvest) / Passo;
        if (fx < 0 || fy < 0 || fx > Colonne - 1 || fy > Righe - 1) return null;
        int x0 = Math.Min((int)fx, Colonne - 2), y0 = Math.Min((int)fy, Righe - 2);
        double tx = fx - x0, ty = fy - y0;
        double V(int x, int y) => _n[y * Colonne + x];
        return (1 - ty) * ((1 - tx) * V(x0, y0) + tx * V(x0 + 1, y0)) + ty * ((1 - tx) * V(x0, y0 + 1) + tx * V(x0 + 1, y0 + 1));
    }

    /// <summary>Legge un grigliato PGM di GeographicLib (P5, 16 bit big-endian, commenti "# Offset" e "# Scale"; righe da nord
    /// a sud a partire da 90°, colonne da est di Greenwich a partire da 0°) e ne tiene il ritaglio indicato.</summary>
    public static Geoide DaPgm(Stream s, string nome, (double LatMin, double LatMax, double LonMin, double LonMax) ritaglio)
    {
        double offset = double.NaN, scala = double.NaN;
        string Token()
        {
            var sb = new StringBuilder();
            while (true)
            {
                int c = s.ReadByte();
                if (c < 0) throw new InvalidDataException("PGM troncato.");
                if (c == '#')
                {
                    var riga = new StringBuilder();
                    while ((c = s.ReadByte()) >= 0 && c != '\n') riga.Append((char)c);
                    var t = riga.ToString().Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    if (t.Length == 2 && t[0] == "Offset") offset = double.Parse(t[1], CultureInfo.InvariantCulture);
                    if (t.Length == 2 && t[0] == "Scale") scala = double.Parse(t[1], CultureInfo.InvariantCulture);
                    if (sb.Length > 0) return sb.ToString();
                    continue;
                }
                if (char.IsWhiteSpace((char)c)) { if (sb.Length > 0) return sb.ToString(); continue; }
                sb.Append((char)c);
            }
        }
        if (Token() != "P5") throw new InvalidDataException("Non è un file PGM binario (P5).");
        int w = int.Parse(Token(), CultureInfo.InvariantCulture), h = int.Parse(Token(), CultureInfo.InvariantCulture);
        int max = int.Parse(Token(), CultureInfo.InvariantCulture);
        if (max != 65535 || double.IsNaN(offset) || double.IsNaN(scala)) throw new InvalidDataException("PGM senza Offset/Scale di GeographicLib.");
        double passo = 360.0 / w;
        if (Math.Abs((h - 1) * passo - 180) > 1e-6) throw new InvalidDataException("Grigliato PGM con dimensioni inattese.");
        int r0 = Math.Max(0, (int)Math.Floor((90 - ritaglio.LatMax) / passo)), r1 = Math.Min(h - 1, (int)Math.Ceiling((90 - ritaglio.LatMin) / passo));
        double lonMin = ((ritaglio.LonMin % 360) + 360) % 360;
        int c0 = (int)Math.Floor(lonMin / passo), nc = (int)Math.Ceiling((ritaglio.LonMax - ritaglio.LonMin) / passo) + 2;
        var g = new Geoide { Nome = nome, Passo = passo, LatNord = 90 - r0 * passo, LonOvest = c0 * passo, Colonne = nc, Righe = r1 - r0 + 1 };
        if (g.LonOvest > 180) g.LonOvest -= 360;
        g._n = new float[g.Colonne * g.Righe];
        var riga = new byte[w * 2];
        // salta fino alla riga r0
        for (int r = 0; r <= r1; r++)
        {
            s.ReadExactly(riga);
            if (r < r0) continue;
            for (int c = 0; c < nc; c++)
            {
                int cc = (c0 + c) % w;
                int v = (riga[cc * 2] << 8) | riga[cc * 2 + 1];
                g._n[(r - r0) * nc + c] = (float)(offset + scala * v);
            }
        }
        return g;
    }

    /// <summary>Salva il ritaglio in un formato compatto (testata di testo + valori float32).</summary>
    public void Salva(Stream s)
    {
        var bw = new BinaryWriter(s, Encoding.UTF8, true);
        bw.Write("CMGEOIDE1"); bw.Write(Nome); bw.Write(LatNord); bw.Write(LonOvest); bw.Write(Passo); bw.Write(Colonne); bw.Write(Righe);
        foreach (var v in _n) bw.Write(v);
    }

    public static Geoide Leggi(Stream s)
    {
        var br = new BinaryReader(s, Encoding.UTF8, true);
        if (br.ReadString() != "CMGEOIDE1") throw new InvalidDataException("File del geoide non riconosciuto.");
        var g = new Geoide { Nome = br.ReadString(), LatNord = br.ReadDouble(), LonOvest = br.ReadDouble(), Passo = br.ReadDouble(), Colonne = br.ReadInt32(), Righe = br.ReadInt32() };
        if (g.Colonne <= 1 || g.Righe <= 1 || (long)g.Colonne * g.Righe > 50_000_000) throw new InvalidDataException("File del geoide non valido.");
        g._n = new float[g.Colonne * g.Righe];
        for (int i = 0; i < g._n.Length; i++) g._n[i] = br.ReadSingle();
        return g;
    }
}
