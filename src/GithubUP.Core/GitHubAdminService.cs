namespace GithubUP.Core;

/// <summary>
/// 仓库管理与 Release 管理的应用服务：修改/删除仓库、创建/删除分支、列出/创建/修改/删除 Release 与附件。
/// 这些操作通常需要 Administration 写权限或对应令牌范围；权限不足时原样给出 GitHub 的原因。
/// </summary>
public sealed class GitHubAdminService
{
    private readonly AccountService _accounts;
    private readonly SettingsService _settings;
    private readonly Func<AppSettings, IGitHubAdminApi> _apiFactory;

    public GitHubAdminService(AccountService accounts, SettingsService settings, Func<AppSettings, IGitHubAdminApi>? apiFactory = null)
    {
        _accounts = accounts;
        _settings = settings;
        _apiFactory = apiFactory ?? (s => GitHubClient.Create(s));
    }

    private async Task<T> RunAsync<T>(string? accountId, Func<IGitHubAdminApi, string, Task<T>> action)
    {
        var settings = _settings.Current;
        var (_, token) = _accounts.Resolve(accountId);
        var api = _apiFactory(settings);
        try
        {
            return await action(api, token).ConfigureAwait(false);
        }
        finally
        {
            (api as IDisposable)?.Dispose();
        }
    }

    private static void ValidateTarget(string owner, string repo)
    {
        var error = NameValidator.ValidateOwner(owner) ?? NameValidator.ValidateRepoName(repo);
        if (error is not null)
        {
            throw new UploadException("invalid_args", error);
        }
    }

    /// <summary>获取当前账号可访问的仓库列表（用于快速选择所有者/仓库名及按公开/私人/内部/派生/归档等类型筛选）。</summary>
    public Task<List<GitHubRepo>> ListAccountRepositoriesAsync(string? accountId, CancellationToken ct = default)
    {
        return RunAsync(accountId, (api, token) => api.ListRepositoriesAsync(token, ct));
    }

    public Task<GitHubRepo> UpdateRepoSettingsAsync(string? accountId, string owner, string repo, string? description, bool? isPrivate, string? homepage, bool? archived, CancellationToken ct = default)
    {
        owner = (owner ?? string.Empty).Trim();
        repo = (repo ?? string.Empty).Trim();
        ValidateTarget(owner, repo);
        var fields = new Dictionary<string, object?>();
        if (description is not null) fields["description"] = description;
        if (isPrivate is not null) fields["private"] = isPrivate.Value;
        if (homepage is not null) fields["homepage"] = homepage.Trim();
        if (archived is not null) fields["archived"] = archived.Value;
        if (fields.Count == 0)
        {
            throw new UploadException("invalid_args", "没有要修改的仓库设置。");
        }

        return RunAsync(accountId, async (api, token) =>
        {
            try
            {
                return await api.UpdateRepoAsync(token, owner, repo, fields, ct).ConfigureAwait(false);
            }
            catch (UploadException ex) when (ex.Code is "permission" or "not_found")
            {
                throw new UploadException(ex.Code == "permission" ? "permission" : "not_found",
                    "修改仓库设置失败：令牌需要目标仓库的 Administration 写权限（经典令牌通常需要 repo 范围，并且只有仓库管理员可以修改可见性/归档等设置）。" + (ex.Code == "not_found" ? "也请确认仓库名与所有者正确。" : string.Empty), ex.Detail);
            }
        });
    }

    public Task<bool> DeleteRepoAsync(string? accountId, string owner, string repo, CancellationToken ct = default)
    {
        owner = (owner ?? string.Empty).Trim();
        repo = (repo ?? string.Empty).Trim();
        ValidateTarget(owner, repo);
        return RunAsync(accountId, async (api, token) =>
        {
            try
            {
                await api.DeleteRepoAsync(token, owner, repo, ct).ConfigureAwait(false);
                return true;
            }
            catch (UploadException ex) when (ex.Code is "permission" or "not_found")
            {
                throw new UploadException(ex.Code, "删除仓库失败：需要仓库管理员权限且令牌具备 Administration 写权限（经典令牌通常还需要 delete_repo 范围）。请确认仓库名与权限后再试。", ex.Detail);
            }
        });
    }

