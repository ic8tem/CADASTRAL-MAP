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
