namespace GithubUP.Core;

public sealed class PlanFile
{
    /// <summary>上传到远端的相对路径（中文已按全拼转换；快速上传为仓库内路径，Release 为附件名来源）。</summary>
    public string RelativePath { get; set; } = string.Empty;
    /// <summary>本地所选内容的原始相对路径（未转换，仅供展示“原文件 → 远端名称”）。</summary>
    public string OriginalRelativePath { get; set; } = string.Empty;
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
    /// <summary>超过 100 MiB、但在 Git LFS 单文件上限内，将通过 Git LFS 提交的文件。</summary>
    public List<string> LargeFilesForLfs { get; set; } = new();
    /// <summary>超过单个文件分卷阈值（默认 2GB）的文件：自动转为仅存储 7z 分卷后再提交，其余文件保持原样。</summary>
    public List<string> LargeFilesForSplit { get; set; } = new();
    public List<string> SensitiveFiles { get; set; } = new();
    public List<string> TooLargeFiles { get; set; } = new();
    public List<string> Conflicts { get; set; } = new();
    public List<string> Errors { get; set; } = new();
    public bool IsValid => Errors.Count == 0 && Conflicts.Count == 0 && TooLargeFiles.Count == 0;
    /// <summary>是否有文件名因包含中文而被转换为全拼。</summary>
    public bool HasConvertedNames => Files.Any(f => !string.Equals(f.RelativePath, string.IsNullOrEmpty(f.OriginalRelativePath) ? f.RelativePath : f.OriginalRelativePath, StringComparison.Ordinal));
    internal HashSet<string> PlannedRemoteFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal HashSet<string> PlannedRemoteDirs { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>把选择的文件与文件夹展开成上传清单：忽略规则、重名冲突、敏感文件、大小上限都在这里一次判定。</summary>
public sealed class UploadPlanner
{
    public const long DefaultMaxFileBytes = 100L * 1024 * 1024;
    public const long DefaultMaxLfsFileBytes = 2L * 1024 * 1024 * 1024;
    public const long DefaultMaxReleaseAssetBytes = 2L * 1024 * 1024 * 1024;
    private const int MaxIgnoredPathSamples = 400;

    private readonly IgnoreMatcher _matcher;
    private readonly long _maxFileBytes;
    private readonly long _maxReleaseAssetBytes;
    private readonly long _maxLfsFileBytes;
    private readonly long _maxSplitFileBytes;
    private readonly string _dataDir;

    public UploadPlanner(IgnoreMatcher matcher, long maxFileBytes = DefaultMaxFileBytes, long maxReleaseAssetBytes = DefaultMaxReleaseAssetBytes, string? dataDir = null, long maxLfsFileBytes = 0, long maxSplitFileBytes = DefaultMaxLfsFileBytes)
    {
        _matcher = matcher;
        _maxFileBytes = maxFileBytes;
        _maxReleaseAssetBytes = maxReleaseAssetBytes;
        _maxLfsFileBytes = maxLfsFileBytes;
        _maxSplitFileBytes = maxSplitFileBytes;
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
                var localName = Path.GetFileName(full);
                if (string.IsNullOrEmpty(localName))
                {
                    plan.Errors.Add($"路径无效：{raw}");
                    continue;
                }

                if (_matcher.IsIgnored(localName, false))
                {
                    AddIgnored(plan, localName);
                    continue;
                }

                // 远端文件名：中文转小写全拼，非中文原样保留；本地源文件路径不变。
                var remoteName = UploadNameConverter.ToPinyinFileName(localName);
                var key = remoteName;
                if (!CheckTopName(plan, roots, key, "文件", full))
                {
                    continue;
                }

                plan.PlannedRemoteFiles.Add(remoteName);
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

                var file = new PlanFile { RelativePath = remoteName, OriginalRelativePath = localName, SourcePath = full, Size = size };
                plan.Files.Add(file);
                plan.IncludedPaths.Add(remoteName);
                plan.TotalBytes += size;
                CheckSensitive(plan, remoteName);
                ClassifyLargeFile(plan, request.Mode, remoteName, size);

                if (request.Mode == UploadMode.Release)
                {
                    var asset = new PlanAsset { AssetName = remoteName, DisplayName = localName, IsFolder = false, SourcePath = full, Size = size };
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

                var localFolderName = info.Name;
                if (string.IsNullOrEmpty(localFolderName))
                {
                    plan.Errors.Add($"路径无效：{raw}");
                    continue;
                }

                var remoteFolderName = UploadNameConverter.ToPinyinFileName(localFolderName);
                var key = request.Mode == UploadMode.Release ? remoteFolderName + "/" : remoteFolderName;
                if (!CheckTopName(plan, roots, key, "文件夹", full))
                {
                    continue;
                }

                plan.PlannedRemoteDirs.Add(remoteFolderName);
                PlanAsset? asset = null;
                if (request.Mode == UploadMode.Release)
                {
                    // Release 不压缩、不打包文件夹：只借用资产对象收集文件列表，随后逐个文件作为独立附件（保留原格式与字节）。
                    asset = new PlanAsset { AssetName = remoteFolderName, DisplayName = localFolderName, IsFolder = true, SourcePath = full };
                }

                WalkDirectory(full, localFolderName, remoteFolderName, request.Mode, plan, asset);
                if (asset is not null)
                {
                    // 文件夹内的每个文件各自成为一个 Release 附件：远端名称已按全拼转换，用 __ 表示目录层级，不生成 zip。
                    foreach (var f in asset.Files)
                    {
                        var assetName = f.RelativePath.Replace("/", "__");
                        if (System.Text.Encoding.UTF8.GetByteCount(assetName) > 240)
                        {
                            plan.Errors.Add($"Release 附件名过长（超过 240 字节）：{assetName}（本地：{f.OriginalRelativePath}）。中文转全拼后名称会变长，请减少嵌套层级或缩短文件名。");
                            continue;
                        }

                        if (plan.Assets.Any(a => string.Equals(a.AssetName, assetName, StringComparison.OrdinalIgnoreCase)))
                        {
                            plan.Conflicts.Add($"重名冲突：Release 附件名 {assetName} 重复（来自 {f.RelativePath}，不同子目录用 __ 拼接后同名）。请调整文件名或减少嵌套。");
                            continue;
                        }

                        plan.Assets.Add(new PlanAsset { AssetName = assetName, DisplayName = string.IsNullOrEmpty(f.OriginalRelativePath) ? f.RelativePath : f.OriginalRelativePath, IsFolder = false, SourcePath = f.SourcePath, Size = f.Size, Files = new List<PlanFile> { f } });
                    }
                }
            }
        }

        Validate(plan, request.Mode);
        return plan;
    }

    private void WalkDirectory(string dirFull, string localPrefix, string remotePrefix, UploadMode mode, UploadPlan plan, PlanAsset? asset)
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
                var marker = remotePrefix + "/.gitkeep";
                plan.GeneratedPaths.Add(marker);
            }
            else if (mode == UploadMode.Release && asset is not null)
            {
                asset.EmptyDirs.Add(remotePrefix + "/");
            }

