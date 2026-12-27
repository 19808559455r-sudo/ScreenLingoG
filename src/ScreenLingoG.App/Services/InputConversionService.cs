using System.Diagnostics;
using System.Windows;
using ScreenLingoG.App.Interop;
using ScreenLingoG.Core;

namespace ScreenLingoG.App.Services;

public sealed class InputConversionService : IInputConversionHost
{
    private readonly AppSettings settings;
    private readonly TranslationService translation;
    private readonly ModelLibraryService models;
    private readonly GlossaryStore glossary;
    private readonly HistoryService history;
    private readonly ScreenTranslationService screen;
    private readonly ToastService toast;
    private readonly TextInjector injector;
    private readonly ForegroundTracker foreground;
    private InputWindow? window;
    private InputTarget? target;
    private string? lastSourceText;
    private Language lastTarget;

    public InputConversionService(
        AppSettings settings,
        TranslationService translation,
        ModelLibraryService models,
        GlossaryStore glossary,
        HistoryService history,
        ScreenTranslationService screen,
        ToastService toast,
        TextInjector injector,
        ForegroundTracker foreground)
    {
        this.settings = settings;
        this.translation = translation;
        this.models = models;
        this.glossary = glossary;
        this.history = history;
        this.screen = screen;
        this.toast = toast;
        this.injector = injector;
        this.foreground = foreground;
    }

    public bool IsOpen => window is not null;

    public async Task OpenAsync()
    {
        if (window is not null)
        {
            window.Reactivate();
            return;
        }

        ModelDefinition? model = models.ResolveOrFirst(settings.InputModelId ?? settings.ScreenModelId);
        if (model is null)
        {
            MessageBox.Show(
                "尚未选择翻译模型。请先在“模型”页导入 GGUF 模型，再使用输入转化。",
                "ScreenLingoG",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        target = CaptureTarget();
        bool pausedAuto = false;
        if (screen.IsRunning)
        {
            screen.Pause("输入转化");
            pausedAuto = true;
        }

        IntPtr targetLayout = IntPtr.Zero;
        try
        {
            // The popup used to inherit this process's (often different) input method, so the
            // user could see two IMEs and an unrelated candidate window. Capture the target's
            // keyboard layout/IME and let the popup request that input language when it opens.
            if (target is { } capturedTarget && capturedTarget.WindowHandle != IntPtr.Zero)
            {
                uint targetThread = NativeMethods.GetWindowThreadProcessId(capturedTarget.WindowHandle, out _);
                targetLayout = NativeMethods.GetKeyboardLayout(targetThread);
            }

            var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var inputWindow = new InputWindow(
                this,
                settings,
                settings.InputTargetLanguage,
                model.Name,
                targetLayout);
            window = inputWindow;
            inputWindow.Closed += (_, _) =>
            {
                if (ReferenceEquals(window, inputWindow))
                {
                    window = null;
                }

                closed.TrySetResult(true);
            };

            inputWindow.Show();
            await closed.Task;
        }
        finally
        {
            target = null;
            if (pausedAuto)
            {
                screen.Resume();
            }
        }
    }

    public async Task<string> TranslateInputAsync(string text, Language targetLanguage, CancellationToken cancellationToken)
    {
        ModelDefinition? model = models.ResolveOrFirst(settings.InputModelId ?? settings.ScreenModelId);
        if (model is null)
        {
            throw new TranslationFailedException("尚未选择翻译模型。");
        }

        lastSourceText = text;
        lastTarget = targetLanguage;
        TranslationResponse response = await translation.TranslateAsync(
            new TranslationRequest
            {
                Text = text,
                SourceLanguage = Language.Chinese,
                TargetLanguage = targetLanguage,
                ModelId = model.Id,
                ModelName = model.Name,
                ModelPath = model.EffectivePath,
                ShardPaths = model.ShardPaths,
                GlossaryVersion = glossary.Version,
                ApplyCodeProtection = false,
                ProtectCodeTokens = true,
                UseCache = true,
                MaxOutputTokens = settings.ModelRuntime.MaxOutputTokens,
                Temperature = settings.ModelRuntime.Temperature,
                StopWords = settings.ModelRuntime.StopWords
            },
            cancellationToken).ConfigureAwait(true);

        if (response.Skipped)
        {
            throw new TranslationFailedException(response.SkipReason ?? "没有生成译文。");
        }

        return response.TranslatedText;
    }

    public async Task<InputFillOutcome> FillInputAsync(string text, Language targetLanguage)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new InputFillOutcome(false, "译文为空。");
        }

        if (target is null || !target.IsValid)
        {
            EnsureClipboard(text);
            toast.Show("没有可填入的目标输入框，译文已复制到剪贴板，请手动粘贴 (Ctrl+V)。");
            return new InputFillOutcome(false, "没有找到目标输入框。");
        }

        FillResult result = await injector.TryFillAsync(target, text, settings.Fill, CancellationToken.None).ConfigureAwait(true);
        if (result.Success)
        {
            history.AddInput(new InputHistoryEntry
            {
                SourceText = lastSourceText ?? string.Empty,
                TranslatedText = text,
                TargetLanguage = targetLanguage,
                Filled = true
            });
            return new InputFillOutcome(true, null);
        }

        EnsureClipboard(text);
        toast.Show("填入失败，译文已复制到剪贴板，请手动粘贴 (Ctrl+V)。");
        return new InputFillOutcome(false, result.Error ?? "填入失败。");
    }

    public void OnInputTargetLanguageChanged(Language targetLanguage)
    {
        settings.InputTargetLanguage = targetLanguage;
        SettingsStore.Save(settings);
    }

    private static void EnsureClipboard(string text)
    {
        _ = ClipboardService.TrySetText(text, out _);
    }

    private InputTarget? CaptureTarget()
    {
        IntPtr hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd != IntPtr.Zero)
        {
            _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint processId);
            if (processId != (uint)Environment.ProcessId &&
                NativeMethods.IsWindowVisible(hwnd) &&
                !NativeMethods.IsIconic(hwnd))
            {
                return BuildTarget(hwnd, processId);
            }
        }

        CaptureTargetInfo? last = foreground.CurrentTarget;
        if (last is not null && last.Handle != IntPtr.Zero && NativeMethods.IsWindow(last.Handle))
        {
            _ = NativeMethods.GetWindowThreadProcessId(last.Handle, out uint processId);
            return BuildTarget(last.Handle, processId);
        }

        return null;
    }

    private static InputTarget BuildTarget(IntPtr hwnd, uint processId)
    {
        string title = NativeMethods.GetWindowTitle(hwnd);
        if (string.IsNullOrWhiteSpace(title))
        {
            title = "未命名窗口";
        }

        string processName = "未知进程";
        try
        {
            processName = Process.GetProcessById((int)processId).ProcessName;
        }
        catch
        {
            // Target may have exited between lookup and now.
        }

        return new InputTarget(hwnd, title, processName);
    }
}
