using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenLingoG.App.Services;
using ScreenLingoG.Core;

namespace ScreenLingoG.App.Pages;

public sealed partial class PageFactory
{
    private static readonly (HotkeyAction Action, string Label, string Default)[] HotkeyRows =
    [
        (HotkeyAction.ScreenToggle, "开始 / 停止屏幕翻译", "Alt+F8"),
        (HotkeyAction.InputConvert, "输入转化", "Alt+F9"),
        (HotkeyAction.Screenshot, "截图翻译", "Alt+F10")
    ];

    private FrameworkElement ShortcutsPage()
    {
        var labels = new Dictionary<HotkeyAction, TextBlock>();
        var status = Ui.Hint("使用 RegisterHotKey 注册全局快捷键；停止快捷键即使 OCR/翻译繁忙也会立即响应并清除覆盖层。");

        string GetSetting(HotkeyAction action) => action switch
        {
            HotkeyAction.ScreenToggle => services.Settings.Hotkeys.ScreenToggle,
            HotkeyAction.InputConvert => services.Settings.Hotkeys.InputConvert,
            HotkeyAction.Screenshot => services.Settings.Hotkeys.Screenshot,
            HotkeyAction.ShowOriginal => services.Settings.Hotkeys.ShowOriginal,
            _ => string.Empty
        };

        void SetSetting(HotkeyAction action, string value)
        {
            switch (action)
            {
                case HotkeyAction.ScreenToggle: services.Settings.Hotkeys.ScreenToggle = value; break;
                case HotkeyAction.InputConvert: services.Settings.Hotkeys.InputConvert = value; break;
                case HotkeyAction.Screenshot: services.Settings.Hotkeys.Screenshot = value; break;
                case HotkeyAction.ShowOriginal: services.Settings.Hotkeys.ShowOriginal = value; break;
            }
        }

        void RefreshLabels()
        {
            foreach ((HotkeyAction action, string _, string _) in HotkeyRows)
            {
                if (!labels.TryGetValue(action, out TextBlock? label))
                {
                    continue;
                }

                string text = services.Hotkeys.GetGesture(action)?.Display ?? GetSetting(action);
                if (services.Hotkeys.Errors.TryGetValue(action, out string? error))
                {
                    label.Text = text + "\n" + error;
                    label.Foreground = new SolidColorBrush(Color.FromRgb(209, 74, 74));
                }
                else
                {
                    label.Text = text;
                    label.Foreground = new SolidColorBrush(Color.FromRgb(18, 122, 225));
                }
            }
        }

        StackPanel rows = new();
        foreach ((HotkeyAction action, string name, string defaultText) in HotkeyRows)
        {
            var label = new TextBlock
            {
                Text = services.Hotkeys.GetGesture(action)?.Display ?? GetSetting(action),
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(18, 122, 225)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            };
            labels[action] = label;

            Button record = Ui.Button("录制", async (_, _) =>
            {
                HotkeyAction capturedAction = action;
                string currentText = GetSetting(capturedAction);
                var dialog = new HotkeyRecorderWindow(name, currentText);
                if (System.Windows.Application.Current.MainWindow is { IsVisible: true } owner)
                {
                    dialog.Owner = owner;
                }

                bool resumed = false;
                services.Hotkeys.Suspend();
                try
                {
                    if (dialog.ShowDialog() == true && dialog.Result is HotkeyGesture gesture)
                    {
                        if (!services.Hotkeys.TryUpdate(capturedAction, gesture, out string? error))
                        {
                            status.Text = "录制失败：" + error;
                        }
                        else
                        {
                            SetSetting(capturedAction, gesture.Display);
                            services.SaveSettings();
                            services.Hotkeys.Resume();
                            resumed = true;
                            if (services.Hotkeys.Errors.TryGetValue(capturedAction, out string? registerError))
                            {
                                // Registration conflicted with another program or action; revert.
                                SetSetting(capturedAction, currentText);
                                services.SaveSettings();
                                services.Hotkeys.Reload(services.Settings.Hotkeys);
                                status.Text = "无法注册快捷键：" + registerError;
                            }
                            else
                            {
                                status.Text = $"已更新“{name}”快捷键：{gesture.Display}";
                            }
                        }
                    }
                }
                finally
                {
                    if (!resumed)
                    {
                        services.Hotkeys.Resume();
                    }

                    RefreshLabels();
                }

                await Task.CompletedTask;
            });
            record.Margin = new Thickness(0, 0, 6, 0);

            Button reset = Ui.Button("恢复默认", async (_, _) =>
            {
                HotkeyAction capturedAction = action;
                try
                {
                    HotkeyGesture gesture = HotkeyGesture.Parse(defaultText);
                    if (services.Hotkeys.TryUpdate(capturedAction, gesture, out string? error))
                    {
                        SetSetting(capturedAction, gesture.Display);
                        services.SaveSettings();
                        status.Text = $"已恢复默认：{defaultText}";
                    }
                    else
                    {
                        status.Text = "恢复默认失败：" + error;
                    }
                }
                catch (Exception ex)
                {
                    status.Text = "恢复默认失败：" + ex.Message;
                }

                RefreshLabels();
                await Task.CompletedTask;
            });

            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = name, Style = (Style)System.Windows.Application.Current.FindResource("PclLabel"), VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(record);
            buttons.Children.Add(reset);
            Grid.SetColumn(buttons, 2);
            row.Children.Add(buttons);
            rows.Children.Add(row);
        }

        services.Hotkeys.Changed += (_, _) => System.Windows.Application.Current.Dispatcher.BeginInvoke(RefreshLabels);
        RefreshLabels();

        Button testRemote = Ui.Button("打开远程兼容测试", (_, _) => window.Navigate("设置", "远程兼容"));
        return Ui.VStack(
            Ui.Card("全局快捷键", rows,
                status,
                Ui.Hint("录制时按 Esc 取消；需要修饰键（Ctrl / Alt / Shift / Win）或 F1–F12。若注册失败，会提示可能被其他程序占用。")),
            Ui.Card("说明",
                Ui.Hint("远程控制软件可能拦截快捷键。此时请使用界面按钮或托盘菜单。"),
                Ui.Hint("游戏独占全屏可能无法触发全局快捷键，建议使用无边框窗口。"),
                Ui.Hint("可选“看原文”快捷键已在设置中预留，但首版暂未提供按住的覆盖层切换。"),
                testRemote));
    }

