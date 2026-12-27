using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ScreenLingoG.Core;

public enum ScriptKind
{
    Other,
    Latin,
    Cyrillic,
    Han,
    Kana
}

public sealed record LanguageDetection(Language Language, double Confidence, ScriptKind Script);

public static partial class TextNormalizer
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string normalized = text.Normalize(NormalizationForm.FormKC);
        normalized = normalized.Replace('\u00A0', ' ').Replace("\r\n", "\n").Replace('\r', '\n');
        // Collapse horizontal whitespace only. OCR grouping joins visual lines with '\n'; those
        // boundaries are meaningful for lists, chats and columns and must reach the model so it
        // can keep one translated line per source line. Collapsing '\n' to a space flattened every
        // multi-line block into one paragraph, which made check lists and editor rows clump.
        normalized = HorizontalWhitespaceRegex().Replace(normalized, " ");
        normalized = SpaceAroundLineBreakRegex().Replace(normalized, "\n");
        normalized = RepeatedLineBreakRegex().Replace(normalized, "\n\n");
        return normalized.Trim();
    }

    public static string NormalizeForSignature(string? text)
    {
        string normalized = Normalize(text);
        return normalized.ToLowerInvariant();
    }

    /// <summary>
    /// Turns a joined English brand/title such as "LearnEnglish" into "Learn English" so a model
    /// that refuses to translate the joined brand token can still translate the ordinary words.
    /// Only a single alphabetic token with an internal lower→upper word boundary is eligible.
    /// </summary>
    public static bool TrySplitCamelCaseToken(string? text, out string split)
    {
        split = text?.Trim() ?? string.Empty;
        string token = split;
        if (token.Length < 8 || !token.All(char.IsLetter))
        {
            return false;
        }

        var builder = new StringBuilder(token.Length + 4);
        bool changed = false;
        for (int i = 0; i < token.Length; i++)
        {
            if (i > 0 && char.IsUpper(token[i]) && char.IsLower(token[i - 1]))
            {
                builder.Append(' ');
                changed = true;
            }

            builder.Append(token[i]);
        }

        if (!changed)
        {
            return false;
        }

        split = builder.ToString();
        return true;
    }

    public static bool HasMeaningfulText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (char c in text)
        {
            if (char.IsLetter(c))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Low-confidence single-token text with unusual letter casing (for example "OpoaC" read from
    /// a tank-tread icon) is usually OCR noise rather than a translatable label. Normal lowercase,
    /// uppercase/acronym and TitleCase tokens are kept; all of them can be real words or names.
    /// </summary>
    public static bool IsLikelyIconNoise(string? text, double confidence)
    {
        if (confidence >= 0.62 || string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string token = text.Trim();
        if (token.Length < 2 || token.Length > 10)
        {
            return false;
        }

        bool hasLetter = false;
        bool hasDigit = false;
        bool hasUpper = false;
        bool hasLower = false;
        foreach (char c in token)
        {
            if (c is >= 'A' and <= 'Z')
            {
                hasLetter = true;
                hasUpper = true;
            }
            else if (c is >= 'a' and <= 'z')
            {
                hasLetter = true;
                hasLower = true;
            }
            else if (c is >= '0' and <= '9')
            {
                hasDigit = true;
            }
            else
            {
                return false;
            }
        }

        if (!hasLetter)
        {
            return false;
        }

        if (hasDigit)
        {
            return true;
        }

        if (!hasUpper || !hasLower)
        {
            return false;
        }

        bool titleCase = char.IsUpper(token[0]) && token.Skip(1).All(char.IsLower);
        return !titleCase;
    }

    public static bool IsTrivialUiText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        string trimmed = text.Trim();
        int letters = trimmed.Count(char.IsLetter);
        if (letters == 0)
        {
            return true;
        }

        // Single-letter OCR fragments are almost always window controls (for example the "X"
        // close button), game icons, or stray OCR noise and often trip the target-script validator.
        return letters == 1 && trimmed.Length <= 2;
    }

    public static bool IsNumericNoise(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }
        string t = text.Trim();
        if (!t.Any(char.IsDigit))
        {
            return false;
        }

        // Pure HUD noise: damage numbers, clocks, percentages, counters, cooldowns. Do not skip
        // meaningful labels that merely contain a number such as "Level 3" or "Version 2.1".
        foreach (char c in t)
        {
            if (char.IsLetter(c))
            {
                return false;
            }
        }

        return true;
    }

    public static int CountLetters(string? text) => text?.Count(char.IsLetter) ?? 0;

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiWhitespaceRegex();

    [GeneratedRegex(@"[^\S\r\n]+")]
    private static partial Regex HorizontalWhitespaceRegex();

    [GeneratedRegex(@"[ \t]*\n[ \t]*")]
    private static partial Regex SpaceAroundLineBreakRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex RepeatedLineBreakRegex();
}

