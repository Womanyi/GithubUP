using System.Text;
using System.Security.Cryptography;

namespace GithubUP.Core;

public sealed class RepoTreeEntry
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public bool IsDirectory { get; set; }
    public long Size { get; set; }
    public string Sha { get; set; } = string.Empty;
    public string KindText => IsDirectory ? "目录" : "文件";
    public string SizeText => IsDirectory ? string.Empty : TaskManager.FormatBytes(Size);
}

public sealed class RepoSession
{
    public string AccountId { get; set; } = string.Empty;
    public GitHubRepo Repo { get; set; } = new();
    public List<GitHubBranch> Branches { get; set; } = new();
    public string Branch { get; set; } = string.Empty;
    /// <summary>当前分支的 blob 列表（路径、大小、SHA）。</summary>
    public List<GitHubTreeEntry> Files { get; set; } = new();
    public bool Truncated { get; set; }
    public bool IsEmpty { get; set; }
    /// <summary>当前分支最新提交 SHA（上传时作为新提交的父提交）。</summary>
    public string HeadCommitSha { get; set; } = string.Empty;
    /// <summary>当前分支目录树 SHA（上传时作为 base_tree）。</summary>
    public string TreeSha { get; set; } = string.Empty;
}

public sealed class EditableFile
{
    public string Path { get; set; } = string.Empty;
    public string Sha { get; set; } = string.Empty;
    public long Size { get; set; }
    public string Text { get; set; } = string.Empty;
    public bool IsBinary { get; set; }
    public bool IsTooLarge { get; set; }
    public string? ReadOnlyReason { get; set; }
    public string? HtmlUrl { get; set; }
    public bool Editable => !IsBinary && !IsTooLarge;
}

public sealed class FileCommitOutcome
{
    public string Action { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string ContentSha { get; set; } = string.Empty;
    public string CommitSha { get; set; } = string.Empty;
    public string? CommitHtmlUrl { get; set; }
}

public sealed class RepoUploadPreview
{
    public UploadPlan Plan { get; set; } = new();
    public string TargetDirectory { get; set; } = string.Empty;
    public List<string> TargetPaths { get; set; } = new();
    public List<string> OverwrittenPaths { get; set; } = new();
    public List<string> NewPaths { get; set; } = new();
}

public sealed class RepoUploadProgress
{
    public int CompletedFiles { get; set; }
    public int TotalFiles { get; set; }
    public string CurrentItem { get; set; } = string.Empty;
    public long BytesDone { get; set; }
    public long TotalBytes { get; set; }
    public double Percent { get; set; }
}

public sealed class RepoUploadOutcome
{
    public int UploadedPaths { get; set; }
    public int GeneratedCount { get; set; }
    public long TotalBytes { get; set; }
    public string CommitSha { get; set; } = string.Empty;
    public string CommitHtmlUrl { get; set; } = string.Empty;
    public string Branch { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public List<string> OverwrittenPaths { get; set; } = new();
    /// <summary>通过 Git LFS 上传的文件（仓库内相对路径）。</summary>
    public List<string> LfsFiles { get; set; } = new();
}

public sealed class RepoDownloadProgress
{
    public int CompletedFiles { get; set; }
    public int TotalFiles { get; set; }
    public string CurrentItem { get; set; } = string.Empty;
    public long BytesDone { get; set; }
    public long TotalBytes { get; set; }
    public double Percent { get; set; }
}

public sealed class RepoDownloadOutcome
{
    /// <summary>下载得到的文件数量（单文件为 1，空文件夹为 0）。</summary>
    public int Files { get; set; }
    public long Bytes { get; set; }
    public string DestinationPath { get; set; } = string.Empty;
    /// <summary>其中从 Git LFS 还原的原始对象数量。</summary>
    public int LfsFiles { get; set; }
}

/// <summary>把仓库的扁平 blob 列表整理成当前目录下的文件夹与文件（文件夹优先，按名称排序）。</summary>
public static class RepositoryTree
{
    public static List<RepoTreeEntry> ListDirectory(IReadOnlyList<GitHubTreeEntry> files, string directory)
    {
        var dir = (directory ?? string.Empty).Replace('\\', '/').Trim('/');
        var prefix = dir.Length == 0 ? string.Empty : dir + "/";
        var result = new Dictionary<string, RepoTreeEntry>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            if (!file.Path.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var rest = file.Path[prefix.Length..];
            if (rest.Length == 0)
            {
                continue;
            }

            var slash = rest.IndexOf('/');
            if (slash < 0)
            {
                result[file.Path] = new RepoTreeEntry { Name = rest, Path = file.Path, IsDirectory = false, Size = file.Size, Sha = file.Sha };
            }
            else
            {
                var name = rest[..slash];
                var path = prefix + name;
                if (!result.ContainsKey(path))
                {
                    result[path] = new RepoTreeEntry { Name = name, Path = path, IsDirectory = true };
                }
            }
        }

        return result.Values
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string ParentPath(string directory)
    {
        var dir = (directory ?? string.Empty).Trim('/');
        var slash = dir.LastIndexOf('/');
        return slash <= 0 ? string.Empty : dir[..slash];
    }

    public static string Combine(string directory, string name)
    {
        var dir = (directory ?? string.Empty).Trim('/');
        var child = (name ?? string.Empty).Trim('/');
        if (dir.Length == 0)
        {
            return child;
        }

        return child.Length == 0 ? dir : dir + "/" + child;
    }
}

/// <summary>
/// 仓库访问与图形化编辑的应用服务：读取分支/目录树/文本文件，通过 GitHub Contents API 创建、更新、删除文件。
/// 每次保存或删除都会生成一次新的提交；令牌只在内存中使用，不写入日志。
/// </summary>
public sealed class RepositoryService
{
    /// <summary>GitHub Contents API 的文本编辑上限（约 1MB）；更大的文件只读提示。</summary>
    public const long MaxEditableBytes = 1_000_000;
    private readonly AccountService _accounts;
    private readonly SettingsService _settings;
    private readonly Func<AppSettings, IGitHubRepositoryApi> _apiFactory;
    private readonly long _maxInlineFileBytes;
    private readonly long _maxSplitFileBytes;
    private readonly string _splitVolumeSize;

