using System.Windows;
using System.Windows.Threading;
using ScreenLingoG.App.Services;
using ScreenLingoG.Core;

namespace ScreenLingoG.App;

public partial class App : System.Windows.Application
{
    private AppServices? services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        try
        {
            AppPaths.EnsureDirectories();
            AppSettings settings = SettingsStore.Load();
            services = new AppServices(settings, Dispatcher);
            var window = new MainWindow(services);
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            WriteLog("启动失败", ex);
            MessageBox.Show("ScreenLingoG 启动失败：" + ex.Message, "ScreenLingoG", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteLog("未处理的界面异常", e.Exception);
        try
        {
            services?.Diagnostics.Error(e.Exception.Message);
            MessageBox.Show("发生错误，但应用会继续运行：\n" + e.Exception.Message, "ScreenLingoG", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch
        {
            // If even reporting fails, let the default handling take over.
            return;
        }

        e.Handled = true;
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteLog("未观察到的后台任务异常", e.Exception);
        e.SetObserved();
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            WriteLog("未处理的进程异常", ex);
        }
    }

    private static void WriteLog(string title, Exception exception)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogDirectory);
            string path = Path.Combine(AppPaths.LogDirectory, "error.log");
            File.AppendAllText(path, $"[{DateTimeOffset.Now:O}] {title}\n{exception}\n\n");
        }
        catch
        {
            // Logging must never mask the original error.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            services?.Dispose();
        }
        catch
        {
            // Process exit must not be blocked by a native resource cleanup failure.
        }

        base.OnExit(e);
    }
}
