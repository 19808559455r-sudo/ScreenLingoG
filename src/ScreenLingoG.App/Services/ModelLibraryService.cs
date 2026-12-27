using ScreenLingoG.Core;

namespace ScreenLingoG.App.Services;

public sealed class ModelLibraryDocument
{
    public List<ModelDefinition> Models { get; set; } = [];
}

public sealed class ModelLibraryService
{
    private readonly JsonFileStore<ModelLibraryDocument> store;
    private readonly object gate = new();
    private ModelLibraryDocument document;

    public ModelLibraryService()
    {
        store = new JsonFileStore<ModelLibraryDocument>(AppPaths.ModelLibraryPath);
        document = store.Load();
        RefreshBuiltInModels();
    }

    public event EventHandler? Changed;

    public IReadOnlyList<ModelDefinition> Models
    {
        get
        {
            lock (gate)
            {
                return document.Models.Select(Clone).ToArray();
            }
        }
    }

    public ModelDefinition? Resolve(string? id)
    {
        lock (gate)
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                ModelDefinition? byId = document.Models.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.Ordinal));
                if (byId is not null)
                {
                    return Clone(byId);
                }
            }

            return null;
        }
    }

    public ModelDefinition? ResolveOrFirst(string? id)
    {
        return Resolve(id) ?? Models.FirstOrDefault();
    }

    public async Task<ModelDefinition> ImportAsync(
        string sourcePath,
        bool copyToLibrary,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        string fullPath = Path.GetFullPath(sourcePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("找不到所选的 GGUF 文件。", fullPath);
        }

        // Parsing and copying may take a while for a 10+ GB model; never do it on the UI thread.
        (GgufInfo info, List<string> finalShards) = await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            GgufInfo parsed = GgufInspector.Inspect(fullPath);
            List<string> shards = parsed.ShardPaths;

            if (!copyToLibrary)
            {
                return (parsed, shards);
            }

            string safeName = MakeSafeFolderName(parsed.Name);
            string folderName = safeName + "-" + Guid.NewGuid().ToString("N")[..8];
            string destinationFolder = Path.Combine(AppPaths.ModelsDirectory, folderName);
            Directory.CreateDirectory(destinationFolder);

            var copied = new List<string>();
            long total = Math.Max(1, shards.Sum(p => new FileInfo(p).Length));
            long done = 0;
            foreach (string shard in shards)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string destination = Path.Combine(destinationFolder, Path.GetFileName(shard));
                using (var input = new FileStream(shard, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[4 * 1024 * 1024];
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, read);
                        done += read;
                        progress?.Report(done / (double)total);
                    }
                }

                copied.Add(destination);
            }

            return (parsed, copied);
        }, cancellationToken).ConfigureAwait(false);

        var model = new ModelDefinition
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = string.IsNullOrWhiteSpace(info.Name) ? Path.GetFileNameWithoutExtension(fullPath) : info.Name,
            Path = finalShards[0],
            ShardPaths = finalShards,
            SizeBytes = info.TotalSizeBytes,
            Architecture = info.Architecture,
            Quantization = info.Quantization,
            ContextLength = info.ContextLength,
            License = info.License,
            ChatTemplate = info.ChatTemplate,
            IsBuiltIn = false,
            IsSplit = info.IsSplit,
            EstimatedVramBytes = info.EstimatedVramBytes,
            ImportedAt = DateTimeOffset.Now,
            SelfTest = SelfTestStatus.NotRun
        };

        lock (gate)
        {
            ModelDefinition? duplicate = document.Models.FirstOrDefault(m =>
                string.Equals(m.Path, fullPath, StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(m.Name, model.Name, StringComparison.OrdinalIgnoreCase) && m.SizeBytes == model.SizeBytes));
            if (duplicate is not null)
            {
                // Do not leave a copy behind when the same model is already in the library.
                if (copyToLibrary)
                {
                    TryDeleteImportedFiles(finalShards);
                }

                return Clone(duplicate);
            }

            document.Models.Add(Clone(model));
            store.Save(document);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return model;
    }

    public bool Rename(string id, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
        {
            return false;
        }

        lock (gate)
        {
            ModelDefinition? model = document.Models.FirstOrDefault(m => m.Id == id);
            if (model is null)
            {
                return false;
            }

            model.Name = newName.Trim();
            store.Save(document);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool Delete(string id, AppSettings settings)
    {
        ModelDefinition? removed = null;
        lock (gate)
        {
            removed = document.Models.FirstOrDefault(m => m.Id == id);
            if (removed is null || removed.IsBuiltIn)
            {
                return false;
            }

            document.Models.Remove(removed);
            store.Save(document);
        }

        if (IsInside(removed.Path, AppPaths.ModelsDirectory))
        {
            TryDeleteImportedFiles(removed.ShardPaths.Count > 0 ? removed.ShardPaths : [removed.Path]);
        }

        if (settings.ScreenModelId == id)
        {
            settings.ScreenModelId = null;
        }

        if (settings.InputModelId == id)
        {
            settings.InputModelId = null;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void UpdateSelfTest(string id, SelfTestStatus status, string? message)
    {
        lock (gate)
        {
            ModelDefinition? model = document.Models.FirstOrDefault(m => m.Id == id);
            if (model is null)
            {
                return;
            }

            model.SelfTest = status;
            model.SelfTestMessage = message;
            store.Save(document);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshBuiltInModels()
    {
        string builtInDirectory = Path.Combine(AppContext.BaseDirectory, "Models", "Builtin");
        if (!Directory.Exists(builtInDirectory) ||
            !Directory.EnumerateFiles(builtInDirectory, "*.gguf", SearchOption.TopDirectoryOnly).Any())
        {
            // The no-model variant intentionally ships without Models\Builtin. Remove only stale
            // built-in references left by an earlier full installation; user-imported models are
            // kept, so upgrading a full install to the no-model variant does not break someone's
            // own library. The app then falls back to the first imported model.
            bool removedStale;
            lock (gate)
            {
                removedStale = document.Models.RemoveAll(m => m.IsBuiltIn) > 0;
            }

            if (removedStale)
            {
                store.Save(document);
                Changed?.Invoke(this, EventArgs.Empty);
            }

            return;
        }

        bool changed;
        lock (gate)
        {
            // Builtin entries are tied to the current installation. Older versions left entries
            // pointing at their own install folders in the shared per-user library; keep only the
            // copies that belong to this installation so upgrades do not accumulate duplicates.
            changed = document.Models.RemoveAll(m => m.IsBuiltIn && !IsInsideSafe(m.Path, builtInDirectory)) > 0;
        }

        foreach (string file in Directory.EnumerateFiles(builtInDirectory, "*.gguf", SearchOption.TopDirectoryOnly))
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file), @"-\d{5}-of-\d{5}\.gguf$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) &&
                !Path.GetFileName(file).Contains("-00001-of-", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            lock (gate)
            {
                if (document.Models.Any(m => string.Equals(m.Path, file, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
            }

            try
            {
                GgufInfo info = GgufInspector.Inspect(file);
                var model = new ModelDefinition
                {
                    Id = "builtin:" + Guid.NewGuid().ToString("N")[..8],
                    Name = string.IsNullOrWhiteSpace(info.Name) ? Path.GetFileNameWithoutExtension(file) : info.Name,
                    Path = info.ShardPaths[0],
                    ShardPaths = info.ShardPaths,
                    SizeBytes = info.TotalSizeBytes,
                    Architecture = info.Architecture,
                    Quantization = info.Quantization,
                    ContextLength = info.ContextLength,
                    License = ResolveLicense(file, info.License),
                    ChatTemplate = info.ChatTemplate,
                    IsBuiltIn = true,
                    IsSplit = info.IsSplit,
                    EstimatedVramBytes = info.EstimatedVramBytes,
                    ImportedAt = DateTimeOffset.Now,
                    SelfTest = SelfTestStatus.NotRun
                };

                lock (gate)
                {
                    document.Models.Insert(0, model);
                    changed = true;
                }
            }
            catch (Exception ex)
            {
                lock (gate)
                {
                    // A preinstalled model that cannot be parsed is still visible so the user gets a
                    // clear explanation instead of an unexplained empty library.
                    if (document.Models.All(m => !string.Equals(m.Path, file, StringComparison.OrdinalIgnoreCase)))
                    {
                        document.Models.Insert(0, new ModelDefinition
                        {
                            Id = "builtin:" + Guid.NewGuid().ToString("N")[..8],
                            Name = Path.GetFileName(file),
                            Path = file,
                            IsBuiltIn = true,
                            IsSplit = false,
                            SelfTest = SelfTestStatus.Failed,
                            SelfTestMessage = "无法读取元数据：" + ex.Message
                        });
                        changed = true;
                    }
                }
            }
        }

        lock (gate)
        {
            // Both built-in models are shipped now. Keep them in a stable order with the larger,
            // higher-quality 7B Q4 first, so a blank ScreenModelId still resolves to the documented
            // default; the 1.8B Q8 option remains selectable below it. User imports stay after
            // built-ins and keep their own order.
            var orderedBuiltIns = document.Models
                .Where(m => m.IsBuiltIn)
                .OrderByDescending(m => m.SizeBytes)
                .ToList();
            var imported = document.Models.Where(m => !m.IsBuiltIn).ToList();
            bool reordered = document.Models.Count != orderedBuiltIns.Count + imported.Count ||
                             !document.Models.Take(orderedBuiltIns.Count)
                                 .Select(m => m.Id)
                                 .SequenceEqual(orderedBuiltIns.Select(m => m.Id));
            if (reordered)
            {
                document.Models.Clear();
                document.Models.AddRange(orderedBuiltIns);
                document.Models.AddRange(imported);
                changed = true;
            }

            if (changed)
            {
                store.Save(document);
            }
        }
    }

    private static string? ResolveLicense(string modelFile, string? metadataLicense)
    {
        if (!string.IsNullOrWhiteSpace(metadataLicense))
        {
            return metadataLicense;
        }

        // Some release GGUFs omit general.license metadata. A sidecar file keeps that information
        // visible in the model library without inventing a license for arbitrary user imports.
        try
        {
            string sidecar = modelFile + ".license";
            if (File.Exists(sidecar))
            {
                string text = File.ReadAllText(sidecar).Trim();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }
        }
        catch
        {
            // The model remains usable even if its optional license sidecar cannot be read.
        }

        return null;
    }

    private static void TryDeleteImportedFiles(IEnumerable<string> paths)
    {
        foreach (string path in paths)
        {
            try
            {
                if (IsInside(path, AppPaths.ModelsDirectory) && File.Exists(path))
                {
                    File.Delete(path);
                    string? directory = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory) &&
                        !Directory.EnumerateFileSystemEntries(directory).Any())
                    {
                        Directory.Delete(directory);
                    }
                }
            }
            catch
            {
                // Removing a model from the library should succeed even when a file is momentarily locked.
            }
        }
    }

    private static bool IsInside(string path, string root)
    {
        string fullPath = Path.GetFullPath(path);
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsInsideSafe(string? path, string root)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            return IsInside(path, root);
        }
        catch
        {
            return false;
        }
    }

    private static string MakeSafeFolderName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        string safe = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        if (safe.Length == 0)
        {
            safe = "model";
        }

        return safe.Length > 48 ? safe[..48] : safe;
    }

    private static ModelDefinition Clone(ModelDefinition m) => new()
    {
        Id = m.Id,
        Name = m.Name,
        Path = m.Path,
        SizeBytes = m.SizeBytes,
        Architecture = m.Architecture,
        Quantization = m.Quantization,
        ContextLength = m.ContextLength,
        License = m.License,
        ChatTemplate = m.ChatTemplate,
        FileType = m.FileType,
        IsBuiltIn = m.IsBuiltIn,
        IsSplit = m.IsSplit,
        EstimatedVramBytes = m.EstimatedVramBytes,
        ImportedAt = m.ImportedAt,
        SelfTest = m.SelfTest,
        SelfTestMessage = m.SelfTestMessage,
        ShardPaths = [.. m.ShardPaths]
    };
}
