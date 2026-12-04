using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace CadastralMap.Core.Geo;

/// <summary>Riferimento delle quote di un modello del terreno.</summary>
public enum RiferimentoQuote { Sconosciuto, OrtometricaItalia, Egm96, Egm2008, Ellissoidica }

/// <summary>
/// Miglioria proposta da Claude: modello digitale del terreno su griglia regolare, letto da file locali:
/// TINITALY (INGV, .asc o GeoTIFF, UTM 32N, quote ortometriche), Copernicus GLO-30 (GeoTIFF geografico, EGM2008),
/// SRTM (.hgt, EGM96) e altri GeoTIFF/ASC. Quote interpolate in modo bilineare, celle senza dato escluse.
/// </summary>
public sealed class Dem
{
    public string Nome { get; init; } = "";
    /// <summary>0 = coordinate geografiche (gradi, X = longitudine); altrimenti fuso UTM nord (ETRS89/WGS84).</summary>
    public int ZonaUtm { get; init; }
    /// <summary>Bordo ovest e bordo nord della prima cella (angolo, non centro).</summary>
    public double X0 { get; init; }
    public double Y0 { get; init; }
    public double Dx { get; init; }
    public double Dy { get; init; }
    public int Nx { get; init; }
    public int Ny { get; init; }
    public float[] Z { get; init; } = Array.Empty<float>();
    public RiferimentoQuote Riferimento { get; set; }

    public static string NomeRiferimento(RiferimentoQuote r) => r switch
    {
        RiferimentoQuote.OrtometricaItalia => "quote ortometriche italiane (Genova 1942)",
        RiferimentoQuote.Egm96 => "geoide EGM96",
        RiferimentoQuote.Egm2008 => "geoide EGM2008",
        RiferimentoQuote.Ellissoidica => "quote ellissoidiche",
        _ => "riferimento non noto",
    };

    /// <summary>Lato della cella in metri (circa, per i DEM geografici).</summary>
    public double PassoMetri => ZonaUtm > 0 ? Dx : Dx * 111320 * Math.Cos((Y0 - Ny * Dy / 2) * Math.PI / 180);

    /// <summary>Ingombro in gradi (lon min, lat min, lon max, lat max).</summary>
    public (double LonMin, double LatMin, double LonMax, double LatMax) Ingombro()
    {
        if (ZonaUtm == 0) return (X0, Y0 - Ny * Dy, X0 + Nx * Dx, Y0);
        var p = new[] { (X0, Y0), (X0 + Nx * Dx, Y0), (X0, Y0 - Ny * Dy), (X0 + Nx * Dx, Y0 - Ny * Dy) }.Select(q => Crs.FromUtm(ZonaUtm, q.Item1, q.Item2)).ToList();
        return (p.Min(q => q.Lon), p.Min(q => q.Lat), p.Max(q => q.Lon), p.Max(q => q.Lat));
    }

    /// <summary>Quota nel punto (gradi ETRF2000/WGS84), o null fuori dal modello o su celle senza dato.</summary>
    public double? Quota(double lat, double lon)
    {
        double x, y;
        if (ZonaUtm == 0) { x = lon; y = lat; } else { (x, y) = Crs.ToUtm(ZonaUtm, lat, lon); }
        // centri delle celle
        double fx = (x - X0) / Dx - 0.5, fy = (Y0 - y) / Dy - 0.5;
        if (fx < -0.5 || fy < -0.5 || fx > Nx - 0.5 || fy > Ny - 0.5) return null;
        fx = Math.Clamp(fx, 0, Nx - 1); fy = Math.Clamp(fy, 0, Ny - 1);
        int x0 = Math.Min((int)fx, Math.Max(0, Nx - 2)), y0 = Math.Min((int)fy, Math.Max(0, Ny - 2));
        int x1 = Math.Min(x0 + 1, Nx - 1), y1 = Math.Min(y0 + 1, Ny - 1);
        double tx = fx - x0, ty = fy - y0;
        double a = Z[y0 * Nx + x0], b = Z[y0 * Nx + x1], c = Z[y1 * Nx + x0], d = Z[y1 * Nx + x1];
        if (float.IsNaN((float)a) || float.IsNaN((float)b) || float.IsNaN((float)c) || float.IsNaN((float)d))
        {
            // vicino più prossimo se manca uno dei quattro
            int xn = tx < 0.5 ? x0 : x1, yn = ty < 0.5 ? y0 : y1;
            float v = Z[yn * Nx + xn];
            return float.IsNaN(v) ? null : v;
        }
        return (1 - ty) * ((1 - tx) * a + tx * b) + ty * ((1 - tx) * c + tx * d);
    }

