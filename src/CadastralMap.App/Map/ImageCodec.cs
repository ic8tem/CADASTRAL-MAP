using SkiaSharp;

namespace CadastralMap.App.Map;

/// <summary>Decodifica e composizione di immagini con SkiaSharp (già incluso in Avalonia).</summary>
public static class ImageCodec
{
    public static bool IsJpeg(byte[] d) => d.Length > 3 && d[0] == 0xFF && d[1] == 0xD8;
    public static bool IsPng(byte[] d) => d.Length > 8 && d[0] == 0x89 && d[1] == 0x50 && d[2] == 0x4E && d[3] == 0x47;
    public static bool IsImage(byte[] d) => IsJpeg(d) || IsPng(d) || (d.Length > 4 && d[0] == 'G' && d[1] == 'I' && d[2] == 'F');

    /// <summary>Dimensioni dell'immagine senza decodificarla.</summary>
    public static (int W, int H) Size(byte[] data)
    {
        var info = SKBitmap.DecodeBounds(data);
        return (info.Width, info.Height);
    }

    /// <summary>Pixel RGBA non premoltiplicati.</summary>
    public static (byte[] Rgba, int W, int H) DecodeRgba(byte[] data)
    {
        var bounds = SKBitmap.DecodeBounds(data);
        var info = new SKImageInfo(bounds.Width, bounds.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var bmp = SKBitmap.Decode(data, info) ?? throw new InvalidDataException("Immagine non valida");
        return (bmp.Bytes, bmp.Width, bmp.Height);
    }

    /// <summary>
    /// Rende trasparente il colore di riempimento dominante (il crema delle particelle del WMS catastale),
    /// così sotto si vede la foto; contorni, numeri e fabbricati restano.
    /// </summary>
    public static byte[] RemoveDominantFill(byte[] data, int tolerance = 14)
    {
        try
        {
            var bounds = SKBitmap.DecodeBounds(data);
            var info = new SKImageInfo(bounds.Width, bounds.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using var bmp = SKBitmap.Decode(data, info);
            if (bmp == null) return data;
            var px = bmp.Bytes;
            var counts = new Dictionary<int, int>();
            int opaque = 0;
            for (int i = 0; i < px.Length; i += 16)
            {
                if (px[i + 3] < 200) continue;
                opaque++;
                int key = (px[i] >> 2) << 12 | (px[i + 1] >> 2) << 6 | (px[i + 2] >> 2);
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
            if (opaque == 0) return data;
            var top = counts.MaxBy(kv => kv.Value);
            int r = ((top.Key >> 12) & 63) << 2, g = ((top.Key >> 6) & 63) << 2, b = (top.Key & 63) << 2;
            // solo se è un colore chiaro e copre una parte importante dell'immagine
            if (r + g + b < 600 || top.Value < opaque * 0.15) return data;
            for (int i = 0; i < px.Length; i += 4)
            {
                if (Math.Abs(px[i] - r) <= tolerance && Math.Abs(px[i + 1] - g) <= tolerance && Math.Abs(px[i + 2] - b) <= tolerance)
                    px[i + 3] = 0;
            }
            using var outBmp = new SKBitmap(info);
            System.Runtime.InteropServices.Marshal.Copy(px, 0, outBmp.GetPixels(), px.Length);
            using var img = SKImage.FromBitmap(outBmp);
            using var enc = img.Encode(SKEncodedImageFormat.Png, 100);
            return enc.ToArray();
        }
        catch { return data; }
    }

    /// <summary>
    /// Catasto "solo linee": tiene i tratti scuri (confini, numeri, simboli) e rende trasparenti i riempimenti chiari
    /// (particelle, fabbricati, strade, acque), così sotto si vede l'originale d'impianto. Con <paramref name="rosso"/>
    /// i tratti diventano rossi, per distinguerli dall'inchiostro dell'originale.
    /// </summary>
    /// <summary>
    /// Vero per i pixel della campitura arancio dei fabbricati della mappa dell'Agenzia (né linee scure né carta bianca).
    /// </summary>
    public static bool Arancio(byte r, byte g, byte b) => r >= 190 && r - b >= 70 && g >= 95 && g <= r - 25 && g >= b;

    public static byte[] SoloLinee(byte[] data, bool rosso, int sogliaBassa = 90, int sogliaAlta = 150, (byte R, byte G, byte B, byte A)? campitura = null)
    {
        try
        {
            var bounds = SKBitmap.DecodeBounds(data);
            var info = new SKImageInfo(bounds.Width, bounds.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using var bmp = SKBitmap.Decode(data, info);
            if (bmp == null) return data;
            var px = bmp.Bytes;
            for (int i = 0; i < px.Length; i += 4)
            {
                if (px[i + 3] == 0) continue;
                // campitura dei fabbricati attuali in un colore che non si confonde con il rosso dell'impianto
                if (campitura is { } cf && Arancio(px[i], px[i + 1], px[i + 2]))
                {
                    px[i] = cf.R; px[i + 1] = cf.G; px[i + 2] = cf.B; px[i + 3] = (byte)(cf.A * px[i + 3] / 255);
                    continue;
                }
                int l = (px[i] * 299 + px[i + 1] * 587 + px[i + 2] * 114) / 1000;
                int a = l <= sogliaBassa ? 255 : l >= sogliaAlta ? 0 : (sogliaAlta - l) * 255 / (sogliaAlta - sogliaBassa);
                px[i + 3] = (byte)(a * px[i + 3] / 255);
                if (rosso && a > 0) { px[i] = 0xE0; px[i + 1] = 0x10; px[i + 2] = 0x10; }
            }
            using var outBmp = new SKBitmap(info);
            System.Runtime.InteropServices.Marshal.Copy(px, 0, outBmp.GetPixels(), px.Length);
            using var img = SKImage.FromBitmap(outBmp);
            using var enc = img.Encode(SKEncodedImageFormat.Png, 100);
            return enc.ToArray();
        }
        catch { return data; }
    }

    /// <summary>Compone più immagini allineate in una sola (fondo bianco o trasparente).</summary>
    public static byte[] Compose(int width, int height, IEnumerable<(byte[] Data, double X, double Y, double W, double H)> parts, bool jpeg, int quality = 88)
    {
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = new SKBitmap(info);
        using (var canvas = new SKCanvas(surface))
        {
            canvas.Clear(jpeg ? SKColors.White : SKColors.Transparent);
            using var paint = new SKPaint { FilterQuality = SKFilterQuality.High, IsAntialias = true };
            foreach (var p in parts)
            {
                using var bmp = SKBitmap.Decode(p.Data);
                if (bmp == null) continue;
                canvas.DrawBitmap(bmp, SKRect.Create((float)p.X, (float)p.Y, (float)p.W, (float)p.H), paint);
            }
            canvas.Flush();
        }
        using var img = SKImage.FromBitmap(surface);
        using var enc = img.Encode(jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, quality);
        return enc.ToArray();
    }
}
