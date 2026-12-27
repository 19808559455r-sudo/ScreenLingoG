namespace ScreenLingoG.Core;

/// <summary>
/// Finds the nearest non-background graphic/text to the right of or below an overlay block.
/// OCR obstacles alone cannot see icon buttons such as chevrons, so layout expansion checks the
/// original pixels for high-contrast edges before using otherwise free-looking space.
/// </summary>
public static class VisualInkScanner
{
    public static int FindFirstContentColumn(
        ReadOnlySpan<byte> bgr,
        int width,
        int height,
        RectI area,
        int startX,
        int endX,
        int edgeThreshold = 36,
        int minimumEdgePixels = 2)
    {
        if (width <= 0 || height <= 0 || bgr.Length < width * height * 3 || area.IsEmpty)
        {
            return endX;
        }

        int top = Math.Clamp(area.Y, 0, Math.Max(0, height - 1));
        int bottom = Math.Clamp(area.Bottom, top + 1, height);
        int start = Math.Clamp(startX, 0, width);
        int end = Math.Clamp(endX, start, width);
        for (int x = start; x < end; x++)
        {
            int edgePixels = 0;
            for (int y = top; y < bottom; y++)
            {
                if (HasEdge(bgr, width, height, x, y, edgeThreshold))
                {
                    edgePixels++;
                    if (edgePixels >= minimumEdgePixels)
                    {
                        return x;
                    }
                }
            }
        }

        return end;
    }

    public static int FindFirstContentRow(
        ReadOnlySpan<byte> bgr,
        int width,
        int height,
        RectI area,
        int startY,
        int endY,
        int edgeThreshold = 36,
        int minimumEdgePixels = 2)
    {
        if (width <= 0 || height <= 0 || bgr.Length < width * height * 3 || area.IsEmpty)
        {
            return endY;
        }

        int left = Math.Clamp(area.X, 0, Math.Max(0, width - 1));
        int right = Math.Clamp(area.Right, left + 1, width);
        int start = Math.Clamp(startY, 0, height);
        int end = Math.Clamp(endY, start, height);
        for (int y = start; y < end; y++)
        {
            int edgePixels = 0;
            for (int x = left; x < right; x++)
            {
                if (HasEdge(bgr, width, height, x, y, edgeThreshold))
                {
                    edgePixels++;
                    if (edgePixels >= minimumEdgePixels)
                    {
                        return y;
                    }
                }
            }
        }

        return end;
    }

    private static bool HasEdge(
        ReadOnlySpan<byte> bgr,
        int width,
        int height,
        int x,
        int y,
        int threshold)
    {
        int index = (y * width + x) * 3;
        int blue = bgr[index];
        int green = bgr[index + 1];
        int red = bgr[index + 2];

        if (x + 1 < width)
        {
            int right = index + 3;
            if (MaxDifference(red, green, blue, bgr[right + 2], bgr[right + 1], bgr[right]) >= threshold)
            {
                return true;
            }
        }

        if (y + 1 < height)
        {
            int below = index + width * 3;
            if (MaxDifference(red, green, blue, bgr[below + 2], bgr[below + 1], bgr[below]) >= threshold)
            {
                return true;
            }
        }

        return false;
    }

    private static int MaxDifference(
        int red,
        int green,
        int blue,
        int otherRed,
        int otherGreen,
        int otherBlue) =>
        Math.Max(
            Math.Abs(red - otherRed),
            Math.Max(Math.Abs(green - otherGreen), Math.Abs(blue - otherBlue)));
}
