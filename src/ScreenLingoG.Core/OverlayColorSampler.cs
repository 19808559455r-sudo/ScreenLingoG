namespace ScreenLingoG.Core;

public readonly record struct SampledColor(byte R, byte G, byte B, bool Complex)
{
    public static readonly SampledColor White = new(255, 255, 255, false);
    public static readonly SampledColor Dark = new(30, 34, 39, false);

    public double Luminance => (0.2126 * R + 0.7152 * G + 0.0722 * B) / 255.0;

    public bool IsDark => Luminance < 0.48;
}

public static class OverlayColorSampler
{
    /// <summary>
    /// Samples the area just around an OCR box to estimate the background color. Sampling the border
    /// avoids most glyph pixels and gives the overlay a patch that blends into the underlying window.
    /// </summary>
    public static SampledColor Sample(ReadOnlySpan<byte> bgr, int width, int height, RectI box)
    {
        if (width <= 0 || height <= 0 || bgr.Length < width * height * 3 || box.IsEmpty)
        {
            return SampledColor.White;
        }

        var samples = new List<(int R, int G, int B, double L)>(96);

        int stepX = Math.Max(1, box.Width / 12);
        int stepY = Math.Max(1, box.Height / 6);
        int top = box.Y - 2;
        int bottom = box.Bottom + 1;
        int left = box.X - 2;
        int right = box.Right + 1;

        // Sample an outside ring. Tight OCR boxes contain mostly glyph pixels, and averaging
        // samples taken *inside* the box makes a dark chat panel look much lighter when the box
        // contains a lot of text. Only fall back to inside samples when the box covers the whole
        // frame and no outside ring exists.
        for (int x = box.X; x < box.Right; x += stepX)
        {
            AddSample(bgr, width, height, x, top, samples);
            AddSample(bgr, width, height, x, top - 1, samples);
            AddSample(bgr, width, height, x, bottom, samples);
            AddSample(bgr, width, height, x, bottom + 1, samples);
        }

        for (int y = box.Y; y < box.Bottom; y += stepY)
        {
            AddSample(bgr, width, height, left, y, samples);
            AddSample(bgr, width, height, left - 1, y, samples);
            AddSample(bgr, width, height, right, y, samples);
            AddSample(bgr, width, height, right + 1, y, samples);
        }

        if (samples.Count < 8)
        {
            for (int x = box.X; x < box.Right; x += stepX)
            {
                AddSample(bgr, width, height, x, box.Y + 1, samples);
                AddSample(bgr, width, height, x, Math.Max(box.Y, box.Bottom - 2), samples);
            }

            for (int y = box.Y; y < box.Bottom; y += stepY)
            {
                AddSample(bgr, width, height, box.X + 1, y, samples);
                AddSample(bgr, width, height, Math.Max(box.X, box.Right - 2), y, samples);
            }
        }

        if (samples.Count == 0)
        {
            return SampledColor.White;
        }

        // A median is robust to the occasional glyph/icon pixel that still touches the outside
        // ring, while still following gradients and photo backgrounds.
        int[] reds = samples.Select(s => s.R).OrderBy(value => value).ToArray();
        int[] greens = samples.Select(s => s.G).OrderBy(value => value).ToArray();
        int[] blues = samples.Select(s => s.B).OrderBy(value => value).ToArray();
        int middle = samples.Count / 2;
        byte medianR = (byte)reds[middle];
        byte medianG = (byte)greens[middle];
        byte medianB = (byte)blues[middle];

        double meanL = samples.Average(s => s.L);
        double variance = samples.Average(s => (s.L - meanL) * (s.L - meanL));
        double stdDev = Math.Sqrt(variance);

        return new SampledColor(
            medianR,
            medianG,
            medianB,
            stdDev > 34 || meanL is > 90 and < 170);
    }

    /// <summary>
    /// Estimates the foreground (glyph) color inside an OCR box by keeping the pixels that differ
    /// most strongly from the sampled background. This preserves white-on-purple, blue links and
    /// similar styles instead of always falling back to black text.
    /// </summary>
    public static (byte R, byte G, byte B) SampleForeground(
        ReadOnlySpan<byte> bgr,
        int width,
        int height,
        RectI box,
        SampledColor background)
    {
        byte fallbackR = background.IsDark ? (byte)250 : (byte)31;
        byte fallbackG = background.IsDark ? (byte)251 : (byte)42;
        byte fallbackB = background.IsDark ? (byte)253 : (byte)51;
        if (box.Width < 3 || box.Height < 3 || width <= 0 || height <= 0 || bgr.Length < width * height * 3)
        {
            return (fallbackR, fallbackG, fallbackB);
        }

        int left = Math.Max(0, box.X + 1);
        int top = Math.Max(0, box.Y + 1);
        int right = Math.Min(width - 1, box.Right - 1);
        int bottom = Math.Min(height - 1, box.Bottom - 1);
        if (right <= left || bottom <= top)
        {
            return (fallbackR, fallbackG, fallbackB);
        }

        double maxDistance = 0;
        for (int y = top; y < bottom; y++)
        {
            int rowOffset = y * width * 3;
            for (int x = left; x < right; x++)
            {
                int i = rowOffset + x * 3;
                double distance = (Math.Abs(bgr[i + 2] - background.R) +
                                   Math.Abs(bgr[i + 1] - background.G) +
                                   Math.Abs(bgr[i] - background.B)) / 3.0;
                if (distance > maxDistance)
                {
                    maxDistance = distance;
                }
            }
        }

        if (maxDistance < 35)
        {
            return (fallbackR, fallbackG, fallbackB);
        }

        double threshold = Math.Max(45, maxDistance * 0.72);
        long sumR = 0;
        long sumG = 0;
        long sumB = 0;
        int count = 0;
        for (int y = top; y < bottom; y++)
        {
            int rowOffset = y * width * 3;
            for (int x = left; x < right; x++)
            {
                int i = rowOffset + x * 3;
                double distance = (Math.Abs(bgr[i + 2] - background.R) +
                                   Math.Abs(bgr[i + 1] - background.G) +
                                   Math.Abs(bgr[i] - background.B)) / 3.0;
                if (distance < threshold)
                {
                    continue;
                }

                sumB += bgr[i];
                sumG += bgr[i + 1];
                sumR += bgr[i + 2];
                count++;
            }
        }

        if (count == 0)
        {
            return (fallbackR, fallbackG, fallbackB);
        }

        return (
            (byte)Math.Clamp(sumR / count, 0, 255),
            (byte)Math.Clamp(sumG / count, 0, 255),
            (byte)Math.Clamp(sumB / count, 0, 255));
    }

