using System.Windows.Threading;
using ScreenLingoG.Core;

namespace ScreenLingoG.App.Services;

public sealed class AppServices : IDisposable
{
    public AppServices(AppSettings settings, Dispatcher dispatcher)
    {
        Settings = settings;
        Diagnostics = new DiagnosticsService();
        Models = new ModelLibraryService();
        Glossary = new GlossaryStore(AppPaths.GlossaryPath);
        History = new HistoryService(settings);
        Cache = new TranslationCache(settings.MaxCacheEntries);
        Ocr = new OcrService(settings, Diagnostics);
        Engine = new LlamaTextEngine(settings, Diagnostics);
        Translation = new TranslationService(settings, Engine, Glossary, Cache, Diagnostics);
        Overlay = new OverlayManager(dispatcher);
        Foreground = new ForegroundTracker();
        Capture = new CaptureService();
        Capture.OverlayCaptureGuard = hidden =>
        {
            if (hidden)
            {
                Overlay.HideForCapture();
            }
            else
            {
                Overlay.RestoreAfterCapture();
            }
        };
        Screen = new ScreenTranslationService(
            settings,
            Foreground,
            Capture,
            Ocr,
            Translation,
            Engine,
            Overlay,
            Diagnostics,
            Models,
            Glossary);
        Toast = new ToastService();
        Injector = new TextInjector();
        Screenshot = new ScreenshotService(settings, Capture, Ocr, Translation, Models, Glossary, Screen);
        Input = new InputConversionService(
            settings,
            Translation,
            Models,
            Glossary,
            History,
            Screen,
            Toast,
            Injector,
            Foreground);
        Hotkeys = new HotkeyService();
    }

    public AppSettings Settings { get; }

    public DiagnosticsService Diagnostics { get; }

    public ModelLibraryService Models { get; }

    public GlossaryStore Glossary { get; }

    public HistoryService History { get; }

    public TranslationCache Cache { get; }

    public OcrService Ocr { get; }

    public LlamaTextEngine Engine { get; }

    public TranslationService Translation { get; }

    public OverlayManager Overlay { get; }

    public ForegroundTracker Foreground { get; }

    public CaptureService Capture { get; }

    public ScreenTranslationService Screen { get; }

    public ToastService Toast { get; }

    public TextInjector Injector { get; }

    public ScreenshotService Screenshot { get; }

    public InputConversionService Input { get; }

    public HotkeyService Hotkeys { get; }

    public ModelDefinition? ResolveScreenModel() => Models.ResolveOrFirst(Settings.ScreenModelId);

    public ModelDefinition? ResolveInputModel() => Models.ResolveOrFirst(Settings.InputModelId ?? Settings.ScreenModelId);

    public void SaveSettings()
    {
        SettingsStore.Save(Settings);
    }

    public void SaveAndRefreshScreen(bool invalidateCache = false)
    {
        SettingsStore.Save(Settings);
        Screen.RequestRefresh(invalidateCache);
    }

    public void Dispose()
    {
        try { Hotkeys.Dispose(); } catch { }
        try { Screen.Dispose(); } catch { }
        try { Foreground.Dispose(); } catch { }
        try { Ocr.Dispose(); } catch { }
        try { Engine.Dispose(); } catch { }
        try { Overlay.Dispose(); } catch { }
    }
}
