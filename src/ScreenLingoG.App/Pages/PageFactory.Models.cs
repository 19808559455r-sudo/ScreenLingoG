using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using ScreenLingoG.App.Services;
using ScreenLingoG.Core;

namespace ScreenLingoG.App.Pages;

public sealed partial class PageFactory
{
    private FrameworkElement ModelsInstalledPage() => BuildModelsPage(includeList: true);

    private FrameworkElement ModelsImportPage() => BuildModelsPage(includeList: false);

    private FrameworkElement BuildModelsPage(bool includeList)
    {
        var listPanel = new StackPanel();
        var status = Ui.StatusText("支持的格式：GGUF 单文件或多分片。运行时不联网下载模型。");
        var progress = new ProgressBar
        {
            Height = 7,
            Maximum = 100,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 6, 0, 4)
        };
        Button importButton = Ui.Button("选择 GGUF 模型…", (_, _) => { }, primary: true);
        importButton.MinWidth = 170;
        CheckBox copyOption = Ui.CheckBox("复制到本地模型库（推荐；文件保存在安装目录 Data 下）", services.Settings.CopyImportedModels, value =>
        {
            services.Settings.CopyImportedModels = value;
            services.SaveSettings();
        });

        bool selfTesting = false;

        void RefreshList()
        {
            listPanel.Children.Clear();
            IReadOnlyList<ModelDefinition> all = services.Models.Models;
            if (all.Count == 0)
            {
                listPanel.Children.Add(Ui.Hint("还没有模型。请导入一个 GGUF 模型，例如 7B～14B 的指令/翻译模型；具体模型可用“文本翻译 → 模型对比”测试后再定。"));
                return;
            }

            string currentScreen = services.ResolveScreenModel()?.Id ?? string.Empty;
            string currentInput = services.ResolveInputModel()?.Id ?? string.Empty;

            foreach (ModelDefinition model in all)
            {
                var border = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(248, 251, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(224, 235, 248)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(11, 9, 11, 9),
                    Margin = new Thickness(0, 0, 0, 9)
                };
                var stack = new StackPanel();
                var titlePanel = new WrapPanel();
                titlePanel.Children.Add(new TextBlock
                {
                    Text = model.Name,
                    FontSize = 14.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(Color.FromRgb(31, 42, 51)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 2)
                });
                if (model.IsBuiltIn)
                {
                    titlePanel.Children.Add(MakeBadge("内置", Color.FromRgb(30, 155, 98)));
                }

                if (model.Id == currentScreen)
                {
                    titlePanel.Children.Add(MakeBadge("屏幕翻译默认", Color.FromRgb(18, 122, 225)));
                }

                if (model.Id == currentInput)
                {
                    titlePanel.Children.Add(MakeBadge("输入转化默认", Color.FromRgb(127, 91, 198)));
                }

                titlePanel.Children.Add(MakeBadge(model.SelfTest switch
                {
                    SelfTestStatus.Passed => "自检通过",
                    SelfTestStatus.Failed => "自检失败",
                    _ => "待自检"
                }, model.SelfTest switch
                {
                    SelfTestStatus.Passed => Color.FromRgb(30, 155, 98),
                    SelfTestStatus.Failed => Color.FromRgb(209, 74, 74),
                    _ => Color.FromRgb(120, 135, 150)
                }));
                stack.Children.Add(titlePanel);

                string context = model.ContextLength is null ? "未知" : model.ContextLength.Value.ToString();
                string vram = model.EstimatedVramBytes > 0 ? Ui.FormatBytes(model.EstimatedVramBytes) : "未知";
                string shards = model.ShardPaths.Count > 1 ? $"{model.ShardPaths.Count} 个分片" : "单文件";
                stack.Children.Add(new TextBlock
                {
                    Text = $"{model.Architecture} · {model.Quantization} · 文件 {Ui.FormatBytes(model.SizeBytes)} · 上下文上限 {context} · 估算显存 {vram}（上下文 ≤ 8K） · {shards}",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(108, 122, 136)),
                    Margin = new Thickness(0, 3, 0, 3)
                });
                stack.Children.Add(new TextBlock
                {
                    Text = $"许可证：{(string.IsNullOrWhiteSpace(model.License) ? "模型元数据未标注，导入者自行负责" : model.License)}",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(108, 122, 136)),
                    Margin = new Thickness(0, 0, 0, 5)
                });
                if (!string.IsNullOrWhiteSpace(model.SelfTestMessage))
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = model.SelfTestMessage,
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 12,
                        Foreground = new SolidColorBrush(model.SelfTest == SelfTestStatus.Failed ? Color.FromRgb(209, 74, 74) : Color.FromRgb(30, 155, 98)),
                        Margin = new Thickness(0, 0, 0, 5)
                    });
                }

                var actions = new WrapPanel();
                string modelId = model.Id;
                Button screenButton = Ui.Button(modelId == currentScreen ? "屏幕模型（当前）" : "设为屏幕模型", (_, _) =>
                {
                    services.Settings.ScreenModelId = modelId;
                    services.SaveAndRefreshScreen(invalidateCache: true);
                    status.Text = $"已把“{model.Name}”设为屏幕翻译模型。";
                }, small: true);
                screenButton.IsEnabled = modelId != currentScreen;
                actions.Children.Add(screenButton);

                Button inputButton = Ui.Button(modelId == currentInput ? "输入模型（当前）" : "设为输入模型", (_, _) =>
                {
                    services.Settings.InputModelId = modelId;
                    services.SaveSettings();
                    status.Text = $"已把“{model.Name}”设为输入转化模型。";
                }, small: true);
                inputButton.IsEnabled = modelId != currentInput;
                actions.Children.Add(inputButton);

                Button testButton = Ui.Button("自检", async (_, _) =>
                {
                    if (selfTesting)
                    {
                        services.Toast.Show("模型自检正在进行中。");
                        return;
                    }

                    if (services.Screen.IsRunning)
                    {
                        services.Toast.Show("屏幕翻译运行中，请先停止再自检，避免切换模型影响当前译文。");
                        return;
                    }

                    selfTesting = true;
                    status.Text = $"正在自检“{model.Name}”…";
                    await RunSelfTestAsync(model);
                    status.Text = $"自检完成：{model.Name}";
                    selfTesting = false;
                }, small: true);
                actions.Children.Add(testButton);

                Button renameButton = Ui.Button("重命名", (_, _) =>
                {
                    var dialog = new TextPromptWindow("重命名模型", "输入新的模型显示名称：", model.Name)
                    {
                        Owner = System.Windows.Application.Current.MainWindow
                    };
                    if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.Result))
                    {
                        services.Models.Rename(modelId, dialog.Result);
                        status.Text = "模型已重命名。";
                    }
                }, small: true);
                actions.Children.Add(renameButton);

                Button deleteButton = Ui.Button("删除", async (_, _) =>
                {
                    if (model.IsBuiltIn)
                    {
                        return;
                    }

                    if (MessageBox.Show($"从模型库删除“{model.Name}”？\n如果模型存放在本地模型库，对应文件也会被删除。", "ScreenLingoG",
                            MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                    {
                        return;
                    }

                    if (services.Engine.LoadedModelId == modelId)
                    {
                        await services.Engine.UnloadAsync();
                    }

                    services.Models.Delete(modelId, services.Settings);
                    services.SaveAndRefreshScreen(invalidateCache: true);
                    status.Text = "模型已从库中移除。";
                }, danger: true, small: true);
                deleteButton.IsEnabled = !model.IsBuiltIn;
                actions.Children.Add(deleteButton);
                stack.Children.Add(actions);

                border.Child = stack;
                listPanel.Children.Add(border);
            }

            bool has7B = all.Any(model => model.IsBuiltIn && model.Name.Contains("7B", StringComparison.OrdinalIgnoreCase));
            bool has18B = all.Any(model => model.IsBuiltIn && model.Name.Contains("1.8B", StringComparison.OrdinalIgnoreCase));
            if (has7B && has18B)
            {
                listPanel.Children.Add(Ui.Hint(
                    "内置 7B Q4 是默认模型；1.8B Q8 是为低配硬件准备的可选快速模型（质量略低、速度和显存占用更优）。" +
                    "需要时在下方“设为屏幕模型”/“设为输入模型”切换，也可用“文本翻译 → 模型对比”对比后再决定。"));
            }
        }

        async Task RunSelfTestAsync(ModelDefinition model)
        {
            try
            {
                TranslationResponse response = await services.Translation.TranslateAsync(
                    new TranslationRequest
                    {
                        Text = "Hello, world! Please open the settings menu.",
                        SourceLanguage = Language.English,
                        TargetLanguage = Language.Chinese,
                        ModelId = model.Id,
                        ModelName = model.Name,
                        ModelPath = model.EffectivePath,
                        ShardPaths = model.ShardPaths,
                        GlossaryVersion = services.Glossary.Version,
                        ApplyCodeProtection = false,
                        ProtectCodeTokens = false,
                        UseCache = false,
                        MaxOutputTokens = 256,
                        Temperature = 0.1,
                        StopWords = services.Settings.ModelRuntime.StopWords
                    },
                    CancellationToken.None).ConfigureAwait(true);

                if (response.Skipped)
                {
                    throw new TranslationFailedException(response.SkipReason ?? "没有生成译文。");
                }

                services.Models.UpdateSelfTest(
                    model.Id,
                    SelfTestStatus.Passed,
                    $"自检通过：{Truncate(response.TranslatedText.Trim().Replace('\n', ' '), 120)}（{response.Metrics.TotalDuration.TotalSeconds:0.0}s，{response.Metrics.TokensPerSecond:0.0} tok/s）");
            }
            catch (Exception ex)
            {
                services.Models.UpdateSelfTest(model.Id, SelfTestStatus.Failed, "自检失败：" + ex.Message);
            }
        }

        importButton.Click += async (_, _) =>
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择 GGUF 模型",
                Filter = "GGUF 模型 (*.gguf)|*.gguf|所有文件 (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            };
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            importButton.IsEnabled = false;
            progress.Visibility = Visibility.Visible;
            progress.Value = 0;
            status.Text = "正在读取元数据" + (services.Settings.CopyImportedModels ? "并复制文件" : "") + "…";
            try
            {
                var reporter = new Progress<double>(p => progress.Value = Math.Clamp(p * 100, 0, 100));
                ModelDefinition model = await services.Models.ImportAsync(
                    dialog.FileName,
                    services.Settings.CopyImportedModels,
                    reporter,
                    CancellationToken.None).ConfigureAwait(true);

                if (string.IsNullOrWhiteSpace(services.Settings.ScreenModelId))
                {
                    services.Settings.ScreenModelId = model.Id;
                }

                if (string.IsNullOrWhiteSpace(services.Settings.InputModelId))
                {
                    services.Settings.InputModelId = model.Id;
                }

                services.SaveAndRefreshScreen(invalidateCache: true);
                status.Text = $"已导入：{model.Name}";
                RefreshList();

                if (!services.Screen.IsRunning)
                {
                    status.Text = $"已导入：{model.Name}，正在自检…";
                    await RunSelfTestAsync(model);
                    status.Text = $"已导入：{model.Name}（自检状态见模型卡片）";
                }
            }
            catch (OperationCanceledException)
            {
                status.Text = "导入已取消。";
            }
            catch (Exception ex)
            {
                status.Text = "导入失败：" + ex.Message;
            }
            finally
            {
                importButton.IsEnabled = true;
                progress.Visibility = Visibility.Collapsed;
            }
        };

        services.Models.Changed += (_, _) => System.Windows.Application.Current.Dispatcher.BeginInvoke(RefreshList);

        if (includeList)
        {
            RefreshList();
            return Ui.VStack(
                Ui.Card("导入模型",
                    importButton,
                    Ui.Gap(6),
                    copyOption,
                    progress,
                    status,
                    Ui.Hint("选择 .gguf 文件或分片中的第一个分片；同一模型的全部有关分片必须放在同一目录。支持内置模型槽位（可执行文件目录 Models/Builtin）。")),
                Ui.Card("已安装模型", listPanel,
                    Ui.Hint("模型只保存在本机；软件运行时不会联网下载或上传。非商用许可模型可以使用，许可证由模型作者规定，用户导入需自行确认。")),
                Ui.Card("模型自检",
                    Ui.Hint("自检会实际加载模型并翻译一句简单文本，显示耗时与 tokens/s。显存不足、架构不受支持或输出异常时会记录失败原因。"),
                    Ui.Hint("切换模型后翻译缓存会失效，避免旧模型译文混入。")));
        }

        return Ui.VStack(
            Ui.Card("导入模型",
                importButton,
                Ui.Gap(6),
                copyOption,
                progress,
                status),
            Ui.Card("导入流程",
                Ui.Hint("1. 选择 GGUF 单文件；如果是多分片，选择第一个分片，并确保同目录下所有分片齐全。"),
                Ui.Hint("2. 读取名称、参数量、量化、上下文长度、chat template、许可证，并估算权重 + KV 缓存 + CUDA 计算缓冲的显存占用。"),
                Ui.Hint("3. 复制到本地模型库，或作为外部路径引用。"),
                Ui.Hint("4. 导入后自动做一次简单翻译自检；未选择默认模型时会自动设为屏幕翻译和输入转化的默认模型。")),
            Ui.Card("提示",
                Ui.Hint("模型架构超出当前内置 llama.cpp 支持范围时会加载失败并给出原因，需要更新软件内置推理引擎。"),
                Ui.Hint("导入模型不占用安装包体积；本地模型库默认位于用户数据目录下的 models 文件夹。"),
                Ui.Hint("具体自选模型建议用“文本翻译 → 模型对比”和“测试集”统一评测后再决定，而不是只看单句。")));
    }

    private static Border MakeBadge(string text, Color color) => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(26, color.R, color.G, color.B)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(80, color.R, color.G, color.B)),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(7, 1, 7, 1),
        Margin = new Thickness(0, 0, 6, 2),
        Child = new TextBlock
        {
            Text = text,
            FontSize = 11,
            Foreground = new SolidColorBrush(color)
        }
    };

    private FrameworkElement ModelRuntimePage()
    {
        ModelRuntimeSettings runtime = services.Settings.ModelRuntime;
        TextBox context = Ui.TextBox(runtime.ContextSize.ToString());
        context.Width = 130;
        TextBox gpuLayers = Ui.TextBox(runtime.GpuLayerCount.ToString());
        gpuLayers.Width = 130;
        TextBox batch = Ui.TextBox(runtime.BatchSize.ToString());
        batch.Width = 130;
        TextBox threads = Ui.TextBox(runtime.Threads.ToString());
        threads.Width = 130;
        TextBox maxTokens = Ui.TextBox(runtime.MaxOutputTokens.ToString());
        maxTokens.Width = 130;
        TextBox temperature = Ui.TextBox(runtime.Temperature.ToString("0.###"));
        temperature.Width = 130;
        TextBox systemPrompt = Ui.TextBox(runtime.SystemPrompt, multiline: true, minHeight: 90);
        TextBox stopWords = Ui.TextBox(string.Join("\n", runtime.StopWords), multiline: true, minHeight: 70);
        var status = Ui.Hint("修改后点击“保存并应用”。正在运行的屏幕翻译会重新识别/加载模型。");

        Button save = Ui.Button("保存并应用", (_, _) =>
        {
            if (!int.TryParse(context.Text.Trim(), out int ctx) ||
                !int.TryParse(gpuLayers.Text.Trim(), out int layers) ||
                !int.TryParse(batch.Text.Trim(), out int batchSize) ||
                !int.TryParse(threads.Text.Trim(), out int threadCount) ||
                !int.TryParse(maxTokens.Text.Trim(), out int outputTokens) ||
                !double.TryParse(temperature.Text.Trim(), out double temp))
            {
                status.Text = "请输入有效的数字。";
                status.Foreground = new SolidColorBrush(Color.FromRgb(209, 74, 74));
                return;
            }

            runtime.ContextSize = ctx;
            runtime.GpuLayerCount = layers;
            runtime.BatchSize = batchSize;
            runtime.Threads = threadCount;
            runtime.MaxOutputTokens = outputTokens;
            runtime.Temperature = temp;
            runtime.SystemPrompt = systemPrompt.Text.Trim();
            runtime.StopWords = stopWords.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
            services.Settings.Normalize();
            services.SaveSettings();
            services.Screen.RequestRefresh(invalidateModelCache: true);
            status.Text = "运行设置已保存。";
            status.Foreground = new SolidColorBrush(Color.FromRgb(30, 155, 98));
        }, primary: true);

        return Ui.VStack(
            Ui.Card("运行设置",
                Ui.Row("上下文长度", context),
                Ui.Row("GPU 层数（99 表示尽量全部）", gpuLayers),
                Ui.Row("批大小", batch),
                Ui.Row("线程数（0 = 自动）", threads),
                Ui.Row("最大输出 tokens", maxTokens),
                Ui.Row("温度", temperature),
                Ui.Row("系统提示词（可选）", systemPrompt),
                Ui.Row("停止词（每行一个）", stopWords),
                save,
                status),
            Ui.Card("说明",
                Ui.Hint("CUDA 后端随包提供，不需要用户安装 CUDA Toolkit；不可用时自动回退 CPU。"),
                Ui.Hint("停止词作为生成停止序列，不会覆盖模型自带的对话模板。模型停止生成由 EOS 和最大输出 tokens 共同控制。"),
                Ui.Hint("上下文越长、GPU 层数越多，显存占用越高。请根据诊断页/显存估算调整，避免同时加载多个大模型。")));
    }
}
