using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenLingoG.App.Services;
using ScreenLingoG.Core;
using Sdcb.SimdPaddleOCR;

namespace ScreenLingoG.SmokeTest;

internal static class Program
{
    [STAThread]
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.WriteLine("ScreenLingoG smoke test");
        if (args.Length > 0 && args[0] == "--capture")
        {
            return await CaptureDiagnosticAsync(args);
        }

        if (args.Length > 0 && args[0] == "--uia")
        {
            return UiaDiagnostic(args);
        }

        if (args.Length > 0 && args[0] == "--reflect-ocr")
        {
            return ReflectOcrApi();
        }

        if (args.Length > 1 && args[0] == "--ocr-image")
        {
            return await OcrImageDiagnosticAsync(args);
        }

        if (args.Length > 2 && args[0] == "--translate")
        {
            return await TranslateProbeAsync(args);
        }

        if (args.Length == 0 || !File.Exists(args[0]))
        {
            Console.WriteLine("Usage: ScreenLingoG.SmokeTest <model.gguf>");
            return 2;
        }

        string dataDir = Path.GetFullPath(args.Length > 1 ? args[1] : ".tools/smoke-run");
        if (Directory.Exists(dataDir))
        {
            Directory.Delete(dataDir, recursive: true);
        }

        AppPaths.SetDataDirectory(dataDir);
        AppPaths.EnsureDirectories();
        AppSettings settings = SettingsStore.Load();
        settings.ModelRuntime.ContextSize = 4096;
        settings.ModelRuntime.MaxOutputTokens = 192;
        settings.ModelRuntime.GpuLayerCount = 99;
        settings.SourceLanguages = [Language.English, Language.Chinese];
        settings.TargetLanguage = Language.Chinese;