    public RepositoryService(AccountService accounts, SettingsService settings, Func<AppSettings, IGitHubRepositoryApi>? apiFactory = null, long maxInlineFileBytes = UploadPlanner.DefaultMaxFileBytes, long maxSplitFileBytes = UploadPlanner.DefaultMaxLfsFileBytes, string splitVolumeSize = SplitArchiveService.DefaultVolumeSize)
    {
        _accounts = accounts;
        _settings = settings;
        _apiFactory = apiFactory ?? (s => GitHubClient.Create(s));
        _maxInlineFileBytes = maxInlineFileBytes;
        _maxSplitFileBytes = maxSplitFileBytes > 0 ? maxSplitFileBytes : UploadPlanner.DefaultMaxLfsFileBytes;
        _splitVolumeSize = string.IsNullOrWhiteSpace(splitVolumeSize) ? SplitArchiveService.DefaultVolumeSize : splitVolumeSize.Trim();
    }

    public async Task<RepoSession> OpenAsync(string? accountId, string owner, string repo, string? branch, CancellationToken ct = default)
    {
        owner = (owner ?? string.Empty).Trim();
        repo = (repo ?? string.Empty).Trim();
        var error = NameValidator.ValidateOwner(owner) ?? NameValidator.ValidateRepoName(repo);
        if (error is not null)
        {
            throw new UploadException("invalid_args", error);
        }

        var requested = (branch ?? string.Empty).Trim();
        if (requested.Length > 0)
        {
            var branchError = NameValidator.ValidateBranchName(requested);
            if (branchError is not null)
            {
                throw new UploadException("invalid_args", branchError);
            }
        }

        var settings = _settings.Current;
        var (account, token) = _accounts.Resolve(accountId);
        var api = _apiFactory(settings);
        try
        {
            var repoInfo = await api.GetRepoAsync(token, owner, repo, ct).ConfigureAwait(false);
            if (repoInfo is null)
            {
                throw new UploadException("repo_not_found", $"仓库 {owner}/{repo} 不存在，或当前令牌无权访问它。请检查所有者、仓库名、登录账号与令牌权限。");
            }

            var branches = await api.GetBranchesAsync(token, owner, repo, ct).ConfigureAwait(false);
            var session = new RepoSession { AccountId = account.Id, Repo = repoInfo, Branches = branches };
            if (branches.Count == 0)
            {
                session.IsEmpty = true;
                session.Branch = requested.Length > 0 ? requested : (string.IsNullOrEmpty(repoInfo.DefaultBranch) ? settings.DefaultBranch : repoInfo.DefaultBranch);
                return session;
            }

            GitHubBranch? chosen;
            if (requested.Length > 0)
            {
                chosen = branches.FirstOrDefault(b => string.Equals(b.Name, requested, StringComparison.Ordinal));
                if (chosen is null)
                {
                    throw new UploadException("branch_not_found", $"仓库 {owner}/{repo} 里没有分支 {requested}。可用分支：{string.Join("、", branches.Select(b => b.Name).Take(8))}");
                }
            }
            else
            {
                chosen = branches.FirstOrDefault(b => string.Equals(b.Name, repoInfo.DefaultBranch, StringComparison.Ordinal)) ?? branches[0];
            }

            session.Branch = chosen.Name;
            var treeSha = chosen.Commit?.Sha;
            if (string.IsNullOrWhiteSpace(treeSha))
            {
                throw new UploadException("api", "GitHub 没有返回分支的最新提交编号。");
            }

            var tree = await api.GetTreeAsync(token, owner, repo, treeSha, recursive: true, ct).ConfigureAwait(false);
            session.Truncated = tree.Truncated;
            session.HeadCommitSha = treeSha;
            session.TreeSha = tree.Sha;
            session.Files = tree.Tree.Where(e => string.Equals(e.Type, "blob", StringComparison.OrdinalIgnoreCase)).ToList();
            return session;
        }
        finally
        {
            (api as IDisposable)?.Dispose();
        }
    }

    public Task<RepoSession> RefreshAsync(RepoSession session, CancellationToken ct = default)
    {
        var owner = session.Repo.Owner?.Login;
        if (string.IsNullOrWhiteSpace(owner))
        {
            var slash = session.Repo.FullName.IndexOf('/');
            owner = slash > 0 ? session.Repo.FullName[..slash] : string.Empty;
        }

        var repo = string.IsNullOrWhiteSpace(session.Repo.Name) ? session.Repo.FullName[(session.Repo.FullName.IndexOf('/') + 1)..] : session.Repo.Name;
        return OpenAsync(session.AccountId, owner ?? string.Empty, repo, session.Branch, ct);
    }

    public async Task<EditableFile> ReadFileAsync(RepoSession session, string path, CancellationToken ct = default)
    {
        var normalized = NormalizeRepoPath(path);
        var (owner, repo) = SplitRepo(session);
        var (_, token) = _accounts.Resolve(session.AccountId);
        var api = _apiFactory(_settings.Current);
        try
        {
            var file = await api.GetFileAsync(token, owner, repo, normalized, session.Branch, ct).ConfigureAwait(false);
            if (file is null)
            {
                throw new UploadException("not_found", $"仓库里找不到文件 {normalized}（分支 {session.Branch}）。它可能已被其他人移动或删除，请点击「刷新」。");
            }

            if (!string.Equals(file.Type, "file", StringComparison.OrdinalIgnoreCase))
            {
                throw new UploadException("not_a_file", "这个路径不是普通文件，不能在界面中编辑。");
            }

            var result = new EditableFile { Path = string.IsNullOrEmpty(file.Path) ? normalized : file.Path, Sha = file.Sha, Size = file.Size, HtmlUrl = file.HtmlUrl };
            if (file.Size > MaxEditableBytes)
            {
                result.IsTooLarge = true;
                result.ReadOnlyReason = $"文件大小 {TaskManager.FormatBytes(file.Size)}，超过界面编辑上限 1 MB；只读显示，可在 GitHub 网页查看或下载。";
                return result;
            }

            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String((file.Content ?? string.Empty).Replace("\n", string.Empty).Replace("\r", string.Empty));
            }
            catch (FormatException)
            {
                throw new UploadException("api", "GitHub 返回的文件内容不是合法的 Base64。");
            }

            if (bytes.LongLength > MaxEditableBytes)
            {
                result.IsTooLarge = true;
                result.ReadOnlyReason = $"文件大小 {TaskManager.FormatBytes(bytes.LongLength)}，超过界面编辑上限 1 MB；只读显示。";
                return result;
            }

            if (IsProbablyBinary(bytes))
            {
                result.IsBinary = true;
                result.ReadOnlyReason = "二进制文件，不能在界面中编辑；可在 GitHub 网页查看或下载。";
                return result;
            }

            string text;
            try
            {
                text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                result.IsBinary = true;
                result.ReadOnlyReason = "文件不是有效的 UTF-8 文本（可能是二进制或其它编码），不能在界面中编辑。";
                return result;
            }

            if (text.Length > 0 && text[0] == '\uFEFF')
            {
                text = text[1..];
            }

            result.Text = text;
            return result;
        }
        finally
        {
            (api as IDisposable)?.Dispose();
        }
    }

