using System.Text;

namespace ScreenLingoG.Core;

/// <summary>
/// OCR detectors frequently merge two adjacent text columns into one line (for example a player
/// name and the chat message next to it). The recognizer still returns per-character boxes, so the
/// merged line can be split again at the word boundary that starts the right-hand column.
/// </summary>
public static class OcrColumnSplitter
{
    public static IReadOnlyList<OcrLine> Split(IReadOnlyList<OcrLine> lines)
    {
        if (lines.Count < 2 || lines.All(line => line.Glyphs is null || line.Glyphs.Count == 0))
        {
            return lines;
        }

        double medianHeight = lines
            .Select(line => (double)Math.Max(1, line.Box.Height))
            .OrderBy(height => height)
            .ElementAt(lines.Count / 2);

        // Only x positions that have at least two side-by-side neighbours in the same horizontal
        // band are considered real columns. This prevents an isolated word space from splitting a
        // normal sentence.
        var pairSamples = new List<(double X, double Y)>();
        for (int leftIndex = 0; leftIndex < lines.Count; leftIndex++)
        {
            OcrLine left = lines[leftIndex];
            for (int rightIndex = 0; rightIndex < lines.Count; rightIndex++)
            {
                if (leftIndex == rightIndex)
                {
                    continue;
                }

                OcrLine right = lines[rightIndex];
                double minimumOffset = Math.Max(20.0, Math.Min(left.Box.Height, right.Box.Height) * 0.8);
                if (right.Box.X <= left.Box.X + minimumOffset ||
                    VerticalOverlapRatio(left, right) < 0.55)
                {
                    continue;
                }

                pairSamples.Add((right.Box.X, right.Box.Y + right.Box.Height / 2.0));
            }
        }

        if (pairSamples.Count < 2)
        {
            return lines;
        }

        double clusterTolerance = Math.Max(8.0, medianHeight * 0.55);
        CandidateColumn[] candidateColumns = ClusterColumns(pairSamples, clusterTolerance);
        if (candidateColumns.Length == 0)
        {
            return lines;
        }

        // A screenshot crop may contain only the chat columns (no player list that would make
        // the speaker-name column discoverable as a side-by-side target). Repeated line-start
        // positions still identify the speaker-name column for the long-name fallback below.
        CandidateColumn[] leftColumns = ClusterColumns(
            lines.Select(line => ((double)line.Box.X, line.Box.Y + line.Box.Height / 2.0)),
            clusterTolerance);

        var result = new List<OcrLine>(lines.Count);
        foreach (OcrLine line in lines)
        {
            IReadOnlyList<OcrGlyph>? glyphs = line.Glyphs;
            if (glyphs is null || glyphs.Count < 3)
            {
                result.Add(line);
                continue;
            }

            string glyphText = TextNormalizer.Normalize(string.Concat(glyphs.Select(glyph => glyph.Text)));
            if (!string.Equals(glyphText, line.Text, StringComparison.Ordinal))
            {
                result.Add(line);
                continue;
            }

            double lineCenter = line.Box.Y + line.Box.Height / 2.0;
            int bestSplitIndex = -1;
            double bestStyleDifference = 0;
            foreach (CandidateColumn column in candidateColumns)
            {
                if (column.X <= line.Box.X + Math.Max(16.0, line.Box.Height * 0.75) ||
                    column.X >= line.Box.Right - 2)
                {
                    continue;
                }

                // The candidate column has to exist in this vertical band. A full-width header far
                // above a set of cards must not be split because cards happen to form columns.
                double band = Math.Max(3.0 * line.Box.Height, 48.0);
                if (!column.Ys.Any(y => Math.Abs(y - lineCenter) <= band))
                {
                    continue;
                }

                int splitIndex = FindSplitIndex(glyphs, column.X, line.Box.Height);
                if (splitIndex <= 0)
                {
                    continue;
                }

                // A name/message column is visually distinct (in the game chat the player name is
                // dimmer than the message). Only split when the two sides actually use different
                // text styles; otherwise a title such as "v1.1.1 Released!" would be torn apart
                // merely because another UI column happens to start nearby.
                double prefixLuminance = MeanLetterLuminance(glyphs, 0, splitIndex);
                double suffixLuminance = MeanLetterLuminance(glyphs, splitIndex, glyphs.Count);
                if (prefixLuminance < 0 || suffixLuminance < 0)
                {
                    continue;
                }

                double difference = Math.Abs(prefixLuminance - suffixLuminance);
                if (difference >= 18.0 && difference > bestStyleDifference)
                {
                    bestStyleDifference = difference;
                    bestSplitIndex = splitIndex;
                }
            }

            if (bestSplitIndex < 0)
            {
                // No alignment-based split. A long speaker name can push the message start
                // beyond the discovered message column; in that case the style transition at
                // the actual name/message space is the only reliable separator. This fallback
                // is restricted to lines that start at a discovered left column and have a
                // discovered right column, and it only looks past that right column. This
                // keeps ordinary prose (and a name with an internal space) from being split.
                bestSplitIndex = FindLongNameSplit(line, glyphs, candidateColumns, leftColumns);
            }

            if (bestSplitIndex < 0)
            {
                result.Add(line);
                continue;
            }

            List<OcrLine> segments = BuildSegments(line, glyphs, bestSplitIndex);
            if (segments.Count < 2)
            {
                result.Add(line);
                continue;
            }

            result.AddRange(segments);
        }

        return result;
    }

