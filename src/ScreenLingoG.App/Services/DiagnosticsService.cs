namespace ScreenLingoG.App.Services;

public sealed record DiagnosticsSnapshot
{
    public long FramesCaptured { get; init; }
    public long FrameChanges { get; init; }
    public long FrameSkips { get; init; }
    public long OcrRuns { get; init; }
    public long OcrLines { get; init; }
    public long TranslationCalls { get; init; }
    public long TranslationFailures { get; init; }
    public long CacheHits { get; init; }
    public long CacheMisses { get; init; }
    public double LastOcrMilliseconds { get; init; }
    public double LastTranslateMilliseconds { get; init; }
    public double LastFirstTokenMilliseconds { get; init; }
    public double LastTokensPerSecond { get; init; }
    public string? LastError { get; init; }
    public DateTimeOffset? LastErrorAt { get; init; }
    public string CaptureMode { get; init; } = "远程兼容";
    public string TargetWindow { get; init; } = "未选择";
    public string OcrModel { get; init; } = "未加载";
    public string TranslationModel { get; init; } = "未选择";
    public string EngineBackend { get; init; } = "CUDA / CPU 自动";
    public string RemoteVisibility { get; init; } = "普通置顶窗口";
    public bool IsRunning { get; init; }
    public bool IsPaused { get; init; }
    public int QueueLength { get; init; }
}

public sealed class DiagnosticsService
{
    private readonly object gate = new();
    private long framesCaptured;
    private long frameChanges;
    private long frameSkips;
    private long ocrRuns;
    private long ocrLines;
    private long translationCalls;
    private long translationFailures;
    private long cacheHits;
    private long cacheMisses;
    private double lastOcrMs;
    private double lastTranslateMs;
    private double lastFirstTokenMs;
    private double lastTokensPerSecond;
    private string? lastError;
    private DateTimeOffset? lastErrorAt;
    private string captureMode = "远程兼容（当前活动窗口）";
    private string targetWindow = "未选择";
    private string ocrModel = "未加载";
    private string translationModel = "未选择";
    private string engineBackend = "CUDA / CPU 自动回退";
    private string remoteVisibility = "普通置顶窗口（不排除远程捕获）";
    private bool isRunning;
    private bool isPaused;
    private int queueLength;

    public void FrameCaptured() => Interlocked.Increment(ref framesCaptured);

    public void FrameChanged() => Interlocked.Increment(ref frameChanges);

    public void FrameSkipped() => Interlocked.Increment(ref frameSkips);

    public void OcrCompleted(double milliseconds, int lines)
    {
        Interlocked.Increment(ref ocrRuns);
        Interlocked.Add(ref ocrLines, lines);
        lock (gate)
        {
            lastOcrMs = milliseconds;
        }
    }

    public void TranslationCompleted(double totalMilliseconds, double firstTokenMilliseconds, double tokensPerSecond)
    {
        Interlocked.Increment(ref translationCalls);
        lock (gate)
        {
            lastTranslateMs = totalMilliseconds;
            lastFirstTokenMs = firstTokenMilliseconds;
            lastTokensPerSecond = tokensPerSecond;
        }
    }

    public void TranslationFailed()
    {
        Interlocked.Increment(ref translationFailures);
    }

    public void CacheHit()
    {
        Interlocked.Increment(ref cacheHits);
    }

    public void CacheMiss()
    {
        Interlocked.Increment(ref cacheMisses);
    }

    public void Error(string message)
    {
        lock (gate)
        {
            lastError = message;
            lastErrorAt = DateTimeOffset.Now;
        }
    }

    public void ClearError()
    {
        lock (gate)
        {
            lastError = null;
            lastErrorAt = null;
        }
    }

    public void SetCaptureMode(string value) { lock (gate) { captureMode = value; } }
    public void SetTargetWindow(string value) { lock (gate) { targetWindow = value; } }
    public void SetOcrModel(string value) { lock (gate) { ocrModel = value; } }
    public void SetTranslationModel(string value) { lock (gate) { translationModel = value; } }
    public void SetEngineBackend(string value) { lock (gate) { engineBackend = value; } }
    public void SetRemoteVisibility(string value) { lock (gate) { remoteVisibility = value; } }
    public void SetRunning(bool value) { lock (gate) { isRunning = value; } }
    public void SetPaused(bool value) { lock (gate) { isPaused = value; } }
    public void SetQueueLength(int value) { lock (gate) { queueLength = value; } }

    public DiagnosticsSnapshot Snapshot()
    {
        lock (gate)
        {
            return new DiagnosticsSnapshot
            {
                FramesCaptured = Interlocked.Read(ref framesCaptured),
                FrameChanges = Interlocked.Read(ref frameChanges),
                FrameSkips = Interlocked.Read(ref frameSkips),
                OcrRuns = Interlocked.Read(ref ocrRuns),
                OcrLines = Interlocked.Read(ref ocrLines),
                TranslationCalls = Interlocked.Read(ref translationCalls),
                TranslationFailures = Interlocked.Read(ref translationFailures),
                CacheHits = Interlocked.Read(ref cacheHits),
                CacheMisses = Interlocked.Read(ref cacheMisses),
                LastOcrMilliseconds = lastOcrMs,
                LastTranslateMilliseconds = lastTranslateMs,
                LastFirstTokenMilliseconds = lastFirstTokenMs,
                LastTokensPerSecond = lastTokensPerSecond,
                LastError = lastError,
                LastErrorAt = lastErrorAt,
                CaptureMode = captureMode,
                TargetWindow = targetWindow,
                OcrModel = ocrModel,
                TranslationModel = translationModel,
                EngineBackend = engineBackend,
                RemoteVisibility = remoteVisibility,
                IsRunning = isRunning,
                IsPaused = isPaused,
                QueueLength = queueLength
            };
        }
    }
}
