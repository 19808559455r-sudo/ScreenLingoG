using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using ScreenLingoG.App.Interop;
using ScreenLingoG.Core;
using MediaColor = System.Windows.Media.Color;
using MediaBrushes = System.Windows.Media.Brushes;

namespace ScreenLingoG.App.Services;

public sealed record ScreenOverlayBlock(
    string SourceText,
    string Translation,
    RectI Box,
    double LineHeight,
    IReadOnlyList<OcrLine>? SourceLines = null);

public sealed class OverlayWindow : Window
{
    private readonly Canvas canvas;
    private readonly System.Windows.Threading.Dispatcher dispatcher;
    private IntPtr hwnd;
    private bool created;
    private bool hiddenForCapture;

    public OverlayWindow(System.Windows.Threading.Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = MediaBrushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        Focusable = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        IsHitTestVisible = false;
        Title = "ScreenLingoG Overlay";
        SizeToContent = SizeToContent.Manual;

        canvas = new Canvas
        {
            Background = MediaBrushes.Transparent,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        Content = canvas;
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        hwnd = new WindowInteropHelper(this).Handle;
        long exStyle = (long)NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
        exStyle |= NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_NOACTIVATE |
                   NativeMethods.WS_EX_TOOLWINDOW;
        exStyle &= ~NativeMethods.WS_EX_APPWINDOW;
        _ = NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        hwnd = new WindowInteropHelper(this).Handle;
        created = true;
    }

    public void InitializeAndShow()
    {
        if (created || hwnd != IntPtr.Zero)
        {
            return;
        }

        Left = 0;
        Top = 0;
        Width = 1;
        Height = 1;
        Show();
        hwnd = new WindowInteropHelper(this).Handle;
        created = true;
    }

    public void Render(
        CapturedFrame frame,
        IReadOnlyList<ScreenOverlayBlock> blocks,
        AppSettings settings,
        IReadOnlyList<RectI>? obstacles = null)
    {
        if (hwnd == IntPtr.Zero)
        {
            InitializeAndShow();
        }

        double dpi = Math.Max(1.0, frame.DpiScale);
        double widthDip = frame.Width / dpi;
        double heightDip = frame.Height / dpi;
        if (Math.Abs(Width - widthDip) > 0.5 || Math.Abs(Height - heightDip) > 0.5)
        {
            // WPF must own the layout size as well as the native window size. When only
            // SetWindowPos was used, the layered window could keep a 1x1 layout root and render
            // nothing on the live desktop even though UI Automation still saw the children.
            Width = widthDip;
            Height = heightDip;
        }

        // Physical-pixel positioning is reliable across monitors with mixed DPI. Content layout is
        // still done in DIPs using the captured monitor's DPI scale.
        _ = NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            frame.ScreenX,
            frame.ScreenY,
            frame.Width,
            frame.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOOWNERZORDER);

        uint affinity = settings.CaptureMode == CaptureMode.LocalFullScreen
            ? NativeMethods.WDA_EXCLUDEFROMCAPTURE
            : NativeMethods.WDA_NONE;
        _ = NativeMethods.SetWindowDisplayAffinity(hwnd, affinity);

        canvas.Children.Clear();
        if (blocks.Count == 0)
        {
            canvas.Visibility = Visibility.Collapsed;
            return;
        }

        canvas.Visibility = Visibility.Visible;
        if (settings.OverlayMode == OverlayMode.Sidebar)
        {
            RenderSidebar(frame, blocks, settings, dpi);
        }
        else
        {
            RenderBlocks(frame, blocks, settings, dpi, obstacles);
        }
    }