    public Task<GitHubBranch> CreateBranchAsync(string? accountId, string owner, string repo, string newBranch, string? fromBranch, CancellationToken ct = default)
    {
        owner = (owner ?? string.Empty).Trim();
        repo = (repo ?? string.Empty).Trim();
        ValidateTarget(owner, repo);
        newBranch = (newBranch ?? string.Empty).Trim();
        var error = NameValidator.ValidateBranchName(newBranch);
        if (error is not null)
        {
            throw new UploadException("invalid_args", "新分支：" + error);
        }

        var sourceName = (fromBranch ?? string.Empty).Trim();
        if (sourceName.Length > 0)
        {
            var fromError = NameValidator.ValidateBranchName(sourceName);
            if (fromError is not null)
            {
                throw new UploadException("invalid_args", "来源分支：" + fromError);
            }
        }

        return RunAsync(accountId, async (api, token) =>
        {
            var repoInfo = await api.GetRepoAsync(token, owner, repo, ct).ConfigureAwait(false)
                           ?? throw new UploadException("repo_not_found", $"仓库 {owner}/{repo} 不存在，或当前令牌无权访问它。");
            var branches = await api.GetBranchesAsync(token, owner, repo, ct).ConfigureAwait(false);
            if (branches.Any(b => string.Equals(b.Name, newBranch, StringComparison.Ordinal)))
            {
                throw new UploadException("branch_exists", $"分支 {newBranch} 已经存在。");
            }

            var source = string.IsNullOrEmpty(sourceName) ? repoInfo.DefaultBranch : sourceName;
            var chosen = branches.FirstOrDefault(b => string.Equals(b.Name, source, StringComparison.Ordinal))
                         ?? throw new UploadException("branch_not_found", $"找不到来源分支 {source}。可用分支：{string.Join("、", branches.Take(8).Select(b => b.Name))}");
            var sha = chosen.Commit?.Sha;
            if (string.IsNullOrWhiteSpace(sha))
            {
                throw new UploadException("api", "GitHub 没有返回来源分支的提交编号。");
            }

            try
            {
                return await api.CreateBranchAsync(token, owner, repo, newBranch, sha, ct).ConfigureAwait(false);
            }
            catch (UploadException ex) when (ex.Code == "validation" && ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase))
            {
                throw new UploadException("branch_exists", $"分支 {newBranch} 已经存在。", ex.Detail);
            }
        });
    }

    public Task<bool> DeleteBranchAsync(string? accountId, string owner, string repo, string branch, CancellationToken ct = default)
    {
        owner = (owner ?? string.Empty).Trim();
        repo = (repo ?? string.Empty).Trim();
        ValidateTarget(owner, repo);
        branch = (branch ?? string.Empty).Trim();
        var error = NameValidator.ValidateBranchName(branch);
        if (error is not null)
        {
            throw new UploadException("invalid_args", error);
        }

        return RunAsync(accountId, async (api, token) =>
        {
            var repoInfo = await api.GetRepoAsync(token, owner, repo, ct).ConfigureAwait(false)
                           ?? throw new UploadException("repo_not_found", $"仓库 {owner}/{repo} 不存在，或当前令牌无权访问它。");
            if (string.Equals(branch, repoInfo.DefaultBranch, StringComparison.Ordinal))
            {
                throw new UploadException("invalid_args", $"不能删除默认分支 {branch}；可以先在 GitHub 上更换默认分支，或删除其它分支。");
            }

            var branches = await api.GetBranchesAsync(token, owner, repo, ct).ConfigureAwait(false);
            if (!branches.Any(b => string.Equals(b.Name, branch, StringComparison.Ordinal)))
            {
                throw new UploadException("not_found", $"分支 {branch} 不存在，请刷新分支列表后再试。");
            }

            try
            {
                await api.DeleteBranchAsync(token, owner, repo, branch, ct).ConfigureAwait(false);
                return true;
            }
            catch (UploadException ex) when (ex.Code is "validation" or "not_found" or "conflict")
            {
                throw new UploadException("delete_branch_failed", $"删除分支 {branch} 失败：它可能是受保护分支，或令牌缺少 Contents / Administration 写权限。", ex.Detail);
            }
        });
    }

    public Task<List<GitHubRelease>> ListReleasesAsync(string? accountId, string owner, string repo, CancellationToken ct = default)
    {
        owner = (owner ?? string.Empty).Trim();
        repo = (repo ?? string.Empty).Trim();
        ValidateTarget(owner, repo);
        return RunAsync(accountId, (api, token) => api.ListReleasesAsync(token, owner, repo, ct));
    }

    public Task<GitHubRelease> CreateReleaseAsync(string? accountId, string owner, string repo, string tag, string? name, string? body, bool draft, bool prerelease, CancellationToken ct = default)
    {
        owner = (owner ?? string.Empty).Trim();
        repo = (repo ?? string.Empty).Trim();
        ValidateTarget(owner, repo);
        tag = (tag ?? string.Empty).Trim();
        var error = NameValidator.ValidateTagName(tag);
        if (error is not null)
        {
            throw new UploadException("invalid_args", error);
        }

        return RunAsync(accountId, async (api, token) =>
        {
            try
            {
                return await api.CreateReleaseAsync(token, owner, repo, tag, string.IsNullOrWhiteSpace(name) ? tag : name!.Trim(), body ?? string.Empty, draft, prerelease, ct).ConfigureAwait(false);
            }
            catch (UploadException ex) when (ex.Code == "validation" && ex.Message.Contains("already_exists", StringComparison.OrdinalIgnoreCase))
            {
                throw new UploadException("release_exists", $"tag {tag} 已经关联了一个 Release；请直接编辑或删除它。", ex.Detail);
            }
        });
    }

    public Task<GitHubRelease> UpdateReleaseAsync(string? accountId, string owner, string repo, long releaseId, string? tag, string? name, string? body, bool? draft, bool? prerelease, CancellationToken ct = default)
    {
        owner = (owner ?? string.Empty).Trim();
        repo = (repo ?? string.Empty).Trim();
        ValidateTarget(owner, repo);
        if (releaseId <= 0)
        {
            throw new UploadException("invalid_args", "缺少有效的 releaseId；可先列出 Releases 获取。");
        }

        var fields = new Dictionary<string, object?>();
        if (tag is not null)
        {
            var trimmedTag = tag.Trim();
            var tagError = NameValidator.ValidateTagName(trimmedTag);
            if (tagError is not null)
            {
                throw new UploadException("invalid_args", tagError);
            }

            fields["tag_name"] = trimmedTag;
        }

        if (name is not null) fields["name"] = name.Trim();
        if (body is not null) fields["body"] = body;
        if (draft is not null) fields["draft"] = draft.Value;
        if (prerelease is not null) fields["prerelease"] = prerelease.Value;
        if (fields.Count == 0)
        {
            throw new UploadException("invalid_args", "没有要修改的 Release 字段。");
        }

        return RunAsync(accountId, async (api, token) =>
        {
            try
            {
                return await api.UpdateReleaseAsync(token, owner, repo, releaseId, fields, ct).ConfigureAwait(false);
            }
            catch (UploadException ex) when (ex.Code == "validation")
            {
                throw new UploadException("validation", "修改 Release 失败：" + ex.Message, ex.Detail);
            }
        });
    }

    public Task<bool> DeleteReleaseAsync(string? accountId, string owner, string repo, long releaseId, CancellationToken ct = default)
    {
        owner = (owner ?? string.Empty).Trim();
        repo = (repo ?? string.Empty).Trim();
        ValidateTarget(owner, repo);
        if (releaseId <= 0)
        {
            throw new UploadException("invalid_args", "缺少有效的 releaseId；可先列出 Releases 获取。");
        }

        return RunAsync(accountId, async (api, token) =>
        {
            await api.DeleteReleaseAsync(token, owner, repo, releaseId, ct).ConfigureAwait(false);
            return true;
        });
    }

    public Task<bool> DeleteReleaseAssetAsync(string? accountId, string owner, string repo, long assetId, CancellationToken ct = default)
    {
        owner = (owner ?? string.Empty).Trim();
        repo = (repo ?? string.Empty).Trim();
        ValidateTarget(owner, repo);
        if (assetId <= 0)
        {
            throw new UploadException("invalid_args", "缺少有效的 assetId；可先列出 Releases 查看附件编号。");
        }

        return RunAsync(accountId, async (api, token) =>
        {
            await api.DeleteReleaseAssetAsync(token, owner, repo, assetId, ct).ConfigureAwait(false);
            return true;
        });
    }
}
