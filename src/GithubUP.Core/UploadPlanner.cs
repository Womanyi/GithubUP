namespace GithubUP.Core;

public sealed class PlanFile
{
    /// <summary>快速上传：仓库内相对路径；Release 文件夹：zip 内条目路径（含文件夹名）。</summary>
    public string RelativePath { get; set; } = string.Empty;
    public string SourcePath { get; set; } = string.Empty;
    public long Size { get; set; }
}

public sealed class PlanAsset
{
    public string AssetName { get; set; } = string.Empty;
    /// <summary>创建 Release 之前：所选文件夹的名字。</summary>
    public string DisplayName { get; set; } = string.Empty;
    public bool IsFolder { get; set; }
    public string SourcePath { get; set; } = string.Empty;
    public long Size { get; set; }
    public List<PlanFile> Files { get; set; } = new();
    public List<string> EmptyDirs { get; set; } = new();
}

public sealed class UploadPlan
{
    public UploadMode Mode { get; set; }
    public List<string> Inputs { get; set; } = new();
    /// <summary>将进入仓库 / 压缩包的相对路径（正斜杠）。</summary>
    public List<string> IncludedPaths { get; set; } = new();
    /// <summary>为空文件夹生成的 .gitkeep。</summary>
    public List<string> GeneratedPaths { get; set; } = new();
    /// <summary>被忽略的路径示例（目录只记目录本身）。</summary>
    public List<string> IgnoredPaths { get; set; } = new();
    public int IgnoredCount { get; set; }
    public long TotalBytes { get; set; }
    public List<PlanFile> Files { get; set; } = new();
    public List<PlanAsset> Assets { get; set; } = new();
    public List<string> SensitiveFiles { get; set; } = new();
    public List<string> TooLargeFiles { get; set; } = new();
    public List<string> Conflicts { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public bool IsValid => Errors.Count == 0 && Conflicts.Count == 0 && TooLargeFiles.Count == 0;
}

/// <summary>把选择的文件与文件夹展开成上传清单：忽略规则、重名冲突、敏感文件、大小上限都在这里一次判定。</summary>
public sealed class UploadPlanner
{
    public const long DefaultMaxFileBytes = 100L * 1024 * 1024;
    public const long DefaultMaxReleaseAssetBytes = 2L * 1024 * 1024 * 1024;
    private const int MaxIgnoredPathSamples = 400;

    private readonly IgnoreMatcher _matcher;
    private readonly long _maxFileBytes;
    private readonly long _maxReleaseAssetBytes;
    private readonly string _dataDir;

    public UploadPlanner(IgnoreMatcher matcher, long maxFileBytes = DefaultMaxFileBytes, long maxReleaseAssetBytes = DefaultMaxReleaseAssetBytes, string? dataDir = null)
    {
        _matcher = matcher;
        _maxFileBytes = maxFileBytes;
        _maxReleaseAssetBytes = maxReleaseAssetBytes;
        _dataDir = Path.GetFullPath(dataDir ?? AppPaths.DataDir).TrimEnd('\\', '/');
    }

