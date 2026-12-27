using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ScreenLingoG.Core;

public sealed class HotkeySettings
{
    public string ScreenToggle { get; set; } = "Alt+F8";

    public string InputConvert { get; set; } = "Alt+F9";

    public string Screenshot { get; set; } = "Alt+F10";

    public string ShowOriginal { get; set; } = "Alt+F11";

    public IEnumerable<string> AllValues()
    {
        yield return ScreenToggle;
        yield return InputConvert;
        yield return Screenshot;
        yield return ShowOriginal;
    }
}

public sealed class FillMethodSettings
{
    public bool UseUiAutomation { get; set; } = true;

    public bool UseClipboardPaste { get; set; } = true;

    public bool UseUnicodeSendInput { get; set; } = true;

    public bool RestoreClipboard { get; set; } = true;
}

public sealed class ModelRuntimeSettings
{
    public int ContextSize { get; set; } = 8192;

    public int GpuLayerCount { get; set; } = 99;

    public int BatchSize { get; set; } = 512;

    public int Threads { get; set; }

    public int MaxOutputTokens { get; set; } = 512;

    public double Temperature { get; set; } = 0.1;

    public string SystemPrompt { get; set; } = string.Empty;

    public List<string> StopWords { get; set; } = [];
}

public sealed class AppSettings
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public CaptureMode CaptureMode { get; set; } = CaptureMode.RemoteWindow;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public OcrQuality OcrQuality { get; set; } = OcrQuality.Auto;

    public List<Language> SourceLanguages { get; set; } = [Language.English];

    public Language TargetLanguage { get; set; } = Language.Chinese;

    public bool AutoDetectLanguage { get; set; } = true;

    public bool CodeProtection { get; set; } = true;

    public bool SkipHudNumbers { get; set; } = true;

    public bool SkipLowConfidence { get; set; } = true;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public OverlayMode OverlayMode { get; set; } = OverlayMode.InPlace;

    public double OverlayOpacity { get; set; } = 0.96;

    public double FontScale { get; set; } = 1.0;

    public bool RemoteSafeRendering { get; set; } = true;

    public bool RemoteFontBoost { get; set; } = true;

    public int MonitorIntervalMs { get; set; } = 200;

    public int MinOcrIntervalMs { get; set; } = 500;

    public int StabilizationMs { get; set; } = 200;

    public int MaxCacheEntries { get; set; } = 2000;

    public bool ReleaseModelOnStop { get; set; }

    public bool SaveHistory { get; set; } = true;

    public bool ManualAutoTranslate { get; set; } = true;

    public int HistoryLimit { get; set; } = 100;

    public bool MinimizeToTray { get; set; } = true;

    public bool CloseToTray { get; set; }

    public bool StartWithWindows { get; set; }

    public string? ScreenModelId { get; set; }

    public string? InputModelId { get; set; }

    public bool CopyImportedModels { get; set; } = true;

    public Language InputTargetLanguage { get; set; } = Language.English;

    public int InputAutoTranslateDelayMs { get; set; } = 700;

    public double InputOpacity { get; set; } = 1.0;

    public FillMethodSettings Fill { get; set; } = new();

    public bool RemoteClipboardHint { get; set; } = true;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ScreenshotDisplayMode ScreenshotDefaultMode { get; set; } = ScreenshotDisplayMode.Overlay;

    public bool ScreenshotSidePanelForCode { get; set; } = true;

    public bool SaveScreenshotHistory { get; set; }

    public HotkeySettings Hotkeys { get; set; } = new();

    public ModelRuntimeSettings ModelRuntime { get; set; } = new();

    public double WindowWidth { get; set; } = 1060;

    public double WindowHeight { get; set; } = 680;

    public int Version { get; set; } = 1;

    public void Normalize()
    {
        if (SourceLanguages.Count == 0)
        {
            SourceLanguages.Add(Language.English);
        }

        SourceLanguages = SourceLanguages.Distinct().ToList();

        if (InputTargetLanguage == Language.Chinese)
        {
            InputTargetLanguage = Language.English;
        }

        MonitorIntervalMs = Math.Clamp(MonitorIntervalMs, 80, 2000);
        MinOcrIntervalMs = Math.Clamp(MinOcrIntervalMs, 100, 10000);
        StabilizationMs = Math.Clamp(StabilizationMs, 0, 2000);
        MaxCacheEntries = Math.Clamp(MaxCacheEntries, 50, 100000);
        HistoryLimit = Math.Clamp(HistoryLimit, 10, 5000);
        InputAutoTranslateDelayMs = Math.Clamp(InputAutoTranslateDelayMs, 150, 5000);
        OverlayOpacity = Math.Clamp(OverlayOpacity, 0.2, 1.0);
        FontScale = Math.Clamp(FontScale, 0.6, 2.0);
        InputOpacity = Math.Clamp(InputOpacity, 0.6, 1.0);
        ModelRuntime.ContextSize = Math.Clamp(ModelRuntime.ContextSize, 512, 131072);
        ModelRuntime.GpuLayerCount = Math.Clamp(ModelRuntime.GpuLayerCount, 0, 999);
        ModelRuntime.BatchSize = Math.Clamp(ModelRuntime.BatchSize, 32, 4096);
        ModelRuntime.Threads = Math.Clamp(ModelRuntime.Threads, 0, 256);
        ModelRuntime.MaxOutputTokens = Math.Clamp(ModelRuntime.MaxOutputTokens, 32, 8192);
        ModelRuntime.Temperature = Math.Clamp(ModelRuntime.Temperature, 0.0, 2.0);
        WindowWidth = Math.Clamp(WindowWidth, 860, 6000);
        WindowHeight = Math.Clamp(WindowHeight, 560, 4000);
    }

    public AppSettings Clone() => new()
    {
        CaptureMode = CaptureMode,
        OcrQuality = OcrQuality,
        SourceLanguages = [.. SourceLanguages],
        TargetLanguage = TargetLanguage,
        AutoDetectLanguage = AutoDetectLanguage,
        CodeProtection = CodeProtection,
        SkipHudNumbers = SkipHudNumbers,
        SkipLowConfidence = SkipLowConfidence,
        OverlayMode = OverlayMode,
        OverlayOpacity = OverlayOpacity,
        FontScale = FontScale,
        RemoteSafeRendering = RemoteSafeRendering,
        RemoteFontBoost = RemoteFontBoost,
        MonitorIntervalMs = MonitorIntervalMs,
        MinOcrIntervalMs = MinOcrIntervalMs,
        StabilizationMs = StabilizationMs,
        MaxCacheEntries = MaxCacheEntries,
        ReleaseModelOnStop = ReleaseModelOnStop,
        SaveHistory = SaveHistory,
        ManualAutoTranslate = ManualAutoTranslate,
        HistoryLimit = HistoryLimit,
        MinimizeToTray = MinimizeToTray,
        CloseToTray = CloseToTray,
        StartWithWindows = StartWithWindows,
        ScreenModelId = ScreenModelId,
        InputModelId = InputModelId,
        CopyImportedModels = CopyImportedModels,
        InputTargetLanguage = InputTargetLanguage,
        InputAutoTranslateDelayMs = InputAutoTranslateDelayMs,
        InputOpacity = InputOpacity,
        Fill = new FillMethodSettings
        {
            UseUiAutomation = Fill.UseUiAutomation,
            UseClipboardPaste = Fill.UseClipboardPaste,
            UseUnicodeSendInput = Fill.UseUnicodeSendInput,
            RestoreClipboard = Fill.RestoreClipboard
        },
        RemoteClipboardHint = RemoteClipboardHint,
        ScreenshotDefaultMode = ScreenshotDefaultMode,
        ScreenshotSidePanelForCode = ScreenshotSidePanelForCode,
        SaveScreenshotHistory = SaveScreenshotHistory,
        Hotkeys = new HotkeySettings
        {
            ScreenToggle = Hotkeys.ScreenToggle,
            InputConvert = Hotkeys.InputConvert,
            Screenshot = Hotkeys.Screenshot,
            ShowOriginal = Hotkeys.ShowOriginal
        },
        ModelRuntime = new ModelRuntimeSettings
        {
            ContextSize = ModelRuntime.ContextSize,
            GpuLayerCount = ModelRuntime.GpuLayerCount,
            BatchSize = ModelRuntime.BatchSize,
            Threads = ModelRuntime.Threads,
            MaxOutputTokens = ModelRuntime.MaxOutputTokens,
            Temperature = ModelRuntime.Temperature,
            SystemPrompt = ModelRuntime.SystemPrompt,
            StopWords = [.. ModelRuntime.StopWords]
        },
        WindowWidth = WindowWidth,
        WindowHeight = WindowHeight,
        Version = Version
    };
}

