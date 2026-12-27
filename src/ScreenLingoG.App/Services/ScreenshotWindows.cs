using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ScreenLingoG.Core;
using Language = ScreenLingoG.Core.Language;
using MediaColor = System.Windows.Media.Color;
using MediaBrushes = System.Windows.Media.Brushes;
using MediaFontFamily = System.Windows.Media.FontFamily;
using ShapesRectangle = System.Windows.Shapes.Rectangle;

namespace ScreenLingoG.App.Services;

public sealed class ScreenshotBlock
{
    public string SourceText { get; init; } = string.Empty;

    public RectI Box { get; init; }

    public bool IsCode { get; init; }

    public Language SourceLanguage { get; set; }

    public string? Translation { get; set; }

    public bool Failed { get; set; }

    public SampledColor Background { get; set; } = SampledColor.White;

    public (byte R, byte G, byte B) Foreground { get; set; } = (31, 42, 51);

    public double LineHeight { get; set; } = 20;

    public IReadOnlyList<OcrLine>? SourceLines { get; init; }
}

public sealed class ScreenshotSelectionWindow : Window
{
    private readonly CapturedFrame frame;
    private readonly TaskCompletionSource<RectI?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ShapesRectangle selectionRectangle;
    private Point startPoint;
    private bool dragging;
    private RectI? result;

    public ScreenshotSelectionWindow(CapturedFrame frame, BitmapSource image)
    {
        this.frame = frame;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Topmost = true;
        ShowInTaskbar = false;
        Background = MediaBrushes.Black;
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;
        Cursor = Cursors.Cross;
        Focusable = true;

        var root = new Grid();
        var imageElement = new Image
        {
            Source = image,
            Stretch = Stretch.Fill,
            SnapsToDevicePixels = true,
            IsHitTestVisible = false
        };
        root.Children.Add(imageElement);
        root.Children.Add(new ShapesRectangle
        {
            Fill = new SolidColorBrush(MediaColor.FromArgb(85, 0, 0, 0)),
            IsHitTestVisible = false
        });

        var canvas = new Canvas { IsHitTestVisible = false };
        selectionRectangle = new ShapesRectangle
        {
            Stroke = new SolidColorBrush(MediaColor.FromRgb(46, 138, 227)),
            StrokeThickness = 2,
            Fill = new SolidColorBrush(MediaColor.FromArgb(36, 46, 138, 227)),
            Visibility = Visibility.Collapsed
        };
        canvas.Children.Add(selectionRectangle);
        root.Children.Add(canvas);

        var hintBorder = new Border
        {
            Background = new SolidColorBrush(MediaColor.FromArgb(220, 10, 30, 52)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(16, 8, 16, 8),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 24, 0, 0),
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = "截图翻译 · 拖动选择区域，Esc 取消",
                Foreground = MediaBrushes.White,
                FontSize = 14,
                FontFamily = new MediaFontFamily("Microsoft YaHei UI, Segoe UI")
            }
        };
        root.Children.Add(hintBorder);

        Content = root;
        MouseLeftButtonDown += OnMouseLeftButtonDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseLeftButtonUp;
        MouseRightButtonDown += (_, _) => Cancel();
        PreviewKeyDown += OnPreviewKeyDown;
        Closed += (_, _) => completion.TrySetResult(result);