    private static int FindSplitIndex(
        IReadOnlyList<OcrGlyph> glyphs,
        double columnX,
        int lineHeight)
    {
        int index = 0;
        bool sawText = false;
        while (index < glyphs.Count)
        {
            if (string.IsNullOrWhiteSpace(glyphs[index].Text))
            {
                int runStart = index;
                while (index < glyphs.Count && string.IsNullOrWhiteSpace(glyphs[index].Text))
                {
                    index++;
                }

                if (!sawText || index >= glyphs.Count)
                {
                    continue;
                }

                double suffixStart = 0;
                for (int i = index; i < glyphs.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(glyphs[i].Text))
                    {
                        suffixStart = glyphs[i].Box.X;
                        break;
                    }
                }

                double tolerance = Math.Max(28.0, lineHeight * 1.5);
                if (suffixStart >= columnX - 1.0 && suffixStart - columnX <= tolerance)
                {
                    return runStart;
                }
            }
            else
            {
                sawText = true;
                index++;
            }
        }

        return -1;
    }

    private static CandidateColumn[] ClusterColumns(
        IEnumerable<(double X, double Y)> samples,
        double tolerance)
    {
        var clusters = new List<List<(double X, double Y)>>();
        foreach ((double x, double y) in samples.OrderBy(sample => sample.X))
        {
            List<(double X, double Y)>? match = clusters.FirstOrDefault(cluster =>
                Math.Abs(cluster.Average(sample => sample.X) - x) <= tolerance);
            if (match is null)
            {
                clusters.Add([(x, y)]);
            }
            else
            {
                match.Add((x, y));
            }
        }

        return clusters
            .Where(cluster => cluster.Count >= 2)
            .Select(cluster => new CandidateColumn(
                cluster.Average(sample => sample.X),
                cluster.Select(sample => sample.Y).ToArray()))
            .OrderBy(column => column.X)
            .ToArray();
    }

    private static int FindLongNameSplit(
        OcrLine line,
        IReadOnlyList<OcrGlyph> glyphs,
        CandidateColumn[] candidateColumns,
        CandidateColumn[] leftColumns)
    {
        double lineCenter = line.Box.Y + line.Box.Height / 2.0;
        double band = Math.Max(3.0 * line.Box.Height, 48.0);
        double leftTolerance = Math.Max(6.0, line.Box.Height * 0.30);
        bool startsAtColumn = candidateColumns.Any(column =>
            Math.Abs(column.X - line.Box.X) <= leftTolerance &&
            column.Ys.Any(y => Math.Abs(y - lineCenter) <= band)) ||
            leftColumns.Any(column =>
                Math.Abs(column.X - line.Box.X) <= leftTolerance &&
                column.Ys.Count(y => Math.Abs(y - lineCenter) <= band) >= 2);
        if (!startsAtColumn)
        {
            return -1;
        }

        double minimumOffset = Math.Max(16.0, line.Box.Height * 0.75);
        CandidateColumn? messageColumn = candidateColumns
            .Where(column =>
                column.X > line.Box.X + minimumOffset &&
                column.X < line.Box.Right - 2 &&
                column.Ys.Any(y => Math.Abs(y - lineCenter) <= band))
            .OrderBy(column => column.X)
            .FirstOrDefault();
        if (messageColumn is null)
        {
            return -1;
        }

        // The normal alignment tolerance is 1.5 x line height. Only a message that starts
        // farther right than that can be a long speaker name pushing the message off the
        // message column; aligned messages are handled by the normal candidate loop.
        double beyondColumn = messageColumn.X + Math.Max(28.0, line.Box.Height * 1.5);
        int index = 0;
        while (index < glyphs.Count)
        {
            if (!string.IsNullOrWhiteSpace(glyphs[index].Text))
            {
                index++;
                continue;
            }

            int runStart = index;
            while (index < glyphs.Count && string.IsNullOrWhiteSpace(glyphs[index].Text))
            {
                index++;
            }

            int runEnd = index;
            if (runStart == 0 || runEnd >= glyphs.Count || glyphs[runEnd].Box.X <= beyondColumn)
            {
                continue;
            }

            // The name can use a color gradient, so comparing only the few glyphs immediately
            // beside the space can miss the difference between the name and message colors.
            // These runs already start past the normal message column, so the prefix is the
            // spilled speaker name rather than ordinary prose.
            double leftLuminance = MeanLetterLuminance(glyphs, 0, runStart);
            double rightLuminance = MeanLetterLuminance(glyphs, runEnd, glyphs.Count);
            if (leftLuminance < 0 || rightLuminance < 0)
            {
                continue;
            }

            if (Math.Abs(leftLuminance - rightLuminance) >= 12.0)
            {
                return runStart;
            }
        }

        return -1;
    }

    private static List<OcrLine> BuildSegments(
        OcrLine line,
        IReadOnlyList<OcrGlyph> glyphs,
        int splitIndex)
    {
        if (splitIndex <= 0 || splitIndex >= glyphs.Count)
        {
            return [];
        }

        var ranges = new List<(int Start, int End)>
        {
            (0, splitIndex),
            (splitIndex, glyphs.Count)
        };

        var segments = new List<OcrLine>(2);
        for (int rangeIndex = 0; rangeIndex < ranges.Count; rangeIndex++)
        {
            (int startIndex, int endIndex) = ranges[rangeIndex];
            OcrGlyph[] rangeGlyphs = glyphs
                .Skip(startIndex)
                .Take(endIndex - startIndex)
                .ToArray();
            int firstText = Array.FindIndex(rangeGlyphs, glyph => !string.IsNullOrWhiteSpace(glyph.Text));
            int lastText = Array.FindLastIndex(rangeGlyphs, glyph => !string.IsNullOrWhiteSpace(glyph.Text));
            if (firstText < 0 || lastText < firstText)
            {
                continue;
            }

            OcrGlyph[] segmentGlyphs = rangeGlyphs[firstText..(lastText + 1)];
            var textBuilder = new StringBuilder();
            foreach (OcrGlyph glyph in segmentGlyphs)
            {
                textBuilder.Append(glyph.Text);
            }

            string text = TextNormalizer.Normalize(textBuilder.ToString());
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            OcrGlyph[] inkGlyphs = segmentGlyphs
                .Where(glyph => !string.IsNullOrWhiteSpace(glyph.Text))
                .ToArray();
            if (inkGlyphs.Length == 0)
            {
                continue;
            }

            RectI box = inkGlyphs[0].Box;
            for (int i = 1; i < inkGlyphs.Length; i++)
            {
                box = RectI.Union(box, inkGlyphs[i].Box);
            }

            // Keep the measured line height for font consistency, but use the actual ink extent for
            // the horizontal position. The first cell keeps the detector box's left edge so code
            // indentation and bullet margins are not pulled inward. The final cell keeps the
            // detector's right edge when the small remainder is just the last glyph's ink; character
            // boxes estimate slightly narrow extents and would otherwise leave a visible sliver.
            int left = rangeIndex == 0 ? line.Box.X : box.X;
            int right = box.Right;
            if (rangeIndex == ranges.Count - 1)
            {
                int gap = line.Box.Right - box.Right;
                if (gap >= 0 && gap <= Math.Max(6, (int)Math.Ceiling(line.Box.Height * 0.45)))
                {
                    right = line.Box.Right;
                }
            }

            box = new RectI(left, line.Box.Y, Math.Max(1, right - left), line.Box.Height);
            segments.Add(new OcrLine(
                text,
                box,
                line.Confidence,
                line.InkHeight,
                segmentGlyphs));
        }

        return segments;
    }

    private static double MeanLetterLuminance(
        IReadOnlyList<OcrGlyph> glyphs,
        int startIndex,
        int endIndex)
    {
        double sum = 0;
        int count = 0;
        for (int i = Math.Max(0, startIndex); i < Math.Min(endIndex, glyphs.Count); i++)
        {
            OcrGlyph glyph = glyphs[i];
            if (glyph.InkLuminance < 0 ||
                !glyph.Text.Any(char.IsLetterOrDigit))
            {
                continue;
            }

            sum += glyph.InkLuminance;
            count++;
        }

        return count > 0 ? sum / count : -1;
    }

    private static double VerticalOverlapRatio(OcrLine a, OcrLine b)
    {
        int overlap = Math.Min(a.Box.Bottom, b.Box.Bottom) - Math.Max(a.Box.Y, b.Box.Y);
        if (overlap <= 0)
        {
            return 0;
        }

        return overlap / (double)Math.Max(1, Math.Min(a.Box.Height, b.Box.Height));
    }

    private sealed record CandidateColumn(double X, double[] Ys);
}
