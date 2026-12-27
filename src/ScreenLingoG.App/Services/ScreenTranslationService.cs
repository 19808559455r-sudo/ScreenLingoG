using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using ScreenLingoG.Core;

namespace ScreenLingoG.App.Services;

public sealed class ScreenTranslationService : IDisposable
{
    private static readonly bool DebugPerf = Environment.GetEnvironmentVariable("SCREENLINGO_DEBUG_PERF") == "1";
    private readonly AppSettings settings;
    private readonly ForegroundTracker foreground;
    private readonly CaptureService capture;
    private readonly OcrService ocr;
    private readonly TranslationService translation;
    private readonly LlamaTextEngine engine;
    private readonly OverlayManager overlay;
    private readonly DiagnosticsService diagnostics;
    private readonly ModelLibraryService models;
    private readonly GlossaryStore glossary;

    private readonly object gate = new();
    private CancellationTokenSource? cts;
    private Task? loopTask;
    private volatile bool running;
    private int pauseCount;
    private string pauseReason = string.Empty;
    private long epoch;
    private bool forceRefresh = true;
    private bool bypassFrameGate;
    private readonly FrameGate frameGate = new();
    private readonly TextStabilizer stabilizer = new();
    private string? lastTranslationConfig;
    private string? lastCaptureConfig;
    private IntPtr lastTarget;
    private RectI lastGeometry;
    private bool hasGeometry;
    private readonly List<DisplayedBlock> displayed = [];
    private readonly Dictionary<string, string> localTranslations = new(StringComparer.Ordinal);
    private bool hasTranslationFailures;
    private int failureRetryCount;
    private DateTime failureRetryAfterUtc;
    private int consecutiveCaptureFailures;
    private int consecutiveLoopErrors;
    private IReadOnlyList<RectI> screenObstacles = [];
    private IReadOnlyList<OcrLine>? lastOcrLines;
    private int lastOcrWidth;
    private int lastOcrHeight;
    private CapturedFrame? lastFrame;
    private string statusText = "已停止";
    private string? lastError;
    private bool disposed;

    public ScreenTranslationService(
        AppSettings settings,
        ForegroundTracker foreground,
        CaptureService capture,
        OcrService ocr,
        TranslationService translation,
        LlamaTextEngine engine,
        OverlayManager overlay,
        DiagnosticsService diagnostics,
        ModelLibraryService models,
        GlossaryStore glossary)
    {
        this.settings = settings;
        this.foreground = foreground;
        this.capture = capture;
        this.ocr = ocr;
        this.translation = translation;
        this.engine = engine;
        this.overlay = overlay;
        this.diagnostics = diagnostics;
        this.models = models;
        this.glossary = glossary;
    }

    public event EventHandler? StateChanged;

    public bool IsRunning => running;

    public bool IsPaused
    {
        get { lock (gate) { return pauseCount > 0; } }
    }

    public string StatusText
    {
        get { lock (gate) { return statusText; } }
    }

    public string? LastError
    {
        get { lock (gate) { return lastError; } }
    }

    public async Task StartAsync()
    {
        Task newLoop;
        lock (gate)
        {
            if (running)
            {
                return;
            }

            running = true;
            pauseCount = 0;
            pauseReason = string.Empty;
            cts = new CancellationTokenSource();
            CancellationToken token = cts.Token;
            Interlocked.Increment(ref epoch);
            forceRefresh = true;
            bypassFrameGate = false;
            frameGate.Reset();
            stabilizer.Reset();
            displayed.Clear();
            hasTranslationFailures = false;
            failureRetryCount = 0;
            consecutiveCaptureFailures = 0;
            consecutiveLoopErrors = 0;
            lastFrame = null;
            lastOcrLines = null;
            lastTarget = IntPtr.Zero;
            hasGeometry = false;
            statusText = "正在启动…";
            lastError = null;
            diagnostics.SetRunning(true);
            diagnostics.SetPaused(false);
            diagnostics.ClearError();
            newLoop = Task.Run(() => RunLoopAsync(token));
            loopTask = newLoop;
        }

        overlay.Clear();
        RaiseState();
        await Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? toCancel;
        Task? toAwait;
        lock (gate)
        {
            running = false;
            toCancel = cts;
            toAwait = loopTask;
            cts = null;
            loopTask = null;
            pauseCount = 0;
            pauseReason = string.Empty;
            Interlocked.Increment(ref epoch);
            diagnostics.SetRunning(false);
            diagnostics.SetPaused(false);
            statusText = "正在停止…";
        }

        overlay.Clear();
        if (toCancel is not null)
        {
            try
            {
                toCancel.Cancel();
            }
            catch
            {
                // Ignore cancellation races with a finishing loop.
            }
        }

        if (toAwait is not null)
        {
            try
            {
                await toAwait.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when the stop hotkey cancels an in-flight OCR or generation.
            }
            catch (Exception)
            {
                // The loop reports its own errors; stopping must always complete.
            }
        }

        lock (gate)
        {
            displayed.Clear();
            lastFrame = null;
            lastOcrLines = null;
            frameGate.Reset();
            stabilizer.Reset();
            hasGeometry = false;
            statusText = "已停止";
        }

        overlay.Clear();
        if (settings.ReleaseModelOnStop)
        {
            try
            {
                await engine.UnloadAsync().ConfigureAwait(false);
            }
            catch
            {
                // Model unloading is best-effort during stop.
            }
        }

        toCancel?.Dispose();
        RaiseState();
    }

