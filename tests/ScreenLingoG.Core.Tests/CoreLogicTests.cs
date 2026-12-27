using System.Text;
using System.Text.Json;
using ScreenLingoG.Core;

namespace ScreenLingoG.Core.Tests;

public class LanguageTests
{
    [Theory]
    [InlineData("Settings", Language.English)]
    [InlineData("Einstellungen", Language.German)]
    [InlineData("Paramètres", Language.French)]
    [InlineData("Привет, как дела?", Language.Russian)]
    [InlineData("こんにちは世界", Language.Japanese)]
    [InlineData("这是一个中文句子", Language.Chinese)]
    public void Detect_RecognizesSupportedLanguages(string text, Language expected)
    {
        LanguageDetection result = LanguageDetector.Detect(text);
        Assert.Equal(expected, result.Language);
        Assert.True(result.Confidence > 0.3);
    }

    [Fact]
    public void TargetLanguageItself_IsSkipped()
    {
        Assert.False(LanguageSelector.ShouldTranslate("这是一段中文", [Language.English], Language.Chinese));
        Assert.False(LanguageSelector.ShouldTranslate("Hello world", [Language.English], Language.English));
    }

    [Fact]
    public void UnselectedSourceLanguage_IsSkipped()
    {
        Assert.False(LanguageSelector.ShouldTranslate("Привет, как дела?", [Language.English], Language.Chinese));
        Assert.True(LanguageSelector.ShouldTranslate("Привет, как дела?", [Language.English, Language.Russian], Language.Chinese));
        Assert.True(LanguageSelector.ShouldTranslate("こんにちは世界", [Language.Japanese], Language.Chinese));
    }

    [Fact]
    public void ShortLatinLabel_UsesSelectedLanguage()
    {
        Assert.True(LanguageSelector.ShouldTranslate("Settings", [Language.English], Language.Chinese));
        Assert.False(LanguageSelector.ShouldTranslate("Settings", [Language.English], Language.English));
    }

    [Fact]
    public void AmbiguousShortLabel_UsesSingleSelectedLatinSource()
    {
        Language? detected = LanguageSelector.ResolveSourceLanguage(
            "Level test",
            [Language.English],
            Language.Chinese,
            out LanguageDetection detection);

        Assert.Equal(Language.English, detected);
        Assert.Equal(Language.English, detection.Language);
    }

    [Fact]
    public void NumericHud_IsDetected()
    {
        Assert.True(TextNormalizer.IsNumericNoise("123"));
        Assert.True(TextNormalizer.IsNumericNoise("12:34"));
        Assert.True(TextNormalizer.IsNumericNoise("42%"));
        Assert.False(TextNormalizer.IsNumericNoise("Level 3"));
        Assert.False(TextNormalizer.IsNumericNoise("Version 2.1"));
    }
}

public class CodeProtectionTests
{
    [Theory]
    [InlineData("public class Player { public int Health = 100; }")]
    [InlineData("const value = items.map(x => x.id);")]
    [InlineData("Console.WriteLine(\"Hello\");")]
    [InlineData("{\n  \"name\": \"ScreenLingoG\",\n  \"enabled\": true\n}")]
    [InlineData("// Translate this comment")]
    public void CodeLike_IsDetected(string text)
    {
        Assert.True(CodeProtection.IsCodeLike(text));
    }

    [Theory]
    [InlineData("This is a normal sentence about APIs and settings.")]
    [InlineData("Download the latest version from the website.")]
    [InlineData("The player opens the inventory and reads the quest description.")]
    public void NormalProse_IsNotCode(string text)
    {
        Assert.False(CodeProtection.IsCodeLike(text));
    }

    [Fact]
    public void CodeBlock_WithComment_ExtractsOnlyComment()
    {
        const string text = "// Load the player inventory\npublic void Load()\n{\n    var items = LoadItems();\n}";
        CodeFilterResult result = CodeProtection.Filter(text);
        Assert.True(result.ShouldTranslate);
        Assert.True(result.IsCode);
        Assert.True(result.CommentsOnly);
        Assert.Equal("Load the player inventory", result.Text);
    }

    [Fact]
    public void PureCode_IsSkipped()
    {
        CodeFilterResult result = CodeProtection.Filter("var value = Compute(x);");
        Assert.False(result.ShouldTranslate);
        Assert.True(result.IsCode);
    }

    [Fact]
    public void Prose_IsReturnedUnchanged()
    {
        CodeFilterResult result = CodeProtection.Filter("Open the settings menu.");
        Assert.True(result.ShouldTranslate);
        Assert.False(result.IsCode);
        Assert.Equal("Open the settings menu.", result.Text);
    }

    [Fact]
    public void ProtectTokens_RestoresOriginalTokens()
    {
        ProtectedText protection = CodeProtection.ProtectTokens("Visit https://example.com/a and call ScreenLingoG.Translate now.");
        Assert.Contains("[[T1]]", protection.Text);
        Assert.Contains("[[T2]]", protection.Text);
        string restored = protection.Restore("访问 [[T1]] 并调用 [[T2]]。");
        Assert.Contains("https://example.com/a", restored);
        Assert.Contains("ScreenLingoG.Translate", restored);
    }
}

public class GlossaryTests
{
    [Fact]
    public void LongestTermWins_AndCaseCanBeIgnored()
    {
        var store = new GlossaryStore(Path.Combine(Path.GetTempPath(), "screenlingog-glossary-" + Guid.NewGuid().ToString("N") + ".json"));
        store.Add(new GlossaryEntry { Source = "pull", Target = "拉", SourceLanguage = Language.English, TargetLanguage = Language.Chinese });
        store.Add(new GlossaryEntry { Source = "pull request", Target = "拉取请求", SourceLanguage = Language.English, TargetLanguage = Language.Chinese });

        IReadOnlyList<GlossaryEntry> matches = store.FindMatches("Open a PULL REQUEST now.", Language.English, Language.Chinese);
        Assert.Single(matches);
        Assert.Equal("pull request", matches[0].Source);
    }

    [Fact]
    public void KeepOriginal_IsProtectedAndRestored()
    {
        var store = new GlossaryStore(Path.Combine(Path.GetTempPath(), "screenlingog-glossary-" + Guid.NewGuid().ToString("N") + ".json"));
        store.Add(new GlossaryEntry
        {
            Source = "ScreenLingoG",
            Target = "ScreenLingoG",
            SourceLanguage = Language.English,
            TargetLanguage = Language.Chinese,
            KeepOriginal = true
        });

        ProtectedText protection = store.ProtectKeepOriginal("Open ScreenLingoG settings.", Language.English, Language.Chinese);
        Assert.Contains("[[", protection.Text);
        Assert.DoesNotContain("ScreenLingoG", protection.Text);
        Assert.Contains("ScreenLingoG", protection.Restore(protection.Text + " 设置"));
    }

    [Fact]
    public void CsvRoundTrip_PreservesCoreFields()
    {
        var entries = new[]
        {
            new GlossaryEntry { Source = "quest", Target = "任务", Category = GlossaryCategory.Game, CaseSensitive = true, Enabled = true },
            new GlossaryEntry { Source = "API", Target = "API", KeepOriginal = true, Category = GlossaryCategory.Programming }
        };

        string csv = GlossaryStore.ExportCsv(entries);
        IReadOnlyList<GlossaryEntry> imported = GlossaryStore.ImportCsv(csv);
        Assert.Equal(2, imported.Count);
        Assert.Equal("quest", imported[0].Source);
        Assert.Equal(GlossaryCategory.Game, imported[0].Category);
        Assert.True(imported[0].CaseSensitive);
        Assert.True(imported[1].KeepOriginal);
    }
}

