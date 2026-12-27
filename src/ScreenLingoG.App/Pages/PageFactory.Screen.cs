using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenLingoG.App.Services;
using ScreenLingoG.Core;

namespace ScreenLingoG.App.Pages;

public sealed partial class PageFactory
{
    private FrameworkElement AutoTranslatePage()
    {
        var status = Ui.StatusText(string.Empty);
        status.FontSize = 16;
        status.FontWeight = FontWeights.SemiBold;
        var targetWindow = Ui.Value("未选择");
        var model = Ui.Value("未选择");
        var languages = Ui.Value(string.Empty);
        var captureMode = Ui.Value(string.Empty);
        var lastError = Ui.Hint(string.Empty);
        var startButton = Ui.Button("开始屏幕翻译", async (_, _) => await ToggleScreenAsync(), primary: true);
        startButton.MinWidth = 210;
        startButton.MinHeight = 48;
        startButton.FontSize = 17;
        startButton.Padding = new Thickness(24, 10, 24, 10);

        async Task ToggleScreenAsync()
        {
            if (services.Screen.IsRunning)
            {
                await services.Screen.StopAsync();
                return;
            }

            if (services.Input.IsOpen || services.Screenshot.IsBusy)
            {
                services.Toast.Show("请先关闭输入弹窗或截图翻译，再开始屏幕翻译。");
                return;
            }

            if (services.ResolveScreenModel() is null)
            {
                services.Toast.Show("尚未选择翻译模型。请先在“模型”页导入 GGUF 模型。");
                window.Navigate("模型", "已安装");
                return;
            }

            await services.Screen.StartAsync();
        }

        void Refresh()
        {
            bool running = services.Screen.IsRunning;
            string text = running
                ? (services.Screen.IsPaused
                    ? services.Screen.StatusText
                    : (string.IsNullOrWhiteSpace(services.Screen.StatusText) ? "运行中" : services.Screen.StatusText))
                : "已停止";
            status.Text = text;
            status.Foreground = running
                ? new SolidColorBrush(Color.FromRgb(30, 155, 98))
                : new SolidColorBrush(Color.FromRgb(108, 122, 136));
            startButton.Content = running ? "停止屏幕翻译" : "开始屏幕翻译";
            targetWindow.Text = services.Foreground.CurrentTarget is { } target
                ? $"{target.ProcessName} · {target.Title}"
                : "未选择（启动时会自动使用最近的前台外部窗口）";
            model.Text = services.ResolveScreenModel()?.Name ?? "未选择（请先导入 GGUF 模型）";
            languages.Text = LanguageSelector.Describe(services.Settings.SourceLanguages, services.Settings.TargetLanguage);
            captureMode.Text = services.Settings.CaptureMode == CaptureMode.LocalFullScreen
                ? "本地全屏（主显示器）"
                : "远程兼容（当前活动窗口）";
            bool hasError = !string.IsNullOrWhiteSpace(services.Screen.LastError);
            lastError.Text = hasError
                ? services.Screen.LastError!
                : "画面不变不 OCR · 文字不变不翻译 · 停止时立即清除覆盖层";
            lastError.Foreground = hasError
                ? new SolidColorBrush(Color.FromRgb(209, 74, 74))
                : new SolidColorBrush(Color.FromRgb(108, 122, 136));
        }

        services.Screen.StateChanged += (_, _) => System.Windows.Application.Current.Dispatcher.BeginInvoke(Refresh);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => Refresh();
        timer.Start();
        Refresh();

        var hotkeys = services.Settings.Hotkeys;
        Button navScreenshot = Ui.Button("打开截图翻译", (_, _) => window.Navigate("屏幕翻译", "截图翻译"));
        Button navInput = Ui.Button("打开输入转化", (_, _) => window.Navigate("输入转化", "快速输入"));
        navInput.Margin = new Thickness(8, 0, 0, 0);

        return Ui.VStack(
            Ui.Card("自动屏幕翻译",
                startButton,
                Ui.Gap(10),
                status,
                Ui.Hint($"开始/停止快捷键：{hotkeys.ScreenToggle} · 输入转化：{hotkeys.InputConvert} · 截图翻译：{hotkeys.Screenshot}"),
                Ui.Hint("覆盖层是普通置顶窗口，远程整桌面模式下可见；远程兼容模式抓取当前活动窗口，不会捕获覆盖层自身。")),
            Ui.Card("当前配置",
                Ui.Row("当前模型", model),
                Ui.Row("原文 → 译文", languages),
                Ui.Row("捕获模式", captureMode),
                Ui.Row("目标窗口", targetWindow),
                Ui.Row("代码保护", Ui.Value(services.Settings.CodeProtection ? "开启（跳过代码，只翻注释与界面）" : "关闭")),
                Ui.Row("停止时释放显存", Ui.Value(services.Settings.ReleaseModelOnStop ? "开启" : "关闭")),
                lastError),
            Ui.Card("操作提示",
                Ui.Hint("1. 先在目标窗口点击，然后按开始快捷键，或返回本页点击“开始屏幕翻译”。"),
                Ui.Hint("2. 切换到其他窗口时，目标会自动跟随新的前台窗口；切换瞬间可能重新识别一次。"),
                Ui.Hint("3. 输入弹窗或截图翻译打开时，屏幕翻译会自动暂停，关闭后恢复。"),
                Ui.ButtonBar(navScreenshot, navInput)));
    }