    /// <summary>把仓库当前分支的单个文件原样下载到指定本地路径（保留二进制内容；Git LFS 指针会还原为原始对象）。</summary>
    public async Task<RepoDownloadOutcome> DownloadFileAsync(RepoSession session, string path, string destinationPath, Action<long>? onProgress = null, CancellationToken ct = default)
    {
        var normalized = NormalizeRepoPath(path);
        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            throw new UploadException("invalid_args", "请选择要保存到的本地文件路径。");
        }

        var entry = session.Files.FirstOrDefault(f => string.Equals(f.Path, normalized, StringComparison.Ordinal) && string.Equals(f.Type, "blob", StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            throw new UploadException("not_found", $"当前分支（{session.Branch}）的文件列表里找不到 {normalized}。它可能已被移动或删除，请点击「刷新」。");
        }

        var fullDest = Path.GetFullPath(destinationPath);
        var parent = Path.GetDirectoryName(fullDest);
        var temp = fullDest + ".githubup-part-" + Guid.NewGuid().ToString("N")[..8];
        var (owner, repo) = SplitRepo(session);
        var (_, token) = _accounts.Resolve(session.AccountId);
        var api = _apiFactory(_settings.Current);
        try
        {
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            onProgress?.Invoke(0);
            var lfs = await DownloadBlobOrLfsAsync(api, token, owner, repo, entry, temp, onProgress, ct).ConfigureAwait(false);
            File.Move(temp, fullDest, overwrite: true);
            var bytes = new FileInfo(fullDest).Length;
            onProgress?.Invoke(bytes);
            return new RepoDownloadOutcome { Files = 1, Bytes = bytes, DestinationPath = fullDest, LfsFiles = lfs ? 1 : 0 };
        }
        catch (UploadException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new UploadException("io", $"写入本地文件失败：{fullDest}（{ex.Message}）");
        }
        finally
        {
            TryDeleteTemp(temp);
            (api as IDisposable)?.Dispose();
        }
    }

    /// <summary>
    /// 把仓库当前分支的某个目录（空字符串表示仓库根）完整下载为本地真实文件夹：递归保留所有子目录与文件名，不打包成压缩包。
    /// destinationRoot 是本地目标文件夹（不存在会创建；同名本地文件会被覆盖，其他已有文件保留）。
    /// </summary>
    public async Task<RepoDownloadOutcome> DownloadFolderAsync(RepoSession session, string? directoryPath, string destinationRoot, Action<RepoDownloadProgress>? onProgress = null, CancellationToken ct = default)
    {
        var dir = (directoryPath ?? string.Empty).Trim().Replace('\\', '/').Trim('/');
        if (dir.Length > 0)
        {
            dir = NormalizeRepoPath(dir);
        }

        if (string.IsNullOrWhiteSpace(destinationRoot))
        {
            throw new UploadException("invalid_args", "请选择要下载到的本地文件夹路径。");
        }

        if (session.Truncated)
        {
            throw new UploadException("too_large", "这个仓库的目录树太大，GitHub 只返回了部分内容（truncated），无法保证整文件夹下载完整。可以进入更小的子文件夹下载，或下载单个文件。");
        }

        var prefix = dir.Length == 0 ? string.Empty : dir + "/";
        var entries = session.Files
            .Where(f => string.Equals(f.Type, "blob", StringComparison.OrdinalIgnoreCase) && (prefix.Length == 0 || f.Path.StartsWith(prefix, StringComparison.Ordinal)))
            .OrderBy(f => f.Path, StringComparer.Ordinal)
            .ToList();
        var fullRoot = Path.GetFullPath(destinationRoot);
        var rootWithSep = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        // 先校验全部相对路径与本地冲突，再开始写盘，避免下载到一半才发现不兼容的路径。
        var filesToWrite = new List<(GitHubTreeEntry Entry, string Relative, string FullPath)>();
        var fileSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dirSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            var rel = prefix.Length == 0 ? entry.Path : entry.Path[prefix.Length..];
            var relOs = ValidateRelativeLocalPath(rel);
            var full = Path.GetFullPath(Path.Combine(fullRoot, relOs));
            if (!full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                throw new UploadException("invalid_path", $"仓库文件路径不安全，拒绝写到目标文件夹之外：{entry.Path}");
            }

            if (!fileSet.Add(full))
            {
                throw new UploadException("name_conflict", $"仓库中存在仅大小写不同的文件，在 Windows 上无法同时保存为独立文件：{entry.Path}。请分别单独下载。");
            }

            var cursor = Path.GetDirectoryName(full);
            while (!string.IsNullOrEmpty(cursor) && cursor.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                dirSet.Add(cursor);
                cursor = Path.GetDirectoryName(cursor);
            }

            filesToWrite.Add((entry, rel, full));
        }

        if (fileSet.Overlaps(dirSet))
        {
            var conflict = fileSet.First(p => dirSet.Contains(p));
            throw new UploadException("name_conflict", $"仓库中同时存在同名文件和同名文件夹（或仅大小写不同），在 Windows 上无法直接还原成文件夹：{conflict}");
        }