        var diagnostics = new DiagnosticsService();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        try
        {
            var image = RenderSampleImage(out int width, out int height);
            Console.WriteLine($"Test image: {width}x{height}, {image.Length} BGR bytes");

            using var ocr = new OcrService(settings, diagnostics);
            var ocrWatch = System.Diagnostics.Stopwatch.StartNew();
            IReadOnlyList<OcrLine> lines = await ocr.RecognizeAsync(
                new OcrInputImage(image, width, height),
                LanguageCatalog.All,
                cts.Token);
            ocrWatch.Stop();
            Console.WriteLine($"OCR: {lines.Count} lines in {ocrWatch.Elapsed.TotalMilliseconds:0} ms");
            foreach (OcrLine line in lines)
            {
                Console.WriteLine($"  [{line.Confidence:0.00}] {line.Box} {line.Text}");
            }

            IReadOnlyList<OcrBlock> blocks = OcrTextGrouper.Group(lines);
            Console.WriteLine($"Grouped into {blocks.Count} blocks.");
            foreach (OcrBlock block in blocks)
            {
                Language? source = LanguageSelector.ResolveSourceLanguage(block.Text, LanguageCatalog.All, Language.Chinese, out LanguageDetection detection);
                Console.WriteLine($"  block {block.Box} detected={detection.Language}({detection.Confidence:0.00}) source={source?.ToString() ?? "-"} text={block.Text.Replace('\n', ' ')}");
            }

            var models = new ModelLibraryService();
            ModelDefinition model = await models.ImportAsync(args[0], copyToLibrary: false, progress: null, cts.Token);
            Console.WriteLine($"Imported: {model.Name} | {model.Architecture} | {model.Quantization} | ctx={model.ContextLength} | VRAM est={model.EstimatedVramBytes / 1024 / 1024} MB | license={model.License ?? "-"}");

            var glossary = new GlossaryStore(AppPaths.GlossaryPath);
            var cache = new TranslationCache(100);
            using var engine = new LlamaTextEngine(settings, diagnostics);
            var translation = new TranslationService(settings, engine, glossary, cache, diagnostics);
            var request = new TranslationRequest
            {
                Text = "Open the settings menu and download the latest version.",
                SourceLanguage = Language.English,
                TargetLanguage = Language.Chinese,
                ModelId = model.Id,
                ModelName = model.Name,
                ModelPath = model.EffectivePath,
                ShardPaths = model.ShardPaths,
                ApplyCodeProtection = false,
                ProtectCodeTokens = false,
                UseCache = false,
                MaxOutputTokens = 192,
                Temperature = 0.1,
                StopWords = settings.ModelRuntime.StopWords
            };

            TranslationResponse response = await translation.TranslateAsync(request, cts.Token);
            Console.WriteLine($"Translation: {response.TranslatedText}");
            Console.WriteLine($"Metrics: total={response.Metrics.TotalDuration.TotalMilliseconds:0} ms first={response.Metrics.FirstTokenLatency.TotalMilliseconds:0} ms tok/s={response.Metrics.TokensPerSecond:0.0} tokens={response.Metrics.OutputTokens}");

            TranslationResponse second = await translation.TranslateAsync(request, cts.Token);
            Console.WriteLine($"Second run cache: fromCache={second.FromCache} text={second.TranslatedText}");

            var languageCases = new (string Label, Language Source, Language Target, string Text)[]
            {
                ("翻译为日语", Language.English, Language.Japanese, "Open the settings menu and download the latest version."),
                ("翻译为俄语", Language.English, Language.Russian, "Open the settings menu and download the latest version."),
                ("翻译为德语", Language.English, Language.German, "Open the settings menu and download the latest version."),
                ("翻译为法语", Language.English, Language.French, "Open the settings menu and download the latest version."),
                ("中文翻译为英语", Language.Chinese, Language.English, "打开设置菜单并下载最新版本。")
            };

            foreach (var item in languageCases)
            {
                var extraRequest = new TranslationRequest
                {
                    Text = item.Text,
                    SourceLanguage = item.Source,
                    TargetLanguage = item.Target,
                    ModelId = model.Id,
                    ModelName = model.Name,
                    ModelPath = model.EffectivePath,
                    ShardPaths = model.ShardPaths,
                    ApplyCodeProtection = false,
                    ProtectCodeTokens = false,
                    UseCache = false,
                    MaxOutputTokens = 192,
                    Temperature = 0.1,
                    StopWords = settings.ModelRuntime.StopWords
                };
                TranslationResponse extra = await translation.TranslateAsync(extraRequest, cts.Token);
                Console.WriteLine($"{item.Label}: {extra.TranslatedText} ({extra.Metrics.TotalDuration.TotalMilliseconds:0} ms)");
            }

            var protectedRequest = new TranslationRequest
            {
                Text = "Open https://example.com and download the latest version.",
                SourceLanguage = Language.English,
                TargetLanguage = Language.Chinese,
                ModelId = model.Id,
                ModelName = model.Name,
                ModelPath = model.EffectivePath,
                ShardPaths = model.ShardPaths,
                ApplyCodeProtection = false,
                ProtectCodeTokens = true,
                UseCache = false,
                MaxOutputTokens = 192,
                Temperature = 0.1,
                StopWords = settings.ModelRuntime.StopWords
            };
            TranslationResponse protectedResponse = await translation.TranslateAsync(protectedRequest, cts.Token);
            Console.WriteLine($"占位符保护: {protectedResponse.TranslatedText}");
            if (!protectedResponse.TranslatedText.Contains("https://example.com", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The protected URL was not restored in the translation.");
            }

            Console.WriteLine("SMOKE OK");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("SMOKE FAILED: " + ex);
            return 1;
        }
    }