    public void Pause(string reason)
    {
        lock (gate)
        {
            if (!running)
            {
                return;
            }

            if (pauseCount == 0)
            {
                pauseReason = reason;
                Interlocked.Increment(ref epoch);
                forceRefresh = true;
            }

            pauseCount++;
            statusText = string.IsNullOrWhiteSpace(pauseReason) ? "已暂停" : "已暂停：" + pauseReason;
            diagnostics.SetPaused(true);
        }

        overlay.SetVisible(false);
        RaiseState();
    }

    public void Resume()
    {
        bool becameActive = false;
        lock (gate)
        {
            if (pauseCount == 0)
            {
                return;
            }

            pauseCount--;
            if (pauseCount == 0)
            {
                pauseReason = string.Empty;
                if (running)
                {
                    displayed.Clear();
                    lastOcrLines = null;
                    frameGate.Reset();
                    stabilizer.Reset();
                    forceRefresh = true;
                    bypassFrameGate = false;
                    Interlocked.Increment(ref epoch);
                    statusText = "运行中";
                    diagnostics.SetPaused(false);
                    becameActive = true;
                }
            }
        }

        if (becameActive)
        {
            overlay.SetVisible(false);
        }

        RaiseState();
    }

    /// <summary>Invalidates the current screen translation after a model/language/glossary change.</summary>
    public void RequestRefresh(bool invalidateModelCache = false)
    {
        lock (gate)
        {
            Interlocked.Increment(ref epoch);
            forceRefresh = true;
            bypassFrameGate = false;
            frameGate.Reset();
            stabilizer.Reset();
            displayed.Clear();
            localTranslations.Clear();
            hasTranslationFailures = false;
            failureRetryCount = 0;
            lastFrame = null;
            lastOcrLines = null;
            lastTranslationConfig = null;
            hasGeometry = false;
        }

        if (invalidateModelCache)
        {
            translation.InvalidateCache();
        }

        overlay.Clear();
        RaiseState();
    }

    public string? CurrentTargetText
    {
        get
        {
            CaptureTargetInfo? target = foreground.CurrentTarget;
            return target is null ? null : $"{target.ProcessName} · {target.Title}";
        }
    }