    private FrameworkElement InterfacePage()
    {
        return Ui.VStack(
            Ui.Card("界面风格",
                Ui.Hint("界面按 PCL2 参考图实现：顶部蓝色栏只有 SLG、六个大模块和最小化/关闭；左侧白色竖栏选中项为蓝色文字并带蓝色指示；右侧淡蓝内容区、白色卡片、黑字；滚动条只在内容溢出时显示。"),
                Ui.Hint("不复制 PCL 的名称、Logo 或图标；只借鉴布局与配色。应用全称 ScreenLingoG 不在顶部栏显示。"),
                Ui.Hint("字体：Microsoft YaHei UI / Segoe UI。当前仅提供浅色主题；深色主题为后续可选。")),
            Ui.Card("窗口",
                Ui.Row("默认窗口大小", Ui.Value("1070 × 680（最小 980 × 580）")),
                Ui.Row("顶部栏", Ui.Value("SLG + 模块 + 最小化/关闭；不显示状态、模型或远程模式")),
                Ui.Button("恢复默认窗口大小", (_, _) =>
                {
                    window.ResetWindowSize();
                    services.Toast.Show("窗口大小已恢复默认。", 2);
                })),
            Ui.Card("覆盖层与远程",
                Ui.Hint("覆盖层、输入弹窗、截图结果统一使用蓝白配色；输入弹窗和远程覆盖优先不透明、高对比。"),
                Ui.Button("打开覆盖与外观", (_, _) => window.Navigate("屏幕翻译", "覆盖与外观"))));
    }