    // ------------------------------------------------------------------ lettura

    /// <summary>Legge un DEM dal file: .asc (ESRI ASCII), .hgt (SRTM), .tif/.tiff (GeoTIFF), anche dentro uno .zip.</summary>
    public static Dem Leggi(string path, int zonaPredefinita = 32)
    {
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var z = ZipFile.OpenRead(path);
            var e = z.Entries.FirstOrDefault(x => Regex.IsMatch(x.Name, @"\.(tif|tiff|asc|hgt)$", RegexOptions.IgnoreCase))
                ?? throw new InvalidDataException("Nello zip non c'è un DEM (.tif, .asc, .hgt).");
            using var s = e.Open();
            var ms = new MemoryStream();
            s.CopyTo(ms);
            return Leggi(ms.ToArray(), e.Name, zonaPredefinita);
        }
        return Leggi(File.ReadAllBytes(path), Path.GetFileName(path), zonaPredefinita);
    }

    public static Dem Leggi(byte[] dati, string nome, int zonaPredefinita = 32)
    {
        var ext = Path.GetExtension(nome).ToLowerInvariant();
        if (ext == ".hgt") return LeggiHgt(dati, nome);
        bool tiff = dati.Length > 8 && ((dati[0] == 'I' && dati[1] == 'I') || (dati[0] == 'M' && dati[1] == 'M'));
        if (!tiff && (ext == ".asc" || (dati.Length > 5 && char.IsLetter((char)dati[0])))) return LeggiAsc(dati, nome, zonaPredefinita);
        return LeggiGeoTiff(dati, nome);
    }

    /// <summary>SRTM .hgt: nome N40E014.hgt, 3601×3601 (1") o 1201×1201 (3"), interi 16 bit big-endian, −32768 = senza dato.</summary>
    public static Dem LeggiHgt(byte[] d, string nome)
    {
        var m = Regex.Match(Path.GetFileNameWithoutExtension(nome), @"([NS])(\d{2})([EW])(\d{3})", RegexOptions.IgnoreCase);
        if (!m.Success) throw new InvalidDataException("Il nome del file .hgt deve indicare l'angolo sud-ovest (es. N40E014.hgt).");
        int lat = int.Parse(m.Groups[2].Value) * (m.Groups[1].Value.ToUpperInvariant() == "S" ? -1 : 1);
        int lon = int.Parse(m.Groups[4].Value) * (m.Groups[3].Value.ToUpperInvariant() == "W" ? -1 : 1);
        int n = (int)Math.Round(Math.Sqrt(d.Length / 2.0));
        if (n * n * 2 != d.Length) throw new InvalidDataException("Dimensione del file .hgt non valida.");
        var z = new float[n * n];
        for (int i = 0; i < z.Length; i++)
        {
            short v = BinaryPrimitives.ReadInt16BigEndian(d.AsSpan(i * 2));
            z[i] = v == short.MinValue ? float.NaN : v;
        }
        double passo = 1.0 / (n - 1);
        // nei .hgt i valori sono sui nodi (dall'angolo nord-ovest): il bordo della "cella" è mezzo passo prima
        return new Dem { Nome = nome, ZonaUtm = 0, X0 = lon - passo / 2, Y0 = lat + 1 + passo / 2, Dx = passo, Dy = passo, Nx = n, Ny = n, Z = z, Riferimento = RiferimentoQuote.Egm96 };
    }

    /// <summary>ESRI ASCII grid (TINITALY): testata ncols, nrows, xllcorner/xllcenter, yllcorner/yllcenter, cellsize, NODATA_value.</summary>
    public static Dem LeggiAsc(byte[] d, string nome, int zona)
    {
        using var r = new StreamReader(new MemoryStream(d));
        var t = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        string? riga;
        var primaDati = "";
        while ((riga = r.ReadLine()) != null)
        {
            var c = riga.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (c.Length == 2 && char.IsLetter(c[0][0])) { t[c[0]] = double.Parse(c[1], CultureInfo.InvariantCulture); continue; }
            primaDati = riga; break;
        }
        if (!t.TryGetValue("ncols", out var nc) || !t.TryGetValue("nrows", out var nr) || !t.TryGetValue("cellsize", out var cs))
            throw new InvalidDataException("Testata ESRI ASCII incompleta (ncols, nrows, cellsize).");
        int nx = (int)nc, ny = (int)nr;
        double xl = t.TryGetValue("xllcorner", out var xc) ? xc : t["xllcenter"] - cs / 2;
        double yl = t.TryGetValue("yllcorner", out var yc) ? yc : t["yllcenter"] - cs / 2;
        double nodata = t.TryGetValue("nodata_value", out var nd) ? nd : -9999;
        var z = new float[nx * ny];
        int k = 0;
        void Aggiungi(string s)
        {
            foreach (var v in s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (k >= z.Length) return;
                double f = double.Parse(v, CultureInfo.InvariantCulture);
                z[k++] = Math.Abs(f - nodata) < 1e-6 ? float.NaN : (float)f;
            }
        }
        Aggiungi(primaDati);
        while (k < z.Length && (riga = r.ReadLine()) != null) Aggiungi(riga);
        if (k < z.Length) throw new InvalidDataException("File ESRI ASCII troncato.");
        bool geografico = Math.Abs(xl) <= 180 && Math.Abs(yl) <= 90 && cs < 1;
        return new Dem
        {
            Nome = nome, ZonaUtm = geografico ? 0 : zona, X0 = xl, Y0 = yl + ny * cs, Dx = cs, Dy = cs, Nx = nx, Ny = ny, Z = z,
            Riferimento = geografico ? RiferimentoQuote.Sconosciuto : RiferimentoQuote.OrtometricaItalia,
        };
    }

    /// <summary>
    /// GeoTIFF essenziale: una banda, a strisce o a tasselli, senza compressione, Deflate o LZW, predittore orizzontale
    /// o a virgola mobile; interi 8/16/32 bit o float32/64. Georeferenziazione da ModelPixelScale + ModelTiepoint e
    /// GeoKey (EPSG 4326/4258/4979 geografico, 326xx/258xx/68xx UTM nord). Valore senza dato dal tag GDAL_NODATA.
    /// </summary>
    public static Dem LeggiGeoTiff(byte[] d, string nome)
    {
        bool le = d[0] == 'I' && d[1] == 'I';
        if (!le && !(d[0] == 'M' && d[1] == 'M')) throw new InvalidDataException("Non è un file TIFF.");
        ushort U16(long o) => le ? BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan((int)o)) : BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan((int)o));
        uint U32(long o) => le ? BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan((int)o)) : BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan((int)o));
        ulong U64(long o) => le ? BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan((int)o)) : BinaryPrimitives.ReadUInt64BigEndian(d.AsSpan((int)o));
        double F64(long o) => BitConverter.Int64BitsToDouble((long)U64(o));
        int versione = U16(2);
        bool big = versione == 43;
        if (versione != 42 && !big) throw new InvalidDataException("Versione TIFF non riconosciuta.");
        long ifd = big ? (long)U64(8) : U32(4);
        int nTag = big ? (int)U64(ifd) : U16(ifd);
        long p0 = ifd + (big ? 8 : 2);
        int lt = big ? 20 : 12;
        var tag = new Dictionary<int, (int Tipo, long N, long Off)>();
        for (int i = 0; i < nTag; i++)
        {
            long o = p0 + i * lt;
            int id = U16(o), tipo = U16(o + 2);
            long n = big ? (long)U64(o + 4) : U32(o + 4);
            int dim = tipo switch { 1 or 2 or 6 or 7 => 1, 3 or 8 => 2, 4 or 9 or 11 or 13 => 4, _ => 8 };
            long campo = o + (big ? 12 : 8);
            long off = n * dim <= (big ? 8 : 4) ? campo : big ? (long)U64(campo) : U32(campo);
            tag[id] = (tipo, n, off);
        }
        long[] Valori(int id)
        {
            if (!tag.TryGetValue(id, out var t)) return Array.Empty<long>();
            var v = new long[t.N];
            for (int i = 0; i < t.N; i++)
                v[i] = t.Tipo switch { 1 or 2 or 6 or 7 => d[t.Off + i], 3 or 8 => U16(t.Off + i * 2), 16 or 17 => (long)U64(t.Off + i * 8), _ => U32(t.Off + i * 4) };
            return v;
        }
        double[] Doppi(int id)
        {
            if (!tag.TryGetValue(id, out var t)) return Array.Empty<double>();
            var v = new double[t.N];
            for (int i = 0; i < t.N; i++) v[i] = F64(t.Off + i * 8);
            return v;
        }
        long Uno(int id, long def) { var v = Valori(id); return v.Length > 0 ? v[0] : def; }
        int w = (int)Uno(256, 0), h = (int)Uno(257, 0);
        int bps = (int)Uno(258, 8), comp = (int)Uno(259, 1), spp = (int)Uno(277, 1), pred = (int)Uno(317, 1), sf = (int)Uno(339, 1);
        int planar = (int)Uno(284, 1);
        if (w <= 0 || h <= 0) throw new InvalidDataException("TIFF senza dimensioni.");
        if (comp is not (1 or 5 or 8 or 32946)) throw new InvalidDataException($"Compressione TIFF {comp} non gestita (servono nessuna, LZW o Deflate).");
        if ((long)w * h > 200_000_000) throw new InvalidDataException("DEM troppo grande.");
        int bpc = bps / 8;
        bool tasselli = tag.ContainsKey(322);
        int tw = tasselli ? (int)Uno(322, w) : w, th = tasselli ? (int)Uno(323, h) : (int)Uno(278, h);
        var offs = Valori(tasselli ? 324 : 273); var lens = Valori(tasselli ? 325 : 279);
        int perRiga = tasselli ? (w + tw - 1) / tw : 1;
        int pixPerBlocco = spp == 1 || planar == 2 ? 1 : spp;
        var z = new float[w * h];
        Array.Fill(z, float.NaN);
        double? nodata = null;
        if (tag.TryGetValue(42113, out var tn))
        {
            var s = System.Text.Encoding.ASCII.GetString(d, (int)tn.Off, (int)tn.N).Trim('\0', ' ');
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var nv)) nodata = nv;
        }
        int blocchi = planar == 2 ? offs.Length / Math.Max(1, spp) : offs.Length;
        for (int b = 0; b < blocchi; b++)
        {
            var raw = d.AsSpan((int)offs[b], (int)lens[b]).ToArray();
            byte[] dat = comp switch
            {
                8 or 32946 => Inflate(raw),
                5 => Lzw(raw),
                _ => raw,
            };
            int bx = tasselli ? (b % perRiga) * tw : 0, by = tasselli ? (b / perRiga) * th : b * th;
            int righe = Math.Min(th, h - by), larghezza = tasselli ? tw : w;
            int passoRiga = larghezza * bpc * pixPerBlocco;
            if (pred == 2 && bpc <= 4)
                for (int r = 0; r < righe; r++) PredittoreOrizzontale(dat, r * passoRiga, larghezza, bpc, pixPerBlocco, le);
            if (pred == 3) dat = PredittoreVirgolaMobile(dat, righe, larghezza * pixPerBlocco, bpc);
            for (int r = 0; r < righe; r++)
            {
                int y = by + r;
                for (int c = 0; c < larghezza; c++)
                {
                    int x = bx + c;
                    if (x >= w) break;
                    int o = r * passoRiga + c * bpc * pixPerBlocco;
                    if (o + bpc > dat.Length) break;
                    double v = (sf, bpc) switch
                    {
                        (3, 4) => pred == 3 ? BinaryPrimitives.ReadSingleBigEndian(dat.AsSpan(o)) : le ? BinaryPrimitives.ReadSingleLittleEndian(dat.AsSpan(o)) : BinaryPrimitives.ReadSingleBigEndian(dat.AsSpan(o)),
                        (3, 8) => pred == 3 ? BinaryPrimitives.ReadDoubleBigEndian(dat.AsSpan(o)) : le ? BinaryPrimitives.ReadDoubleLittleEndian(dat.AsSpan(o)) : BinaryPrimitives.ReadDoubleBigEndian(dat.AsSpan(o)),
                        (2, 2) => le ? BinaryPrimitives.ReadInt16LittleEndian(dat.AsSpan(o)) : BinaryPrimitives.ReadInt16BigEndian(dat.AsSpan(o)),
                        (2, 4) => le ? BinaryPrimitives.ReadInt32LittleEndian(dat.AsSpan(o)) : BinaryPrimitives.ReadInt32BigEndian(dat.AsSpan(o)),
                        (_, 1) => dat[o],
                        (_, 2) => le ? BinaryPrimitives.ReadUInt16LittleEndian(dat.AsSpan(o)) : BinaryPrimitives.ReadUInt16BigEndian(dat.AsSpan(o)),
                        (_, 4) => le ? BinaryPrimitives.ReadUInt32LittleEndian(dat.AsSpan(o)) : BinaryPrimitives.ReadUInt32BigEndian(dat.AsSpan(o)),
                        _ => double.NaN,
                    };
                    if (nodata is double nd && (Math.Abs(v - nd) < 1e-6 || (double.IsNaN(nd) && double.IsNaN(v)))) v = double.NaN;
                    if (v < -1e30 || v > 1e30) v = double.NaN;
                    z[y * w + x] = (float)v;
                }
            }
        }
        // georeferenziazione
        var scala = Doppi(33550); var tie = Doppi(33922);
        if (scala.Length < 2 || tie.Length < 6) throw new InvalidDataException("Il TIFF non è georeferenziato (mancano ModelPixelScale e ModelTiepoint).");
        var chiavi = Valori(34735);
        int epsgProj = 0, epsgGeo = 0, raster = 1;
        for (int i = 4; i + 3 < chiavi.Length; i += 4)
        {
            int k = (int)chiavi[i], loc = (int)chiavi[i + 1], val = (int)chiavi[i + 3];
            if (loc != 0) continue;
            if (k == 3072) epsgProj = val;
            if (k == 2048) epsgGeo = val;
            if (k == 1025) raster = val;
        }
        int zona = 0;
        if (epsgProj != 0)
        {
            if (epsgProj is >= 32601 and <= 32660) zona = epsgProj - 32600;
            else if (epsgProj is >= 25828 and <= 25838) zona = epsgProj - 25800;
            else if (epsgProj is >= 6706 and <= 6708) zona = epsgProj - 6706 + 32;     // RDN2008 / UTM 32-34
            else if (epsgProj is 7791 or 7792 or 7793) zona = epsgProj - 7791 + 32;    // RDN2008 / UTM 32-34 (N-E)
            else if (epsgProj is 3044 or 3045 or 3046) zona = epsgProj - 3044 + 32;    // ETRS89 / UTM 32-34 (N-E)
            else throw new InvalidDataException($"Sistema EPSG:{epsgProj} non gestito (servono coordinate geografiche o UTM nord).");
        }
        else if (epsgGeo == 0 && Math.Abs(tie[3]) > 360) throw new InvalidDataException("Sistema di riferimento del TIFF non indicato.");
        double dx = scala[0], dy = scala[1];
        double x0 = tie[3] - tie[0] * dx, y0 = tie[4] + tie[1] * dy;
        if (raster == 2) { x0 -= dx / 2; y0 += dy / 2; } // PixelIsPoint
        var rif = zona == 0 ? RiferimentoQuote.Sconosciuto : RiferimentoQuote.OrtometricaItalia;
        if (Regex.IsMatch(nome, "Copernicus|DSM_COG|GLO-?30|GLO-?90", RegexOptions.IgnoreCase)) rif = RiferimentoQuote.Egm2008;
        else if (Regex.IsMatch(nome, @"srtm|^[ns]\d{2}_?[ew]\d{3}", RegexOptions.IgnoreCase)) rif = RiferimentoQuote.Egm96;
        return new Dem { Nome = nome, ZonaUtm = zona, X0 = x0, Y0 = y0, Dx = dx, Dy = dy, Nx = w, Ny = h, Z = z, Riferimento = rif };
    }

    private static byte[] Inflate(byte[] raw)
    {
        using var ms = new MemoryStream(raw);
        using var z = new ZLibStream(ms, CompressionMode.Decompress);
        using var o = new MemoryStream();
        z.CopyTo(o);
        return o.ToArray();
    }

    /// <summary>Decompressione LZW del TIFF (codici da 9 a 12 bit, MSB prima).</summary>
    private static byte[] Lzw(byte[] raw)
    {
        var o = new List<byte>(raw.Length * 3);
        var dict = new List<byte[]>(4096);
        void Reset() { dict.Clear(); for (int i = 0; i < 256; i++) dict.Add(new[] { (byte)i }); dict.Add(Array.Empty<byte>()); dict.Add(Array.Empty<byte>()); }
        Reset();
        int bit = 0, lung = 9; byte[]? prec = null;
        while (true)
        {
            if (bit + lung > raw.Length * 8) break;
            int code = 0;
            for (int i = 0; i < lung; i++) { code = (code << 1) | ((raw[(bit + i) >> 3] >> (7 - ((bit + i) & 7))) & 1); }
            bit += lung;
            if (code == 257) break;
            if (code == 256) { Reset(); lung = 9; prec = null; continue; }
            byte[] cur;
            if (code < dict.Count) cur = dict[code];
            else if (prec != null) { cur = new byte[prec.Length + 1]; prec.CopyTo(cur, 0); cur[^1] = prec[0]; }
            else break;
            o.AddRange(cur);
            if (prec != null) { var nv = new byte[prec.Length + 1]; prec.CopyTo(nv, 0); nv[^1] = cur[0]; dict.Add(nv); }
            prec = cur;
            if (dict.Count + 1 >= (1 << lung) && lung < 12) lung++;
        }
        return o.ToArray();
    }

    private static void PredittoreOrizzontale(byte[] d, int inizio, int larghezza, int bpc, int spp, bool le)
    {
        int n = larghezza * spp;
        for (int i = spp; i < n; i++)
        {
            int o = inizio + i * bpc, p = inizio + (i - spp) * bpc;
            if (o + bpc > d.Length) return;
            switch (bpc)
            {
                case 1: d[o] = (byte)(d[o] + d[p]); break;
                case 2:
                {
                    ushort a = le ? BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o)) : BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(o));
                    ushort b = le ? BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(p)) : BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(p));
                    ushort s = (ushort)(a + b);
                    if (le) BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(o), s); else BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(o), s);
                    break;
                }
                case 4:
                {
                    uint a = le ? BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o)) : BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(o));
                    uint b = le ? BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p)) : BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(p));
                    uint s = a + b;
                    if (le) BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(o), s); else BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(o), s);
                    break;
                }
            }
        }
    }

    /// <summary>Predittore 3 (virgola mobile): differenze sui byte, poi byte riordinati per piani (il risultato è big-endian).</summary>
    private static byte[] PredittoreVirgolaMobile(byte[] d, int righe, int campioni, int bpc)
    {
        var o = new byte[d.Length];
        int lr = campioni * bpc;
        for (int r = 0; r < righe; r++)
        {
            int s = r * lr;
            if (s + lr > d.Length) break;
            for (int i = 1; i < lr; i++) d[s + i] = (byte)(d[s + i] + d[s + i - 1]);
            for (int c = 0; c < campioni; c++)
                for (int b = 0; b < bpc; b++)
                    o[s + c * bpc + b] = d[s + b * campioni + c];
        }
        return o;
    }

    // ------------------------------------------------------------------ elaborazioni

    /// <summary>Profilo lungo una spezzata (gradi): distanza progressiva (m) e quota ogni <paramref name="passo"/> metri.</summary>
    public List<(double Distanza, double? Quota, double Lat, double Lon)> Profilo(IReadOnlyList<(double Lat, double Lon)> linea, double passo)
    {
        var l = new List<(double, double?, double, double)>();
        double prog = 0;
        for (int i = 1; i < linea.Count; i++)
        {
            var a = linea[i - 1]; var b = linea[i];
            double km = Math.Cos((a.Lat + b.Lat) / 2 * Math.PI / 180);
            double dx = (b.Lon - a.Lon) * 111320 * km, dy = (b.Lat - a.Lat) * 110574;
            double lung = Math.Sqrt(dx * dx + dy * dy);
            int n = Math.Max(1, (int)Math.Ceiling(lung / passo));
            for (int k = i == 1 ? 0 : 1; k <= n; k++)
            {
                double t = (double)k / n;
                double la = a.Lat + (b.Lat - a.Lat) * t, lo = a.Lon + (b.Lon - a.Lon) * t;
                l.Add((prog + lung * t, Quota(la, lo), la, lo));
            }
            prog += lung;
        }
        return l;
    }

    /// <summary>Ombreggiatura (0–255) da quote su una griglia regolare (luce da nord-ovest a 45°).</summary>
    public static byte Ombra(double zN, double zS, double zE, double zO, double passoX, double passoY)
    {
        double dzdx = (zE - zO) / (2 * passoX), dzdy = (zN - zS) / (2 * passoY);
        double slope = Math.Atan(Math.Sqrt(dzdx * dzdx + dzdy * dzdy));
        double aspect = Math.Atan2(dzdy, -dzdx);
        const double zen = 45 * Math.PI / 180, az = 315 * Math.PI / 180;
        double azMat = Math.PI / 2 - az; // da azimut geografico ad angolo matematico
        double v = Math.Cos(zen) * Math.Cos(slope) + Math.Sin(zen) * Math.Sin(slope) * Math.Cos(azMat - aspect);
        return (byte)Math.Clamp(v * 255, 0, 255);
    }

    /// <summary>
    /// Curve di livello con il metodo dei quadrati (marching squares) su una griglia di quote:
    /// restituisce i segmenti in coordinate di griglia (colonna, riga) per ogni quota multipla di <paramref name="equidistanza"/>.
    /// </summary>
    public static List<(double Quota, double X1, double Y1, double X2, double Y2)> Curve(double?[,] g, double equidistanza)
    {
        var l = new List<(double, double, double, double, double)>();
        int ny = g.GetLength(0), nx = g.GetLength(1);
        double min = double.MaxValue, max = double.MinValue;
        foreach (var v in g) if (v is double q) { min = Math.Min(min, q); max = Math.Max(max, q); }
        if (min > max || equidistanza <= 0) return l;
        for (double q = Math.Ceiling(min / equidistanza) * equidistanza; q <= max; q += equidistanza)
        {
            for (int y = 0; y < ny - 1; y++)
                for (int x = 0; x < nx - 1; x++)
                {
                    if (g[y, x] is not double a || g[y, x + 1] is not double b || g[y + 1, x + 1] is not double c || g[y + 1, x] is not double d) continue;
                    var p = new List<(double, double)>(4);
                    void Lato(double va, double vb, double xa, double ya, double xb, double yb)
                    {
                        if ((va < q) == (vb < q)) return;
                        double t = (q - va) / (vb - va);
                        p.Add((xa + (xb - xa) * t, ya + (yb - ya) * t));
                    }
                    Lato(a, b, x, y, x + 1, y);
                    Lato(b, c, x + 1, y, x + 1, y + 1);
                    Lato(c, d, x + 1, y + 1, x, y + 1);
                    Lato(d, a, x, y + 1, x, y);
                    if (p.Count >= 2) l.Add((q, p[0].Item1, p[0].Item2, p[1].Item1, p[1].Item2));
                    if (p.Count == 4) l.Add((q, p[2].Item1, p[2].Item2, p[3].Item1, p[3].Item2));
                }
        }
        return l;
    }
}