    private FrameworkElement ScreenshotPage()
    {
        var status = Ui.Hint(string.Empty);
        Button start = Ui.Button("开始截图翻译", async (_, _) => await services.Screenshot.StartAsync(), primary: true);
        start.MinWidth = 180;
        start.MinHeight = 42;

        ComboBox mode = Ui.Combo(
            new[]
            {
                new Choice<ScreenshotDisplayMode>(ScreenshotDisplayMode.Overlay, "原位覆盖（普通文字默认）"),
                new Choice<ScreenshotDisplayMode>(ScreenshotDisplayMode.SideBySide, "并排（保留原图）"),
                new Choice<ScreenshotDisplayMode>(ScreenshotDisplayMode.Original, "仅显示原图"),
                new Choice<ScreenshotDisplayMode>(ScreenshotDisplayMode.Translation, "仅显示译文")
            },
            services.Settings.ScreenshotDefaultMode,
            value =>
            {
                services.Settings.ScreenshotDefaultMode = value;
                services.SaveSettings();
            },
            300);

        CheckBox sidePanel = Ui.CheckBox("检测到代码时默认并排显示（保留原图）", services.Settings.ScreenshotSidePanelForCode, value =>
        {
            services.Settings.ScreenshotSidePanelForCode = value;
            services.SaveSettings();
        });

        void Refresh()
        {
            ModelDefinition? model = services.ResolveScreenModel();
            string target = LanguageCatalog.DisplayName(services.Settings.TargetLanguage);
            status.Text = (services.Screenshot.IsBusy ? "截图翻译进行中… " : string.Empty) +
                          $"当前模型：{model?.Name ?? "未选择"} · 默认译文：{target} · 快捷键：{services.Settings.Hotkeys.Screenshot}";
        }

        Refresh();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Refresh();
        timer.Start();

        return Ui.VStack(
            Ui.Card("截图翻译",
                start,
                Ui.Gap(8),
                status,
                Ui.Hint("截图翻译会冻结当前画面并框选单次翻译；自动屏幕翻译运行时会先暂停，关闭结果窗口后恢复。截图遵循“语言与过滤”中选定的原文/目标语言。"),
                Ui.Hint("代码保护在截图翻译中临时绕过，自动翻译的代码保护设置保持不变；不保存截图。")),
            Ui.Card("默认显示",
                Ui.Row("普通文字默认", mode),
                Ui.Row("代码区域", sidePanel),
                Ui.Hint("结果工具条可随时切换：原图 / 译文 / 并排 / 原位，并可临时切换目标语言、复制原文或译文、重新选择。"),
                Ui.Hint("代码场景默认使用侧栏并保留原图，便于核对标识符与语法。")),
            Ui.Card("操作方式",
                Ui.Row("快捷键", Ui.Value(services.Settings.Hotkeys.Screenshot)),
                Ui.Row("框选", Ui.Value("鼠标左键拖动；Esc 或右键取消")),
                Ui.Row("关闭结果", Ui.Value("Esc、关闭按钮或关闭结果窗口后恢复自动翻译")),
                Ui.Hint("截图翻译使用当前翻译模型以及“语言与过滤”中选定的原文/目标语言；如未选择模型，会先提示导入。远程端需要看到整个桌面，独立结果窗口才会显示。")));
    }