    private FrameworkElement StartupTrayPage()
    {
        bool suppress = false;
        CheckBox startup = Ui.CheckBox("登录 Windows 后自动启动 ScreenLingoG（当前用户）", services.Settings.StartWithWindows, null);
        startup.Checked += (_, _) => ApplyStartup(true);
        startup.Unchecked += (_, _) => ApplyStartup(false);

        void ApplyStartup(bool value)
        {
            if (suppress)
            {
                return;
            }

            if (!StartupService.SetEnabled(value, out string? error))
            {
                suppress = true;
                startup.IsChecked = services.Settings.StartWithWindows;
                suppress = false;
                services.Toast.Show("设置开机自启失败：" + error, 6);
                return;
            }

            services.Settings.StartWithWindows = value;
            services.SaveSettings();
        }

        CheckBox minimize = Ui.CheckBox("最小化时隐藏到托盘", services.Settings.MinimizeToTray, value =>
        {
            services.Settings.MinimizeToTray = value;
            services.SaveSettings();
        });
        CheckBox close = Ui.CheckBox("关闭按钮隐藏到托盘（请用托盘“退出”真正退出）", services.Settings.CloseToTray, value =>
        {
            services.Settings.CloseToTray = value;
            services.SaveSettings();
        });
        CheckBox saveHistory = Ui.CheckBox("保存翻译历史与输入历史（仅本机）", services.Settings.SaveHistory, value =>
        {
            services.Settings.SaveHistory = value;
            services.SaveSettings();
        });

        Button openData = Ui.Button("打开数据目录", (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = AppPaths.DataDirectory,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                services.Toast.Show("无法打开数据目录：" + ex.Message, 5);
            }
        });
        Button openLogs = Ui.Button("打开日志目录", (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(AppPaths.LogDirectory);
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = AppPaths.LogDirectory,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                services.Toast.Show("无法打开日志目录：" + ex.Message, 5);
            }
        });

        return Ui.VStack(
            Ui.Card("启动与托盘",
                startup,
                Ui.Hint("开机自启写入当前用户注册表 Run 项（HKCU），不请求管理员权限。"),
                minimize,
                close,
                saveHistory,
                Ui.Hint("关闭“保存历史”后，新翻译不再写入历史；已有历史可在对应页面清空。")),
            Ui.Card("本地数据",
                Ui.Row("数据位置", Ui.Value(AppPaths.UsesPortableData ? "安装目录内（便携）" : "用户数据目录（回退）")),
                Ui.Row("数据目录", Ui.Value(AppPaths.DataDirectory)),
                Ui.Row("模型库", Ui.Value(AppPaths.ModelsDirectory)),
                Ui.Row("模型库元数据", Ui.Value(AppPaths.ModelLibraryPath)),
                Ui.ButtonBar(openData, openLogs),
                Ui.Hint(AppPaths.UsesPortableData
                    ? "数据保存在安装目录的 Data 下；卸载后删除安装目录即可一并清理设置、历史、日志、缓存和已导入模型。"
                    : "安装目录不可写，数据暂存在当前用户目录。请将程序移到可写文件夹，或使用安装器重新安装到可写位置。"),
                Ui.Hint("日志默认只记录错误信息，不记录屏幕文本或截图。无遥测、无自动上传。")));
    }

    private FrameworkElement RemotePage()
    {
        var modeStatus = Ui.Hint(string.Empty);
        ComboBox captureMode = Ui.Combo(
            new[]
            {
                new Choice<CaptureMode>(CaptureMode.RemoteWindow, "远程兼容（当前活动窗口）"),
                new Choice<CaptureMode>(CaptureMode.LocalFullScreen, "本地全屏（主显示器）")
            },
            services.Settings.CaptureMode,
            value =>
            {
                services.Settings.CaptureMode = value;
                services.SaveAndRefreshScreen(invalidateCache: false);
                UpdateMode();
                if (value == CaptureMode.LocalFullScreen)
                {
                    services.Toast.Show("本地全屏模式会排除自身覆盖层，远程端可能看不到译文。", 5);
                }
            },
            250);

        void UpdateMode()
        {
            if (services.Settings.CaptureMode == CaptureMode.LocalFullScreen)
            {
                modeStatus.Text = "当前：本地全屏。覆盖层使用 WDA_EXCLUDEFROMCAPTURE 排除自身，远程端可能看不到译文；请只在本地使用。";
                modeStatus.Foreground = new SolidColorBrush(Color.FromRgb(209, 74, 74));
            }
            else
            {
                modeStatus.Text = "当前：远程兼容。捕获当前活动窗口，覆盖层是普通置顶窗口且不设置 WDA 排除，远程整桌面模式可见。";
                modeStatus.Foreground = new SolidColorBrush(Color.FromRgb(30, 155, 98));
            }
        }

        UpdateMode();

        Button visibilityTest = Ui.Button("显示远程可见性测试卡片", (_, _) =>
        {
            services.Toast.Show("远程可见性测试：如果你能在远程窗口中看到这张卡片，说明普通置顶窗口对远程端可见。请确认远程工具使用“整桌面”模式。", 8);
            services.Diagnostics.SetRemoteVisibility("已执行可见性测试卡片");
        }, primary: true);

        var clipboardStatus = Ui.Hint("剪贴板测试尚未运行。");
        Button writeClipboard = Ui.Button("写入测试文本到剪贴板", (_, _) =>
        {
            string text = "ScreenLingoG 远程剪贴板测试 " + DateTime.Now.ToString("HH:mm:ss");
            clipboardStatus.Text = ClipboardService.TrySetText(text, out string? error)
                ? "已写入：公司电脑剪贴板。若远程软件同步剪贴板，家里应能粘贴到同一文本。"
                : "写入失败：" + error;
        });
        Button readClipboard = Ui.Button("读取剪贴板", (_, _) =>
        {
            string text = ClipboardService.GetTextOrEmpty();
            clipboardStatus.Text = string.IsNullOrEmpty(text)
                ? "剪贴板中没有文本。"
                : "剪贴板内容：" + (text.Length > 240 ? text[..240] + "…" : text);
        });

        Button inputTest = Ui.Button("打开输入转化窗口测试", async (_, _) =>
        {
            if (services.Screenshot.IsBusy)
            {
                services.Toast.Show("截图翻译进行中，请先关闭结果窗口。");
                return;
            }

            await services.Input.OpenAsync();
        });

        StackPanel hotkeyPanel = new();
        foreach (string line in HotkeySummaryLines())
        {
            hotkeyPanel.Children.Add(Ui.Hint(line));
        }

        return Ui.VStack(
            Ui.Card("捕获模式",
                Ui.Row("模式", captureMode),
                modeStatus,
                Ui.Hint("远程工具必须发布整个桌面，而不是只发布单个应用窗口；如果只发布单窗口，独立覆盖层可能不包含在画面中。"),
                Ui.Hint("远程兼容模式抓取当前活动窗口而不是整个显示器，因此既不会被覆盖层自身干扰，也不需要把覆盖层从捕获中排除。")),
            Ui.Card("远程可见性与测试", visibilityTest,
                Ui.Hint("覆盖层是普通置顶窗口；输入弹窗完全不透明；截图结果是一个普通置顶结果窗口。三者都应能被远程整桌面捕获。"),
                Ui.Hint("如果远程看不到，请先确认捕获模式是远程兼容，并检查远程软件是否把整个桌面作为画面源。")),
            Ui.Card("输入法与剪贴板",
                Ui.ButtonBar(writeClipboard, readClipboard, inputTest),
                clipboardStatus,
                Ui.Hint("远程中文输入依赖公司电脑的系统输入法。若远程输入法不可用，可在输入弹窗中点击“从剪贴板粘贴”。"),
                Ui.Hint("填入失败时译文会留在剪贴板并弹出提示；成功填入后如果启用“恢复剪贴板”，会尽量恢复原文本。")),
            Ui.Card("快捷键与全屏",
                hotkeyPanel,
                Ui.Hint("全局热键使用 RegisterHotKey；如果远程软件拦截快捷键，请使用界面按钮或托盘菜单。"),
                Ui.Hint("游戏独占全屏可能无法触发热键或显示覆盖层，请使用无边框窗口。远程中文输入、剪贴板和热键都应在实际远程工具中实测。")));
    }

    private IEnumerable<string> HotkeySummaryLines()
    {
        yield return $"开始/停止屏幕翻译：{services.Settings.Hotkeys.ScreenToggle}";
        yield return $"输入转化：{services.Settings.Hotkeys.InputConvert}";
        yield return $"截图翻译：{services.Settings.Hotkeys.Screenshot}";
        foreach (KeyValuePair<HotkeyAction, string> error in services.Hotkeys.Errors)
        {
            yield return "注册失败：" + error.Value;
        }
    }

    private FrameworkElement DiagnosticsPage()
    {
        var fields = new Dictionary<string, TextBlock>();
        TextBlock AddField(StackPanel parent, string label)
        {
            var value = new TextBlock
            {
                Style = (Style)System.Windows.Application.Current.FindResource("PclLabel"),
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromRgb(31, 42, 51))
            };
            fields[label] = value;
            parent.Children.Add(Ui.Row(label, value, 170));
            return value;
        }

        StackPanel counters = new();
        StackPanel runtime = new();
        StackPanel service = new();
        AddField(service, "运行状态");
        AddField(service, "捕获模式");
        AddField(service, "目标窗口");
        AddField(service, "当前模型");
        AddField(service, "OCR 模型");
        AddField(service, "推理后端");
        AddField(service, "远端可见性");
        AddField(service, "最近错误");
        AddField(counters, "捕获帧数");
        AddField(counters, "画面变化次数");
        AddField(counters, "画面无变化跳过");
        AddField(counters, "OCR 调用次数");
        AddField(counters, "OCR 识别行数");
        AddField(counters, "翻译调用次数");
        AddField(counters, "翻译失败次数");
        AddField(counters, "缓存命中 / 未命中");
        AddField(counters, "队列长度");
        AddField(runtime, "最近 OCR 耗时");
        AddField(runtime, "最近翻译总耗时");
        AddField(runtime, "首字延迟");
        AddField(runtime, "tokens/s");

        var errorText = fields["最近错误"];
        void Refresh()
        {
            DiagnosticsSnapshot s = services.Diagnostics.Snapshot();
            fields["运行状态"].Text = s.IsPaused ? "已暂停" : s.IsRunning ? "运行中" : "已停止";
            fields["捕获模式"].Text = s.CaptureMode;
            fields["目标窗口"].Text = s.TargetWindow;
            fields["当前模型"].Text = s.TranslationModel;
            fields["OCR 模型"].Text = s.OcrModel;
            fields["推理后端"].Text = s.EngineBackend;
            fields["远端可见性"].Text = s.RemoteVisibility;
            fields["最近错误"].Text = string.IsNullOrWhiteSpace(s.LastError) ? "无" : $"{s.LastError}（{s.LastErrorAt:HH:mm:ss}）";
            errorText.Foreground = string.IsNullOrWhiteSpace(s.LastError)
                ? new SolidColorBrush(Color.FromRgb(31, 42, 51))
                : new SolidColorBrush(Color.FromRgb(209, 74, 74));
            fields["捕获帧数"].Text = s.FramesCaptured.ToString();
            fields["画面变化次数"].Text = s.FrameChanges.ToString();
            fields["画面无变化跳过"].Text = s.FrameSkips.ToString();
            fields["OCR 调用次数"].Text = s.OcrRuns.ToString();
            fields["OCR 识别行数"].Text = s.OcrLines.ToString();
            fields["翻译调用次数"].Text = s.TranslationCalls.ToString();
            fields["翻译失败次数"].Text = s.TranslationFailures.ToString();
            fields["缓存命中 / 未命中"].Text = $"{s.CacheHits} / {s.CacheMisses}";
            fields["队列长度"].Text = s.QueueLength.ToString();
            fields["最近 OCR 耗时"].Text = s.LastOcrMilliseconds <= 0 ? "—" : $"{s.LastOcrMilliseconds:0} ms";
            fields["最近翻译总耗时"].Text = s.LastTranslateMilliseconds <= 0 ? "—" : $"{s.LastTranslateMilliseconds:0} ms";
            fields["首字延迟"].Text = s.LastFirstTokenMilliseconds <= 0 ? "—" : $"{s.LastFirstTokenMilliseconds:0} ms";
            fields["tokens/s"].Text = s.LastTokensPerSecond <= 0 ? "—" : $"{s.LastTokensPerSecond:0.0}";
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => Refresh();
        timer.Start();
        Refresh();

        Button clearError = Ui.Button("清除最近错误", (_, _) =>
        {
            services.Diagnostics.ClearError();
            Refresh();
            services.Toast.Show("最近错误已清除。", 2);
        });
        Button clearCache = Ui.Button("清空翻译缓存", (_, _) =>
        {
            services.Translation.InvalidateCache();
            services.Screen.RequestRefresh();
            services.Toast.Show("翻译缓存已清空。", 2);
        });
        Button openLogs = Ui.Button("打开日志目录", (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(AppPaths.LogDirectory);
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = AppPaths.LogDirectory, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                services.Toast.Show("无法打开日志目录：" + ex.Message, 5);
            }
        });

        return Ui.VStack(
            Ui.Card("运行状态", service,
                Ui.Hint("诊断页只显示计数与耗时，不记录屏幕文本或截图。无遥测。")),
            Ui.Card("门控与缓存", counters),
            Ui.Card("耗时", runtime),
            Ui.Card("维护", Ui.ButtonBar(clearError, clearCache, openLogs),
                Ui.Hint("停止/取消应即时生效；缓存使用 LRU，避免无限增长。远程使用超过一种工具时，建议分别记录热键、剪贴板、可见性测试结果。")));
    }

    private FrameworkElement AboutPage()
    {
        string version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "0.5.4";
        bool hasBundledModels = services.Models.Models.Any(model =>
            model.IsBuiltIn && File.Exists(model.EffectivePath));
        string bundledModelHint = hasBundledModels
            ? "随包附带的 Hy-MT3 模型（Apache-2.0，7B Q4 默认 / 1.8B Q8 可选）。"
            : "本版本不附带 Hy-MT3 翻译模型；请在“模型”页导入自己的 GGUF 模型（许可证由用户自行确认）。";
        var root = Ui.VStack(
            Ui.Card("ScreenLingoG",
                Ui.Row("名称", Ui.Value("ScreenLingoG（顶部栏只显示 SLG）")),
                Ui.Row("版本", Ui.Value(version)),
                Ui.Row("系统", Ui.Value("Windows 10 / 11 x64；.NET 10 / WPF")),
                Ui.Row("许可证", Ui.Value("Apache License 2.0（项目自身代码；见 LICENSE / NOTICE）")),
                Ui.Hint("项目代码按 Apache-2.0 开源。" + bundledModelHint +
                    " 完全本地运行：不联网、不上传屏幕或文本、不使用在线翻译或在线 OCR。")),
            Ui.Card("界面与品牌",
                Ui.Hint("界面仅借鉴 PCL2 的布局与配色；不使用 PCL 的名称、Logo 或图标。")),
            Ui.Card("第三方组件",
                Ui.Hint("LLamaSharp / llama.cpp：本地 GGUF 推理，CUDA 后端并自动回退 CPU。"),
                Ui.Hint(hasBundledModels
                    ? "Tencent Hy-MT3：随包内置翻译模型，Apache-2.0。"
                    : "Tencent Hy-MT3：本版本未随包附带；用户导入模型的许可证由用户自行确认。"),
                Ui.Hint("Sdcb.SimdPaddleOCR：纯托管 OCR 推理；模型来源 PaddleOCR PP-OCRv6 与 PP-OCRv5 EastSlavic，Apache-2.0。"),
                Ui.Hint("Microsoft .NET / WPF / Windows Desktop Runtime；Microsoft Visual C++ 运行库（可选安装）。"),
                Ui.Hint("完整第三方声明随包提供：THIRD-PARTY-NOTICES.md、LICENSE、NOTICE 和 licenses/。")));
        return root;
    }
}