            return;
        }

        foreach (var entry in entries)
        {
            var localName = Path.GetFileName(entry);
            var localRel = localPrefix + "/" + localName;
            // 远端路径逐段转全拼（中文 → 英文全拼小写）；忽略规则、敏感文件检测仍基于原始本地文件名与原始相对路径。
            var remoteName = UploadNameConverter.ToPinyinFileName(localName);
            var remoteRel = remotePrefix + "/" + remoteName;
            FileAttributes attrs;
            try
            {
                attrs = File.GetAttributes(entry);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                plan.Errors.Add($"无法读取：{localRel}");
                continue;
            }

            var isDir = (attrs & FileAttributes.Directory) != 0;
            var isReparse = (attrs & FileAttributes.ReparsePoint) != 0;

            if (isDir)
            {
                if (_matcher.IsIgnored(localRel, true) || IsSameOrUnder(entry, _dataDir))
                {
                    var count = CountFiles(entry);
                    plan.IgnoredCount += count;
                    AddIgnored(plan, localRel + "/");
                    continue;
                }

                if (isReparse)
                {
                    // 不跟随目录联接/符号链接，避免死循环或意外上传到工作区之外。
                    plan.IgnoredCount += 1;
                    AddIgnored(plan, localRel + "/");
                    continue;
                }

                // 转换后路径与已有文件/文件夹冲突（例如同音字、中文名与已有英文名重合）时拒绝，不悄悄覆盖或合并。
                if (plan.PlannedRemoteFiles.Contains(remoteRel))
                {
                    plan.Conflicts.Add($"文件名转换为英文全拼后冲突：文件 {remoteRel} 与文件夹 {localRel}（转换后为 {remoteRel}/…）路径同名。请重命名其中一个后再上传。");
                    continue;
                }

                if (!plan.PlannedRemoteDirs.Add(remoteRel))
                {
                    plan.Conflicts.Add($"中文文件名转换为英文全拼后重名：文件夹 {localRel} 转换后为 {remoteRel}，与已选内容中的另一个文件夹重复。请重命名其中一个后再上传。");
                    continue;
                }

                WalkDirectory(entry, localRel, remoteRel, mode, plan, asset);
            }
            else
            {
                if (_matcher.IsIgnored(localRel, false) || IsSameOrUnder(entry, _dataDir))
                {
                    plan.IgnoredCount += 1;
                    AddIgnored(plan, localRel);
                    continue;
                }

                if (isReparse)
                {
                    plan.IgnoredCount += 1;
                    AddIgnored(plan, localRel);
                    continue;
                }

                long size;
                try
                {
                    size = new FileInfo(entry).Length;
                }
                catch (IOException)
                {
                    plan.Errors.Add($"无法读取文件：{localRel}");
                    continue;
                }

                if (plan.PlannedRemoteDirs.Contains(remoteRel) || !plan.PlannedRemoteFiles.Add(remoteRel))
                {
                    plan.Conflicts.Add($"中文文件名转换为英文全拼后重名：{remoteRel}（本地文件：{localRel}）。请重命名其中一个文件或文件夹后再上传。");
                    continue;
                }

                var file = new PlanFile { RelativePath = remoteRel, OriginalRelativePath = localRel, SourcePath = entry, Size = size };
                plan.Files.Add(file);
                plan.IncludedPaths.Add(remoteRel);
                asset?.Files.Add(file);
                plan.TotalBytes += size;
                CheckSensitive(plan, localRel);
                ClassifyLargeFile(plan, mode, remoteRel, size);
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
                if (_maxLfsFileBytes > 0)
                {
                    plan.Errors.Add($"超过 2GB 的文件无法通过 GitHub 普通 Git 或 Git LFS 提交：{sample}{more}。可改用 Release 模式：超过 2GB 的 Release 附件会自动转为仅存储 7z 分卷（每卷 2000MB）上传。");
                }
                else
                {
                    plan.Errors.Add($"超过 100MB（100 MiB = 104,857,600 字节）的文件不能放进普通 Git 提交：{sample}{more}。恰好 100 MiB 及以下可以上传；更大的文件需要 Git LFS 或改为 Release 上传。");
                }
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

            // 超过 GitHub 单附件 2GB 上限的附件不再拒绝：执行阶段会自动转为仅存储 7z 分卷（每卷 2000MB）再上传。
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

    private void ClassifyLargeFile(UploadPlan plan, UploadMode mode, string relativePath, long size)
    {
        if (mode != UploadMode.Quick)
        {
            return;
        }

        // 只有单个文件超过分卷阈值才分卷；LFS 关闭时不能分卷（分卷本身也超过普通 Git 单文件上限）。
        if (_maxLfsFileBytes > 0 && _maxSplitFileBytes > 0 && size > _maxSplitFileBytes)
        {
            plan.LargeFilesForSplit.Add(relativePath);
            return;
        }

        if (size <= _maxFileBytes)
        {
            return;
        }

        if (_maxLfsFileBytes > 0 && size <= _maxLfsFileBytes)
        {
            plan.LargeFilesForLfs.Add(relativePath);
        }
        else
        {
            plan.TooLargeFiles.Add(relativePath);
        }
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