    private static async Task<int> TranslateProbeAsync(string[] args)
    {
        string modelPath = Path.GetFullPath(args[1]);
        string text = args[2];
        string extraPrompt = args.Length > 3 ? args[3] : string.Empty;
        if (!File.Exists(modelPath))
        {
            Console.Error.WriteLine("Model not found: " + modelPath);
            return 2;
        }

        string dataDir = Path.GetFullPath(".tools/translate-probe-data");
        if (Directory.Exists(dataDir))
        {
            Directory.Delete(dataDir, recursive: true);
        }

        AppPaths.SetDataDirectory(dataDir);
        AppPaths.EnsureDirectories();
        AppSettings settings = SettingsStore.Load();
        settings.ModelRuntime.ContextSize = 4096;
        settings.ModelRuntime.MaxOutputTokens = 192;
        settings.ModelRuntime.GpuLayerCount = 99;
        settings.SourceLanguages = [Language.English];
        settings.TargetLanguage = Language.Chinese;
        var diagnostics = new DiagnosticsService();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try
        {
            var models = new ModelLibraryService();
            ModelDefinition model = await models.ImportAsync(modelPath, copyToLibrary: false, progress: null, cts.Token);
            var glossary = new GlossaryStore(AppPaths.GlossaryPath);
            var cache = new TranslationCache(100);
            using var engine = new LlamaTextEngine(settings, diagnostics);
            var translation = new TranslationService(settings, engine, glossary, cache, diagnostics);
            var request = new TranslationRequest
            {
                Text = text,
                SourceLanguage = Language.English,
                TargetLanguage = Language.Chinese,
                ModelId = model.Id,
                ModelName = model.Name,
                ModelPath = model.EffectivePath,
                ShardPaths = model.ShardPaths,
                GlossaryVersion = glossary.Version,
                ApplyCodeProtection = false,
                ProtectCodeTokens = true,
                UseCache = false,
                IsFromScreenshot = true,
                MaxOutputTokens = 192,
                Temperature = 0.1,
                SystemPromptOverride = extraPrompt,
                StopWords = settings.ModelRuntime.StopWords
            };
            Console.WriteLine($"Text: {text}");
            Console.WriteLine($"ExtraPrompt: {extraPrompt}");
            TranslationResponse response = await translation.TranslateAsync(request, cts.Token);
            Console.WriteLine($"Translated: {response.TranslatedText}");
            Console.WriteLine($"Metrics: total={response.Metrics.TotalDuration.TotalMilliseconds:0} ms tok/s={response.Metrics.TokensPerSecond:0.0}");
            return 0;
        }
        catch (TranslationFailedException ex)
        {
            Console.WriteLine($"TRANSLATE FAILED: {ex.Message}");
            return 1;
        }
        catch (Exception ex)
        {
            Console.WriteLine("TRANSLATE ERROR: " + ex);
            return 1;
        }
    }

