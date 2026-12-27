using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenLingoG.App.Interop;
using ScreenLingoG.Core;
using Language = ScreenLingoG.Core.Language;
using MediaColor = System.Windows.Media.Color;
using MediaBrushes = System.Windows.Media.Brushes;
using MediaFontFamily = System.Windows.Media.FontFamily;

namespace ScreenLingoG.App.Services;

public sealed record InputFillOutcome(bool Success, string? Message);

public interface IInputConversionHost
{
    Task<string> TranslateInputAsync(string text, Language targetLanguage, CancellationToken cancellationToken);

    Task<InputFillOutcome> FillInputAsync(string text, Language targetLanguage);

    void OnInputTargetLanguageChanged(Language targetLanguage);
}

/// <summary>
/// Opaque, high-contrast input conversion popup. Top half is Chinese input, bottom half is the
/// editable translation. Enter fills the target input box and never sends the message.
/// </summary>
public sealed class InputWindow : Window
{
    private sealed record LanguageOption(Language Language, string Name)
    {
        public override string ToString() => Name;
    }

    private readonly IInputConversionHost host;
    private readonly IntPtr inputKeyboardLayout;
    private readonly TextBox inputBox;
    private readonly TextBox translationBox;
    private readonly TextBlock statusText;
    private readonly TextBlock targetLabel;
    private readonly ComboBox targetCombo;
    private readonly DispatcherTimer debounceTimer;
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? translationCts;
    private int generation;
    private string? lastRequestedSource;
    private Language lastRequestedTarget;
    private bool suppressed;
    private bool filling;
    private bool translationEdited;
    private bool updatingTranslation;

