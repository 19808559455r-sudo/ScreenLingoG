using System.Text;
using System.Text.RegularExpressions;

namespace ScreenLingoG.Core;

public sealed class GgufInfo
{
    public string Name { get; init; } = string.Empty;

    public string Architecture { get; init; } = string.Empty;

    public string Quantization { get; init; } = "未知";

    public int FingerprintVersion { get; init; }

    public int? ContextLength { get; init; }

    public int? BlockCount { get; init; }

    public int? EmbeddingLength { get; init; }

    public int? HeadCount { get; init; }

    public int? HeadCountKv { get; init; }

    public string? License { get; init; }

    public string? ChatTemplate { get; init; }

    public long TotalSizeBytes { get; init; }

    public long EstimatedVramBytes { get; init; }

    public List<string> ShardPaths { get; init; } = [];

    public bool IsSplit => ShardPaths.Count > 1;
}

public static partial class GgufInspector
{
    private const int MaxMetadataEntries = 200_000;
    private const int MaxStringLength = 16 * 1024 * 1024;
    private const long MaxArrayElements = 100_000_000;

    public static GgufInfo Inspect(string path)
    {
        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("找不到 GGUF 模型文件。", fullPath);
        }

        List<string> shards = FindShards(fullPath);
        long totalSize = shards.Sum(p => new FileInfo(p).Length);

        var metadata = new Dictionary<string, object>(StringComparer.Ordinal);
        int version;
        using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
        {
            uint magic = reader.ReadUInt32();
            if (magic != 0x46554747)
            {
                throw new InvalidDataException("不是有效的 GGUF 文件（文件头不匹配）。");
            }

            version = unchecked((int)reader.ReadUInt32());
            if (version < 1 || version > 10)
            {
                throw new InvalidDataException($"不支持的 GGUF 版本：{version}。");
            }

            ulong tensorCount = reader.ReadUInt64();
            ulong metadataCount = reader.ReadUInt64();
            if (metadataCount > MaxMetadataEntries)
            {
                throw new InvalidDataException("GGUF 元数据条目数量异常，文件可能已损坏。");
            }

            _ = tensorCount;

            for (ulong i = 0; i < metadataCount; i++)
            {
                string key = ReadString(reader);
                uint type = reader.ReadUInt32();
                bool capture = ShouldCapture(key);
                object? value = ReadValue(reader, type, capture, 0);
                if (capture && value is not null)
                {
                    metadata[key] = value;
                }
            }
        }

        string fileName = Path.GetFileName(WithoutShardSuffix(fullPath));
        string architecture = GetString(metadata, "general.architecture") ?? string.Empty;
        string name = GetString(metadata, "general.name") ?? Path.GetFileNameWithoutExtension(fileName);
        string? license = GetString(metadata, "general.license") ?? GetString(metadata, "general.license.name");
        string? chatTemplate = GetString(metadata, "tokenizer.chat_template") ?? GetString(metadata, "tokenizer.chat_template.default");

        int? context = GetInt(metadata, architecture + ".context_length") ?? GetInt(metadata, "general.context_length");
        int? blocks = GetInt(metadata, architecture + ".block_count");
        int? embedding = GetInt(metadata, architecture + ".embedding_length");
        int? heads = GetInt(metadata, architecture + ".attention.head_count");
        int? kvHeads = GetInt(metadata, architecture + ".attention.head_count_kv");

        string quantization = InferQuantization(metadata, fileName);
        // Models can advertise very large maximum contexts (for example 256K). This app uses
        // 8192 tokens by default for per-block translation, so estimating at the maximum context
        // would show an unrealistic multi-ten-GB number for a 7B model.
        int estimateContext = context is > 0 ? Math.Min(context.Value, 8192) : 4096;
        long estimatedVram = EstimateVram(totalSize, estimateContext, blocks ?? 0, embedding ?? 0, heads ?? 0, kvHeads ?? heads ?? 0);

