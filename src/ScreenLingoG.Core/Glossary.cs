using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScreenLingoG.Core;

public sealed class GlossaryEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Source { get; set; } = string.Empty;

    public string Target { get; set; } = string.Empty;

    public Language? SourceLanguage { get; set; }

    public Language? TargetLanguage { get; set; }

    public bool CaseSensitive { get; set; }

    public bool KeepOriginal { get; set; }

    public GlossaryCategory Category { get; set; } = GlossaryCategory.General;

    public string? Note { get; set; }

    public bool Enabled { get; set; } = true;

    public string CategoryDisplayName => Category switch
    {
        GlossaryCategory.General => "通用",
        GlossaryCategory.Internet => "互联网",
        GlossaryCategory.Programming => "编程",
        GlossaryCategory.Game => "游戏",
        GlossaryCategory.User => "用户自定义",
        _ => Category.ToString()
    };
}

public sealed class GlossaryDocument
{
    public int Version { get; set; } = 1;

    public List<GlossaryEntry> Entries { get; set; } = [];
}

public sealed class GlossaryStore
{
    private readonly JsonFileStore<GlossaryDocument> store;
    private GlossaryDocument document;
    private readonly object gate = new();

    public GlossaryStore(string path)
    {
        store = new JsonFileStore<GlossaryDocument>(path);
        document = store.Load();
        if (document.Entries.Count == 0 && !File.Exists(path))
        {
            document = new GlossaryDocument { Version = 1, Entries = CreateDefaults() };
            store.Save(document);
        }
    }

    public event EventHandler? Changed;

    public int Version
    {
        get
        {
            lock (gate)
            {
                return document.Version;
            }
        }
    }

    public IReadOnlyList<GlossaryEntry> Entries
    {
        get
        {
            lock (gate)
            {
                return document.Entries.Select(Clone).ToArray();
            }
        }
    }