public class CacheTests
{
    [Fact]
    public void LruCache_EvictsLeastRecentlyUsed()
    {
        var cache = new TranslationCache(16);
        for (int i = 0; i < 16; i++)
        {
            cache.Set("k" + i, "v" + i);
        }

        Assert.True(cache.TryGet("k0", out _));
        cache.Set("k16", "v16");
        Assert.True(cache.TryGet("k0", out _));
        Assert.False(cache.TryGet("k1", out _));
    }

    [Fact]
    public void Key_ChangesWithModelLanguageAndGlossaryVersion()
    {
        string a = TranslationCache.BuildKey("hello", Language.English, Language.Chinese, "m1", 1, "sys", "ctx");
        string same = TranslationCache.BuildKey("hello", Language.English, Language.Chinese, "m1", 1, "sys", "ctx");
        string otherModel = TranslationCache.BuildKey("hello", Language.English, Language.Chinese, "m2", 1, "sys", "ctx");
        string otherTarget = TranslationCache.BuildKey("hello", Language.English, Language.Japanese, "m1", 1, "sys", "ctx");
        string otherGlossary = TranslationCache.BuildKey("hello", Language.English, Language.Chinese, "m1", 2, "sys", "ctx");
        Assert.Equal(a, same);
        Assert.NotEqual(a, otherModel);
        Assert.NotEqual(a, otherTarget);
        Assert.NotEqual(a, otherGlossary);
    }
}

public class GateTests
{
    private static byte[] SolidFrame(int width, int height, byte value)
    {
        byte[] bytes = new byte[width * height * 3];
        Array.Fill(bytes, value);
        return bytes;
    }

    [Fact]
    public void FrameGate_UnchangedFrame_DoesNotTriggerOcr()
    {
        int width = 320;
        int height = 180;
        byte[] frame = SolidFrame(width, height, 20);
        var gate = new FrameGate();
        Assert.True(gate.Compare(frame, width, height).Changed);
        Assert.False(gate.Compare(frame, width, height).Changed);
        Assert.False(gate.Compare(frame, width, height).Changed);
    }

    [Fact]
    public void FrameGate_ChangedPatch_ReportsBounds()
    {
        int width = 320;
        int height = 180;
        byte[] frame = SolidFrame(width, height, 20);
        var gate = new FrameGate();
        gate.Compare(frame, width, height);

        byte[] changed = (byte[])frame.Clone();
        for (int y = 90; y < 150; y++)
        {
            for (int x = 160; x < 320; x++)
            {
                int offset = (y * width + x) * 3;
                changed[offset] = 220;
                changed[offset + 1] = 220;
                changed[offset + 2] = 220;
            }
        }

        FrameDelta delta = gate.Compare(changed, width, height);
        Assert.True(delta.Changed);
        Assert.NotNull(delta.ChangedBounds);
        RectI bounds = delta.ChangedBounds!.Value;
        Assert.True(bounds.X >= 140);
        Assert.True(bounds.Y >= 80);
        Assert.True(bounds.Right <= width);
        Assert.True(bounds.Bottom <= height);
    }

    [Fact]
    public void Stabilizer_WaitsThenTriggers_ThenIgnoresSameText()
    {
        var stabilizer = new TextStabilizer();
        DateTime now = new(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);
        TimeSpan window = TimeSpan.FromMilliseconds(200);

        Assert.Equal(StabilizationState.Waiting, stabilizer.Observe("hello", now, window).State);
        Assert.Equal(StabilizationState.Waiting, stabilizer.Observe("hello", now.AddMilliseconds(100), window).State);
        Assert.Equal(StabilizationState.Triggered, stabilizer.Observe("hello", now.AddMilliseconds(210), window).State);
        Assert.Equal(StabilizationState.NoChange, stabilizer.Observe("hello", now.AddMilliseconds(500), window).State);
        Assert.Equal(StabilizationState.Waiting, stabilizer.Observe("hello world", now.AddMilliseconds(600), window).State);
    }
}

public class PromptTests
{
    [Fact]
    public void PlainText_IsSentAsUserMessage_WithoutDelimiterWrapping()
    {
        PromptPair prompt = TranslationPrompt.Build(
            "Open the settings menu.",
            Language.English,
            Language.Chinese,
            [],
            null);

        Assert.Equal("Open the settings menu.", prompt.UserPrompt);
        Assert.DoesNotContain("SCREENLINGO_SOURCE", prompt.SystemPrompt);
        Assert.DoesNotContain("[[T1]]", prompt.SystemPrompt);
    }

    [Fact]
    public void PlaceholderRule_IsIncludedWhenTextHasPlaceholders()
    {
        PromptPair prompt = TranslationPrompt.Build(
            "Keep [[T1]] exactly.",
            Language.English,
            Language.Chinese,
            [],
            null);

        Assert.Contains("[[T1]]", prompt.SystemPrompt);
    }
}

public class OcrGroupingTests
{
    [Fact]
    public void DifferentScripts_AreNotMergedIntoOneParagraph()
    {
        var lines = new[]
        {
            new OcrLine("Settings", new RectI(10, 10, 160, 40), 0.99),
            new OcrLine("Download the latest version", new RectI(10, 58, 400, 38), 0.99),
            new OcrLine("打开设置", new RectI(10, 108, 160, 40), 0.99),
            new OcrLine("Привет, как дела?", new RectI(10, 160, 280, 40), 0.99)
        };

        IReadOnlyList<OcrBlock> blocks = OcrTextGrouper.Group(lines);
        Assert.Equal(3, blocks.Count);
        Assert.Equal(2, blocks[0].Lines.Count);
        Assert.Equal("打开设置", blocks[1].Text);
        Assert.Equal("Привет, как дела?", blocks[2].Text);
    }

    [Fact]
    public void InterleavedColumns_GroupIndependently()
    {
        var lines = new[]
        {
            new OcrLine("Added new Dogtags", new RectI(500, 10, 200, 22), 0.99),
            new OcrLine("sky", new RectI(20, 20, 60, 22), 0.99),
            new OcrLine("Added a heap of new features", new RectI(500, 36, 250, 22), 0.99),
            new OcrLine("Rivrocker", new RectI(20, 46, 80, 22), 0.99),
            new OcrLine("More update notes", new RectI(500, 62, 200, 22), 0.99),
            new OcrLine("ultrablackdude", new RectI(20, 72, 100, 22), 0.99)
        };

        IReadOnlyList<OcrBlock> blocks = OcrTextGrouper.Group(lines);
        Assert.Equal(2, blocks.Count);
        OcrBlock updateBlock = Assert.Single(blocks, block => block.Lines.Any(line => line.Text.StartsWith("Added", StringComparison.Ordinal)));
        OcrBlock playerBlock = Assert.Single(blocks, block => block.Lines.Any(line => line.Text == "sky"));
        Assert.Equal(3, updateBlock.Lines.Count);
        Assert.Equal(3, playerBlock.Lines.Count);
        Assert.All(updateBlock.Lines, line => Assert.Equal(500, line.Box.X));
        Assert.All(playerBlock.Lines, line => Assert.Equal(20, line.Box.X));
    }

    [Fact]
    public void OverlappingStackedLines_AreMergedInsteadOfOverlappingTheOverlay()
    {
        var lines = new[]
        {
            new OcrLine("BRITISH", new RectI(205, 108, 80, 24), 0.99),
            new OcrLine("COUNCIL", new RectI(205, 122, 90, 28), 0.99)
        };

        IReadOnlyList<OcrBlock> blocks = OcrTextGrouper.Group(lines);
        OcrBlock block = Assert.Single(blocks);
        Assert.Equal(2, block.Lines.Count);
        Assert.Equal("BRITISH\nCOUNCIL", block.Text);
    }

