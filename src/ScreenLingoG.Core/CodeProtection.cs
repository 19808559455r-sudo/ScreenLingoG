using System.Text;
using System.Text.RegularExpressions;

namespace ScreenLingoG.Core;

public sealed record CodeFilterResult(bool ShouldTranslate, string Text, bool IsCode, bool CommentsOnly);

public sealed class ProtectedText
{
    private readonly List<(string Placeholder, string Original)> tokens = [];

    public string Text { get; private set; } = string.Empty;

    public IReadOnlyList<string> Placeholders => tokens.Select(t => t.Placeholder).ToArray();

    public static ProtectedText Plain(string text)
    {
        var result = new ProtectedText();
        result.SetText(text);
        return result;
    }

    internal string AddProtection(string original, string prefix = "T")
    {
        string placeholder = $"[[{prefix}{tokens.Count + 1}]]";
        tokens.Add((placeholder, original));
        return placeholder;
    }

    internal void SetText(string text) => Text = text;

    public string Restore(string? translated)
    {
        if (string.IsNullOrEmpty(translated))
        {
            return string.Empty;
        }

        string result = translated;
        foreach ((string placeholder, string original) in tokens)
        {
            result = result.Replace(placeholder, original, StringComparison.Ordinal);
        }

        return result;
    }

    public bool HasTextOutsidePlaceholders
    {
        get
        {
            string without = Regex.Replace(Text, @"\[\[[A-Z]\d+\]\]", string.Empty);
            return TextNormalizer.HasMeaningfulText(without);
        }
    }

    public bool AllPlaceholdersPresent(string? text)
    {
        if (tokens.Count == 0)
        {
            return true;
        }

        return tokens.All(t => text != null && text.Contains(t.Placeholder, StringComparison.Ordinal));
    }

    public bool HasOnlyExpectedPlaceholders(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        var allowed = tokens.Select(t => t.Placeholder).ToHashSet(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(text, @"\[\[[A-Z]\d+\]\]"))
        {
            if (!allowed.Contains(match.Value))
            {
                return false;
            }
        }

        return true;
    }
}

public static partial class CodeProtection
{
    private static readonly string[] CommentPrefixes =
    [
        "//", "/*", "*/", "* ", "--", "<!--", "-->"
    ];

    private static readonly string[] CodeKeywords =
    [
        "public", "private", "protected", "internal", "static", "class", "struct", "interface",
        "function", "def", "const", "let", "var", "return", "import", "export", "package",
        "namespace", "using", "#include", "async", "await", "if", "else", "for", "foreach",
        "while", "switch", "case", "try", "catch", "finally", "throw", "new", "void", "int",
        "string", "bool", "boolean", "float", "double", "long", "from", "select", "create",
        "update", "insert", "delete", "where", "lambda", "fn", "impl", "trait", "match", "use"
    ];

    public static bool IsCodeLike(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        string[] lines = trimmed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0)
        {
            return false;
        }

        string compact = MultiWhitespaceRegex().Replace(trimmed, string.Empty);
        if (compact.Length == 0)
        {
            return false;
        }

        int punctuation = compact.Count(c => c is '{' or '}' or '[' or ']' or '(' or ')' or ';' or '=' or '<' or '>' or '/' or '\\' or '|' or '&' or '#' or '$' or '@');
        double punctuationRatio = punctuation / (double)compact.Length;
        int naturalLetters = compact.Count(char.IsLetter);
        int codeEndings = lines.Count(l => l.EndsWith(';') || l.EndsWith('{') || l.EndsWith('}') || l.EndsWith(");"));
        int keywordLines = lines.Count(l =>
        {
            string first = l.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
            string withoutComment = RemoveCommentPrefix(first);
            return CodeKeywords.Contains(withoutComment, StringComparer.OrdinalIgnoreCase);
        });

        int codeOperatorHits = 0;
        foreach (string op in new[] { "=>", "->", "::", "==", "!=", "&&", "||", "++", "--", ":=", "|>", "</", "/>", "()" })
        {
            if (trimmed.Contains(op, StringComparison.Ordinal))
            {
                codeOperatorHits++;
            }
        }