        var (owner, repo) = SplitRepo(session);
        var (_, token) = _accounts.Resolve(session.AccountId);
        var api = _apiFactory(_settings.Current);
        var downloaded = 0;
        var lfsCount = 0;
        long bytesDone = 0;
        var treeBytes = entries.Sum(e => Math.Max(0, e.Size));
        try
        {
            Directory.CreateDirectory(fullRoot);
            foreach (var item in filesToWrite)
            {
                ct.ThrowIfCancellationRequested();
                var index = downloaded + 1;
                var localDir = Path.GetDirectoryName(item.FullPath);
                if (!string.IsNullOrEmpty(localDir))
                {
                    Directory.CreateDirectory(localDir);
                }

                var temp = item.FullPath + ".githubup-part-" + Guid.NewGuid().ToString("N")[..8];
                var baseBytes = bytesDone;
                var lastReport = -1L;
                var currentItem = item.Entry.Path;
                Action<long> onBytes = sent =>
                {
                    var current = baseBytes + sent;
                    if (current - lastReport < 256 * 1024 && sent < Math.Max(0, item.Entry.Size))
                    {
                        return;
                    }

                    lastReport = current;
                    onProgress?.Invoke(new RepoDownloadProgress
                    {
                        CompletedFiles = index - 1,
                        TotalFiles = filesToWrite.Count,
                        CurrentItem = currentItem,
                        BytesDone = current,
                        TotalBytes = Math.Max(treeBytes, current),
                        Percent = filesToWrite.Count > 0 ? (index - 1) * 100.0 / filesToWrite.Count : 100,
                    });
                };
                onProgress?.Invoke(new RepoDownloadProgress
                {
                    CompletedFiles = index - 1,
                    TotalFiles = filesToWrite.Count,
                    CurrentItem = currentItem,
                    BytesDone = bytesDone,
                    TotalBytes = Math.Max(treeBytes, bytesDone),
                    Percent = filesToWrite.Count > 0 ? (index - 1) * 100.0 / filesToWrite.Count : 100,
                });
                try
                {
                    var lfs = await DownloadBlobOrLfsAsync(api, token, owner, repo, item.Entry, temp, onBytes, ct).ConfigureAwait(false);
                    if (lfs)
                    {
                        lfsCount++;
                    }

                    File.Move(temp, item.FullPath, overwrite: true);
                }
                finally
                {
                    TryDeleteTemp(temp);
                }

                downloaded++;
                bytesDone += new FileInfo(item.FullPath).Length;
                onProgress?.Invoke(new RepoDownloadProgress
                {
                    CompletedFiles = downloaded,
                    TotalFiles = filesToWrite.Count,
                    CurrentItem = currentItem,
                    BytesDone = bytesDone,
                    TotalBytes = Math.Max(treeBytes, bytesDone),
                    Percent = filesToWrite.Count > 0 ? downloaded * 100.0 / filesToWrite.Count : 100,
                });
            }

            if (filesToWrite.Count == 0)
            {
                onProgress?.Invoke(new RepoDownloadProgress { CompletedFiles = 0, TotalFiles = 0, BytesDone = 0, TotalBytes = 0, Percent = 100 });
            }

            return new RepoDownloadOutcome { Files = downloaded, Bytes = bytesDone, DestinationPath = fullRoot, LfsFiles = lfsCount };
        }
        catch (UploadException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new UploadException("io", $"写入本地文件夹失败：{fullRoot}（已下载 {downloaded}/{filesToWrite.Count} 个文件；{ex.Message}）");
        }
        finally
        {
            (api as IDisposable)?.Dispose();
        }
    }

    /// <summary>把任意名字转成 Windows 上可用的单段文件名（用于建议保存名与新建的目标文件夹名）。</summary>
    public static string SanitizeLocalName(string? name)
    {
        var raw = (name ?? string.Empty).Trim().TrimEnd('.', ' ');
        if (raw.Length == 0)
        {
            return "download";
        }

        var builder = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            builder.Append(ch < 0x20 || "<>:\"/\\|?*".IndexOf(ch) >= 0 ? '_' : ch);
        }

        var result = builder.ToString().Trim().TrimEnd('.', ' ');
        if (result.Length == 0)
        {
            result = "download";
        }

        return IsReservedWindowsName(result) ? "_" + result : result;
    }

    private async Task<bool> DownloadBlobOrLfsAsync(IGitHubRepositoryApi api, string token, string owner, string repo, GitHubTreeEntry entry, string tempPath, Action<long>? onProgress, CancellationToken ct)
    {
        await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            await api.DownloadBlobToFileAsync(token, owner, repo, entry.Sha, fs, onProgress, ct).ConfigureAwait(false);
        }

        // Git LFS 指针文件很小：检查已下载内容是否为 LFS 指针，是则再下载真正的对象替换。
        var tempInfo = new FileInfo(tempPath);
        if (tempInfo.Length > 1024)
        {
            return false;
        }

