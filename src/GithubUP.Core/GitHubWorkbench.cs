using System.Text.Json.Serialization;

namespace GithubUP.Core;

public sealed class GitHubTag
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("commit")] public GitHubBranchCommit? Commit { get; set; }
    public string Sha => Commit?.Sha ?? string.Empty;
}

public sealed class GitHubCommitInfo
{
    [JsonPropertyName("sha")] public string Sha { get; set; } = string.Empty;
    [JsonPropertyName("html_url")] public string HtmlUrl { get; set; } = string.Empty;
    [JsonPropertyName("message")] public string Message { get; set; } = string.Empty;
    [JsonPropertyName("author_name")] public string AuthorName { get; set; } = string.Empty;
    [JsonPropertyName("author_email")] public string AuthorEmail { get; set; } = string.Empty;
    [JsonPropertyName("author_date")] public DateTimeOffset? AuthorDate { get; set; }
    [JsonPropertyName("parents")] public List<GitHubBranchCommit> Parents { get; set; } = new();
}

public sealed class GitHubCommitFile
{
    public string Filename { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int Additions { get; set; }
    public int Deletions { get; set; }
    public int Changes { get; set; }
    public string? Patch { get; set; }
    public string? RawUrl { get; set; }
    public string? BlobUrl { get; set; }
}

public sealed class GitHubCommitDetail
{
    public GitHubCommitInfo Info { get; set; } = new();
    public GitHubCommitFile? Stats { get; set; }
    public List<GitHubCommitFile> Files { get; set; } = new();
}

public sealed class GitHubCompareResult
{
    public string Status { get; set; } = string.Empty;
    public int AheadBy { get; set; }
    public int BehindBy { get; set; }
    public int TotalCommits { get; set; }
    public string HtmlUrl { get; set; } = string.Empty;
    public List<GitHubCommitInfo> Commits { get; set; } = new();
    public List<GitHubCommitFile> Files { get; set; } = new();
}

public sealed class GitHubIssue
{
    public long Id { get; set; }
    public int Number { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string? StateReason { get; set; }
    public string HtmlUrl { get; set; } = string.Empty;
    public string UserLogin { get; set; } = string.Empty;
    public List<string> Labels { get; set; } = new();
    public int Comments { get; set; }
    public bool IsPullRequest { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
}

public sealed class GitHubIssueComment
{
    public long Id { get; set; }
    public string Body { get; set; } = string.Empty;
    public string HtmlUrl { get; set; } = string.Empty;
    public string UserLogin { get; set; } = string.Empty;
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

public sealed class GitHubPullRequest
{
    public long Id { get; set; }
    public int Number { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public bool Draft { get; set; }
    public bool Merged { get; set; }
    public bool? Mergeable { get; set; }
    public DateTimeOffset? MergedAt { get; set; }
    public string HtmlUrl { get; set; } = string.Empty;
    public string UserLogin { get; set; } = string.Empty;
    public string HeadRef { get; set; } = string.Empty;
    public string HeadSha { get; set; } = string.Empty;
    public string BaseRef { get; set; } = string.Empty;
    public string BaseSha { get; set; } = string.Empty;
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public int Comments { get; set; }
    public int Commits { get; set; }
    public int Additions { get; set; }
    public int Deletions { get; set; }
    public int ChangedFiles { get; set; }
}

public sealed class GitHubPullFile
{
    public string Filename { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int Additions { get; set; }
    public int Deletions { get; set; }
    public int Changes { get; set; }
    public string? Patch { get; set; }
    public string? RawUrl { get; set; }
    public string? BlobUrl { get; set; }
}

public sealed class GitHubMergeResult
{
    public string Sha { get; set; } = string.Empty;
    public bool Merged { get; set; }
    public string Message { get; set; } = string.Empty;
}

public sealed class GitHubWorkflowRun
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string DisplayTitle { get; set; } = string.Empty;
    public int RunNumber { get; set; }
    public string Event { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? Conclusion { get; set; }
    public string HtmlUrl { get; set; } = string.Empty;
    public string HeadBranch { get; set; } = string.Empty;
    public string HeadSha { get; set; } = string.Empty;
    public string ActorLogin { get; set; } = string.Empty;
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

/// <summary>GitHub 工作台所需的扩展 REST 能力：账号仓库、Star/Fork、Tag、提交历史/比较、Issue、PR、Actions。</summary>
public interface IGitHubWorkbenchApi : IGitHubAdminApi
{
    Task<bool> IsStarredAsync(string token, string owner, string repo, CancellationToken ct);
    Task SetStarredAsync(string token, string owner, string repo, bool starred, CancellationToken ct);
    Task<GitHubRepo> ForkRepoAsync(string token, string owner, string repo, CancellationToken ct);
    Task<List<GitHubTag>> ListTagsAsync(string token, string owner, string repo, CancellationToken ct);
    Task<GitHubTag> CreateTagAsync(string token, string owner, string repo, string tagName, string? fromRef, CancellationToken ct);
    Task DeleteTagAsync(string token, string owner, string repo, string tagName, CancellationToken ct);
    Task<List<GitHubCommitInfo>> ListCommitsAsync(string token, string owner, string repo, string? sha, string? path, int perPage, int page, CancellationToken ct);
    Task<GitHubCommitDetail> GetCommitAsync(string token, string owner, string repo, string sha, CancellationToken ct);
    Task<GitHubCompareResult> CompareCommitsAsync(string token, string owner, string repo, string baseRef, string headRef, CancellationToken ct);
    Task<List<GitHubIssue>> ListIssuesAsync(string token, string owner, string repo, string state, int page, CancellationToken ct);
    Task<GitHubIssue> CreateIssueAsync(string token, string owner, string repo, string title, string body, CancellationToken ct);
    Task<GitHubIssue> UpdateIssueAsync(string token, string owner, string repo, int number, string? title, string? body, string? state, CancellationToken ct);
    Task<List<GitHubIssueComment>> ListIssueCommentsAsync(string token, string owner, string repo, int number, CancellationToken ct);
    Task<GitHubIssueComment> AddIssueCommentAsync(string token, string owner, string repo, int number, string body, CancellationToken ct);
    Task<List<GitHubPullRequest>> ListPullRequestsAsync(string token, string owner, string repo, string state, int page, CancellationToken ct);
    Task<GitHubPullRequest> CreatePullRequestAsync(string token, string owner, string repo, string title, string head, string baseRef, string body, bool draft, CancellationToken ct);
    Task<GitHubPullRequest> UpdatePullRequestAsync(string token, string owner, string repo, int number, string? title, string? body, string? state, CancellationToken ct);
    Task<GitHubMergeResult> MergePullRequestAsync(string token, string owner, string repo, int number, string? commitTitle, string? commitMessage, string method, CancellationToken ct);
    Task<List<GitHubPullFile>> ListPullRequestFilesAsync(string token, string owner, string repo, int number, CancellationToken ct);
    Task<List<GitHubWorkflowRun>> ListWorkflowRunsAsync(string token, string owner, string repo, int page, CancellationToken ct);
    Task RerunWorkflowRunAsync(string token, string owner, string repo, long runId, CancellationToken ct);
    Task CancelWorkflowRunAsync(string token, string owner, string repo, long runId, CancellationToken ct);
}

/// <summary>GitHub 工作台应用服务：统一解析账号令牌、管理 API 生命周期并把 GitHub 错误原样上抛。</summary>
public sealed class GitHubWorkbenchService
{
    private readonly AccountService _accounts;
    private readonly SettingsService _settings;
    private readonly Func<AppSettings, IGitHubWorkbenchApi> _apiFactory;

    public GitHubWorkbenchService(AccountService accounts, SettingsService settings, Func<AppSettings, IGitHubWorkbenchApi>? apiFactory = null)
    {
        _accounts = accounts;
        _settings = settings;
        _apiFactory = apiFactory ?? (s => GitHubClient.Create(s));
    }

    private async Task<T> RunAsync<T>(string? accountId, Func<IGitHubWorkbenchApi, string, Task<T>> action)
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

    public Task<List<GitHubRepo>> ListRepositoriesAsync(string? accountId, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.ListRepositoriesAsync(t, ct));
    public Task<bool> IsStarredAsync(string? accountId, string owner, string repo, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.IsStarredAsync(t, owner, repo, ct));
    public Task SetStarredAsync(string? accountId, string owner, string repo, bool starred, CancellationToken ct = default) => RunAsync(accountId, async (api, t) => { await api.SetStarredAsync(t, owner, repo, starred, ct).ConfigureAwait(false); return true; });
    public Task<GitHubRepo> ForkRepoAsync(string? accountId, string owner, string repo, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.ForkRepoAsync(t, owner, repo, ct));
    public Task<List<GitHubTag>> ListTagsAsync(string? accountId, string owner, string repo, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.ListTagsAsync(t, owner, repo, ct));
    public Task<GitHubTag> CreateTagAsync(string? accountId, string owner, string repo, string tagName, string? fromRef, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.CreateTagAsync(t, owner, repo, tagName, fromRef, ct));
    public Task DeleteTagAsync(string? accountId, string owner, string repo, string tagName, CancellationToken ct = default) => RunAsync(accountId, async (api, t) => { await api.DeleteTagAsync(t, owner, repo, tagName, ct).ConfigureAwait(false); return true; });
    public Task<List<GitHubCommitInfo>> ListCommitsAsync(string? accountId, string owner, string repo, string? sha, string? path, int perPage = 30, int page = 1, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.ListCommitsAsync(t, owner, repo, sha, path, perPage, page, ct));
    public Task<GitHubCommitDetail> GetCommitAsync(string? accountId, string owner, string repo, string sha, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.GetCommitAsync(t, owner, repo, sha, ct));
    public Task<GitHubCompareResult> CompareCommitsAsync(string? accountId, string owner, string repo, string baseRef, string headRef, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.CompareCommitsAsync(t, owner, repo, baseRef, headRef, ct));
    public Task<List<GitHubIssue>> ListIssuesAsync(string? accountId, string owner, string repo, string state = "open", int page = 1, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.ListIssuesAsync(t, owner, repo, state, page, ct));
    public Task<GitHubIssue> CreateIssueAsync(string? accountId, string owner, string repo, string title, string body, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.CreateIssueAsync(t, owner, repo, title, body, ct));
    public Task<GitHubIssue> UpdateIssueAsync(string? accountId, string owner, string repo, int number, string? title, string? body, string? state, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.UpdateIssueAsync(t, owner, repo, number, title, body, state, ct));
    public Task<List<GitHubIssueComment>> ListIssueCommentsAsync(string? accountId, string owner, string repo, int number, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.ListIssueCommentsAsync(t, owner, repo, number, ct));
    public Task<GitHubIssueComment> AddIssueCommentAsync(string? accountId, string owner, string repo, int number, string body, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.AddIssueCommentAsync(t, owner, repo, number, body, ct));
    public Task<List<GitHubPullRequest>> ListPullRequestsAsync(string? accountId, string owner, string repo, string state = "open", int page = 1, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.ListPullRequestsAsync(t, owner, repo, state, page, ct));
    public Task<GitHubPullRequest> CreatePullRequestAsync(string? accountId, string owner, string repo, string title, string head, string baseRef, string body, bool draft = false, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.CreatePullRequestAsync(t, owner, repo, title, head, baseRef, body, draft, ct));
    public Task<GitHubPullRequest> UpdatePullRequestAsync(string? accountId, string owner, string repo, int number, string? title, string? body, string? state, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.UpdatePullRequestAsync(t, owner, repo, number, title, body, state, ct));
    public Task<GitHubMergeResult> MergePullRequestAsync(string? accountId, string owner, string repo, int number, string? commitTitle, string? commitMessage, string method = "merge", CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.MergePullRequestAsync(t, owner, repo, number, commitTitle, commitMessage, method, ct));
    public Task<List<GitHubPullFile>> ListPullRequestFilesAsync(string? accountId, string owner, string repo, int number, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.ListPullRequestFilesAsync(t, owner, repo, number, ct));
    public Task<List<GitHubWorkflowRun>> ListWorkflowRunsAsync(string? accountId, string owner, string repo, int page = 1, CancellationToken ct = default) => RunAsync(accountId, (api, t) => api.ListWorkflowRunsAsync(t, owner, repo, page, ct));
    public Task RerunWorkflowRunAsync(string? accountId, string owner, string repo, long runId, CancellationToken ct = default) => RunAsync(accountId, async (api, t) => { await api.RerunWorkflowRunAsync(t, owner, repo, runId, ct).ConfigureAwait(false); return true; });
    public Task CancelWorkflowRunAsync(string? accountId, string owner, string repo, long runId, CancellationToken ct = default) => RunAsync(accountId, async (api, t) => { await api.CancelWorkflowRunAsync(t, owner, repo, runId, ct).ConfigureAwait(false); return true; });
}