    [Fact]
    public void LargeHeading_IsNotMergedIntoFollowingBodyText()
    {
        var lines = new[]
        {
            new OcrLine("v1.1.1 Released!", new RectI(500, 100, 240, 34), 0.99),
            new OcrLine("Added new Dogtags", new RectI(500, 138, 300, 22), 0.99),
            new OcrLine("Added another feature", new RectI(500, 160, 300, 22), 0.99)
        };

        IReadOnlyList<OcrBlock> blocks = OcrTextGrouper.Group(lines);
        Assert.Equal(2, blocks.Count);
        Assert.Single(blocks[0].Lines);
        Assert.Equal(2, blocks[1].Lines.Count);
    }

    [Fact]
    public void InkHeight_KeepsLargeHeadingSeparate()
    {
        var lines = new[]
        {
            new OcrLine("v1.1.1 Released!", new RectI(500, 100, 240, 34), 0.99, 26),
            new OcrLine("Added new Dogtags", new RectI(500, 138, 300, 22), 0.99, 11),
            new OcrLine("Added another feature", new RectI(500, 160, 300, 22), 0.99, 12)
        };

        IReadOnlyList<OcrBlock> blocks = OcrTextGrouper.Group(lines);
        Assert.Equal(2, blocks.Count);
        Assert.Single(blocks[0].Lines);
        Assert.Equal(2, blocks[1].Lines.Count);
    }

    [Fact]
    public void EyebrowAndTitle_StaySeparateWhenInkHeightJumps()
    {
        var lines = new[]
        {
            new OcrLine("Free resource", new RectI(181, 360, 156, 28), 0.99, 16),
            new OcrLine("English resource library", new RectI(213, 404, 312, 36), 0.99, 26)
        };

        IReadOnlyList<OcrBlock> blocks = OcrTextGrouper.Group(lines);
        Assert.Equal(2, blocks.Count);
        Assert.Equal("Free resource", blocks[0].Text);
        Assert.Equal("English resource library", blocks[1].Text);
    }

    [Fact]
    public void CheckList_LinesWithSimilarInkHeightStayTogether()
    {
        var lines = new[]
        {
            new OcrLine("✓ English learning materials", new RectI(185, 543, 252, 28), 0.99, 18),
            new OcrLine("✓ Grammar and vocabulary guides", new RectI(185, 579, 310, 28), 0.99, 18),
            new OcrLine("10,000+ activities and exercises", new RectI(209, 612, 276, 28), 0.99, 14),
            new OcrLine("✓Interactive exercises", new RectI(185, 648, 208, 28), 0.99, 18)
        };

        IReadOnlyList<OcrBlock> blocks = OcrTextGrouper.Group(lines);
        OcrBlock block = Assert.Single(blocks);
        Assert.Equal(4, block.Lines.Count);
    }

    [Fact]
    public void InkHeight_AbsorbsOcrBoxOutlierIntoParagraph()
    {
        var lines = new[]
        {
            new OcrLine("Added new Dogtags", new RectI(500, 10, 300, 22), 0.99, 12),
            new OcrLine("Added another feature", new RectI(500, 32, 300, 22), 0.99, 14),
            new OcrLine("Increased Assassin XP multiplier", new RectI(500, 54, 330, 16), 0.99, 11)
        };

        IReadOnlyList<OcrBlock> blocks = OcrTextGrouper.Group(lines);
        OcrBlock block = Assert.Single(blocks);
        Assert.Equal(3, block.Lines.Count);
    }

    [Fact]
    public void LongNameInLeftColumn_DoesNotExpandMessageBlockLeft()
    {
        // Screen capture of a long chat name: the message tail "what" is short, while the
        // speaker-name line reaches back into the message column. Appending the name would make
        // the whole message block start at the name column and cover the player names.
        var lines = new[]
        {
            new OcrLine("markiplier", new RectI(303, 20, 75, 17), 1.0),
            new OcrLine("reminder: santa is an avengers level", new RectI(303, 36, 252, 21), 1.0),
            new OcrLine("what", new RectI(308, 56, 44, 23), 1.0),
            new OcrLine("robinneub..****", new RectI(220, 78, 116, 24), 1.0),
            new OcrLine("DwagonM..", new RectI(221, 101, 85, 21), 1.0),
            new OcrLine("my daily is to get a bloody kill", new RectI(320, 124, 230, 21), 1.0)
        };

        IReadOnlyList<OcrBlock> blocks = OcrTextGrouper.Group(lines);

        OcrBlock messageBlock = Assert.Single(blocks, block => block.Lines.Any(line => line.Text == "what"));
        Assert.Equal(303, messageBlock.Box.X);
        Assert.DoesNotContain(messageBlock.Lines, line => line.Text == "robinneub..****");
        Assert.DoesNotContain(messageBlock.Lines, line => line.Text == "DwagonM..");
        Assert.Contains(blocks, block => block.Lines.Any(line => line.Text == "robinneub..****"));
        Assert.Contains(blocks, block => block.Lines.Any(line => line.Text == "my daily is to get a bloody kill"));
    }

    [Fact]
    public void SameRowColumns_AreKeptSeparate()
    {
        var lines = new[]
        {
            new OcrLine("EMPLOY..", new RectI(10, 20, 60, 22), 0.99),
            new OcrLine("drinking myself half blind", new RectI(90, 20, 240, 22), 0.99),
            new OcrLine("Goddamu..", new RectI(10, 48, 72, 22), 0.99),
            new OcrLine("Merry Christmas everyone", new RectI(90, 48, 240, 22), 0.99)
        };

        IReadOnlyList<OcrBlock> blocks = OcrTextGrouper.Group(lines);

        Assert.Equal(2, blocks.Count);
        Assert.All(blocks, block => Assert.Equal(2, block.Lines.Count));
    }
}

public class RowLineHeightNormalizerTests
{
    [Fact]
    public void SameRowLabels_ShareMedianLineHeight()
    {
        double[] heights = [22, 22, 22, 24, 28, 30, 32];
        RowTextMetric[] metrics = heights
            .Select((height, index) => new RowTextMetric(index, new RectI(index * 150, 100, 120, (int)height), height, true))
            .ToArray();

        double[] normalized = RowLineHeightNormalizer.Normalize(metrics);
        Assert.All(normalized, height => Assert.Equal(24, height));
    }

    [Fact]
    public void LessThanThreeLabels_AreNotNormalized()
    {
        RowTextMetric[] metrics =
        [
            new RowTextMetric(0, new RectI(0, 100, 120, 34), 34, true),
            new RowTextMetric(1, new RectI(300, 100, 120, 40), 40, true)
        ];

        double[] normalized = RowLineHeightNormalizer.Normalize(metrics);
        Assert.Equal([34.0, 40.0], normalized);
    }

    [Fact]
    public void MultiLineBlocks_AreNotRowNormalized()
    {
        RowTextMetric[] metrics =
        [
            new RowTextMetric(0, new RectI(0, 100, 400, 90), 40, false),
            new RowTextMetric(1, new RectI(500, 100, 100, 22), 22, true),
            new RowTextMetric(2, new RectI(700, 100, 100, 22), 22, true),
            new RowTextMetric(3, new RectI(900, 100, 100, 28), 28, true)
        ];

        double[] normalized = RowLineHeightNormalizer.Normalize(metrics);
        Assert.Equal(40, normalized[0]);
        Assert.Equal(22, normalized[1]);
        Assert.Equal(22, normalized[2]);
        Assert.Equal(22, normalized[3]);
    }
}

