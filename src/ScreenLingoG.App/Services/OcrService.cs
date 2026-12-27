using System.Diagnostics;
using ScreenLingoG.Core;
using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Medium;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Small;
using Sdcb.SimdPaddleOCR.Models.EastSlavicV5;
using Sdcb.SimdPaddleOCR.ModelProvider;

namespace ScreenLingoG.App.Services;

/// <summary>
/// Local PP-OCR via Sdcb.SimdPaddleOCR. The main engine recognizes Chinese, English, Japanese and
/// Latin-script languages; Russian uses the PP-OCRv5 East Slavic recognizer with the common detector.
/// </summary>
public sealed class OcrService : IDisposable
{
    private readonly AppSettings settings;
    private readonly DiagnosticsService diagnostics;
    private readonly SemaphoreSlim loadGate = new(1, 1);
    private readonly SemaphoreSlim runGate = new(1, 1);
    private PaddleOcrAll? chineseEngine;
    private PaddleOcrAll? eastSlavicEngine;
    private OcrQuality loadedQuality;
    private bool disposed;

    public OcrService(AppSettings settings, DiagnosticsService diagnostics)
    {
        this.settings = settings;
        this.diagnostics = diagnostics;
    }

    public string CurrentModelDescription
    {
        get
        {
            string chinese = loadedQuality == OcrQuality.CpuSmall ? "PP-OCRv6 small" : "PP-OCRv6 medium";
            return eastSlavicEngine is null ? chinese : chinese + " + PP-OCRv5 EastSlavic";
        }
    }