public static partial class LanguageDetector
{
    private static readonly HashSet<string> EnglishWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "of", "to", "in", "is", "that", "it", "for", "with", "as", "was", "are", "be",
        "this", "have", "from", "or", "by", "not", "but", "they", "you", "we", "can", "will", "if",
        "at", "on", "an", "settings", "save", "cancel", "start", "stop", "open", "close", "file",
        "edit", "view", "help", "search", "download", "install", "update", "error", "warning",
        "loading", "please", "select", "copy", "paste", "delete", "confirm", "ok", "yes", "no"
    };

    private static readonly HashSet<string> GermanWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "der", "die", "das", "und", "ist", "nicht", "mit", "für", "von", "ein", "eine", "den", "dem",
        "des", "sich", "auf", "im", "zu", "als", "auch", "es", "werden", "wird", "hat", "haben",
        "oder", "aber", "bei", "aus", "nach", "über", "nur", "noch", "wie", "wir", "ich", "sie",
        "er", "einstellungen", "speichern", "abbrechen", "starten", "stoppen", "öffnen", "schließen",
        "datei", "bearbeiten", "ansicht", "hilfe", "suchen", "fehler", "warnung", "bitte", "wählen"
    };

    private static readonly HashSet<string> FrenchWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "le", "la", "les", "des", "une", "un", "est", "et", "en", "que", "qui", "dans", "pour", "pas",
        "sur", "au", "aux", "avec", "ce", "cette", "il", "elle", "sont", "mais", "ou", "où", "du",
        "de", "se", "ne", "plus", "par", "comme", "nous", "vous", "je", "paramètres", "enregistrer",
        "annuler", "démarrer", "arrêter", "ouvrir", "fermer", "fichier", "modifier", "affichage",
        "aide", "rechercher", "erreur", "attention", "veuillez", "choisir"
    };

    public static LanguageDetection Detect(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new LanguageDetection(Language.English, 0, ScriptKind.Other);
        }

        int latin = 0;
        int cyrillic = 0;
        int han = 0;
        int kana = 0;
        int other = 0;

        foreach (char c in text)
        {
            if (c is >= '\u3040' and <= '\u30FF' or >= '\u31F0' and <= '\u31FF')
            {
                kana++;
            }
            else if (IsHan(c))
            {
                han++;
            }
            else if (IsCyrillic(c))
            {
                cyrillic++;
            }
            else if (char.IsLetter(c) && c < '\u0250')
            {
                latin++;
            }
            else if (char.IsLetter(c))
            {
                other++;
            }
        }

        int letters = latin + cyrillic + han + kana + other;
        if (letters == 0)
        {
            return new LanguageDetection(Language.English, 0, ScriptKind.Other);
        }

        if (kana > 0)
        {
            return new LanguageDetection(Language.Japanese, 0.95, ScriptKind.Kana);
        }

        if (han > cyrillic + latin && han > 0)
        {
            return new LanguageDetection(Language.Chinese, 0.95, ScriptKind.Han);
        }

        if (cyrillic > han + latin && cyrillic > 0)
        {
            return new LanguageDetection(Language.Russian, 0.95, ScriptKind.Cyrillic);
        }

        if (latin == 0)
        {
            return new LanguageDetection(Language.English, 0.1, ScriptKind.Other);
        }

        return DetectLatin(text);
    }

    private static LanguageDetection DetectLatin(string text)
    {
        string[] words = WordRegex().Matches(text)
            .Select(m => m.Value)
            .Where(w => w.Length > 0)
            .ToArray();

        if (words.Length == 0)
        {
            return new LanguageDetection(Language.English, 0.4, ScriptKind.Latin);
        }

        int english = 0;
        int german = 0;
        int french = 0;

        foreach (string word in words)
        {
            if (EnglishWords.Contains(word))
            {
                english++;
            }

            if (GermanWords.Contains(word))
            {
                german++;
            }

            if (FrenchWords.Contains(word))
            {
                french++;
            }
        }

        // Diacritics are a strong signal even for short labels.
        if (text.Any(c => c is 'ä' or 'ö' or 'ü' or 'ß' or 'Ä' or 'Ö' or 'Ü'))
        {
            german += 2;
        }

        if (text.Any(c => c is 'à' or 'â' or 'ç' or 'é' or 'è' or 'ê' or 'ë' or 'î' or 'ï' or 'ô' or 'û' or 'ù' or 'œ' or 'æ' or 'É' or 'À'))
        {
            french += 2;
        }

        string[] markers =
        [
            "der ", "die ", "das ", "nicht ", "und ", "ist ", "mit ", "für ",
            "le ", "la ", "les ", "des ", "une ", "est ", "dans ", "pour ",
            "the ", "and ", "of ", "to ", "is ", "that ", "with ", "from "
        ];
        string lower = " " + text.ToLowerInvariant() + " ";
        if (markers[0..8].Any(lower.Contains))
        {
            german++;
        }

        if (markers[8..16].Any(lower.Contains))
        {
            french++;
        }

        if (markers[16..].Any(lower.Contains))
        {
            english++;
        }

        int top = Math.Max(english, Math.Max(german, french));
        if (top == 0)
        {
            return new LanguageDetection(Language.English, 0.35, ScriptKind.Latin);
        }

        double confidence = Math.Clamp(0.45 + top * 0.12 + (top / (double)Math.Max(2, words.Length)) * 0.25, 0.4, 0.98);

        if (german == top && german > english && german > french)
        {
            return new LanguageDetection(Language.German, confidence, ScriptKind.Latin);
        }

        if (french == top && french > english && french > german)
        {
            return new LanguageDetection(Language.French, confidence, ScriptKind.Latin);
        }

        return new LanguageDetection(Language.English, confidence, ScriptKind.Latin);
    }

    private static bool IsHan(char c) =>
        c is (>= '\u4E00' and <= '\u9FFF') or (>= '\u3400' and <= '\u4DBF') or (>= '\uF900' and <= '\uFAFF');

    private static bool IsCyrillic(char c) => c is >= '\u0400' and <= '\u052F';

    [GeneratedRegex(@"[\p{L}']+")]
    private static partial Regex WordRegex();
}