    private FrameworkElement LanguageFilterPage()
    {
        var checkboxes = new Dictionary<Language, CheckBox>();
        var sourceStack = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (Language language in LanguageCatalog.All)
        {
            CheckBox box = Ui.CheckBox(LanguageCatalog.DisplayName(language), services.Settings.SourceLanguages.Contains(language), checkedValue =>
            {
                if (checkedValue)
                {
                    if (!services.Settings.SourceLanguages.Contains(language))
                    {
                        services.Settings.SourceLanguages.Add(language);
                    }
                }
                else
                {
                    if (services.Settings.SourceLanguages.Count <= 1)
                    {
                        if (checkboxes[language].IsChecked == false)
                        {
                            checkboxes[language].IsChecked = true;
                        }

                        services.Toast.Show("至少保留一种原文语言。");
                        return;
                    }

                    services.Settings.SourceLanguages.Remove(language);
                }

                services.SaveAndRefreshScreen(invalidateCache: true);
            });
            box.Margin = new Thickness(0, 0, 16, 6);
            checkboxes[language] = box;
            sourceStack.Children.Add(box);
        }

        ComboBox targetCombo = Ui.Combo(
            LanguageCatalog.All.Select(l => new Choice<Language>(l, LanguageCatalog.DisplayName(l))),
            services.Settings.TargetLanguage,
            value =>
            {
                services.Settings.TargetLanguage = value;
                services.SaveAndRefreshScreen(invalidateCache: true);
            },
            200);

        StackPanel filters = new() { Margin = new Thickness(0, 4, 0, 0) };
        filters.Children.Add(Ui.CheckBox("代码保护（默认开启，跳过代码，只翻译注释与界面）", services.Settings.CodeProtection, value =>
        {
            services.Settings.CodeProtection = value;
            services.SaveAndRefreshScreen(invalidateCache: true);
        }));
        filters.Children.Add(Ui.CheckBox("跳过游戏 HUD 纯数字、倒计时和伤害数字", services.Settings.SkipHudNumbers, value =>
        {
            services.Settings.SkipHudNumbers = value;
            services.SaveAndRefreshScreen(invalidateCache: true);
        }));
        filters.Children.Add(Ui.CheckBox("跳过 OCR 低置信度文字", services.Settings.SkipLowConfidence, value =>
        {
            services.Settings.SkipLowConfidence = value;
            services.SaveAndRefreshScreen(invalidateCache: true);
        }));
        filters.Children.Add(Ui.Hint("自动检测语言固定开启：屏幕自动翻译与截图翻译都只翻译已选原文语言，未选语言与译文语言自身会跳过。句首短标签可能判断不准，可缩小原文语言范围。"));

        return Ui.VStack(
            Ui.Card("语言",
                Ui.Row("原文语言（多选）", sourceStack),
                Ui.Row("译文语言", targetCombo),
                Ui.Hint("默认译文为中文，中文目标会自动跳过中文文字。目标语言自身始终不翻译。")),
            Ui.Card("过滤",
                filters,
                Ui.Hint("代码保护关闭后，自动翻译会覆盖整个代码块；截图翻译始终临时绕过代码保护。")));
    }