        return new GgufInfo
        {
            Name = name,
            Architecture = architecture,
            Quantization = quantization,
            FingerprintVersion = version,
            ContextLength = context,
            BlockCount = blocks,
            EmbeddingLength = embedding,
            HeadCount = heads,
            HeadCountKv = kvHeads,
            License = license,
            ChatTemplate = chatTemplate,
            TotalSizeBytes = totalSize,
            EstimatedVramBytes = estimatedVram,
            ShardPaths = shards
        };
    }

    public static List<string> FindShards(string primaryPath)
    {
        string full = Path.GetFullPath(primaryPath);
        string directory = Path.GetDirectoryName(full) ?? ".";
        string fileName = Path.GetFileName(full);
        Match match = SplitRegex().Match(fileName);
        if (!match.Success)
        {
            return [full];
        }

        int total = int.Parse(match.Groups[2].Value);
        if (total <= 0 || total > 999)
        {
            throw new InvalidDataException("GGUF 分片编号无效。");
        }

        string prefix = fileName[..match.Index];
        var shards = new List<string>();
        for (int i = 1; i <= total; i++)
        {
            string candidate = Path.Combine(directory, $"{prefix}-{i:00000}-of-{total:00000}.gguf");
            if (!File.Exists(candidate))
            {
                throw new InvalidDataException($"分片缺失：{Path.GetFileName(candidate)}。请把同一模型的全部分片放在同一目录。");
            }

            shards.Add(candidate);
        }

        return shards;
    }

    private static string WithoutShardSuffix(string path)
    {
        string fileName = Path.GetFileName(path);
        Match match = SplitRegex().Match(fileName);
        return match.Success ? fileName[..match.Index] + ".gguf" : fileName;
    }

    private static long EstimateVram(long weightsBytes, int contextSize, int layers, int embedding, int heads, int kvHeads)
    {
        if (layers <= 0 || embedding <= 0 || heads <= 0)
        {
            return weightsBytes + 512L * 1024 * 1024;
        }

        if (kvHeads <= 0 || kvHeads > heads)
        {
            kvHeads = heads;
        }

        int headDim = Math.Max(1, embedding / heads);
        // K and V, F16 (2 bytes), for each layer/token/kv head, plus a conservative 768 MB compute buffer.
        long kvCache = Math.Max(1L, layers) * Math.Max(1, contextSize) * headDim * kvHeads * 2L * 2L;
        return weightsBytes + kvCache + 768L * 1024 * 1024;
    }

    private static string InferQuantization(Dictionary<string, object> metadata, string fileName)
    {
        if (metadata.TryGetValue("general.file_type", out object? fileTypeObj))
        {
            uint fileType = fileTypeObj switch
            {
                byte b => b,
                ushort s => s,
                uint u => u,
                int i => (uint)i,
                long l => (uint)l,
                ulong ul => (uint)ul,
                _ => uint.MaxValue
            };

            string? mapped = fileType switch
            {
                0 => "F32",
                1 => "F16",
                2 => "Q4_0",
                3 => "Q4_1",
                4 => "Q4_2",
                5 => "Q4_3",
                6 => "Q5_0",
                7 => "Q5_1",
                8 => "Q8_0",
                9 => "Q8_1",
                10 => "Q2_K",
                11 => "Q3_K_S",
                12 => "Q3_K_M",
                13 => "Q3_K_L",
                14 => "Q4_K_S",
                15 => "Q4_K_M",
                16 => "Q5_K_S",
                17 => "Q5_K_M",
                18 => "Q6_K",
                19 => "IQ2_XXS",
                20 => "IQ2_XS",
                _ => null
            };

            if (mapped is not null)
            {
                return mapped;
            }
        }

        Match quant = QuantRegex().Match(fileName);
        return quant.Success ? quant.Groups[1].Value.ToUpperInvariant() : "未知";
    }

    private static bool ShouldCapture(string key)
    {
        return key is "general.name" or "general.architecture" or "general.license" or "general.license.name"
                   or "general.file_type" or "tokenizer.chat_template" or "tokenizer.chat_template.default"
                   or "general.context_length"
               || key.EndsWith(".context_length", StringComparison.Ordinal)
               || key.EndsWith(".block_count", StringComparison.Ordinal)
               || key.EndsWith(".embedding_length", StringComparison.Ordinal)
               || key.EndsWith(".attention.head_count", StringComparison.Ordinal)
               || key.EndsWith(".attention.head_count_kv", StringComparison.Ordinal)
               || key.EndsWith(".attention.head_count_kv", StringComparison.Ordinal);
    }

    private static object? ReadValue(BinaryReader reader, uint type, bool capture, int depth)
    {
        switch (type)
        {
            case 0:
                return reader.ReadByte();
            case 1:
                return reader.ReadSByte();
            case 2:
                return reader.ReadUInt16();
            case 3:
                return reader.ReadInt16();
            case 4:
                return reader.ReadUInt32();
            case 5:
                return reader.ReadInt32();
            case 6:
                return reader.ReadSingle();
            case 7:
                return reader.ReadBoolean();
            case 8:
                string text = ReadString(reader);
                return capture ? text : null;
            case 9:
                uint elementType = reader.ReadUInt32();
                ulong count = reader.ReadUInt64();
                if (count > MaxArrayElements)
                {
                    throw new InvalidDataException("GGUF 数组过长，文件可能已损坏。");
                }

                for (ulong i = 0; i < count; i++)
                {
                    _ = ReadValue(reader, elementType, false, depth + 1);
                }

                return null;
            case 10:
                return reader.ReadUInt64();
            case 11:
                return reader.ReadInt64();
            case 12:
                return reader.ReadDouble();
            default:
                throw new InvalidDataException($"GGUF 元数据类型未知：{type}。");
        }
    }

    private static string ReadString(BinaryReader reader)
    {
        ulong length = reader.ReadUInt64();
        if (length > MaxStringLength)
        {
            throw new InvalidDataException("GGUF 字符串过长，文件可能已损坏。");
        }

        byte[] bytes = reader.ReadBytes((int)length);
        if (bytes.Length != (int)length)
        {
            throw new EndOfStreamException("GGUF 文件在字符串读取时提前结束。");
        }

        return Encoding.UTF8.GetString(bytes);
    }

    private static string? GetString(Dictionary<string, object> metadata, string key) =>
        metadata.TryGetValue(key, out object? value) ? value as string : null;

    private static int? GetInt(Dictionary<string, object> metadata, string key)
    {
        if (!metadata.TryGetValue(key, out object? value))
        {
            return null;
        }

        try
        {
            return value switch
            {
                byte b => b,
                sbyte sb => sb,
                ushort us => us,
                short s => s,
                uint u => checked((int)u),
                int i => i,
                long l => checked((int)l),
                ulong ul => checked((int)ul),
                _ => null
            };
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"-(\d{5})-of-(\d{5})\.gguf$", RegexOptions.IgnoreCase)]
    private static partial Regex SplitRegex();

    [GeneratedRegex(@"(?i)(IQ\d+_[A-Z0-9_]+|Q\d+_K_[SML]|Q\d+_K|Q\d+_\d|Q\d+_[01]|F16|F32|BF16)")]
    private static partial Regex QuantRegex();
}