public static class LanguageSelector
{
    public static bool ShouldTranslate(
        string? text,
        IReadOnlyCollection<Language> sourceLanguages,
        Language targetLanguage,
        LanguageDetection? detection = null)
    {
        return ResolveSourceLanguage(text, sourceLanguages, targetLanguage, out _, detection) is not null;
    }

    /// <summary>
    /// Returns the effective source language when a block should be translated, otherwise null.
    /// The effective language may differ from the raw detection for short ambiguous Latin labels.
    /// </summary>
    public static Language? ResolveSourceLanguage(
        string? text,
        IReadOnlyCollection<Language> sourceLanguages,
        Language targetLanguage,
        out LanguageDetection detection,
        LanguageDetection? rawDetection = null)
    {
        detection = rawDetection ?? LanguageDetector.Detect(text);
        if (string.IsNullOrWhiteSpace(text) || !TextNormalizer.HasMeaningfulText(text) || detection.Script == ScriptKind.Other)
        {
            return null;
        }

        Language detected = detection.Language;
        Language[] selectedLatin = sourceLanguages
            .Where(l => l is Language.English or Language.German or Language.French)
            .Where(l => l != targetLanguage)
            .ToArray();
        bool ambiguousLatin = detection.Script == ScriptKind.Latin &&
                              (detection.Confidence < 0.55 ||
                               (selectedLatin.Length == 1 &&
                                detection.Confidence < 0.80 &&
                                detection.Language != targetLanguage));
        if (ambiguousLatin)
        {
            // Short labels ("Settings", "Speichern", "Paramètres", "Level test") rarely contain
            // enough words for a reliable statistical guess. When exactly one Latin source language
            // is selected, trust it for low-confidence/ambiguous labels instead of silently
            // dropping half of the page. Never guess the target language into itself.
            if (selectedLatin.Length == 0)
            {
                return null;
            }

            detected = selectedLatin.Contains(Language.English)
                ? Language.English
                : selectedLatin[0];
            detection = detection with { Language = detected };
        }

        if (detected == targetLanguage || !sourceLanguages.Contains(detected))
        {
            return null;
        }

        return detected;
    }

