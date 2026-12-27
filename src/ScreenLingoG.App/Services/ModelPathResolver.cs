using System.Security.Cryptography;
using System.Text;
using ScreenLingoG.App.Interop;
using ScreenLingoG.Core;

namespace ScreenLingoG.App.Services;

/// <summary>
/// llama.cpp's Windows loader uses ANSI file APIs. The application manifest now opts the process
/// into UTF-8, so Unicode paths work directly and this cache is normally not needed. It remains as
/// a fallback for systems where direct loading fails, creating an ASCII-only hard link or copy.
/// ASCII paths are returned untouched.
/// </summary>
public static class ModelPathResolver
{
    public static IReadOnlyList<string> ResolveForNativeLoading(IReadOnlyList<string> shards, string primaryPath)
    {
        List<string> sourcePaths = shards.Count > 0
            ? shards.Select(Path.GetFullPath).ToList()
            : [Path.GetFullPath(primaryPath)];

        if (sourcePaths.All(IsAsciiPath) && IsAsciiPath(primaryPath))
        {
            return sourcePaths;
        }

        string cacheRoot = GetCacheRoot();
        string keyMaterial = string.Join("\u001f", sourcePaths.Select(p =>
        {
            var info = new FileInfo(p);
            return $"{p}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        }));
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(keyMaterial)))[..16].ToLowerInvariant();
        string cacheDirectory = Path.Combine(cacheRoot, key);
        Directory.CreateDirectory(cacheDirectory);

        var resolved = new List<string>(sourcePaths.Count);
        for (int i = 0; i < sourcePaths.Count; i++)
        {
            string source = sourcePaths[i];
            string targetName = sourcePaths.Count == 1
                ? "model.gguf"
                : $"model-{i + 1:00000}-of-{sourcePaths.Count:00000}.gguf";
            string target = Path.Combine(cacheDirectory, targetName);
            var sourceInfo = new FileInfo(source);
            if (File.Exists(target) && new FileInfo(target).Length == sourceInfo.Length)
            {
                resolved.Add(target);
                continue;
            }

            TryDelete(target);
            if (!NativeMethods.CreateHardLink(target, source, IntPtr.Zero))
            {
                string temp = target + ".tmp";
                File.Copy(source, temp, overwrite: true);
                File.Move(temp, target, overwrite: true);
            }

            resolved.Add(target);
        }

        return resolved;
    }

    private static bool IsAsciiPath(string path) => path.All(c => c < 128);

    private static string GetCacheRoot()
    {
        var candidates = new List<string>();
        if (IsAsciiPath(AppPaths.DataDirectory))
        {
            candidates.Add(Path.Combine(AppPaths.DataDirectory, "native-model-cache"));
        }

        string publicDirectory = Environment.GetEnvironmentVariable("PUBLIC") ?? @"C:\Users\Public";
        if (IsAsciiPath(publicDirectory))
        {
            candidates.Add(Path.Combine(publicDirectory, "ScreenLingoG", "native-model-cache"));
        }

        string programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (IsAsciiPath(programData))
        {
            candidates.Add(Path.Combine(programData, "ScreenLingoG", "native-model-cache"));
        }

        var failures = new List<string>();
        foreach (string candidate in candidates)
        {
            try
            {
                Directory.CreateDirectory(candidate);
                return candidate;
            }
            catch (Exception ex)
            {
                failures.Add($"{candidate}：{ex.Message}");
            }
        }

        throw new IOException(
            "模型路径包含非 ASCII 字符，且无法创建可用的纯英文运行时缓存目录。请把模型移动到纯英文路径（例如 D:\\Models）后重试。" +
            (failures.Count > 0 ? "\n" + string.Join("\n", failures) : string.Empty));
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // A stale cache file may still be locked; fall through to the copy error for a clear message.
        }
    }
}
