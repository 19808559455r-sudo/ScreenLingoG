using System.Diagnostics;
using LLama;
using LLama.Common;
using LLama.Native;
using LLama.Sampling;
using ScreenLingoG.Core;

namespace ScreenLingoG.App.Services;

public sealed class GenerationRequest
{
    public string ModelId { get; init; } = string.Empty;

    public string ModelPath { get; init; } = string.Empty;

    public IReadOnlyList<string> ShardPaths { get; init; } = [];

    public string SystemPrompt { get; init; } = string.Empty;

    public string UserPrompt { get; init; } = string.Empty;

    public int MaxTokens { get; init; } = 512;

    public double Temperature { get; init; } = 0.1;

    public IReadOnlyList<string> StopWords { get; init; } = [];
}

public sealed class ModelLoadException : Exception
{
    public ModelLoadException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

/// <summary>
/// LLamaSharp wrapper. One model is loaded at a time so 12 GB of VRAM is never oversubscribed by
/// two large models. Requests are serialized and can be cancelled by the stop hotkey.
/// </summary>
public sealed class LlamaTextEngine : IDisposable
{
    private readonly AppSettings settings;
    private readonly DiagnosticsService diagnostics;
    private readonly SemaphoreSlim gate = new(1, 1);
    private LLamaWeights? weights;
    private StatelessExecutor? executor;
    private string? executorSystemPrompt;
    private bool executorUsesTemplate;
    private ModelParams? modelParams;
    private string? loadedModelId;
    private string? loadedModelPath;
    private string runtimeSignature = string.Empty;
    private bool disposed;

    public LlamaTextEngine(AppSettings settings, DiagnosticsService diagnostics)
    {
        this.settings = settings;
        this.diagnostics = diagnostics;
        ConfigureNative();
    }

    public string? LoadedModelId => loadedModelId;

    public bool IsLoaded => weights is not null;

    private static readonly object NativeGate = new();
    private static bool nativeConfigured;

    private static void ConfigureNative()
    {
        lock (NativeGate)
        {
            if (nativeConfigured)
            {
                return;
            }

            // LLamaSharp detects the CUDA major version from CUDA_PATH plus version.json. Point it
            // at the CUDA 12 runtime bundled with the app so the user does not need a CUDA Toolkit.
            string bundledCudaRoot = Path.Combine(AppContext.BaseDirectory, "cuda-runtime", "v12.4");
            if (Environment.GetEnvironmentVariable("SCREENLINGO_FORCE_CPU") != "1" &&
                Directory.Exists(Path.Combine(bundledCudaRoot, "bin")) &&
                File.Exists(Path.Combine(Environment.SystemDirectory, "nvcuda.dll")))
            {
                Environment.SetEnvironmentVariable("CUDA_PATH", bundledCudaRoot);
            }

            // The CUDA backend is selected when compatible; CPU is the automatic fallback. LLamaSharp
            // does not require the user to install the CUDA Toolkit separately in this setup.
            NativeLibraryConfig.All
                .WithCuda(true)
                .WithVulkan(false)
                .WithAutoFallback(true);
            if (Environment.GetEnvironmentVariable("SCREENLINGO_LLAMA_LOG") == "1")
            {
                NativeLibraryConfig.All.WithLogCallback((level, message) =>
                    Console.Error.WriteLine($"[llama:{level}] {message}"));
            }

            nativeConfigured = true;
        }
    }