    public static bool IsLatinLanguage(Language language) =>
        language is Language.English or Language.German or Language.French;

    public static string Describe(IReadOnlyCollection<Language> sourceLanguages, Language targetLanguage)
    {
        string sources = sourceLanguages.Count == 0
            ? "未选择"
            : string.Join("、", sourceLanguages.Select(LanguageCatalog.DisplayName));
        return $"{sources} → {LanguageCatalog.DisplayName(targetLanguage)}";
    }
}

public static class OcrTextGrouper
{
    public static IReadOnlyList<OcrBlock> Group(
        IEnumerable<OcrLine> lines,
        double minConfidence = OcrLine.MinUsefulConfidence,
        int maxBlockCharacters = 1200)
    {
        List<OcrLine> ordered = lines
            .Where(l => l.Confidence >= minConfidence && !string.IsNullOrWhiteSpace(l.Text) && !l.Box.IsEmpty)
            .Select(l => l with { Text = TextNormalizer.Normalize(l.Text) })
            .Where(l => TextNormalizer.HasMeaningfulText(l.Text))
            .OrderBy(l => l.Box.Y)
            .ThenBy(l => l.Box.X)
            .ToList();

        // OCR results are sorted by Y, not by visual column. A single "current paragraph" is not
        // enough for a desktop or game window with several columns: a line from one column
        // interrupts the previous column, after which its remaining lines become dozens of
        // separate small blocks. Those blocks later overlap in the overlay.
        //
        // Keep an open block for every column/paragraph and append each new line to the best
        // eligible tail (horizontal overlap + line-height similarity).
        var openBlocks = new List<BlockBuilder>();
        foreach (OcrLine line in ordered)
        {
            BlockBuilder? best = null;
            double bestScore = double.MinValue;
            foreach (BlockBuilder block in openBlocks)
            {
                OcrLine tail = block.Lines[^1];
                if (!CanAppend(block, tail, line, maxBlockCharacters))
                {
                    continue;
                }

                double overlapRatio = HorizontalOverlapRatio(tail, line);
                int verticalGap = line.Box.Y - tail.Box.Bottom;
                double score = overlapRatio * 10.0 - Math.Min(Math.Abs(verticalGap), 60) * 0.02;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = block;
                }
            }

            if (best is null)
            {
                openBlocks.Add(new BlockBuilder(line));
            }
            else
            {
                best.Add(line);
            }
        }

