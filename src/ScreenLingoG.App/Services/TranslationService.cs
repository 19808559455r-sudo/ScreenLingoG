using ScreenLingoG.Core;

namespace ScreenLingoG.App.Services;

public sealed class TranslationFailedException : Exception
{
    public TranslationFailedException(string message, Exception? inner = null, bool validationFailure = false) : base(message, inner)
    {
        ValidationFailure = validationFailure;
    }

    /// <summary>True when the model produced output but it failed the translation validator.</summary>
    public bool ValidationFailure { get; }
}

public sealed class TranslationService
{
    private readonly AppSettings settings;
    private readonly LlamaTextEngine engine;
    private readonly GlossaryStore glossary;
    private readonly TranslationCache cache;
    private readonly DiagnosticsService diagnostics;

    public TranslationService(
        AppSettings settings,
        LlamaTextEngine engine,
        GlossaryStore glossary,
        TranslationCache cache,
        DiagnosticsService diagnostics)
    {
        this.settings = settings;
        this.engine = engine;
        this.glossary = glossary;
        this.cache = cache;
        this.diagnostics = diagnostics;
    }

    public TranslationCache Cache => cache;

    public async Task<TranslationResponse> TranslateAsync(TranslationRequest request, CancellationToken cancellationToken)
    {
        string sourceText = TextNormalizer.Normalize(request.Text);
        if (sourceText.Length == 0)
        {
            return new TranslationResponse { SourceText = string.Empty, Skipped = true, SkipReason = "没有可翻译的文字。" };
        }

        string filteredText = sourceText;
        if (request.ApplyCodeProtection)
        {
            CodeFilterResult filter = CodeProtection.Filter(sourceText);
            if (!filter.ShouldTranslate)
            {
                return new TranslationResponse
                {
                    SourceText = sourceText,
                    Skipped = true,
                    SkipReason = filter.IsCode ? "代码保护已跳过代码。" : "无需翻译。"
                };
            }

            filteredText = TextNormalizer.Normalize(filter.Text);
        }

        if (string.IsNullOrWhiteSpace(request.ModelPath))
        {
            throw new TranslationFailedException("尚未选择翻译模型。请先在“模型”页导入 GGUF 模型。");
        }

        // Keep-original glossary terms and inline identifiers/URLs are protected as placeholders.
        ProtectedText protection = glossary.ProtectKeepOriginal(
            filteredText,
            request.SourceLanguage,
            request.TargetLanguage,
            request.ProtectCodeTokens);

        if (!protection.HasTextOutsidePlaceholders)
        {
            return new TranslationResponse
            {
                SourceText = sourceText,
                Skipped = true,
                SkipReason = "内容全部为需要保留的原文。"
            };
        }

        IReadOnlyList<GlossaryEntry> matches = glossary.FindMatches(filteredText, request.SourceLanguage, request.TargetLanguage);
        PromptPair prompt = TranslationPrompt.Build(
            protection.Text,
            request.SourceLanguage,
            request.TargetLanguage,
            matches,
            CombineInstructions(settings.ModelRuntime.SystemPrompt, request.SystemPromptOverride));

        string cacheKey = TranslationCache.BuildKey(
            sourceText + "\u001f" + protection.Text,
            request.SourceLanguage,
            request.TargetLanguage,
            request.ModelId,
            request.GlossaryVersion,
            prompt.SystemPrompt,
            $"ctx={settings.ModelRuntime.ContextSize};temp={settings.ModelRuntime.Temperature:0.###}");

        if (request.UseCache && cache.TryGet(cacheKey, out string cached))
        {
            diagnostics.CacheHit();
            return new TranslationResponse
            {
                SourceText = sourceText,
                PreparedText = protection.Text,
                TranslatedText = cached,
                FromCache = true,
                AppliedGlossary = matches,
                Metrics = new TranslationMetrics(TimeSpan.Zero, TimeSpan.Zero, 0, 0)
            };
        }

        if (request.UseCache)
        {
            diagnostics.CacheMiss();
        }

        diagnostics.SetTranslationModel(request.ModelName ?? request.ModelId);
        diagnostics.SetEngineBackend(settings.ModelRuntime.GpuLayerCount > 0 ? "CUDA 优先，CPU 自动回退" : "CPU");

        string? finalProtected = null;
        GenerationResult? lastGeneration = null;
        ValidationResult? lastValidation = null;
        string? lastCleaned = null;
        IReadOnlyList<string> warnings = [];
        string extraHint = string.Empty;

        for (int attempt = 0; attempt < 2; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (attempt == 1 &&
                protection.Placeholders.Count == 0 &&
                matches.Count == 0 &&
                TextNormalizer.TrySplitCamelCaseToken(filteredText, out string splitText))
            {
                prompt = TranslationPrompt.Build(
                    splitText,
                    request.SourceLanguage,
                    request.TargetLanguage,
                    matches,
                    CombineInstructions(settings.ModelRuntime.SystemPrompt, request.SystemPromptOverride));
                extraHint = string.IsNullOrWhiteSpace(extraHint)
                    ? "The source is one joined English title. Translate each English word into the target language and do not repeat the joined title."
                    : extraHint + " The source is one joined English title; split the English words and translate them into the target language.";
            }

            string systemPrompt = prompt.SystemPrompt;
            if (extraHint.Length > 0)
            {
                systemPrompt += "\n\nCorrection required: " + extraHint + " Output only the translation.";
            }

            var generationRequest = new GenerationRequest
            {
                ModelId = request.ModelId,
                ModelPath = request.ModelPath,
                ShardPaths = request.ShardPaths,
                SystemPrompt = systemPrompt,
                UserPrompt = prompt.UserPrompt,
                MaxTokens = request.MaxOutputTokens,
                Temperature = request.Temperature,
                StopWords = request.StopWords
            };

            GenerationResult generation;
            try
            {
                generation = await engine.GenerateAsync(generationRequest, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (ModelLoadException ex)
            {
                diagnostics.TranslationFailed();
                diagnostics.Error(ex.Message);
                throw new TranslationFailedException(ex.Message, ex);
            }
            catch (Exception ex)
            {
                diagnostics.TranslationFailed();
                diagnostics.Error("模型推理失败：" + ex.Message);
                throw new TranslationFailedException("模型推理失败：" + ex.Message, ex);
            }

            lastGeneration = generation;
            diagnostics.TranslationCompleted(
                generation.Metrics.TotalDuration.TotalMilliseconds,
                generation.Metrics.FirstTokenLatency.TotalMilliseconds,
                generation.Metrics.TokensPerSecond);

            string cleaned = TranslationValidator.CleanOutput(generation.Text);
            if (Environment.GetEnvironmentVariable("SCREENLINGO_DEBUG_LLM") == "1")
            {
                Console.Error.WriteLine($"[ScreenLingoG][llm attempt {attempt + 1}] len={cleaned.Length} " +
                                        cleaned.Replace("\r", "\\r").Replace("\n", "\\n"));
            }

            lastCleaned = cleaned;
            lastValidation = TranslationValidator.Validate(filteredText, cleaned, request.TargetLanguage, protection, matches);
            warnings = lastValidation.Warnings;

            if (lastValidation.IsValid)
            {
                finalProtected = cleaned;
                break;
            }

            extraHint = lastValidation.FailureReason ?? "译文格式不正确。";
        }

        if (finalProtected is null)
        {
            diagnostics.TranslationFailed();
            string reason = lastValidation?.FailureReason ?? "模型没有返回可用译文。";
            const string fallback = "本次未采用该模型输出。";
            diagnostics.Error(fallback + reason);
            throw new TranslationFailedException(
                $"{fallback}{reason} 可在“模型”页尝试其他模型，或在“屏幕翻译 → 语言与过滤”中关闭代码保护后重试。",
                validationFailure: true);
        }

        string finalText = protection.Restore(finalProtected);
        if (request.UseCache)
        {
            cache.Set(cacheKey, finalText);
        }

        return new TranslationResponse
        {
            SourceText = sourceText,
            PreparedText = protection.Text,
            TranslatedText = finalText,
            FromCache = false,
            AppliedGlossary = matches,
            Metrics = lastGeneration?.Metrics ?? new TranslationMetrics(TimeSpan.Zero, TimeSpan.Zero, 0, 0),
            Warnings = warnings
        };
    }

    /// <summary>
    /// A multi-line translation can pass the validator while still containing a few copied-through
    /// names. Repair only those lines, first with one batched request and then line by line. This
    /// runs for screen/screenshot text and is intentionally not part of manual translation.
    /// </summary>
    public async Task<string> RepairLineCoverageAsync(
        TranslationRequest template,
        string sourceText,
        string translatedText,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> preservedTerms = glossary.Entries
            .Where(entry => entry.Enabled && entry.KeepOriginal && !string.IsNullOrWhiteSpace(entry.Source) &&
                            (entry.SourceLanguage is null || entry.SourceLanguage == template.SourceLanguage) &&
                            (entry.TargetLanguage is null || entry.TargetLanguage == template.TargetLanguage))
            .Select(entry => entry.Source)
            .ToArray();

        IReadOnlyList<int> residual = TranslationCoverage.FindResidualSourceLines(
            sourceText,
            translatedText,
            template.SourceLanguage,
            template.TargetLanguage,
            preservedTerms);
        if (residual.Count == 0)
        {
            return translatedText;
        }

        string[] sourceLines = SplitCoverageLines(sourceText);
        string[] translatedLines = SplitCoverageLines(translatedText);
        if (sourceLines.Length != translatedLines.Length)
        {
            return translatedText;
        }

        if (Environment.GetEnvironmentVariable("SCREENLINGO_DEBUG_COVERAGE") == "1")
        {
            Console.Error.WriteLine(
                $"[coverage] residual={residual.Count}/{sourceLines.Length}: " +
                string.Join(" | ", residual.Select(index => sourceLines[index].Trim())));
        }

        string batchSource = string.Join("\n", residual.Select(index => sourceLines[index].Trim()));
        if (!string.IsNullOrWhiteSpace(batchSource))
        {
            try
            {
                TranslationResponse batch = await TranslateAsync(
                        CloneForCoverage(template, batchSource, BuildResidualBatchInstruction(template.TargetLanguage)),
                        cancellationToken)
                    .ConfigureAwait(false);
                if (!batch.Skipped && !string.IsNullOrWhiteSpace(batch.TranslatedText))
                {
                    string[] batchLines = SplitCoverageLines(batch.TranslatedText);
                    if (batchLines.Length == residual.Count)
                    {
                        for (int i = 0; i < residual.Count; i++)
                        {
                            if (TranslationValidator.HasTargetScript(batchLines[i], template.TargetLanguage))
                            {
                                translatedLines[residual[i]] = batchLines[i].Trim();
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // A failed coverage attempt must never break the normal screen translation. The
                // per-line pass below gets another chance, and the source line remains visible if
                // both attempts fail.
            }
        }

        residual = TranslationCoverage.FindResidualSourceLines(
            sourceText,
            string.Join("\n", translatedLines),
            template.SourceLanguage,
            template.TargetLanguage,
            preservedTerms);
        foreach (int index in residual)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string line = sourceLines[index].Trim();
            if (line.Length == 0)
            {
                continue;
            }

            try
            {
                TranslationResponse single = await TranslateAsync(
                        CloneForCoverage(template, line, BuildResidualSingleInstruction(template.TargetLanguage)),
                        cancellationToken)
                    .ConfigureAwait(false);
                string replacement = single.TranslatedText.Trim();
                if (!single.Skipped &&
                    !string.IsNullOrWhiteSpace(replacement) &&
                    !replacement.Contains('\n') &&
                    TranslationValidator.HasTargetScript(replacement, template.TargetLanguage))
                {
                    translatedLines[index] = replacement;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // Keep the original line on a failed individual attempt.
            }
        }

        return string.Join("\n", translatedLines);
    }

    private static TranslationRequest CloneForCoverage(
        TranslationRequest template,
        string text,
        string instruction) => new()
    {
        Text = text,
        SourceLanguage = template.SourceLanguage,
        TargetLanguage = template.TargetLanguage,
        ModelId = template.ModelId,
        ModelPath = template.ModelPath,
        ModelName = template.ModelName,
        ShardPaths = template.ShardPaths,
        GlossaryVersion = template.GlossaryVersion,
        ApplyCodeProtection = template.ApplyCodeProtection,
        ProtectCodeTokens = template.ProtectCodeTokens,
        UseCache = true,
        IsFromScreenshot = template.IsFromScreenshot,
        MaxOutputTokens = template.MaxOutputTokens,
        Temperature = template.Temperature,
        SystemPromptOverride = instruction,
        StopWords = template.StopWords,
        MaxCharacters = template.MaxCharacters
    };

    private static string BuildResidualBatchInstruction(Language targetLanguage) =>
        targetLanguage switch
        {
            Language.Chinese =>
                "These are player names or short on-screen lines. Translate or transliterate every line " +
                "into Chinese. If a line is a name, transliterate it into Chinese characters. Keep digits " +
                "and punctuation. Examples: PlayerOne -> 玩家一号, CoolGuy99 -> 酷盖99, TheSlayer.. -> 这杀手... " +
                "Output exactly one line per source line, in the same order, with no commentary.",
            Language.Japanese =>
                "These are player names or short on-screen lines. Translate or transliterate every line " +
                "into Japanese. If a line is a name, transliterate it into Japanese characters. Keep digits " +
                "and punctuation. Output exactly one line per source line, in the same order, with no commentary.",
            Language.Russian =>
                "These are player names or short on-screen lines. Translate or transliterate every line " +
                "into Russian. If a line is a name, transliterate it into Cyrillic. Keep digits and punctuation. " +
                "Output exactly one line per source line, in the same order, with no commentary.",
            _ =>
                "Translate every source line into the target language. Do not copy source-language names " +
                "untranslated; transliterate them when needed. Output exactly one line per source line."
        };

    private static string BuildResidualSingleInstruction(Language targetLanguage) =>
        targetLanguage switch
        {
            Language.Chinese =>
                "This is a player name or a short on-screen line. Translate or transliterate it into " +
                "Chinese characters. Do not copy English words. Keep digits and punctuation. Output only " +
                "the translation.",
            Language.Japanese =>
                "This is a player name or a short on-screen line. Translate or transliterate it into " +
                "Japanese characters. Do not copy English words. Keep digits and punctuation. Output only " +
                "the translation.",
            Language.Russian =>
                "This is a player name or a short on-screen line. Translate or transliterate it into " +
                "Russian Cyrillic. Do not copy English words. Keep digits and punctuation. Output only " +
                "the translation.",
            _ =>
                "Translate this line into the target language. Do not copy source-language names. " +
                "Output only the translation."
        };

    private static string[] SplitCoverageLines(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    private static string CombineInstructions(string configured, string overrideInstructions)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(configured))
        {
            parts.Add(configured.Trim());
        }

        if (!string.IsNullOrWhiteSpace(overrideInstructions))
        {
            parts.Add(overrideInstructions.Trim());
        }

        return string.Join("\n", parts);
    }

    public void InvalidateCache()
    {
        cache.Clear();
    }
}
