using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenLingoG.App.Pages;
using ScreenLingoG.App.Services;
using ScreenLingoG.Core;

namespace ScreenLingoG.App;

public partial class MainWindow : Window
{
    private readonly AppServices services;
    private readonly Dictionary<string, string[]> modules = new()
    {
        ["屏幕翻译"] = ["自动翻译", "截图翻译", "语言与过滤", "覆盖与外观", "性能"],
        ["输入转化"] = ["快速输入", "填入与剪贴板", "历史"],
        ["文本翻译"] = ["手动翻译", "模型对比", "测试集", "历史"],
        ["模型"] = ["已安装", "导入模型", "运行设置"],
        ["术语表"] = ["总览", "编程", "游戏", "导入导出"],
        ["设置"] = ["快捷键", "界面", "启动与托盘", "远程兼容", "诊断", "关于"]
    };

    private readonly Dictionary<string, RadioButton> moduleButtons = [];
    private readonly Dictionary<string, string> lastBranch = [];
    private readonly Dictionary<string, FrameworkElement> pageCache = [];
    private readonly PageFactory pageFactory;
    private TrayService? tray;
    private string currentModule = "屏幕翻译";
    private string currentBranch = "自动翻译";
    private bool allowClose;
    private bool allowMinimize;
    private bool exitInProgress;
    private bool trayHintShown;
    private bool settingSelection;

    public MainWindow(AppServices services)
    {
        this.services = services;
        pageFactory = new PageFactory(services, this);
        InitializeComponent();
        TrySetWindowIcon();

        Width = services.Settings.WindowWidth;
        Height = services.Settings.WindowHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        BuildTopModules();
        SelectModule("屏幕翻译", "自动翻译");

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        StateChanged += OnWindowStateChanged;
        Closing += OnClosing;
        Closed += OnClosed;

        services.Screen.StateChanged += OnScreenStateChanged;
    }

    public void ResetWindowSize()
    {
        Width = 1060;
        Height = 680;
        services.Settings.WindowWidth = Width;
        services.Settings.WindowHeight = Height;
        services.SaveSettings();
    }

    public void Navigate(string module, string branch)
    {
        if (!modules.ContainsKey(module))
        {
            return;
        }

        if (!modules[module].Contains(branch))
        {
            branch = modules[module][0];
        }

        SelectModule(module, branch);
    }

    private void BuildTopModules()
    {
        var style = (Style)FindResource("PclTopModule");
        foreach (string title in modules.Keys)
        {
            var button = new RadioButton
            {
                Content = title,
                Style = style,
                GroupName = "TopModules"
            };
            string module = title;
            button.Checked += (_, _) =>
            {
                if (!settingSelection)
                {
                    SelectModule(module, null);
                }
            };
            moduleButtons[title] = button;
            TopModulesPanel.Children.Add(button);
        }
    }

    private void SelectModule(string module, string? preferredBranch)
    {
        currentModule = module;
        settingSelection = true;
        try
        {
            foreach ((string name, RadioButton button) in moduleButtons)
            {
                button.IsChecked = name == module;
            }
        }
        finally
        {
            settingSelection = false;
        }

        string branch = preferredBranch
                        ?? (lastBranch.TryGetValue(module, out string? remembered) ? remembered : null)
                        ?? modules[module][0];
        if (!modules[module].Contains(branch))
        {
            branch = modules[module][0];
        }

        BuildSidebar(module, branch);
    }

    private void BuildSidebar(string module, string branch)
    {
        SidePanel.Children.Clear();
        var style = (Style)FindResource("PclSideItem");
        RadioButton? selected = null;
        foreach (string name in modules[module])
        {
            var button = new RadioButton
            {
                Content = name,
                Style = style,
                GroupName = "SideBranches_" + module
            };
            string branchName = name;
            button.Checked += (_, _) =>
            {
                if (!settingSelection)
                {
                    ShowPage(module, branchName);
                }
            };
            SidePanel.Children.Add(button);
            if (string.Equals(name, branch, StringComparison.Ordinal))
            {
                selected = button;
            }
        }

        if (selected is not null)
        {
            settingSelection = true;
            try
            {
                selected.IsChecked = true;
            }
            finally
            {
                settingSelection = false;
            }
        }

        ShowPage(module, branch);
    }

    private void ShowPage(string module, string branch)
    {
        currentModule = module;
        currentBranch = branch;
        lastBranch[module] = branch;
        string key = module + "\u001f" + branch;
        if (!pageCache.TryGetValue(key, out FrameworkElement? page))
        {
            page = pageFactory.Create(module, branch);
            pageCache[key] = page;
        }

        PageContent.Content = page;
        PageScrollViewer.ScrollToTop();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            services.Hotkeys.Initialize(this, services.Settings.Hotkeys);
            services.Hotkeys.Pressed += OnHotkeyPressed;
        }
        catch (Exception ex)
        {
            services.Diagnostics.Error("快捷键初始化失败：" + ex.Message);
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            tray = new TrayService(
                Dispatcher,
                ShowMainWindow,
                () => _ = ToggleScreenAsync(),
                () => _ = OpenInputAsync(),
                () => _ = StartScreenshotAsync(),
                () => _ = RequestExitAsync());
            tray.UpdateState(services.Screen.IsRunning);
        }
        catch
        {
            // A missing notification area must not block the main window.
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized)
        {
            return;
        }