        return openBlocks
            .Select(block => BuildBlock(block.Lines))
            .OrderBy(block => block.Box.Y)
            .ThenBy(block => block.Box.X)
            .ToList();
    }

    private static bool CanAppend(BlockBuilder block, OcrLine tail, OcrLine line, int maxBlockCharacters)
    {
        if (block.CharacterCount + line.Text.Length > maxBlockCharacters)
        {
            return false;
        }

        ScriptKind lastScript = LanguageDetector.Detect(tail.Text).Script;
        ScriptKind lineScript = LanguageDetector.Detect(line.Text).Script;
        if (ScriptGroup(lastScript) != ScriptGroup(lineScript))
        {
            return false;
        }

        if (HorizontalOverlapRatio(tail, line) < 0.25)
        {
            return false;
        }

        // A line from a column farther left must not be appended just because a long name reaches
        // into the message column horizontally. Otherwise the block's union box starts at the
        // name column, and every translated message in that block is drawn over the player names.
        // The block may grow down, or a continuation line may be indented to the right, but its
        // left edge must not jump a full line-height to the left of the block's established start.
        double leftTolerance = Math.Max(24.0, Math.Max(tail.Box.Height, line.Box.Height) * 1.5);
        if (line.Box.X < block.Left - leftTolerance)
        {
            return false;
        }

        // Two lines that occupy the same row are side-by-side columns, not continuation lines.
        // Merging them would make one overlay card span both columns and hide the left one.
        int sameRowOverlap = Math.Min(tail.Box.Bottom, line.Box.Bottom) -
                             Math.Max(tail.Box.Y, line.Box.Y);
        if (sameRowOverlap > Math.Min(tail.Box.Height, line.Box.Height) * 0.55)
        {
            return false;
        }

        int verticalGap = line.Box.Y - tail.Box.Bottom;
        if (verticalGap > Math.Max(6, line.Box.Height * 0.55))
        {
            return false;
        }

        int tailHeight = Math.Max(1, tail.Box.Height);
        int lineHeight = Math.Max(1, line.Box.Height);
        int taller = Math.Max(tailHeight, lineHeight);
        int shorter = Math.Min(tailHeight, lineHeight);
        if (verticalGap < -Math.Max(4, taller * 0.55))
        {
            return false;
        }

        // A small eyebrow above a card title (for example "Free resource" above "English resource
        // library") is visually distinct even when its OCR box height is close to the title's.
        // When there is a real gap and the measured ink height jumps, keep them as separate blocks
        // so the renderer preserves the two different font sizes. This check is intentionally tied
        // to a gap: tightly packed lines of one paragraph can have different ink heights (caps,
        // descenders) without being a separate heading.
        if (verticalGap > Math.Max(6, shorter * 0.25) && tail.InkHeight > 3 && line.InkHeight > 3)
        {
            int gapTallerInk = Math.Max(tail.InkHeight, line.InkHeight);
            int gapShorterInk = Math.Min(tail.InkHeight, line.InkHeight);
            if (gapTallerInk / (double)gapShorterInk > 1.50)
            {
                return false;
            }
        }

        // Normal paragraphs of one column have the same font size. OCR boxes for the same font
        // can differ by a few pixels due descenders and antialiasing, but a heading (or a separate
        // large label) must not be swallowed by the following paragraph. Tightly overlapping lines
        // are allowed a wider ratio: their boxes have already collided, and keeping them separate
        // would make the overlays collide too.
        if (verticalGap >= 0 && taller / (double)shorter > 1.30)
        {
            // Detection boxes for the same font vary with descenders/antialiasing. Compare the
            // measured ink heights when available: a large heading (much taller ink) must stay
            // separate, while an OCR box outlier (for example 16px next to 22px boxes) should be
            // absorbed into the surrounding paragraph.
            if (tail.InkHeight <= 3 || line.InkHeight <= 3)
            {
                return false;
            }

            int tallerInk = Math.Max(tail.InkHeight, line.InkHeight);
            int shorterInk = Math.Min(tail.InkHeight, line.InkHeight);
            if (tallerInk / (double)shorterInk > 1.85)
            {
                return false;
            }
        }

        if (verticalGap < 0 && taller / (double)shorter > 1.85)
        {
            return false;
        }

        return true;
    }

    private static double HorizontalOverlapRatio(OcrLine a, OcrLine b)
    {
        int overlap = Math.Min(a.Box.Right, b.Box.Right) - Math.Max(a.Box.X, b.Box.X);
        return overlap / (double)Math.Max(1, Math.Min(a.Box.Width, b.Box.Width));
    }

    private sealed class BlockBuilder
    {
        public BlockBuilder(OcrLine line)
        {
            Lines.Add(line);
            CharacterCount = line.Text.Length;
            Left = line.Box.X;
        }

        public List<OcrLine> Lines { get; } = [];

        public int CharacterCount { get; private set; }

        public int Left { get; private set; }

        public void Add(OcrLine line)
        {
            Lines.Add(line);
            CharacterCount += line.Text.Length;
            Left = Math.Min(Left, line.Box.X);
        }
    }

    private static int ScriptGroup(ScriptKind script) => script switch
    {
        ScriptKind.Latin => 0,
        ScriptKind.Cyrillic => 1,
        ScriptKind.Han or ScriptKind.Kana => 2,
        _ => 3
    };

    private static OcrBlock BuildBlock(List<OcrLine> lines)
    {
        string text = string.Join("\n", lines.Select(l => l.Text));
        RectI box = lines[0].Box;
        for (int i = 1; i < lines.Count; i++)
        {
            box = RectI.Union(box, lines[i].Box);
        }

        return new OcrBlock(text, box, lines.ToArray());
    }
}