    public void Add(GlossaryEntry entry)
    {
        lock (gate)
        {
            if (string.IsNullOrWhiteSpace(entry.Source))
            {
                return;
            }

            entry.Id = string.IsNullOrWhiteSpace(entry.Id) ? Guid.NewGuid().ToString("N") : entry.Id;
            document.Entries.Add(Clone(entry));
            document.Version++;
            store.Save(document);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Update(GlossaryEntry entry)
    {
        lock (gate)
        {
            int index = document.Entries.FindIndex(e => e.Id == entry.Id);
            if (index < 0)
            {
                return;
            }

            document.Entries[index] = Clone(entry);
            document.Version++;
            store.Save(document);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Remove(string id)
    {
        lock (gate)
        {
            if (document.Entries.RemoveAll(e => e.Id == id) == 0)
            {
                return;
            }

            document.Version++;
            store.Save(document);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ClearByCategory(GlossaryCategory category)
    {
        lock (gate)
        {
            if (document.Entries.RemoveAll(e => e.Category == category) == 0)
            {
                return;
            }

            document.Version++;
            store.Save(document);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Import(IEnumerable<GlossaryEntry> entries, bool replace)
    {
        lock (gate)
        {
            if (replace)
            {
                document.Entries.Clear();
            }

            var existing = new HashSet<string>(
                document.Entries.Select(e => $"{e.Source}\u001f{e.SourceLanguage}\u001f{e.TargetLanguage}"),
                StringComparer.OrdinalIgnoreCase);

            foreach (GlossaryEntry entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.Source))
                {
                    continue;
                }

                entry.Id = Guid.NewGuid().ToString("N");
                string key = $"{entry.Source}\u001f{entry.SourceLanguage}\u001f{entry.TargetLanguage}";
                if (existing.Add(key))
                {
                    document.Entries.Add(Clone(entry));
                }
            }

            document.Version++;
            store.Save(document);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<GlossaryEntry> FindMatches(string text, Language sourceLanguage, Language targetLanguage)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        GlossaryEntry[] snapshot;
        lock (gate)
        {
            snapshot = document.Entries.Select(Clone).ToArray();
        }

        var candidates = new List<(GlossaryEntry Entry, int Start, int Length)>();
        foreach (GlossaryEntry entry in snapshot)
        {
            if (!entry.Enabled || string.IsNullOrWhiteSpace(entry.Source))
            {
                continue;
            }

            if (entry.SourceLanguage is not null && entry.SourceLanguage != sourceLanguage)
            {
                continue;
            }

            if (entry.TargetLanguage is not null && entry.TargetLanguage != targetLanguage)
            {
                continue;
            }

            Regex regex = BuildTermRegex(entry.Source, entry.CaseSensitive);
            foreach (Match match in regex.Matches(text))
            {
                if (match.Success)
                {
                    candidates.Add((entry, match.Index, match.Length));
                }
            }
        }

        // Longest matching term wins when two glossary entries overlap in the same text.
        var accepted = new List<(GlossaryEntry Entry, int Start, int Length)>();
        foreach (var candidate in candidates.OrderByDescending(c => c.Length).ThenBy(c => c.Start))
        {
            int end = candidate.Start + candidate.Length;
            bool overlaps = accepted.Any(a => candidate.Start < a.Start + a.Length && end > a.Start);
            if (!overlaps)
            {
                accepted.Add(candidate);
            }
        }

        return accepted
            .OrderBy(a => a.Start)
            .Select(a => a.Entry)
            .DistinctBy(e => e.Id)
            .ToArray();
    }

    /// <summary>
    /// Protects "keep original" glossary terms before the prompt is sent. The returned map restores
    /// them after translation.
    /// </summary>
    public ProtectedText ProtectKeepOriginal(
        string text,
        Language sourceLanguage,
        Language targetLanguage,
        bool protectCodeTokens = true)
    {
        ProtectedText protectedText = protectCodeTokens
            ? CodeProtection.ProtectTokens(text)
            : ProtectedText.Plain(text);
        GlossaryEntry[] entries = FindMatches(text, sourceLanguage, targetLanguage).ToArray();

        foreach (GlossaryEntry entry in entries.Where(e => e.KeepOriginal).OrderByDescending(e => e.Source.Length))
        {
            Regex regex = BuildTermRegex(entry.Source, entry.CaseSensitive);
            protectedText.SetText(regex.Replace(protectedText.Text, match => protectedText.AddProtection(match.Value, "G")));
        }

        // Keep-original entries must not be sent as translate-this pairs; they are already protected.
        return protectedText;
    }

    public static string ExportJson(IEnumerable<GlossaryEntry> entries)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        };
        return JsonSerializer.Serialize(new GlossaryDocument { Version = 1, Entries = [.. entries] }, options);
    }

    public static IReadOnlyList<GlossaryEntry> ImportJson(string json)
    {
        GlossaryDocument? document = JsonSerializer.Deserialize<GlossaryDocument>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        });
        return document?.Entries ?? [];
    }

    public static string ExportCsv(IEnumerable<GlossaryEntry> entries)
    {
        var builder = new StringBuilder();
        builder.AppendLine("source,target,sourceLanguage,targetLanguage,caseSensitive,keepOriginal,category,note,enabled");
        foreach (GlossaryEntry e in entries)
        {
            builder.AppendLine(string.Join(",", new[]
            {
                CsvEscape(e.Source),
                CsvEscape(e.Target),
                CsvEscape(e.SourceLanguage is null ? string.Empty : LanguageCatalog.Code(e.SourceLanguage.Value)),
                CsvEscape(e.TargetLanguage is null ? string.Empty : LanguageCatalog.Code(e.TargetLanguage.Value)),
                e.CaseSensitive ? "true" : "false",
                e.KeepOriginal ? "true" : "false",
                CsvEscape(e.Category.ToString()),
                CsvEscape(e.Note ?? string.Empty),
                e.Enabled ? "true" : "false"
            }));
        }

        return builder.ToString();
    }

    public static IReadOnlyList<GlossaryEntry> ImportCsv(string csv)
    {
        var entries = new List<GlossaryEntry>();
        string[] lines = csv.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length <= 1)
        {
            return entries;
        }

        foreach (string line in lines.Skip(1))
        {
            string[] fields = ParseCsvLine(line);
            if (fields.Length < 2 || string.IsNullOrWhiteSpace(fields[0]))
            {
                continue;
            }

            Enum.TryParse(fields.Length > 6 ? fields[6] : "General", true, out GlossaryCategory category);
            entries.Add(new GlossaryEntry
            {
                Source = fields[0],
                Target = fields.Length > 1 ? fields[1] : string.Empty,
                SourceLanguage = fields.Length > 2 ? LanguageCatalog.FromCode(fields[2]) : null,
                TargetLanguage = fields.Length > 3 ? LanguageCatalog.FromCode(fields[3]) : null,
                CaseSensitive = fields.Length > 4 && bool.TryParse(fields[4], out bool cs) && cs,
                KeepOriginal = fields.Length > 5 && bool.TryParse(fields[5], out bool ko) && ko,
                Category = category,
                Note = fields.Length > 7 ? fields[7] : null,
                Enabled = fields.Length <= 8 || !bool.TryParse(fields[8], out bool en) || en
            });
        }

        return entries;
    }

    public static List<GlossaryEntry> CreateDefaults()
    {
        var entries = new List<GlossaryEntry>();
        void Add(string source, string target, GlossaryCategory category, bool keep = false, string? note = null)
        {
            entries.Add(new GlossaryEntry
            {
                Source = source,
                Target = target,
                SourceLanguage = Language.English,
                TargetLanguage = Language.Chinese,
                Category = category,
                KeepOriginal = keep,
                Note = note
            });
        }

        Add("pull request", "拉取请求", GlossaryCategory.Programming);
        Add("repository", "仓库", GlossaryCategory.Programming);
        Add("commit", "提交", GlossaryCategory.Programming);
        Add("branch", "分支", GlossaryCategory.Programming);
        Add("merge conflict", "合并冲突", GlossaryCategory.Programming);
        Add("stack trace", "堆栈跟踪", GlossaryCategory.Programming);
        Add("dependency", "依赖项", GlossaryCategory.Programming);
        Add("build", "构建", GlossaryCategory.Programming);
        Add("deploy", "部署", GlossaryCategory.Programming);
        Add("API", "API", GlossaryCategory.Programming, keep: true);
        Add("SDK", "SDK", GlossaryCategory.Programming, keep: true);
        Add("IDE", "IDE", GlossaryCategory.Programming, keep: true);
        Add("URL", "URL", GlossaryCategory.Programming, keep: true);

        Add("download", "下载", GlossaryCategory.Internet);
        Add("upload", "上传", GlossaryCategory.Internet);
        Add("account", "账户", GlossaryCategory.Internet);
        Add("sign in", "登录", GlossaryCategory.Internet);
        Add("log in", "登录", GlossaryCategory.Internet);
        Add("sign out", "退出登录", GlossaryCategory.Internet);
        Add("notification", "通知", GlossaryCategory.Internet);
        Add("homepage", "主页", GlossaryCategory.Internet);

        Add("quest", "任务", GlossaryCategory.Game);
        Add("inventory", "物品栏", GlossaryCategory.Game);
        Add("achievement", "成就", GlossaryCategory.Game);
        Add("checkpoint", "检查点", GlossaryCategory.Game);
        Add("multiplayer", "多人游戏", GlossaryCategory.Game);
        Add("single player", "单人游戏", GlossaryCategory.Game);
        Add("difficulty", "难度", GlossaryCategory.Game);
        Add("health", "生命值", GlossaryCategory.Game, note: "根据游戏语境可改为“血量”");
        Add("mana", "法力值", GlossaryCategory.Game);
        Add("NPC", "NPC", GlossaryCategory.Game, keep: true);
        Add("HUD", "HUD", GlossaryCategory.Game, keep: true);
        Add("FPS", "FPS", GlossaryCategory.Game, keep: true, note: "帧率或第一人称射击，视语境而定");

        Add("settings", "设置", GlossaryCategory.General);
        Add("save", "保存", GlossaryCategory.General);
        Add("cancel", "取消", GlossaryCategory.General);
        Add("confirm", "确认", GlossaryCategory.General);
        Add("search", "搜索", GlossaryCategory.General);
        Add("warning", "警告", GlossaryCategory.General);
        Add("error", "错误", GlossaryCategory.General);
        return entries;
    }

    private static GlossaryEntry Clone(GlossaryEntry e) => new()
    {
        Id = e.Id,
        Source = e.Source,
        Target = e.Target,
        SourceLanguage = e.SourceLanguage,
        TargetLanguage = e.TargetLanguage,
        CaseSensitive = e.CaseSensitive,
        KeepOriginal = e.KeepOriginal,
        Category = e.Category,
        Note = e.Note,
        Enabled = e.Enabled
    };

    private static Regex BuildTermRegex(string term, bool caseSensitive)
    {
        string escaped = Regex.Escape(term.Trim());
        bool startsWord = term.Length > 0 && (char.IsLetterOrDigit(term[0]) || term[0] == '_');
        bool endsWord = term.Length > 0 && (char.IsLetterOrDigit(term[^1]) || term[^1] == '_');
        string pattern = (startsWord ? @"(?<![\p{L}\p{N}_])" : string.Empty) + escaped + (endsWord ? @"(?![\p{L}\p{N}_])" : string.Empty);
        RegexOptions options = RegexOptions.CultureInvariant;
        if (!caseSensitive)
        {
            options |= RegexOptions.IgnoreCase;
        }

        return new Regex(pattern, options);
    }

    private static string CsvEscape(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
        {
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        return value;
    }

    private static string[] ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString());
        return [.. fields];
    }
}