    private FrameworkElement OverlayAppearancePage()
    {
        var fontValue = new TextBlock
        {
            Text = $"{services.Settings.FontScale:0.00}x",
            Style = (Style)System.Windows.Application.Current.FindResource("PclHint"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var opacityValue = new TextBlock
        {
            Text = $"{(int)Math.Round(services.Settings.OverlayOpacity * 100)}%",
            Style = (Style)System.Windows.Application.Current.FindResource("PclHint"),
            VerticalAlignment = VerticalAlignment.Center
        };

        Slider fontSlider = Ui.Slider(0.7, 1.8, services.Settings.FontScale, 0.05, value => fontValue.Text = $"{value:0.00}x");
        Slider opacitySlider = Ui.Slider(0.5, 1.0, services.Settings.OverlayOpacity, 0.02, value => opacityValue.Text = $"{(int)Math.Round(value * 100)}%");

        CheckBox remoteSafe = Ui.CheckBox("远程安全渲染（不透明、保持原色）", services.Settings.RemoteSafeRendering, value =>
        {
            services.Settings.RemoteSafeRendering = value;
            services.SaveSettings();
            services.Screen.ReapplyAppearance();
        });
        CheckBox fontBoost = Ui.CheckBox("远程字体增强（略放大译文）", services.Settings.RemoteFontBoost, value =>
        {
            services.Settings.RemoteFontBoost = value;
            services.SaveSettings();
            services.Screen.ReapplyAppearance();
        });

        ComboBox mode = Ui.Combo(
            new[]
            {
                new Choice<OverlayMode>(OverlayMode.InPlace, "原位覆盖（尽量贴近原文）"),
                new Choice<OverlayMode>(OverlayMode.Bubble, "气泡卡片"),
                new Choice<OverlayMode>(OverlayMode.Sidebar, "右侧栏列表")
            },
            services.Settings.OverlayMode,
            value =>
            {
                services.Settings.OverlayMode = value;
                services.SaveSettings();
                services.Screen.ReapplyAppearance();
            },
            300);

        Button apply = Ui.Button("应用外观", (_, _) =>
        {
            services.Settings.FontScale = fontSlider.Value;
            services.Settings.OverlayOpacity = opacitySlider.Value;
            services.SaveSettings();
            services.Screen.ReapplyAppearance();
            services.Toast.Show("外观设置已应用。", 2);
        }, primary: true);

        return Ui.VStack(
            Ui.Card("覆盖方式",
                Ui.Row("显示方式", mode),
                Ui.Row("字号缩放", Ui.VStack(fontSlider, fontValue)),
                Ui.Row("背景不透明度", Ui.VStack(opacitySlider, opacityValue))),
            Ui.Card("远程可读性",
                remoteSafe,
                fontBoost,
                apply,
                Ui.Hint("远程兼容模式默认使用普通置顶窗口且不排除捕获；不要使用 WDA_EXCLUDEFROMCAPTURE。远程安全渲染使用不透明卡片并保持采样颜色，避免远程压缩后看不清。"),
                Ui.Hint("原位覆盖会采样原文周围背景色；复杂背景自动切为卡片。字体只能近似，无法精确还原游戏自定义字体。")));
    }

    private FrameworkElement ScreenPerformancePage()
    {
        ComboBox quality = Ui.Combo(
            new[]
            {
                new Choice<OcrQuality>(OcrQuality.Auto, "自动（GPU 优先）"),
                new Choice<OcrQuality>(OcrQuality.GpuMedium, "PP-OCRv6 medium（GPU）"),
                new Choice<OcrQuality>(OcrQuality.CpuSmall, "PP-OCRv6 small（CPU 快速）")
            },
            services.Settings.OcrQuality,
            value =>
            {
                services.Settings.OcrQuality = value;
                services.SaveAndRefreshScreen(invalidateCache: true);
            },
            260);

        var monitorValue = new TextBlock { Text = $"{services.Settings.MonitorIntervalMs} ms", Style = (Style)System.Windows.Application.Current.FindResource("PclHint") };
        Slider monitor = Ui.Slider(100, 1000, services.Settings.MonitorIntervalMs, 50, value => monitorValue.Text = $"{(int)value} ms");
        var stableValue = new TextBlock { Text = $"{services.Settings.StabilizationMs} ms", Style = (Style)System.Windows.Application.Current.FindResource("PclHint") };
        Slider stability = Ui.Slider(0, 1000, services.Settings.StabilizationMs, 50, value => stableValue.Text = $"{(int)value} ms");

        CheckBox release = Ui.CheckBox("停止屏幕翻译后释放模型显存", services.Settings.ReleaseModelOnStop, value =>
        {
            services.Settings.ReleaseModelOnStop = value;
            services.SaveSettings();
        });

        Button apply = Ui.Button("应用性能设置", (_, _) =>
        {
            services.Settings.MonitorIntervalMs = (int)Math.Round(monitor.Value);
            services.Settings.StabilizationMs = (int)Math.Round(stability.Value);
            services.Settings.Normalize();
            services.SaveSettings();
            services.Screen.RequestRefresh(invalidateModelCache: false);
            services.Toast.Show("性能设置已应用。", 2);
        }, primary: true);

        DiagnosticsSnapshot snapshot = services.Diagnostics.Snapshot();
        return Ui.VStack(
            Ui.Card("性能与资源",
                Ui.Row("OCR 档位", quality),
                Ui.Row("画面监控间隔", Ui.VStack(monitor, monitorValue)),
                Ui.Row("文字稳定等待", Ui.VStack(stability, stableValue)),
                apply,
                Ui.Hint($"OCR 模型：{snapshot.OcrModel} · 推理后端：{snapshot.EngineBackend}")),
            Ui.Card("三级门控",
                Ui.Hint("帧门控：画面没有变化时不 OCR；变化时只把低分辨率网格做对比，不逐帧识别。"),
                Ui.Hint("文字门控：变化后识别文字，比较规范化文本；内容不变时只移动覆盖层，不调用模型。"),
                Ui.Hint("翻译门控：相同文字复用翻译缓存；只有新文字或变化文字才调用翻译模型。"),
                Ui.Hint("打字机、光标闪烁、视频动画通过文字稳定等待和防抖过滤；缓存键包含模型、语言和术语版本。")),
            Ui.Card("显存",
                release,
                Ui.Hint("模型切换时会释放旧模型；测试模型 A/B 时依次加载，避免同时占满 12GB 显存。"),
                Ui.Hint("所有模型和 OCR 都在本机运行；运行时不联网、不下载语言包。")));
    }
}
