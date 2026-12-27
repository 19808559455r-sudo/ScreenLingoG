using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenLingoG.App.Interop;
using MediaColor = System.Windows.Media.Color;
using MediaBrushes = System.Windows.Media.Brushes;
using MediaFontFamily = System.Windows.Media.FontFamily;

namespace ScreenLingoG.App.Services;

/// <summary>Small opaque notification used when text was copied but could not be inserted.</summary>
public sealed class ToastWindow : Window
{
    private readonly DispatcherTimer timer;

    public ToastWindow(string message, int seconds)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = MediaBrushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var text = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(MediaColor.FromRgb(31, 42, 51)),
            FontSize = 14,
            FontFamily = new MediaFontFamily("Microsoft YaHei UI, Segoe UI"),
            MaxWidth = 340
        };
        var border = new Border
        {
            Background = new SolidColorBrush(MediaColor.FromRgb(253, 254, 255)),
            BorderBrush = new SolidColorBrush(MediaColor.FromRgb(46, 126, 210)),
            BorderThickness = new Thickness(4, 1, 1, 1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(14, 10, 14, 10),
            Child = text
        };
        Content = border;

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            long style = (long)NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE);
            style |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
            _ = NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(style));
        };

        Loaded += (_, _) =>
        {
            Left = Math.Max(12, SystemParameters.PrimaryScreenWidth - ActualWidth - 28);
            Top = Math.Max(12, SystemParameters.PrimaryScreenHeight - ActualHeight - 72);
        };

        MouseLeftButtonDown += (_, _) => Close();
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Clamp(seconds, 2, 30)) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Close();
        };
        timer.Start();
        Closed += (_, _) => timer.Stop();
    }
}

public sealed class ToastService
{
    private ToastWindow? active;

    public void Show(string message, int seconds = 5)
    {
        void Action()
        {
            try
            {
                active?.Close();
                var toast = new ToastWindow(message, seconds);
                active = toast;
                toast.Closed += (_, _) =>
                {
                    if (ReferenceEquals(active, toast))
                    {
                        active = null;
                    }
                };
                toast.Show();
            }
            catch
            {
                // A toast failing to show must not break the translation flow.
            }
        }

        Dispatcher? dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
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
}