public static class AppPaths
{
    private const string AppFolderName = "ScreenLingoG";
    // ScreenLingoG is the renamed ScreenLingo project. Keep the old folder names for one-time
    // migration from existing ScreenLingo installations and profiles.
    private const string LegacyAppFolderName = "ScreenLingo";
    private const string MigratedMarkerName = ".migrated-from-localappdata";
    private const string PortableMigratedMarkerName = ".migrated-from-portable-data";
    private static readonly object ResolveGate = new();
    private static string? dataDirectoryOverride;
    private static string? resolvedDefaultDataDirectory;
    private static bool resolvedUsesPortableData;

    /// <summary>The folder that contains ScreenLingoG.exe.</summary>
    public static string InstallDirectory =>
        System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(AppContext.BaseDirectory));

    /// <summary>Top-level data folder inside the installation directory.</summary>
    public static string PortableDataRoot => System.IO.Path.Combine(InstallDirectory, "Data");

    /// <summary>The old pre-rebrand per-user location (%LOCALAPPDATA%\ScreenLingo).</summary>
    public static string LegacyDataDirectory
    {
        get
        {
#if DEBUG
            string? testOverride = Environment.GetEnvironmentVariable("SCREENLINGO_LEGACY_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(testOverride))
            {
                return System.IO.Path.GetFullPath(testOverride);
            }
#endif

            return System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                LegacyAppFolderName);
        }
    }

    /// <summary>
    /// The per-user fallback used when the installation directory is not writable. New profiles
    /// use %LOCALAPPDATA%\ScreenLingoG; the old ScreenLingo folder is migrated on first launch.
    /// </summary>
    public static string FallbackDataDirectory => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        AppFolderName);

    public static string DataDirectory
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(dataDirectoryOverride))
            {
                return dataDirectoryOverride;
            }

            string? custom = Environment.GetEnvironmentVariable("SCREENLINGO_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(custom))
            {
                return System.IO.Path.GetFullPath(custom);
            }

            lock (ResolveGate)
            {
                if (resolvedDefaultDataDirectory is null)
                {
                    string? portable = TryResolvePortableDataDirectory();
                    resolvedUsesPortableData = portable is not null;
                    resolvedDefaultDataDirectory = portable ?? FallbackDataDirectory;
                }

                return resolvedDefaultDataDirectory;
            }
        }
    }

    /// <summary>True when the active data directory is inside the installation folder.</summary>
    public static bool UsesPortableData
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(dataDirectoryOverride) ||
                !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SCREENLINGO_DATA_DIR")))
            {
                return false;
            }

            _ = DataDirectory;
            return resolvedUsesPortableData;
        }
    }

    public static string ModelsDirectory => System.IO.Path.Combine(DataDirectory, "models");

    public static string SettingsPath => System.IO.Path.Combine(DataDirectory, "settings.json");

    public static string ModelLibraryPath => System.IO.Path.Combine(DataDirectory, "models.json");

    public static string GlossaryPath => System.IO.Path.Combine(DataDirectory, "glossary.json");

    public static string HistoryPath => System.IO.Path.Combine(DataDirectory, "history.json");

    public static string TestCasesPath => System.IO.Path.Combine(DataDirectory, "testcases.json");

    public static string LogDirectory => System.IO.Path.Combine(DataDirectory, "logs");

    public static void SetDataDirectory(string path) => dataDirectoryOverride = System.IO.Path.GetFullPath(path);

    public static void EnsureDirectories()
    {
        string dataDirectory = DataDirectory;
        Directory.CreateDirectory(dataDirectory);
        if (string.IsNullOrWhiteSpace(dataDirectoryOverride) &&
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SCREENLINGO_DATA_DIR")) &&
            resolvedUsesPortableData)
        {
            string legacy = LegacyDataDirectory;
            bool migrated = TryMigrateLegacyData(dataDirectory, legacy);
            if (!migrated &&
                !File.Exists(System.IO.Path.Combine(dataDirectory, "settings.json")) &&
                File.Exists(System.IO.Path.Combine(legacy, "settings.json")))
            {
                // Do not strand the user in an empty new profile when the one-time migration
                // failed before settings could be copied. Use the intact old profile for this run
                // and retry the migration on the next launch.
                lock (ResolveGate)
                {
                    resolvedDefaultDataDirectory = legacy;
                    resolvedUsesPortableData = false;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(dataDirectoryOverride) &&
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SCREENLINGO_DATA_DIR")) &&
            !resolvedUsesPortableData)
        {
            // The renamed app keeps the old ScreenLingo fallback profile usable. When the
            // installation directory is read-only, %LOCALAPPDATA%\ScreenLingoG is the new
            // location; migrate %LOCALAPPDATA%\ScreenLingo into it once.
            string legacy = LegacyDataDirectory;
            bool sameDirectory = string.Equals(
                System.IO.Path.GetFullPath(dataDirectory).TrimEnd(System.IO.Path.DirectorySeparatorChar),
                System.IO.Path.GetFullPath(legacy).TrimEnd(System.IO.Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
            if (!sameDirectory)
            {
                bool migrated = TryMigrateLegacyData(dataDirectory, legacy);
                if (!migrated &&
                    !File.Exists(System.IO.Path.Combine(dataDirectory, "settings.json")) &&
                    File.Exists(System.IO.Path.Combine(legacy, "settings.json")))
                {
                    lock (ResolveGate)
                    {
                        resolvedDefaultDataDirectory = legacy;
                        resolvedUsesPortableData = false;
                    }
                }
            }
        }

        if (resolvedUsesPortableData &&
            !File.Exists(System.IO.Path.Combine(dataDirectory, "settings.json")))
        {
            string? previous = FindPreviousPortableProfile();
            if (previous is not null)
            {
                bool migrated = TryMigratePortableData(dataDirectory, previous);
                if (!migrated &&
                    !File.Exists(System.IO.Path.Combine(dataDirectory, "settings.json")) &&
                    File.Exists(System.IO.Path.Combine(previous, "settings.json")))
                {
                    // An upgrade could not copy the previous portable profile (for example because
                    // the disk is full). Keep using the intact previous data for this run instead of
                    // starting with an empty profile; the next launch retries the copy.
                    lock (ResolveGate)
                    {
                        resolvedDefaultDataDirectory = previous;
                        resolvedUsesPortableData = false;
                    }
                }
            }
        }

        Directory.CreateDirectory(ModelsDirectory);
        Directory.CreateDirectory(LogDirectory);
    }

    /// <summary>
    /// Copies the previous per-user profile into the install directory and removes the old profile.
    /// The huge native-model-cache is intentionally not copied: current llama.cpp runs use the UTF-8
    /// process code page and load the model directly, so that cache only wasted disk space.
    /// </summary>
    public static bool TryMigrateLegacyData(string targetDirectory, string legacyDirectory) =>
        TryCopyProfileData(
            targetDirectory,
            legacyDirectory,
            MigratedMarkerName,
            deleteSource: true,
            "已将旧用户数据迁入安装目录，并清理旧位置。");

    /// <summary>
    /// Imports a previous portable installation's per-user profile (for example version 0.5.0)
    /// when the new version was extracted into a sibling folder. The old profile is kept so the
    /// previous version remains usable during an upgrade.
    /// </summary>
    public static bool TryMigratePortableData(string targetDirectory, string sourceDirectory) =>
        TryCopyProfileData(
            targetDirectory,
            sourceDirectory,
            PortableMigratedMarkerName,
            deleteSource: false,
            "已将旧版本便携数据复制到当前安装目录（旧目录保留）。");

    private static bool TryCopyProfileData(
        string targetDirectory,
        string sourceDirectory,
        string markerName,
        bool deleteSource,
        string successMessage)
    {
        if (string.Equals(
                System.IO.Path.GetFullPath(targetDirectory).TrimEnd(System.IO.Path.DirectorySeparatorChar),
                System.IO.Path.GetFullPath(sourceDirectory).TrimEnd(System.IO.Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string marker = System.IO.Path.Combine(targetDirectory, markerName);
        if (File.Exists(marker))
        {
            if (deleteSource)
            {
                TryDeleteLegacyDirectory(sourceDirectory);
            }

            return true;
        }

        if (!Directory.Exists(sourceDirectory))
        {
            return true;
        }

        string? error = null;
        try
        {
            Directory.CreateDirectory(targetDirectory);
            foreach (string folderName in new[] { "models", "logs" })
            {
                string source = System.IO.Path.Combine(sourceDirectory, folderName);
                if (Directory.Exists(source))
                {
                    CopyDirectoryWithoutOverwrite(source, System.IO.Path.Combine(targetDirectory, folderName));
                }
            }

            foreach (string file in Directory.EnumerateFiles(sourceDirectory))
            {
                string name = System.IO.Path.GetFileName(file);
                string destination = System.IO.Path.Combine(targetDirectory, name);
                if (File.Exists(destination))
                {
                    continue;
                }

                CopyFileIfMissing(file, destination);
            }

            RewriteMigratedModelPaths(sourceDirectory, targetDirectory);
            File.WriteAllText(marker, DateTimeOffset.Now.ToString("O"));
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        if (error is not null)
        {
            TryAppendMigrationLog(targetDirectory, "旧数据迁移失败：" + error);
            // Leave the old profile in place so a later launch can retry. The app continues with
            // whatever data is already in the install folder.
            return false;
        }

        TryAppendMigrationLog(targetDirectory, successMessage);
        if (deleteSource)
        {
            TryDeleteLegacyDirectory(sourceDirectory);
        }

        return true;
    }

    private static string? FindPreviousPortableProfile()
    {
        string? parent = Directory.GetParent(InstallDirectory)?.FullName;
        if (string.IsNullOrWhiteSpace(parent))
        {
            return null;
        }

        string currentInstall = System.IO.Path.GetFullPath(InstallDirectory)
            .TrimEnd(System.IO.Path.DirectorySeparatorChar);
        string userDirectoryName = GetUserFolderName();
        string? best = null;
        DateTime bestWriteTime = DateTime.MinValue;
        try
        {
            // Matches both the rebranded ScreenLingoG-* folders and the old ScreenLingo-* folders,
            // so users upgrading from the original ScreenLingo portable builds keep their data.
            foreach (string candidate in Directory.EnumerateDirectories(parent, LegacyAppFolderName + "*", SearchOption.TopDirectoryOnly))
            {
                if (string.Equals(
                        System.IO.Path.GetFullPath(candidate).TrimEnd(System.IO.Path.DirectorySeparatorChar),
                        currentInstall,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string profile = System.IO.Path.Combine(candidate, "Data", "users", userDirectoryName);
                string settings = System.IO.Path.Combine(profile, "settings.json");
                if (!File.Exists(settings))
                {
                    continue;
                }

                DateTime writeTime = File.GetLastWriteTimeUtc(settings);
                if (writeTime > bestWriteTime)
                {
                    bestWriteTime = writeTime;
                    best = profile;
                }
            }
        }
        catch
        {
            return null;
        }

        return best;
    }

    private static string? TryResolvePortableDataDirectory()
    {
        string root = PortableDataRoot;
        string baseDirectory = InstallDirectory;
        try
        {
            if (Directory.Exists(root))
            {
                if (!CanWriteDirectory(root))
                {
                    return null;
                }
            }
            else
            {
                if (!CanWriteDirectory(baseDirectory))
                {
                    return null;
                }

                Directory.CreateDirectory(root);
            }

            string userDirectory = System.IO.Path.Combine(root, "users", GetUserFolderName());
            Directory.CreateDirectory(userDirectory);
            return CanWriteDirectory(userDirectory) ? userDirectory : null;
        }
        catch
        {
            return null;
        }
    }

    private static string GetUserFolderName()
    {
        string name = Environment.UserName;
        if (string.IsNullOrWhiteSpace(name))
        {
            name = "user";
        }

        char[] invalid = System.IO.Path.GetInvalidFileNameChars();
        string safe = new string(name.Select(c => invalid.Contains(c) || c == '.' ? '_' : c).ToArray()).Trim();
        return string.IsNullOrEmpty(safe) ? "user" : safe;
    }

    private static bool CanWriteDirectory(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string probe = System.IO.Path.Combine(
                directory,
                ".screenlingog-write-test-" + Guid.NewGuid().ToString("N"));
            using (File.Create(probe, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void CopyDirectoryWithoutOverwrite(string sourceDirectory, string targetDirectory)
    {
        foreach (string file in Directory.EnumerateFiles(sourceDirectory))
        {
            string destination = System.IO.Path.Combine(targetDirectory, System.IO.Path.GetFileName(file));
            if (!File.Exists(destination))
            {
                CopyFileIfMissing(file, destination);
            }
        }

        foreach (string directory in Directory.EnumerateDirectories(sourceDirectory))
        {
            CopyDirectoryWithoutOverwrite(
                directory,
                System.IO.Path.Combine(targetDirectory, System.IO.Path.GetFileName(directory)));
        }
    }

    private static void RewriteMigratedModelPaths(string legacyDirectory, string targetDirectory)
    {
        string targetModelsJson = System.IO.Path.Combine(targetDirectory, "models.json");
        string legacyModelsRoot = System.IO.Path.Combine(legacyDirectory, "models");
        string targetModelsRoot = System.IO.Path.Combine(targetDirectory, "models");
        if (!File.Exists(targetModelsJson) || !Directory.Exists(legacyModelsRoot))
        {
            return;
        }

        string json = File.ReadAllText(targetModelsJson);
        string legacyPrefix = System.IO.Path.GetFullPath(legacyModelsRoot).TrimEnd(System.IO.Path.DirectorySeparatorChar) +
                              System.IO.Path.DirectorySeparatorChar;
        string targetPrefix = System.IO.Path.GetFullPath(targetModelsRoot).TrimEnd(System.IO.Path.DirectorySeparatorChar) +
                              System.IO.Path.DirectorySeparatorChar;

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch
        {
            return;
        }

        if (root?["models"] is not JsonArray models)
        {
            return;
        }

        foreach (JsonNode? node in models)
        {
            if (node is not JsonObject model)
            {
                continue;
            }

            if (model["path"] is JsonValue pathValue &&
                pathValue.TryGetValue<string>(out string? path))
            {
                model["path"] = RewritePath(path, legacyPrefix, targetPrefix);
            }

            if (model["shardPaths"] is JsonArray shards)
            {
                for (int i = 0; i < shards.Count; i++)
                {
                    if (shards[i] is JsonValue shardValue &&
                        shardValue.TryGetValue<string>(out string? shard))
                    {
                        shards[i] = RewritePath(shard, legacyPrefix, targetPrefix);
                    }
                }
            }
        }

        File.WriteAllText(targetModelsJson, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string RewritePath(string path, string legacyPrefix, string targetPrefix)
    {
        try
        {
            string fullPath = System.IO.Path.GetFullPath(path);
            if (!fullPath.StartsWith(legacyPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }

            return targetPrefix + fullPath[legacyPrefix.Length..];
        }
        catch
        {
            return path;
        }
    }

    private static void CopyFileIfMissing(string source, string destination)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(destination)!);
        File.Copy(source, destination, overwrite: false);
    }

    private static void TryDeleteLegacyDirectory(string legacyDirectory)
    {
        try
        {
            if (Directory.Exists(legacyDirectory))
            {
                Directory.Delete(legacyDirectory, recursive: true);
            }
        }
        catch
        {
            // The marker prevents retrying the copy; the next launch tries the cleanup again.
        }
    }

    private static void TryAppendMigrationLog(string targetDirectory, string message)
    {
        try
        {
            string logDirectory = System.IO.Path.Combine(targetDirectory, "logs");
            Directory.CreateDirectory(logDirectory);
            File.AppendAllText(
                System.IO.Path.Combine(logDirectory, "migration.log"),
                $"[{DateTimeOffset.Now:O}] {message}\n");
        }
        catch
        {
            // Migration diagnostics are best-effort.
        }
    }
}

public sealed class JsonFileStore<T> where T : class, new()
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string path;

    public JsonFileStore(string path)
    {
        this.path = path;
    }

    public string Path => path;

    public T Load()
    {
        try
        {
            if (!File.Exists(path))
            {
                return new T();
            }

            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<T>(json, SerializerOptions) ?? new T();
        }
        catch (Exception)
        {
            // A corrupt settings file must never prevent the app from starting. Keep the file for
            // diagnosis and fall back to defaults.
            try
            {
                if (File.Exists(path))
                {
                    File.Copy(path, path + ".bad", overwrite: true);
                }
            }
            catch
            {
                // Ignore backup failures; the default settings are already a safe fallback.
            }

            return new T();
        }
    }

    public void Save(T value)
    {
        string? directory = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string json = JsonSerializer.Serialize(value, SerializerOptions);
        string temp = path + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, path, overwrite: true);
    }
}

public static class SettingsStore
{
    public static AppSettings Load()
    {
        var store = new JsonFileStore<AppSettings>(AppPaths.SettingsPath);
        AppSettings settings = store.Load();
        settings.Normalize();
        return settings;
    }

    public static void Save(AppSettings settings)
    {
        settings.Normalize();
        new JsonFileStore<AppSettings>(AppPaths.SettingsPath).Save(settings);
    }
}