public class TextNormalizerTests
{
    [Fact]
    public void PreserveLines_KeepsLineBreaksAndCollapsesSpaces()
    {
        string normalized = TextNormalizer.Normalize("  Free resource  \r\n\tEnglish resource library \n\n\n next  ");
        Assert.Equal("Free resource\nEnglish resource library\n\nnext", normalized);
    }

    [Theory]
    [InlineData("LearnEnglish", "Learn English")]
    [InlineData("PowerPoint", "Power Point")]
    public void CamelCaseToken_IsSplitForRetry(string source, string expected)
    {
        Assert.True(TextNormalizer.TrySplitCamelCaseToken(source, out string split));
        Assert.Equal(expected, split);
    }

    [Theory]
    [InlineData("English")]
    [InlineData("HTTP Server")]
    [InlineData("GitHub")]
    [InlineData("OpenAI")]
    [InlineData("Learn English")]
    public void CamelCaseToken_DoesNotSplitOrdinaryOrShortText(string source)
    {
        Assert.False(TextNormalizer.TrySplitCamelCaseToken(source, out _));
    }

    [Theory]
    [InlineData("X", true)]
    [InlineData("ф", true)]
    [InlineData("12:30", true)]
    [InlineData("Open", false)]
    [InlineData("A title", false)]
    public void TrivialUiText_IsDetected(string source, bool expected)
    {
        Assert.Equal(expected, TextNormalizer.IsTrivialUiText(source));
    }

    [Theory]
    [InlineData("OpoaC", 0.53, true)]
    [InlineData("O0AO", 0.53, true)]
    [InlineData("sky", 0.53, false)]
    [InlineData("Mommy", 0.53, false)]
    [InlineData("TiloByte", 0.53, true)]
    [InlineData("TiloByte", 0.90, false)]
    [InlineData("LearnEnglish", 0.90, false)]
    [InlineData("LearnEnglish", 0.53, false)]
    public void LikelyIconNoise_IsDetected(string source, double confidence, bool expected)
    {
        Assert.Equal(expected, TextNormalizer.IsLikelyIconNoise(source, confidence));
    }
}

public class TranslationCoverageTests
{
    [Fact]
    public void UntranslatedNameLines_AreReported()
    {
        string source = "Bolt056\nEnassu\nmadhatte..\nThe Zoink..\nDuckboy";
        string translated = "Bolt056\nEnassu\n疯了..\n这 Zoink..\nDuckboy";

        IReadOnlyList<int> residual = TranslationCoverage.FindResidualSourceLines(
            source,
            translated,
            Language.English,
            Language.Chinese);

        Assert.Equal([0, 1, 3, 4], residual);
    }

    [Fact]
    public void FullyTranslatedNames_AreNotReported()
    {
        IReadOnlyList<int> residual = TranslationCoverage.FindResidualSourceLines(
            "Bolt056\nThe Zoink..",
            "博尔特056\n这佐因克..",
            Language.English,
            Language.Chinese);

        Assert.Empty(residual);
    }

    [Fact]
    public void VersionsAndUrls_AreIgnored()
    {
        IReadOnlyList<int> residual = TranslationCoverage.FindResidualSourceLines(
            "v1.1.1 Released!\nVisit https://example.com",
            "v1.1.1 已发布！\n访问 https://example.com",
            Language.English,
            Language.Chinese);

        Assert.Empty(residual);
    }

    [Fact]
    public void KeepOriginalTerms_AreIgnored()
    {
        IReadOnlyList<int> residual = TranslationCoverage.FindResidualSourceLines(
            "ScreenLingoG",
            "ScreenLingoG",
            Language.English,
            Language.Chinese,
            ["ScreenLingoG"]);

        Assert.Empty(residual);
    }

    [Fact]
    public void DifferentLineCounts_CannotBeMapped()
    {
        IReadOnlyList<int> residual = TranslationCoverage.FindResidualSourceLines(
            "Bolt056\nEnassu",
            "博尔特056",
            Language.English,
            Language.Chinese);

        Assert.Empty(residual);
    }

    [Fact]
    public void LatinTargets_AreNotResidualChecked()
    {
        IReadOnlyList<int> residual = TranslationCoverage.FindResidualSourceLines(
            "Bolt056",
            "Bolt056",
            Language.English,
            Language.German);

        Assert.Empty(residual);
    }
}

