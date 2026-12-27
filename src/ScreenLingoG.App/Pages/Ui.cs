using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ScreenLingoG.App.Pages;

internal sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

internal static class Ui
{
    private static Style Style(string key) => (Style)System.Windows.Application.Current.FindResource(key);

    public static Border Card(string title, params UIElement[] children)
    {
        var border = new Border { Style = Style("PclCard") };
        var stack = new StackPanel();
        if (!string.IsNullOrWhiteSpace(title))
        {
            stack.Children.Add(new TextBlock { Text = title, Style = Style("PclCardTitle") });
        }

        foreach (UIElement child in children)
        {
            stack.Children.Add(child);
        }

        border.Child = stack;
        return border;
    }

    public static TextBlock Label(string text) => new()
    {
        Text = text,
        Style = Style("PclLabel")
    };

    public static TextBlock Hint(string text) => new()
    {
        Text = text,
        Style = Style("PclHint"),
        Margin = new Thickness(0, 2, 0, 6)
    };

    public static TextBlock StatusText(string text) => new()
    {
        Text = text,
        Foreground = new SolidColorBrush(Color.FromRgb(18, 122, 225)),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 4, 0, 6),
        FontSize = 13
    };

    public static TextBlock Value(string text) => new()
    {
        Text = text,
        Style = Style("PclLabel"),
        TextWrapping = TextWrapping.Wrap
    };

    public static FrameworkElement Gap(double height = 8) => new Border { Height = height, Background = Brushes.Transparent };

    public static Border Separator() => new()
    {
        Height = 1,
        Background = new SolidColorBrush(Color.FromRgb(231, 238, 247)),
        Margin = new Thickness(0, 6, 0, 10)
    };

    public static StackPanel VStack(params UIElement[] children)
    {
        var stack = new StackPanel();
        foreach (UIElement child in children)
        {
            stack.Children.Add(child);
        }

        return stack;
    }

    public static WrapPanel ButtonBar(params UIElement[] children)
    {
        var panel = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 6, 0, 2)
        };
        foreach (UIElement child in children)
        {
            panel.Children.Add(child);
        }

        return panel;
    }

    public static Grid Row(string label, UIElement content, double labelWidth = 150)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 9) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var labelText = Label(label);
        labelText.VerticalAlignment = VerticalAlignment.Top;
        labelText.Margin = new Thickness(0, 6, 12, 0);
        grid.Children.Add(labelText);
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);
        return grid;
    }

    public static Button Button(string text, RoutedEventHandler click, bool primary = false, bool danger = false, bool small = false)
    {
        var button = new Button
        {
            Content = text,
            Style = Style(primary ? "PclPrimaryButton" : danger ? "PclDangerButton" : "PclButton")
        };
        if (small)
        {
            button.Padding = new Thickness(9, 3, 9, 3);
            button.MinHeight = 27;
            button.FontSize = 12.5;
        }

        button.Click += click;
        return button;
    }

    public static CheckBox CheckBox(string text, bool isChecked, Action<bool>? changed)
    {
        var box = new CheckBox
        {
            Content = text,
            IsChecked = isChecked,
            Style = Style("PclCheckBox")
        };
        if (changed is not null)
        {
            box.Checked += (_, _) => changed(true);
            box.Unchecked += (_, _) => changed(false);
        }

        return box;
    }

    public static TextBox TextBox(string text = "", bool multiline = false, double minHeight = 32, double fontSize = 13.5)
    {
        var box = new TextBox
        {
            Text = text,
            Style = Style("PclTextBox"),
            FontSize = fontSize,
            MinHeight = minHeight
        };
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.VerticalContentAlignment = VerticalAlignment.Top;
            box.Padding = new Thickness(8, 6, 8, 6);
            box.SpellCheck.IsEnabled = false;
        }

        return box;
    }

    public static ComboBox Combo<T>(IEnumerable<Choice<T>> choices, T? selected, Action<T>? changed, double width = 230)
    {
        var items = choices.ToArray();
        var combo = new ComboBox
        {
            ItemsSource = items,
            Width = width,
            Style = Style("PclComboBox"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        Choice<T>? chosen = items.FirstOrDefault(i => EqualityComparer<T>.Default.Equals(i.Value, selected));
        combo.SelectedItem = chosen ?? items.FirstOrDefault();
        if (changed is not null)
        {
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is Choice<T> choice)
                {
                    changed(choice.Value);
                }
            };
        }

        return combo;
    }

    public static Slider Slider(double min, double max, double value, double tick, Action<double>? changed, double width = 260)
    {
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(value, min, max),
            TickFrequency = tick,
            IsSnapToTickEnabled = false,
            Width = width,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 4)
        };
        if (changed is not null)
        {
            slider.ValueChanged += (_, e) => changed(e.NewValue);
        }

        return slider;
    }

    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return value >= 100 || unit == 0 ? $"{value:0} {units[unit]}" : $"{value:0.0} {units[unit]}";
    }

    public static string FormatTime(DateTimeOffset time) => time.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.CurrentCulture);

    public static void ShowError(string message)
    {
        MessageBox.Show(message, "ScreenLingoG", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
