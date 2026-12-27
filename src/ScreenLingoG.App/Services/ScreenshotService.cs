using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenLingoG.Core;
using Image = System.Windows.Controls.Image;

namespace ScreenLingoG.App.Services;

public sealed class ScreenshotService
{
    private readonly AppSettings settings;
    private readonly CaptureService capture;
    private readonly OcrService ocr;
    private readonly TranslationService translation;
    private readonly ModelLibraryService models;
    private readonly GlossaryStore glossary;
    private readonly ScreenTranslationService screen;
    private volatile bool busy;

    public ScreenshotService(
        AppSettings settings,
        CaptureService capture,
        OcrService ocr,
        TranslationService translation,
        ModelLibraryService models,
        GlossaryStore glossary,
        ScreenTranslationService screen)
    {
        this.settings = settings;
        this.capture = capture;
        this.ocr = ocr;
        this.translation = translation;
        this.models = models;
        this.glossary = glossary;
        this.screen = screen;
    }

    public bool IsBusy => busy;

    public async Task StartAsync()
    {
        if (busy)
        {
            return;
        }

        busy = true;
        bool pausedAuto = false;
        try
        {
            ModelDefinition? model = models.ResolveOrFirst(settings.ScreenModelId);
            if (model is null)
            {
                MessageBox.Show(
                    "尚未选择翻译模型。请先在“模型”页导入 GGUF 模型，再使用截图翻译。",
                    "ScreenLingoG",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            if (screen.IsRunning)
            {
                screen.Pause("截图翻译");
                pausedAuto = true;
            }

            while (true)
            {
                CapturedFrame frame;
                try
                {
                    frame = await Task.Run(() => capture.CapturePrimaryScreen());
                }
                catch (Exception ex)
                {
                    MessageBox.Show("无法捕获屏幕：" + ex.Message, "ScreenLingoG", MessageBoxButton.OK, MessageBoxImage.Warning);
                    break;
                }

                BitmapSource fullImage = CreateBitmapSource(frame.Bgr24, frame.Width, frame.Height);
                var selectionWindow = new ScreenshotSelectionWindow(frame, fullImage);
                selectionWindow.Show();
                RectI? rectangle = await selectionWindow.Selection;
                if (rectangle is null)
                {
                    break;
                }

                bool reselect = await ShowResultWindowAsync(frame, rectangle.Value, model);
                if (!reselect)
                {
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("截图翻译失败：" + ex.Message, "ScreenLingoG", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            if (pausedAuto)
            {
                screen.Resume();
            }

            busy = false;
        }
    }

    private async Task<bool> ShowResultWindowAsync(CapturedFrame frame, RectI rawRect, ModelDefinition model)
    {
        RectI rect = ClampRect(rawRect, frame.Width, frame.Height);
        if (rect.Width < 8 || rect.Height < 8)
        {
            return false;
        }

        byte[] cropBgr = Crop(frame.Bgr24, frame.Width, rect);
        BitmapSource cropImage = CreateBitmapSource(cropBgr, rect.Width, rect.Height);
        var blocks = new List<ScreenshotBlock>();

        // Tight screenshot selections (for example a thin strip containing only navigation
        // labels) give PP-OCR too little vertical context; adjacent labels on the same row can
        // be merged into one recognized line. OCR a slightly padded copy of the frozen frame
        // and keep only the lines whose center lies inside the user's actual selection. The
        // displayed/result image remains exactly the selected crop.
        const int horizontalPadding = 8;
        const int verticalPadding = 32;
        int paddedX = Math.Max(0, rect.X - horizontalPadding);
        int paddedY = Math.Max(0, rect.Y - verticalPadding);
        int paddedRight = Math.Min(frame.Width, rect.Right + horizontalPadding);
        int paddedBottom = Math.Min(frame.Height, rect.Bottom + verticalPadding);
        var paddedRect = new RectI(
            paddedX,
            paddedY,
            Math.Max(1, paddedRight - paddedX),
            Math.Max(1, paddedBottom - paddedY));
        byte[] paddedBgr = paddedRect == rect ? cropBgr : Crop(frame.Bgr24, frame.Width, paddedRect);
        var selectionInPadded = new RectI(
            rect.X - paddedRect.X,
            rect.Y - paddedRect.Y,
            rect.Width,
            rect.Height);

        var window = new ScreenshotResultWindow(
            cropImage,
            rect.Width,
            rect.Height,
            blocks,
            settings.TargetLanguage,
            hasCode: false,
            settings.ScreenshotDefaultMode,
            model.Name,
            cropBgr);

        var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var job = new ScreenshotJob(
            this,
            window,
            blocks,
            new OcrInputImage(cropBgr, rect.Width, rect.Height),
            new OcrInputImage(paddedBgr, paddedRect.Width, paddedRect.Height),
            selectionInPadded,
            model,
            settings.TargetLanguage);

        window.TargetLanguageChanged += (_, language) => job.ChangeTarget(language);
        window.Closed += (_, _) =>
        {
            job.Cancel();
            closed.TrySetResult(window.ReselectRequested);
        };

        window.Show();
        job.Start();

        bool reselect = await closed.Task;
        job.Cancel();
        return reselect;
    }

    private static RectI ClampRect(RectI rect, int width, int height)
    {
        int x = Math.Clamp(rect.X, 0, Math.Max(0, width - 1));
        int y = Math.Clamp(rect.Y, 0, Math.Max(0, height - 1));
        int w = Math.Clamp(rect.Width, 1, width - x);
        int h = Math.Clamp(rect.Height, 1, height - y);
        return new RectI(x, y, w, h);
    }

    private static byte[] Crop(byte[] source, int sourceWidth, RectI rect)
    {
        byte[] target = new byte[rect.Width * rect.Height * 3];
        int rowBytes = rect.Width * 3;
        for (int y = 0; y < rect.Height; y++)
        {
            int sourceIndex = ((rect.Y + y) * sourceWidth + rect.X) * 3;
            Buffer.BlockCopy(source, sourceIndex, target, y * rowBytes, rowBytes);
        }

        return target;
    }

    private static BitmapSource CreateBitmapSource(byte[] bgr, int width, int height)
    {
        BitmapSource source = BitmapSource.Create(
            width,
            height,
            96,
            96,
            PixelFormats.Bgr24,
            null,
            bgr,
            width * 3);
        source.Freeze();
        return source;
    }

    private sealed class ScreenshotJob : IDisposable
    {
        private readonly ScreenshotService owner;
        private readonly ScreenshotResultWindow window;
        private readonly List<ScreenshotBlock> visibleBlocks;
        private readonly OcrInputImage image;
        private readonly OcrInputImage ocrImage;
        private readonly RectI ocrSelection;
        private readonly ModelDefinition model;
        private readonly CancellationTokenSource lifetime = new();
        private Language target;
        private IReadOnlyList<OcrBlock>? rawBlocks;
        private CancellationTokenSource? translationCts;
        private int generation;
        private bool disposed;

        public ScreenshotJob(
            ScreenshotService owner,
            ScreenshotResultWindow window,
            List<ScreenshotBlock> visibleBlocks,
            OcrInputImage image,
            OcrInputImage ocrImage,
            RectI ocrSelection,
            ModelDefinition model,
            Language target)
        {
            this.owner = owner;
            this.window = window;
            this.visibleBlocks = visibleBlocks;
            this.image = image;
            this.ocrImage = ocrImage;
            this.ocrSelection = ocrSelection;
            this.model = model;
            this.target = target;
        }

        public void Start()
        {
            _ = RunOcrAsync();
        }

        private Language[] SelectedSources()
        {
            Language[] sources = owner.settings.SourceLanguages.Distinct().ToArray();
            return sources.Length > 0 ? sources : LanguageCatalog.All.ToArray();
        }

        public void ChangeTarget(Language language)
        {
            if (disposed || target == language)
            {
                return;
            }

            target = language;
            if (rawBlocks is null)
            {
                return;
            }

            RebuildForTarget();
        }

        public void Cancel()
        {
            if (disposed)
            {
                return;
            }

            try
            {
                lifetime.Cancel();
                translationCts?.Cancel();
            }
            catch
            {
                // Cancellation races are expected when a window closes.
            }
        }

        private async Task RunOcrAsync()
        {
            try
            {
                IReadOnlyList<OcrLine> lines = await owner.ocr.RecognizeAsync(
                    ocrImage,
                    SelectedSources(),
                    lifetime.Token).ConfigureAwait(true);

                if (lifetime.IsCancellationRequested)
                {
                    return;
                }

                // The OCR image contains a safety margin around the selection. Lines whose center
                // is outside the user's selection are ignored; kept lines are shifted back into
                // the selected crop's coordinate system.
                lines = lines
                    .Where(line =>
                    {
                        double centerX = line.Box.X + line.Box.Width / 2.0;
                        double centerY = line.Box.Y + line.Box.Height / 2.0;
                        return centerX >= ocrSelection.X &&
                               centerX < ocrSelection.Right &&
                               centerY >= ocrSelection.Y &&
                               centerY < ocrSelection.Bottom;
                    })
                    .Select(line => line with
                    {
                        Box = new RectI(
                            line.Box.X - ocrSelection.X,
                            line.Box.Y - ocrSelection.Y,
                            line.Box.Width,
                            line.Box.Height)
                    })
                    .ToList();

                rawBlocks = OcrTextGrouper.Group(
                        lines,
                        owner.settings.SkipLowConfidence ? OcrLine.MinUsefulConfidence : 0.0)
                    .Select(block => BulletGlyphRestorer.Restore(block, image.Bgr24, image.Width, image.Height))
                    .ToList();

                bool hasCode = rawBlocks.Any(b => CodeProtection.IsCodeLike(b.Text));
                if (hasCode && owner.settings.ScreenshotSidePanelForCode && !window.UserChangedMode)
                {
                    window.SetMode(ScreenshotDisplayMode.SideBySide);
                }

                RebuildForTarget();
            }
            catch (OperationCanceledException)
            {
                // The result window was closed while OCR was starting.
            }
            catch (Exception ex)
            {
                if (!lifetime.IsCancellationRequested)
                {
                    window.SetStatus("文字识别失败：" + ex.Message);
                }
            }
        }

        private void RebuildForTarget()
        {
            if (rawBlocks is null)
            {
                return;
            }

            translationCts?.Cancel();
            translationCts?.Dispose();
            translationCts = new CancellationTokenSource();

            visibleBlocks.Clear();
            Language[] sources = SelectedSources();
            foreach (OcrBlock raw in rawBlocks)
            {
                if (!TextNormalizer.HasMeaningfulText(raw.Text) ||
                    TextNormalizer.IsNumericNoise(raw.Text) ||
                    (owner.settings.SkipLowConfidence &&
                     raw.Lines.Count > 0 &&
                     TextNormalizer.IsLikelyIconNoise(raw.Text, raw.Lines.Max(line => line.Confidence))) ||
                    TextNormalizer.IsTrivialUiText(raw.Text))
                {
                    continue;
                }

                Language? source = LanguageSelector.ResolveSourceLanguage(raw.Text, sources, target, out _);
                if (source is null)
                {
                    continue;
                }

                SampledColor background = OverlayColorSampler.Sample(image.Bgr24, image.Width, image.Height, raw.Box);
                (byte R, byte G, byte B) foreground = OverlayColorSampler.SampleForeground(
                    image.Bgr24,
                    image.Width,
                    image.Height,
                    raw.Box,
                    background);
                double lineHeight = OcrMetrics.MedianLineHeight(raw.Lines);
                visibleBlocks.Add(new ScreenshotBlock
                {
                    SourceText = raw.Text,
                    Box = raw.Box,
                    IsCode = CodeProtection.IsCodeLike(raw.Text),
                    SourceLanguage = source.Value,
                    Background = background,
                    Foreground = foreground,
                    LineHeight = lineHeight,
                    SourceLines = raw.Lines
                });
            }

            window.SetObstacleBoxes(rawBlocks.Select(block => block.Box));
            window.RefreshBlocks();
            if (visibleBlocks.Count == 0)
            {
                window.SetStatus("没有检测到可翻译文字。");
                return;
            }

            window.SetStatus("正在翻译…");
            int currentGeneration = ++generation;
            _ = TranslateAsync(currentGeneration, target, translationCts.Token);
        }

        private async Task TranslateAsync(int currentGeneration, Language currentTarget, CancellationToken cancellationToken)
        {
            int translated = 0;
            int failed = 0;
            int processed = 0;
            foreach (ScreenshotBlock block in visibleBlocks.ToArray())
            {
                if (cancellationToken.IsCancellationRequested || currentGeneration != generation)
                {
                    return;
                }

                var request = new TranslationRequest
                {
                    Text = block.SourceText,
                    SourceLanguage = block.SourceLanguage,
                    TargetLanguage = currentTarget,
                    ModelId = model.Id,
                    ModelName = model.Name,
                    ModelPath = model.EffectivePath,
                    ShardPaths = model.ShardPaths,
                    GlossaryVersion = owner.glossary.Version,
                    ApplyCodeProtection = false,
                    ProtectCodeTokens = false,
                    UseCache = true,
                    IsFromScreenshot = true,
                    MaxOutputTokens = owner.settings.ModelRuntime.MaxOutputTokens,
                    Temperature = owner.settings.ModelRuntime.Temperature,
                    SystemPromptOverride = TranslationPrompt.ScreenCoverageInstructionsFor(currentTarget),
                    StopWords = owner.settings.ModelRuntime.StopWords
                };
                try
                {
                    TranslationResponse response = await owner.translation.TranslateAsync(
                        request,
                        cancellationToken).ConfigureAwait(true);

                    if (cancellationToken.IsCancellationRequested || currentGeneration != generation)
                    {
                        return;
                    }

                    if (response.Skipped || string.IsNullOrWhiteSpace(response.TranslatedText))
                    {
                        block.Failed = true;
                        block.Translation = null;
                        failed++;
                    }
                    else
                    {
                        string repaired = await owner.translation.RepairLineCoverageAsync(
                                request,
                                block.SourceText,
                                TranslationLayout.PreserveBulletLines(block.SourceText, response.TranslatedText),
                                cancellationToken)
                            .ConfigureAwait(true);
                        if (cancellationToken.IsCancellationRequested || currentGeneration != generation)
                        {
                            return;
                        }

                        block.Failed = false;
                        block.Translation = repaired;
                        translated++;
                    }

                    processed++;
                    window.SetStatus($"正在翻译 {processed}/{visibleBlocks.Count}…");
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (TranslationFailedException ex) when (ex.ValidationFailure)
                {
                    // A block made entirely of names can fail the whole-block target-script check.
                    // Retry it through the per-line coverage path before keeping the source pixels.
                    if (cancellationToken.IsCancellationRequested || currentGeneration != generation)
                    {
                        return;
                    }

                    string repaired = await owner.translation.RepairLineCoverageAsync(
                            request,
                            block.SourceText,
                            block.SourceText,
                            cancellationToken)
                        .ConfigureAwait(true);
                    if (cancellationToken.IsCancellationRequested || currentGeneration != generation)
                    {
                        return;
                    }

                    if (!string.IsNullOrWhiteSpace(repaired) &&
                        TranslationValidator.HasTargetScript(repaired, currentTarget))
                    {
                        block.Failed = false;
                        block.Translation = repaired;
                        translated++;
                    }
                    else
                    {
                        // A single game label failing validation must not abort the rest of the
                        // screenshot. Keep the original pixels for that block and continue.
                        block.Failed = true;
                        block.Translation = null;
                        failed++;
                    }

                    processed++;
                    window.SetStatus($"正在翻译 {processed}/{visibleBlocks.Count}…");
                }
                catch (TranslationFailedException ex)
                {
                    if (!cancellationToken.IsCancellationRequested && currentGeneration == generation)
                    {
                        block.Failed = true;
                        block.Translation = null;
                        window.RefreshBlocks();
                        window.SetStatus("翻译失败：" + ex.Message);
                    }

                    return;
                }
                catch (Exception ex)
                {
                    if (!cancellationToken.IsCancellationRequested && currentGeneration == generation)
                    {
                        block.Failed = true;
                        block.Translation = null;
                        window.RefreshBlocks();
                        window.SetStatus("翻译失败：" + ex.Message);
                    }

                    return;
                }
            }

            if (!cancellationToken.IsCancellationRequested && currentGeneration == generation)
            {
                // Rebuild the result card once after the batch instead of after every segment. The
                // old per-segment rebuild made the whole overlay shift and redraw repeatedly.
                window.RefreshBlocks();
                string status = translated > 0
                    ? $"已翻译 {translated} 段。"
                    : "没有生成译文。";
                if (failed > 0)
                {
                    status += $" {failed} 段未生成译文，已保留原文。";
                }

                window.SetStatus(status);
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            try
            {
                lifetime.Cancel();
                translationCts?.Cancel();
            }
            catch
            {
                // Ignore cancellation races.
            }

            translationCts?.Dispose();
            lifetime.Dispose();
        }
    }
}
