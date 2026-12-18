using CadastralMap.Core.Geo;

namespace CadastralMap.Core.Catasto;

/// <summary>
/// Elaborazione dell'immagine di un originale d'impianto per affiancarlo ai fogli vicini: ritaglio sul bordo del foglio
/// (maschera) e carta trasparente (resta l'inchiostro). Lavora sui pixel RGBA non premoltiplicati.
/// </summary>
public static class ElaborazioneOi
{
    /// <summary>
    /// Imposta l'alfa di ogni pixel: 0 fuori dalla <paramref name="maschera"/> (un byte per pixel, 0 = fuori), e con
    /// <paramref name="cartaTrasparente"/> trasparente la carta e opaco l'inchiostro, con una sfumatura tra i due.
    /// Restituisce la luminosità mediana usata come colore della carta.
    /// </summary>
    /// <summary>
    /// Carta bianca: stima il colore della carta zona per zona (il foglio antico ingiallisce in modo non uniforme, con macchie)
    /// e divide ogni pixel per quel colore, così la carta diventa bianca mentre l'inchiostro nero e le campiture rosse dei
    /// fabbricati mantengono il loro colore rispetto alla carta. Lavora sull'immagine RGBA, alfa invariato.
    /// </summary>
    public static void SbiancaCarta(byte[] rgba, int w, int h, int blocco = 48)
    {
        if (w <= 0 || h <= 0 || rgba.Length < w * h * 4) return;
        int bw = (w + blocco - 1) / blocco, bh = (h + blocco - 1) / blocco;
        var fondo = new float[bw * bh * 3];
        var valido = new bool[bw * bh];
        var hr = new int[256]; var hg = new int[256]; var hb = new int[256];
        // per ogni blocco: l'85° percentile di ciascun canale è la carta (l'inchiostro è la minoranza scura)
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                Array.Clear(hr); Array.Clear(hg); Array.Clear(hb);
                int n = 0;
                for (int y = by * blocco; y < Math.Min(h, (by + 1) * blocco); y += 2)
                    for (int x = bx * blocco; x < Math.Min(w, (bx + 1) * blocco); x += 2)
                    {
                        int i = (y * w + x) * 4;
                        if (rgba[i + 3] == 0) continue;
                        hr[rgba[i]]++; hg[rgba[i + 1]]++; hb[rgba[i + 2]]++; n++;
                    }
                if (n < 20) continue;
                int k = bx + by * bw;
                fondo[k * 3] = Percentile(hr, n, 0.85); fondo[k * 3 + 1] = Percentile(hg, n, 0.85); fondo[k * 3 + 2] = Percentile(hb, n, 0.85);
                valido[k] = true;
            }
        // carta di tutto il foglio: mediana dei blocchi; i blocchi troppo scuri (pieni d'inchiostro o di campitura) la prendono dai vicini
        var lum = Enumerable.Range(0, bw * bh).Where(k => valido[k]).Select(k => fondo[k * 3] * 0.3f + fondo[k * 3 + 1] * 0.59f + fondo[k * 3 + 2] * 0.11f).OrderBy(v => v).ToList();
        if (lum.Count == 0) return;
        float lMed = lum[lum.Count / 2];
        var gr = new float[3];
        { var ks = Enumerable.Range(0, bw * bh).Where(k => valido[k]).ToList(); for (int c = 0; c < 3; c++) gr[c] = ks.Select(k => fondo[k * 3 + c]).OrderBy(v => v).ElementAt(ks.Count / 2); }
        for (int k = 0; k < bw * bh; k++)
            if (!valido[k] || fondo[k * 3] * 0.3f + fondo[k * 3 + 1] * 0.59f + fondo[k * 3 + 2] * 0.11f < lMed - 35) valido[k] = false;
        var lisciato = new float[bw * bh * 3];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                float sr = 0, sg = 0, sb = 0; int c = 0;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = bx + dx, y = by + dy;
                        if (x < 0 || y < 0 || x >= bw || y >= bh) continue;
                        int k = x + y * bw;
                        if (!valido[k]) continue;
                        sr += fondo[k * 3]; sg += fondo[k * 3 + 1]; sb += fondo[k * 3 + 2]; c++;
                    }
                int kk = bx + by * bw;
                if (c == 0) { lisciato[kk * 3] = gr[0]; lisciato[kk * 3 + 1] = gr[1]; lisciato[kk * 3 + 2] = gr[2]; }
                else { lisciato[kk * 3] = sr / c; lisciato[kk * 3 + 1] = sg / c; lisciato[kk * 3 + 2] = sb / c; }
            }
        // divisione per la carta (interpolata tra i centri dei blocchi); sopra il 97% diventa bianco pieno
        for (int y = 0; y < h; y++)
        {
            float fy = Math.Clamp((y + 0.5f) / blocco - 0.5f, 0, bh - 1);
            int y0 = (int)fy, y1 = Math.Min(bh - 1, y0 + 1); float ty = fy - y0;
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                if (rgba[i + 3] == 0) continue;
                float fx = Math.Clamp((x + 0.5f) / blocco - 0.5f, 0, bw - 1);
                int x0 = (int)fx, x1 = Math.Min(bw - 1, x0 + 1); float tx = fx - x0;
                for (int c = 0; c < 3; c++)
                {
                    float a = lisciato[(x0 + y0 * bw) * 3 + c] * (1 - tx) + lisciato[(x1 + y0 * bw) * 3 + c] * tx;
                    float b = lisciato[(x0 + y1 * bw) * 3 + c] * (1 - tx) + lisciato[(x1 + y1 * bw) * 3 + c] * tx;
                    float carta = Math.Max(40, a * (1 - ty) + b * ty);
                    float v = rgba[i + c] / carta;
                    v = v >= 0.97f ? 1 : v / 0.97f;
                    rgba[i + c] = (byte)Math.Clamp((int)(v * 255 + 0.5f), 0, 255);
                }
            }
        }
    }

    private static float Percentile(int[] ist, int n, double q)
    {
        int obiettivo = (int)(n * q), acc = 0;
        for (int i = 0; i < 256; i++) { acc += ist[i]; if (acc >= obiettivo) return i; }
        return 255;
    }

    /// <summary>
    /// Carta trasparente su un'immagine già sbiancata: conta quanto il pixel si allontana dal bianco nel suo canale più scuro,
    /// così diventano trasparenti solo i pixel quasi bianchi e restano opachi l'inchiostro e le campiture colorate (il rosso).
    /// </summary>
    public static void AlfaDaBianco(byte[] rgba, byte[]? maschera, bool cartaTrasparente)
    {
        int n = rgba.Length / 4;
        if (maschera != null && maschera.Length != n) throw new ArgumentException("Maschera di dimensioni diverse dall'immagine.");
        for (int i = 0; i < n; i++)
        {
            int a = 255;
            if (cartaTrasparente)
            {
                int scarto = 255 - Math.Min(rgba[4 * i], Math.Min(rgba[4 * i + 1], rgba[4 * i + 2]));
                a = scarto <= 14 ? 0 : scarto >= 55 ? 255 : (scarto - 14) * 255 / 41;
            }
            if (maschera != null) a = a * maschera[i] / 255;
            rgba[4 * i + 3] = (byte)(a * rgba[4 * i + 3] / 255);
        }
    }

    public static int ApplicaAlfa(byte[] rgba, byte[]? maschera, bool cartaTrasparente)
    {
        int n = rgba.Length / 4;
        if (maschera != null && maschera.Length != n) throw new ArgumentException("Maschera di dimensioni diverse dall'immagine.");
        var ist = new int[256];
        for (int i = 0; i < n; i++) ist[Luminosita(rgba, i)]++;
        int meta = n / 2, acc = 0, mediana = 255;
        for (int i = 0; i < 256; i++) { acc += ist[i]; if (acc >= meta) { mediana = i; break; } }
        // carta: dalla mediana in su trasparente; inchiostro (70 livelli sotto la carta) opaco; in mezzo sfumato
        int alto = Math.Max(1, mediana - 20), basso = Math.Max(0, mediana - 70);
        for (int i = 0; i < n; i++)
        {
            int a = 255;
            if (cartaTrasparente)
            {
                int l = Luminosita(rgba, i);
                a = l >= alto ? 0 : l <= basso ? 255 : (alto - l) * 255 / Math.Max(1, alto - basso);
            }
            if (maschera != null) a = a * maschera[i] / 255;
            rgba[4 * i + 3] = (byte)a;
        }
        return mediana;
    }

    /// <summary>
    /// Zone disegnate fuori dal bordo del foglio (maschera 0): riquadri con uno sviluppo a scala diversa, tabelle, legende.
    /// Lavora su celle di <paramref name="cella"/> pixel: una cella è "inchiostro fuori" se ha abbastanza pixel scuri fuori
    /// dalla maschera; le celle vicine si uniscono e restano le zone di almeno <paramref name="quotaMinima"/> dell'immagine.
    /// La cornice esterna del foglio (3% per lato) non conta. Restituisce i riquadri in pixel.
    /// </summary>
    public static List<(int X0, int Y0, int X1, int Y1)> ZoneFuoriFoglio(byte[] rgba, byte[] maschera, int w, int h, int cella = 8, double quotaMinima = 0.02)
    {
        int n = w * h;
        if (rgba.Length < n * 4 || maschera.Length != n) throw new ArgumentException("Dimensioni non coerenti.");
        var ist = new int[256];
        for (int i = 0; i < n; i += 7) ist[Luminosita(rgba, i)]++;
        int tot = ist.Sum(), acc = 0, mediana = 255;
        for (int i = 0; i < 256; i++) { acc += ist[i]; if (acc >= tot / 2) { mediana = i; break; } }
        int soglia = Math.Max(20, mediana - 70);
        int cw = (w + cella - 1) / cella, ch = (h + cella - 1) / cella;
        var conta = new int[cw * ch];
        int bx = (int)(w * 0.03), by = (int)(h * 0.03);
        for (int y = by; y < h - by; y++)
            for (int x = bx; x < w - bx; x++)
            {
                int i = y * w + x;
                if (maschera[i] != 0) continue;
                if (Luminosita(rgba, i) < soglia) conta[(y / cella) * cw + x / cella]++;
            }
        int minimo = Math.Max(2, cella * cella / 50);
        var piena = new bool[cw * ch];
        for (int i = 0; i < piena.Length; i++) piena[i] = conta[i] >= minimo;
        // le linee di un disegno sono rade: unisco le celle entro 2 celle di distanza
        var unita = new bool[cw * ch];
        for (int y = 0; y < ch; y++)
            for (int x = 0; x < cw; x++)
            {
                if (!piena[y * cw + x]) continue;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if (xx >= 0 && yy >= 0 && xx < cw && yy < ch) unita[yy * cw + xx] = true;
                    }
            }
        var lab = new int[cw * ch];
        var res = new List<(int, int, int, int)>();
        var coda = new Queue<int>();
        int e = 0;
        for (int s0 = 0; s0 < unita.Length; s0++)
        {
            if (!unita[s0] || lab[s0] != 0) continue;
            e++; lab[s0] = e; coda.Enqueue(s0);
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1, celle = 0;
            while (coda.Count > 0)
            {
                int i = coda.Dequeue();
                int x = i % cw, y = i / cw;
                if (piena[i]) { celle++; x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y); }
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if (xx < 0 || yy < 0 || xx >= cw || yy >= ch) continue;
                        int j = yy * cw + xx;
                        if (unita[j] && lab[j] == 0) { lab[j] = e; coda.Enqueue(j); }
                    }
            }
            if (celle < 40 || x1 < 0) continue;
            double area = (double)(x1 - x0 + 1) * (y1 - y0 + 1) * cella * cella;
            if (area < quotaMinima * w * h) continue;
            res.Add((x0 * cella, y0 * cella, Math.Min(w, (x1 + 1) * cella), Math.Min(h, (y1 + 1) * cella)));
        }
        return res;
    }

    private static int Luminosita(byte[] rgba, int i) => (rgba[4 * i] * 299 + rgba[4 * i + 1] * 587 + rgba[4 * i + 2] * 114) / 1000;

    /// <summary>Dall'UTM al pixel dell'immagine, inverso della posizione data dagli spigoli (alto sinistra, alto destra, basso sinistra).</summary>
    public static Func<PointD, PointD> UtmInPixel(PointD tl, PointD tr, PointD bl, double w, double h)
    {
        double ux = (tr.X - tl.X) / w, uy = (tr.Y - tl.Y) / w, vx = (bl.X - tl.X) / h, vy = (bl.Y - tl.Y) / h;
        double det = ux * vy - uy * vx;
        if (Math.Abs(det) < 1e-18) throw new ArgumentException("Posizione dell'originale degenere.");
        return p =>
        {
            double dx = p.X - tl.X, dy = p.Y - tl.Y;
            return new PointD((dx * vy - dy * vx) / det, (ux * dy - uy * dx) / det);
        };
    }
}