        bool looksLikeJson = (trimmed.StartsWith('{') || trimmed.StartsWith('[')) &&
                             compact.Contains('"') && compact.Contains(':') && punctuationRatio > 0.08;
        bool looksLikePathOrUrl = lines.Length == 1 &&
                                  (UrlOnlyRegex().IsMatch(trimmed) || PathOnlyRegex().IsMatch(trimmed));
        bool looksLikeMarkup = MarkupRegex().IsMatch(trimmed);
        bool allCommentLines = lines.All(line => IsCommentLine(line));

        if (looksLikeJson || looksLikePathOrUrl || looksLikeMarkup || allCommentLines)
        {
            return true;
        }

        int score = 0;
        if (punctuationRatio >= 0.16)
        {
            score += 3;
        }
        else if (punctuationRatio >= 0.10)
        {
            score += 2;
        }
        else if (punctuationRatio >= 0.06)
        {
            score += 1;
        }

        if (codeEndings >= 1)
        {
            score += 2 + Math.Min(2, codeEndings - 1);
        }

        if (keywordLines >= 1 && (punctuationRatio >= 0.05 || codeEndings > 0))
        {
            score += 2;
        }

        if (codeOperatorHits >= 1)
        {
            score += 2;
        }

        if (codeOperatorHits >= 2)
        {
            score += 1;
        }

        // Identifiers and code style with an obvious statement/assignment structure.
        if (AssignmentRegex().IsMatch(trimmed) || InvocationRegex().IsMatch(trimmed))
        {
            score += 2;
        }

        if (IdentifierDensity(trimmed) >= 0.22)
        {
            score += 1;
        }

        if (naturalLetters > 0 && punctuationRatio < 0.035 && codeEndings == 0 && keywordLines == 0)
        {
            score -= 2;
        }

        if (lines.Length == 1 && trimmed.Length <= 40 && punctuationRatio < 0.08 && codeEndings == 0)
        {
            score -= 1;
        }

