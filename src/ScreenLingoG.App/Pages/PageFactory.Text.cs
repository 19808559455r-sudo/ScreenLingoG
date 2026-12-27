using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenLingoG.App.Services;
using ScreenLingoG.Core;

namespace ScreenLingoG.App.Pages;

public sealed partial class PageFactory
{
    private FrameworkElement ManualTranslationPage()
    {
        Language initialSource = services.Settings.SourceLanguages.FirstOrDefault(l => l != services.Settings.TargetLanguage);
        if (initialSource == default && services.Settings.TargetLanguage == Language.Chinese)
        {
            initialSource = Language.English;
        }

        if (initialSource == services.Settings.TargetLanguage)
        {
            initialSource = LanguageCatalog.All.First(l => l != services.Settings.TargetLanguage);
        }

        ComboBox source = Ui.Combo(
            LanguageCatalog.All.Select(l => new Choice<Language>(l, LanguageCatalog.DisplayName(l))),
            initialSource,
            null,
            170);
        ComboBox target = Ui.Combo(
            LanguageCatalog.All.Select(l => new Choice<Language>(l, LanguageCatalog.DisplayName(l))),
            services.Settings.TargetLanguage,
            null,
            170);

        var modelCombo = new ComboBox
        {
            Style = (Style)System.Windows.Application.Current.FindResource("PclComboBox"),
            Width = 390,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        void RefreshModels()
        {
            string? selectedId = (modelCombo.SelectedItem as Choice<string>)?.Value;
            ModelDefinition[] models = services.Models.Models.ToArray();
            Choice<string>[] choices = models.Length == 0
                ? [new Choice<string>(string.Empty, "（尚未导入模型）")]
                : models.Select(m => new Choice<string>(m.Id, $"{m.Name} · {m.Quantization} · {Ui.FormatBytes(m.SizeBytes)}")).ToArray();
            modelCombo.ItemsSource = choices;
            string? wanted = selectedId ?? services.ResolveScreenModel()?.Id;
            modelCombo.SelectedItem = choices.FirstOrDefault(c => c.Value == wanted) ?? choices.FirstOrDefault();
        }

        RefreshModels();
        services.Models.Changed += (_, _) => System.Windows.Application.Current.Dispatcher.BeginInvoke(RefreshModels);

        TextBox input = Ui.TextBox(minHeight: 135, fontSize: 14, multiline: true);
        TextBox output = Ui.TextBox(minHeight: 135, fontSize: 14, multiline: true);
        var metrics = Ui.Hint("耗时、首字延迟、tokens/s 会显示在这里。");
        var status = Ui.Hint($"输入文本后停顿约 {Math.Clamp(services.Settings.InputAutoTranslateDelayMs, 150, 5000) / 1000.0:0.0} 秒自动翻译，也可点击“翻译”或按 Ctrl+Enter。此页也用于测试新导入模型。");

        CancellationTokenSource? cts = null;
        int translationSequence = 0;
        async Task TranslateAsync()
        {
            string text = input.Text.Trim();
            if (text.Length == 0)
            {
                status.Text = "请输入要翻译的文本。";
                return;
            }

            if (source.SelectedItem is not Choice<Language> sourceChoice || target.SelectedItem is not Choice<Language> targetChoice)
            {
                return;
            }

            if (sourceChoice.Value == targetChoice.Value)
            {
                status.Text = "原文语言与译文语言不能相同。请在“屏幕翻译 → 语言与过滤”中配置自动翻译语言。";
                return;
            }

            string modelId = (modelCombo.SelectedItem as Choice<string>)?.Value ?? string.Empty;
            ModelDefinition? model = services.Models.Resolve(modelId);
            if (model is null)
            {
                status.Text = "尚未选择模型。请先在“模型 → 已安装”导入 GGUF 模型。";
                return;
            }

            cts?.Cancel();
            cts?.Dispose();
            cts = new CancellationTokenSource();
            int sequence = ++translationSequence;
            status.Text = "翻译中…";
            metrics.Text = "正在加载/运行模型…";
            try
            {
                TranslationResponse response = await services.Translation.TranslateAsync(
                    new TranslationRequest
                    {
                        Text = text,
                        SourceLanguage = sourceChoice.Value,
                        TargetLanguage = targetChoice.Value,
                        ModelId = model.Id,
                        ModelName = model.Name,
                        ModelPath = model.EffectivePath,
                        ShardPaths = model.ShardPaths,
                        GlossaryVersion = services.Glossary.Version,
                        ApplyCodeProtection = false,
                        ProtectCodeTokens = true,
                        UseCache = true,
                        MaxOutputTokens = services.Settings.ModelRuntime.MaxOutputTokens,
                        Temperature = services.Settings.ModelRuntime.Temperature,
                        StopWords = services.Settings.ModelRuntime.StopWords
                    },
                    cts.Token).ConfigureAwait(true);

                if (sequence != translationSequence)
                {
                    return;
                }

                if (response.Skipped)
                {
                    throw new TranslationFailedException(response.SkipReason ?? "没有生成译文。");
                }

                output.Text = response.TranslatedText;
                metrics.Text = response.FromCache
                    ? "翻译缓存命中（未调用模型）"
                    : $"总耗时 {response.Metrics.TotalDuration.TotalMilliseconds:0} ms · 首字 {response.Metrics.FirstTokenLatency.TotalMilliseconds:0} ms · {response.Metrics.TokensPerSecond:0.0} tokens/s · 输出 {response.Metrics.OutputTokens} tokens · 模型文件 {Ui.FormatBytes(model.SizeBytes)}";
                status.Text = "翻译完成。" + (response.Warnings.Count > 0 ? " 注意：" + string.Join("；", response.Warnings.Take(2)) : string.Empty);
                services.History.AddTranslation(new TranslationHistoryEntry
                {
                    SourceText = text,
                    TranslatedText = response.TranslatedText,
                    SourceLanguage = sourceChoice.Value,
                    TargetLanguage = targetChoice.Value,
                    ModelId = model.Id
                });
            }
            catch (OperationCanceledException)
            {
                if (sequence == translationSequence)
                {
                    status.Text = "翻译已取消。";
                }
            }
            catch (Exception ex)
            {
                if (sequence == translationSequence)
                {
                    status.Text = "翻译失败：" + ex.Message;
                }
            }
        }

        var autoTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(Math.Clamp(services.Settings.InputAutoTranslateDelayMs, 150, 5000))
        };
        autoTimer.Tick += async (_, _) =>
        {
            autoTimer.Stop();
            if (services.Settings.ManualAutoTranslate && !string.IsNullOrWhiteSpace(input.Text))
            {
                await TranslateAsync();
            }
        };
        input.TextChanged += (_, _) =>
        {
            if (!services.Settings.ManualAutoTranslate)
            {
                return;
            }

            autoTimer.Stop();
            autoTimer.Start();
        };
        input.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                e.Handled = true;
                autoTimer.Stop();
                await TranslateAsync();
            }
        };

        Button translate = Ui.Button("翻译", async (_, _) =>
        {
            autoTimer.Stop();
            await TranslateAsync();
        }, primary: true);
        translate.MinWidth = 110;
        Button copy = Ui.Button("复制译文", (_, _) =>
        {
            status.Text = ClipboardService.TrySetText(output.Text, out string? error) ? "译文已复制。" : "复制失败：" + error;
        });
        Button paste = Ui.Button("粘贴剪贴板", (_, _) =>
        {
            string clip = ClipboardService.GetTextOrEmpty();
            if (string.IsNullOrWhiteSpace(clip))
            {
                status.Text = "剪贴板中没有文本。";
                return;
            }

            input.Text = clip;
            status.Text = "已从剪贴板粘贴文本。";
        });
        Button swap = Ui.Button("交换语言", (_, _) =>
        {
            object? oldSource = source.SelectedItem;
            source.SelectedItem = target.SelectedItem;
            target.SelectedItem = oldSource;
            string oldInput = input.Text;
            input.Text = output.Text;
            output.Text = oldInput;
        });
        Button clear = Ui.Button("清空", (_, _) =>
        {
            autoTimer.Stop();
            translationSequence++;
            cts?.Cancel();
            input.Clear();
            output.Clear();
            metrics.Text = "耗时、首字延迟、tokens/s 会显示在这里。";
            status.Text = "已清空。";
        });
        CheckBox autoTranslate = Ui.CheckBox("输入停顿后自动翻译", services.Settings.ManualAutoTranslate, value =>
        {
            services.Settings.ManualAutoTranslate = value;
            SettingsStore.Save(services.Settings);
            autoTimer.Stop();
            if (value && !string.IsNullOrWhiteSpace(input.Text))
            {
                autoTimer.Start();
            }
        });
        autoTranslate.Margin = new Thickness(10, 0, 0, 0);
        autoTranslate.VerticalAlignment = VerticalAlignment.Center;

        return Ui.VStack(
            Ui.Card("手动翻译",
                Ui.ButtonBar(translate, copy, paste, swap, clear, autoTranslate),
                Ui.Row("模型", modelCombo),
                Ui.Row("原文语言", source, 90),
                Ui.Row("译文语言", target, 90),
                Ui.Gap(4),
                new TextBlock { Text = "原文", Style = (Style)System.Windows.Application.Current.FindResource("PclLabel"), Margin = new Thickness(0, 0, 0, 4) },
                input,
                Ui.Gap(8),
                new TextBlock { Text = "译文（可编辑）", Style = (Style)System.Windows.Application.Current.FindResource("PclLabel"), Margin = new Thickness(0, 0, 0, 4) },
                output,
                Ui.Gap(6),
                metrics,
                status,
                Ui.Hint("手动翻译不应用代码保护；模型仍会保护 URL、路径、标识符等行内 token。切换模型或术语版本会失效自动翻译缓存；此页使用当前选定的模型并显示性能数据。")));
    }

    private FrameworkElement CompareModelsPage()
    {
        var models = new List<ModelDefinition>(services.Models.Models);
        ComboBox modelA = new() { Style = (Style)System.Windows.Application.Current.FindResource("PclComboBox"), Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
        ComboBox modelB = new() { Style = (Style)System.Windows.Application.Current.FindResource("PclComboBox"), Width = 360, HorizontalAlignment = HorizontalAlignment.Left };

        void RefreshModels()
        {
            ModelDefinition[] all = services.Models.Models.ToArray();
            Choice<string>[] choices = all.Length == 0
                ? [new Choice<string>(string.Empty, "（尚未导入模型）")]
                : all.Select(m => new Choice<string>(m.Id, $"{m.Name} · {m.Quantization} · {Ui.FormatBytes(m.SizeBytes)}")).ToArray();
            string? selectedA = (modelA.SelectedItem as Choice<string>)?.Value ?? services.ResolveScreenModel()?.Id;
            string? selectedB = (modelB.SelectedItem as Choice<string>)?.Value;
            modelA.ItemsSource = choices;
            modelB.ItemsSource = choices;
            modelA.SelectedItem = choices.FirstOrDefault(c => c.Value == selectedA) ?? choices.FirstOrDefault();
            modelB.SelectedItem = choices.FirstOrDefault(c => c.Value == selectedB)
                                  ?? choices.Skip(1).FirstOrDefault()
                                  ?? choices.FirstOrDefault();
        }

        RefreshModels();
        services.Models.Changed += (_, _) => System.Windows.Application.Current.Dispatcher.BeginInvoke(RefreshModels);

        ComboBox source = Ui.Combo(LanguageCatalog.All.Select(l => new Choice<Language>(l, LanguageCatalog.DisplayName(l))),
            services.Settings.SourceLanguages.Cast<Language?>().FirstOrDefault() ?? Language.English, null, 150);
        ComboBox target = Ui.Combo(LanguageCatalog.All.Select(l => new Choice<Language>(l, LanguageCatalog.DisplayName(l))),
            services.Settings.TargetLanguage, null, 150);
        TextBox input = Ui.TextBox(minHeight: 80, multiline: true);
        TextBox outputA = Ui.TextBox(minHeight: 90, multiline: true);
        TextBox outputB = Ui.TextBox(minHeight: 90, multiline: true);
        outputA.IsReadOnly = true;
        outputB.IsReadOnly = true;
        var metricA = Ui.Hint("模型 A 的耗时与 tokens/s。");
        var metricB = Ui.Hint("模型 B 的耗时与 tokens/s。");
        var status = Ui.Hint("依次加载并运行两个模型，不同时占用显存。输入相同文本、相同语言、相同提示词进行公平对比。");

        CancellationTokenSource? cts = null;
        async Task CompareAsync()
        {
            string text = input.Text.Trim();
            if (text.Length == 0)
            {
                status.Text = "请输入测试文本。";
                return;
            }

            if (source.SelectedItem is not Choice<Language> src || target.SelectedItem is not Choice<Language> tgt || src.Value == tgt.Value)
            {
                status.Text = "请选择不同的原文语言和译文语言。";
                return;
            }

            string idA = (modelA.SelectedItem as Choice<string>)?.Value ?? string.Empty;
            string idB = (modelB.SelectedItem as Choice<string>)?.Value ?? string.Empty;
            ModelDefinition? a = services.Models.Resolve(idA);
            ModelDefinition? b = services.Models.Resolve(idB);
            if (a is null || b is null)
            {
                status.Text = "请选择两个可用模型（至少导入一个 GGUF 模型）。";
                return;
            }

            if (a.Id == b.Id)
            {
                status.Text = "A/B 选择了同一个模型；仍会依次运行两次，但结果通常相同。";
            }

            cts?.Cancel();
            cts?.Dispose();
            cts = new CancellationTokenSource();
            status.Text = "正在运行模型 A…";
            metricA.Text = "运行中…";
            metricB.Text = string.Empty;
            outputA.Clear();
            outputB.Clear();
            try
            {
                await RunOneAsync(a, outputA, metricA, "A");
                if (cts.Token.IsCancellationRequested)
                {
                    return;
                }

                status.Text = "正在运行模型 B…";
                metricB.Text = "运行中…";
                await RunOneAsync(b, outputB, metricB, "B");
                status.Text = "对比完成。";
            }
            catch (OperationCanceledException)
            {
                status.Text = "对比已取消。";
            }
            catch (Exception ex)
            {
                status.Text = "对比失败：" + ex.Message;
            }

            async Task RunOneAsync(ModelDefinition model, TextBox output, TextBlock metric, string label)
            {
                TranslationResponse response = await services.Translation.TranslateAsync(
                    new TranslationRequest
                    {
                        Text = text,
                        SourceLanguage = src.Value,
                        TargetLanguage = tgt.Value,
                        ModelId = model.Id,
                        ModelName = model.Name,
                        ModelPath = model.EffectivePath,
                        ShardPaths = model.ShardPaths,
                        GlossaryVersion = services.Glossary.Version,
                        ApplyCodeProtection = false,
                        ProtectCodeTokens = true,
                        UseCache = false,
                        MaxOutputTokens = services.Settings.ModelRuntime.MaxOutputTokens,
                        Temperature = services.Settings.ModelRuntime.Temperature,
                        StopWords = services.Settings.ModelRuntime.StopWords
                    },
                    cts.Token).ConfigureAwait(true);
                if (response.Skipped)
                {
                    throw new TranslationFailedException(response.SkipReason ?? "没有生成译文。");
                }

                output.Text = response.TranslatedText;
                metric.Text = $"模型 {label}：{model.Name} · 总耗时 {response.Metrics.TotalDuration.TotalMilliseconds:0} ms · 首字 {response.Metrics.FirstTokenLatency.TotalMilliseconds:0} ms · {response.Metrics.TokensPerSecond:0.0} tokens/s · 输出 {response.Metrics.OutputTokens} tokens";
            }
        }

        Button run = Ui.Button("开始对比", async (_, _) => await CompareAsync(), primary: true);
        return Ui.VStack(
            Ui.Card("模型对比（A/B）",
                run,
                Ui.Row("模型 A", modelA),
                Ui.Row("模型 B", modelB),
                Ui.Row("语言", Ui.ButtonBar(source, target)),
                Ui.Row("测试文本", input),
                Ui.Row("模型 A 译文", Ui.VStack(outputA, metricA)),
                Ui.Row("模型 B 译文", Ui.VStack(outputB, metricB)),
                status,
                Ui.Hint("对比使用同一段原文、同一源/目标语言和同一系统提示词，不读取翻译缓存。")));
    }

    private FrameworkElement TestSetPage()
    {
        var listPanel = new StackPanel();
        var resultsPanel = new StackPanel();
        var summary = Ui.Hint("还没有运行测试集。");
        var status = Ui.Hint("添加测试用例后可批量运行，统计平均耗时与术语命中率。");
        TextBox testText = Ui.TextBox(minHeight: 66, multiline: true);
        ComboBox target = Ui.Combo(LanguageCatalog.All.Select(l => new Choice<Language>(l, LanguageCatalog.DisplayName(l))),
            services.Settings.TargetLanguage, null, 170);
        TextBox keyword = Ui.TextBox();
        keyword.Width = 190;

        void RefreshList()
        {
            listPanel.Children.Clear();
            IReadOnlyList<TestCaseEntry> cases = services.History.TestCases;
            if (cases.Count == 0)
            {
                listPanel.Children.Add(Ui.Hint("暂无测试用例。可把常用句子保存到这里，后续选模型时做统一对比。"));
                return;
            }

            foreach (TestCaseEntry entry in cases)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 7) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock
                {
                    Text = $"{LanguageCatalog.DisplayName(entry.SourceLanguage)} → {LanguageCatalog.DisplayName(entry.TargetLanguage)}：{Truncate(entry.Text, 160)}" +
                           (string.IsNullOrWhiteSpace(entry.ExpectedKeyword) ? string.Empty : $"  [期望关键词：{entry.ExpectedKeyword}]"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 10, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    FontSize = 13
                });
                Button remove = Ui.Button("移除", (_, _) => services.History.RemoveTestCase(entry.Id), danger: true, small: true);
                Grid.SetColumn(remove, 1);
                row.Children.Add(remove);
                listPanel.Children.Add(row);
            }
        }

        services.History.Changed += (_, _) => System.Windows.Application.Current.Dispatcher.BeginInvoke(RefreshList);
        RefreshList();

        Button add = Ui.Button("添加测试用例", (_, _) =>
        {
            string text = testText.Text.Trim();
            if (text.Length == 0)
            {
                status.Text = "请输入测试文本。";
                return;
            }

            if (target.SelectedItem is not Choice<Language> tgt)
            {
                return;
            }

            Language sourceLanguage = LanguageDetector.Detect(text).Language;
            if (sourceLanguage == tgt.Value)
            {
                sourceLanguage = LanguageCatalog.All.First(l => l != tgt.Value);
            }

            services.History.AddTestCase(new TestCaseEntry
            {
                Text = text,
                SourceLanguage = sourceLanguage,
                TargetLanguage = tgt.Value,
                ExpectedKeyword = string.IsNullOrWhiteSpace(keyword.Text) ? null : keyword.Text.Trim()
            });
            status.Text = "测试用例已添加。";
        });

        Button runAll = Ui.Button("运行全部测试", (_, _) => { }, primary: true);
        runAll.Click += async (_, _) =>
        {
            IReadOnlyList<TestCaseEntry> cases = services.History.TestCases;
            if (cases.Count == 0)
            {
                status.Text = "没有测试用例。";
                return;
            }

            ModelDefinition? model = services.ResolveScreenModel();
            if (model is null)
            {
                status.Text = "尚未选择模型。";
                return;
            }

            if (services.Screen.IsRunning)
            {
                status.Text = "屏幕翻译正在运行，请先停止后再批量运行测试集。";
                return;
            }

            runAll.IsEnabled = false;
            resultsPanel.Children.Clear();
            double totalMs = 0;
            int hit = 0;
            int keywordCases = 0;
            int failures = 0;
            try
            {
                for (int i = 0; i < cases.Count; i++)
                {
                    TestCaseEntry entry = cases[i];
                    status.Text = $"正在运行 {i + 1}/{cases.Count}…";
                    try
                    {
                        TranslationResponse response = await services.Translation.TranslateAsync(
                            new TranslationRequest
                            {
                                Text = entry.Text,
                                SourceLanguage = entry.SourceLanguage,
                                TargetLanguage = entry.TargetLanguage,
                                ModelId = model.Id,
                                ModelName = model.Name,
                                ModelPath = model.EffectivePath,
                                ShardPaths = model.ShardPaths,
                                GlossaryVersion = services.Glossary.Version,
                                ApplyCodeProtection = false,
                                ProtectCodeTokens = false,
                                UseCache = false,
                                MaxOutputTokens = services.Settings.ModelRuntime.MaxOutputTokens,
                                Temperature = services.Settings.ModelRuntime.Temperature,
                                StopWords = services.Settings.ModelRuntime.StopWords
                            },
                            CancellationToken.None).ConfigureAwait(true);

                        totalMs += response.Metrics.TotalDuration.TotalMilliseconds;
                        bool hasKeyword = !string.IsNullOrWhiteSpace(entry.ExpectedKeyword);
                        bool matched = !hasKeyword || response.TranslatedText.Contains(entry.ExpectedKeyword!, StringComparison.OrdinalIgnoreCase);
                        if (hasKeyword)
                        {
                            keywordCases++;
                            if (matched)
                            {
                                hit++;
                            }
                        }

                        resultsPanel.Children.Add(new TextBlock
                        {
                            Text = $"{i + 1}. {(matched ? "命中" : "未命中")} · {response.Metrics.TotalDuration.TotalMilliseconds:0} ms · {Truncate(response.TranslatedText, 180)}",
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 0, 0, 5),
                            FontSize = 12.5
                        });
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        resultsPanel.Children.Add(new TextBlock
                        {
                            Text = $"{i + 1}. 失败：{Truncate(ex.Message, 180)}",
                            TextWrapping = TextWrapping.Wrap,
                            Foreground = new SolidColorBrush(Color.FromRgb(209, 74, 74)),
                            Margin = new Thickness(0, 0, 0, 5),
                            FontSize = 12.5
                        });
                    }
                }

                int succeeded = Math.Max(0, cases.Count - failures);
                double average = succeeded > 0 ? totalMs / succeeded : 0;
                summary.Text = $"模型：{model.Name} · 用例 {cases.Count} · 成功 {succeeded} · 失败 {failures} · 平均耗时 {average:0} ms" +
                               (keywordCases > 0 ? $" · 关键词命中率 {hit * 100.0 / keywordCases:0.0}%" : " · 未设置期望关键词");
                status.Text = "测试集运行完成。";
            }
            finally
            {
                runAll.IsEnabled = true;
            }
        };

        return Ui.VStack(
            Ui.Card("添加测试用例",
                Ui.Row("测试文本", testText),
                Ui.Row("译文语言", target),
                Ui.Row("期望关键词（可选）", keyword),
                Ui.ButtonBar(add),
                status),
            Ui.Card("测试集", listPanel,
                Ui.ButtonBar(runAll, Ui.Button("清空测试集", (_, _) => services.History.ClearTestCases(), danger: true)),
                summary,
                resultsPanel),
            Ui.Card("测试结果",
                Ui.Hint("测试集用于在候选模型之间用统一标准对比，而不是只看单句。批量运行会依次加载/执行当前选定的屏幕翻译模型；运行期间请勿同时开始自动翻译。")));
    }

    private FrameworkElement TextHistoryPage()
    {
        var list = new StackPanel();
        void Refresh()
        {
            list.Children.Clear();
            IReadOnlyList<TranslationHistoryEntry> entries = services.History.TranslationHistory;
            if (entries.Count == 0)
            {
                list.Children.Add(Ui.Hint("暂无翻译历史。"));
                return;
            }

            foreach (TranslationHistoryEntry entry in entries.Take(200))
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
                    Text = $"{Ui.FormatTime(entry.Timestamp)} · {LanguageCatalog.DisplayName(entry.SourceLanguage)} → {LanguageCatalog.DisplayName(entry.TargetLanguage)}" +
                           (entry.FromScreenshot ? " · 截图" : string.Empty),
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
        return Ui.VStack(Ui.Card("翻译历史", list, Ui.Button("清空翻译历史", (_, _) => services.History.ClearTranslationHistory(), danger: true)),
            Ui.Card("隐私", Ui.Hint("历史只保存在本机。屏幕内容不会被上传；自动屏幕翻译不写入历史，只记录手动翻译。" +
                                    (services.Settings.SaveHistory ? string.Empty : " 当前“保存历史”已关闭。"))));
    }

    private static string Truncate(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
        {
            return text;
        }

        return text[..maxLength] + "…";
    }
}
