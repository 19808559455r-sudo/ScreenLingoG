using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ScreenLingoG.App.Services;
using ScreenLingoG.Core;

namespace ScreenLingoG.App.Pages;

public sealed partial class PageFactory
{
    private FrameworkElement InputQuickPage()
    {
        var target = Ui.Combo(
            LanguageCatalog.All.Where(l => l != Language.Chinese).Select(l => new Choice<Language>(l, LanguageCatalog.DisplayName(l))),
            services.Settings.InputTargetLanguage,
            value =>
            {
                services.Settings.InputTargetLanguage = value;
                services.SaveSettings();
            },
            190);

        var delayValue = new TextBlock
        {
            Text = $"{services.Settings.InputAutoTranslateDelayMs} ms",
            Style = (Style)System.Windows.Application.Current.FindResource("PclHint")
        };
        Slider delay = Ui.Slider(200, 2000, services.Settings.InputAutoTranslateDelayMs, 50, value => delayValue.Text = $"{(int)value} ms");

        Button open = Ui.Button("打开输入转化窗口", async (_, _) => await services.Input.OpenAsync(), primary: true);
        open.MinWidth = 190;
        open.MinHeight = 42;

        Button apply = Ui.Button("应用", (_, _) =>
        {
            services.Settings.InputAutoTranslateDelayMs = (int)Math.Round(delay.Value);
            services.Settings.Normalize();
            services.SaveSettings();
            services.Toast.Show("输入转化设置已应用。", 2);
        });

        ModelDefinition? model = services.ResolveInputModel();
        return Ui.VStack(
            Ui.Card("快速输入",
                open,
                Ui.Hint("先点击目标输入框，再按快捷键打开弹窗；窗口上半部分输入中文，下半部分显示译文。"),
                Ui.Hint("按 Enter 填入，不会自动发送；Shift+Enter 换行；Esc 取消。填入失败时译文会进入剪贴板并提示手动粘贴。"),
                Ui.Hint($"快捷键：{services.Settings.Hotkeys.InputConvert} · 当前模型：{model?.Name ?? "未选择"}")),
            Ui.Card("翻译",
                Ui.Row("译文语言", target),
                Ui.Row("停顿翻译延迟", Ui.VStack(delay, delayValue)),
                apply,
                Ui.Hint("输入停顿后自动翻译；手动“翻译”按钮可立即触发。翻译结果可编辑后再填入。")),
            Ui.Card("远程输入",
                Ui.Hint("远程输入依赖公司电脑的系统输入法和远程软件的键盘/剪贴板同步。输入弹窗提供“从剪贴板粘贴”按钮，作为远程输入法不可用时的备用路径。"),
                Ui.Hint("弹窗完全不透明、高对比度，作为普通置顶窗口，远程整桌面模式可见。")));
    }

    private FrameworkElement InputFillPage()
    {
        var fill = services.Settings.Fill;
        StackPanel stack = new();
        stack.Children.Add(Ui.CheckBox("尝试 UI Automation 设置值（优先）", fill.UseUiAutomation, value => { fill.UseUiAutomation = value; services.SaveSettings(); }));
        stack.Children.Add(Ui.CheckBox("尝试剪贴板 + Ctrl+V", fill.UseClipboardPaste, value => { fill.UseClipboardPaste = value; services.SaveSettings(); }));
        stack.Children.Add(Ui.CheckBox("尝试 Unicode SendInput", fill.UseUnicodeSendInput, value => { fill.UseUnicodeSendInput = value; services.SaveSettings(); }));
        stack.Children.Add(Ui.CheckBox("成功填入后尽量恢复剪贴板", fill.RestoreClipboard, value => { fill.RestoreClipboard = value; services.SaveSettings(); }));

        var clipboardStatus = Ui.Hint("剪贴板测试尚未运行。");
        Button copyTest = Ui.Button("复制测试文本到剪贴板", (_, _) =>
        {
            string text = "ScreenLingoG 剪贴板测试 " + DateTime.Now.ToString("HH:mm:ss");
            clipboardStatus.Text = ClipboardService.TrySetText(text, out string? error)
                ? $"已写入：{text}"
                : "写入失败：" + error;
        });
        Button readTest = Ui.Button("读取剪贴板", (_, _) =>
        {
            string text = ClipboardService.GetTextOrEmpty();
            clipboardStatus.Text = string.IsNullOrEmpty(text)
                ? "剪贴板中没有文本。"
                : "剪贴板内容：" + (text.Length > 300 ? text[..300] + "…" : text);
        });

        return Ui.VStack(
            Ui.Card("填入方式",
                Ui.Hint("按以下顺序尝试：UI Automation → 剪贴板 + Ctrl+V → Unicode SendInput。全部失败时保留弹窗并把译文复制到剪贴板，弹出明显提示。"),
                stack,
                Ui.Hint("本软件不注入 DLL、不挂钩子、不读取游戏内存；必须由你按 Enter 或点击“填入”。不会自动发送聊天消息。")),
            Ui.Card("权限与回退",
                Ui.Hint("如果目标窗口以管理员身份运行，需要以相同权限启动 ScreenLingoG，否则系统会阻止输入。"),
                Ui.Hint("SendInput 路径会把换行替换为空格，避免被游戏聊天框当作发送键。"),
                Ui.Hint("部分游戏/反作弊可能限制模拟输入；失败时仍可通过剪贴板手动粘贴，或使用文本框历史/复制按钮。")),
            Ui.Card("远程剪贴板测试",
                copyTest,
                readTest,
                clipboardStatus,
                Ui.Hint("远程工具如果同步剪贴板，可以在家里复制中文，远程到公司电脑后在输入弹窗中点击“从剪贴板粘贴”。")));
    }

    private FrameworkElement InputHistoryPage()
    {
        var list = new StackPanel();
        void Refresh()
        {
            list.Children.Clear();
            IReadOnlyList<InputHistoryEntry> entries = services.History.InputHistory;
            if (entries.Count == 0)
            {
                list.Children.Add(Ui.Hint("暂无输入转化历史。"));
                return;
            }

            foreach (InputHistoryEntry entry in entries.Take(200))
            {
                var border = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(249, 252, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(226, 235, 246)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(10, 8, 10, 8),
                    Margin = new Thickness(0, 0, 0, 8)
                };
                var inner = new StackPanel();
                inner.Children.Add(new TextBlock
                {
                    Text = $"{Ui.FormatTime(entry.Timestamp)} · {LanguageCatalog.DisplayName(entry.TargetLanguage)}" + (entry.Filled ? " · 已填入" : " · 未填入"),
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(108, 122, 136))
                });
                inner.Children.Add(new TextBlock
                {
                    Text = entry.SourceText,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(108, 122, 136)),
                    Margin = new Thickness(0, 2, 0, 2)
                });
                inner.Children.Add(new TextBlock
                {
                    Text = entry.TranslatedText,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(31, 42, 51))
                });
                border.Child = inner;
                list.Children.Add(border);
            }
        }

        services.History.Changed += (_, _) => System.Windows.Application.Current.Dispatcher.BeginInvoke(Refresh);
        Refresh();

        Button clear = Ui.Button("清空输入历史", (_, _) =>
        {
            services.History.ClearInputHistory();
            services.Toast.Show("输入历史已清空。", 2);
        }, danger: true);

        return Ui.VStack(
            Ui.Card("输入转化历史", list, clear),
            Ui.Card("隐私",
                Ui.Hint("历史只保存在本机；可在“启动与托盘”关闭保存历史，或在这里清空。" +
                        (services.Settings.SaveHistory ? string.Empty : " 当前“保存历史”已关闭。"))));
    }
}