    private static async Task<int> OcrImageDiagnosticAsync(string[] args)
    {
        string imagePath = Path.GetFullPath(args[1]);
        if (!File.Exists(imagePath))
        {
            Console.Error.WriteLine("Image not found: " + imagePath);
            return 2;
        }

        string dataDir = Path.GetFullPath(".tools/ocr-probe-data");
        if (Directory.Exists(dataDir))
        {
            Directory.Delete(dataDir, recursive: true);
        }

        AppPaths.SetDataDirectory(dataDir);
        AppPaths.EnsureDirectories();
        AppSettings settings = SettingsStore.Load();
        settings.SourceLanguages = [Language.English];
        settings.TargetLanguage = Language.Chinese;

        byte[] bgr = LoadBgr24(imagePath, out int width, out int height);
        Console.WriteLine($"Image: {imagePath} {width}x{height}");
        var diagnostics = new DiagnosticsService();
        using var ocr = new OcrService(settings, diagnostics);
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ocrTimer = System.Diagnostics.Stopwatch.StartNew();
        IReadOnlyList<OcrLine> lines = await ocr.RecognizeAsync(
            new OcrInputImage(bgr, width, height),
            LanguageCatalog.All,
            cts.Token);
        ocrTimer.Stop();

        Console.WriteLine($"Lines: {lines.Count} (OCR {ocrTimer.ElapsedMilliseconds} ms including model load)");
        for (int i = 0; i < lines.Count; i++)
        {
            OcrLine line = lines[i];
            SampledColor lineBackground = OverlayColorSampler.Sample(bgr, width, height, line.Box);
            int glyphHeight = MeasureGlyphHeight(bgr, width, height, line.Box, lineBackground);
            Console.WriteLine(
                $"  L{i:000} [{line.Box.X},{line.Box.Y},{line.Box.Width}x{line.Box.Height}] " +
                $"h={line.Box.Height} gh={glyphHeight} conf={line.Confidence:0.00} {line.Text.Replace('\n', ' ')}");
        }

        OcrBlock[] blocks = OcrTextGrouper.Group(lines).ToArray();
        Console.WriteLine($"Blocks: {blocks.Length}");
        for (int i = 0; i < blocks.Length; i++)
        {
            OcrBlock block = blocks[i];
            int[] heights = block.Lines.Select(l => l.Box.Height).ToArray();
            double median = Median(heights);
            Language? source = LanguageSelector.ResolveSourceLanguage(block.Text, LanguageCatalog.All, Language.Chinese, out LanguageDetection detection);
            Language? screenSource = LanguageSelector.ResolveSourceLanguage(block.Text, [Language.English], Language.Chinese, out _);
            bool code = CodeProtection.IsCodeLike(block.Text);
            SampledColor background = OverlayColorSampler.Sample(bgr, width, height, block.Box);
            (byte R, byte G, byte B) foreground = OverlayColorSampler.SampleForeground(bgr, width, height, block.Box, background);
            Console.WriteLine(
                $"  B{i:000} [{block.Box.X},{block.Box.Y},{block.Box.Width}x{block.Box.Height}] " +
                $"lines={block.Lines.Count} heights=[{string.Join(",", heights)}] median={median:0.0} " +
                $"detect={detection.Language}({detection.Confidence:0.00}) source={source?.ToString() ?? "-"} " +
                $"screenSource={screenSource?.ToString() ?? "-"} code={code} " +
                $"bg={background.R},{background.G},{background.B} complex={background.Complex} fg={foreground.R},{foreground.G},{foreground.B} " +
                $"font={median * 0.68:0.0}");
            Console.WriteLine("    " + block.Text.Replace('\n', ' '));
        }

        Console.WriteLine("Block overlaps:");
        for (int i = 0; i < blocks.Length; i++)
        {
            for (int j = i + 1; j < blocks.Length; j++)
            {
                if (!blocks[i].Box.Intersects(blocks[j].Box))
                {
                    continue;
                }

                int intersection = blocks[i].Box.IntersectionArea(blocks[j].Box);
                int smaller = Math.Min(blocks[i].Box.Area, blocks[j].Box.Area);
                if (smaller > 0 && intersection / (double)smaller >= 0.12)
                {
                    Console.WriteLine(
                        $"  B{i:000} x B{j:000} intersection={intersection / (double)smaller:0.00} " +
                        $"({blocks[i].Text.Replace('\n', ' ')} | {blocks[j].Text.Replace('\n', ' ')})");
                }
            }
        }

        return 0;
    }