    public async Task<GenerationResult> GenerateAsync(GenerationRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ModelPath))
        {
            throw new ModelLoadException("尚未选择翻译模型。请先在“模型”页导入 GGUF 模型。");
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            cancellationToken.ThrowIfCancellationRequested();

            // Model loading, path resolution and generation are blocking native work. Run them off
            // the UI thread so a large model never freezes the interface.
            return await Task.Run(() => GenerateCoreAsync(request, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<GenerationResult> GenerateCoreAsync(GenerationRequest request, CancellationToken cancellationToken)
    {
        EnsureModelLoaded(request);
        LLamaWeights loadedWeights = weights!;
        ModelParams loadedParams = modelParams!;
        bool hasTemplate = loadedWeights.Metadata.Keys.Any(key =>
            key.Contains("chat_template", StringComparison.OrdinalIgnoreCase));

        try
        {
            // StatelessExecutor formats each user prompt from scratch with the model's chat
            // template. Unlike a stateful ChatSession this does not carry transcript state between
            // calls and reliably stops at the model's end-of-generation token.
            if (executor is null ||
                !string.Equals(executorSystemPrompt, request.SystemPrompt, StringComparison.Ordinal))
            {
                executor = new StatelessExecutor(loadedWeights, loadedParams)
                {
                    ApplyTemplate = hasTemplate,
                    SystemMessage = request.SystemPrompt
                };
                executorSystemPrompt = request.SystemPrompt;
                executorUsesTemplate = hasTemplate;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DisposeModel();
            throw new ModelLoadException("创建模型上下文失败：" + ex.Message + "\n请检查显存是否充足或降低上下文/GPU 层数。", ex);
        }

        string prompt = executorUsesTemplate
            ? request.UserPrompt
            : $"System:\n{request.SystemPrompt}\n\nUser:\n{request.UserPrompt}\n\nAssistant:\n";

        var inferenceParams = new InferenceParams
        {
            MaxTokens = Math.Max(16, request.MaxTokens),
            AntiPrompts = request.StopWords,
            SamplingPipeline = new DefaultSamplingPipeline
            {
                Temperature = (float)Math.Clamp(request.Temperature, 0.0, 2.0),
                TopP = 0.9f,
                TopK = 40,
                RepeatPenalty = 1.05f,
                Seed = (uint)Random.Shared.Next(1, int.MaxValue)
            }
        };

        if (Environment.GetEnvironmentVariable("SCREENLINGO_DEBUG_LLM") == "1")
        {
            Console.Error.WriteLine($"[ScreenLingoG][executor] template={executorUsesTemplate} promptLength={prompt.Length}");
        }

        var total = Stopwatch.StartNew();
        var firstToken = Stopwatch.StartNew();
        TimeSpan firstTokenLatency = TimeSpan.Zero;
        bool gotFirstToken = false;
        var builder = new System.Text.StringBuilder();
        LLamaPerfContextTimings timings = default;

        await foreach (string chunk in executor!.InferAsync(prompt, inferenceParams, cancellationToken).ConfigureAwait(false))
        {
            if (chunk.Length == 0)
            {
                continue;
            }

            if (executor.Context is { } activeContext)
            {
                try
                {
                    timings = activeContext.NativeHandle.GetTimings();
                }
                catch
                {
                    // Timings are best-effort; generation must not fail because of them.
                }
            }

            if (!gotFirstToken)
            {
                firstTokenLatency = firstToken.Elapsed;
                gotFirstToken = true;
            }

            builder.Append(chunk);
        }

        total.Stop();
        string text = builder.ToString();
        int outputTokens = Math.Max(0, timings.TokensEvaluated - timings.PrompTokensEvaluated);
        if (outputTokens == 0)
        {
            outputTokens = EstimateTokens(text);
        }

        double evalSeconds = timings.Eval.TotalSeconds;
        double tokensPerSecond = evalSeconds > 0.001
            ? outputTokens / evalSeconds
            : outputTokens / Math.Max(0.001, total.Elapsed.TotalSeconds);

        var metrics = new TranslationMetrics(
            total.Elapsed,
            firstTokenLatency,
            outputTokens,
            tokensPerSecond);
        return new GenerationResult(text, metrics, request.ModelId, (long)(loadedWeights.SizeInBytes));
    }

    public async Task UnloadAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            DisposeModel();
        }
        finally
        {
            gate.Release();
        }
    }

    private void EnsureModelLoaded(GenerationRequest request)
    {
        string signature = $"{settings.ModelRuntime.ContextSize}|{settings.ModelRuntime.GpuLayerCount}|{settings.ModelRuntime.BatchSize}|{settings.ModelRuntime.Threads}";
        bool same = weights is not null &&
                    string.Equals(loadedModelId, request.ModelId, StringComparison.Ordinal) &&
                    string.Equals(loadedModelPath, request.ModelPath, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(runtimeSignature, signature, StringComparison.Ordinal);
        if (same)
        {
            return;
        }

        DisposeModel();
        diagnostics.SetTranslationModel(request.ModelId);

        IReadOnlyList<string> directShards = request.ShardPaths.Count > 0
            ? request.ShardPaths.Select(Path.GetFullPath).ToArray()
            : [Path.GetFullPath(request.ModelPath)];
        Exception? directFailure = null;
        try
        {
            // The application manifest declares UTF-8 as the process active code page, so the
            // native llama.cpp loader can open Unicode (for example Chinese) model paths directly.
            // Keeping the model next to the application avoids a multi-gigabyte per-user cache.
            LoadWeightsFromPaths(directShards, request.ModelId, request.ModelPath, signature);
        }
        catch (Exception ex)
        {
            directFailure = ex;
            DisposeModel();
            if (directShards.All(IsAsciiPath))
            {
                throw new ModelLoadException(BuildLoadFailureMessage(ex), ex);
            }

            // Fallback for unusual systems where the UTF-8 manifest is unavailable: create an
            // ASCII hard-link/copy cache. This is exceptional; normal installs stay self-contained.
            try
            {
                IReadOnlyList<string> nativeShards = ModelPathResolver.ResolveForNativeLoading(
                    request.ShardPaths,
                    request.ModelPath);
                if (!nativeShards.SequenceEqual(directShards, StringComparer.OrdinalIgnoreCase))
                {
                    LoadWeightsFromPaths(nativeShards, request.ModelId, request.ModelPath, signature);
                    return;
                }
            }
            catch (Exception cacheFailure)
            {
                throw new ModelLoadException(
                    BuildLoadFailureMessage(directFailure) + "\n纯英文兼容缓存也失败：" + cacheFailure.Message,
                    cacheFailure);
            }

            throw new ModelLoadException(BuildLoadFailureMessage(directFailure), directFailure);
        }
    }

    private void LoadWeightsFromPaths(
        IReadOnlyList<string> nativeShards,
        string modelId,
        string modelPath,
        string signature)
    {
        var parameters = new ModelParams(nativeShards[0])
        {
            ContextSize = (uint)settings.ModelRuntime.ContextSize,
            GpuLayerCount = settings.ModelRuntime.GpuLayerCount,
            BatchSize = (uint)settings.ModelRuntime.BatchSize,
            Threads = settings.ModelRuntime.Threads > 0
                ? settings.ModelRuntime.Threads
                : Math.Max(1, Environment.ProcessorCount / 2)
        };

        LLamaWeights loaded = nativeShards.Count > 1
            ? LLamaWeights.LoadFromSplits(parameters, nativeShards)
            : LLamaWeights.LoadFromFile(parameters);
        weights = loaded;
        modelParams = parameters;
        loadedModelId = modelId;
        loadedModelPath = modelPath;
        runtimeSignature = signature;
        diagnostics.SetEngineBackend(settings.ModelRuntime.GpuLayerCount > 0
            ? "CUDA 优先，CPU 自动回退"
            : "CPU");
    }

    private static bool IsAsciiPath(string path) => path.All(c => c < 128);

    private static string BuildLoadFailureMessage(Exception exception) =>
        $"模型加载失败：{exception.Message}\n请确认该 GGUF 架构受当前内置 llama.cpp 支持，并检查显存是否充足。";


    private void DisposeModel()
    {
        try
        {
            weights?.Dispose();
        }
        catch
        {
            // Native cleanup failures must not block switching models or closing the app.
        }

        executor = null;
        executorSystemPrompt = null;
        executorUsesTemplate = false;
        weights = null;
        modelParams = null;
        loadedModelId = null;
        loadedModelPath = null;
    }

    private static int EstimateTokens(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        int cjk = text.Count(c => c is >= '\u3000' and <= '\u9FFF' or >= '\uAC00' and <= '\uD7AF');
        int other = text.Length - cjk;
        return Math.Max(1, cjk + (int)Math.Ceiling(other / 4.0));
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        gate.Wait();
        try
        {
            DisposeModel();
        }
        finally
        {
            gate.Release();
            gate.Dispose();
        }
    }
}