    private async Task RunLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && running)
        {
            try
            {
                await Task.Delay(Math.Clamp(settings.MonitorIntervalMs, 80, 2000), token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (!running)
            {
                break;
            }

            if (IsPaused)
            {
                continue;
            }

            try
            {
                await ProcessCycleAsync(token).ConfigureAwait(false);
                consecutiveLoopErrors = 0;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                diagnostics.Error(ex.Message);
                RecordError("自动翻译出错：" + ex.Message);
                consecutiveLoopErrors++;
                if (consecutiveLoopErrors >= 3)
                {
                    lock (gate)
                    {
                        displayed.Clear();
                    }

                    overlay.Clear();
                }
            }
        }
    }

    private async Task ProcessCycleAsync(CancellationToken token)
    {
        long cycleEpoch = Volatile.Read(ref epoch);
        Language[] sources = settings.SourceLanguages.Distinct().ToArray();
        Language targetLanguage = settings.TargetLanguage;
        if (sources.Length == 0)
        {
            SetStatus("未选择原文语言。");
            return;
        }

        ModelDefinition? model = models.ResolveOrFirst(settings.ScreenModelId);
        string translationConfig = BuildTranslationConfig(model, sources, targetLanguage);
        string captureConfig = settings.CaptureMode.ToString();
        bool translationConfigChanged;
        bool captureConfigChanged;

        lock (gate)
        {
            translationConfigChanged = !string.Equals(lastTranslationConfig, translationConfig, StringComparison.Ordinal);
            captureConfigChanged = !string.Equals(lastCaptureConfig, captureConfig, StringComparison.Ordinal);
            if (translationConfigChanged)
            {
                lastTranslationConfig = translationConfig;
                localTranslations.Clear();
                hasTranslationFailures = false;
                failureRetryCount = 0;
                displayed.Clear();
                lastFrame = null;
                lastOcrLines = null;
                stabilizer.Reset();
                frameGate.Reset();
                hasGeometry = false;
                forceRefresh = true;
                bypassFrameGate = false;
                Interlocked.Increment(ref epoch);
                cycleEpoch = Volatile.Read(ref epoch);
            }

            if (captureConfigChanged)
            {
                lastCaptureConfig = captureConfig;
                displayed.Clear();
                lastFrame = null;
                lastOcrLines = null;
                stabilizer.Reset();
                frameGate.Reset();
                hasGeometry = false;
                forceRefresh = true;
                Interlocked.Increment(ref epoch);
                cycleEpoch = Volatile.Read(ref epoch);
            }
        }

        if (translationConfigChanged)
        {
            translation.InvalidateCache();
            overlay.Clear();
        }

        if (captureConfigChanged)
        {
            overlay.Clear();
        }

        if (model is null)
        {
            SetStatus("未选择翻译模型。请先在“模型”页导入 GGUF 模型。");
            return;
        }

        CaptureTargetInfo? target = null;
        CaptureMode mode = settings.CaptureMode;
        if (mode == CaptureMode.RemoteWindow)
        {
            target = foreground.EnsureValidTarget();
            if (target is null || !target.IsValid)
            {
                SetStatus("等待目标窗口：请先切换到需要翻译的窗口。");
                return;
            }

            bool targetChanged;
            lock (gate)
            {
                targetChanged = lastTarget != target.Handle;
                if (targetChanged)
                {
                    lastTarget = target.Handle;
                    displayed.Clear();
                    lastFrame = null;
                    lastOcrLines = null;
                    stabilizer.Reset();
                    frameGate.Reset();
                    hasGeometry = false;
                    forceRefresh = true;
                    bypassFrameGate = false;
                    Interlocked.Increment(ref epoch);
                    cycleEpoch = Volatile.Read(ref epoch);
                }
            }

            if (targetChanged)
            {
                overlay.Clear();
            }

            diagnostics.SetTargetWindow($"{target.ProcessName} · {target.Title}");
            diagnostics.SetCaptureMode("远程兼容（当前活动窗口）");
        }
        else
        {
            diagnostics.SetTargetWindow("主显示器");
            diagnostics.SetCaptureMode("本地全屏（主显示器）");
        }

        if (IsPaused || Volatile.Read(ref epoch) != cycleEpoch)
        {
            return;
        }

        CapturedFrame frame;
        Stopwatch? captureWatch = DebugPerf ? Stopwatch.StartNew() : null;
        try
        {
            frame = capture.Capture(target ?? new CaptureTargetInfo(IntPtr.Zero, "主显示器", "屏幕", default), mode);
            captureWatch?.Stop();
            consecutiveCaptureFailures = 0;
        }
        catch (CaptureException ex)
        {
            diagnostics.Error(ex.Message);
            RecordError(ex.Message);
            consecutiveCaptureFailures++;
            if (consecutiveCaptureFailures >= 3)
            {
                overlay.Clear();
                lock (gate)
                {
                    displayed.Clear();
                }
            }

            lock (gate)
            {
                lastOcrLines = null;
                hasGeometry = false;
                forceRefresh = true;
            }

            return;
        }

        diagnostics.FrameCaptured();
        bool geometryChanged;
        lock (gate)
        {
            geometryChanged = !hasGeometry || lastGeometry != new RectI(frame.ScreenX, frame.ScreenY, frame.Width, frame.Height);
            if (geometryChanged)
            {
                lastGeometry = new RectI(frame.ScreenX, frame.ScreenY, frame.Width, frame.Height);
                hasGeometry = true;
                frameGate.Reset();
                lastOcrLines = null;
                forceRefresh = true;
            }
        }

        FrameDelta delta = frameGate.Compare(frame.Bgr24, frame.Width, frame.Height);
        bool imageChanged = delta.Changed;
        bool wasForced = forceRefresh || geometryChanged;
        bool wasBypass = bypassFrameGate;
        bool mustProcess = imageChanged || wasForced || wasBypass;
        if (!mustProcess)
        {
            diagnostics.FrameSkipped();
            return;
        }

        diagnostics.FrameChanged();
        lock (gate)
        {
            forceRefresh = false;
            bypassFrameGate = false;
        }

        if (IsPaused || Volatile.Read(ref epoch) != cycleEpoch)
        {
            return;
        }

        IReadOnlyList<OcrLine> lines;
        Stopwatch? ocrWatch = DebugPerf ? Stopwatch.StartNew() : null;
        try
        {
            lines = await AcquireOcrLinesAsync(frame, delta, wasForced, sources, token).ConfigureAwait(false);
            ocrWatch?.Stop();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            diagnostics.Error("OCR 失败：" + ex.Message);
            RecordError("OCR 失败：" + ex.Message);
            return;
        }

        if (IsPaused || Volatile.Read(ref epoch) != cycleEpoch)
        {
            return;
        }

        Stopwatch? groupWatch = DebugPerf ? Stopwatch.StartNew() : null;
        IReadOnlyList<OcrBlock> blocks = OcrTextGrouper.Group(
                lines,
                settings.SkipLowConfidence ? OcrLine.MinUsefulConfidence : 0.0)
            .Select(block => BulletGlyphRestorer.Restore(block, frame.Bgr24, frame.Width, frame.Height))
            .ToList();
        lock (gate)
        {
            screenObstacles = blocks.Select(block => block.Box).ToArray();
        }

        List<Candidate> candidates = BuildCandidates(
            blocks,
            sources,
            targetLanguage,
            settings.CodeProtection,
            settings.SkipHudNumbers,
            settings.SkipLowConfidence);
        string signature = ComputeSignature(candidates);
        groupWatch?.Stop();
        double captureMs = captureWatch?.Elapsed.TotalMilliseconds ?? 0;
        double ocrMs = ocrWatch?.Elapsed.TotalMilliseconds ?? 0;
        double groupMs = groupWatch?.Elapsed.TotalMilliseconds ?? 0;

        StabilizationResult stable = stabilizer.Observe(
            signature,
            DateTime.UtcNow,
            TimeSpan.FromMilliseconds(Math.Clamp(settings.StabilizationMs, 0, 2000)));

        if (stable.State == StabilizationState.Waiting)
        {
            lock (gate)
            {
                bypassFrameGate = true;
            }

            LogPerf("waiting", captureMs, ocrMs, groupMs, lines.Count, candidates.Count);
            SetStatus("等待文字稳定…");
            return;
        }

        if (stable.State == StabilizationState.NoChange)
        {
            if (IsPaused || Volatile.Read(ref epoch) != cycleEpoch)
            {
                return;
            }

            if (hasTranslationFailures && failureRetryCount < 2 && DateTime.UtcNow >= failureRetryAfterUtc)
            {
                // Retry only the blocks that failed; successful translations are served from the
                // local cache, so this does not re-run the whole screen every cycle.
                failureRetryCount++;
                failureRetryAfterUtc = DateTime.UtcNow.AddSeconds(8);
                LogPerf("retry", captureMs, ocrMs, groupMs, lines.Count, candidates.Count);
                await TranslateCandidatesAsync(candidates, frame, model, targetLanguage, cycleEpoch, token)
                    .ConfigureAwait(false);
                return;
            }

            UpdatePositions(candidates, frame);
            return;
        }

        if (IsPaused || Volatile.Read(ref epoch) != cycleEpoch)
        {
            return;
        }

        hasTranslationFailures = false;
        failureRetryCount = 0;
        LogPerf("changed", captureMs, ocrMs, groupMs, lines.Count, candidates.Count);
        await TranslateCandidatesAsync(candidates, frame, model, targetLanguage, cycleEpoch, token).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<OcrLine>> AcquireOcrLinesAsync(
        CapturedFrame frame,
        FrameDelta delta,
        bool forceFull,
        Language[] sources,
        CancellationToken token)
    {
        IReadOnlyList<OcrLine>? previous;
        int previousWidth;
        int previousHeight;
        lock (gate)
        {
            previous = lastOcrLines;
            previousWidth = lastOcrWidth;
            previousHeight = lastOcrHeight;
        }

        if (!forceFull && previous is not null && previousWidth == frame.Width && previousHeight == frame.Height)
        {
            // The frame does not need OCR again (for example the stabilizer re-observes unchanged
            // text). Reuse the previous result.
            if (!delta.Changed)
            {
                return previous;
            }

            if (delta.ChangedBounds is RectI changed)
            {
                RectI region = IncrementalOcr.ExpandChangedRegion(changed, previous, frame.Width, frame.Height);
                double fraction = region.Area / (double)Math.Max(1, frame.Width * frame.Height);
                if (fraction <= 0.45)
                {
                    byte[] crop = CropBgr24(frame.Bgr24, frame.Width, region);
                    IReadOnlyList<OcrLine> partial = await ocr.RecognizeAsync(
                        new OcrInputImage(crop, region.Width, region.Height),
                        sources,
                        token).ConfigureAwait(false);

                    // If OCR found text touching the crop edge, the crop may have cut a line.
                    // Re-run OCR on the whole frame rather than accepting a partial line.
                    if (!IncrementalOcr.TouchesBoundary(partial, region.Width, region.Height))
                    {
                        IReadOnlyList<OcrLine> merged = IncrementalOcr.Merge(previous, region, partial, region.X, region.Y);
                        lock (gate)
                        {
                            lastOcrLines = merged;
                        }

                        return merged;
                    }
                }
            }
        }

        IReadOnlyList<OcrLine> lines = await ocr.RecognizeAsync(frame.ToOcrImage(), sources, token).ConfigureAwait(false);
        lock (gate)
        {
            lastOcrLines = lines;
            lastOcrWidth = frame.Width;
            lastOcrHeight = frame.Height;
        }

        return lines;
    }

    private static byte[] CropBgr24(byte[] source, int sourceWidth, RectI rect)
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

    private async Task TranslateCandidatesAsync(
        List<Candidate> candidates,
        CapturedFrame frame,
        ModelDefinition model,
        Language targetLanguage,
        long cycleEpoch,
        CancellationToken token)
    {
        // Keep the previous overlay on screen while the whole new frame is being translated and
        // only swap at the end. Clearing the canvas per block (the old behavior) made translations
        // flash and appear in pieces.
        Stopwatch? translateWatch = DebugPerf ? Stopwatch.StartNew() : null;
        int modelCalls = 0;
        int translationCacheHits = 0;
        int modelCharacters = 0;
        var previousByKey = new Dictionary<string, string>(StringComparer.Ordinal);
        lock (gate)
        {
            foreach (DisplayedBlock block in displayed)
            {
                previousByKey[TranslationKey(block.Candidate)] = block.Translation;
            }
        }

        if (candidates.Count == 0)
        {
            lock (gate)
            {
                displayed.Clear();
            }

            hasTranslationFailures = false;
            failureRetryCount = 0;
            overlay.Render(frame, [], settings);
            SetStatus("运行中 · 当前画面没有可翻译文字");
            return;
        }

        var nextDisplayed = new List<DisplayedBlock>();
        int skipped = 0;
        int retryableFailures = 0;
        bool fatalError = false;
        foreach (Candidate candidate in candidates)
        {
            if (IsPaused || Volatile.Read(ref epoch) != cycleEpoch)
            {
                return;
            }

            token.ThrowIfCancellationRequested();
            string key = TranslationKey(candidate);
            if (!localTranslations.TryGetValue(key, out string? translatedText))
            {
                if (previousByKey.TryGetValue(key, out string? previousText))
                {
                    // A cache eviction must not force a retranslation of text already on screen.
                    translatedText = previousText;
                    localTranslations[key] = previousText;
                    translationCacheHits++;
                }
                else
                {
                    modelCalls++;
                    modelCharacters += candidate.TranslationInput.Length;
                    var request = new TranslationRequest
                    {
                        Text = candidate.TranslationInput,
                        SourceLanguage = candidate.SourceLanguage,
                        TargetLanguage = targetLanguage,
                        ModelId = model.Id,
                        ModelName = model.Name,
                        ModelPath = model.EffectivePath,
                        ShardPaths = model.ShardPaths,
                        GlossaryVersion = glossary.Version,
                        ApplyCodeProtection = false,
                        ProtectCodeTokens = true,
                        UseCache = true,
                        MaxOutputTokens = settings.ModelRuntime.MaxOutputTokens,
                        Temperature = settings.ModelRuntime.Temperature,
                        SystemPromptOverride = TranslationPrompt.ScreenCoverageInstructionsFor(targetLanguage),
                        StopWords = settings.ModelRuntime.StopWords
                    };

                    try
                    {
                        TranslationResponse response = await translation.TranslateAsync(request, token).ConfigureAwait(false);
                        if (response.Skipped || string.IsNullOrWhiteSpace(response.TranslatedText))
                        {
                            retryableFailures++;
                            diagnostics.Error("已跳过一段文字：" + (response.SkipReason ?? "没有生成译文。"));
                            if (previousByKey.TryGetValue(key, out string? prior))
                            {
                                translatedText = prior;
                            }
                            else
                            {
                                skipped++;
                                continue;
                            }
                        }
                        else
                        {
                            translatedText = TranslationLayout.PreserveBulletLines(candidate.SourceText, response.TranslatedText);
                            translatedText = await translation.RepairLineCoverageAsync(
                                    request,
                                    candidate.SourceText,
                                    translatedText,
                                    token)
                                .ConfigureAwait(false);
                            localTranslations[key] = translatedText;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (TranslationFailedException ex) when (ex.ValidationFailure)
                    {
                        // A block of only player names can fail the whole-block target-script check
                        // even though the model produced text for it. Give the per-line coverage
                        // pass a chance before treating it as untranslatable.
                        string repaired = await translation.RepairLineCoverageAsync(
                                request,
                                candidate.SourceText,
                                candidate.SourceText,
                                token)
                            .ConfigureAwait(false);
                        if (!string.IsNullOrWhiteSpace(repaired) &&
                            TranslationValidator.HasTargetScript(repaired, targetLanguage))
                        {
                            translatedText = repaired;
                            localTranslations[key] = translatedText;
                        }
                        else
                        {
                            diagnostics.Error("已跳过一段文字：" + ex.Message);
                            retryableFailures++;
                            if (previousByKey.TryGetValue(key, out string? prior))
                            {
                                translatedText = prior;
                            }
                            else
                            {
                                skipped++;
                                continue;
                            }
                        }
                    }
                    catch (TranslationFailedException ex)
                    {
                        diagnostics.Error(ex.Message);
                        RecordError(ex.Message);
                        fatalError = true;
                        break;
                    }
                    catch (Exception ex)
                    {
                        diagnostics.Error(ex.Message);
                        RecordError("翻译失败：" + ex.Message);
                        fatalError = true;
                        break;
                    }
                }
            }
            else
            {
                diagnostics.CacheHit();
                translationCacheHits++;
            }

            nextDisplayed.Add(new DisplayedBlock(candidate, translatedText));
        }

        if (fatalError)
        {
            SetStatus("翻译失败，详见诊断页。");
            return;
        }

        if (IsPaused || Volatile.Read(ref epoch) != cycleEpoch)
        {
            return;
        }

        lock (gate)
        {
            displayed.Clear();
            displayed.AddRange(nextDisplayed);
        }

        if (localTranslations.Count > 5000)
        {
            localTranslations.Clear();
        }

        RenderDisplayed(frame);
        if (DebugPerf)
        {
            Console.Error.WriteLine(
                $"[perf {DateTime.Now:HH:mm:ss.fff}] swapped blocks={nextDisplayed.Count} " +
                $"renderElapsed={translateWatch?.Elapsed.TotalMilliseconds ?? 0:F0}ms");
        }

        hasTranslationFailures = retryableFailures > 0;
        failureRetryAfterUtc = DateTime.UtcNow.AddSeconds(8);

        string skippedText = skipped > 0 ? $"（{skipped} 段未生成）" : string.Empty;
        string retryText = retryableFailures > 0 ? $"（{retryableFailures} 段待重试）" : string.Empty;
        int translated = nextDisplayed.Count;
        SetStatus(translated > 0
            ? $"运行中 · 已显示 {translated} 段译文{skippedText}{retryText}"
            : skipped > 0
                ? $"运行中 · {skipped} 段未生成译文"
                : "运行中 · 当前画面没有可翻译文字");
        translateWatch?.Stop();
        if (DebugPerf)
        {
            Console.Error.WriteLine(
                $"[perf {DateTime.Now:HH:mm:ss.fff}] translate blocks={candidates.Count} modelCalls={modelCalls} " +
                $"cacheHits={translationCacheHits} chars={modelCharacters} " +
                $"total={translateWatch?.Elapsed.TotalMilliseconds ?? 0:F0}ms");
        }
    }

    private void UpdatePositions(List<Candidate> candidates, CapturedFrame frame)
    {
        List<DisplayedBlock> current;
        lock (gate)
        {
            current = displayed.ToList();
        }

        if (IsTranslationLayoutStable(candidates, current))
        {
            // Refresh the sampled background but keep the same pixel positions. OCR boxes can
            // move by a pixel or two between frames; feeding those micro-moves to the overlay was
            // the source of visible text jitter.
            RenderDisplayed(frame);
            return;
        }

        var byKey = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DisplayedBlock block in current)
        {
            byKey[TranslationKey(block.Candidate)] = block.Translation;
        }

        var updated = new List<DisplayedBlock>();
        foreach (Candidate candidate in candidates)
        {
            string key = TranslationKey(candidate);
            if (localTranslations.TryGetValue(key, out string? text) || byKey.TryGetValue(key, out text))
            {
                updated.Add(new DisplayedBlock(candidate, text));
            }
        }

        lock (gate)
        {
            displayed.Clear();
            displayed.AddRange(updated);
        }

        RenderDisplayed(frame);
    }

    private static bool IsTranslationLayoutStable(
        IReadOnlyList<Candidate> candidates,
        IReadOnlyList<DisplayedBlock> displayed)
    {
        if (candidates.Count != displayed.Count)
        {
            return false;
        }

        var oldByKey = new Dictionary<string, List<DisplayedBlock>>(StringComparer.Ordinal);
        foreach (DisplayedBlock block in displayed)
        {
            if (!oldByKey.TryGetValue(TranslationKey(block.Candidate), out List<DisplayedBlock>? list))
            {
                list = [];
                oldByKey[TranslationKey(block.Candidate)] = list;
            }

            list.Add(block);
        }

        foreach (Candidate candidate in candidates)
        {
            string key = TranslationKey(candidate);
            if (!oldByKey.TryGetValue(key, out List<DisplayedBlock>? list) || list.Count == 0)
            {
                return false;
            }

            DisplayedBlock previous = list[^1];
            list.RemoveAt(list.Count - 1);
            if (PlacementDiffers(candidate, previous.Candidate))
            {
                return false;
            }
        }

        return true;
    }

    private static bool PlacementDiffers(Candidate left, Candidate right)
    {
        double tolerance = Math.Max(2.0, Math.Max(left.LineHeight, right.LineHeight) * 0.08);
        if (BoxDiffers(left.Box, right.Box, tolerance))
        {
            return true;
        }

        IReadOnlyList<OcrLine>? leftLines = left.SourceLines;
        IReadOnlyList<OcrLine>? rightLines = right.SourceLines;
        if (leftLines is null || rightLines is null || leftLines.Count != rightLines.Count)
        {
            return leftLines is not null || rightLines is not null;
        }

        for (int i = 0; i < leftLines.Count; i++)
        {
            double lineTolerance = Math.Max(2.0, Math.Max(leftLines[i].Box.Height, rightLines[i].Box.Height) * 0.08);
            if (BoxDiffers(leftLines[i].Box, rightLines[i].Box, lineTolerance))
            {
                return true;
            }
        }

        return false;
    }

    private static bool BoxDiffers(RectI left, RectI right, double tolerance) =>
        Math.Abs(left.X - right.X) > tolerance ||
        Math.Abs(left.Y - right.Y) > tolerance ||
        Math.Abs(left.Width - right.Width) > tolerance ||
        Math.Abs(left.Height - right.Height) > tolerance;

    private void RenderDisplayed(CapturedFrame frame)
    {
        if (IsPaused)
        {
            return;
        }

        List<ScreenOverlayBlock> blocks;
        IReadOnlyList<RectI> obstacles;
        lock (gate)
        {
            lastFrame = frame;
            blocks = displayed
                .Select(d => new ScreenOverlayBlock(d.Candidate.SourceText, d.Translation, d.Candidate.Box, d.Candidate.LineHeight, d.Candidate.SourceLines))
                .ToList();
            obstacles = screenObstacles;
        }

        overlay.Render(frame, blocks, settings, obstacles);
    }

    /// <summary>Re-renders the current translations after appearance settings change.</summary>
    public void ReapplyAppearance()
    {
        if (IsPaused)
        {
            return;
        }

        CapturedFrame? frame;
        List<ScreenOverlayBlock> blocks;
        IReadOnlyList<RectI> obstacles;
        lock (gate)
        {
            frame = lastFrame;
            blocks = displayed
                .Select(d => new ScreenOverlayBlock(d.Candidate.SourceText, d.Translation, d.Candidate.Box, d.Candidate.LineHeight, d.Candidate.SourceLines))
                .ToList();
            obstacles = screenObstacles;
        }

        if (frame is not null)
        {
            overlay.Render(frame, blocks, settings, obstacles);
        }
    }

    private static List<Candidate> BuildCandidates(
        IReadOnlyList<OcrBlock> blocks,
        Language[] sources,
        Language targetLanguage,
        bool codeProtection,
        bool skipHudNumbers,
        bool skipLowConfidence)
    {
        var result = new List<Candidate>();
        bool debugCandidates = Environment.GetEnvironmentVariable("SCREENLINGO_DEBUG_CANDIDATES") == "1";
        foreach (OcrBlock block in blocks)
        {
            double blockConfidence = block.Lines.Count == 0
                ? 0
                : block.Lines.Max(line => line.Confidence);
            if (debugCandidates)
            {
                Console.Error.WriteLine(
                    $"[candidates] seen={block.Text.Replace("\n", "\\n")} icon={TextNormalizer.IsLikelyIconNoise(block.Text, blockConfidence)} conf={blockConfidence:0.00} skipNumbers={skipHudNumbers}");
            }

            if (skipHudNumbers && TextNormalizer.IsNumericNoise(block.Text))
            {
                continue;
            }

            string text = block.Text;
            RectI box = block.Box;
            double lineHeight = OcrMetrics.MedianLineHeight(block.Lines);
            IReadOnlyList<OcrLine> sourceLines = block.Lines;

            if (codeProtection && CodeProtection.IsCodeLike(block.Text))
            {
                OcrLine[] commentLines = block.Lines
                    .Where(l => CodeProtection.IsCommentLine(l.Text, includeHashAndStarComments: true))
                    .ToArray();
                if (commentLines.Length == 0)
                {
                    continue;
                }

                text = CodeProtection.ExtractComments(string.Join("\n", commentLines.Select(l => l.Text)));
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                box = commentLines[0].Box;
                for (int i = 1; i < commentLines.Length; i++)
                {
                    box = RectI.Union(box, commentLines[i].Box);
                }

                lineHeight = OcrMetrics.MedianLineHeight(commentLines);
                sourceLines = commentLines;
            }

            if (skipLowConfidence && TextNormalizer.IsLikelyIconNoise(text, blockConfidence))
            {
                if (debugCandidates)
                {
                    Console.Error.WriteLine($"[candidates] skipped-icon={text.Replace("\n", "\\n")}");
                }

                continue;
            }

            if (TextNormalizer.IsTrivialUiText(text))
            {
                continue;
            }

            Language? sourceLanguage = LanguageSelector.ResolveSourceLanguage(text, sources, targetLanguage, out _);
            if (sourceLanguage is null)
            {
                continue;
            }

            if (debugCandidates)
            {
                Console.Error.WriteLine($"[candidates] accepted={text.Replace("\n", "\\n")}");
            }

            result.Add(new Candidate(text, text, sourceLanguage.Value, box, lineHeight, sourceLines));
        }

        return result;
    }

    private string BuildTranslationConfig(ModelDefinition? model, Language[] sources, Language target)
    {
        string stopWords = string.Join("\u001e", settings.ModelRuntime.StopWords);
        return string.Join("|",
            model?.Id ?? "<none>",
            string.Join(",", sources.Select(LanguageCatalog.Code)),
            LanguageCatalog.Code(target),
            settings.CodeProtection,
            settings.SkipHudNumbers,
            settings.SkipLowConfidence,
            settings.OcrQuality,
            glossary.Version,
            settings.ModelRuntime.ContextSize,
            settings.ModelRuntime.GpuLayerCount,
            settings.ModelRuntime.BatchSize,
            settings.ModelRuntime.Threads,
            settings.ModelRuntime.MaxOutputTokens,
            settings.ModelRuntime.Temperature.ToString("0.###"),
            settings.ModelRuntime.SystemPrompt,
            stopWords);
    }

    private static string TranslationKey(Candidate candidate) =>
        $"{candidate.SourceLanguage}\u001f{TextNormalizer.NormalizeForSignature(candidate.TranslationInput)}";

    private static string ComputeSignature(IReadOnlyList<Candidate> candidates)
    {
        if (candidates.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (Candidate candidate in candidates)
        {
            builder.Append(candidate.SourceLanguage).Append('\u001f')
                .Append(TextNormalizer.NormalizeForSignature(candidate.TranslationInput))
                .Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static void LogPerf(
        string state,
        double captureMs,
        double ocrMs,
        double groupMs,
        int lines,
        int candidates)
    {
        if (!DebugPerf)
        {
            return;
        }

        Console.Error.WriteLine(
            $"[perf {DateTime.Now:HH:mm:ss.fff}] state={state} capture={captureMs:F0}ms ocr={ocrMs:F0}ms " +
            $"group={groupMs:F0}ms lines={lines} candidates={candidates}");
    }

    private void SetStatus(string text)
    {
        lock (gate)
        {
            statusText = text;
        }

        RaiseState();
    }

    private void RecordError(string text)
    {
        lock (gate)
        {
            lastError = text;
        }

        RaiseState();
    }

    private void RaiseState()
    {
        try
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch
        {
            // UI subscribers must not be able to break the translation loop.
        }
    }

    private sealed record Candidate(
        string SourceText,
        string TranslationInput,
        Language SourceLanguage,
        RectI Box,
        double LineHeight,
        IReadOnlyList<OcrLine>? SourceLines = null);

    private sealed record DisplayedBlock(Candidate Candidate, string Translation);

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        CancellationTokenSource? toCancel;
        lock (gate)
        {
            running = false;
            toCancel = cts;
            cts = null;
            loopTask = null;
            pauseCount = 0;
            Interlocked.Increment(ref epoch);
        }

        try
        {
            toCancel?.Cancel();
        }
        catch
        {
            // Ignore.
        }

        toCancel?.Dispose();
    }
}