public readonly record struct RowTextMetric(int Index, RectI Box, double LineHeight, bool SingleLine);

public static class RowLineHeightNormalizer
{
    /// <summary>
    /// Labels in one UI row (navigation buttons, tabs, icon labels) often have noticeably different
    /// OCR box heights even though their source font is the same: an icon, descender, or antialiasing
    /// can add several pixels to one box. Group same-row single-line labels with a similar height and
    /// give them the group's median line height so translated labels keep a consistent size.
    /// </summary>
    public static double[] Normalize(IReadOnlyList<RowTextMetric> metrics, int minimumGroupSize = 3)
    {
        double[] result = metrics.Select(metric => metric.LineHeight).ToArray();
        if (metrics.Count < minimumGroupSize)
        {
            return result;
        }

        int[] parent = Enumerable.Range(0, metrics.Count).ToArray();
        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }

            return x;
        }

        void Union(int a, int b)
        {
            int rootA = Find(a);
            int rootB = Find(b);
            if (rootA != rootB)
            {
                parent[rootB] = rootA;
            }
        }

        for (int i = 0; i < metrics.Count; i++)
        {
            RowTextMetric a = metrics[i];
            if (!a.SingleLine || a.LineHeight <= 0)
            {
                continue;
            }

            for (int j = i + 1; j < metrics.Count; j++)
            {
                RowTextMetric b = metrics[j];
                if (!b.SingleLine || b.LineHeight <= 0)
                {
                    continue;
                }

                double shorter = Math.Min(a.LineHeight, b.LineHeight);
                double taller = Math.Max(a.LineHeight, b.LineHeight);
                if (taller / shorter > 1.50)
                {
                    continue;
                }

                double centerA = a.Box.Y + a.Box.Height / 2.0;
                double centerB = b.Box.Y + b.Box.Height / 2.0;
                double allowedCenterDistance = Math.Max(6.0, Math.Min(a.Box.Height, b.Box.Height) * 0.35);
                if (Math.Abs(centerA - centerB) > allowedCenterDistance)
                {
                    continue;
                }

                Union(i, j);
            }
        }

        foreach (IGrouping<int, int> group in Enumerable.Range(0, metrics.Count).GroupBy(Find))
        {
            int[] members = group.ToArray();
            if (members.Length < minimumGroupSize)
            {
                continue;
            }

            double[] heights = members.Select(index => metrics[index].LineHeight).OrderBy(height => height).ToArray();
            double median = heights.Length % 2 == 1
                ? heights[heights.Length / 2]
                : (heights[heights.Length / 2 - 1] + heights[heights.Length / 2]) / 2.0;
            foreach (int member in members)
            {
                result[member] = median;
            }
        }

        return result;
    }
}