        Loaded += (_, _) =>
        {
            Activate();
            Focus();
        };
    }

    public Task<RectI?> Selection => completion.Task;

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        startPoint = ClampPoint(e.GetPosition(this));
        dragging = true;
        selectionRectangle.Visibility = Visibility.Visible;
        UpdateSelection(startPoint, startPoint);
        CaptureMouse();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!dragging)
        {
            return;
        }

        UpdateSelection(startPoint, ClampPoint(e.GetPosition(this)));
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!dragging)
        {
            return;
        }

        dragging = false;
        ReleaseMouseCapture();
        Point end = ClampPoint(e.GetPosition(this));
        Rect pixelRect = ToPixelRect(startPoint, end);
        if (pixelRect.Width < 8 || pixelRect.Height < 8)
        {
            selectionRectangle.Visibility = Visibility.Collapsed;
            return;
        }

        result = new RectI((int)Math.Floor(pixelRect.X), (int)Math.Floor(pixelRect.Y), (int)Math.Ceiling(pixelRect.Width), (int)Math.Ceiling(pixelRect.Height));
        result = Clamp(result.Value, frame.Width, frame.Height);
        Close();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Cancel();
            e.Handled = true;
        }
    }

    private void Cancel()
    {
        result = null;
        Close();
    }

    private Point ClampPoint(Point point)
    {
        double width = Math.Max(1, ActualWidth);
        double height = Math.Max(1, ActualHeight);
        return new Point(Math.Clamp(point.X, 0, width), Math.Clamp(point.Y, 0, height));
    }

    private void UpdateSelection(Point a, Point b)
    {
        double left = Math.Min(a.X, b.X);
        double top = Math.Min(a.Y, b.Y);
        double width = Math.Abs(a.X - b.X);
        double height = Math.Abs(a.Y - b.Y);
        Canvas.SetLeft(selectionRectangle, left);
        Canvas.SetTop(selectionRectangle, top);
        selectionRectangle.Width = width;
        selectionRectangle.Height = height;
    }

    private Rect ToPixelRect(Point a, Point b)
    {
        double scaleX = frame.Width / Math.Max(1, ActualWidth);
        double scaleY = frame.Height / Math.Max(1, ActualHeight);
        double left = Math.Min(a.X, b.X) * scaleX;
        double top = Math.Min(a.Y, b.Y) * scaleY;
        double right = Math.Max(a.X, b.X) * scaleX;
        double bottom = Math.Max(a.Y, b.Y) * scaleY;
        return new Rect(left, top, right - left, bottom - top);
    }

    private static RectI Clamp(RectI rect, int width, int height)
    {
        int x = Math.Clamp(rect.X, 0, Math.Max(0, width - 1));
        int y = Math.Clamp(rect.Y, 0, Math.Max(0, height - 1));
        int w = Math.Clamp(rect.Width, 1, width - x);
        int h = Math.Clamp(rect.Height, 1, height - y);
        return new RectI(x, y, w, h);
    }
}

public sealed class ScreenshotResultWindow : Window
{
    private sealed record LanguageOption(Language Language, string Name)
    {
        public override string ToString() => Name;
    }

    private sealed record ModeOption(ScreenshotDisplayMode Mode, string Name)
    {
        public override string ToString() => Name;
    }

    private readonly BitmapSource cropImage;
    private readonly int cropWidth;
    private readonly int cropHeight;
    private readonly byte[] sourceBgr;
    private readonly IReadOnlyList<ScreenshotBlock> blocks;
    private readonly ComboBox modeCombo;
    private readonly ComboBox targetCombo;
    private readonly TextBlock statusText;
    private readonly TextBlock modelText;
    private readonly Border imagePanel;
    private readonly Border sidePanel;
    private readonly StackPanel sideStack;
    private readonly Canvas overlayCanvas;
    private readonly Grid contentGrid;
    private readonly Button copyTranslationButton;
    private readonly Button copySourceButton;
    private bool suppressEvents;
    private bool userChangedMode;
    private IReadOnlyList<RectI> obstacleBoxes = [];