    public async Task<IReadOnlyList<OcrLine>> RecognizeAsync(
        OcrInputImage image,
        IReadOnlyCollection<Language> sourceLanguages,
        CancellationToken cancellationToken)
    {
        if (image.IsEmpty || image.Width < 8 || image.Height < 8)
        {
            return [];
        }

        cancellationToken.ThrowIfCancellationRequested();
        bool includeCjkLatin = sourceLanguages.Any(l => l != Language.Russian) || sourceLanguages.Count == 0;
        bool includeRussian = sourceLanguages.Contains(Language.Russian) || sourceLanguages.Count == 0;

        await loadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EnsureLoadedAsync(includeCjkLatin, includeRussian, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            loadGate.Release();
        }

        await runGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await Task.Run(() => RunEngines(image, includeCjkLatin, includeRussian, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            runGate.Release();
        }
    }

    private IReadOnlyList<OcrLine> RunEngines(OcrInputImage image, bool includeCjkLatin, bool includeRussian, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var stopwatch = Stopwatch.StartNew();
        var lines = new List<OcrLine>();
        PaddleOcrRunOptions runOptions = new()
        {
            ReturnCtcAlignment = true
        };

        if (includeCjkLatin && chineseEngine is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PaddleOcrResult result = chineseEngine.Run(
                image.Bgr24,
                image.Width,
                image.Height,
                image.Stride,
                ImagePixelFormat.Bgr24,
                runOptions);
            lines.AddRange(ConvertLines(result, image.Bgr24, image.Width, image.Height));
        }

        if (includeRussian && eastSlavicEngine is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PaddleOcrResult result = eastSlavicEngine.Run(
                image.Bgr24,
                image.Width,
                image.Height,
                image.Stride,
                ImagePixelFormat.Bgr24,
                runOptions);
            IEnumerable<OcrLine> russianLines = ConvertLines(result, image.Bgr24, image.Width, image.Height);

            // When both engines run, the East Slavic recognizer also produces Latin lines that the
            // main engine already recognized. Keep only lines that actually contain Cyrillic.
            if (includeCjkLatin)
            {
                russianLines = russianLines.Where(l => l.Text.Any(c => c is >= '\u0400' and <= '\u052F'));
            }

            lines.AddRange(russianLines);
        }

        if (includeCjkLatin && includeRussian)
        {
            // Drop duplicate lines recognized by both engines with nearly the same box and text.
            lines = Deduplicate(lines);
            // The main engine occasionally claims Cyrillic lines with low confidence; prefer the
            // dedicated East Slavic result when boxes overlap.
            lines = PreferCyrillicEngine(lines, chineseEngine is not null, eastSlavicEngine is not null);
        }

        lines = OcrColumnSplitter.Split(lines).ToList();

        stopwatch.Stop();
        OcrLine[] ordered = lines.OrderBy(l => l.Box.Y).ThenBy(l => l.Box.X).ToArray();
        diagnostics.OcrCompleted(stopwatch.Elapsed.TotalMilliseconds, ordered.Length);
        diagnostics.SetOcrModel(CurrentModelDescription);
        return ordered;
    }

    private List<OcrLine> ConvertLines(PaddleOcrResult result, byte[] bgr, int imageWidth, int imageHeight)
    {
        var lines = new List<OcrLine>(result.Lines.Length);
        foreach (PaddleOcrLine line in result.Lines)
        {
            string text = TextNormalizer.Normalize(line.Text);
            if (text.Length == 0 || line.RecognitionScore < 0.25f || !TextNormalizer.HasMeaningfulText(text))
            {
                continue;
            }

            PaddleOcrDetectionBox box = line.Box;
            float left = Math.Min(Math.Min(box.X1, box.X2), Math.Min(box.X3, box.X4));
            float top = Math.Min(Math.Min(box.Y1, box.Y2), Math.Min(box.Y3, box.Y4));
            float right = Math.Max(Math.Max(box.X1, box.X2), Math.Max(box.X3, box.X4));
            float bottom = Math.Max(Math.Max(box.Y1, box.Y2), Math.Max(box.Y3, box.Y4));
            RectI rect = RectI.FromLtrb(left, top, right, bottom).Inflate(1);
            if (rect.Width < 3 || rect.Height < 3)
            {
                continue;
            }

            var glyphs = new List<OcrGlyph>();
            PaddleOcrCharacterBox[] characterBoxes = line.EstimateCharacterBoxes() ?? [];
            if (characterBoxes.Length > 0)
            {
                foreach (PaddleOcrCharacterBox characterBox in characterBoxes)
                {
                    float glyphLeft = Math.Min(Math.Min(characterBox.X1, characterBox.X2), Math.Min(characterBox.X3, characterBox.X4));
                    float glyphTop = Math.Min(Math.Min(characterBox.Y1, characterBox.Y2), Math.Min(characterBox.Y3, characterBox.Y4));
                    float glyphRight = Math.Max(Math.Max(characterBox.X1, characterBox.X2), Math.Max(characterBox.X3, characterBox.X4));
                    float glyphBottom = Math.Max(Math.Max(characterBox.Y1, characterBox.Y2), Math.Max(characterBox.Y3, characterBox.Y4));
                    RectI glyphRect = RectI.FromLtrb(glyphLeft, glyphTop, glyphRight, glyphBottom);
                    if (!glyphRect.IsEmpty && glyphRect.Width > 0 && glyphRect.Height > 0)
                    {
                        glyphs.Add(new OcrGlyph(characterBox.Text, glyphRect, characterBox.Score));
                    }
                }

                if (glyphs.Count > 0)
                {
                    string glyphText = TextNormalizer.Normalize(string.Concat(glyphs.Select(glyph => glyph.Text)));
                    if (!string.Equals(glyphText, text, StringComparison.Ordinal))
                    {
                        // Character alignment is incomplete or does not correspond one-to-one with
                        // the recognized string; do not use it for splitting/trimming in that case.
                        glyphs.Clear();
                    }
                }

                // The detector box includes trailing icon/button graphics (for example the arrow
                // next to a menu label). Only the recognized glyphs are text that the overlay
                // actually replaces; trim the right edge to the last non-space glyph so those
                // controls remain visible. Keep the vertical bounds for font/line metrics.
                int? lastInkRight = null;
                foreach (OcrGlyph glyph in glyphs)
                {
                    if (!string.IsNullOrWhiteSpace(glyph.Text))
                    {
                        lastInkRight = lastInkRight.HasValue
                            ? Math.Max(lastInkRight.Value, glyph.Box.Right)
                            : glyph.Box.Right;
                    }
                }

                if (lastInkRight.HasValue && lastInkRight.Value > rect.X + 2)
                {
                    // Only trim a trailing region that is clearly separate from the last glyph.
                    // Character alignment boxes are slightly narrower than the rendered ink; using
                    // them unconditionally leaves a sliver of the final letter visible (for example
                    // the right stem of the title "LearnEnglish"). A real trailing arrow/button has
                    // a visible gap, while the final glyph's ink usually ends within a few pixels of
                    // its estimate.
                    int gap = rect.Right - lastInkRight.Value;
                    int iconGapThreshold = Math.Max(6, (int)Math.Ceiling(rect.Height * 0.45));
                    if (gap > iconGapThreshold)
                    {
                        int trimmedWidth = Math.Min(rect.Width, lastInkRight.Value - rect.X);
                        if (trimmedWidth >= 3)
                        {
                            rect = new RectI(rect.X, rect.Y, trimmedWidth, rect.Height);
                        }
                    }
                }
            }

            SampledColor background = OverlayColorSampler.Sample(bgr, imageWidth, imageHeight, rect);
            for (int glyphIndex = 0; glyphIndex < glyphs.Count; glyphIndex++)
            {
                OcrGlyph glyph = glyphs[glyphIndex];
                double luminance = string.IsNullOrWhiteSpace(glyph.Text)
                    ? -1
                    : OverlayColorSampler.MeasureInkLuminance(
                        bgr,
                        imageWidth,
                        imageHeight,
                        glyph.Box,
                        background);
                glyphs[glyphIndex] = glyph with { InkLuminance = luminance };
            }

            int inkHeight = OverlayColorSampler.MeasureInkHeight(
                bgr,
                imageWidth,
                imageHeight,
                rect,
                background);
            lines.Add(new OcrLine(
                text,
                rect,
                line.RecognitionScore,
                inkHeight,
                glyphs.Count > 0 ? glyphs : null));
        }

        return lines;
    }

    private static List<OcrLine> Deduplicate(List<OcrLine> lines)
    {
        var result = new List<OcrLine>();
        foreach (OcrLine line in lines.OrderByDescending(l => l.Confidence))
        {
            bool duplicate = result.Any(existing =>
            {
                if (!existing.Box.Intersects(line.Box))
                {
                    return false;
                }

                int intersection = existing.Box.IntersectionArea(line.Box);
                int smaller = Math.Min(existing.Box.Area, line.Box.Area);
                if (smaller <= 0 || intersection / (double)smaller < 0.55)
                {
                    return false;
                }

                return string.Equals(TextNormalizer.NormalizeForSignature(existing.Text), TextNormalizer.NormalizeForSignature(line.Text), StringComparison.Ordinal);
            });

            if (!duplicate)
            {
                result.Add(line);
            }
        }

        return result;
    }

    private static List<OcrLine> PreferCyrillicEngine(List<OcrLine> lines, bool chineseLoaded, bool eastSlavicLoaded)
    {
        if (!chineseLoaded || !eastSlavicLoaded)
        {
            return lines;
        }

        // We do not tag the source engine on OcrLine, so keep the highest-confidence line per
        // overlapping region. This is a safe, deterministic tie-breaker.
        var result = new List<OcrLine>();
        foreach (OcrLine line in lines.OrderByDescending(l => l.Confidence))
        {
            bool overlaps = result.Any(existing =>
            {
                int intersection = existing.Box.IntersectionArea(line.Box);
                int smaller = Math.Min(existing.Box.Area, line.Box.Area);
                return smaller > 0 && intersection / (double)smaller > 0.55;
            });
            if (!overlaps)
            {
                result.Add(line);
            }
        }

        return result;
    }

    private async Task EnsureLoadedAsync(bool includeCjkLatin, bool includeRussian, CancellationToken cancellationToken)
    {
        bool qualityChanged = loadedQuality != settings.OcrQuality && (chineseEngine is not null || eastSlavicEngine is not null);
        if (qualityChanged)
        {
            DisposeEngines();
        }

        if (loadedQuality != settings.OcrQuality)
        {
            loadedQuality = settings.OcrQuality;
        }

        OcrQuality quality = settings.OcrQuality == OcrQuality.CpuSmall ? OcrQuality.CpuSmall : OcrQuality.Auto;
        PaddleOcrOptions options = CreateOptions(quality);

        if (includeCjkLatin && chineseEngine is null)
        {
            if (quality == OcrQuality.CpuSmall)
            {
                chineseEngine = await PaddleOcrAll.LoadAsync(ChineseV6SmallModels.Default, options, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                chineseEngine = await PaddleOcrAll.LoadAsync(ChineseV6MediumModels.Default, options, cancellationToken).ConfigureAwait(false);
            }

            diagnostics.SetOcrModel(CurrentModelDescription);
        }

        if (includeRussian && eastSlavicEngine is null)
        {
            PaddleOcrModelBundle bundle = quality == OcrQuality.CpuSmall ? ChineseV6SmallModels.Default : ChineseV6MediumModels.Default;
            using Stream detection = bundle.Detection.OpenRead();
            using Stream classification = (bundle.Classification ?? bundle.Detection).OpenRead();
            using Stream recognition = EastSlavicV5Model.OpenRead();
            using Stream dictionary = EastSlavicV5Model.OpenDictionary();
            eastSlavicEngine = await PaddleOcrAll.LoadAsync(detection, classification, recognition, dictionary, options, cancellationToken).ConfigureAwait(false);
            diagnostics.SetOcrModel(CurrentModelDescription);
        }
    }

    private static PaddleOcrOptions CreateOptions(OcrQuality quality)
    {
        OcrBackend backend = quality == OcrQuality.CpuSmall ? OcrBackend.Cpu : OcrBackend.Auto;
        return new PaddleOcrOptions
        {
            Detector = new PaddleOcrDetectorOptions
            {
                Backend = backend,
                LimitSideLength = ReadEnvironmentInt("SCREENLINGO_OCR_LIMIT_SIDE", 1280),
                MinSideLength = ReadEnvironmentInt("SCREENLINGO_OCR_MIN_SIDE", 128)
            },
            Classifier = new PaddleOcrClassifierOptions { Backend = backend },
            Recognizer = new PaddleOcrRecognizerOptions { Backend = backend },
            LineWorkerCount = Math.Clamp(Environment.ProcessorCount / 2, 1, 4)
        };
    }

    private static int ReadEnvironmentInt(string name, int fallback)
    {
        string? value = Environment.GetEnvironmentVariable(name);
        return int.TryParse(value, out int parsed) && parsed >= 0 ? parsed : fallback;
    }

    private void DisposeEngines()
    {
        chineseEngine?.Dispose();
        chineseEngine = null;
        eastSlavicEngine?.Dispose();
        eastSlavicEngine = null;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        DisposeEngines();
        loadGate.Dispose();
        runGate.Dispose();
    }
}