    public InputWindow(
        IInputConversionHost host,
        AppSettings settings,
        Language initialTarget,
        string? modelName,
        IntPtr inputKeyboardLayout)
    {
        this.host = host;
        this.inputKeyboardLayout = inputKeyboardLayout;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = true;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Width = Math.Min(680, SystemParameters.PrimaryScreenWidth * 0.9);
        Height = Math.Min(650, SystemParameters.PrimaryScreenHeight * 0.9);
        Background = new SolidColorBrush(MediaColor.FromRgb(214, 228, 247));
        Foreground = new SolidColorBrush(MediaColor.FromRgb(31, 42, 51));
        FontFamily = new MediaFontFamily("Microsoft YaHei UI, Segoe UI");

        var root = new DockPanel { LastChildFill = true };

        // PCL2-style title bar.
        var titleBar = new Border
        {
            Height = 42,
            Background = new LinearGradientBrush(MediaColor.FromRgb(28, 116, 208), MediaColor.FromRgb(46, 138, 227), 0),
            Padding = new Thickness(14, 0, 8, 0)
        };
        var titleGrid = new Grid();
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleBar.Child = titleGrid;
        titleGrid.Children.Add(new TextBlock
        {
            Text = "SLG   输入转化",
            Foreground = MediaBrushes.White,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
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
        titleBar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                try { DragMove(); } catch { /* window is closing */ }
            }
        };
        DockPanel.SetDock(titleBar, Dock.Top);
        root.Children.Add(titleBar);

        // Main form.
        var body = new Grid { Margin = new Thickness(14, 12, 14, 12) };
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // input label
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // input
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // hint/status
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // translation label
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // translation
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // buttons
        root.Children.Add(body);

        var inputHeader = new Grid { Margin = new Thickness(2, 0, 2, 6) };
        inputHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inputHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        inputHeader.Children.Add(new TextBlock
        {
            Text = "中文输入",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        var targetPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        targetPanel.Children.Add(new TextBlock
        {
            Text = "译文语言",
            FontSize = 12,
            Foreground = new SolidColorBrush(MediaColor.FromRgb(93, 110, 128)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0)
        });
        targetCombo = new ComboBox
        {
            Width = 120,
            ItemsSource = LanguageCatalog.All.Where(l => l != ScreenLingoG.Core.Language.Chinese).Select(l => new LanguageOption(l, LanguageCatalog.DisplayName(l))).ToArray()
        };
        targetCombo.SelectionChanged += OnTargetLanguageChanged;
        targetPanel.Children.Add(targetCombo);
        Grid.SetColumn(targetPanel, 1);
        inputHeader.Children.Add(targetPanel);
        Grid.SetRow(inputHeader, 0);
        body.Children.Add(inputHeader);

        inputBox = new TextBox
        {
            AcceptsReturn = true,
            AcceptsTab = false,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            FontSize = 16,
            Padding = new Thickness(8, 6, 8, 6),
            Background = MediaBrushes.White,
            BorderBrush = new SolidColorBrush(MediaColor.FromRgb(163, 194, 230)),
            BorderThickness = new Thickness(1),
            SpellCheck = { IsEnabled = false }
        };
        inputBox.TextChanged += OnInputTextChanged;
        Grid.SetRow(inputBox, 1);
        body.Children.Add(inputBox);

        statusText = new TextBlock
        {
            Text = "停顿后自动翻译 · Enter 填入目标输入框（不会自动发送）· Shift+Enter 换行 · Esc 取消",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(MediaColor.FromRgb(93, 110, 128)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 6, 2, 6)
        };
        Grid.SetRow(statusText, 2);
        body.Children.Add(statusText);

        var translationHeader = new Grid { Margin = new Thickness(2, 0, 2, 6) };
        translationHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        translationHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        targetLabel = new TextBlock
        {
            Text = "译文（可编辑）",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        translationHeader.Children.Add(targetLabel);
        translationHeader.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(modelName) ? "模型：未选择" : "模型：" + modelName,
            FontSize = 11,
            Foreground = new SolidColorBrush(MediaColor.FromRgb(120, 135, 150)),
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn((UIElement)translationHeader.Children[1], 1);
        Grid.SetRow(translationHeader, 3);
        body.Children.Add(translationHeader);

        translationBox = new TextBox
        {
            AcceptsReturn = true,
            AcceptsTab = false,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            FontSize = 16,
            Padding = new Thickness(8, 6, 8, 6),
            Background = MediaBrushes.White,
            BorderBrush = new SolidColorBrush(MediaColor.FromRgb(163, 194, 230)),
            BorderThickness = new Thickness(1),
            SpellCheck = { IsEnabled = false }
        };
        translationBox.TextChanged += (_, _) =>
        {
            if (!updatingTranslation)
            {
                translationEdited = true;
            }
        };
        Grid.SetRow(translationBox, 4);
        body.Children.Add(translationBox);

        var buttons = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 10, 0, 0)
        };
        buttons.Children.Add(MakeButton("翻译", (_, _) => _ = ManualTranslateAsync()));
        buttons.Children.Add(MakePrimaryButton("填入 (Enter)", (_, _) => _ = FillAsync()));
        buttons.Children.Add(MakeButton("复制", (_, _) => CopyTranslation()));
        buttons.Children.Add(MakeButton("从剪贴板粘贴", (_, _) => PasteFromClipboard()));
        buttons.Children.Add(MakeButton("清空", (_, _) => ClearAll()));
        Grid.SetRow(buttons, 5);
        body.Children.Add(buttons);

        Content = root;
        debounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(Math.Clamp(settings.InputAutoTranslateDelayMs, 150, 5000))
        };
        debounceTimer.Tick += (_, _) =>
        {
            debounceTimer.Stop();
            _ = TranslateAsync(manual: false);
        };

        suppressed = true;
        targetCombo.SelectedItem = targetCombo.Items.OfType<LanguageOption>().FirstOrDefault(o => o.Language == initialTarget)
                                    ?? targetCombo.Items.OfType<LanguageOption>().First();
        suppressed = false;
        UpdateTargetLabel();

        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += (_, _) =>
        {
            ApplyInputLanguage();
            inputBox.Focus();
            inputBox.CaretIndex = inputBox.Text.Length;
            Dispatcher.BeginInvoke(new Action(ActivateForTyping), DispatcherPriority.Input);
        };
        Closed += (_, _) =>
        {
            debounceTimer.Stop();
            try
            {
                translationCts?.Cancel();
                lifetime.Cancel();
            }
            catch
            {
                // Closing while a translation is in flight is normal.
            }
        };
    }