public static class OcrMetrics
{
    /// <summary>
    /// Median height of the OCR line boxes in a block. The union box of a multi-line block includes
    /// inter-line gaps and, for overlapping detections, can double-count height. Using the median
    /// line height keeps translated text at the same apparent size for lines with the same source
    /// font instead of growing/shrinking with the block's total height.
    /// </summary>
    public static double MedianLineHeight(IReadOnlyList<OcrLine> lines)
    {
        if (lines.Count == 0)
        {
            return 1;
        }

        int[] heights = lines
            .Select(line => Math.Max(1, line.Box.Height))
            .OrderBy(height => height)
            .ToArray();
        return heights[heights.Length / 2];
    }
}

/// <summary>
/// Helpers for partial OCR. A changed pixel area is expanded to cover every previously recognized
/// line it touches, the crop is OCRed, and the result replaces only those lines. This lets the
/// screen pipeline avoid re-running OCR on unchanged parts of the window.
/// </summary>
public static class IncrementalOcr
{
    public static RectI ExpandChangedRegion(
        RectI changed,
        IReadOnlyCollection<OcrLine> previousLines,
        int frameWidth,
        int frameHeight,
        int padding = 24)
    {
        RectI region = changed.Inflate(padding);
        bool expanded;
        do
        {
            expanded = false;
            foreach (OcrLine line in previousLines)
            {
                if (!line.Box.Intersects(region) ||
                    (line.Box.X >= region.X && line.Box.Y >= region.Y &&
                     line.Box.Right <= region.Right && line.Box.Bottom <= region.Bottom))
                {
                    continue;
                }

                region = RectI.Union(region, line.Box);
                expanded = true;
            }
        }
        while (expanded);

        int x = Math.Clamp(region.X, 0, Math.Max(0, frameWidth - 1));
        int y = Math.Clamp(region.Y, 0, Math.Max(0, frameHeight - 1));
        int right = Math.Clamp(region.Right, x + 1, frameWidth);
        int bottom = Math.Clamp(region.Bottom, y + 1, frameHeight);
        return new RectI(x, y, right - x, bottom - y);
    }

    public static bool TouchesBoundary(IReadOnlyCollection<OcrLine> lines, int cropWidth, int cropHeight, int margin = 2)
    {
        foreach (OcrLine line in lines)
        {
            if (line.Box.X <= margin || line.Box.Y <= margin ||
                line.Box.Right >= cropWidth - margin || line.Box.Bottom >= cropHeight - margin)
            {
                return true;
            }
        }

        return false;
    }

    public static IReadOnlyList<OcrLine> Merge(
        IReadOnlyList<OcrLine> previousLines,
        RectI replacedRegion,
        IReadOnlyList<OcrLine> newLines,
        int offsetX,
        int offsetY)
    {
        var merged = new List<OcrLine>(previousLines.Count + newLines.Count);
        foreach (OcrLine line in previousLines)
        {
            if (!line.Box.Intersects(replacedRegion))
            {
                merged.Add(line);
            }
        }

        foreach (OcrLine line in newLines)
        {
            merged.Add(line with
            {
                Box = new RectI(line.Box.X + offsetX, line.Box.Y + offsetY, line.Box.Width, line.Box.Height)
            });
        }

        return merged;
    }
}