    private static int MeasureGlyphHeight(byte[] bgr, int width, int height, RectI box, SampledColor background)
    {
        int left = Math.Clamp(box.X, 0, Math.Max(0, width - 1));
        int right = Math.Clamp(box.Right, 0, width);
        int top = Math.Clamp(box.Y, 0, Math.Max(0, height - 1));
        int bottom = Math.Clamp(box.Bottom, 0, height);
        if (right <= left || bottom <= top)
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

    private static byte[] LoadBgr24(string path, out int width, out int height)
    {
        using FileStream stream = File.OpenRead(path);
        BitmapDecoder decoder = BitmapDecoder.Create(
            stream,
            BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnLoad);
        BitmapSource source = decoder.Frames[0];
        width = source.PixelWidth;
        height = source.PixelHeight;
        FormatConvertedBitmap converted = new(source, PixelFormats.Bgr24, null, 0);
        int stride = width * 3;
        byte[] pixels = new byte[height * stride];
        converted.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    private static double Median(int[] values)
    {
        if (values.Length == 0)
        {
            return 0;
        }

        int[] ordered = values.OrderBy(v => v).ToArray();
        return ordered[ordered.Length / 2];
    }

    private static int UiaDiagnostic(string[] args)
    {
        Console.WriteLine("ScreenLingoG UIA diagnostic");
        IntPtr handle = IntPtr.Zero;
        if (args.Length > 1)
        {
            string raw = args[1].StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? args[1][2..] : args[1];
            long parsed = Convert.ToInt64(raw, args[1].StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? 16 : 10);
            handle = new IntPtr(parsed);
        }

        Console.WriteLine($"edge={handle}");
        AutomationElement root = AutomationElement.FromHandle(handle);
        Console.WriteLine($"focusedBefore={DescribeElement(AutomationElement.FocusedElement)}");

        var editCondition = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit);
        AutomationElementCollection edits = root.FindAll(TreeScope.Descendants, editCondition);
        Console.WriteLine($"edits={edits.Count}");
        foreach (AutomationElement edit in edits)
        {
            string value = string.Empty;
            if (edit.TryGetCurrentPattern(ValuePattern.Pattern, out object? pattern) && pattern is ValuePattern valuePattern)
            {
                value = valuePattern.Current.Value;
            }

            Console.WriteLine($"  edit value=[{value}] focused={edit.Current.HasKeyboardFocus} focusable={edit.Current.IsKeyboardFocusable} class=[{edit.Current.ClassName}]");
        }

        var focusCondition = new PropertyCondition(AutomationElement.HasKeyboardFocusProperty, true);
        AutomationElementCollection focusedElements = root.FindAll(TreeScope.Descendants, focusCondition);
        Console.WriteLine($"focusedElements={focusedElements.Count}");
        foreach (AutomationElement element in focusedElements)
        {
            Console.WriteLine($"  focused {DescribeElement(element)}");
        }

        Console.WriteLine($"focusedAfter={DescribeElement(AutomationElement.FocusedElement)}");
        return 0;
    }

    private static string DescribeElement(AutomationElement? element)
    {
        if (element is null)
        {
            return "<null>";
        }

        try
        {
            string value = string.Empty;
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out object? pattern) && pattern is ValuePattern valuePattern)
            {
                value = valuePattern.Current.Value;
            }

            return $"type={element.Current.ControlType.ProgrammaticName} name=[{element.Current.Name}] " +
                   $"class=[{element.Current.ClassName}] focused={element.Current.HasKeyboardFocus} value=[{value}]";
        }
        catch (Exception ex)
        {
            return $"<error {ex.GetType().Name}: {ex.Message}>";
        }
    }

    private static int ReflectOcrApi()
    {
        var defaults = new PaddleOcrDetectorOptions();
        Console.WriteLine($"Detector defaults: LimitSideLength={defaults.LimitSideLength}, MinSideLength={defaults.MinSideLength}, MaxCandidates={defaults.MaxCandidates}, UseDilation={defaults.UseDilation}, BitmapThreshold={defaults.BitmapThreshold}, BoxThreshold={defaults.BoxThreshold}, UnclipRatio={defaults.UnclipRatio}");
        foreach (Type type in new[] { typeof(PaddleOcrLine), typeof(PaddleOcrCtcSpan), typeof(PaddleOcrCharacterBox), typeof(PaddleOcrRunOptions), typeof(PaddleOcrDetectorOptions) })
        {
            Console.WriteLine("== " + type.FullName + " ==");
            foreach (System.Reflection.PropertyInfo property in type.GetProperties())
            {
                Console.WriteLine($"  P {property.PropertyType} {property.Name}");
            }

            foreach (System.Reflection.MethodInfo method in type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
            {
                string parameters = string.Join(", ", method.GetParameters().Select(parameter => parameter.ParameterType.Name + " " + parameter.Name));
                Console.WriteLine($"  M {method.ReturnType.Name} {method.Name}({parameters})");
            }
        }

        return 0;
    }

    private static async Task<int> CaptureDiagnosticAsync(string[] args)
    {
        if (args.Length < 2)
        {
            Console.WriteLine("Usage: ScreenLingoG.SmokeTest --capture <hwnd> [output.png]");
            return 2;
        }

        long rawHandle = args[1].StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? Convert.ToInt64(args[1][2..], 16)
            : long.Parse(args[1]);
        string output = args.Length > 2 ? args[2] : ".tools/capture-diag.png";
        string dataDir = Path.GetFullPath(".tools/capture-diag-data");
        AppPaths.SetDataDirectory(dataDir);
        AppPaths.EnsureDirectories();

        AppSettings settings = SettingsStore.Load();
        var diagnostics = new DiagnosticsService();
        var capture = new CaptureService();
        var target = new CaptureTargetInfo(new IntPtr(rawHandle), "Capture diagnostic", "target", default);
        CapturedFrame frame = capture.CaptureWindowClient(target);
        SavePng(frame.Bgr24, frame.Width, frame.Height, output);
        Console.WriteLine($"Captured {frame.Width}x{frame.Height} at {frame.ScreenX},{frame.ScreenY} dpi={frame.DpiScale:0.00} -> {Path.GetFullPath(output)}");

        using var ocr = new OcrService(settings, diagnostics);
        IReadOnlyList<OcrLine> lines = await ocr.RecognizeAsync(
            frame.ToOcrImage(),
            [Language.English],
            CancellationToken.None);
        Console.WriteLine($"OCR lines: {lines.Count}");
        foreach (OcrLine line in lines)
        {
            Console.WriteLine($"  [{line.Confidence:0.00}] {line.Box} {line.Text}");
        }

        IReadOnlyList<OcrBlock> blocks = OcrTextGrouper.Group(
            lines,
            settings.SkipLowConfidence ? OcrLine.MinUsefulConfidence : 0.0);
        Console.WriteLine($"Blocks: {blocks.Count} (codeProtection={settings.CodeProtection}, skipHud={settings.SkipHudNumbers}, sources={string.Join(',', settings.SourceLanguages)})");
        foreach (OcrBlock block in blocks)
        {
            bool code = settings.CodeProtection && CodeProtection.IsCodeLike(block.Text);
            bool hud = settings.SkipHudNumbers && TextNormalizer.IsNumericNoise(block.Text);
            Language? source = LanguageSelector.ResolveSourceLanguage(block.Text, settings.SourceLanguages, settings.TargetLanguage, out LanguageDetection detection);
            Console.WriteLine(
                $"  block {block.Box} code={code} hud={hud} detected={detection.Language}({detection.Script},{detection.Confidence:0.00}) source={source?.ToString() ?? "-"} text={block.Text.Replace('\n', ' ')}");
        }

        return 0;
    }

    private static void SavePng(byte[] bgr, int width, int height, string path)
    {
        string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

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
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using FileStream stream = File.Create(path);
        encoder.Save(stream);
    }

    private static byte[] RenderSampleImage(out int width, out int height)
    {
        width = 980;
        height = 360;
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            var english = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var chinese = new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            Draw(dc, "Settings", 30, 28, 36, english);
            Draw(dc, "Download the latest version", 30, 86, 34, english);
            Draw(dc, "打开设置，下载最新版本", 30, 146, 34, chinese);
            Draw(dc, "Привет, как дела?", 30, 216, 34, english);
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        byte[] bgra = new byte[width * height * 4];
        bitmap.CopyPixels(bgra, width * 4, 0);
        byte[] bgr = new byte[width * height * 3];
        for (int i = 0, j = 0; i < bgra.Length; i += 4, j += 3)
        {
            bgr[j] = bgra[i];
            bgr[j + 1] = bgra[i + 1];
            bgr[j + 2] = bgra[i + 2];
        }

        return bgr;
    }

    private static void Draw(DrawingContext dc, string text, double x, double y, double size, Typeface typeface)
    {
        var formatted = new FormattedText(
            text,
            CultureInfo.GetCultureInfo("en-US"),
            FlowDirection.LeftToRight,
            typeface,
            size,
            Brushes.Black,
            1.0);
        dc.DrawText(formatted, new Point(x, y));
    }
}
