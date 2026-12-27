using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using GithubUP.Core;

namespace GithubUP.Tests;

internal static class WorkbenchTests
{
    public static void Register(Action<string, Func<Task>> add)
    {
        add("GitHub 工作台 API：Star/Fork、Tag、提交历史/详情/比较、Issue、PR、Actions 请求与解析", WorkbenchHttpClient);
        add("回环 /v1/ops 全功能：仓库列表/Star/Fork、Tag、提交、Issue、PR、Actions 与文件/文件夹下载", WorkbenchLoopbackOps);
    }

    private static async Task WorkbenchHttpClient()
    {
        const string commitJson = "{\"sha\":\"abc123\",\"html_url\":\"https://github.com/tester/demo/commit/abc123\",\"commit\":{\"message\":\"提交说明\\n第二行\",\"author\":{\"name\":\"ManYi\",\"email\":\"womanyi2023@outlook.com\",\"date\":\"2026-12-27T10:00:00Z\"}},\"parents\":[{\"sha\":\"p1\"}],\"stats\":{\"additions\":2,\"deletions\":1,\"changes\":3},\"files\":[{\"filename\":\"README.md\",\"status\":\"modified\",\"additions\":2,\"deletions\":1,\"changes\":3,\"patch\":\"@@ -1 +1 @@\"}]}";
        const string issueJson = "{\"id\":1,\"number\":7,\"title\":\"Bug 标题\",\"body\":\"正文\",\"state\":\"open\",\"html_url\":\"https://github.com/tester/demo/issues/7\",\"user\":{\"login\":\"tester\"},\"labels\":[{\"name\":\"bug\"},\"help wanted\"],\"comments\":2,\"created_at\":\"2026-12-27T10:00:00Z\"}";
        const string pullJson = "{\"id\":2,\"number\":5,\"title\":\"功能 PR\",\"body\":\"PR 正文\",\"state\":\"open\",\"draft\":false,\"merged\":false,\"mergeable\":true,\"html_url\":\"https://github.com/tester/demo/pull/5\",\"user\":{\"login\":\"tester\"},\"head\":{\"ref\":\"feature/x\",\"sha\":\"h1\"},\"base\":{\"ref\":\"main\",\"sha\":\"b1\"},\"comments\":1,\"commits\":2,\"additions\":10,\"deletions\":3,\"changed_files\":2}";
        const string runJson = "{\"id\":99,\"name\":\"CI\",\"display_title\":\"修复构建\",\"run_number\":12,\"event\":\"push\",\"status\":\"completed\",\"conclusion\":\"success\",\"html_url\":\"https://github.com/tester/demo/actions/runs/99\",\"head_branch\":\"main\",\"head_sha\":\"abc123\",\"actor\":{\"login\":\"tester\"},\"created_at\":\"2026-12-27T10:00:00Z\"}";
        var handler = new FakeHttpHandler();
        string? lastBody = null;
        handler.Responder = (req, body) =>
        {
            lastBody = body;
            var method = req.Method.Method;
            var path = req.RequestUri!.AbsolutePath;
            var query = req.RequestUri.Query;
            if (path.StartsWith("/user/starred/", StringComparison.Ordinal)) return new HttpResponseMessage(method == "GET" ? HttpStatusCode.NoContent : HttpStatusCode.NoContent);
            if (method == "POST" && path == "/repos/tester/demo/forks") return FakeHttpHandler.Json(HttpStatusCode.Accepted, "{\"id\":3,\"name\":\"demo\",\"full_name\":\"tester/demo-fork\",\"fork\":true,\"html_url\":\"https://github.com/tester/demo-fork\"}");
            if (method == "GET" && path == "/repos/tester/demo/tags") return FakeHttpHandler.Json(HttpStatusCode.OK, "[{\"name\":\"v1.0.0\",\"commit\":{\"sha\":\"abc123\"}}]");
            if (method == "POST" && path == "/repos/tester/demo/git/refs") return FakeHttpHandler.Json(HttpStatusCode.Created, "{\"ref\":\"refs/tags/v2.0.0\",\"object\":{\"sha\":\"abc123\"}}");
            if (method == "DELETE" && path == "/repos/tester/demo/git/refs/tags/v1.0.0") return new HttpResponseMessage(HttpStatusCode.NoContent);
            if (method == "GET" && path == "/repos/tester/demo/commits/abc123") return FakeHttpHandler.Json(HttpStatusCode.OK, commitJson);
            if (method == "GET" && path == "/repos/tester/demo/commits") return FakeHttpHandler.Json(HttpStatusCode.OK, "[" + commitJson + "]");
            if (method == "GET" && path == "/repos/tester/demo/compare/main...dev") return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"status\":\"ahead\",\"ahead_by\":1,\"behind_by\":0,\"total_commits\":1,\"html_url\":\"https://github.com/tester/demo/compare/main...dev\",\"commits\":[" + commitJson + "],\"files\":[{\"filename\":\"README.md\",\"status\":\"modified\",\"additions\":2,\"deletions\":1,\"changes\":3,\"patch\":\"@@\"}]}");
            if (method == "GET" && path == "/repos/tester/demo/issues") return FakeHttpHandler.Json(HttpStatusCode.OK, "[" + issueJson + ",{\"id\":9,\"number\":8,\"title\":\"PR 混入\",\"state\":\"open\",\"pull_request\":{\"url\":\"x\"}}]");
            if (method == "POST" && path == "/repos/tester/demo/issues") return FakeHttpHandler.Json(HttpStatusCode.Created, issueJson);
            if (method == "PATCH" && path == "/repos/tester/demo/issues/7") return FakeHttpHandler.Json(HttpStatusCode.OK, issueJson.Replace("\"state\":\"open\"", "\"state\":\"closed\""));
            if (method == "GET" && path == "/repos/tester/demo/issues/7/comments") return FakeHttpHandler.Json(HttpStatusCode.OK, "[{\"id\":11,\"body\":\"旧评论\",\"user\":{\"login\":\"tester\"},\"html_url\":\"u\"}]");
            if (method == "POST" && path == "/repos/tester/demo/issues/7/comments") return FakeHttpHandler.Json(HttpStatusCode.Created, "{\"id\":12,\"body\":\"新评论\",\"user\":{\"login\":\"tester\"},\"html_url\":\"u2\"}");
            if (method == "GET" && path == "/repos/tester/demo/pulls") return FakeHttpHandler.Json(HttpStatusCode.OK, "[" + pullJson + "]");
            if (method == "POST" && path == "/repos/tester/demo/pulls") return FakeHttpHandler.Json(HttpStatusCode.Created, pullJson);
            if (method == "PATCH" && path == "/repos/tester/demo/pulls/5") return FakeHttpHandler.Json(HttpStatusCode.OK, pullJson.Replace("\"state\":\"open\"", "\"state\":\"closed\""));
            if (method == "PUT" && path == "/repos/tester/demo/pulls/5/merge") return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"sha\":\"merge99\",\"merged\":true,\"message\":\"Pull Request successfully merged\"}");
            if (method == "GET" && path == "/repos/tester/demo/pulls/5/files") return FakeHttpHandler.Json(HttpStatusCode.OK, "[{\"filename\":\"README.md\",\"status\":\"modified\",\"additions\":2,\"deletions\":1,\"changes\":3,\"patch\":\"@@\"}]");
            if (method == "GET" && path == "/repos/tester/demo/actions/runs") return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"total_count\":1,\"workflow_runs\":[" + runJson + "]}");
            if (method == "POST" && path == "/repos/tester/demo/actions/runs/99/rerun") return new HttpResponseMessage(HttpStatusCode.Created);
            if (method == "POST" && path == "/repos/tester/demo/actions/runs/99/cancel") return new HttpResponseMessage(HttpStatusCode.Accepted);
            return FakeHttpHandler.Json(HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}");
        };
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var client = new GitHubClient(http, "https://api.github.com", "https://uploads.github.com", "GithubUP.Tests/0.8.0");
        var token = "ghp_WorkbenchUnitToken1234567890abcdefgh";

        // Star / Fork
        Check.True(await client.IsStarredAsync(token, "tester", "demo", CancellationToken.None), "GET 204 → 已 Star");
        await client.SetStarredAsync(token, "tester", "demo", true, CancellationToken.None);
        await client.SetStarredAsync(token, "tester", "demo", false, CancellationToken.None);
        Check.True(handler.Requests.Any(r => r.Method == "PUT" && r.Url.EndsWith("/user/starred/tester/demo")), "Star 使用 PUT");
        Check.True(handler.Requests.Any(r => r.Method == "DELETE" && r.Url.EndsWith("/user/starred/tester/demo")), "取消 Star 使用 DELETE");
        var fork = await client.ForkRepoAsync(token, "tester", "demo", CancellationToken.None);
        Check.True(fork.Fork && fork.FullName == "tester/demo-fork", "Fork 响应解析");

        var listTags = await client.ListTagsAsync(token, "tester", "demo", CancellationToken.None);
        Check.True(listTags.Count == 1 && listTags[0].Name == "v1.0.0" && listTags[0].Sha == "abc123", "Tag 列表解析");
        var createdTag = await client.CreateTagAsync(token, "tester", "demo", "v2.0.0", "abc123", CancellationToken.None);
        Check.Equal("v2.0.0", createdTag.Name, "创建轻量 Tag 名称");
        Check.Contains("\"ref\":\"refs/tags/v2.0.0\"", lastBody ?? "", "Tag 引用前缀");
        await client.DeleteTagAsync(token, "tester", "demo", "v1.0.0", CancellationToken.None);
        Check.True(handler.Requests.Any(r => r.Method == "DELETE" && r.Url.EndsWith("/git/refs/tags/v1.0.0")), "删除 Tag 路径");

        var commits = await client.ListCommitsAsync(token, "tester", "demo", "main", "docs", 10, 2, CancellationToken.None);
        Check.True(commits.Count == 1 && commits[0].Sha == "abc123" && commits[0].AuthorName == "ManYi" && commits[0].Message.StartsWith("提交说明"), "提交列表解析作者、说明、父提交");
        var commitReq = handler.Requests.Single(r => r.Url.Contains("/commits?"));
        Check.Contains("sha=main", commitReq.Url, "提交列表按起始引用");
        Check.Contains("path=docs", commitReq.Url, "提交列表按路径过滤");
        Check.Contains("per_page=10", commitReq.Url, "提交列表分页大小");
        var detail = await client.GetCommitAsync(token, "tester", "demo", "abc123", CancellationToken.None);
        Check.True(detail.Files.Count == 1 && detail.Files[0].Filename == "README.md" && detail.Stats?.Additions == 2, "提交详情与文件补丁");
        var compare = await client.CompareCommitsAsync(token, "tester", "demo", "main", "dev", CancellationToken.None);
        Check.True(compare.Status == "ahead" && compare.AheadBy == 1 && compare.Commits.Count == 1 && compare.Files.Count == 1, "比较结果解析");

        var issues = await client.ListIssuesAsync(token, "tester", "demo", "open", 1, CancellationToken.None);
        Check.True(issues.Count == 2 && issues[0].Labels.SequenceEqual(new[] { "bug", "help wanted" }) && issues[0].Comments == 2, "Issue 列表/标签解析");
        Check.True(issues[1].IsPullRequest && issues[0].UserLogin == "tester", "识别混入的 PR");
        var createdIssue = await client.CreateIssueAsync(token, "tester", "demo", "Bug 标题", "正文", CancellationToken.None);
        Check.Equal(7, createdIssue.Number, "创建 Issue 编号");
        using (var issueReq = JsonDocument.Parse(lastBody ?? "{}"))
        {
            Check.Equal("Bug 标题", issueReq.RootElement.GetProperty("title").GetString(), "创建 Issue 请求体标题");
            Check.Equal("正文", issueReq.RootElement.GetProperty("body").GetString(), "创建 Issue 请求体正文");
        }
        var updatedIssue = await client.UpdateIssueAsync(token, "tester", "demo", 7, null, null, "closed", CancellationToken.None);
        Check.Equal("closed", updatedIssue.State, "关闭 Issue 状态");
        Check.Contains("\"state\":\"closed\"", lastBody ?? "", "更新 Issue 请求体只含 state");
        var comments = await client.ListIssueCommentsAsync(token, "tester", "demo", 7, CancellationToken.None);
        Check.Equal("旧评论", comments.Single().Body, "Issue 评论列表");
        var newComment = await client.AddIssueCommentAsync(token, "tester", "demo", 7, "新评论", CancellationToken.None);
        Check.True(newComment.Id == 12 && newComment.Body == "新评论", "新增 Issue 评论");

        var pulls = await client.ListPullRequestsAsync(token, "tester", "demo", "open", 1, CancellationToken.None);
        Check.True(pulls.Single().HeadRef == "feature/x" && pulls.Single().BaseRef == "main" && pulls.Single().Commits == 2, "PR 列表解析来源/目标分支");
        var createdPr = await client.CreatePullRequestAsync(token, "tester", "demo", "功能 PR", "feature/x", "main", "PR 正文", true, CancellationToken.None);
        Check.Equal(5, createdPr.Number, "创建 PR 编号");
        Check.Contains("\"head\":\"feature/x\"", lastBody ?? "", "创建 PR 来源分支");
        Check.Contains("\"base\":\"main\"", lastBody ?? "", "创建 PR 目标分支");
        var closedPr = await client.UpdatePullRequestAsync(token, "tester", "demo", 5, null, null, "closed", CancellationToken.None);
        Check.Equal("closed", closedPr.State, "关闭 PR");
        var merge = await client.MergePullRequestAsync(token, "tester", "demo", 5, "合并标题", "合并说明", "squash", CancellationToken.None);
        Check.True(merge.Merged && merge.Sha == "merge99", "合并 PR 结果");
        Check.Contains("\"merge_method\":\"squash\"", lastBody ?? "", "合并方式 squash");
        var prFiles = await client.ListPullRequestFilesAsync(token, "tester", "demo", 5, CancellationToken.None);
        Check.True(prFiles.Single().Filename == "README.md" && prFiles.Single().Additions == 2, "PR 文件列表");

        var runs = await client.ListWorkflowRunsAsync(token, "tester", "demo", 1, CancellationToken.None);
        Check.True(runs.Single().Id == 99 && runs.Single().Name == "CI" && runs.Single().Conclusion == "success" && runs.Single().ActorLogin == "tester", "Actions 运行记录解析");
        await client.RerunWorkflowRunAsync(token, "tester", "demo", 99, CancellationToken.None);
        await client.CancelWorkflowRunAsync(token, "tester", "demo", 99, CancellationToken.None);
        Check.True(handler.Requests.Any(r => r.Method == "POST" && r.Url.EndsWith("/actions/runs/99/rerun")), "重跑 Actions 路径");
        Check.True(handler.Requests.Any(r => r.Method == "POST" && r.Url.EndsWith("/actions/runs/99/cancel")), "取消 Actions 路径");
        await Check.ThrowsAsync(() => client.DeleteTagAsync(token, "tester", "demo", "bad..tag", CancellationToken.None), "invalid_args", "非法 Tag 名被拒绝");
    }

    private static async Task WorkbenchLoopbackOps()
    {
        var root = Path.Combine(Program.TempRoot, "workbench-loopback");
        Program.DeleteDirHard(root);
        var data = Path.Combine(root, "data");
        Directory.CreateDirectory(data);
        Environment.SetEnvironmentVariable("GITHUBUP_DATA_DIR", data);
        var accounts = new AccountService(Path.Combine(root, "accounts.bin"));
        accounts.Add("测试账号", "ghp_WorkbenchLoopbackToken1234567890abcdef", "tester");
        var settings = new SettingsService(Path.Combine(root, "settings.json"));
        settings.Current.WorkDir = Path.Combine(data, "work");
        settings.Save(settings.Current);
        var history = new HistoryService(Path.Combine(root, "history.json"));
        var log = new LogService(null, Path.Combine(data, "logs"));
        var api = new FakeRepositoryApi();
        api.AddRepo("tester", "demo");
        api.AddRepo("tester", "secret", isPrivate: true).Fork = true;
        var org = api.AddRepo("acme", "tools");
        org.Owner = new GitHubOwner { Login = "acme", Type = "Organization" };
        api.Tags.Add(new GitHubTag { Name = "v1.0.0", Commit = new GitHubBranchCommit { Sha = "abc123" } });
        api.WorkbenchCommits.Add(new GitHubCommitInfo { Sha = "abc123", Message = "初始提交", AuthorName = "ManYi" });
        api.WorkbenchCommitFiles.Add(new GitHubCommitFile { Filename = "README.md", Status = "modified", Additions = 2, Changes = 2, Patch = "@@" });
        api.NextCompare = new GitHubCompareResult { Status = "ahead", AheadBy = 1, TotalCommits = 1, Commits = api.WorkbenchCommits.ToList() };
        api.Issues.Add(new GitHubIssue { Id = 1, Number = 3, Title = "已有 Issue", Body = "旧正文", State = "open" });
        api.PullRequests.Add(new GitHubPullRequest { Id = 2, Number = 4, Title = "已有 PR", HeadRef = "feature/x", BaseRef = "main", State = "open" });
        api.PullFiles.Add(new GitHubPullFile { Filename = "README.md", Status = "modified", Additions = 2, Changes = 2 });
        api.WorkflowRuns.Add(new GitHubWorkflowRun { Id = 77, Name = "CI", Status = "completed", Conclusion = "success" });
        api.AddFile("tester", "demo", "main", "docs/hello.txt", "hello workbench");
        var repo = new RepositoryService(accounts, settings, _ => api);
        var admin = new GitHubAdminService(accounts, settings, _ => api);
        var workbench = new GitHubWorkbenchService(accounts, settings, _ => api);
        using var tasks = new TaskManager(accounts, settings, history, log, new GitRunner(), _ => new FakeGitHubApi());
        await using var server = new LoopbackServer(tasks, accounts, log, settings, "workbench-secret-0123456789abcdef", null, repo, admin, workbench);
        var port = await server.StartAsync(49010 + Random.Shared.Next(0, 80));
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

        async Task<JsonElement> Op(object body)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/v1/ops") { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
            request.Headers.Add("X-GithubUP-Secret", "workbench-secret-0123456789abcdef");
            var response = await http.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            Check.Equal(HttpStatusCode.OK, response.StatusCode, "回环操作应成功：" + text);
            using var doc = JsonDocument.Parse(text);
            Check.True(doc.RootElement.GetProperty("ok").GetBoolean(), "ok=true：" + text);
            return doc.RootElement.Clone();
        }

        {
            var doc = await Op(new { action = "repo.list" });
            Check.Equal(3, doc.GetProperty("count").GetInt32(), "repo.list 无需 owner/repo 即返回账号可访问的全部仓库");
        }
        { var doc = await Op(new { action = "repo.list", repoType = "private" });
            Check.True(doc.GetProperty("repositories").EnumerateArray().Any(r => r.GetProperty("fullName").GetString() == "tester/secret" && r.GetProperty("fork").GetBoolean()), "repo.list 按类型 private 筛选并返回 fork 标记");
        }
        { var doc = await Op(new { action = "repo.list", repoType = "org" });
            Check.True(doc.GetProperty("repositories").EnumerateArray().Any(r => r.GetProperty("fullName").GetString() == "acme/tools" && r.GetProperty("ownerType").GetString() == "Organization"), "repo.list 组织仓库筛选");
        }
        { var doc = await Op(new { action = "repo.star", owner = "tester", repo = "demo" }); Check.True(doc.GetProperty("starred").GetBoolean() && api.IsStarred, "repo.star"); }
        { var doc = await Op(new { action = "repo.starred", owner = "tester", repo = "demo" }); Check.True(doc.GetProperty("starred").GetBoolean(), "repo.starred"); }
        { var doc = await Op(new { action = "repo.unstar", owner = "tester", repo = "demo" }); Check.True(!doc.GetProperty("starred").GetBoolean() && !api.IsStarred, "repo.unstar"); }
        { var doc = await Op(new { action = "repo.fork", owner = "tester", repo = "demo" }); Check.True(doc.GetProperty("repository").GetProperty("fork").GetBoolean(), "repo.fork"); }

        { var doc = await Op(new { action = "branch.list", owner = "tester", repo = "demo" }); Check.True(doc.GetProperty("branches").GetArrayLength() >= 1, "branch.list"); }
        { var doc = await Op(new { action = "tag.list", owner = "tester", repo = "demo" }); Check.Equal(1, doc.GetProperty("tags").GetArrayLength(), "tag.list"); }
        { var doc = await Op(new { action = "tag.create", owner = "tester", repo = "demo", tag = "v2.0.0", @from = "main" }); Check.Equal("v2.0.0", doc.GetProperty("tagInfo").GetProperty("name").GetString(), "tag.create"); }
        { var doc = await Op(new { action = "tag.delete", owner = "tester", repo = "demo", tag = "v2.0.0", confirm = true }); Check.Equal("tag:v2.0.0", doc.GetProperty("deleted").GetString(), "tag.delete"); }

        { var doc = await Op(new { action = "commit.list", owner = "tester", repo = "demo", branch = "main" }); Check.Equal("abc123", doc.GetProperty("commits")[0].GetProperty("sha").GetString(), "commit.list"); }
        { var doc = await Op(new { action = "commit.get", owner = "tester", repo = "demo", sha = "abc123" }); Check.Equal("README.md", doc.GetProperty("files")[0].GetProperty("filename").GetString(), "commit.get"); }
        { var doc = await Op(new { action = "commit.compare", owner = "tester", repo = "demo", @base = "main", head = "feature/x" }); Check.Equal(1, doc.GetProperty("aheadBy").GetInt32(), "commit.compare"); }

        { var doc = await Op(new { action = "issue.list", owner = "tester", repo = "demo", state = "all" }); Check.Equal(1, doc.GetProperty("issues").GetArrayLength(), "issue.list 过滤 PR 后返回 Issue"); }
        { var doc = await Op(new { action = "issue.create", owner = "tester", repo = "demo", title = "新 Issue", body = "内容" }); Check.Equal("open", doc.GetProperty("issue").GetProperty("state").GetString(), "issue.create"); }
        { var doc = await Op(new { action = "issue.update", owner = "tester", repo = "demo", issueNumber = 3, state = "closed", title = "已关闭", body = "新正文" }); Check.Equal("closed", doc.GetProperty("issue").GetProperty("state").GetString(), "issue.update 关闭并改标题正文"); }
        { var doc = await Op(new { action = "issue.comment", owner = "tester", repo = "demo", issueNumber = 3, body = "评论内容" }); Check.Equal("评论内容", doc.GetProperty("comment").GetProperty("body").GetString(), "issue.comment"); }
        { var doc = await Op(new { action = "issue.comments", owner = "tester", repo = "demo", issueNumber = 3 }); Check.Equal(1, doc.GetProperty("comments").GetArrayLength(), "issue.comments"); }
        { var doc = await Op(new { action = "label.create", owner = "tester", repo = "demo", name = "bug", color = "ff0000", description = "缺陷" }); Check.Equal("bug", doc.GetProperty("label").GetProperty("name").GetString(), "label.create 新建仓库标签"); }
        { var doc = await Op(new { action = "label.list", owner = "tester", repo = "demo" }); Check.Equal(1, doc.GetProperty("labels").GetArrayLength(), "label.list 列出仓库标签"); }
        { var doc = await Op(new { action = "issue.add_labels", owner = "tester", repo = "demo", issueNumber = 3, labels = new[] { "bug" } }); Check.True(doc.GetProperty("names").EnumerateArray().Any(x => x.GetString() == "bug") && api.Issues.Single(i => i.Number == 3).Labels.Contains("bug"), "issue.add_labels 给 Issue 添加标签"); }
        { var doc = await Op(new { action = "issue.labels", owner = "tester", repo = "demo", issueNumber = 3 }); Check.Equal(1, doc.GetProperty("labels").GetArrayLength(), "issue.labels 读取 Issue 标签"); }
        { var doc = await Op(new { action = "issue.remove_label", owner = "tester", repo = "demo", issueNumber = 3, label = "bug" }); Check.Equal(0, doc.GetProperty("names").GetArrayLength(), "issue.remove_label 移除 Issue 标签"); }
        { var doc = await Op(new { action = "label.update", owner = "tester", repo = "demo", name = "bug", title = "defect", color = "00ff00", description = "新说明" }); Check.True(doc.GetProperty("label").GetProperty("name").GetString() == "defect" && doc.GetProperty("label").GetProperty("color").GetString() == "00ff00", "label.update 修改标签名/颜色/说明"); }
        { var doc = await Op(new { action = "label.delete", owner = "tester", repo = "demo", name = "defect", confirm = true }); Check.Equal("label:defect", doc.GetProperty("deleted").GetString(), "label.delete 删除标签"); }

        { var doc = await Op(new { action = "pull.create", owner = "tester", repo = "demo", title = "新 PR", head = "feature/y", @base = "main", body = "PR 正文", draft = true }); Check.Equal("feature/y", doc.GetProperty("pull").GetProperty("headRef").GetString(), "pull.create"); }
        { var doc = await Op(new { action = "pull.update", owner = "tester", repo = "demo", pullNumber = 4, state = "closed", title = "改标题", body = "改正文" }); Check.Equal("closed", doc.GetProperty("pull").GetProperty("state").GetString(), "pull.update"); }
        { var doc = await Op(new { action = "pull.files", owner = "tester", repo = "demo", pullNumber = 4 }); Check.Equal("README.md", doc.GetProperty("files")[0].GetProperty("filename").GetString(), "pull.files"); }
        { var doc = await Op(new { action = "pull.merge", owner = "tester", repo = "demo", pullNumber = 4, mergeMethod = "squash", commitTitle = "合并", commitMessage = "说明" }); Check.True(doc.GetProperty("merge").GetProperty("merged").GetBoolean() && api.Calls.Contains("MergePull:4:squash"), "pull.merge 传递 squash 并合并"); }
        { var doc = await Op(new { action = "pull.list", owner = "tester", repo = "demo", state = "all" }); Check.True(doc.GetProperty("pulls").GetArrayLength() >= 4 - 3 + 1, "pull.list"); }

        { var doc = await Op(new { action = "action.list", owner = "tester", repo = "demo" }); Check.Equal(77L, doc.GetProperty("runs")[0].GetProperty("id").GetInt64(), "action.list"); }
        { var doc = await Op(new { action = "action.rerun", owner = "tester", repo = "demo", runId = 77 }); Check.True(doc.GetProperty("rerun").GetBoolean() && api.Calls.Contains("Rerun:77"), "action.rerun"); }
        { var doc = await Op(new { action = "action.cancel", owner = "tester", repo = "demo", runId = 77 }); Check.True(doc.GetProperty("cancelled").GetBoolean() && api.Calls.Contains("CancelRun:77"), "action.cancel"); }

        var fileDest = Path.Combine(root, "single", "hello.txt");
        { var doc = await Op(new { action = "file.download", owner = "tester", repo = "demo", path = "docs/hello.txt", destination = fileDest });
            Check.Equal("hello workbench", await File.ReadAllTextAsync(fileDest), "file.download 保存真实文件内容");
            Check.Equal("hello workbench".Length, doc.GetProperty("bytes").GetInt32(), "file.download 返回字节数");
        }
        var folderDest = Path.Combine(root, "folder", "docs");
        {
            var doc = await Op(new { action = "repo.download", owner = "tester", repo = "demo", path = "docs", destination = folderDest });
            Check.Equal("hello workbench", await File.ReadAllTextAsync(Path.Combine(folderDest, "hello.txt")), "repo.download 直接保存为真实文件夹（不压缩）");
            Check.Equal(1, doc.GetProperty("files").GetInt32(), "repo.download 文件计数");
            Check.True(!Directory.EnumerateFiles(Path.Combine(root, "folder"), "*.zip", SearchOption.AllDirectories).Any() && !Directory.EnumerateFiles(Path.Combine(root, "folder"), "*.7z", SearchOption.AllDirectories).Any(), "下载没有生成压缩包");
        }
    }
}