    public UploadPlan Plan(TaskRequest request)
    {
        var plan = new UploadPlan { Mode = request.Mode };
        var roots = new Dictionary<string, (string Kind, string Path)>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (request.Paths is null || request.Paths.Count == 0)
        {
            plan.Errors.Add("还没有选择文件或文件夹。");
            return plan;
        }

        foreach (var raw in request.Paths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                plan.Errors.Add("路径为空。");
                continue;
            }

            string full;
            try
            {
                full = Path.GetFullPath(raw.Trim());
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                plan.Errors.Add($"路径无效：{raw}");
                continue;
            }

            var isFile = File.Exists(full);
            var isDir = !isFile && Directory.Exists(full);
            if (!isFile && !isDir)
            {
                plan.Errors.Add($"路径不存在：{raw}");
                continue;
            }

            if (IsSameOrUnder(full, _dataDir))
            {
                plan.Errors.Add($"不能选择 GithubUP 自己的数据目录（其中保存着账号、日志与配对口令）：{raw}");
                continue;
            }

            if (!seen.Add(full))
            {
                continue;
            }

            plan.Inputs.Add(full);

            if (isFile)
            {
                var name = Path.GetFileName(full);
                if (string.IsNullOrEmpty(name))
                {
                    plan.Errors.Add($"路径无效：{raw}");
                    continue;
                }

                if (_matcher.IsIgnored(name, false))
                {
                    AddIgnored(plan, name);
                    continue;
                }

                var key = request.Mode == UploadMode.Release ? name : name;
                if (!CheckTopName(plan, roots, key, "文件", full))
                {
                    continue;
                }

                long size;
                try
                {
                    size = new FileInfo(full).Length;
                }
                catch (IOException)
                {
                    plan.Errors.Add($"无法读取文件：{raw}");
                    continue;
                }

                var file = new PlanFile { RelativePath = name, SourcePath = full, Size = size };
                plan.Files.Add(file);
                plan.IncludedPaths.Add(name);
                plan.TotalBytes += size;
                CheckSensitive(plan, name);
                if (request.Mode == UploadMode.Quick && size > _maxFileBytes)
                {
                    plan.TooLargeFiles.Add(name);
                }

                if (request.Mode == UploadMode.Release)
                {
                    var asset = new PlanAsset { AssetName = name, DisplayName = name, IsFolder = false, SourcePath = full, Size = size };
                    asset.Files.Add(file);
                    plan.Assets.Add(asset);
                }
            }
            else
            {
                var info = new DirectoryInfo(full);
                var root = Path.GetPathRoot(full)?.TrimEnd('\\', '/');
                if (string.Equals(full.TrimEnd('\\', '/'), root, StringComparison.OrdinalIgnoreCase))
                {
                    plan.Errors.Add("不能上传整个磁盘根目录，请选择具体的文件夹。");
                    continue;
                }

                var folderName = info.Name;
                if (string.IsNullOrEmpty(folderName))
                {
                    plan.Errors.Add($"路径无效：{raw}");
                    continue;
                }

                var key = request.Mode == UploadMode.Release ? folderName + ".zip" : folderName;
                if (!CheckTopName(plan, roots, key, "文件夹", full))
                {
                    continue;
                }

                PlanAsset? asset = null;
                if (request.Mode == UploadMode.Release)
                {
                    asset = new PlanAsset { AssetName = folderName + ".zip", DisplayName = folderName, IsFolder = true, SourcePath = full };
                }

                WalkDirectory(full, folderName, request.Mode, plan, asset);
                if (asset is not null && asset.Files.Count > 0)
                {
                    plan.Assets.Add(asset);
                }
            }
        }

        Validate(plan, request.Mode);
        return plan;
    }

    private void WalkDirectory(string dirFull, string relPrefix, UploadMode mode, UploadPlan plan, PlanAsset? asset)
    {
        List<string> entries;
        try
        {
            entries = Directory.EnumerateFileSystemEntries(dirFull).OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            plan.Errors.Add($"无法读取文件夹：{dirFull}（{ex.Message}）");
            return;
        }

        if (entries.Count == 0)
        {
            if (mode == UploadMode.Quick)
            {
                var marker = relPrefix + "/.gitkeep";
                plan.GeneratedPaths.Add(marker);
            }
            else if (mode == UploadMode.Release && asset is not null)
            {
                asset.EmptyDirs.Add(relPrefix + "/");
            }

            return;
        }

        foreach (var entry in entries)
        {
            var name = Path.GetFileName(entry);
            var rel = relPrefix + "/" + name;
            FileAttributes attrs;
            try
            {
                attrs = File.GetAttributes(entry);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                plan.Errors.Add($"无法读取：{rel}");
                continue;
            }

            var isDir = (attrs & FileAttributes.Directory) != 0;
            var isReparse = (attrs & FileAttributes.ReparsePoint) != 0;

            if (isDir)
            {
                if (_matcher.IsIgnored(rel, true) || IsSameOrUnder(entry, _dataDir))
                {
                    var count = CountFiles(entry);
                    plan.IgnoredCount += count;
                    AddIgnored(plan, rel + "/");
                    continue;
                }

                if (isReparse)
                {
                    // 不跟随目录联接/符号链接，避免死循环或意外上传到工作区之外。
                    plan.IgnoredCount += 1;
                    AddIgnored(plan, rel + "/");
                    continue;
                }

                WalkDirectory(entry, rel, mode, plan, asset);
            }
            else
            {
                if (_matcher.IsIgnored(rel, false) || IsSameOrUnder(entry, _dataDir))
                {
                    plan.IgnoredCount += 1;
                    AddIgnored(plan, rel);
                    continue;
                }

                if (isReparse)
                {
                    plan.IgnoredCount += 1;
                    AddIgnored(plan, rel);
                    continue;
                }

                long size;
                try
                {
                    size = new FileInfo(entry).Length;
                }
                catch (IOException)
                {
                    plan.Errors.Add($"无法读取文件：{rel}");
                    continue;
                }

                var file = new PlanFile { RelativePath = rel, SourcePath = entry, Size = size };
                plan.Files.Add(file);
                plan.IncludedPaths.Add(rel);
                asset?.Files.Add(file);
                plan.TotalBytes += size;
                CheckSensitive(plan, rel);
                if (mode == UploadMode.Quick && size > _maxFileBytes)
                {
                    plan.TooLargeFiles.Add(rel);
                }
            }
        }
    }

