using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ScreenLingoG.App.Services;
using MediaColor = System.Windows.Media.Color;
using MediaBrushes = System.Windows.Media.Brushes;
using MediaFontFamily = System.Windows.Media.FontFamily;

namespace ScreenLingoG.App.Pages;

/// <summary>Small PCL2-style text prompt used for model/glossary renaming and editing.</summary>
public sealed class TextPromptWindow : Window
{
    private readonly TextBox input;

    public TextPromptWindow(string title, string prompt, string initialText)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.Height;
        Width = 440;
        Background = new SolidColorBrush(MediaColor.FromRgb(214, 228, 247));
        FontFamily = new MediaFontFamily("Microsoft YaHei UI, Segoe UI");
        Foreground = new SolidColorBrush(MediaColor.FromRgb(51, 62, 72));

        var root = new StackPanel();
        var titleBar = new Border
        {
            Height = 40,
            Background = new LinearGradientBrush(MediaColor.FromRgb(28, 116, 208), MediaColor.FromRgb(46, 138, 227), 0)
        };
        titleBar.Child = new TextBlock
        {
            Text = title,
            Foreground = MediaBrushes.White,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 0, 0)
        };
        titleBar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left) { try { DragMove(); } catch { } }
        };
        root.Children.Add(titleBar);

        var body = new StackPanel { Margin = new Thickness(14) };
        body.Children.Add(new TextBlock
        {
            Text = prompt,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
            FontSize = 13
        });
        input = new TextBox
        {
            Text = initialText,
            Style = (Style)System.Windows.Application.Current.FindResource("PclTextBox"),
            Margin = new Thickness(0, 0, 0, 12),
            FontSize = 14
        };
        body.Children.Add(input);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button
        {
            Content = "取消",
            Style = (Style)System.Windows.Application.Current.FindResource("PclButton"),
            Margin = new Thickness(0, 0, 8, 0)
        };
        cancel.Click += (_, _) => { Result = null; DialogResult = false; };
        var ok = new Button
        {
            Content = "确定",
            Style = (Style)System.Windows.Application.Current.FindResource("PclPrimaryButton")
        };
        ok.Click += (_, _) => { Result = input.Text; DialogResult = true; };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        body.Children.Add(buttons);
        root.Children.Add(body);
        Content = root;

        Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Result = null;
                e.Handled = true;
                DialogResult = false;
            }
            else if (e.Key == Key.Enter)
            {
                Result = input.Text;
                e.Handled = true;
                DialogResult = true;
            }
        };
    }

    public string? Result { get; private set; }
}

/// <summary>Interactive keyboard shortcut recorder. Global hotkeys are suspended by the caller.</summary>
public sealed class HotkeyRecorderWindow : Window
{
    private readonly TextBlock display;
    private readonly TextBlock hint;

    public HotkeyRecorderWindow(string actionName, string current)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 460;
        Height = 220;
        Background = new SolidColorBrush(MediaColor.FromRgb(214, 228, 247));
        FontFamily = new MediaFontFamily("Microsoft YaHei UI, Segoe UI");
        Foreground = new SolidColorBrush(MediaColor.FromRgb(51, 62, 72));
        Focusable = true;

        var root = new StackPanel();
        var titleBar = new Border
        {
            Height = 40,
            Background = new LinearGradientBrush(MediaColor.FromRgb(28, 116, 208), MediaColor.FromRgb(46, 138, 227), 0)
        };
        titleBar.Child = new TextBlock
        {
            Text = "录制快捷键 · " + actionName,
            Foreground = MediaBrushes.White,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 0, 0)
        };
        root.Children.Add(titleBar);

        var body = new StackPanel { Margin = new Thickness(20, 18, 20, 16) };
        body.Children.Add(new TextBlock
        {
            Text = "请直接按下新的组合键",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        display = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(current) ? "等待按键…" : "当前：" + current,
            FontSize = 24,
            Foreground = new SolidColorBrush(MediaColor.FromRgb(18, 122, 225)),
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 16, 0, 10)
        };
        body.Children.Add(display);
        hint = new TextBlock
        {
            Text = "需要修饰键（Ctrl / Alt / Shift / Win），或使用 F1–F12。按 Esc 取消。",
            FontSize = 12,
            Foreground = new SolidColorBrush(MediaColor.FromRgb(108, 122, 136)),
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center
        };
        body.Children.Add(hint);
        root.Children.Add(body);
        Content = root;

        Loaded += (_, _) =>
        {
            Activate();
            Focus();
        };
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public HotkeyGesture? Result { get; private set; }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            DialogResult = false;
            return;
        }

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (IsModifier(key))
        {
            display.Text = BuildCurrentChord(Keyboard.Modifiers);
            e.Handled = true;
            return;
        }

        HotkeyGesture gesture = HotkeyGesture.FromKeyEvent(e, Keyboard.Modifiers);
        if (gesture.VirtualKey == 0)
        {
            return;
        }

        bool functionKey = key is >= Key.F1 and <= Key.F24;
        if (gesture.Modifiers == 0 && !functionKey)
        {
            hint.Text = "请至少使用一个修饰键（Ctrl / Alt / Shift / Win），或使用 F1–F12。按 Esc 取消。";
            display.Text = gesture.Display;
            e.Handled = true;
            return;
        }

        Result = gesture;
        e.Handled = true;
        DialogResult = true;
    }

    private static bool IsModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    private static string BuildCurrentChord(ModifierKeys modifiers)
    {
        var parts = new List<string>();
        if ((modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");
        return parts.Count == 0 ? "等待按键…" : string.Join("+", parts) + "+…";
    }
}