    public ScreenshotResultWindow(
        BitmapSource cropImage,
        int cropWidth,
        int cropHeight,
        IReadOnlyList<ScreenshotBlock> blocks,
        Language targetLanguage,
        bool hasCode,
        ScreenshotDisplayMode preferredMode,
        string? modelName,
        byte[] sourceBgr)
    {
        this.cropImage = cropImage;
        this.cropWidth = Math.Max(1, cropWidth);
        this.cropHeight = Math.Max(1, cropHeight);
        this.sourceBgr = sourceBgr;
        this.blocks = blocks;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(MediaColor.FromRgb(214, 228, 247));
        Width = Math.Min(1220, Math.Max(760, SystemParameters.PrimaryScreenWidth * 0.92));
        Height = Math.Min(800, Math.Max(520, SystemParameters.PrimaryScreenHeight * 0.86));
        FontFamily = new MediaFontFamily("Microsoft YaHei UI, Segoe UI");
        Foreground = new SolidColorBrush(MediaColor.FromRgb(51, 62, 72));

        var root = new DockPanel { LastChildFill = true };

        // Custom PCL-style blue title bar.
        var titleBar = new Border
        {
            Height = 42,
            Background = new LinearGradientBrush(
                MediaColor.FromRgb(28, 116, 208),
                MediaColor.FromRgb(46, 138, 227),
                0),
            Padding = new Thickness(14, 0, 8, 0)
        };
        var titleGrid = new Grid();
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new TextBlock
        {
            Text = "SLG   截图翻译",
            Foreground = MediaBrushes.White,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleGrid.Children.Add(title);
        var closeButton = new Button
        {
            Content = "×",
            Width = 36,
            Height = 30,
            FontSize = 20,
            Background = MediaBrushes.Transparent,
            Foreground = MediaBrushes.White,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center
        };
        closeButton.Click += (_, _) => Close();
        Grid.SetColumn(closeButton, 1);
        titleGrid.Children.Add(closeButton);
        titleBar.Child = titleGrid;
        titleBar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                try { DragMove(); } catch { /* window might be closing */ }
            }
        };
        DockPanel.SetDock(titleBar, Dock.Top);
        root.Children.Add(titleBar);

