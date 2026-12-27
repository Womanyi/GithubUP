using System.Text;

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

    public RepositoryService(AccountService accounts, SettingsService settings, Func<AppSettings, IGitHubRepositoryApi>? apiFactory = null)
    {
        _accounts = accounts;
        _settings = settings;
        _apiFactory = apiFactory ?? (s => GitHubClient.Create(s));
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
        var plan = new UploadPlanner(new IgnoreMatcher(settings.ExtraIgnores)).Plan(new TaskRequest
        {
            Mode = UploadMode.Quick,
            Paths = (localPaths ?? Array.Empty<string>()).ToList(),
        });
        var preview = new RepoUploadPreview { Plan = plan, TargetDirectory = normalizedDir };
        var existing = new HashSet<string>(session.Files.Select(f => f.Path), StringComparer.Ordinal);
        var targets = plan.Files.Select(f => RepositoryTree.Combine(normalizedDir, f.RelativePath)).ToList();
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
        try
        {
            var existing = new HashSet<string>(session.Files.Select(f => f.Path), StringComparer.Ordinal);
            var targets = new List<(string TargetPath, string SourcePath, long Size, bool Marker)>();
            foreach (var f in plan.Files)
            {
                targets.Add((RepositoryTree.Combine(preview.TargetDirectory, f.RelativePath), f.SourcePath, f.Size, false));
            }

            foreach (var g in plan.GeneratedPaths)
            {
                var target = RepositoryTree.Combine(preview.TargetDirectory, g);
                if (!existing.Contains(target))
                {
                    targets.Add((target, string.Empty, 0, true));
                }
            }

            if (targets.Count == 0)
            {
                throw new UploadException("invalid_args", "没有需要上传的新内容。");
            }

            var totalBytes = targets.Sum(t => t.Size);
            long doneBytes = 0;
            var index = 0;
            string? emptyBlobSha = null;
            var entries = new List<GitTreeUploadEntry>();
            onProgress?.Invoke(new RepoUploadProgress { CompletedFiles = 0, TotalFiles = targets.Count, BytesDone = 0, TotalBytes = totalBytes, Percent = 0 });
            foreach (var target in targets)
            {
                ct.ThrowIfCancellationRequested();
                index++;
                onProgress?.Invoke(new RepoUploadProgress { CompletedFiles = index - 1, TotalFiles = targets.Count, CurrentItem = target.TargetPath, BytesDone = doneBytes, TotalBytes = totalBytes, Percent = totalBytes > 0 ? doneBytes * 100.0 / totalBytes : (index - 1) * 100.0 / targets.Count });
                string blobSha;
                if (target.Marker)
                {
                    emptyBlobSha ??= await api.CreateBlobAsync(token, owner, repo, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    blobSha = emptyBlobSha;
                }
                else
                {
                    byte[] bytes;
                    try
                    {
                        bytes = await File.ReadAllBytesAsync(target.SourcePath, ct).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        throw new UploadException("io", $"读取本地文件失败：{target.TargetPath}（{ex.Message}）");
                    }

                    if (bytes.LongLength > UploadPlanner.DefaultMaxFileBytes)
                    {
                        throw new UploadException("too_large", $"文件 {target.TargetPath} 为 {TaskManager.FormatBytes(bytes.LongLength)}，超过 100MB 的普通 Git 限制。");
                    }

                    blobSha = await api.CreateBlobAsync(token, owner, repo, bytes, ct).ConfigureAwait(false);
                }

                entries.Add(new GitTreeUploadEntry { Path = target.TargetPath, Sha = blobSha, Mode = "100644" });
                doneBytes += target.Size;
                onProgress?.Invoke(new RepoUploadProgress { CompletedFiles = index, TotalFiles = targets.Count, CurrentItem = target.TargetPath, BytesDone = doneBytes, TotalBytes = totalBytes, Percent = totalBytes > 0 ? doneBytes * 100.0 / totalBytes : index * 100.0 / targets.Count });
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
                GeneratedCount = entries.Count - plan.Files.Count,
                TotalBytes = plan.TotalBytes,
                CommitSha = commitSha,
                CommitHtmlUrl = session.Repo.HtmlUrl.TrimEnd('/') + "/commit/" + commitSha,
                Branch = session.Branch,
                Message = message,
                OverwrittenPaths = preview.OverwrittenPaths,
            };
        }
        finally
        {
            (api as IDisposable)?.Dispose();
        }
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
