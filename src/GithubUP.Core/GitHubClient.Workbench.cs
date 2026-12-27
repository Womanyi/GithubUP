using System.Globalization;
using System.Net;
using System.Text.Json;

namespace GithubUP.Core;

public sealed partial class GitHubClient
{
    public async Task<bool> IsStarredAsync(string token, string owner, string repo, CancellationToken ct)
    {
        var (status, _) = await SendJsonAllowAsync(HttpMethod.Get, $"/user/starred/{E(owner)}/{E(repo)}", token, null, ct, HttpStatusCode.NoContent, HttpStatusCode.NotFound).ConfigureAwait(false);
        return status == HttpStatusCode.NoContent;
    }

    public async Task SetStarredAsync(string token, string owner, string repo, bool starred, CancellationToken ct)
    {
        await SendJsonAllowAsync(starred ? HttpMethod.Put : HttpMethod.Delete, $"/user/starred/{E(owner)}/{E(repo)}", token, null, ct, HttpStatusCode.NoContent).ConfigureAwait(false);
    }

    public async Task<GitHubRepo> ForkRepoAsync(string token, string owner, string repo, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/forks", token, new Dictionary<string, object?>(), ct, HttpStatusCode.Accepted).ConfigureAwait(false);
        return doc.RootElement.Deserialize<GitHubRepo>(JsonOpts) ?? throw new UploadException("api", "GitHub 返回了无法解析的 Fork 结果。");
    }

    public async Task<List<GitHubTag>> ListTagsAsync(string token, string owner, string repo, CancellationToken ct)
    {
        var all = new List<GitHubTag>();
        for (var page = 1; page <= 20; page++)
        {
            using var doc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/tags?per_page=100&page={page}", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
            var items = doc.RootElement.Deserialize<List<GitHubTag>>(JsonOpts) ?? new List<GitHubTag>();
            all.AddRange(items);
            if (items.Count < 100)
            {
                break;
            }
        }

        return all;
    }

    public async Task<GitHubTag> CreateTagAsync(string token, string owner, string repo, string tagName, string? fromRef, CancellationToken ct)
    {
        tagName = (tagName ?? string.Empty).Trim();
        var error = NameValidator.ValidateTagName(tagName);
        if (error is not null)
        {
            throw new UploadException("invalid_args", error);
        }

        var target = string.IsNullOrWhiteSpace(fromRef) ? string.Empty : fromRef.Trim();
        if (target.Length == 0)
        {
            var info = await GetRepoAsync(token, owner, repo, ct).ConfigureAwait(false) ?? throw new UploadException("not_found", $"仓库 {owner}/{repo} 不存在或无权访问。");
            target = string.IsNullOrEmpty(info.DefaultBranch) ? "main" : info.DefaultBranch;
        }

        string sha;
        if (target.Length is >= 7 and <= 40 && target.All(Uri.IsHexDigit))
        {
            sha = target;
        }
        else
        {
            // commits/{ref} 同时支持分支名、Tag 名与完整 SHA，返回该目标的提交 SHA。
            using var commitDoc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/commits/{Uri.EscapeDataString(target)}", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
            sha = commitDoc.RootElement.TryGetProperty("sha", out var shaEl) ? shaEl.GetString() ?? string.Empty : string.Empty;
            if (sha.Length == 0)
            {
                throw new UploadException("not_found", $"找不到用于创建 Tag 的来源：{target}");
            }
        }

        await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/git/refs", token, new Dictionary<string, object?> { ["ref"] = "refs/tags/" + tagName, ["sha"] = sha }, ct, HttpStatusCode.Created).ConfigureAwait(false);
        return new GitHubTag { Name = tagName, Commit = new GitHubBranchCommit { Sha = sha } };
    }

    public async Task DeleteTagAsync(string token, string owner, string repo, string tagName, CancellationToken ct)
    {
        tagName = (tagName ?? string.Empty).Trim();
        var error = NameValidator.ValidateTagName(tagName);
        if (error is not null)
        {
            throw new UploadException("invalid_args", error);
        }

        var encoded = string.Join("/", tagName.Split('/').Select(E));
        await SendJsonAllowAsync(HttpMethod.Delete, $"/repos/{E(owner)}/{E(repo)}/git/refs/tags/{encoded}", token, null, ct, HttpStatusCode.NoContent).ConfigureAwait(false);
    }