    public void Clear()
    {
        canvas.Children.Clear();
        canvas.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// Temporarily hides the overlay while a screen-copy fallback reads the desktop. PrintWindow
    /// excludes other top-level windows, but CopyFromScreen would include this overlay and feed its
    /// translations back into OCR.
    /// </summary>
    public void HideForCapture()
    {
        if (!hiddenForCapture && hwnd != IntPtr.Zero && NativeMethods.IsWindowVisible(hwnd))
        {
            _ = NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
            hiddenForCapture = true;
        }
    }

    public void RestoreAfterCapture()
    {
        if (!hiddenForCapture)
        {
            return;
        }

        hiddenForCapture = false;
        if (hwnd != IntPtr.Zero)
        {
            _ = NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNOACTIVATE);
        }
    }

    public void SetVisible(bool visible)
    {
        if (visible)
        {
            if (canvas.Children.Count > 0)
            {
                canvas.Visibility = Visibility.Visible;
            }
        }
        else
        {
            canvas.Visibility = Visibility.Collapsed;
        }
    }

    public void Detach()
    {
        try
        {
            if (hwnd != IntPtr.Zero)
            {
                _ = NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WDA_NONE);
            }

            Close();
        }
        catch
        {
            // The window may already be gone during shutdown.
        }
    }

    private void RenderBlocks(
        CapturedFrame frame,
        IReadOnlyList<ScreenOverlayBlock> blocks,
        AppSettings settings,
        double dpi,
        IReadOnlyList<RectI>? obstacles)
    {
        bool remoteSafe = settings.RemoteSafeRendering;
        bool bubbleMode = settings.OverlayMode == OverlayMode.Bubble;
        double opacity = Math.Clamp(settings.OverlayOpacity, 0.2, 1.0);
        var rowMetrics = new RowTextMetric[blocks.Count];
        for (int metricIndex = 0; metricIndex < blocks.Count; metricIndex++)
        {
            ScreenOverlayBlock metricBlock = blocks[metricIndex];
            int metricLines = Math.Max(1, metricBlock.SourceText.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
            double metricHeight = metricBlock.LineHeight > 0
                ? metricBlock.LineHeight
                : metricBlock.Box.Height / (double)metricLines;
            rowMetrics[metricIndex] = new RowTextMetric(
                metricIndex,
                metricBlock.Box,
                metricHeight,
                !metricBlock.SourceText.Contains('\n'));
        }

        double[] normalizedHeights = RowLineHeightNormalizer.Normalize(rowMetrics);
        var backgroundElements = new List<FrameworkElement>();
        var textElements = new List<FrameworkElement>();

        for (int blockIndex = 0; blockIndex < blocks.Count; blockIndex++)
        {
            ScreenOverlayBlock block = blocks[blockIndex];
            if (string.IsNullOrWhiteSpace(block.Translation))
            {
                continue;
            }

            SampledColor sampled = OverlayColorSampler.Sample(frame.Bgr24, frame.Width, frame.Height, block.Box);
            (byte R, byte G, byte B) sampledForeground = OverlayColorSampler.SampleForeground(
                frame.Bgr24,
                frame.Width,
                frame.Height,
                block.Box,
                sampled);

            // Remote-safe rendering and complex backgrounds still use an opaque, rounded card so
            // the overlay stays readable and survives remote compression. The card keeps the
            // sampled colors instead of forcing a white background and black text; otherwise
            // purple buttons and colored game text become unrecognizable.
            bool colorMatchedCard = !bubbleMode && (remoteSafe || sampled.Complex);
            bool useCard = bubbleMode || colorMatchedCard;
            double cardOpacity = Math.Clamp(opacity, 0.86, 1.0);
            byte backgroundAlpha = bubbleMode
                ? (byte)(cardOpacity * 255)
                : colorMatchedCard
                    ? (byte)255
                    : (byte)(opacity * 255);
            MediaColor background = bubbleMode
                ? MediaColor.FromArgb(backgroundAlpha, 253, 254, 255)
                : MediaColor.FromArgb(backgroundAlpha, sampled.R, sampled.G, sampled.B);
            MediaColor foreground = bubbleMode
                ? MediaColor.FromRgb(31, 42, 51)
                : ToMediaColor(sampledForeground);

            double originalWidth = Math.Max(28, block.Box.Width / dpi);
            double width = originalWidth;
            double originalHeight = Math.Max(12, block.Box.Height / dpi);
            int sourceLineCount = Math.Max(1, block.SourceText.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
            double fallbackLineHeight = block.LineHeight > 0
                ? block.LineHeight
                : block.Box.Height / (double)sourceLineCount;
            double lineHeight = normalizedHeights[blockIndex] > 0
                ? normalizedHeights[blockIndex]
                : fallbackLineHeight;
            double fontDip = Math.Clamp(lineHeight * 0.70 / dpi * settings.FontScale, 8.5, 64);
            if (settings.RemoteFontBoost && settings.CaptureMode == CaptureMode.RemoteWindow)
            {
                fontDip *= 1.06;
            }

            if (bubbleMode)
            {
                fontDip = Math.Min(fontDip * 1.02, 22);
            }

            double maxHeight = bubbleMode
                ? Math.Max(originalHeight * 2.4, 48)
                : block.SourceText.Contains('\n')
                    ? Math.Max(originalHeight * 1.7, 24)
                    : Math.Max(originalHeight, 16);
            Thickness padding = bubbleMode
                ? new Thickness(3, 1, 3, 2)
                : new Thickness(1, 0, 1, 1);
            FontWeight textWeight = remoteSafe && settings.RemoteFontBoost ? FontWeights.Medium : FontWeights.Normal;

            if (!bubbleMode)
            {
                // A narrow source label (for example "16,950 xp") can become a second line in
                // translation and then collide with the row below. Multi-line cards can do the
                // same when a translated line is longer than the source. Before shrinking the
                // font, use free space to the right so the translation keeps the source height.
                // This only expands into space where no captured text exists and only when the
                // translation really does not fit at the original width.
                double targetTextHeight = Math.Max(1, originalHeight - padding.Top - padding.Bottom);
                double originalContentWidth = Math.Max(1, originalWidth - padding.Left - padding.Right);
                double heightTolerance = Math.Max(1.0, lineHeight / dpi * 0.25);
                double currentHeight = MeasureTextHeight(
                    block.Translation,
                    fontDip,
                    originalContentWidth,
                    textWeight);
                if (currentHeight > targetTextHeight + heightTolerance)
                {
                    int scanEnd = Math.Min(
                        frame.Width,
                        Math.Max(
                            block.Box.Right + 8,
                            (int)Math.Ceiling(block.Box.X + originalWidth * 3.0 * dpi)));
                    int visualRightLimit = VisualInkScanner.FindFirstContentColumn(
                        frame.Bgr24,
                        frame.Width,
                        frame.Height,
                        block.Box,
                        block.Box.Right + 1,
                        scanEnd);
                    double availableCardWidth = FindAvailableCardWidth(
                        blocks,
                        block,
                        dpi,
                        frame.Width,
                        obstacles,
                        visualRightLimit);
                    double availableContentWidth = Math.Max(0, availableCardWidth - padding.Left - padding.Right);
                    if (availableContentWidth > originalContentWidth + 0.5)
                    {
                        double availableHeight = MeasureTextHeight(
                            block.Translation,
                            fontDip,
                            availableContentWidth,
                            textWeight);
                        bool preferVertical = false;
                        if (sourceLineCount == 1 &&
                            availableHeight > targetTextHeight + heightTolerance)
                        {
                            // A horizontal label whose only horizontal growth would still leave
                            // it too tall should wrap into blank vertical space instead of growing
                            // across the arrow/button diagnostics beside it.
                            double extraPixels = (currentHeight - targetTextHeight) * dpi;
                            if (extraPixels > 1)
                            {
                                int scanEndY = Math.Min(
                                    frame.Height,
                                    block.Box.Bottom + (int)Math.Ceiling(extraPixels) + 4);
                                if (scanEndY > block.Box.Bottom + 1)
                                {
                                    int contentY = VisualInkScanner.FindFirstContentRow(
                                        frame.Bgr24,
                                        frame.Width,
                                        frame.Height,
                                        block.Box,
                                        block.Box.Bottom + 1,
                                        scanEndY);
                                    preferVertical = contentY >= scanEndY;
                                }
                            }
                        }

                        if (!preferVertical && availableHeight < currentHeight - 0.5)
                        {
                            double fittedContentWidth = FindWidthForTargetHeight(
                                block.Translation,
                                fontDip,
                                textWeight,
                                originalContentWidth,
                                availableContentWidth,
                                targetTextHeight + heightTolerance);
                            width = fittedContentWidth + padding.Left + padding.Right;
                        }
                    }
                }
            }

            // Keep same-size source labels at a stable size: allow only the documented 15%
            // fitting reduction and let the card grow downwards beyond that.
            double minimumFont = Math.Clamp(fontDip * 0.85, 7.5, 64);
            double fitted = FitFontSize(
                block.Translation,
                fontDip,
                width - padding.Left - padding.Right,
                maxHeight,
                out _,
                textWeight,
                minimumFont: bubbleMode ? 7.5 : minimumFont);

            string[] sourceTextLines = SplitNonEmptyLines(block.SourceText);
            string[] translationLines = SplitNonEmptyLines(block.Translation);
            bool useLineLayout = false;
            double lineFont = fitted;
            if (!bubbleMode &&
                block.SourceLines is { Count: > 1 } lineBoxes &&
                lineBoxes.Count == sourceTextLines.Length &&
                sourceTextLines.Length == translationLines.Length)
            {
                // A translated name can be a little wider than the source name. Try the normal font
                // first, then the documented 15% fitting range, before letting a line wrap or fall
                // back to a single flowing text block.
                for (double candidateFont = fitted;
                     candidateFont >= minimumFont - 0.01;
                     candidateFont -= 0.5)
                {
                    if (LineLayoutFits(
                            block,
                            lineBoxes,
                            translationLines,
                            candidateFont,
                            width,
                            dpi,
                            padding,
                            textWeight))
                    {
                        useLineLayout = true;
                        lineFont = candidateFont;
                        break;
                    }
                }
            }

            double cardHeight;
            if (useLineLayout)
            {
                cardHeight = originalHeight;
                IReadOnlyList<OcrLine> blockLineBoxes = block.SourceLines!;
                for (int lineIndex = 0; lineIndex < blockLineBoxes.Count; lineIndex++)
                {
                    OcrLine sourceLine = blockLineBoxes[lineIndex];
                    double lineOffsetX = Math.Max(0, (sourceLine.Box.X - block.Box.X) / dpi);
                    double lineOffsetY = Math.Max(0, (sourceLine.Box.Y - block.Box.Y) / dpi);
                    double lineWidth = Math.Max(1, width - lineOffsetX - padding.Right);
                    double measuredLineHeight = MeasureTextHeight(
                        translationLines[lineIndex],
                        lineFont,
                        lineWidth,
                        textWeight);
                    cardHeight = Math.Max(cardHeight, lineOffsetY + measuredLineHeight + padding.Bottom);
                }
            }
            else
            {
                double measuredHeight = MeasureTextHeight(
                    block.Translation,
                    fitted,
                    Math.Max(1, width - padding.Left - padding.Right),
                    textWeight);
                cardHeight = Math.Max(
                    bubbleMode ? 0 : originalHeight,
                    measuredHeight + padding.Top + padding.Bottom);
            }

            double left = block.Box.X / dpi;
            double top = block.Box.Y / dpi;
            var card = new Border
            {
                Width = width,
                Height = cardHeight,
                Background = new SolidColorBrush(background),
                CornerRadius = useCard ? new CornerRadius(3) : new CornerRadius(2),
                BorderBrush = bubbleMode
                    ? new SolidColorBrush(MediaColor.FromArgb(210, 168, 198, 235))
                    : MediaBrushes.Transparent,
                BorderThickness = bubbleMode ? new Thickness(1) : new Thickness(0),
                Padding = new Thickness(0),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(card, left);
            Canvas.SetTop(card, top);
            backgroundElements.Add(card);

            if (useLineLayout)
            {
                IReadOnlyList<OcrLine> blockLineBoxes = block.SourceLines!;
                for (int lineIndex = 0; lineIndex < blockLineBoxes.Count; lineIndex++)
                {
                    OcrLine sourceLine = blockLineBoxes[lineIndex];
                    double lineOffsetX = Math.Max(0, (sourceLine.Box.X - block.Box.X) / dpi);
                    double lineOffsetY = Math.Max(0, (sourceLine.Box.Y - block.Box.Y) / dpi);
                    var lineText = new TextBlock
                    {
                        Text = translationLines[lineIndex],
                        TextWrapping = TextWrapping.Wrap,
                        FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
                        FontSize = lineFont,
                        Foreground = new SolidColorBrush(foreground),
                        FontWeight = textWeight,
                        LineHeight = lineFont * 1.22,
                        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                        TextTrimming = TextTrimming.None,
                        IsHitTestVisible = false,
                        Width = Math.Max(1, width - lineOffsetX - padding.Right)
                    };
                    TextOptions.SetTextFormattingMode(lineText, TextFormattingMode.Display);
                    Canvas.SetLeft(lineText, left + lineOffsetX);
                    Canvas.SetTop(lineText, top + lineOffsetY);
                    textElements.Add(lineText);
                }
            }
            else
            {
                var text = new TextBlock
                {
                    Text = block.Translation,
                    TextWrapping = TextWrapping.Wrap,
                    FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
                    FontSize = fitted,
                    Foreground = new SolidColorBrush(foreground),
                    FontWeight = textWeight,
                    LineHeight = fitted * 1.22,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    TextTrimming = TextTrimming.None,
                    IsHitTestVisible = false,
                    Width = Math.Max(1, width - padding.Left - padding.Right)
                };
                TextOptions.SetTextFormattingMode(text, TextFormattingMode.Display);
                Canvas.SetLeft(text, left + padding.Left);
                Canvas.SetTop(text, top + padding.Top);
                textElements.Add(text);
            }
        }

        // Add every card background before any text. Overlapping cards (for example a player-name
        // column and a message column) then cannot hide each other's translated text.
        foreach (FrameworkElement backgroundElement in backgroundElements)
        {
            canvas.Children.Add(backgroundElement);
        }

        foreach (FrameworkElement textElement in textElements)
        {
            canvas.Children.Add(textElement);
        }
    }

    private void RenderSidebar(CapturedFrame frame, IReadOnlyList<ScreenOverlayBlock> blocks, AppSettings settings, double dpi)
    {
        var panel = new StackPanel { Orientation = Orientation.Vertical, IsHitTestVisible = false };
        foreach (ScreenOverlayBlock block in blocks.Where(b => !string.IsNullOrWhiteSpace(b.Translation)))
        {
            var source = new TextBlock
            {
                Text = block.SourceText,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
                FontSize = 10.5,
                Foreground = new SolidColorBrush(MediaColor.FromRgb(104, 118, 132)),
                Margin = new Thickness(0, 0, 0, 2),
                IsHitTestVisible = false
            };
            var translation = new TextBlock
            {
                Text = block.Translation,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
                FontSize = 13.5,
                Foreground = new SolidColorBrush(MediaColor.FromRgb(31, 42, 51)),
                IsHitTestVisible = false
            };
            var item = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            item.Children.Add(source);
            item.Children.Add(translation);
            panel.Children.Add(item);
        }

        double panelWidth = Math.Min(380, Math.Max(220, frame.Width / dpi * 0.34));
        var scroll = new ScrollViewer
        {
            Content = panel,
            Width = panelWidth - 24,
            MaxHeight = Math.Max(120, frame.Height / dpi - 36),
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            IsHitTestVisible = false,
            Focusable = false
        };

        var border = new Border
        {
            Background = new SolidColorBrush(MediaColor.FromArgb(252, 253, 254, 255)),
            BorderBrush = new SolidColorBrush(MediaColor.FromArgb(220, 162, 194, 232)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 10, 12, 6),
            Child = scroll,
            IsHitTestVisible = false
        };

        Canvas.SetLeft(border, Math.Max(8, frame.Width / dpi - panelWidth - 14));
        Canvas.SetTop(border, 14);
        canvas.Children.Add(border);
    }

    private static MediaColor ToMediaColor((byte R, byte G, byte B) color) =>
        MediaColor.FromRgb(color.R, color.G, color.B);

    private bool LineLayoutFits(
        ScreenOverlayBlock block,
        IReadOnlyList<OcrLine> lineBoxes,
        string[] translationLines,
        double font,
        double width,
        double dpi,
        Thickness padding,
        FontWeight weight)
    {
        for (int lineIndex = 0; lineIndex < lineBoxes.Count; lineIndex++)
        {
            OcrLine sourceLine = lineBoxes[lineIndex];
            double lineOffsetX = Math.Max(0, (sourceLine.Box.X - block.Box.X) / dpi);
            double lineWidth = width - lineOffsetX - padding.Right;
            if (lineWidth < 8)
            {
                return false;
            }

            double measuredLineHeight = MeasureTextHeight(
                translationLines[lineIndex],
                font,
                lineWidth,
                weight);
            double slotHeight = Math.Max(4, sourceLine.Box.Height / dpi);
            if (measuredLineHeight > slotHeight + Math.Max(2, slotHeight * 0.35))
            {
                return false;
            }
        }

        return true;
    }

    private static string[] SplitNonEmptyLines(string text) =>
        text.Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToArray();

    private double FindAvailableCardWidth(
        IReadOnlyList<ScreenOverlayBlock> blocks,
        ScreenOverlayBlock current,
        double dpi,
        int frameWidth,
        IReadOnlyList<RectI>? obstacles,
        int visualRightLimitPixels)
    {
        double left = current.Box.X / dpi;
        double rightLimit = frameWidth / dpi - left - 4.0;
        foreach (ScreenOverlayBlock other in blocks)
        {
            if (ReferenceEquals(other, current) ||
                other.Box.Bottom <= current.Box.Y ||
                other.Box.Y >= current.Box.Bottom)
            {
                continue;
            }

            double otherLeft = other.Box.X / dpi;
            if (otherLeft > left + 1.0)
            {
                rightLimit = Math.Min(rightLimit, otherLeft - left - 3.0);
            }
        }

        if (obstacles is not null)
        {
            // Every captured text block is an obstacle, including blocks that were skipped
            // (target-language text, trivial UI text, code-protected text). Those blocks remain
            // visible in the underlying screenshot, so an expanded translation must not cover
            // them just because they have no overlay of their own.
            foreach (RectI other in obstacles)
            {
                if (other.Bottom <= current.Box.Y ||
                    other.Y >= current.Box.Bottom)
                {
                    continue;
                }

                double otherLeft = other.X / dpi;
                if (otherLeft > left + 1.0)
                {
                    rightLimit = Math.Min(rightLimit, otherLeft - left - 3.0);
                }
            }
        }

        // Icons and buttons (for example the navigation chevrons) are not OCR text, so also stop
        // before the first visually occupied column. This keeps a long translation from growing
        // over a dropdown button that would otherwise still be visible in the source.
        if (visualRightLimitPixels > 0)
        {
            double visualLimit = (visualRightLimitPixels - current.Box.X) / dpi - 3.0;
            rightLimit = Math.Min(rightLimit, visualLimit);
        }

        double originalWidth = Math.Max(28, current.Box.Width / dpi);
        return Math.Max(originalWidth, Math.Min(rightLimit, originalWidth * 3.0));
    }

    private double FindWidthForTargetHeight(
        string text,
        double font,
        FontWeight weight,
        double minimumWidth,
        double maximumWidth,
        double targetHeight)
    {
        double low = minimumWidth;
        double high = maximumWidth;
        for (int i = 0; i < 12; i++)
        {
            double middle = (low + high) / 2;
            if (MeasureTextHeight(text, font, middle, weight) <= targetHeight + 0.5)
            {
                high = middle;
            }
            else
            {
                low = middle;
            }
        }

        return high;
    }

    private double MeasureTextHeight(string text, double font, double maxWidth, FontWeight weight)
    {
        // Measure with the same TextBlock properties used for rendering. FormattedText used the
        // default line height and could report that a label fits on one line while the actual
        // TextBlock (LineStackingStrategy.BlockLineHeight) wrapped it, leaving an unnecessary
        // two-line name or label.
        double fontSize = Math.Max(7.5, font);
        var probe = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.None,
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
            FontSize = fontSize,
            FontWeight = weight,
            LineHeight = fontSize * 1.22,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight
        };
        TextOptions.SetTextFormattingMode(probe, TextFormattingMode.Display);
        probe.Measure(new Size(Math.Max(1, maxWidth), double.PositiveInfinity));
        return probe.DesiredSize.Height;
    }

    private double FitFontSize(
        string text,
        double initialFont,
        double maxWidth,
        double maxHeight,
        out double measuredHeight,
        FontWeight weight,
        double minimumFont = 0)
    {
        double font = Math.Max(7.5, initialFont);
        double lowerBound = Math.Max(7.5, Math.Min(font, minimumFont));
        maxWidth = Math.Max(20, maxWidth);

        while (true)
        {
            measuredHeight = MeasureTextHeight(text, font, maxWidth, weight);
            if (measuredHeight <= maxHeight || font <= lowerBound)
            {
                return font;
            }

            font = Math.Max(lowerBound, font - 0.5);
        }
    }
}

public sealed class OverlayManager : IDisposable
{
    private readonly System.Windows.Threading.Dispatcher dispatcher;
    private OverlayWindow? window;
    private bool disposed;

    public OverlayManager(System.Windows.Threading.Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
    }

    private void EnsureWindow()
    {
        if (window is null)
        {
            window = new OverlayWindow(dispatcher);
            window.InitializeAndShow();
        }
    }

    public void Render(
        CapturedFrame frame,
        IReadOnlyList<ScreenOverlayBlock> blocks,
        AppSettings settings,
        IReadOnlyList<RectI>? obstacles = null)
    {
        if (disposed)
        {
            return;
        }

        void Action()
        {
            EnsureWindow();
            window!.Render(frame, blocks, settings, obstacles);
        }

        if (dispatcher.CheckAccess())
        {
            Action();
        }
        else
        {
            dispatcher.BeginInvoke(Action);
        }
    }

    public void Clear()
    {
        if (disposed)
        {
            return;
        }

        void Action() => window?.Clear();
        if (dispatcher.CheckAccess())
        {
            Action();
        }
        else
        {
            dispatcher.Invoke(Action);
        }
    }

    public void SetVisible(bool visible)
    {
        if (disposed)
        {
            return;
        }

        void Action() => window?.SetVisible(visible);
        if (dispatcher.CheckAccess())
        {
            Action();
        }
        else
        {
            dispatcher.Invoke(Action);
        }
    }

    public void HideForCapture()
    {
        if (disposed)
        {
            return;
        }

        void Action() => window?.HideForCapture();
        if (dispatcher.CheckAccess())
        {
            Action();
        }
        else
        {
            dispatcher.Invoke(Action);
        }
    }

    public void RestoreAfterCapture()
    {
        if (disposed)
        {
            return;
        }

        void Action() => window?.RestoreAfterCapture();
        if (dispatcher.CheckAccess())
        {
            Action();
        }
        else
        {
            dispatcher.Invoke(Action);
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        void Action() => window?.Detach();
        if (dispatcher.CheckAccess())
        {
            Action();
        }
        else
        {
            try
            {
                dispatcher.Invoke(Action);
            }
            catch
            {
                // Dispatcher may already be shutting down.
            }
        }
    }
}