    /// <summary>
    /// Estimates the luminance of the strongest foreground pixels in one rendered glyph. The value is
    /// used only for comparing text styles within a line (for example a dim player name next to a
    /// brighter chat message); it is not used as a precise color. Returns -1 when the box has no
    /// clear foreground.
    /// </summary>
    public static double MeasureInkLuminance(
        ReadOnlySpan<byte> bgr,
        int width,
        int height,
        RectI box,
        SampledColor background)
    {
        if (width <= 0 || height <= 0 || bgr.Length < width * height * 3 || box.IsEmpty)
        {
            return -1;
        }

        int left = Math.Clamp(box.X, 0, Math.Max(0, width - 1));
        int right = Math.Clamp(box.Right, 0, width);
        int top = Math.Clamp(box.Y, 0, Math.Max(0, height - 1));
        int bottom = Math.Clamp(box.Bottom, 0, height);
        if (right <= left || bottom <= top)
        {
            return -1;
        }

        int maxDistance = 0;
        for (int y = top; y < bottom; y++)
        {
            int rowOffset = y * width * 3;
            for (int x = left; x < right; x++)
            {
                int i = rowOffset + x * 3;
                int distance = Math.Max(
                    Math.Abs(bgr[i + 2] - background.R),
                    Math.Max(Math.Abs(bgr[i + 1] - background.G), Math.Abs(bgr[i] - background.B)));
                if (distance > maxDistance)
                {
                    maxDistance = distance;
                }
            }
        }

        if (maxDistance < 35)
        {
            return -1;
        }

        int threshold = Math.Max(40, (int)(maxDistance * 0.65));
        double sum = 0;
        int count = 0;
        for (int y = top; y < bottom; y++)
        {
            int rowOffset = y * width * 3;
            for (int x = left; x < right; x++)
            {
                int i = rowOffset + x * 3;
                int distance = Math.Max(
                    Math.Abs(bgr[i + 2] - background.R),
                    Math.Max(Math.Abs(bgr[i + 1] - background.G), Math.Abs(bgr[i] - background.B)));
                if (distance < threshold)
                {
                    continue;
                }

                sum += 0.2126 * bgr[i + 2] + 0.7152 * bgr[i + 1] + 0.0722 * bgr[i];
                count++;
            }
        }

        return count > 0 ? sum / count : -1;
    }

    /// <summary>
    /// Estimates the vertical extent of actual ink (glyph pixels) inside an OCR line box. Detection
    /// boxes often include padding, ascender/descender variation or a neighboring icon; grouping and
    /// font sizing use the ink height to avoid treating those artifacts as different font sizes.
    /// </summary>
    public static int MeasureInkHeight(
        ReadOnlySpan<byte> bgr,
        int width,
        int height,
        RectI box,
        SampledColor background)
    {
        int left = Math.Clamp(box.X, 0, Math.Max(0, width - 1));
        int right = Math.Clamp(box.Right, 0, width);
        int top = Math.Clamp(box.Y, 0, Math.Max(0, height - 1));
        int bottom = Math.Clamp(box.Bottom, 0, height);
        if (right <= left || bottom <= top || bgr.Length < width * height * 3)
        {
            return 0;
        }

        int minPixels = Math.Max(1, (right - left) / 30);
        int firstRow = int.MaxValue;
        int lastRow = -1;
        for (int y = top; y < bottom; y++)
        {
            int count = 0;
            int rowOffset = y * width * 3;
            for (int x = left; x < right; x++)
            {
                int i = rowOffset + x * 3;
                int diff = Math.Max(
                    Math.Abs(bgr[i + 2] - background.R),
                    Math.Max(Math.Abs(bgr[i + 1] - background.G), Math.Abs(bgr[i] - background.B)));
                if (diff >= 42)
                {
                    count++;
                }
            }

            if (count >= minPixels)
            {
                if (firstRow == int.MaxValue)
                {
                    firstRow = y;
                }

                lastRow = y;
            }
        }

        return lastRow >= firstRow ? lastRow - firstRow + 1 : 0;
    }

    private static void AddSample(
        ReadOnlySpan<byte> bgr,
        int width,
        int height,
        int x,
        int y,
        List<(int R, int G, int B, double L)> samples)
    {
        if (x < 0 || y < 0 || x >= width || y >= height)
        {
            return;
        }

        int i = (y * width + x) * 3;
        if (i + 2 >= bgr.Length)
        {
            return;
        }

        byte b = bgr[i];
        byte g = bgr[i + 1];
        byte r = bgr[i + 2];
        double l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        samples.Add((r, g, b, l));
    }
}
