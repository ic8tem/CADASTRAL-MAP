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