    private void Validate(UploadPlan plan, UploadMode mode)
    {
        plan.SensitiveFiles = plan.SensitiveFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (mode == UploadMode.Quick)
        {
            if (plan.Files.Count == 0 && plan.GeneratedPaths.Count == 0 && plan.Errors.Count == 0 && plan.Conflicts.Count == 0)
            {
                plan.Errors.Add("没有可上传的文件：所选内容全部被忽略，或没有可读取的文件。");
            }

            if (plan.TooLargeFiles.Count > 0)
            {
                var sample = string.Join("、", plan.TooLargeFiles.Take(3));
                var more = plan.TooLargeFiles.Count > 3 ? $" 等 {plan.TooLargeFiles.Count} 个" : string.Empty;
                plan.Errors.Add($"超过 100MB 的文件不能放进普通 Git 提交：{sample}{more}。需要 Git LFS 或改为 Release 上传。");
            }
        }
        else if (mode == UploadMode.Release)
        {
            plan.Assets.RemoveAll(a => a.Files.Count == 0);
            foreach (var asset in plan.Assets)
            {
                asset.Size = asset.Files.Sum(f => f.Size);
            }

            if (plan.Assets.Count == 0 && plan.Errors.Count == 0 && plan.Conflicts.Count == 0)
            {
                plan.Errors.Add("没有可上传的文件：所选内容全部被忽略或文件夹为空。");
            }

            foreach (var asset in plan.Assets.Where(a => a.Size > _maxReleaseAssetBytes))
            {
                plan.Errors.Add($"Release 附件 {asset.AssetName} 的大小超过 GitHub 的 2GB 单附件上限。");
            }
        }
    }

    private static bool CheckTopName(UploadPlan plan, Dictionary<string, (string Kind, string Path)> roots, string key, string kind, string full)
    {
        if (roots.TryGetValue(key, out var prev))
        {
            plan.Conflicts.Add($"重名冲突：{key}（{kind}）与「{prev.Path}」在目标中同名。请移除其中一个后再上传，不会覆盖。");
            return false;
        }

        roots[key] = (kind, full);
        return true;
    }

    private static void CheckSensitive(UploadPlan plan, string rel)
    {
        if (SensitiveFileDetector.Detect(rel) is not null)
        {
            plan.SensitiveFiles.Add(rel);
        }
    }

    private static void AddIgnored(UploadPlan plan, string rel)
    {
        if (plan.IgnoredPaths.Count < MaxIgnoredPathSamples)
        {
            plan.IgnoredPaths.Add(rel);
        }
    }

    private static int CountFiles(string dir)
    {
        var count = 0;
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
            {
                var attrs = File.GetAttributes(entry);
                if ((attrs & FileAttributes.Directory) != 0)
                {
                    if ((attrs & FileAttributes.ReparsePoint) == 0)
                    {
                        count += CountFiles(entry);
                    }
                }
                else
                {
                    count++;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return count;
    }

    internal static bool IsSameOrUnder(string path, string dir)
    {
        var p = Path.GetFullPath(path).TrimEnd('\\', '/');
        var d = Path.GetFullPath(dir).TrimEnd('\\', '/');
        if (string.Equals(p, d, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return p.Length > d.Length && p.StartsWith(d, StringComparison.OrdinalIgnoreCase) && (p[d.Length] == '\\' || p[d.Length] == '/');
    }
}
