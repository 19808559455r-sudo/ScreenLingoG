using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using ScreenLingoG.App.Services;
using ScreenLingoG.Core;

namespace ScreenLingoG.App.Pages;

public sealed partial class PageFactory
{
    private FrameworkElement GlossaryPage(GlossaryCategory? categoryFilter, string title)
    {
        var listPanel = new StackPanel();
        var status = Ui.Hint("总计词条：" + services.Glossary.Entries.Count);
        TextBox sourceBox = Ui.TextBox();
        TextBox targetBox = Ui.TextBox();
        sourceBox.Width = 230;
        targetBox.Width = 230;
        TextBox noteBox = Ui.TextBox();
        noteBox.Width = 300;

        ComboBox sourceLanguage = BuildLanguageCombo(services.Settings.SourceLanguages.Cast<Language?>().FirstOrDefault() ?? Language.English);
        ComboBox targetLanguage = BuildLanguageCombo(services.Settings.TargetLanguage);
        ComboBox categoryCombo = Ui.Combo(
            Enum.GetValues<GlossaryCategory>().Select(c => new Choice<GlossaryCategory>(c, CategoryName(c))),
            categoryFilter ?? GlossaryCategory.General,
            null,
            150);
        CheckBox keepOriginal = Ui.CheckBox("保留原文（不翻译该词条）", false, null);
        CheckBox caseSensitive = Ui.CheckBox("区分大小写", false, null);
        CheckBox enabled = Ui.CheckBox("启用", true, null);

        string? editingId = null;
        Button saveButton = Ui.Button("新增词条", (_, _) => { }, primary: true);
        Button cancelEdit = Ui.Button("取消编辑", (_, _) =>
        {
            editingId = null;
            sourceBox.Clear();
            targetBox.Clear();
            noteBox.Clear();
            keepOriginal.IsChecked = false;
            caseSensitive.IsChecked = false;
            enabled.IsChecked = true;
            saveButton.Content = "新增词条";
            status.Text = "已取消编辑。";
        });
        cancelEdit.Visibility = Visibility.Collapsed;

        void RefreshList()
        {
            listPanel.Children.Clear();
            GlossaryEntry[] entries = services.Glossary.Entries
                .Where(e => categoryFilter is null || e.Category == categoryFilter.Value)
                .OrderBy(e => e.Category)
                .ThenBy(e => e.Source, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            status.Text = $"当前分组词条：{entries.Length} · 总词条：{services.Glossary.Entries.Count} · 版本：{services.Glossary.Version}";
            if (entries.Length == 0)
            {
                listPanel.Children.Add(Ui.Hint("这个分组还没有词条。可以在上方添加。"));
                return;
            }

            foreach (GlossaryEntry entry in entries)
            {
                var border = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(249, 252, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(226, 235, 246)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 7)
                };
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var text = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                text.Children.Add(new TextBlock
                {
                    Text = $"{entry.Source}  →  {(entry.KeepOriginal ? "（保留原文）" : string.IsNullOrWhiteSpace(entry.Target) ? "（空）" : entry.Target)}",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(entry.Enabled ? Color.FromRgb(31, 42, 51) : Color.FromRgb(145, 156, 168))
                });
                string languages = $"{(entry.SourceLanguage is null ? "任意" : LanguageCatalog.DisplayName(entry.SourceLanguage.Value))} → {(entry.TargetLanguage is null ? "任意" : LanguageCatalog.DisplayName(entry.TargetLanguage.Value))}";
                text.Children.Add(new TextBlock
                {
                    Text = $"{languages} · {entry.CategoryDisplayName} · {(entry.Enabled ? "已启用" : "已停用")} · {(entry.CaseSensitive ? "区分大小写" : "忽略大小写")}" +
                           (string.IsNullOrWhiteSpace(entry.Note) ? string.Empty : " · " + entry.Note),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(108, 122, 136)),
                    Margin = new Thickness(0, 2, 0, 0)
                });
                row.Children.Add(text);

                var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                GlossaryEntry captured = entry;
                actions.Children.Add(Ui.Button("编辑", (_, _) =>
                {
                    editingId = captured.Id;
                    sourceBox.Text = captured.Source;
                    targetBox.Text = captured.Target;
                    noteBox.Text = captured.Note ?? string.Empty;
                    SelectLanguage(sourceLanguage, captured.SourceLanguage);
                    SelectLanguage(targetLanguage, captured.TargetLanguage);
                    SelectCategory(categoryCombo, captured.Category);
                    keepOriginal.IsChecked = captured.KeepOriginal;
                    caseSensitive.IsChecked = captured.CaseSensitive;
                    enabled.IsChecked = captured.Enabled;
                    saveButton.Content = "保存修改";
                    cancelEdit.Visibility = Visibility.Visible;
                    sourceBox.Focus();
                }, small: true));
                actions.Children.Add(Ui.Button("删除", (_, _) =>
                {
                    if (MessageBox.Show($"删除词条“{captured.Source}”？", "ScreenLingoG", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                    {
                        services.Glossary.Remove(captured.Id);
                        if (editingId == captured.Id)
                        {
                            editingId = null;
                            saveButton.Content = "新增词条";
                            cancelEdit.Visibility = Visibility.Collapsed;
                        }
                    }
                }, danger: true, small: true));
                actions.Children.Add(Ui.Button(captured.Enabled ? "停用" : "启用", (_, _) =>
                {
                    captured.Enabled = !captured.Enabled;
                    services.Glossary.Update(captured);
                }, small: true));
                Grid.SetColumn(actions, 1);
                row.Children.Add(actions);
                border.Child = row;
                listPanel.Children.Add(border);
            }
        }

        saveButton.Click += (_, _) =>
        {
            string source = sourceBox.Text.Trim();
            if (source.Length == 0)
            {
                Ui.ShowError("原文不能为空。");
                return;
            }

            Language? sourceLang = SelectedLanguage(sourceLanguage);
            Language? targetLang = SelectedLanguage(targetLanguage);
            GlossaryCategory category = (categoryCombo.SelectedItem as Choice<GlossaryCategory>)?.Value ?? GlossaryCategory.General;
            bool keep = keepOriginal.IsChecked == true;
            string target = targetBox.Text.Trim();
            if (!keep && target.Length == 0)
            {
                Ui.ShowError("译文不能为空；如果希望保留原文，请勾选“保留原文”。");
                return;
            }

            if (editingId is not null)
            {
                var updated = new GlossaryEntry
                {
                    Id = editingId,
                    Source = source,
                    Target = keep && target.Length == 0 ? source : target,
                    SourceLanguage = sourceLang,
                    TargetLanguage = targetLang,
                    CaseSensitive = caseSensitive.IsChecked == true,
                    KeepOriginal = keep,
                    Category = category,
                    Enabled = enabled.IsChecked == true,
                    Note = string.IsNullOrWhiteSpace(noteBox.Text) ? null : noteBox.Text.Trim()
                };
                services.Glossary.Update(updated);
                editingId = null;
                saveButton.Content = "新增词条";
                cancelEdit.Visibility = Visibility.Collapsed;
            }
            else
            {
                services.Glossary.Add(new GlossaryEntry
                {
                    Source = source,
                    Target = keep && target.Length == 0 ? source : target,
                    SourceLanguage = sourceLang,
                    TargetLanguage = targetLang,
                    CaseSensitive = caseSensitive.IsChecked == true,
                    KeepOriginal = keep,
                    Category = category,
                    Enabled = enabled.IsChecked == true,
                    Note = string.IsNullOrWhiteSpace(noteBox.Text) ? null : noteBox.Text.Trim()
                });
            }

            sourceBox.Clear();
            targetBox.Clear();
            noteBox.Clear();
            keepOriginal.IsChecked = false;
            caseSensitive.IsChecked = false;
            enabled.IsChecked = true;
            RefreshList();
            status.Text = "词条已保存，术语版本已更新；相关翻译缓存会失效。";
        };

        services.Glossary.Changed += (_, _) => System.Windows.Application.Current.Dispatcher.BeginInvoke(RefreshList);
        RefreshList();

        var form = new StackPanel();
        form.Children.Add(Ui.Row("原文", sourceBox, 100));
        form.Children.Add(Ui.Row("译文", targetBox, 100));
        form.Children.Add(Ui.Row("原文语言", sourceLanguage, 100));
        form.Children.Add(Ui.Row("译文语言", targetLanguage, 100));
        form.Children.Add(Ui.Row("分组", categoryCombo, 100));
        form.Children.Add(Ui.Row("备注（可选）", noteBox, 100));
        form.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 8),
            Children = { keepOriginal, caseSensitive, enabled }
        });
        form.Children.Add(Ui.ButtonBar(saveButton, cancelEdit));

        return Ui.VStack(
            Ui.Card(title,
                Ui.Hint("术语表只把当前文本命中的术语送进提示词；“保留原文”词条会用占位符保护，翻译后恢复。术语版本进入自动翻译缓存键，修改后会使相关缓存失效。"),
                listPanel,
                status),
            Ui.Card("添加 / 编辑词条", form,
                Ui.Hint("最长词条优先匹配；可按原文/译文语言、区分大小写、启用/停用、保留原文和分组管理。")),
            Ui.Card("提示",
                Ui.Hint("内置词库面向中文译文。若要翻译成其他语言，请按需添加对应目标语言词条；未指定语言表示任意语言。")));
    }

    private FrameworkElement GlossaryImportExportPage()
    {
        var status = Ui.Hint($"当前共 {services.Glossary.Entries.Count} 条术语，版本 {services.Glossary.Version}。");
        Button importButton = Ui.Button("导入 JSON / CSV…", (_, _) => { }, primary: true);
        Button exportButton = Ui.Button("导出 JSON / CSV…", (_, _) => { });

        importButton.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog
            {
                Title = "导入术语表",
                Filter = "术语表 (*.json;*.csv)|*.json;*.csv|JSON (*.json)|*.json|CSV (*.csv)|*.csv",
                CheckFileExists = true
            };
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                if (Path.GetExtension(dialog.FileName).Equals(".json", StringComparison.OrdinalIgnoreCase))
                {
                    IReadOnlyList<GlossaryEntry> entries = GlossaryStore.ImportJson(File.ReadAllText(dialog.FileName));
                    services.Glossary.Import(entries, replace: false);
                    status.Text = $"已导入 {entries.Count} 条 JSON 词条。";
                }
                else
                {
                    IReadOnlyList<GlossaryEntry> entries = GlossaryStore.ImportCsv(File.ReadAllText(dialog.FileName));
                    services.Glossary.Import(entries, replace: false);
                    status.Text = $"已导入 {entries.Count} 条 CSV 词条。";
                }
            }
            catch (Exception ex)
            {
                status.Text = "导入失败：" + ex.Message;
            }
        };

        exportButton.Click += (_, _) =>
        {
            var dialog = new SaveFileDialog
            {
                Title = "导出术语表",
                Filter = "JSON (*.json)|*.json|CSV (*.csv)|*.csv",
                FileName = "screenlingog-glossary.json"
            };
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            try
            {
                bool csv = Path.GetExtension(dialog.FileName).Equals(".csv", StringComparison.OrdinalIgnoreCase);
                string content = csv
                    ? GlossaryStore.ExportCsv(services.Glossary.Entries)
                    : GlossaryStore.ExportJson(services.Glossary.Entries);
                File.WriteAllText(dialog.FileName, content, Encoding.UTF8);
                status.Text = "已导出到：" + dialog.FileName;
            }
            catch (Exception ex)
            {
                status.Text = "导出失败：" + ex.Message;
            }
        };

        return Ui.VStack(
            Ui.Card("导入导出",
                Ui.ButtonBar(importButton, exportButton),
                status,
                Ui.Hint("导入为合并模式：相同原文+语言组合的已有词条不会被覆盖，但你会看到重复词条不会新增。导出包含全部词条。")),
            Ui.Card("CSV 字段",
                Ui.Hint("source,target,sourceLanguage,targetLanguage,caseSensitive,keepOriginal,category,note,enabled"),
                Ui.Hint("语言使用 zh / en / ja / ru / de / fr，留空表示任意。category 可为 General、Internet、Programming、Game、User。"),
                Ui.Hint("文件只在本机读写，不上传。")),
            Ui.Card("分组类别",
                Ui.Hint("通用 General · 互联网 Internet · 编程 Programming · 游戏 Game · 用户自定义 User")));
    }

    private static ComboBox BuildLanguageCombo(Language? initial)
    {
        var choices = new List<Choice<Language?>> { new(null, "任意语言") };
        choices.AddRange(LanguageCatalog.All.Select(l => new Choice<Language?>(l, LanguageCatalog.DisplayName(l))));
        var combo = new ComboBox
        {
            ItemsSource = choices,
            Style = (Style)System.Windows.Application.Current.FindResource("PclComboBox"),
            Width = 160,
            HorizontalAlignment = HorizontalAlignment.Left,
            SelectedItem = choices.FirstOrDefault(c => c.Value == initial) ?? choices[0]
        };
        return combo;
    }

    private static Language? SelectedLanguage(ComboBox combo) =>
        (combo.SelectedItem as Choice<Language?>)?.Value;

    private static void SelectLanguage(ComboBox combo, Language? language)
    {
        combo.SelectedItem = combo.Items.OfType<Choice<Language?>>().FirstOrDefault(c => c.Value == language)
                            ?? combo.Items.OfType<Choice<Language?>>().FirstOrDefault();
    }

    private static void SelectCategory(ComboBox combo, GlossaryCategory category)
    {
        combo.SelectedItem = combo.Items.OfType<Choice<GlossaryCategory>>().FirstOrDefault(c => c.Value == category)
                            ?? combo.Items.OfType<Choice<GlossaryCategory>>().FirstOrDefault();
    }

    private static string CategoryName(GlossaryCategory category) => category switch
    {
        GlossaryCategory.General => "通用",
        GlossaryCategory.Internet => "互联网",
        GlossaryCategory.Programming => "编程",
        GlossaryCategory.Game => "游戏",
        GlossaryCategory.User => "用户自定义",
        _ => category.ToString()
    };
}