        return score >= 3;
    }

    /// <summary>
    /// Applies the automatic screen-translation code policy. Code lines are skipped, while blocks made
    /// mostly of comments are reduced to their comment text. Prose is returned unchanged.
    /// </summary>
    public static CodeFilterResult Filter(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new CodeFilterResult(false, string.Empty, false, false);
        }

        if (!IsCodeLike(text))
        {
            return new CodeFilterResult(true, text.Trim(), false, false);
        }

        string comments = ExtractComments(text);
        return string.IsNullOrWhiteSpace(comments)
            ? new CodeFilterResult(false, string.Empty, true, false)
            : new CodeFilterResult(true, comments.Trim(), true, true);
    }

    public static string ExtractComments(string text)
    {
        var result = new List<string>();
        bool inBlockComment = false;

        foreach (string rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (inBlockComment)
            {
                int end = line.IndexOf("*/", StringComparison.Ordinal);
                if (end >= 0)
                {
                    string content = line[..end].TrimStart('*', ' ');
                    if (content.Length > 0)
                    {
                        result.Add(content);
                    }

                    inBlockComment = false;
                }
                else
                {
                    string content = line.TrimStart('*', ' ');
                    if (content.Length > 0)
                    {
                        result.Add(content);
                    }
                }

                continue;
            }

            if (line.StartsWith("//", StringComparison.Ordinal))
            {
                string content = line[2..].Trim();
                if (content.Length > 0)
                {
                    result.Add(content);
                }

                continue;
            }

            if (line.StartsWith("/*", StringComparison.Ordinal))
            {
                string rest = line[2..];
                int end = rest.IndexOf("*/", StringComparison.Ordinal);
                if (end >= 0)
                {
                    string content = rest[..end].Trim();
                    if (content.Length > 0)
                    {
                        result.Add(content);
                    }
                }
                else
                {
                    string content = rest.Trim();
                    if (content.Length > 0)
                    {
                        result.Add(content);
                    }

                    inBlockComment = true;
                }

                continue;
            }

            if (line.StartsWith("<!--", StringComparison.Ordinal))
            {
                string rest = line[4..];
                int end = rest.IndexOf("-->", StringComparison.Ordinal);
                string content = (end >= 0 ? rest[..end] : rest).Trim();
                if (content.Length > 0)
                {
                    result.Add(content);
                }

                continue;
            }

            if (line.StartsWith("# ", StringComparison.Ordinal) || line.StartsWith("##", StringComparison.Ordinal))
            {
                string content = line.TrimStart('#').Trim();
                if (content.Length > 0)
                {
                    result.Add(content);
                }

                continue;
            }

            if (line.StartsWith("--", StringComparison.Ordinal))
            {
                string content = line[2..].Trim();
                if (content.Length > 0)
                {
                    result.Add(content);
                }

                continue;
            }

            if (line.StartsWith('*') && inBlockComment == false)
            {
                // A comment line inside a block often has this form after the first line.
                string content = line.TrimStart('*', ' ');
                if (content.Length > 0 && line.StartsWith("* ", StringComparison.Ordinal))
                {
                    result.Add(content);
                }
            }
        }

        return string.Join("\n", result);
    }

    public static ProtectedText ProtectTokens(string text)
    {
        var protectedText = new ProtectedText();
        string current = text;

        string[] patterns =
        [
            @"\[\[[A-Z]\d+\]\]",
            @"`[^`\r\n]+`",
            @"https?://[^\s<>""']+",
            @"[A-Za-z]:\\[^\s<>""']+",
            @"\\\\[A-Za-z0-9_.$-]+\\[^\s<>""']+",
            @"\b[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)+\b",
            @"\b[a-z]+[A-Z][A-Za-z0-9]*\b",
            @"\b[a-zA-Z][A-Za-z0-9]*_[A-Za-z0-9_]+\b"
        ];

        foreach (string pattern in patterns)
        {
            current = Regex.Replace(current, pattern, match =>
            {
                return protectedText.AddProtection(match.Value, "T");
            });
        }

        protectedText.SetText(current);
        return protectedText;
    }

    public static bool IsCommentLine(string line, bool includeHashAndStarComments = false)
    {
        string trimmed = line.TrimStart();
        if (trimmed.StartsWith("//", StringComparison.Ordinal) ||
            trimmed.StartsWith("/*", StringComparison.Ordinal) ||
            trimmed.StartsWith("<!--", StringComparison.Ordinal) ||
            trimmed.StartsWith("--", StringComparison.Ordinal))
        {
            return true;
        }

        if (!includeHashAndStarComments)
        {
            return false;
        }

        return trimmed.StartsWith("# ", StringComparison.Ordinal) ||
               trimmed.StartsWith("##", StringComparison.Ordinal) ||
               trimmed.StartsWith("* ", StringComparison.Ordinal) ||
               trimmed.StartsWith("*/", StringComparison.Ordinal);
    }

    private static string RemoveCommentPrefix(string value)
    {
        if (value.StartsWith("//", StringComparison.Ordinal) || value.StartsWith("/*", StringComparison.Ordinal))
        {
            return value[2..];
        }

        return value;
    }

    private static double IdentifierDensity(string text)
    {
        string compact = MultiWhitespaceRegex().Replace(text, string.Empty);
        if (compact.Length == 0)
        {
            return 0;
        }

        int identifiers = Regex.Matches(text, @"\b[A-Za-z_][A-Za-z0-9_]{2,}\b").Count;
        int dots = text.Count(c => c == '.');
        int underscores = text.Count(c => c == '_');
        return (identifiers * 6 + dots * 3 + underscores * 2) / (double)compact.Length;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiWhitespaceRegex();

    [GeneratedRegex(@"^https?://\S+$")]
    private static partial Regex UrlOnlyRegex();

    [GeneratedRegex(@"^(?:[A-Za-z]:\\|\\\\)\S+$")]
    private static partial Regex PathOnlyRegex();

    [GeneratedRegex(@"^\s*<[/!?]?[A-Za-z][^>]*>")]
    private static partial Regex MarkupRegex();

    [GeneratedRegex(@"[A-Za-z_][A-Za-z0-9_]*\s*=\s*[^=]")]
    private static partial Regex AssignmentRegex();

    [GeneratedRegex(@"[A-Za-z_][A-Za-z0-9_.]*\s*\([^)]*\)\s*[;{]?$", RegexOptions.Multiline)]
    private static partial Regex InvocationRegex();
}