        // Toolbar row.
        var toolbarBorder = new Border
        {
            Background = new SolidColorBrush(MediaColor.FromRgb(246, 250, 255)),
            BorderBrush = new SolidColorBrush(MediaColor.FromRgb(190, 212, 240)),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 8, 12, 8)
        };
        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        modeCombo = new ComboBox
        {
            Width = 95,
            Margin = new Thickness(0, 0, 8, 0),
            ItemsSource = new[]
            {
                new ModeOption(ScreenshotDisplayMode.Original, "原图"),
                new ModeOption(ScreenshotDisplayMode.Translation, "译文"),
                new ModeOption(ScreenshotDisplayMode.SideBySide, "并排"),
                new ModeOption(ScreenshotDisplayMode.Overlay, "原位")
            }
        };
        modeCombo.SelectionChanged += (_, _) =>
        {
            if (suppressEvents) return;
            userChangedMode = true;
            ApplyMode(SelectedMode);
        };

        targetCombo = new ComboBox
        {
            Width = 112,
            Margin = new Thickness(0, 0, 8, 0),
            ItemsSource = LanguageCatalog.All.Select(l => new LanguageOption(l, LanguageCatalog.DisplayName(l))).ToArray()
        };
        targetCombo.SelectionChanged += (_, _) =>
        {
            if (suppressEvents || targetCombo.SelectedItem is not LanguageOption option) return;
            TargetLanguageChanged?.Invoke(this, option.Language);
        };

        copyTranslationButton = MakeToolbarButton("复制译文", (_, _) => CopyTranslations());
        copySourceButton = MakeToolbarButton("复制原文", (_, _) => CopySources());
        Button reselectButton = MakeToolbarButton("重新选择", (_, _) =>
        {
            ReselectRequested = true;
            Close();
        });
        Button closeButton2 = MakeToolbarButton("关闭", (_, _) => Close());

        modelText = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            Foreground = new SolidColorBrush(MediaColor.FromRgb(93, 110, 128)),
            Text = string.IsNullOrWhiteSpace(modelName) ? "模型：未选择" : "模型：" + modelName
        };
        statusText = new TextBlock
        {
            Text = "正在识别并翻译…",
            Foreground = new SolidColorBrush(MediaColor.FromRgb(18, 122, 225)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 0, 0)
        };

        toolbar.Children.Add(modeCombo);
        toolbar.Children.Add(targetCombo);
        toolbar.Children.Add(copyTranslationButton);
        toolbar.Children.Add(copySourceButton);
        toolbar.Children.Add(reselectButton);
        toolbar.Children.Add(closeButton2);
        toolbar.Children.Add(modelText);
        toolbar.Children.Add(statusText);
        toolbarBorder.Child = toolbar;
        DockPanel.SetDock(toolbarBorder, Dock.Top);
        root.Children.Add(toolbarBorder);

        // Content: original image (left) and translation sidebar (right).
        contentGrid = new Grid
        {
            Margin = new Thickness(12, 12, 12, 12),
            Background = MediaBrushes.Transparent
        };
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });

        imagePanel = new Border
        {
            Background = MediaBrushes.White,
            BorderBrush = new SolidColorBrush(MediaColor.FromRgb(188, 208, 235)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 10, 0),
            ClipToBounds = true
        };
        // Never magnify a small selection: a 1:1 preview keeps translated text at the same
        // apparent size as the original. Large selections are still scaled down to fit.
        var viewbox = new Viewbox
        {
            Stretch = Stretch.Uniform,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var imageHost = new Grid
        {
            Width = cropWidth,
            Height = cropHeight,
            Background = MediaBrushes.White
        };
        imageHost.Children.Add(new Image
        {
            Source = cropImage,
            Stretch = Stretch.Fill,
            SnapsToDevicePixels = true,
            IsHitTestVisible = false
        });
        overlayCanvas = new Canvas { IsHitTestVisible = false };
        imageHost.Children.Add(overlayCanvas);
        viewbox.Child = imageHost;
        imagePanel.Child = viewbox;
        Grid.SetColumn(imagePanel, 0);
        contentGrid.Children.Add(imagePanel);

        sidePanel = new Border
        {
            Background = MediaBrushes.White,
            BorderBrush = new SolidColorBrush(MediaColor.FromRgb(188, 208, 235)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 10, 12, 10),
            Width = 340
        };
        var sideScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        sideStack = new StackPanel();
        sideScroll.Content = sideStack;
        sidePanel.Child = sideScroll;
        Grid.SetColumn(sidePanel, 1);
        contentGrid.Children.Add(sidePanel);

        root.Children.Add(contentGrid);
        Content = root;

        suppressEvents = true;
        targetCombo.SelectedItem = targetCombo.Items.OfType<LanguageOption>().FirstOrDefault(o => o.Language == targetLanguage);
        ScreenshotDisplayMode initialMode = hasCode ? ScreenshotDisplayMode.SideBySide : preferredMode;
        modeCombo.SelectedItem = modeCombo.Items.OfType<ModeOption>().FirstOrDefault(o => o.Mode == initialMode);
        suppressEvents = false;

        ApplyMode(initialMode);
        RefreshBlocks();

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };
    }

    public event EventHandler<Language>? TargetLanguageChanged;

    public bool ReselectRequested { get; private set; }

    public Language TargetLanguage
    {
        get
        {
            if (targetCombo.SelectedItem is LanguageOption option)
            {
                return option.Language;
            }

            return ScreenLingoG.Core.Language.Chinese;
        }
    }

    private ScreenshotDisplayMode SelectedMode =>
        modeCombo.SelectedItem is ModeOption option ? option.Mode : ScreenshotDisplayMode.Overlay;

    public bool UserChangedMode => userChangedMode;

    public void SetMode(ScreenshotDisplayMode mode)
    {
        suppressEvents = true;
        modeCombo.SelectedItem = modeCombo.Items.OfType<ModeOption>().FirstOrDefault(o => o.Mode == mode);
        suppressEvents = false;
        ApplyMode(mode);
        if (IsLoaded)
        {
            RefreshPresentation();
        }
        else
        {
            RefreshBlocks();
        }
    }

    public void SetTargetLanguage(Language language)
    {
        suppressEvents = true;
        targetCombo.SelectedItem = targetCombo.Items.OfType<LanguageOption>().FirstOrDefault(o => o.Language == language);
        suppressEvents = false;
    }

    public void SetStatus(string message)
    {
        statusText.Text = message;
    }

    public void SetObstacleBoxes(IEnumerable<RectI> boxes)
    {
        obstacleBoxes = boxes.ToArray();
    }

    public void RefreshBlocks()
    {
        if (IsLoaded)
        {
            RefreshPresentation();
        }
        else
        {
            Loaded += (_, _) => RefreshPresentation();
        }
    }

    private void RefreshPresentation()
    {
        RebuildSidePanel();
        RebuildOverlay();
        bool hasTranslation = blocks.Any(b => !string.IsNullOrWhiteSpace(b.Translation));
        copyTranslationButton.IsEnabled = hasTranslation;
        copySourceButton.IsEnabled = blocks.Count > 0;
    }

    private void RebuildSidePanel()
    {
        sideStack.Children.Clear();
        if (blocks.Count == 0)
        {
            sideStack.Children.Add(new TextBlock
            {
                Text = "没有检测到需要翻译的文字。",
                Foreground = new SolidColorBrush(MediaColor.FromRgb(104, 118, 132)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 4, 4, 4)
            });
            return;
        }

        for (int i = 0; i < blocks.Count; i++)
        {
            ScreenshotBlock block = blocks[i];
            var item = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var meta = new TextBlock
            {
                Text = $"{(block.IsCode ? "代码" : "文本")} · {LanguageCatalog.DisplayName(block.SourceLanguage)}",
                FontSize = 10.5,
                Foreground = new SolidColorBrush(MediaColor.FromRgb(120, 135, 150))
            };
            item.Children.Add(meta);
            item.Children.Add(new TextBlock
            {
                Text = block.SourceText,
                FontSize = 11.5,
                FontFamily = new MediaFontFamily(block.IsCode ? "Consolas, Microsoft YaHei UI" : "Microsoft YaHei UI, Segoe UI"),
                Foreground = new SolidColorBrush(MediaColor.FromRgb(104, 118, 132)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 4)
            });
            item.Children.Add(new TextBlock
            {
                Text = block.Failed
                    ? "未生成译文，已保留原文"
                    : string.IsNullOrWhiteSpace(block.Translation) ? "翻译中…" : block.Translation,
                FontSize = 14,
                Foreground = new SolidColorBrush(MediaColor.FromRgb(31, 42, 51)),
                TextWrapping = TextWrapping.Wrap,
                FontStyle = string.IsNullOrWhiteSpace(block.Translation) ? FontStyles.Italic : FontStyles.Normal
            });
            if (i < blocks.Count - 1)
            {
                item.Children.Add(new Border
                {
                    Height = 1,
                    Background = new SolidColorBrush(MediaColor.FromRgb(230, 237, 247)),
                    Margin = new Thickness(0, 10, 0, 0)
                });
            }

            sideStack.Children.Add(item);
        }
    }

    private void RebuildOverlay()
    {
        overlayCanvas.Children.Clear();
        RowTextMetric[] rowMetrics = blocks
            .Select((block, index) => new RowTextMetric(
                index,
                block.Box,
                Math.Max(1, block.LineHeight),
                !block.SourceText.Contains('\n')))
            .ToArray();
        double[] normalizedHeights = RowLineHeightNormalizer.Normalize(rowMetrics);
        var backgroundElements = new List<FrameworkElement>();
        var textElements = new List<FrameworkElement>();
        for (int blockIndex = 0; blockIndex < blocks.Count; blockIndex++)
        {
            ScreenshotBlock block = blocks[blockIndex];
            if (string.IsNullOrWhiteSpace(block.Translation))
            {
                continue;
            }

            // The OCR block box includes every source line. Basing the font on the whole block
            // height made multi-line paragraphs (and their translations) gigantic. Use the
            // original per-line height and preserve the sampled foreground/background colors even
            // on complex/game backgrounds; forcing white cards made dark, colored UI unreadable.
            double lineHeight = normalizedHeights[blockIndex] > 0
                ? normalizedHeights[blockIndex]
                : Math.Max(1, block.LineHeight);
            double font = Math.Clamp(lineHeight * 0.68, 9, 64);
            double originalWidth = Math.Max(20, block.Box.Width);
            double cardWidth = originalWidth;
            {
                // Preserve the captured layout when the translation fits. When a translated
                // paragraph/check-list row no longer fits its original width (including multi-line
                // blocks), extend rightwards into genuinely empty space before letting the card
                // grow taller and cover the next row.
                double targetHeight = Math.Max(1, block.Box.Height);
                double tolerance = Math.Max(1.0, lineHeight * 0.25);
                double originalContentWidth = Math.Max(1, originalWidth - 2);
                double currentHeight = MeasureTextHeight(block.Translation, font, originalContentWidth, lineHeight);
                if (currentHeight > targetHeight + tolerance)
                {
                    int scanEnd = Math.Min(
                        cropWidth,
                        Math.Max(
                            block.Box.Right + 8,
                            (int)Math.Ceiling(block.Box.X + originalWidth * 3.0)));
                    int visualRightLimit = VisualInkScanner.FindFirstContentColumn(
                        sourceBgr,
                        cropWidth,
                        cropHeight,
                        block.Box,
                        block.Box.Right + 1,
                        scanEnd);
                    double availableCardWidth = FindAvailableCardWidth(block, cropWidth, visualRightLimit);
                    double availableContentWidth = Math.Max(1, availableCardWidth - 2);
                    if (availableContentWidth > originalContentWidth + 0.5)
                    {
                        double availableHeight = MeasureTextHeight(
                            block.Translation,
                            font,
                            availableContentWidth,
                            lineHeight);
                        bool preferVertical = false;
                        if (!block.SourceText.Contains('\n') &&
                            availableHeight > targetHeight + tolerance)
                        {
                            double extraPixels = currentHeight - targetHeight;
                            if (extraPixels > 1)
                            {
                                int scanEndY = Math.Min(
                                    cropHeight,
                                    block.Box.Bottom + (int)Math.Ceiling(extraPixels) + 4);
                                if (scanEndY > block.Box.Bottom + 1)
                                {
                                    int contentY = VisualInkScanner.FindFirstContentRow(
                                        sourceBgr,
                                        cropWidth,
                                        cropHeight,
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
                                font,
                                originalContentWidth,
                                availableContentWidth,
                                targetHeight + tolerance,
                                lineHeight);
                            cardWidth = fittedContentWidth + 2;
                        }
                    }
                }
            }

            MediaColor backgroundMedia = MediaColor.FromRgb(block.Background.R, block.Background.G, block.Background.B);
            MediaColor foregroundMedia = MediaColor.FromRgb(block.Foreground.R, block.Foreground.G, block.Foreground.B);

            string[] sourceTextLines = SplitNonEmptyLines(block.SourceText);
            string[] translationLines = SplitNonEmptyLines(block.Translation);
            bool useLineLayout = false;
            double lineFont = font;
            if (block.SourceLines is { Count: > 1 } blockLineBoxes &&
                blockLineBoxes.Count == sourceTextLines.Length &&
                sourceTextLines.Length == translationLines.Length)
            {
                for (double candidateFont = font;
                     candidateFont >= Math.Max(7.5, font * 0.85) - 0.01;
                     candidateFont -= 0.5)
                {
                    bool fits = true;
                    for (int lineIndex = 0; lineIndex < blockLineBoxes.Count; lineIndex++)
                    {
                        OcrLine sourceLine = blockLineBoxes[lineIndex];
                        double lineOffsetX = Math.Max(0, sourceLine.Box.X - block.Box.X);
                        double lineWidth = cardWidth - lineOffsetX - 1.0;
                        if (lineWidth < 8 ||
                            MeasureTextHeight(translationLines[lineIndex], candidateFont, lineWidth, lineHeight) >
                            Math.Max(4, sourceLine.Box.Height) + Math.Max(2, sourceLine.Box.Height * 0.35))
                        {
                            fits = false;
                            break;
                        }
                    }

                    if (fits)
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
                cardHeight = Math.Max(1, block.Box.Height);
                for (int lineIndex = 0; lineIndex < block.SourceLines!.Count; lineIndex++)
                {
                    OcrLine sourceLine = block.SourceLines[lineIndex];
                    double lineOffsetX = Math.Max(0, sourceLine.Box.X - block.Box.X);
                    double lineOffsetY = Math.Max(0, sourceLine.Box.Y - block.Box.Y);
                    double lineWidth = Math.Max(1, cardWidth - lineOffsetX - 1.0);
                    double measured = MeasureTextHeight(
                        translationLines[lineIndex],
                        lineFont,
                        lineWidth,
                        lineHeight);
                    cardHeight = Math.Max(cardHeight, lineOffsetY + measured);
                }
            }
            else
            {
                double measured = MeasureTextHeight(
                    block.Translation,
                    lineFont,
                    Math.Max(1, cardWidth - 2.0),
                    lineHeight);
                cardHeight = Math.Max(Math.Max(1, block.Box.Height), measured);
            }

            var card = new Border
            {
                Background = new SolidColorBrush(backgroundMedia),
                BorderBrush = MediaBrushes.Transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                Padding = new Thickness(0),
                Width = cardWidth,
                Height = cardHeight
            };
            Canvas.SetLeft(card, block.Box.X);
            Canvas.SetTop(card, block.Box.Y);
            backgroundElements.Add(card);

            if (useLineLayout)
            {
                for (int lineIndex = 0; lineIndex < block.SourceLines!.Count; lineIndex++)
                {
                    OcrLine sourceLine = block.SourceLines[lineIndex];
                    double lineOffsetX = Math.Max(0, sourceLine.Box.X - block.Box.X);
                    var lineText = new TextBlock
                    {
                        Text = translationLines[lineIndex],
                        TextWrapping = TextWrapping.Wrap,
                        FontFamily = new MediaFontFamily("Microsoft YaHei UI, Segoe UI"),
                        FontSize = lineFont,
                        LineHeight = lineHeight,
                        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                        Foreground = new SolidColorBrush(foregroundMedia),
                        Width = Math.Max(1, cardWidth - lineOffsetX - 1.0)
                    };
                    Canvas.SetLeft(lineText, sourceLine.Box.X);
                    Canvas.SetTop(lineText, sourceLine.Box.Y);
                    textElements.Add(lineText);
                }
            }
            else
            {
                var text = new TextBlock
                {
                    Text = block.Translation,
                    TextWrapping = TextWrapping.Wrap,
                    FontFamily = new MediaFontFamily("Microsoft YaHei UI, Segoe UI"),
                    FontSize = lineFont,
                    LineHeight = lineHeight,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    Foreground = new SolidColorBrush(foregroundMedia),
                    Width = Math.Max(1, cardWidth - 2.0)
                };
                Canvas.SetLeft(text, block.Box.X + 1);
                Canvas.SetTop(text, block.Box.Y);
                textElements.Add(text);
            }
        }

        foreach (FrameworkElement backgroundElement in backgroundElements)
        {
            overlayCanvas.Children.Add(backgroundElement);
        }

        foreach (FrameworkElement textElement in textElements)
        {
            overlayCanvas.Children.Add(textElement);
        }
    }

    private double FindAvailableCardWidth(ScreenshotBlock current, int frameWidth, int visualRightLimitPixels)
    {
        double left = current.Box.X;
        double rightLimit = frameWidth - left - 4.0;
        foreach (RectI other in obstacleBoxes)
        {
            if (other.Bottom <= current.Box.Y ||
                other.Y >= current.Box.Bottom)
            {
                continue;
            }

            if (other.X > left + 1)
            {
                rightLimit = Math.Min(rightLimit, other.X - left - 3.0);
            }
        }

        if (visualRightLimitPixels > 0)
        {
            rightLimit = Math.Min(rightLimit, visualRightLimitPixels - left - 3.0);
        }

        double originalWidth = Math.Max(20, current.Box.Width);
        return Math.Max(originalWidth, Math.Min(rightLimit, originalWidth * 3.0));
    }

    private double FindWidthForTargetHeight(
        string text,
        double font,
        double minimumWidth,
        double maximumWidth,
        double targetHeight,
        double lineHeight)
    {
        double low = minimumWidth;
        double high = maximumWidth;
        for (int i = 0; i < 12; i++)
        {
            double middle = (low + high) / 2;
            if (MeasureTextHeight(text, font, middle, lineHeight) <= targetHeight + 0.5)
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

    private static string[] SplitNonEmptyLines(string text) =>
        text.Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToArray();

    private double MeasureTextHeight(string text, double font, double maxWidth, double lineHeight)
    {
        double fontSize = Math.Max(7.5, font);
        var probe = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.None,
            FontFamily = new MediaFontFamily("Microsoft YaHei UI, Segoe UI"),
            FontSize = fontSize,
            FontWeight = FontWeights.Normal,
            LineHeight = Math.Max(1, lineHeight),
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight
        };
        TextOptions.SetTextFormattingMode(probe, TextFormattingMode.Display);
        probe.Measure(new Size(Math.Max(1, maxWidth), double.PositiveInfinity));
        return probe.DesiredSize.Height;
    }

    private void ApplyMode(ScreenshotDisplayMode mode)
    {
        overlayCanvas.Visibility = mode == ScreenshotDisplayMode.Overlay ? Visibility.Visible : Visibility.Collapsed;

        if (mode == ScreenshotDisplayMode.Translation)
        {
            Grid.SetColumnSpan(imagePanel, 2);
            imagePanel.Visibility = Visibility.Collapsed;
            Grid.SetColumnSpan(sidePanel, 2);
            sidePanel.Visibility = Visibility.Visible;
            sidePanel.Width = double.NaN;
        }
        else if (mode == ScreenshotDisplayMode.SideBySide)
        {
            Grid.SetColumnSpan(imagePanel, 1);
            imagePanel.Visibility = Visibility.Visible;
            Grid.SetColumnSpan(sidePanel, 1);
            sidePanel.Visibility = Visibility.Visible;
            sidePanel.Width = 340;
        }
        else
        {
            Grid.SetColumnSpan(imagePanel, 2);
            imagePanel.Visibility = Visibility.Visible;
            Grid.SetColumnSpan(sidePanel, 2);
            sidePanel.Visibility = Visibility.Collapsed;
            sidePanel.Width = 340;
        }
    }

    private void CopyTranslations()
    {
        string text = string.Join("\n\n", blocks
            .Where(b => !string.IsNullOrWhiteSpace(b.Translation))
            .Select(b => b.Translation));
        if (string.IsNullOrWhiteSpace(text))
        {
            SetStatus("还没有可用译文。");
            return;
        }

        if (ClipboardService.TrySetText(text, out string? error))
        {
            SetStatus("译文已复制。");
        }
        else
        {
            SetStatus("复制失败：" + error);
        }
    }

    private void CopySources()
    {
        string text = string.Join("\n\n", blocks.Select(b => b.SourceText));
        if (string.IsNullOrWhiteSpace(text))
        {
            SetStatus("没有可复制的原文。");
            return;
        }

        if (ClipboardService.TrySetText(text, out string? error))
        {
            SetStatus("原文已复制。");
        }
        else
        {
            SetStatus("复制失败：" + error);
        }
    }

    private static Button MakeToolbarButton(string text, RoutedEventHandler click)
    {
        var button = new Button
        {
            Content = text,
            Height = 28,
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(0, 0, 6, 0),
            Background = MediaBrushes.White,
            BorderBrush = new SolidColorBrush(MediaColor.FromRgb(163, 194, 230)),
            Foreground = new SolidColorBrush(MediaColor.FromRgb(31, 42, 51)),
            Cursor = Cursors.Hand
        };
        button.Click += click;
        return button;
    }
}