        // The main window is a control surface for a background service. Windows/the shell can
        // minimize it in several surprising ways (taskbar activation, focus changes, fullscreen
        // transitions) and with MinimizeToTray enabled that made it disappear into the tray. Only
        // the explicit title-bar minimize button may minimize/hide it.
        if (!allowMinimize)
        {
            WindowState = WindowState.Normal;
            return;
        }

        allowMinimize = false;
        if (services.Settings.MinimizeToTray)
        {
            Hide();
            WindowState = WindowState.Normal;
        }
    }

    private void ShowMainWindow()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    private async Task ToggleScreenAsync()
    {
        if (services.Screen.IsRunning)
        {
            await StopScreenAsync();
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
            Navigate("模型", "已安装");
            return;
        }

        await services.Screen.StartAsync();
        tray?.UpdateState(true);
    }

    private async Task StopScreenAsync()
    {
        await services.Screen.StopAsync();
        tray?.UpdateState(false);
    }

    private async Task OpenInputAsync()
    {
        if (services.Screenshot.IsBusy)
        {
            services.Toast.Show("截图翻译正在进行，请先关闭截图结果窗口。");
            return;
        }

        await services.Input.OpenAsync();
    }

    private async Task StartScreenshotAsync()
    {
        if (services.Input.IsOpen)
        {
            services.Toast.Show("输入转化窗口已打开，请先关闭它。");
            return;
        }

        await services.Screenshot.StartAsync();
    }

    private void OnHotkeyPressed(object? sender, HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.ScreenToggle:
                _ = ToggleScreenAsync();
                break;
            case HotkeyAction.InputConvert:
                _ = OpenInputAsync();
                break;
            case HotkeyAction.Screenshot:
                _ = StartScreenshotAsync();
                break;
            case HotkeyAction.ShowOriginal:
                // Reserved for the optional hold-to-show-original shortcut.
                break;
        }
    }

    private void OnScreenStateChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => tray?.UpdateState(services.Screen.IsRunning));
            return;
        }

        tray?.UpdateState(services.Screen.IsRunning);
    }

    private void TopBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        if (e.OriginalSource is DependencyObject source && FindAncestor<ButtonBase>(source) is not null)
        {
            return;
        }

        try
        {
            DragMove();
        }
        catch
        {
            // DragMove can throw if the mouse button is already released.
        }
    }

    private void TrySetWindowIcon()
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Assets", "screenlingog.ico");
            if (File.Exists(path))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri(path, UriKind.Absolute);
                image.EndInit();
                Icon = image;
            }
        }
        catch
        {
            // The window can still run with the default icon.
        }
    }

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source is not null)
        {
            if (source is T result)
            {
                return result;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        allowMinimize = true;
        WindowState = WindowState.Minimized;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (allowClose)
        {
            SaveWindowBounds();
            return;
        }

        if (services.Settings.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            if (!trayHintShown)
            {
                trayHintShown = true;
                services.Toast.Show("ScreenLingoG 已最小化到托盘，可在托盘菜单中退出。", 4);
            }

            return;
        }

        e.Cancel = true;
        _ = RequestExitAsync();
    }

    private async Task RequestExitAsync()
    {
        if (exitInProgress)
        {
            return;
        }

        exitInProgress = true;
        // Closing is currently inside the Closing event. Closing the window again before that
        // event has returned throws InvalidOperationException and left the first click looking
        // ignored. Yield once so the cancelled closing attempt has fully returned first.
        await Task.Yield();
        try
        {
            if (services.Screen.IsRunning)
            {
                await services.Screen.StopAsync();
            }

            SaveWindowBounds();
            services.SaveSettings();
        }
        catch
        {
            // Exit must still complete when a service, disk write, or settings save is in a bad
            // state. The next launch can recover from defaults.
        }

        allowClose = true;
        tray?.Dispose();
        tray = null;
        try
        {
            Close();
        }
        catch
        {
            // The window may already be closing; Shutdown below still completes the exit.
        }

        Application.Current.Shutdown();
    }

    private void SaveWindowBounds()
    {
        if (WindowState == WindowState.Normal)
        {
            services.Settings.WindowWidth = ActualWidth;
            services.Settings.WindowHeight = ActualHeight;
            services.Settings.Normalize();
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        tray?.Dispose();
        tray = null;
        services.Hotkeys.Dispose();
    }
}