    public Language TargetLanguage =>
        targetCombo.SelectedItem is LanguageOption option ? option.Language : ScreenLingoG.Core.Language.English;

    public string CurrentInputText => inputBox.Text;

    public string CurrentTranslation => translationBox.Text;

    public void Reactivate()
    {
        if (!IsVisible)
        {
            Show();
        }

        ActivateForTyping();
    }

    private void ActivateForTyping()
    {
        if (!IsVisible)
        {
            return;
        }

        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            IntPtr foreground = NativeMethods.GetForegroundWindow();
            uint currentThread = NativeMethods.GetCurrentThreadId();
            uint foregroundThread = 0;
            if (foreground != IntPtr.Zero)
            {
                foregroundThread = NativeMethods.GetWindowThreadProcessId(foreground, out _);
            }

            bool attached = foregroundThread != 0 && foregroundThread != currentThread &&
                            NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);
            try
            {
                _ = NativeMethods.SetForegroundWindow(hwnd);
            }
            finally
            {
                if (attached)
                {
                    _ = NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
                }
            }

            Activate();
            ApplyInputLanguage();
            inputBox.Focus();
            Keyboard.Focus(inputBox);
            inputBox.CaretIndex = inputBox.Text.Length;
        }
        catch
        {
            // Focus is best-effort; the window is already shown and clickable.
        }
    }

    private void ApplyInputLanguage()
    {
        if (inputKeyboardLayout == IntPtr.Zero)
        {
            return;
        }

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            // WM_INPUTLANGCHANGEREQUEST switches the input method of this popup only; it does
            // not alter the target application or the main ScreenLingoG window. Using the target's
            // HKL avoids opening the popup with a different IME than the user was typing with.
            _ = NativeMethods.PostMessage(
                hwnd,
                NativeMethods.WM_INPUTLANGCHANGEREQUEST,
                IntPtr.Zero,
                inputKeyboardLayout);
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
            return;
        }

        if (e.Key == Key.ImeProcessed)
        {
            // Enter while an IME candidate window is open belongs to the IME, not to fill.
            return;
        }

        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            _ = FillAsync();
        }
    }

    private void OnInputTextChanged(object sender, TextChangedEventArgs e)
    {
        if (suppressed)
        {
            return;
        }

        translationEdited = false;
        debounceTimer.Stop();
        if (string.IsNullOrWhiteSpace(inputBox.Text))
        {
            CancelTranslation();
            SetTranslation(string.Empty);
            statusText.Text = "等待输入中文。";
            return;
        }

        statusText.Text = "停顿后自动翻译…";
        debounceTimer.Start();
    }

    private void OnTargetLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (suppressed)
        {
            return;
        }

        debounceTimer.Stop();
        CancelTranslation();
        UpdateTargetLabel();
        host.OnInputTargetLanguageChanged(TargetLanguage);
        translationEdited = false;
        if (!string.IsNullOrWhiteSpace(inputBox.Text))
        {
            _ = TranslateAsync(manual: true);
        }
    }

    private Task ManualTranslateAsync()
    {
        debounceTimer.Stop();
        return TranslateAsync(manual: true);
    }

    private void UpdateTargetLabel()
    {
        targetLabel.Text = $"译文（可编辑）· {LanguageCatalog.DisplayName(TargetLanguage)}";
    }

    private async Task TranslateAsync(bool manual)
    {
        string source = inputBox.Text.Trim();
        if (source.Length == 0)
        {
            SetTranslation(string.Empty);
            statusText.Text = "等待输入中文。";
            return;
        }

        Language target = TargetLanguage;
        if (!manual && !translationEdited && source == lastRequestedSource && target == lastRequestedTarget &&
            !string.IsNullOrWhiteSpace(translationBox.Text))
        {
            statusText.Text = "译文已是最新。";
            return;
        }

        CancelTranslation();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        translationCts = cts;
        int myGeneration = ++generation;
        lastRequestedSource = source;
        lastRequestedTarget = target;
        statusText.Text = "翻译中…";

        try
        {
            string translated = await host.TranslateInputAsync(source, target, cts.Token);
            if (cts.Token.IsCancellationRequested || myGeneration != generation)
            {
                return;
            }

            SetTranslation(translated);
            statusText.Text = "翻译完成 · Enter 填入，不会自动发送。";
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer input or target language.
        }
        catch (Exception ex)
        {
            if (myGeneration == generation)
            {
                statusText.Text = "翻译失败：" + ex.Message;
            }
        }
    }

    private async Task FillAsync()
    {
        if (filling)
        {
            return;
        }

        filling = true;
        try
        {
            debounceTimer.Stop();
            if (string.IsNullOrWhiteSpace(translationBox.Text))
            {
                await TranslateAsync(manual: true);
            }

            string translation = translationBox.Text;
            if (string.IsNullOrWhiteSpace(translation))
            {
                statusText.Text = "还没有可用译文，请检查上方模型或输入文字。";
                return;
            }

            statusText.Text = "正在填入目标输入框…";
            InputFillOutcome outcome = await host.FillInputAsync(translation, TargetLanguage);
            if (outcome.Success)
            {
                Close();
                return;
            }

            Activate();
            inputBox.Focus();
            statusText.Text = string.IsNullOrWhiteSpace(outcome.Message)
                ? "填入失败。译文已复制到剪贴板，可手动粘贴或重试。"
                : outcome.Message + " 译文已复制到剪贴板，可手动粘贴或重试。";
        }
        catch (Exception ex)
        {
            statusText.Text = "填入失败：" + ex.Message;
        }
        finally
        {
            filling = false;
        }
    }

    private void CopyTranslation()
    {
        string text = translationBox.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            statusText.Text = "没有可复制的译文。";
            return;
        }

        if (ClipboardService.TrySetText(text, out string? error))
        {
            statusText.Text = "译文已复制。";
        }
        else
        {
            statusText.Text = "复制失败：" + error;
        }
    }

    private async void PasteFromClipboard()
    {
        string clip = ClipboardService.GetTextOrEmpty();
        if (string.IsNullOrWhiteSpace(clip))
        {
            statusText.Text = "剪贴板中没有文本。";
            return;
        }

        int caret = Math.Clamp(inputBox.CaretIndex, 0, inputBox.Text.Length);
        string current = inputBox.Text;
        suppressed = true;
        inputBox.Text = current.Insert(caret, clip);
        inputBox.CaretIndex = caret + clip.Length;
        suppressed = false;
        inputBox.Focus();
        debounceTimer.Stop();
        statusText.Text = "已从剪贴板粘贴，正在翻译…";
        await TranslateAsync(manual: true);
    }

    private void ClearAll()
    {
        CancelTranslation();
        suppressed = true;
        inputBox.Clear();
        translationBox.Clear();
        suppressed = false;
        statusText.Text = "已清空。";
        inputBox.Focus();
    }

    private void SetTranslation(string text)
    {
        suppressed = true;
        updatingTranslation = true;
        translationBox.Text = text;
        updatingTranslation = false;
        suppressed = false;
    }

    private void CancelTranslation()
    {
        generation++;
        try
        {
            translationCts?.Cancel();
        }
        catch
        {
            // Ignore cancellation races.
        }

        translationCts?.Dispose();
        translationCts = null;
    }

    private static Button MakeButton(string text, RoutedEventHandler handler)
    {
        var button = new Button
        {
            Content = text,
            Height = 32,
            Padding = new Thickness(14, 0, 14, 0),
            Margin = new Thickness(0, 0, 8, 0),
            Background = MediaBrushes.White,
            BorderBrush = new SolidColorBrush(MediaColor.FromRgb(163, 194, 230)),
            Foreground = new SolidColorBrush(MediaColor.FromRgb(31, 42, 51)),
            Cursor = Cursors.Hand
        };
        button.Click += handler;
        return button;
    }

    private static Button MakePrimaryButton(string text, RoutedEventHandler handler)
    {
        var button = MakeButton(text, handler);
        button.Background = new SolidColorBrush(MediaColor.FromRgb(18, 122, 225));
        button.Foreground = MediaBrushes.White;
        button.BorderBrush = new SolidColorBrush(MediaColor.FromRgb(18, 122, 225));
        button.FontWeight = FontWeights.SemiBold;
        return button;
    }
}
