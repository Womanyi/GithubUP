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
