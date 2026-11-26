using System.Text;

namespace CadastralMap.Core.Geo;

/// <summary>
/// Grigliato NTv2 (.gsb) per la trasformazione Roma40 → ETRS89/RDN2008 ad alta precisione.
/// Il file contiene gli spostamenti (in secondi d'arco) da sommare alle coordinate del datum di partenza.
/// Le longitudini NTv2 sono positive verso OVEST.
/// </summary>
public sealed class Ntv2Grid
{
    private sealed class SubGrid
    {
        public string Name = "";
        public double SLat, NLat, ELong, WLong, LatInc, LongInc; // secondi
        public int Rows, Cols;
        public float[] LatShift = Array.Empty<float>();
        public float[] LonShift = Array.Empty<float>();
    }

    private readonly List<SubGrid> _grids = new();
    public string FileName { get; }

    private Ntv2Grid(string fileName) { FileName = fileName; }

    public static Ntv2Grid Load(string path)
    {
        var g = new Ntv2Grid(Path.GetFileName(path));
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);
        // intestazione generale: 11 record da 16 byte
        bool littleEndian = true;
        var header = new Dictionary<string, byte[]>();
        for (int i = 0; i < 11; i++)
        {
            string key = Encoding.ASCII.GetString(br.ReadBytes(8)).Trim();
            byte[] val = br.ReadBytes(8);
            header[key] = val;
        }
        int numFile = BitConverter.ToInt32(header["NUM_FILE"], 0);
        if (numFile <= 0 || numFile > 1000)
        {
            littleEndian = false;
            numFile = ReadInt(header["NUM_FILE"], littleEndian);
        }
        for (int s = 0; s < numFile; s++)
        {
            var sg = new SubGrid();
            var sh = new Dictionary<string, byte[]>();
            for (int i = 0; i < 11; i++)
            {
                string key = Encoding.ASCII.GetString(br.ReadBytes(8)).Trim();
                sh[key] = br.ReadBytes(8);
            }
            sg.Name = Encoding.ASCII.GetString(sh["SUB_NAME"]).Trim();
            sg.SLat = ReadDouble(sh["S_LAT"], littleEndian);
            sg.NLat = ReadDouble(sh["N_LAT"], littleEndian);
            sg.ELong = ReadDouble(sh["E_LONG"], littleEndian);
            sg.WLong = ReadDouble(sh["W_LONG"], littleEndian);
            sg.LatInc = ReadDouble(sh["LAT_INC"], littleEndian);
            sg.LongInc = ReadDouble(sh["LONG_INC"], littleEndian);
            int count = ReadInt(sh["GS_COUNT"], littleEndian);
            sg.Rows = (int)Math.Round((sg.NLat - sg.SLat) / sg.LatInc) + 1;
            sg.Cols = (int)Math.Round((sg.WLong - sg.ELong) / sg.LongInc) + 1;
            sg.LatShift = new float[count];
            sg.LonShift = new float[count];
            for (int k = 0; k < count; k++)
            {
                sg.LatShift[k] = ReadFloat(br.ReadBytes(4), littleEndian);
                sg.LonShift[k] = ReadFloat(br.ReadBytes(4), littleEndian);
                br.ReadBytes(8); // accuratezze
            }
            g._grids.Add(sg);
        }
        if (g._grids.Count == 0) throw new InvalidDataException("Il grigliato non contiene sottogriglie.");
        return g;
    }

    /// <summary>Spostamento (gradi) da sommare a lat/lon del datum di partenza; null se fuori copertura.</summary>
    public (double DLat, double DLon)? Shift(double latDeg, double lonDeg)
    {
        double lat = latDeg * 3600.0, lonW = -lonDeg * 3600.0;
        // si preferisce la sottogriglia con passo più fine che contiene il punto
        SubGrid? best = null;
        foreach (var sg in _grids)
        {
            if (lat < sg.SLat || lat > sg.NLat || lonW < sg.ELong || lonW > sg.WLong) continue;
            if (best == null || sg.LatInc < best.LatInc) best = sg;
        }
        if (best == null) return null;
        double fr = (lat - best.SLat) / best.LatInc;
        double fc = (lonW - best.ELong) / best.LongInc;
        int r = Math.Min((int)Math.Floor(fr), best.Rows - 2);
        int c = Math.Min((int)Math.Floor(fc), best.Cols - 2);
        if (r < 0 || c < 0) return null;
        double y = fr - r, x = fc - c;
        int i00 = r * best.Cols + c, i01 = i00 + 1, i10 = i00 + best.Cols, i11 = i10 + 1;
        double Bil(float[] a) => a[i00] * (1 - x) * (1 - y) + a[i01] * x * (1 - y) + a[i10] * (1 - x) * y + a[i11] * x * y;
        double dLat = Bil(best.LatShift) / 3600.0;
        double dLonW = Bil(best.LonShift) / 3600.0;
        return (dLat, -dLonW);
    }

    private static double ReadDouble(byte[] b, bool le) { if (le != BitConverter.IsLittleEndian) Array.Reverse(b); return BitConverter.ToDouble(b, 0); }
    private static int ReadInt(byte[] b, bool le) { var c = (byte[])b.Clone(); if (le != BitConverter.IsLittleEndian) Array.Reverse(c, 0, 4); return BitConverter.ToInt32(c, 0); }
    private static float ReadFloat(byte[] b, bool le) { if (le != BitConverter.IsLittleEndian) Array.Reverse(b); return BitConverter.ToSingle(b, 0); }
}
