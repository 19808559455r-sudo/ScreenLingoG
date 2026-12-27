using System.Text.Json.Serialization;

namespace ScreenLingoG.Core;

public enum Language
{
    Chinese,
    English,
    Japanese,
    Russian,
    German,
    French
}

public static class LanguageCatalog
{
    public static IReadOnlyList<Language> All { get; } =
    [
        Language.Chinese,
        Language.English,
        Language.Japanese,
        Language.Russian,
        Language.German,
        Language.French
    ];

    public static string Code(Language language) => language switch
    {
        Language.Chinese => "zh",
        Language.English => "en",
        Language.Japanese => "ja",
        Language.Russian => "ru",
        Language.German => "de",
        Language.French => "fr",
        _ => "en"
    };

    public static string DisplayName(Language language) => language switch
    {
        Language.Chinese => "中文",
        Language.English => "English",
        Language.Japanese => "日本語",
        Language.Russian => "Русский",
        Language.German => "Deutsch",
        Language.French => "Français",
        _ => language.ToString()
    };

    public static string PromptName(Language language) => language switch
    {
        Language.Chinese => "Simplified Chinese",
        Language.English => "English",
        Language.Japanese => "Japanese",
        Language.Russian => "Russian",
        Language.German => "German",
        Language.French => "French",
        _ => "English"
    };

    public static Language? FromCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        foreach (Language language in All)
        {
            if (string.Equals(Code(language), code, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(language.ToString(), code, StringComparison.OrdinalIgnoreCase))
            {
                return language;
            }
        }

        return null;
    }

    public static Language FromCodeOrEnglish(string? code) => FromCode(code) ?? Language.English;
}

/// <summary>Pixel rectangle. X/Y are relative to the captured image or the screen depending on context.</summary>
public readonly record struct RectI(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public int Area => Math.Max(0, Width) * Math.Max(0, Height);

    public bool IsEmpty => Width <= 0 || Height <= 0;

    public RectI Inflate(int pixels) => new(X - pixels, Y - pixels, Width + pixels * 2, Height + pixels * 2);

    public bool Intersects(RectI other) => X < other.Right && Right > other.X && Y < other.Bottom && Bottom > other.Y;

    public int IntersectionArea(RectI other)
    {
        int width = Math.Min(Right, other.Right) - Math.Max(X, other.X);
        int height = Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y);
        return width <= 0 || height <= 0 ? 0 : width * height;
    }

    public static RectI Union(RectI a, RectI b)
    {
        int x = Math.Min(a.X, b.X);
        int y = Math.Min(a.Y, b.Y);
        int right = Math.Max(a.Right, b.Right);
        int bottom = Math.Max(a.Bottom, b.Bottom);
        return new RectI(x, y, right - x, bottom - y);
    }

    public static RectI FromLtrb(double left, double top, double right, double bottom)
    {
        int x = (int)Math.Floor(Math.Min(left, right));
        int y = (int)Math.Floor(Math.Min(top, bottom));
        int w = (int)Math.Ceiling(Math.Abs(right - left));
        int h = (int)Math.Ceiling(Math.Abs(bottom - top));
        return new RectI(x, y, w, h);
    }
}

public readonly record struct OcrGlyph(
    string Text,
    RectI Box,
    double Confidence,
    double InkLuminance = -1);

public sealed record OcrLine(
    string Text,
    RectI Box,
    double Confidence,
    int InkHeight = 0,
    IReadOnlyList<OcrGlyph>? Glyphs = null)
{
    public const double MinUsefulConfidence = 0.30;
}

public sealed record OcrBlock(string Text, RectI Box, IReadOnlyList<OcrLine> Lines);

public sealed record OcrInputImage(byte[] Bgr24, int Width, int Height)
{
    public int Stride => Width * 3;

    public bool IsEmpty => Width <= 0 || Height <= 0 || Bgr24.Length < Width * Height * 3;
}

public sealed record CaptureTargetInfo(IntPtr Handle, string Title, string ProcessName, RectI ClientBounds)
{
    public bool IsValid => Handle != IntPtr.Zero && !ClientBounds.IsEmpty;
}

public enum OcrQuality
{
    Auto,
    GpuMedium,
    CpuSmall
}

public enum CaptureMode
{
    RemoteWindow,
    LocalFullScreen
}

public enum OverlayMode
{
    InPlace,
    Bubble,
    Sidebar
}

public enum ScreenshotDisplayMode
{
    Original,
    Translation,
    SideBySide,
    Overlay
}

public enum GlossaryCategory
{
    General,
    Internet,
    Programming,
    Game,
    User
}

public enum SelfTestStatus
{
    NotRun,
    Passed,
    Failed
}

public sealed class ModelDefinition
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public string Path { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public string Architecture { get; set; } = string.Empty;

    public string Quantization { get; set; } = "未知";

    public int? ContextLength { get; set; }

    public string? License { get; set; }

    public string? ChatTemplate { get; set; }

    public string? FileType { get; set; }

    public bool IsBuiltIn { get; set; }

    public bool IsSplit { get; set; }

    public long EstimatedVramBytes { get; set; }

    public DateTimeOffset ImportedAt { get; set; } = DateTimeOffset.Now;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public SelfTestStatus SelfTest { get; set; } = SelfTestStatus.NotRun;

    public string? SelfTestMessage { get; set; }

    public List<string> ShardPaths { get; set; } = [];

    public string EffectivePath => ShardPaths.Count > 0 ? ShardPaths[0] : Path;
}

public sealed class TranslationHistoryEntry
{
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;

    public string SourceText { get; set; } = string.Empty;

    public string TranslatedText { get; set; } = string.Empty;

    public Language SourceLanguage { get; set; }

    public Language TargetLanguage { get; set; }

    public string? ModelId { get; set; }

    public bool FromScreenshot { get; set; }
}

public sealed class InputHistoryEntry
{
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;

    public string SourceText { get; set; } = string.Empty;

    public string TranslatedText { get; set; } = string.Empty;

    public Language TargetLanguage { get; set; }

    public bool Filled { get; set; }
}

public sealed class TestCaseEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Text { get; set; } = string.Empty;

    public Language SourceLanguage { get; set; }

    public Language TargetLanguage { get; set; }

    public string? Note { get; set; }

    public string? ExpectedKeyword { get; set; }
}