    public async Task<List<GitHubCommitInfo>> ListCommitsAsync(string token, string owner, string repo, string? sha, string? path, int perPage, int page, CancellationToken ct)
    {
        perPage = Math.Clamp(perPage, 1, 100);
        page = Math.Max(1, page);
        var query = $"per_page={perPage}&page={page}";
        if (!string.IsNullOrWhiteSpace(sha))
        {
            query += "&sha=" + Uri.EscapeDataString(sha.Trim());
        }

        if (!string.IsNullOrWhiteSpace(path))
        {
            query += "&path=" + Uri.EscapeDataString(path.Trim());
        }

        using var doc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/commits?{query}", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
        var list = new List<GitHubCommitInfo>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            list.Add(ParseCommitInfo(item));
        }

        return list;
    }

    public async Task<GitHubCommitDetail> GetCommitAsync(string token, string owner, string repo, string sha, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/commits/{Uri.EscapeDataString(sha)}", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
        var root = doc.RootElement;
        var detail = new GitHubCommitDetail { Info = ParseCommitInfo(root) };
        if (root.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Object)
        {
            detail.Stats = ParseCommitFile(stats, null);
        }

        if (root.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in files.EnumerateArray())
            {
                detail.Files.Add(ParseCommitFile(f, null));
            }
        }

        return detail;
    }

    public async Task<GitHubCompareResult> CompareCommitsAsync(string token, string owner, string repo, string baseRef, string headRef, CancellationToken ct)
    {
        var b = Uri.EscapeDataString((baseRef ?? string.Empty).Trim());
        var h = Uri.EscapeDataString((headRef ?? string.Empty).Trim());
        using var doc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/compare/{b}...{h}", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
        var root = doc.RootElement;
        var result = new GitHubCompareResult
        {
            Status = Str(root, "status"),
            AheadBy = Int(root, "ahead_by"),
            BehindBy = Int(root, "behind_by"),
            TotalCommits = Int(root, "total_commits"),
            HtmlUrl = Str(root, "html_url"),
        };
        if (root.TryGetProperty("commits", out var commits) && commits.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in commits.EnumerateArray())
            {
                result.Commits.Add(ParseCommitInfo(c));
            }
        }

        if (root.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in files.EnumerateArray())
            {
                result.Files.Add(ParseCommitFile(f, null));
            }
        }

        return result;
    }

    public async Task<List<GitHubIssue>> ListIssuesAsync(string token, string owner, string repo, string state, int page, CancellationToken ct)
    {
        var st = state is "all" or "closed" or "open" ? state : "open";
        page = Math.Max(1, page);
        using var doc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/issues?state={st}&per_page=30&page={page}&sort=updated", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
        var list = new List<GitHubIssue>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            list.Add(ParseIssue(item));
        }

        return list;
    }

    public async Task<GitHubIssue> CreateIssueAsync(string token, string owner, string repo, string title, string body, CancellationToken ct)
    {
        title = (title ?? string.Empty).Trim();
        if (title.Length == 0)
        {
            throw new UploadException("invalid_args", "新建 Issue 需要标题 title。");
        }

        var payload = new Dictionary<string, object?> { ["title"] = title, ["body"] = body ?? string.Empty };
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/issues", token, payload, ct, HttpStatusCode.Created).ConfigureAwait(false);
        return ParseIssue(doc.RootElement);
    }

    public async Task<GitHubIssue> UpdateIssueAsync(string token, string owner, string repo, int number, string? title, string? body, string? state, CancellationToken ct)
    {
        if (number <= 0)
        {
            throw new UploadException("invalid_args", "issue.update 需要有效的 issueNumber。");
        }

        var payload = new Dictionary<string, object?>();
        if (title is not null)
        {
            if (title.Trim().Length == 0) throw new UploadException("invalid_args", "Issue 标题不能为空。");
            payload["title"] = title.Trim();
        }

        if (body is not null) payload["body"] = body;
        if (state is not null)
        {
            var st = state.Trim().ToLowerInvariant();
            if (st is not ("open" or "closed")) throw new UploadException("invalid_args", "Issue 状态只能是 open 或 closed。");
            payload["state"] = st;
        }

        if (payload.Count == 0) throw new UploadException("invalid_args", "issue.update 没有提供要修改的字段。");
        using var doc = await SendJsonAsync(new HttpMethod("PATCH"), $"/repos/{E(owner)}/{E(repo)}/issues/{number}", token, payload, ct, HttpStatusCode.OK).ConfigureAwait(false);
        return ParseIssue(doc.RootElement);
    }

    public async Task<List<GitHubIssueComment>> ListIssueCommentsAsync(string token, string owner, string repo, int number, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/issues/{number}/comments?per_page=100", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
        var list = new List<GitHubIssueComment>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            list.Add(ParseComment(item));
        }

        return list;
    }

    public async Task<GitHubIssueComment> AddIssueCommentAsync(string token, string owner, string repo, int number, string body, CancellationToken ct)
    {
        if (number <= 0) throw new UploadException("invalid_args", "issue.comment 需要有效的 issueNumber。");
        if (string.IsNullOrWhiteSpace(body)) throw new UploadException("invalid_args", "评论内容 body 不能为空。");
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/issues/{number}/comments", token, new Dictionary<string, object?> { ["body"] = body }, ct, HttpStatusCode.Created).ConfigureAwait(false);
        return ParseComment(doc.RootElement);
    }

    public async Task<List<GitHubPullRequest>> ListPullRequestsAsync(string token, string owner, string repo, string state, int page, CancellationToken ct)
    {
        var st = state is "all" or "closed" or "open" ? state : "open";
        page = Math.Max(1, page);
        using var doc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/pulls?state={st}&per_page=30&page={page}&sort=updated", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
        var list = new List<GitHubPullRequest>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            list.Add(ParsePull(item));
        }

        return list;
    }

    public async Task<GitHubPullRequest> CreatePullRequestAsync(string token, string owner, string repo, string title, string head, string baseRef, string body, bool draft, CancellationToken ct)
    {
        title = (title ?? string.Empty).Trim();
        head = (head ?? string.Empty).Trim();
        baseRef = (baseRef ?? string.Empty).Trim();
        if (title.Length == 0) throw new UploadException("invalid_args", "pull.create 需要标题 title。");
        if (head.Length == 0) throw new UploadException("invalid_args", "pull.create 需要来源分支 head。");
        if (baseRef.Length == 0) throw new UploadException("invalid_args", "pull.create 需要目标分支 base。");
        var payload = new Dictionary<string, object?> { ["title"] = title, ["head"] = head, ["base"] = baseRef, ["body"] = body ?? string.Empty, ["draft"] = draft };
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/pulls", token, payload, ct, HttpStatusCode.Created).ConfigureAwait(false);
        return ParsePull(doc.RootElement);
    }

    public async Task<GitHubPullRequest> UpdatePullRequestAsync(string token, string owner, string repo, int number, string? title, string? body, string? state, CancellationToken ct)
    {
        if (number <= 0) throw new UploadException("invalid_args", "pull.update 需要有效的 pullNumber。");
        var payload = new Dictionary<string, object?>();
        if (title is not null)
        {
            if (title.Trim().Length == 0) throw new UploadException("invalid_args", "PR 标题不能为空。");
            payload["title"] = title.Trim();
        }

        if (body is not null) payload["body"] = body;
        if (state is not null)
        {
            var st = state.Trim().ToLowerInvariant();
            if (st is not ("open" or "closed")) throw new UploadException("invalid_args", "PR 状态只能是 open 或 closed。");
            payload["state"] = st;
        }

        if (payload.Count == 0) throw new UploadException("invalid_args", "pull.update 没有提供要修改的字段。");
        using var doc = await SendJsonAsync(new HttpMethod("PATCH"), $"/repos/{E(owner)}/{E(repo)}/pulls/{number}", token, payload, ct, HttpStatusCode.OK).ConfigureAwait(false);
        return ParsePull(doc.RootElement);
    }

    public async Task<GitHubMergeResult> MergePullRequestAsync(string token, string owner, string repo, int number, string? commitTitle, string? commitMessage, string method, CancellationToken ct)
    {
        if (number <= 0) throw new UploadException("invalid_args", "pull.merge 需要有效的 pullNumber。");
        method = string.IsNullOrWhiteSpace(method) ? "merge" : method.Trim().ToLowerInvariant();
        if (method is not ("merge" or "squash" or "rebase")) throw new UploadException("invalid_args", "mergeMethod 只能是 merge、squash 或 rebase。");
        var payload = new Dictionary<string, object?> { ["merge_method"] = method };
        if (!string.IsNullOrWhiteSpace(commitTitle)) payload["commit_title"] = commitTitle;
        if (!string.IsNullOrWhiteSpace(commitMessage)) payload["commit_message"] = commitMessage;
        using var doc = await SendJsonAsync(HttpMethod.Put, $"/repos/{E(owner)}/{E(repo)}/pulls/{number}/merge", token, payload, ct, HttpStatusCode.OK).ConfigureAwait(false);
        return doc.RootElement.Deserialize<GitHubMergeResult>(JsonOpts) ?? new GitHubMergeResult();
    }

    public async Task<List<GitHubPullFile>> ListPullRequestFilesAsync(string token, string owner, string repo, int number, CancellationToken ct)
    {
        var list = new List<GitHubPullFile>();
        for (var page = 1; page <= 10; page++)
        {
            using var doc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/pulls/{number}/files?per_page=100&page={page}", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
            var items = doc.RootElement.EnumerateArray().ToList();
            foreach (var f in items)
            {
                var cf = ParseCommitFile(f, null);
                list.Add(new GitHubPullFile { Filename = cf.Filename, Status = cf.Status, Additions = cf.Additions, Deletions = cf.Deletions, Changes = cf.Changes, Patch = cf.Patch, RawUrl = cf.RawUrl, BlobUrl = cf.BlobUrl });
            }

            if (items.Count < 100)
            {
                break;
            }
        }

        return list;
    }

    public async Task<List<GitHubWorkflowRun>> ListWorkflowRunsAsync(string token, string owner, string repo, int page, CancellationToken ct)
    {
        page = Math.Max(1, page);
        using var doc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/actions/runs?per_page=20&page={page}", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
        var list = new List<GitHubWorkflowRun>();
        if (doc.RootElement.TryGetProperty("workflow_runs", out var runs) && runs.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in runs.EnumerateArray())
            {
                var actor = r.TryGetProperty("actor", out var a) && a.ValueKind == JsonValueKind.Object ? Str(a, "login") : string.Empty;
                list.Add(new GitHubWorkflowRun
                {
                    Id = Long(r, "id"),
                    Name = Str(r, "name"),
                    DisplayTitle = Str(r, "display_title"),
                    RunNumber = Int(r, "run_number"),
                    Event = Str(r, "event"),
                    Status = Str(r, "status"),
                    Conclusion = StrOrNull(r, "conclusion"),
                    HtmlUrl = Str(r, "html_url"),
                    HeadBranch = Str(r, "head_branch"),
                    HeadSha = Str(r, "head_sha"),
                    ActorLogin = actor,
                    CreatedAt = Date(r, "created_at"),
                    UpdatedAt = Date(r, "updated_at"),
                });
            }
        }

        return list;
    }

    public async Task RerunWorkflowRunAsync(string token, string owner, string repo, long runId, CancellationToken ct)
    {
        await SendJsonAllowAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/actions/runs/{runId}/rerun", token, new Dictionary<string, object?>(), ct, HttpStatusCode.Created).ConfigureAwait(false);
    }

    public async Task CancelWorkflowRunAsync(string token, string owner, string repo, long runId, CancellationToken ct)
    {
        await SendJsonAllowAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/actions/runs/{runId}/cancel", token, new Dictionary<string, object?>(), ct, HttpStatusCode.Accepted).ConfigureAwait(false);
    }

    private static GitHubCommitInfo ParseCommitInfo(JsonElement item)
    {
        var info = new GitHubCommitInfo
        {
            Sha = Str(item, "sha"),
            HtmlUrl = Str(item, "html_url"),
        };
        if (item.TryGetProperty("commit", out var commit) && commit.ValueKind == JsonValueKind.Object)
        {
            info.Message = Str(commit, "message");
            if (commit.TryGetProperty("author", out var author) && author.ValueKind == JsonValueKind.Object)
            {
                info.AuthorName = Str(author, "name");
                info.AuthorEmail = Str(author, "email");
                info.AuthorDate = Date(author, "date");
            }
        }

        if (item.TryGetProperty("parents", out var parents) && parents.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in parents.EnumerateArray())
            {
                info.Parents.Add(new GitHubBranchCommit { Sha = Str(p, "sha") });
            }
        }

        return info;
    }

    private static GitHubCommitFile ParseCommitFile(JsonElement f, string? _)
    {
        return new GitHubCommitFile
        {
            Filename = Str(f, "filename"),
            Status = Str(f, "status"),
            Additions = Int(f, "additions"),
            Deletions = Int(f, "deletions"),
            Changes = Int(f, "changes"),
            Patch = StrOrNull(f, "patch"),
            RawUrl = StrOrNull(f, "raw_url"),
            BlobUrl = StrOrNull(f, "blob_url"),
        };
    }

    private static GitHubIssue ParseIssue(JsonElement item)
    {
        var issue = new GitHubIssue
        {
            Id = Long(item, "id"),
            Number = Int(item, "number"),
            Title = Str(item, "title"),
            Body = Str(item, "body"),
            State = Str(item, "state"),
            StateReason = StrOrNull(item, "state_reason"),
            HtmlUrl = Str(item, "html_url"),
            UserLogin = item.TryGetProperty("user", out var u) && u.ValueKind == JsonValueKind.Object ? Str(u, "login") : string.Empty,
            Comments = Int(item, "comments"),
            IsPullRequest = item.TryGetProperty("pull_request", out var pr) && pr.ValueKind == JsonValueKind.Object,
            CreatedAt = Date(item, "created_at"),
            UpdatedAt = Date(item, "updated_at"),
            ClosedAt = Date(item, "closed_at"),
        };
        if (item.TryGetProperty("labels", out var labels) && labels.ValueKind == JsonValueKind.Array)
        {
            foreach (var l in labels.EnumerateArray())
            {
                if (l.ValueKind == JsonValueKind.String)
                {
                    issue.Labels.Add(l.GetString() ?? string.Empty);
                }
                else if (l.ValueKind == JsonValueKind.Object)
                {
                    issue.Labels.Add(Str(l, "name"));
                }
            }
        }

        return issue;
    }

    private static GitHubIssueComment ParseComment(JsonElement item)
    {
        return new GitHubIssueComment
        {
            Id = Long(item, "id"),
            Body = Str(item, "body"),
            HtmlUrl = Str(item, "html_url"),
            UserLogin = item.TryGetProperty("user", out var u) && u.ValueKind == JsonValueKind.Object ? Str(u, "login") : string.Empty,
            CreatedAt = Date(item, "created_at"),
            UpdatedAt = Date(item, "updated_at"),
        };
    }

    private static GitHubPullRequest ParsePull(JsonElement item)
    {
        var pr = new GitHubPullRequest
        {
            Id = Long(item, "id"),
            Number = Int(item, "number"),
            Title = Str(item, "title"),
            Body = Str(item, "body"),
            State = Str(item, "state"),
            Draft = Bool(item, "draft"),
            Merged = Bool(item, "merged"),
            Mergeable = item.TryGetProperty("mergeable", out var m) && (m.ValueKind == JsonValueKind.True || m.ValueKind == JsonValueKind.False) ? m.GetBoolean() : null,
            MergedAt = Date(item, "merged_at"),
            HtmlUrl = Str(item, "html_url"),
            UserLogin = item.TryGetProperty("user", out var u) && u.ValueKind == JsonValueKind.Object ? Str(u, "login") : string.Empty,
            CreatedAt = Date(item, "created_at"),
            UpdatedAt = Date(item, "updated_at"),
            Comments = Int(item, "comments"),
            Commits = Int(item, "commits"),
            Additions = Int(item, "additions"),
            Deletions = Int(item, "deletions"),
            ChangedFiles = Int(item, "changed_files"),
        };
        if (item.TryGetProperty("head", out var head) && head.ValueKind == JsonValueKind.Object)
        {
            pr.HeadRef = Str(head, "ref");
            pr.HeadSha = Str(head, "sha");
        }

        if (item.TryGetProperty("base", out var b) && b.ValueKind == JsonValueKind.Object)
        {
            pr.BaseRef = Str(b, "ref");
            pr.BaseSha = Str(b, "sha");
        }

        return pr;
    }

    private static string Str(JsonElement e, string name)
    {
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v))
        {
            if (v.ValueKind == JsonValueKind.String) return v.GetString() ?? string.Empty;
            if (v.ValueKind == JsonValueKind.Number) return v.GetRawText();
        }

        return string.Empty;
    }

    private static string? StrOrNull(JsonElement e, string name)
    {
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
        {
            return v.GetString();
        }

        return null;
    }

    private static int Int(JsonElement e, string name)
    {
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n)) return n;
        return 0;
    }

    private static long Long(JsonElement e, string name)
    {
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n)) return n;
        return 0;
    }

    private static bool Bool(JsonElement e, string name)
    {
        return e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    }

    private static DateTimeOffset? Date(JsonElement e, string name)
    {
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d)) return d;
        return null;
    }
}