        string text;
        using (var fs = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024, useAsync: true))
        using (var reader = new StreamReader(fs, new UTF8Encoding(false, false), detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: false))
        {
            text = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
        }

        if (!TryParseLfsPointer(text, out var oid, out var size))
        {
            return false;
        }

        var batch = await api.LfsBatchDownloadAsync(token, owner, repo, new[] { new LfsObjectSpec { Oid = oid, Size = size } }, ct).ConfigureAwait(false);
        var obj = (batch.Objects ?? new List<LfsBatchResponseObject>()).FirstOrDefault(o => string.Equals(o.Oid, oid, StringComparison.OrdinalIgnoreCase));
        if (obj is null)
        {
            throw new UploadException("lfs_failed", $"Git LFS 批量响应缺少要下载的对象 {oid}，无法还原文件 {entry.Path}。");
        }

        if (obj.Error is not null)
        {
            throw new UploadException("lfs_failed", $"Git LFS 拒绝下载对象（{entry.Path}）：{obj.Error.Message}（code {obj.Error.Code}）。");
        }

        var action = obj.Actions?.Download;
        if (action is null)
        {
            throw new UploadException("lfs_failed", $"Git LFS 没有返回对象 {oid} 的下载动作，无法还原文件 {entry.Path}。");
        }

        await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            await api.LfsDownloadObjectAsync(action, fs, onProgress, ct).ConfigureAwait(false);
        }

        return true;
    }

    private static bool TryParseLfsPointer(string text, out string oid, out long size)
    {
        oid = string.Empty;
        size = 0;
        var lines = text.Replace("\r\n", "\n").Split('\n');
        if (lines.Length < 3 || lines[0].Trim() != "version https://git-lfs.github.com/spec/v1")
        {
            return false;
        }

        string? foundOid = null;
        long? foundSize = null;
        foreach (var line in lines.Skip(1))
        {
            if (line.StartsWith("oid sha256:", StringComparison.Ordinal))
            {
                foundOid = line["oid sha256:".Length..].Trim();
            }
            else if (line.StartsWith("size ", StringComparison.Ordinal))
            {
                if (long.TryParse(line["size ".Length..].Trim(), out var parsed) && parsed >= 0)
                {
                    foundSize = parsed;
                }
            }
        }

        if (string.IsNullOrEmpty(foundOid) || foundOid.Length != 64 || !foundOid.All(Uri.IsHexDigit) || foundSize is null)
        {
            return false;
        }

        oid = foundOid.ToLowerInvariant();
        size = foundSize.Value;
        return true;
    }

    private static string ValidateRelativeLocalPath(string rel)
    {
        if (string.IsNullOrEmpty(rel))
        {
            throw new UploadException("invalid_path", "仓库文件路径为空。");
        }

        var segments = rel.Split('/');
        var parts = new string[segments.Length];
        for (var i = 0; i < segments.Length; i++)
        {
            var seg = segments[i];
            if (seg.Length == 0 || seg == "." || seg == ".." || seg.EndsWith('.') || seg.EndsWith(' ') || seg.StartsWith(' '))
            {
                throw new UploadException("invalid_path", $"仓库中的路径无法在 Windows 上直接保存为文件夹：{rel}");
            }

            foreach (var ch in seg)
            {
                if (ch < 0x20 || ch == 0x7f || "<>:\"/\\|?*".IndexOf(ch) >= 0)
                {
                    throw new UploadException("invalid_path", $"仓库中的路径包含 Windows 不支持的字符，不能直接下载成文件夹：{rel}。可以单独下载该文件并另存为。");
                }
            }

            if (IsReservedWindowsName(seg))
            {
                throw new UploadException("invalid_path", $"仓库中的路径使用了 Windows 保留名称，不能直接下载成文件夹：{rel}。可以单独下载该文件并另存为。");
            }

            parts[i] = seg;
        }

        return Path.Combine(parts);
    }

    private static bool IsReservedWindowsName(string name)
    {
        var stem = name.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL")
        {
            return true;
        }

        return stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && stem[3] is >= '1' and <= '9';
    }

    private static void TryDeleteTemp(string path)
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
            // 清理临时文件失败不影响主流程；下次选择覆盖即可。
        }
    }

    public async Task<FileCommitOutcome> SaveFileAsync(RepoSession session, string path, string text, string? existingSha, string? message, CancellationToken ct = default)
    {
        var normalized = NormalizeRepoPath(path);
        var bytes = new UTF8Encoding(false).GetBytes(text ?? string.Empty);
        if (bytes.LongLength > MaxEditableBytes)
        {
            throw new UploadException("validation", $"文件内容为 {TaskManager.FormatBytes(bytes.LongLength)}，超过界面可提交的 1 MB 上限，请精简后再保存。");
        }

        message = string.IsNullOrWhiteSpace(message) ? (existingSha is null ? $"Create {normalized} via GithubUP" : $"Update {normalized} via GithubUP") : message.Trim();
        if (message.Length > 4000)
        {
            message = message[..4000];
        }

        var settings = _settings.Current;
        var (owner, repo) = SplitRepo(session);
        var (_, token) = _accounts.Resolve(session.AccountId);
        var api = _apiFactory(settings);
        try
        {
            GitHubFileCommit commit;
            try
            {
                commit = await api.PutFileAsync(token, owner, repo, normalized, Convert.ToBase64String(bytes), message, session.Branch, existingSha, settings.CommitAuthorName, settings.CommitAuthorEmail, ct).ConfigureAwait(false);
            }
            catch (UploadException ex) when (ex.Code == "conflict" || ex.Code == "validation" && (ex.Message.Contains("sha", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase)))
            {
                var messageText = existingSha is not null
                    ? "保存失败：远程文件可能在你编辑期间被修改了（SHA 不一致或缺少 SHA）。请放弃修改后刷新文件，再重新编辑保存。"
                    : "保存失败：该路径可能已经存在文件。更新已有文件需要提供它当前的 sha（可先用 file.read 读取）；新建文件请换一个路径。";
                throw new UploadException("conflict", messageText, ex.Detail);
            }

            return new FileCommitOutcome { Action = commit.Action, Path = normalized, ContentSha = commit.ContentSha, CommitSha = commit.CommitSha, CommitHtmlUrl = commit.CommitHtmlUrl };
        }
        finally
        {
            (api as IDisposable)?.Dispose();
        }
    }

    public async Task<FileCommitOutcome> DeleteFileAsync(RepoSession session, string path, string sha, string? message, CancellationToken ct = default)
    {
        var normalized = NormalizeRepoPath(path);
        if (string.IsNullOrWhiteSpace(sha))
        {
            throw new UploadException("invalid_args", "删除文件需要它当前的 SHA。请重新打开该文件后再试。");
        }

        message = string.IsNullOrWhiteSpace(message) ? $"Delete {normalized} via GithubUP" : message.Trim();
        if (message.Length > 4000)
        {
            message = message[..4000];
        }

        var settings = _settings.Current;
        var (owner, repo) = SplitRepo(session);
        var (_, token) = _accounts.Resolve(session.AccountId);
        var api = _apiFactory(settings);
        try
        {
            GitHubFileCommit commit;
            try
            {
                commit = await api.DeleteFileAsync(token, owner, repo, normalized, sha, message, session.Branch, settings.CommitAuthorName, settings.CommitAuthorEmail, ct).ConfigureAwait(false);
            }
            catch (UploadException ex) when (ex.Code == "conflict" || ex.Code == "validation" && ex.Message.Contains("sha", StringComparison.OrdinalIgnoreCase))
            {
                throw new UploadException("conflict", "删除失败：远程文件可能已被修改或删除。请点击「刷新」确认最新状态后再试。", ex.Detail);
            }

            return new FileCommitOutcome { Action = "deleted", Path = normalized, ContentSha = commit.ContentSha, CommitSha = commit.CommitSha, CommitHtmlUrl = commit.CommitHtmlUrl };
        }
        finally
        {
            (api as IDisposable)?.Dispose();
        }
    }

    /// <summary>预先展开将要上传到目标目录的本地文件与文件夹（忽略规则、空目录标记、敏感文件、覆盖清单），不上传任何内容。</summary>
    public RepoUploadPreview PreviewUpload(RepoSession session, string? targetDirectory, IReadOnlyList<string> localPaths)
    {
        var settings = _settings.Current;
        var dirRaw = (targetDirectory ?? string.Empty).Trim().Trim('/');
        var normalizedDir = dirRaw.Length == 0 ? string.Empty : NormalizeRepoPath(dirRaw);
        var plan = new UploadPlanner(new IgnoreMatcher(settings.ExtraIgnores), maxFileBytes: _maxInlineFileBytes, maxLfsFileBytes: settings.UseLfsForLargeFiles ? UploadPlanner.DefaultMaxLfsFileBytes : 0, maxSplitFileBytes: _maxSplitFileBytes).Plan(new TaskRequest
        {
            Mode = UploadMode.Quick,
            Paths = (localPaths ?? Array.Empty<string>()).ToList(),
        });
        var preview = new RepoUploadPreview { Plan = plan, TargetDirectory = normalizedDir };
        var existing = new HashSet<string>(session.Files.Select(f => f.Path), StringComparer.Ordinal);
        var splitRels = new HashSet<string>(plan.LargeFilesForSplit, StringComparer.Ordinal);
        // 需要分卷的超大单文件不在目标位置保留原文件，而是在上传执行时生成 .7z.001… 分卷；预览先列出其余原文件目标。
        var targets = plan.Files.Where(f => !splitRels.Contains(f.RelativePath)).Select(f => RepositoryTree.Combine(normalizedDir, f.RelativePath)).ToList();
        // 空目录标记：目标位置已经有同名 .gitkeep 时不重复加入，也不会被当作覆盖项。
        foreach (var generated in plan.GeneratedPaths)
        {
            var marker = RepositoryTree.Combine(normalizedDir, generated);
            if (!existing.Contains(marker))
            {
                targets.Add(marker);
            }
        }

        preview.TargetPaths = targets;
        foreach (var target in targets)
        {
            if (existing.Contains(target)) preview.OverwrittenPaths.Add(target);
            else preview.NewPaths.Add(target);
        }

        return preview;
    }

    /// <summary>
    /// 把本地文件/文件夹上传到仓库 session 的当前分支的目标目录：每个文件创建一个 blob，一次创建 tree 与 commit，
    /// 最后用非强推方式更新分支引用。文件夹保留自己的名字，空目录上传 .gitkeep，同名远程文件会被本次提交覆盖（调用方需先让使用者确认）。
    /// </summary>
    public async Task<RepoUploadOutcome> UploadAsync(RepoSession session, RepoUploadPreview preview, string? message, bool allowSensitive = false, Action<RepoUploadProgress>? onProgress = null, CancellationToken ct = default)
    {
        if (session.IsEmpty || string.IsNullOrWhiteSpace(session.HeadCommitSha) || string.IsNullOrWhiteSpace(session.TreeSha))
        {
            throw new UploadException("invalid_args", "空仓库或缺少当前分支提交信息，暂时不能在这里上传。请先刷新仓库，或到「上传」页用快速上传推送第一次提交。");
        }

        var plan = preview.Plan;
        if (plan.Errors.Count > 0)
        {
            throw new UploadException("invalid_args", string.Join("\n", plan.Errors));
        }

        if (plan.Conflicts.Count > 0)
        {
            throw new UploadException("name_conflict", string.Join("\n", plan.Conflicts));
        }

        if (plan.SensitiveFiles.Count > 0 && !allowSensitive)
        {
            var sample = string.Join("、", plan.SensitiveFiles.Take(6));
            throw new UploadException("sensitive", $"发现疑似密钥或证书文件：{sample}。已停止，没有上传任何内容。如确认要上传这些文件，请在界面上再次确认后重试。");
        }

        var settings = _settings.Current;
        var (owner, repo) = SplitRepo(session);
        var (_, token) = _accounts.Resolve(session.AccountId);
        var api = _apiFactory(settings);
        string? splitRoot = null;
        try
        {
            var existing = new HashSet<string>(session.Files.Select(f => f.Path), StringComparer.Ordinal);
            var targets = new List<(string TargetPath, string SourcePath, long Size, bool Marker)>();
            var splitTargets = new List<(string TargetPath, string SourcePath, long Size)>();
            var splitSet = new HashSet<string>(plan.LargeFilesForSplit, StringComparer.Ordinal);
            foreach (var f in plan.Files)
            {
                var targetPath = RepositoryTree.Combine(preview.TargetDirectory, f.RelativePath);
                if (splitSet.Contains(f.RelativePath))
                {
                    splitTargets.Add((targetPath, f.SourcePath, f.Size));
                }
                else
                {
                    targets.Add((targetPath, f.SourcePath, f.Size, false));
                }
            }

            foreach (var g in plan.GeneratedPaths)
            {
                var target = RepositoryTree.Combine(preview.TargetDirectory, g);
                if (!existing.Contains(target))
                {
                    targets.Add((target, string.Empty, 0, true));
                }
            }

            if (targets.Count == 0 && splitTargets.Count == 0)
            {
                throw new UploadException("invalid_args", "没有需要上传的新内容。");
            }

            var totalBytes = targets.Sum(t => t.Size) + splitTargets.Sum(t => t.Size);
            long doneBytes = 0;
            var index = 0;
            string? emptyBlobSha = null;
            var entries = new List<GitTreeUploadEntry>();
            var pendingLfs = new List<(string TargetPath, string SourcePath, long Size, string Oid)>();
            var markerCount = targets.Count(t => t.Marker);
            void ReportProgress(int completed, string current, long bytes) => onProgress?.Invoke(new RepoUploadProgress
            {
                CompletedFiles = completed,
                TotalFiles = targets.Count,
                CurrentItem = current,
                BytesDone = bytes,
                TotalBytes = totalBytes,
                Percent = totalBytes > 0 ? Math.Min(100, bytes * 100.0 / totalBytes) : targets.Count > 0 ? completed * 100.0 / targets.Count : 0,
            });
            ReportProgress(0, string.Empty, 0);
            foreach (var target in targets)
            {
                ct.ThrowIfCancellationRequested();
                index++;
                ReportProgress(index - 1, target.TargetPath, doneBytes);
                string? blobSha = null;
                if (target.Marker)
                {
                    emptyBlobSha ??= await api.CreateBlobAsync(token, owner, repo, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    blobSha = emptyBlobSha;
                }
                else
                {
                    long fileLength;
                    try
                    {
                        fileLength = new FileInfo(target.SourcePath).Length;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        throw new UploadException("io", $"读取本地文件失败：{target.TargetPath}（{ex.Message}）");
                    }

                    var baseDone = doneBytes;
                    var filePathForProgress = target.TargetPath;
                    var lastReported = -1L;
                    void ReportFileBytes(long sentRaw)
                    {
                        var currentDone = baseDone + Math.Min(sentRaw, fileLength);
                        // 大文件流式上传时每 ~512 KiB 报告一次进度，避免数十万次 UI 更新；文件结束时一定报告。
                        if (currentDone - lastReported < 512 * 1024 && currentDone < baseDone + fileLength)
                        {
                            return;
                        }

                        lastReported = currentDone;
                        ReportProgress(index - 1, filePathForProgress, currentDone);
                    }

                    if (fileLength > _maxInlineFileBytes)
                    {
                        if (!settings.UseLfsForLargeFiles)
                        {
                            throw new UploadException("too_large", $"文件 {target.TargetPath} 为 {TaskManager.FormatBytes(fileLength)}，超过普通 Git 100 MiB 限制，且当前未开启大文件 Git LFS。请在「设置」中开启，或改用 Release 附件（单附件上限 2GB）。");
                        }

                        if (fileLength > UploadPlanner.DefaultMaxLfsFileBytes)
                        {
                            throw new UploadException("too_large", $"文件 {target.TargetPath} 为 {fileLength} 字节，超过 GitHub 单文件 2GB 上限（Git LFS 与 Release 附件均无法超过 2GB），请先拆分文件。");
                        }

                        string oid;
                        try
                        {
                            oid = await HashFileSha256Async(target.SourcePath, sent => ReportFileBytes(sent), ct).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            throw new UploadException("io", $"读取本地文件失败：{target.TargetPath}（{ex.Message}）");
                        }

                        pendingLfs.Add((target.TargetPath, target.SourcePath, fileLength, oid));
                        continue;
                    }

                    try
                    {
                        blobSha = await api.CreateBlobFromFileAsync(token, owner, repo, target.SourcePath, ReportFileBytes, ct).ConfigureAwait(false);
                    }
                    catch (UploadException ex) when (ex.Code is "validation" or "too_large" or "conflict")
                    {
                        throw new UploadException("too_large", $"GitHub 拒绝了文件 {target.TargetPath} 的内容上传（可能超过 Blob API 大小上限或触发了仓库限制）。可尝试改用「上传」页快速上传，或把该文件作为 Release 附件上传（单附件上限 2GB）。", ex.Detail);
                    }
                }

                entries.Add(new GitTreeUploadEntry { Path = target.TargetPath, Sha = blobSha!, Mode = "100644" });
                doneBytes += target.Size;
                ReportProgress(index, target.TargetPath, doneBytes);
            }

            if (splitTargets.Count > 0)
            {
                // 只对超过单个文件上限的原文件分卷；其余文件按原格式原样上传。分卷本身走 Git LFS。
                splitRoot = Path.Combine(AppPaths.EffectiveWorkDir(settings.WorkDir), "repo-split-" + Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(splitRoot);
                for (var si = 0; si < splitTargets.Count; si++)
                {
                    ct.ThrowIfCancellationRequested();
                    var st = splitTargets[si];
                    var slash = st.TargetPath.LastIndexOf('/');
                    var repoDir = slash >= 0 ? st.TargetPath[..slash] : string.Empty;
                    var fileName = slash >= 0 ? st.TargetPath[(slash + 1)..] : st.TargetPath;
                    var outDir = Path.Combine(splitRoot, si.ToString());
                    Directory.CreateDirectory(outDir);
                    var baseDone = doneBytes;
                    var splitSourceSize = st.Size;
                    var displayName = st.TargetPath;
                    var split = await SplitArchiveService.SplitAsync(st.SourcePath, outDir, fileName, _splitVolumeSize, null, null, sent =>
                    {
                        ReportProgress(index, displayName, baseDone + Math.Min(sent, splitSourceSize));
                    }, ct).ConfigureAwait(false);
                    foreach (var volume in split.Volumes)
                    {
                        ct.ThrowIfCancellationRequested();
                        var volumeTarget = RepositoryTree.Combine(repoDir, volume.AssetName);
                        string oid;
                        try
                        {
                            oid = await HashFileSha256Async(volume.FilePath, null, ct).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            throw new UploadException("io", $"读取分卷文件失败：{volume.AssetName}（{ex.Message}）");
                        }

                        pendingLfs.Add((volumeTarget, volume.FilePath, volume.Size, oid));
                    }
                }
            }

            var lfsFiles = new List<string>();
            if (pendingLfs.Count > 0)
            {
                var batch = await api.LfsBatchUploadAsync(token, owner, repo, pendingLfs.Select(p => new LfsObjectSpec { Oid = p.Oid, Size = p.Size }).ToList(), ct).ConfigureAwait(false);
                var responseByOid = (batch.Objects ?? new List<LfsBatchResponseObject>()).GroupBy(o => o.Oid, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                var lfsCompleted = Math.Max(0, targets.Count - pendingLfs.Count);
                foreach (var item in pendingLfs)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!responseByOid.TryGetValue(item.Oid, out var responseObject))
                    {
                        throw new UploadException("lfs_failed", $"Git LFS 批量响应缺少对象 {item.Oid}（{item.TargetPath}）。");
                    }

                    if (responseObject.Error is not null)
                    {
                        throw new UploadException("lfs_failed", $"Git LFS 拒绝对象 {item.TargetPath}：{responseObject.Error.Message}（code {responseObject.Error.Code}）。");
                    }

                    var baseDone = doneBytes;
                    var lfsPath = item.TargetPath;
                    var lfsSize = item.Size;
                    var lastReported = -1L;
                    var currentCount = lfsCompleted;
                    void ReportLfsBytes(long sentRaw)
                    {
                        var currentDone = baseDone + Math.Min(sentRaw, lfsSize);
                        if (currentDone - lastReported < 512 * 1024 && currentDone < baseDone + lfsSize)
                        {
                            return;
                        }

                        lastReported = currentDone;
                        ReportProgress(currentCount, lfsPath, currentDone);
                    }

                    ReportProgress(currentCount, lfsPath, doneBytes);
                    if (responseObject.Actions?.Upload is not null)
                    {
                        await api.LfsUploadObjectAsync(responseObject.Actions.Upload, item.SourcePath, sent => ReportLfsBytes(sent), ct).ConfigureAwait(false);
                    }

                    var pointer = $"version https://git-lfs.github.com/spec/v1\noid sha256:{item.Oid}\nsize {item.Size}\n";
                    var pointerBlob = await api.CreateBlobAsync(token, owner, repo, Encoding.UTF8.GetBytes(pointer), ct).ConfigureAwait(false);
                    entries.Add(new GitTreeUploadEntry { Path = item.TargetPath, Sha = pointerBlob, Mode = "100644" });
                    lfsFiles.Add(item.TargetPath);
                    lfsCompleted++;
                    doneBytes += item.Size;
                    ReportProgress(lfsCompleted, item.TargetPath, doneBytes);
                }

                // 为通过 LFS 上传的路径写入 .gitattributes（保留已有内容，已存在的同一规则不重复添加）。
                var attributesText = string.Empty;
                var attributesFile = await api.GetFileAsync(token, owner, repo, ".gitattributes", session.Branch, ct).ConfigureAwait(false);
                if (attributesFile is not null && string.Equals(attributesFile.Type, "file", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(attributesFile.Content))
                {
                    try
                    {
                        attributesText = Encoding.UTF8.GetString(Convert.FromBase64String(attributesFile.Content.Replace("\n", string.Empty).Replace("\r", string.Empty)));
                    }
                    catch (FormatException)
                    {
                        attributesText = string.Empty;
                    }
                }

                var existingLines = new HashSet<string>(attributesText.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0), StringComparer.Ordinal);
                var newLines = new List<string>();
                foreach (var lfsPath in lfsFiles)
                {
                    var line = EscapeGitAttributesPattern(lfsPath) + " filter=lfs diff=lfs merge=lfs -text";
                    if (existingLines.Add(line))
                    {
                        newLines.Add(line);
                    }
                }

                if (newLines.Count > 0)
                {
                    var builder = new StringBuilder(attributesText);
                    if (builder.Length > 0 && builder[^1] != '\n')
                    {
                        builder.Append('\n');
                    }

                    foreach (var line in newLines)
                    {
                        builder.Append(line).Append('\n');
                    }

                    var attrBlob = await api.CreateBlobAsync(token, owner, repo, Encoding.UTF8.GetBytes(builder.ToString()), ct).ConfigureAwait(false);
                    entries.Add(new GitTreeUploadEntry { Path = ".gitattributes", Sha = attrBlob, Mode = "100644" });
                }
            }

            message = string.IsNullOrWhiteSpace(message) ? AppPaths.DefaultCommitMessage : message.Trim();
            if (message.Length > 4000)
            {
                message = message[..4000];
            }

            string commitSha;
            try
            {
                var treeSha = await api.CreateTreeAsync(token, owner, repo, session.TreeSha, entries, ct).ConfigureAwait(false);
                commitSha = await api.CreateCommitAsync(token, owner, repo, message, treeSha, session.HeadCommitSha, settings.CommitAuthorName, settings.CommitAuthorEmail, ct).ConfigureAwait(false);
                await api.UpdateRefAsync(token, owner, repo, session.Branch, commitSha, ct).ConfigureAwait(false);
            }
            catch (UploadException ex) when (ex.Code is "validation" or "conflict" or "not_found")
            {
                throw new UploadException("conflict", $"上传失败：分支 {session.Branch} 可能在你上传期间有了新的提交，或当前令牌没有更新该分支的权限。本次没有覆盖分支上的任何内容；请刷新仓库后重试。", ex.Detail);
            }

            return new RepoUploadOutcome
            {
                UploadedPaths = plan.Files.Count,
                GeneratedCount = markerCount,
                TotalBytes = plan.TotalBytes,
                CommitSha = commitSha,
                CommitHtmlUrl = session.Repo.HtmlUrl.TrimEnd('/') + "/commit/" + commitSha,
                Branch = session.Branch,
                Message = message,
                OverwrittenPaths = preview.OverwrittenPaths,
                LfsFiles = lfsFiles,
            };
        }
        finally
        {
            if (splitRoot is not null)
            {
                try
                {
                    if (Directory.Exists(splitRoot))
                    {
                        Directory.Delete(splitRoot, true);
                    }
                }
                catch
                {
                    // 临时目录清理失败不影响已提交的结果
                }
            }

            (api as IDisposable)?.Dispose();
        }
    }

    private static async Task<string> HashFileSha256Async(string filePath, Action<long>? onBytes, CancellationToken ct)
    {
        using var sha = SHA256.Create();
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        var buffer = new byte[81920];
        long sent = 0;
        int read;
        while ((read = await fs.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
        {
            sha.TransformBlock(buffer, 0, read, null, 0);
            sent += read;
            onBytes?.Invoke(sent);
        }

        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
    }

    private static string EscapeGitAttributesPattern(string path)
    {
        var sb = new StringBuilder(path.Length + 16);
        for (var i = 0; i < path.Length; i++)
        {
            var ch = path[i];
            if (ch == ' ' || ch == '\t')
            {
                sb.Append("[[:space:]]");
            }
            else if (ch == '[')
            {
                sb.Append("[[]");
            }
            else if (ch == '*')
            {
                sb.Append("[*]");
            }
            else if (ch == '?')
            {
                sb.Append("[?]");
            }
            else if (ch == '#' && i == 0)
            {
                sb.Append("[#]");
            }
            else
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    /// <summary>校验并规范化仓库内相对路径（正斜杠、不允许空段、.、..、.git、非法字符与尾随点/空格）。</summary>
    public static string NormalizeRepoPath(string? rawPath)
    {
        var raw = (rawPath ?? string.Empty).Trim().Replace('\\', '/');
        if (raw.Length == 0)
        {
            throw new UploadException("invalid_path", "请填写仓库内的文件路径，例如 docs/说明.md。");
        }

        if (raw.Length > 512)
        {
            throw new UploadException("invalid_path", "文件路径过长（最多 512 个字符）。");
        }

        var segments = raw.Split('/');
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment == "." || segment == "..")
            {
                throw new UploadException("invalid_path", "文件路径无效：不能以 / 开头或结尾，不能包含连续的 //、. 或 .. 段。");
            }

            if (segment.EndsWith('.') || segment.EndsWith(' ') || segment.StartsWith(' '))
            {
                throw new UploadException("invalid_path", "文件路径无效：每一段都不能以点结尾、以空格开头或结尾。");
            }

            foreach (var ch in segment)
            {
                if (ch < 0x20 || ch == 0x7f || "<>:\"|?*".IndexOf(ch) >= 0)
                {
                    throw new UploadException("invalid_path", "文件路径包含不允许的字符（控制字符或 < > : \" | ? *）。");
                }
            }
        }

        if (string.Equals(segments[0], ".git", StringComparison.OrdinalIgnoreCase))
        {
            throw new UploadException("invalid_path", "不能通过图形编辑修改 .git 内部路径。");
        }

        return string.Join("/", segments);
    }

    private static (string Owner, string Repo) SplitRepo(RepoSession session)
    {
        var owner = session.Repo.Owner?.Login;
        if (string.IsNullOrWhiteSpace(owner))
        {
            var slash = session.Repo.FullName.IndexOf('/');
            owner = slash > 0 ? session.Repo.FullName[..slash] : string.Empty;
        }

        var name = session.Repo.Name;
        if (string.IsNullOrWhiteSpace(name))
        {
            var slash = session.Repo.FullName.IndexOf('/');
            name = slash >= 0 ? session.Repo.FullName[(slash + 1)..] : session.Repo.FullName;
        }

        return (owner ?? string.Empty, name);
    }

    private static bool IsProbablyBinary(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return false;
        }

        var controls = 0;
        foreach (var b in bytes)
        {
            if (b == 0)
            {
                return true;
            }

            if (b < 0x09 || (b > 0x0D && b < 0x20) || b == 0x7F)
            {
                controls++;
            }
        }

        return controls > Math.Max(2, bytes.Length / 50);
    }
}