public class PortableDataMigrationTests
{
    [Fact]
    public void LegacyProfile_IsCopiedIntoInstallDataAndRemoved()
    {
        string root = CreateTempRoot();
        try
        {
            string target = Path.Combine(root, "install", "Data");
            string legacy = Path.Combine(root, "local", "ScreenLingoG");
            Directory.CreateDirectory(legacy);
            File.WriteAllText(Path.Combine(legacy, "settings.json"), "{\"version\":1}");
            File.WriteAllText(Path.Combine(legacy, "glossary.json"), "{}");
            Directory.CreateDirectory(Path.Combine(legacy, "models", "my-model"));
            File.WriteAllText(Path.Combine(legacy, "models", "my-model", "part.gguf"), "model");
            Directory.CreateDirectory(Path.Combine(legacy, "logs"));
            File.WriteAllText(Path.Combine(legacy, "logs", "error.log"), "log");
            Directory.CreateDirectory(Path.Combine(legacy, "native-model-cache", "hash"));
            File.WriteAllText(Path.Combine(legacy, "native-model-cache", "hash", "model.gguf"), "cache");

            AppPaths.TryMigrateLegacyData(target, legacy);

            Assert.True(File.Exists(Path.Combine(target, "settings.json")));
            Assert.True(File.Exists(Path.Combine(target, "glossary.json")));
            Assert.True(File.Exists(Path.Combine(target, "models", "my-model", "part.gguf")));
            Assert.True(File.Exists(Path.Combine(target, "logs", "error.log")));
            Assert.False(File.Exists(Path.Combine(target, "native-model-cache", "hash", "model.gguf")));
            Assert.True(File.Exists(Path.Combine(target, ".migrated-from-localappdata")));
            Assert.False(Directory.Exists(legacy));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void ExistingInstallData_IsNotOverwrittenByOlderProfile()
    {
        string root = CreateTempRoot();
        try
        {
            string target = Path.Combine(root, "install", "Data");
            string legacy = Path.Combine(root, "local", "ScreenLingoG");
            Directory.CreateDirectory(target);
            Directory.CreateDirectory(legacy);
            File.WriteAllText(Path.Combine(target, "settings.json"), "new");
            File.WriteAllText(Path.Combine(legacy, "settings.json"), "old");
            File.WriteAllText(Path.Combine(legacy, "glossary.json"), "new-import");

            AppPaths.TryMigrateLegacyData(target, legacy);

            Assert.Equal("new", File.ReadAllText(Path.Combine(target, "settings.json")));
            Assert.Equal("new-import", File.ReadAllText(Path.Combine(target, "glossary.json")));
            Assert.False(Directory.Exists(legacy));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void AlreadyMigratedProfile_OnlyCleansOldDirectory()
    {
        string root = CreateTempRoot();
        try
        {
            string target = Path.Combine(root, "install", "Data");
            string legacy = Path.Combine(root, "local", "ScreenLingoG");
            Directory.CreateDirectory(target);
            Directory.CreateDirectory(legacy);
            File.WriteAllText(Path.Combine(target, ".migrated-from-localappdata"), "done");
            File.WriteAllText(Path.Combine(target, "settings.json"), "kept");
            File.WriteAllText(Path.Combine(legacy, "settings.json"), "old");

            AppPaths.TryMigrateLegacyData(target, legacy);

            Assert.Equal("kept", File.ReadAllText(Path.Combine(target, "settings.json")));
            Assert.False(Directory.Exists(legacy));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void MigrationMarker_UsesInstallDataLayout()
    {
        string root = CreateTempRoot();
        try
        {
            string target = Path.Combine(root, "install", "Data");
            string legacy = Path.Combine(root, "local", "ScreenLingoG");
            Directory.CreateDirectory(legacy);
            File.WriteAllText(Path.Combine(legacy, "settings.json"), "{}");

            AppPaths.TryMigrateLegacyData(target, legacy);

            Assert.True(File.Exists(Path.Combine(target, "settings.json")));
            Assert.Contains("已将旧用户数据迁入安装目录", File.ReadAllText(Path.Combine(target, "logs", "migration.log")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void PreviousPortableProfile_IsCopiedWithoutDeletingOldInstall()
    {
        string root = CreateTempRoot();
        try
        {
            string target = Path.Combine(root, "new", "Data");
            string source = Path.Combine(root, "old", "ScreenLingoG-0.5.0-win-x64", "Data");
            Directory.CreateDirectory(source);
            Directory.CreateDirectory(Path.Combine(source, "models", "imported"));
            File.WriteAllText(Path.Combine(source, "models", "imported", "part.gguf"), "model");
            File.WriteAllText(Path.Combine(source, "settings.json"), "{\"version\":1}");
            File.WriteAllText(Path.Combine(source, "glossary.json"), "{\"entries\":[]}");

            bool migrated = AppPaths.TryMigratePortableData(target, source);

            Assert.True(migrated);
            Assert.True(File.Exists(Path.Combine(target, "settings.json")));
            Assert.True(File.Exists(Path.Combine(target, "models", "imported", "part.gguf")));
            Assert.True(File.Exists(Path.Combine(target, ".migrated-from-portable-data")));
            Assert.True(Directory.Exists(source));
            Assert.True(File.Exists(Path.Combine(source, "settings.json")));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void ImportedModelPaths_AreRewrittenIntoInstallData()
    {
        string root = CreateTempRoot();
        try
        {
            string target = Path.Combine(root, "install", "Data");
            string legacy = Path.Combine(root, "local", "ScreenLingoG");
            string legacyModel = Path.Combine(legacy, "models", "imported", "part.gguf");
            Directory.CreateDirectory(Path.GetDirectoryName(legacyModel)!);
            File.WriteAllText(legacyModel, "model");
            string modelsJson = JsonSerializer.Serialize(new
            {
                models = new[]
                {
                    new
                    {
                        id = "imported",
                        path = legacyModel,
                        shardPaths = new[] { legacyModel }
                    }
                }
            });
            File.WriteAllText(Path.Combine(legacy, "models.json"), modelsJson);

            AppPaths.TryMigrateLegacyData(target, legacy);

            using JsonDocument migrated = JsonDocument.Parse(File.ReadAllText(Path.Combine(target, "models.json")));
            JsonElement model = migrated.RootElement.GetProperty("models")[0];
            string expected = Path.Combine(target, "models", "imported", "part.gguf");
            Assert.Equal(expected, model.GetProperty("path").GetString());
            Assert.Equal(expected, model.GetProperty("shardPaths")[0].GetString());
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static string CreateTempRoot() =>
        Path.Combine(Path.GetTempPath(), "ScreenLingoG.Tests." + Guid.NewGuid().ToString("N"));

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Best-effort test cleanup.
        }
    }
}

public class TranslationLayoutTests
{
    [Fact]
    public void PreserveBulletLines_RestoresChecksDroppedByModel()
    {
        string source = "✓ English learning materials\n✓ Grammar and vocabulary guides\n✓ 10,000+ activities and exercises\n✓ Interactive exercises";
        string translation = "✓ 英语学习资料\n语法与词汇指南\n10,000+ 活动与练习\n互动练习";

        string result = TranslationLayout.PreserveBulletLines(source, translation);

        Assert.Equal("✓ 英语学习资料\n✓ 语法与词汇指南\n✓ 10,000+ 活动与练习\n✓ 互动练习", result);
    }

    [Fact]
    public void PreserveBulletLines_KeepsUnbulletedContinuationLines()
    {
        string source = "✓ Flexible learning – choose your time, teacher and topic\nand topic\n✓ Join online group or private classes 24/7";
        string translation = "✓ 灵活学习——选择您的时间、老师和主题\n和主题\n加入在线小组或私教课程";

        string result = TranslationLayout.PreserveBulletLines(source, translation);

        Assert.Equal("✓ 灵活学习——选择您的时间、老师和主题\n和主题\n✓ 加入在线小组或私教课程", result);
    }

    [Fact]
    public void PreserveBulletLines_DoesNotGuessWhenLineCountsDiffer()
    {
        string source = "✓ First item\n✓ Second item";
        string translation = "✓ 第一项 第二项";

        Assert.Equal(translation, TranslationLayout.PreserveBulletLines(source, translation));
    }

    [Fact]
    public void PreserveBulletLines_RemovesEmptyLeftoverCheckRow()
    {
        string source = "First line\nSecond line\nThird line";
        string translation = "第一行\n✓\n第三行";

        Assert.Equal("第一行\n第三行", TranslationLayout.PreserveBulletLines(source, translation));
    }

    [Fact]
    public void PreserveBulletLines_RemovesInsertedBlankRows()
    {
        string source = "✓ Interactive online exercises\n✓ Clear learning path\n✓ Track your progress\n✓ Earn digital badges and certificates";
        string translation = "✓ 互动在线练习\n✓ 清晰的学习路径\n✓ 追踪你的进度\n\n✓ 获得数字徽章和证书";

        string result = TranslationLayout.PreserveBulletLines(source, translation);

        Assert.Equal("✓ 互动在线练习\n✓ 清晰的学习路径\n✓ 追踪你的进度\n✓ 获得数字徽章和证书", result);
    }

    [Fact]
    public void PreserveBulletLines_KeepsSourceBlankRows()
    {
        string source = "✓ First item\n\n✓ Second item";
        string translation = "✓ 第一项\n\n✓ 第二项";

        Assert.Equal(translation, TranslationLayout.PreserveBulletLines(source, translation));
    }
}

public class BulletGlyphRestorerTests
{
    [Fact]
    public void Restore_AddsMissingBulletVisibleInLeftMargin()
    {
        const int width = 300;
        const int height = 120;
        byte[] frame = new byte[width * height * 3];
        Array.Fill(frame, (byte)255);
        Fill(frame, width, new RectI(24, 49, 12, 10));
        Fill(frame, width, new RectI(24, 77, 12, 10));
        OcrLine[] lines =
        [
            new("✓ First item", new RectI(20, 10, 180, 24), 0.99, 15),
            new("Second item", new RectI(46, 38, 180, 24), 0.99, 15),
            new("Third item", new RectI(46, 66, 180, 24), 0.99, 15)
        ];
        var block = new OcrBlock(string.Join("\n", lines.Select(line => line.Text)), new RectI(20, 10, 206, 80), lines);

        OcrBlock restored = BulletGlyphRestorer.Restore(block, frame, width, height);

        Assert.Contains("✓ Second item", restored.Lines[1].Text);
        Assert.Equal(20, restored.Lines[1].Box.X);
        Assert.Equal("✓ First item\n✓ Second item\n✓ Third item", restored.Text);
    }

    [Fact]
    public void Restore_AddsBulletWhenBoxStartsAtBulletColumn()
    {
        const int width = 300;
        const int height = 120;
        byte[] frame = new byte[width * height * 3];
        Array.Fill(frame, (byte)255);
        OcrLine[] lines =
        [
            new("✓ First item", new RectI(20, 10, 180, 24), 0.99, 15),
            new("✓ Second item", new RectI(20, 38, 180, 24), 0.99, 15),
            new("Third item", new RectI(20, 66, 180, 24), 0.99, 15)
        ];
        var block = new OcrBlock(string.Join("\n", lines.Select(line => line.Text)), new RectI(20, 10, 200, 80), lines);

        OcrBlock restored = BulletGlyphRestorer.Restore(block, frame, width, height);

        Assert.Equal("✓ Third item", restored.Lines[2].Text);
    }

    [Fact]
    public void Restore_LeavesWrappedContinuationUnbulleted()
    {
        const int width = 300;
        const int height = 120;
        byte[] frame = new byte[width * height * 3];
        Array.Fill(frame, (byte)255);
        OcrLine[] lines =
        [
            new("✓ First item wraps", new RectI(20, 10, 200, 24), 0.99, 15),
            new("continuation", new RectI(46, 34, 180, 24), 0.99, 15),
            new("✓ Second item", new RectI(20, 62, 180, 24), 0.99, 15)
        ];
        var block = new OcrBlock(string.Join("\n", lines.Select(line => line.Text)), new RectI(20, 10, 200, 80), lines);

        OcrBlock restored = BulletGlyphRestorer.Restore(block, frame, width, height);

        Assert.Equal("continuation", restored.Lines[1].Text);
    }

    private static void Fill(byte[] frame, int width, RectI rect)
    {
        for (int y = rect.Y; y < rect.Bottom; y++)
        {
            for (int x = rect.X; x < rect.Right; x++)
            {
                int i = (y * width + x) * 3;
                frame[i] = 32;
                frame[i + 1] = 28;
                frame[i + 2] = 100;
            }
        }
    }
}

public class SettingsTests
{
    [Fact]
    public void ManualAutoTranslate_DefaultsOn_AndIsCloned()
    {
        var settings = new AppSettings();
        Assert.True(settings.ManualAutoTranslate);

        settings.ManualAutoTranslate = false;
        AppSettings clone = settings.Clone();
        Assert.False(clone.ManualAutoTranslate);
    }
}

public class OverlayColorSamplerTests
{
    [Fact]
    public void WhiteTextOnPurple_SamplesBothColors()
    {
        byte[] frame = CreateFrame(120, 60, (128, 0, 128));
        FillRect(frame, 120, 60, new RectI(20, 16, 80, 28), (255, 255, 255));
        var box = new RectI(10, 10, 100, 40);

        SampledColor background = OverlayColorSampler.Sample(frame, 120, 60, box);
        (byte R, byte G, byte B) foreground = OverlayColorSampler.SampleForeground(frame, 120, 60, box, background);

        Assert.InRange(background.R, 110, 145);
        Assert.InRange(background.G, 0, 25);
        Assert.InRange(background.B, 110, 145);
        Assert.False(background.Complex);
        Assert.InRange(foreground.R, 240, 255);
        Assert.InRange(foreground.G, 240, 255);
        Assert.InRange(foreground.B, 240, 255);
    }

    [Fact]
    public void DarkTextOnWhite_SamplesDarkForeground()
    {
        byte[] frame = CreateFrame(120, 60, (255, 255, 255));
        FillRect(frame, 120, 60, new RectI(20, 16, 80, 28), (28, 30, 32));
        var box = new RectI(10, 10, 100, 40);

        SampledColor background = OverlayColorSampler.Sample(frame, 120, 60, box);
        (byte R, byte G, byte B) foreground = OverlayColorSampler.SampleForeground(frame, 120, 60, box, background);

        Assert.InRange(background.R, 235, 255);
        Assert.InRange(foreground.R, 0, 50);
        Assert.InRange(foreground.G, 0, 55);
        Assert.InRange(foreground.B, 0, 60);
    }

    [Fact]
    public void DenseTextInsideBox_DoesNotTintDarkPanelBackground()
    {
        byte[] frame = CreateFrame(200, 100, (45, 28, 4));
        FillRect(frame, 200, 100, new RectI(40, 20, 120, 50), (245, 245, 245));
        var box = new RectI(30, 10, 140, 70);

        SampledColor background = OverlayColorSampler.Sample(frame, 200, 100, box);

        Assert.InRange(background.R, 0, 25);
        Assert.InRange(background.G, 15, 40);
        Assert.InRange(background.B, 30, 65);
    }

    private static byte[] CreateFrame(int width, int height, (byte B, byte G, byte R) color)
    {
        byte[] frame = new byte[width * height * 3];
        FillRect(frame, width, height, new RectI(0, 0, width, height), color);
        return frame;
    }

    private static void FillRect(byte[] frame, int width, int height, RectI rect, (byte B, byte G, byte R) color)
    {
        for (int y = Math.Max(0, rect.Y); y < Math.Min(height, rect.Bottom); y++)
        {
            for (int x = Math.Max(0, rect.X); x < Math.Min(width, rect.Right); x++)
            {
                int i = (y * width + x) * 3;
                frame[i] = color.B;
                frame[i + 1] = color.G;
                frame[i + 2] = color.R;
            }
        }
    }
}

public class IncrementalOcrTests
{
    [Fact]
    public void ChangedRegion_ExpandsToWholeIntersectingLine()
    {
        var lines = new[]
        {
            new OcrLine("A long sentence that must not be cut", new RectI(60, 100, 400, 30), 0.99),
            new OcrLine("Unrelated", new RectI(60, 300, 100, 30), 0.99)
        };

        RectI region = IncrementalOcr.ExpandChangedRegion(new RectI(200, 108, 20, 8), lines, 800, 500, padding: 0);

        Assert.Equal(60, region.X);
        Assert.Equal(100, region.Y);
        Assert.Equal(460, region.Right);
        Assert.Equal(130, region.Bottom);
        Assert.True(region.Bottom < 300);
    }

    [Fact]
    public void Merge_ReplacesOnlyLinesInRegion()
    {
        var previous = new[]
        {
            new OcrLine("old line", new RectI(10, 10, 100, 20), 0.99),
            new OcrLine("keep me", new RectI(10, 100, 100, 20), 0.99)
        };
        var fresh = new[]
        {
            new OcrLine("new line", new RectI(2, 2, 80, 20), 0.99)
        };

        IReadOnlyList<OcrLine> merged = IncrementalOcr.Merge(previous, new RectI(0, 0, 200, 50), fresh, 10, 20);
        Assert.Equal(2, merged.Count);
        Assert.Contains(merged, l => l.Text == "keep me" && l.Box.Y == 100);
        Assert.Contains(merged, l => l.Text == "new line" && l.Box.X == 12 && l.Box.Y == 22);
        Assert.DoesNotContain(merged, l => l.Text == "old line");
    }

    [Fact]
    public void BoundaryLine_IsDetected()
    {
        Assert.True(IncrementalOcr.TouchesBoundary([new OcrLine("cut", new RectI(0, 100, 200, 30), 0.99)], 300, 200));
        Assert.False(IncrementalOcr.TouchesBoundary([new OcrLine("safe", new RectI(30, 60, 100, 30), 0.99)], 300, 200));
    }
}

public class ValidatorTests
{
    [Fact]
    public void Output_MissingPlaceholder_IsRejected()
    {
        ProtectedText protection = CodeProtection.ProtectTokens("Open ScreenLingoG.Translate settings.");
        string cleaned = TranslationValidator.CleanOutput("打开设置");
        ValidationResult result = TranslationValidator.Validate("Open ScreenLingoG.Translate settings.", cleaned, Language.Chinese, protection);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Output_WrongTargetScript_IsRejected()
    {
        ProtectedText protection = CodeProtection.ProtectTokens("Settings");
        ValidationResult result = TranslationValidator.Validate("Settings", "Settings", Language.Chinese, protection);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Output_WithLabelAndQuotes_IsCleaned()
    {
        string cleaned = TranslationValidator.CleanOutput("Translation: “打开设置”");
        Assert.Equal("打开设置", cleaned);
    }

    [Fact]
    public void MetaCommentary_IsRejected()
    {
        ProtectedText protection = CodeProtection.ProtectTokens("Open the settings menu.");
        ValidationResult result = TranslationValidator.Validate(
            "Open the settings menu.",
            "Here is the translation:\n打开设置菜单。",
            Language.Chinese,
            protection);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void RepeatedLoop_IsRejected()
    {
        ProtectedText protection = CodeProtection.ProtectTokens("Download the latest version.");
        string repeated = "下载最新版本。\n下载最新版本。\n下载最新版本。";
        ValidationResult result = TranslationValidator.Validate(
            "Download the latest version.",
            repeated,
            Language.Chinese,
            protection);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void NormalTranslation_IsAccepted()
    {
        ProtectedText protection = CodeProtection.ProtectTokens("Download the latest version.");
        string normalized = TranslationValidator.CleanOutput("下载最新版本。");
        ValidationResult result = TranslationValidator.Validate(
            "Download the latest version.",
            normalized,
            Language.Chinese,
            protection);
        Assert.True(result.IsValid);
    }

    [Fact]
    public void UnexpectedPlaceholder_IsRejected()
    {
        ProtectedText protection = CodeProtection.ProtectTokens("Download the latest version.");
        ValidationResult result = TranslationValidator.Validate(
            "Download the latest version.",
            "下载最新版本。\n[[T1]]\n[[T2]]",
            Language.Chinese,
            protection);
        Assert.False(result.IsValid);
    }

    [Fact]
    public void LiteralPlaceholderInSource_IsPreserved()
    {
        ProtectedText protection = CodeProtection.ProtectTokens("Keep [[T1]] exactly.");
        string translation = protection.Restore("保留 [[T1]] 原样。");
        Assert.Contains("[[T1]]", translation);
    }
}

public class GgufTests
{
    [Fact]
    public void Inspect_ReadsMetadataAndEstimatesVram()
    {
        string path = Path.Combine(Path.GetTempPath(), "screenlingog-" + Guid.NewGuid().ToString("N") + ".gguf");
        try
        {
            WriteSyntheticGguf(path);
            GgufInfo info = GgufInspector.Inspect(path);
            Assert.Equal("ScreenLingoG Test Model", info.Name);
            Assert.Equal("llama", info.Architecture);
            Assert.Equal(4096, info.ContextLength);
            Assert.Equal(32, info.BlockCount);
            Assert.Equal(4096, info.EmbeddingLength);
            Assert.Equal("Apache-2.0", info.License);
            Assert.Equal("Q4_K_M", info.Quantization);
            Assert.Equal("{{ messages }}", info.ChatTemplate);
            Assert.True(info.EstimatedVramBytes > info.TotalSizeBytes);
            Assert.False(info.IsSplit);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void HugeContextMetadata_DoesNotInflateEstimateBeyondEightK()
    {
        string path = Path.Combine(Path.GetTempPath(), "screenlingog-" + Guid.NewGuid().ToString("N") + ".gguf");
        try
        {
            WriteSyntheticGguf(path, contextLength: 262144);
            GgufInfo info = GgufInspector.Inspect(path);
            Assert.Equal(262144, info.ContextLength);
            Assert.True(info.EstimatedVramBytes < 2L * 1024 * 1024 * 1024,
                $"Unexpectedly large estimate: {info.EstimatedVramBytes}");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Inspect_RejectsInvalidMagic()
    {
        string path = Path.Combine(Path.GetTempPath(), "screenlingog-" + Guid.NewGuid().ToString("N") + ".gguf");
        try
        {
            File.WriteAllText(path, "not a gguf");
            Assert.ThrowsAny<Exception>(() => GgufInspector.Inspect(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void WriteSyntheticGguf(string path, uint contextLength = 4096)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(0x46554747u);
        writer.Write(3u);
        writer.Write(0UL); // tensor count
        writer.Write(9UL); // metadata count

        WriteStringEntry(writer, "general.name", "ScreenLingoG Test Model");
        WriteStringEntry(writer, "general.architecture", "llama");
        WriteUInt32Entry(writer, "general.file_type", 15);
        WriteUInt32Entry(writer, "llama.context_length", contextLength);
        WriteUInt32Entry(writer, "llama.block_count", 32);
        WriteUInt32Entry(writer, "llama.embedding_length", 4096);
        WriteUInt32Entry(writer, "llama.attention.head_count", 32);
        WriteUInt32Entry(writer, "llama.attention.head_count_kv", 8);
        WriteStringEntry(writer, "general.license", "Apache-2.0");
        // chat template is the tenth entry; adjust the count below to keep the writer honest.
        writer.Flush();
        stream.Position = 4 + 4 + 8;
        writer.Write(10UL);
        stream.Position = stream.Length;
        WriteStringEntry(writer, "tokenizer.chat_template", "{{ messages }}");
        writer.Flush();
    }

    private static void WriteKey(BinaryWriter writer, string key)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(key);
        writer.Write((ulong)bytes.Length);
        writer.Write(bytes);
    }

    private static void WriteStringEntry(BinaryWriter writer, string key, string value)
    {
        WriteKey(writer, key);
        writer.Write(8u);
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        writer.Write((ulong)bytes.Length);
        writer.Write(bytes);
    }

    private static void WriteUInt32Entry(BinaryWriter writer, string key, uint value)
    {
        WriteKey(writer, key);
        writer.Write(4u);
        writer.Write(value);
    }
}

public class VisualInkScannerTests
{
    [Fact]
    public void FindsIconToTheRight()
    {
        byte[] frame = CreateFrame(200, 100, (12, 18, 24));
        FillRect(frame, 200, 100, new RectI(150, 30, 20, 20), (250, 250, 250));

        int x = VisualInkScanner.FindFirstContentColumn(
            frame,
            200,
            100,
            new RectI(80, 20, 112, 60),
            80,
            200);

        Assert.InRange(x, 148, 151);
    }

    [Fact]
    public void FindsContentBelow()
    {
        byte[] frame = CreateFrame(200, 120, (12, 18, 24));
        FillRect(frame, 200, 120, new RectI(80, 70, 40, 20), (250, 250, 250));

        int y = VisualInkScanner.FindFirstContentRow(
            frame,
            200,
            120,
            new RectI(70, 50, 60, 69),
            50,
            120);

        Assert.InRange(y, 68, 71);
    }

    [Fact]
    public void SmoothGradientIsTreatedAsEmpty()
    {
        const int width = 200;
        const int height = 80;
        byte[] frame = CreateFrame(width, height, (0, 0, 0));
        for (int x = 0; x < width; x++)
        {
            byte value = (byte)(x);
            FillRect(frame, width, height, new RectI(x, 0, 1, height), (value, value, value));
        }

        int column = VisualInkScanner.FindFirstContentColumn(
            frame,
            width,
            height,
            new RectI(50, 10, 150, 60),
            50,
            width);
        int row = VisualInkScanner.FindFirstContentRow(
            frame,
            width,
            height,
            new RectI(50, 10, 150, 60),
            10,
            height);

        Assert.Equal(width, column);
        Assert.Equal(height, row);
    }

    private static byte[] CreateFrame(int width, int height, (byte B, byte G, byte R) color)
    {
        byte[] frame = new byte[width * height * 3];
        FillRect(frame, width, height, new RectI(0, 0, width, height), color);
        return frame;
    }

    private static void FillRect(byte[] frame, int width, int height, RectI rect, (byte B, byte G, byte R) color)
    {
        int left = Math.Clamp(rect.X, 0, width);
        int top = Math.Clamp(rect.Y, 0, height);
        int right = Math.Clamp(rect.Right, 0, width);
        int bottom = Math.Clamp(rect.Bottom, 0, height);
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                int index = (y * width + x) * 3;
                frame[index] = color.B;
                frame[index + 1] = color.G;
                frame[index + 2] = color.R;
            }
        }
    }
}

public class OcrColumnSplitterTests
{
    [Fact]
    public void SplitsMergedNameAndMessageWhenStylesDiffer()
    {
        var lines = new List<OcrLine>
        {
            MakeLine("Alpha", 20, 20, 20, 80),
            MakeLine("Hello there", 100, 20, 20, 150),
            MakeLine("Beta", 20, 50, 20, 80),
            MakeLine("Second message", 100, 50, 20, 150),
            MakeLine("LongName", 20, 80, 20, 80, "Message text", 100, 150),
            MakeLine("Gamma", 20, 110, 20, 80),
            MakeLine("Third message", 100, 110, 20, 150)
        };

        IReadOnlyList<OcrLine> result = OcrColumnSplitter.Split(lines);

        Assert.Contains(result, line => line.Text == "LongName");
        Assert.Contains(result, line => line.Text == "Message text");
        Assert.DoesNotContain(result, line => line.Text == "LongName Message text");
        Assert.Contains("Second message", result.Select(line => line.Text));
    }

    [Fact]
    public void DoesNotSplitSameStyleSentence()
    {
        var lines = new List<OcrLine>
        {
            MakeLine("Alpha", 20, 20, 20, 150),
            MakeLine("Hello there", 100, 20, 20, 150),
            MakeLine("Beta", 20, 50, 20, 150),
            MakeLine("Second message", 100, 50, 20, 150),
            MakeLine("LongName", 20, 80, 20, 150, "Message text", 100, 150)
        };

        IReadOnlyList<OcrLine> result = OcrColumnSplitter.Split(lines);

        Assert.Contains(result, line => line.Text == "LongName Message text");
    }

    [Fact]
    public void SplitsLongSpeakerNameWhenMessageStartsBeyondMessageColumn()
    {
        var lines = new List<OcrLine>
        {
            MakeLine("P1", -1, 20, 20, 80),
            MakeLine("Alpha", 20, 20, 20, 80),
            MakeLine("Hello there", 100, 20, 20, 150),
            MakeLine("P2", -1, 50, 20, 80),
            MakeLine("Beta", 20, 50, 20, 80),
            MakeLine("Second message", 100, 50, 20, 150),
            MakeLine("P3", -1, 80, 20, 80),
            MakeLine("Gamma", 20, 80, 20, 80),
            MakeLine("Third message", 100, 80, 20, 150),
            MakeLine("P4", -1, 110, 20, 80),
            MakeLine("LongName", 20, 110, 20, 140, "Message text", 160, 160)
        };

        IReadOnlyList<OcrLine> result = OcrColumnSplitter.Split(lines);

        Assert.Contains(result, line => line.Text == "LongName");
        Assert.Contains(result, line => line.Text == "Message text");
        Assert.DoesNotContain(result, line => line.Text == "LongName Message text");
    }

    [Fact]
    public void SplitsLongSpeakerNameInTwoColumnChatWithoutPlayerList()
    {
        var lines = new List<OcrLine>
        {
            MakeLine("Alpha", 20, 20, 20, 80),
            MakeLine("Hello there", 100, 20, 20, 150),
            MakeLine("Beta", 20, 50, 20, 80),
            MakeLine("Second message", 100, 50, 20, 150),
            MakeLine("Gamma", 20, 80, 20, 80),
            MakeLine("Third message", 100, 80, 20, 150),
            MakeLine("LongName", 20, 110, 20, 140, "Message text", 160, 160)
        };

        IReadOnlyList<OcrLine> result = OcrColumnSplitter.Split(lines);

        Assert.Contains(result, line => line.Text == "LongName");
        Assert.Contains(result, line => line.Text == "Message text");
        Assert.DoesNotContain(result, line => line.Text == "LongName Message text");
    }

    [Fact]
    public void SplitsMultiWordSpeakerNameAtMessageColumn()
    {
        var lines = new List<OcrLine>
        {
            MakeLine("P1", -1, 20, 20, 80),
            MakeLine("Alpha", 20, 20, 20, 80),
            MakeLine("Hello there", 100, 20, 20, 150),
            MakeLine("P2", -1, 50, 20, 80),
            MakeLine("Beta", 20, 50, 20, 80),
            MakeLine("Second message", 100, 50, 20, 150),
            MakeLine("P3", -1, 80, 20, 80),
            MakeLine("Gamma", 20, 80, 20, 80),
            MakeLine("Third message", 100, 80, 20, 150),
            MakeLine("P4", -1, 110, 20, 80),
            MakeLine("Roger Wa..", 20, 110, 20, 140, "Message text", 160, 160)
        };

        IReadOnlyList<OcrLine> result = OcrColumnSplitter.Split(lines);

        Assert.Contains(result, line => line.Text == "Roger Wa..");
        Assert.Contains(result, line => line.Text == "Message text");
        Assert.DoesNotContain(result, line => line.Text == "Roger Wa.. Message text");
    }

    [Fact]
    public void DoesNotSplitSpaceInsideSpeakerNameWithoutMessage()
    {
        var lines = new List<OcrLine>
        {
            MakeLine("P1", -1, 20, 20, 80),
            MakeLine("Alpha", 20, 20, 20, 80),
            MakeLine("Hello there", 100, 20, 20, 150),
            MakeLine("P2", -1, 50, 20, 80),
            MakeLine("Beta", 20, 50, 20, 80),
            MakeLine("Second message", 100, 50, 20, 150),
            MakeLine("P3", -1, 80, 20, 80),
            MakeLine("Gamma", 20, 80, 20, 80),
            MakeLine("Third message", 100, 80, 20, 150),
            MakeLine("P4", -1, 110, 20, 80),
            MakeLine("Roger Wa..", 20, 110, 20, 140)
        };

        IReadOnlyList<OcrLine> result = OcrColumnSplitter.Split(lines);

        Assert.Contains(result, line => line.Text == "Roger Wa..");
        Assert.DoesNotContain(result, line => line.Text == "Wa..");
    }

    private static OcrLine MakeLine(
        string leftText,
        int leftX,
        int y,
        int height,
        double leftLuminance,
        string? rightText = null,
        int rightX = 0,
        double rightLuminance = 0)
    {
        var glyphs = new List<OcrGlyph>();
        int x = leftX;
        foreach (char c in leftText)
        {
            int width = c == ' ' ? 5 : 10;
            glyphs.Add(new OcrGlyph(c.ToString(), new RectI(x, y, width, height), 1.0, leftLuminance));
            x += width;
        }

        string text = leftText;
        int right = x;
        if (rightText is not null)
        {
            int spaceStart = x;
            glyphs.Add(new OcrGlyph(" ", new RectI(spaceStart, y, Math.Max(1, rightX - spaceStart), height), 1.0, -1));
            x = rightX;
            foreach (char c in rightText)
            {
                int width = c == ' ' ? 5 : 10;
                glyphs.Add(new OcrGlyph(c.ToString(), new RectI(x, y, width, height), 1.0, rightLuminance));
                x += width;
            }

            text += " " + rightText;
            right = x;
        }

        return new OcrLine(
            text,
            new RectI(leftX, y, Math.Max(1, right - leftX), height),
            1.0,
            height - 2,
            glyphs);
    }
}
