using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Lyrics;

/// <summary>Albüm kapağından şarkıya özel, okunaklı bir vurgu rengi çıkarır.</summary>
internal static class SongColors
{
    /// <summary>
    /// Kapağın en baskın "canlı" rengini bulur (gri/siyah/beyaz pikseller az sayılır).
    /// Kapak tamamen griyse null döner.
    /// </summary>
    public static Color? FromArtwork(Bitmap art)
    {
        const int size = 48, bins = 24;
        using var small = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.DrawImage(art, 0, 0, size, size);
        }

        var weight = new double[bins];
        var sumR = new double[bins];
        var sumG = new double[bins];
        var sumB = new double[bins];
        double total = 0;

        var data = small.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var px = new byte[data.Stride * size];
            Marshal.Copy(data.Scan0, px, 0, px.Length);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int i = y * data.Stride + x * 4;
                    int b = px[i], gg = px[i + 1], r = px[i + 2];
                    var c = Color.FromArgb(r, gg, b);
                    float h = c.GetHue();
                    double max = Math.Max(r, Math.Max(gg, b)) / 255.0;
                    double min = Math.Min(r, Math.Min(gg, b)) / 255.0;
                    double v = max;
                    double s = max == 0 ? 0 : (max - min) / max;
                    if (v < 0.18) continue; // çok koyu

                    double w = s * s * (0.35 + v);
                    total += w;
                    int bin = (int)(h / 360f * bins) % bins;
                    weight[bin] += w;
                    sumR[bin] += r * w;
                    sumG[bin] += gg * w;
                    sumB[bin] += b * w;
                }
            }
        }
        finally
        {
            small.UnlockBits(data);
        }

        // Komşu kutularla birlikte en ağır renk aralığını seç
        int best = -1;
        double bestW = 0;
        for (int k = 0; k < bins; k++)
        {
            double w = weight[k] + 0.5 * (weight[(k + 1) % bins] + weight[(k + bins - 1) % bins]);
            if (w > bestW) { bestW = w; best = k; }
        }

        // Kapak neredeyse tamamen griyse (siyah-beyaz fotoğraf vb.) renk yok say
        if (best < 0 || weight[best] < 1.5 || total < 4) return null;

        var avg = Color.FromArgb(
            (int)(sumR[best] / weight[best]),
            (int)(sumG[best] / weight[best]),
            (int)(sumB[best] / weight[best]));
        return Readable(avg);
    }

    /// <summary>Kapak yoksa: şarkı adından sabit ama şarkıya özel bir renk.</summary>
    public static Color FromKey(string key)
    {
        uint h = 2166136261;
        foreach (char ch in key) h = (h ^ ch) * 16777619;
        return FromHsl(h % 360, 0.62, 0.70);
    }

    /// <summary>Koyu zemin üzerinde okunaklı olsun: doygunluk ve açıklığı belirli aralığa çek.</summary>
    public static Color Readable(Color c)
    {
        double hue = c.GetHue();
        double sat = Math.Clamp(c.GetSaturation(), 0.55, 0.90);
        return FromHsl(hue, sat, 0.70);
    }

    public static Color Lerp(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(a.A + (b.A - a.A) * t),
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    public static Color FromHsl(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360 / 360.0;
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        double p = 2 * l - q;
        double Hue(double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }
        return Color.FromArgb(
            (int)Math.Round(Hue(h + 1.0 / 3) * 255),
            (int)Math.Round(Hue(h) * 255),
            (int)Math.Round(Hue(h - 1.0 / 3) * 255));
    }
}
