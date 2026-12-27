using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GithubUP.Core;

public sealed class LoopbackTaskDto
{
    public string? Mode { get; set; }
    public List<string>? Paths { get; set; }
    public string? Owner { get; set; }
    public string? Repo { get; set; }
    public string? Branch { get; set; }
    public string? Tag { get; set; }
    public string? Message { get; set; }
    public string? Visibility { get; set; }
    public string? AccountId { get; set; }

    public TaskRequest ToRequest()
    {
        if (!ModeNames.TryParse(Mode, out var parsed))
        {
            throw new UploadException("invalid_args", "mode 必须是 quick、sync 或 release。");
        }

        var visibility = RepoVisibility.Public;
        var v = (Visibility ?? string.Empty).Trim().ToLowerInvariant();
        if (v is "private" or "true")
        {
            visibility = RepoVisibility.Private;
        }
        else if (v is not ("" or "public" or "false"))
        {
            throw new UploadException("invalid_args", "visibility 只能是 public 或 private；省略时为公开。");
        }

        return new TaskRequest
        {
            Mode = parsed,
            Paths = Paths?.ToList() ?? new List<string>(),
            Owner = (Owner ?? string.Empty).Trim(),
            Repo = (Repo ?? string.Empty).Trim(),
            Branch = (Branch ?? string.Empty).Trim(),
            Tag = (Tag ?? string.Empty).Trim(),
            Message = string.IsNullOrWhiteSpace(Message) ? AppPaths.DefaultCommitMessage : Message.Trim(),
            Visibility = visibility,
            // 代理调用绝不带 AllowSensitive；同名附件自动改名，不悄悄覆盖。
            AllowSensitive = false,
            AssetConflict = AssetConflictPolicy.Rename,
            AccountId = string.IsNullOrWhiteSpace(AccountId) ? null : AccountId.Trim(),
        };
    }
}

/// <summary>/v1/ops 的请求体：仓库、文件、分支与 Release 管理（DSH 插件与脚本使用）。</summary>
public sealed class GitOperationRequest
{
    public string? Action { get; set; }
    public string? AccountId { get; set; }
    public string? Owner { get; set; }
    public string? Repo { get; set; }
    public string? Branch { get; set; }
    public string? From { get; set; }
    public string? Path { get; set; }
    public List<string>? Paths { get; set; }
    public string? Content { get; set; }
    public string? Sha { get; set; }
    public string? Message { get; set; }
    public string? Tag { get; set; }
    public string? Name { get; set; }
    public string? Body { get; set; }
    public string? Description { get; set; }
    public string? Homepage { get; set; }
    public string? Visibility { get; set; }
    public long? ReleaseId { get; set; }
    public long? AssetId { get; set; }
    public bool? Draft { get; set; }
    public bool? Prerelease { get; set; }
    public bool? Archived { get; set; }
    public bool? Confirm { get; set; }
    public string? Destination { get; set; }
    public string? State { get; set; }
    public string? Title { get; set; }
    public string? Head { get; set; }
    public string? BaseRef { get; set; }
    public string? Base { get; set; }
    public string? MergeMethod { get; set; }
    public string? CommitTitle { get; set; }
    public string? CommitMessage { get; set; }
    public int? IssueNumber { get; set; }
    public int? PullNumber { get; set; }
    public long? RunId { get; set; }
    public string? RepoType { get; set; }
    public string? Filter { get; set; }
    public string? Color { get; set; }
    public string? DueOn { get; set; }
    public int? MilestoneNumber { get; set; }
    public long? HookId { get; set; }
    public string? HookUrl { get; set; }
    public List<string>? Events { get; set; }
    public string? ContentType { get; set; }
    public string? Secret { get; set; }
    public bool? Active { get; set; }
    public string? Username { get; set; }
    public string? Permission { get; set; }
    public List<string>? Topics { get; set; }
    public string? Org { get; set; }
    public string? TeamSlug { get; set; }
    public string? Privacy { get; set; }
    public List<string>? Labels { get; set; }
    public string? Label { get; set; }
}

/// <summary>
/// 供 DSH 扩展调用的本机回环 HTTP 服务：只监听 127.0.0.1，除 /health 外都要配对口令。
/// 自己解析最小 HTTP/1.1，不依赖 HTTP.sys 的 URL ACL，非管理员也能监听。
/// </summary>
public sealed class LoopbackServer : IAsyncDisposable
{
    private readonly TaskManager _tasks;
    private readonly AccountService _accounts;
    private readonly LogService _log;
    private readonly SettingsService _settings;
    private readonly TaskRunOptions? _taskOptions;
    private readonly RepositoryService _repositories;
    private readonly GitHubAdminService _admin;
    private readonly GitHubWorkbenchService _workbench;
    private string _secret;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;

    public LoopbackServer(TaskManager tasks, AccountService accounts, LogService log, SettingsService settings, string secret, TaskRunOptions? taskOptions = null, RepositoryService? repositories = null, GitHubAdminService? admin = null, GitHubWorkbenchService? workbench = null)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new ArgumentException("配对口令不能为空。", nameof(secret));
        }

        _tasks = tasks;
        _accounts = accounts;
        _log = log;
        _settings = settings;
        _secret = secret;
        _taskOptions = taskOptions;
        _repositories = repositories ?? new RepositoryService(accounts, settings);
        _admin = admin ?? new GitHubAdminService(accounts, settings);
        _workbench = workbench ?? new GitHubWorkbenchService(accounts, settings);
    }

    public int Port { get; private set; }
    public string Secret => _secret;
    public bool IsRunning => _listener is not null;

    public void UpdateSecret(string secret)
    {
        if (!string.IsNullOrWhiteSpace(secret))
        {
            _secret = secret;
        }
    }

    public async Task<int> StartAsync(int preferredPort = AppPaths.DefaultLoopbackPort, CancellationToken ct = default)
    {
        if (_listener is not null)
        {
            return Port;
        }

        TcpListener? listener = null;
        for (var offset = 0; offset <= 20; offset++)
        {
            var candidate = preferredPort + offset;
            var probe = new TcpListener(IPAddress.Loopback, candidate);
            try
            {
                probe.Start();
                listener = probe;
                Port = candidate;
                break;
            }
            catch (SocketException)
            {
                try
                {
                    probe.Stop();
                }
                catch
                {
                }
            }
        }

        if (listener is null)
        {
            throw new UploadException("port", $"本机回环端口 {preferredPort}–{preferredPort + 20} 都被占用，无法启动插件服务。");
        }

        _listener = listener;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _acceptLoop = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
        AppPaths.EnsureDataDirs();
        JsonStore.Save(AppPaths.ServerStateFile, new
        {
            name = AppPaths.AppName,
            version = AppPaths.Version,
            host = "127.0.0.1",
            port = Port,
            pid = Environment.ProcessId,
            startedAt = DateTimeOffset.Now,
        });
        _log.Info($"本机回环已开始监听 127.0.0.1:{Port}");
        await Task.CompletedTask.ConfigureAwait(false);
        return Port;
    }

    public async Task StopAsync()
    {
        var listener = _listener;
        _listener = null;
        try
        {
            _cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            listener?.Stop();
        }
        catch
        {
        }

        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.ConfigureAwait(false);
            }
            catch
            {
            }
        }

        _cts?.Dispose();
        _cts = null;
        _acceptLoop = null;
        try
        {
            if (File.Exists(AppPaths.ServerStateFile))
            {
                File.Delete(AppPaths.ServerStateFile);
            }
        }
        catch
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                continue;
            }

            _ = Task.Run(() => HandleClientAsync(client, ct));
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken serverCt)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(serverCt);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                var stream = client.GetStream();
                var request = await ReadRequestAsync(stream, timeout.Token).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var response = await DispatchAsync(request, serverCt).ConfigureAwait(false);
                await WriteResponseAsync(stream, response.Status, response.Body, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            catch (Exception ex)
            {
                _log.Error("回环请求处理异常：" + ex.Message);
            }
        }
    }

    private async Task<(int Status, string Body)> DispatchAsync(HttpRequest request, CancellationToken ct)
    {
        var path = request.Path;
        if (request.Method == "GET" && path == "/health")
        {
            return (200, Json(new { ok = true, name = AppPaths.AppName, version = AppPaths.Version }));
        }

        if (!request.Headers.TryGetValue("x-githubup-secret", out var supplied) || !FixedEquals(supplied, _secret))
        {
            return (401, Error("unauthorized", "未授权：缺少或错误的本机配对口令。"));
        }

        try
        {
            if (request.Method == "GET" && path == "/v1/accounts")
            {
                var list = _accounts.Accounts.Select(a => new { id = a.Id, displayName = a.DisplayName, login = a.Login, isDefault = a.IsDefault }).ToList();
                return (200, Json(new { ok = true, accounts = list }));
            }

            if (request.Method == "POST" && path == "/v1/plan")
            {
                var dto = Deserialize<LoopbackTaskDto>(request.Body);
                var task = dto.ToRequest();
                return (200, Json(BuildPlanResponse(task)));
            }

            if (request.Method == "POST" && path == "/v1/tasks")
            {
                var dto = Deserialize<LoopbackTaskDto>(request.Body);
                var task = dto.ToRequest();
                var snapshot = await _tasks.StartAsync(task, _taskOptions).ConfigureAwait(false);
                _log.Info($"回环接口已创建任务 {snapshot.Id}：{ModeNames.ToApi(task.Mode)} → {task.Owner}/{task.Repo}");
                return (202, Json(new { ok = true, taskId = snapshot.Id, status = StatusText(snapshot.Status) }));
            }

            if (request.Method == "POST" && path == "/v1/ops")
            {
                var op = Deserialize<GitOperationRequest>(request.Body);
                var result = await DispatchOperationAsync(op, ct).ConfigureAwait(false);
                _log.Info($"回环接口执行操作：{op.Action}");
                return (200, Json(result));
            }

            if (path.StartsWith("/v1/tasks/", StringComparison.Ordinal))
            {
                var rest = path["/v1/tasks/".Length..];
                var parts = rest.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 1)
                {
                    var id = Uri.UnescapeDataString(parts[0]);
                    if (request.Method == "GET" && parts.Length == 1)
                    {
                        var snapshot = _tasks.Get(id);
                        if (snapshot is null)
                        {
                            return (404, Error("not_found", "找不到这个任务。"));
                        }

                        return (200, Json(TaskResponse(snapshot)));
                    }

                    if (request.Method == "POST" && parts.Length == 2 && parts[1] == "cancel")
                    {
                        if (_tasks.Get(id) is null)
                        {
                            return (404, Error("not_found", "找不到这个任务。"));
                        }

                        if (_tasks.Cancel(id))
                        {
                            return (202, Json(new { ok = true, taskId = id, status = "cancelling" }));
                        }

                        return (409, Error("not_running", "任务已经结束，无法取消。"));
                    }

                    if (request.Method == "GET" && parts.Length == 2 && parts[1] == "log")
                    {
                        if (_tasks.Get(id) is null)
                        {
                            return (404, Error("not_found", "找不到这个任务。"));
                        }

                        var tail = 80;
                        if (request.Query.TryGetValue("tail", out var tailText) && int.TryParse(tailText, out var parsedTail))
                        {
                            tail = parsedTail;
                        }

                        var lines = _tasks.GetLogTail(id, tail);
                        return (200, Json(new { ok = true, taskId = id, lines }));
                    }
                }
            }

            return (404, Error("not_found", "没有这个接口。"));
        }
        catch (UploadException ex)
        {
            var status = ex.Code switch
            {
                "busy" or "conflict" or "branch_exists" or "release_exists" => 409,
                "permission" => 403,
                "not_found" or "repo_not_found" => 404,
                "account_error" or "internal" => 500,
                _ => 400,
            };
            if (status >= 500)
            {
                _log.Error("回环任务请求失败：" + ex.Message);
            }

            return (status, Error(ex.Code, ex.Message));
        }
        catch (JsonException)
        {
            return (400, Error("invalid_json", "请求体不是合法的 JSON。"));
        }
        catch (Exception ex)
        {
            _log.Error("回环接口内部错误：" + ex.Message);
            return (500, Error("internal", "本机服务内部错误，请查看 GithubUP 的日志。"));
        }
    }

    private async Task<Dictionary<string, object?>> DispatchOperationAsync(GitOperationRequest op, CancellationToken ct)
    {
        var action = (op.Action ?? string.Empty).Trim().ToLowerInvariant();
        var owner = (op.Owner ?? string.Empty).Trim();
        var repo = (op.Repo ?? string.Empty).Trim();
        var branch = string.IsNullOrWhiteSpace(op.Branch) ? null : op.Branch.Trim();

        static Dictionary<string, object?> Ok(string act, string message) => new() { ["ok"] = true, ["action"] = act, ["message"] = message };

        switch (action)
        {
            case "repo.get":
            {
                var session = await _repositories.OpenAsync(op.AccountId, owner, repo, branch, ct).ConfigureAwait(false);
                var res = Ok(action, $"已访问仓库 {session.Repo.FullName}（分支 {session.Branch}，{session.Files.Count} 个文件）。");
                res["accountId"] = session.AccountId;
                res["repository"] = RepoDto(session.Repo);
                res["branch"] = session.Branch;
                res["branches"] = session.Branches.Select(BranchDto).ToList();
                res["files"] = session.Files.Take(2000).Select(f => new Dictionary<string, object?> { ["path"] = f.Path, ["size"] = f.Size, ["sha"] = f.Sha }).ToList();
                res["truncated"] = session.Truncated || session.Files.Count > 2000;
                res["empty"] = session.IsEmpty;
                return res;
            }
            case "repo.update":
            {
                bool? isPrivate = null;
                var visibility = (op.Visibility ?? string.Empty).Trim().ToLowerInvariant();
                if (visibility is "private" or "true") isPrivate = true;
                else if (visibility is "public" or "false") isPrivate = false;
                else if (visibility.Length > 0) throw new UploadException("invalid_args", "visibility 只能是 public 或 private。");
                var updated = await _admin.UpdateRepoSettingsAsync(op.AccountId, owner, repo, op.Description, isPrivate, op.Homepage, op.Archived, ct).ConfigureAwait(false);
                var res = Ok(action, $"已更新仓库 {updated.FullName} 的设置。");
                res["repository"] = RepoDto(updated);
                return res;
            }
            case "repo.delete":
            {
                if (op.Confirm != true) throw new UploadException("confirmation_required", "删除仓库不可恢复，需要显式传入 confirm=true 确认。");
                await _admin.DeleteRepoAsync(op.AccountId, owner, repo, ct).ConfigureAwait(false);
                var res = Ok(action, $"已删除仓库 {owner}/{repo}。");
                res["deleted"] = owner + "/" + repo;
                return res;
            }
            case "file.read":
            {
                var session = await _repositories.OpenAsync(op.AccountId, owner, repo, branch, ct).ConfigureAwait(false);
                var file = await _repositories.ReadFileAsync(session, op.Path ?? string.Empty, ct).ConfigureAwait(false);
                var res = Ok(action, file.Editable ? $"已读取 {file.Path}（{TaskManager.FormatBytes(file.Size)}，分支 {session.Branch}，SHA {file.Sha}）。" : (file.ReadOnlyReason ?? "只读文件。"));
                res["branch"] = session.Branch;
                res["file"] = new Dictionary<string, object?>
                {
                    ["path"] = file.Path,
                    ["sha"] = file.Sha,
                    ["size"] = file.Size,
                    ["text"] = file.Editable ? file.Text : null,
                    ["editable"] = file.Editable,
                    ["binary"] = file.IsBinary,
                    ["tooLarge"] = file.IsTooLarge,
                    ["readOnlyReason"] = file.ReadOnlyReason,
                    ["htmlUrl"] = file.HtmlUrl,
                };
                return res;
            }
            case "file.write":
            {
                var session = await _repositories.OpenAsync(op.AccountId, owner, repo, branch, ct).ConfigureAwait(false);
                var outcome = await _repositories.SaveFileAsync(session, op.Path ?? string.Empty, op.Content ?? string.Empty, string.IsNullOrWhiteSpace(op.Sha) ? null : op.Sha.Trim(), op.Message, ct).ConfigureAwait(false);
                var res = Ok(action, $"已{(outcome.Action == "created" ? "创建" : "更新")} {outcome.Path}（分支 {session.Branch}），提交 {Short(outcome.CommitSha)}。");
                res["branch"] = session.Branch;
                res["commit"] = CommitDto(outcome);
                return res;
            }
            case "file.delete":
            {
                var session = await _repositories.OpenAsync(op.AccountId, owner, repo, branch, ct).ConfigureAwait(false);
                var outcome = await _repositories.DeleteFileAsync(session, op.Path ?? string.Empty, op.Sha ?? string.Empty, op.Message, ct).ConfigureAwait(false);
                var res = Ok(action, $"已删除 {outcome.Path}（分支 {session.Branch}），提交 {Short(outcome.CommitSha)}。");
                res["branch"] = session.Branch;
                res["commit"] = CommitDto(outcome);
                return res;
            }
            case "repo.upload":
            {
                var session = await _repositories.OpenAsync(op.AccountId, owner, repo, branch, ct).ConfigureAwait(false);
                if (session.IsEmpty)
                {
                    throw new UploadException("invalid_args", "空仓库暂时不能通过此操作上传：请先到 GithubUP 的「上传」页用快速上传推送第一次提交。");
                }

                var preview = _repositories.PreviewUpload(session, op.Path ?? string.Empty, op.Paths ?? new List<string>());
                var outcome = await _repositories.UploadAsync(session, preview, op.Message, allowSensitive: false, onProgress: null, ct).ConfigureAwait(false);
                var targetDir = string.IsNullOrEmpty(preview.TargetDirectory) ? "根目录" : preview.TargetDirectory;
                var lfsNote = outcome.LfsFiles.Count > 0 ? $"，其中 {outcome.LfsFiles.Count} 个大文件通过 Git LFS 上传" : string.Empty;
                var res = Ok(action, $"已上传 {outcome.UploadedPaths} 个文件{(outcome.GeneratedCount > 0 ? $"、{outcome.GeneratedCount} 个空目录标记" : string.Empty)}{lfsNote}到 {owner}/{repo}@{session.Branch} 的{targetDir}，提交 {Short(outcome.CommitSha)}。");
                res["branch"] = session.Branch;
                res["commit"] = new Dictionary<string, object?>
                {
                    ["action"] = "upload",
                    ["path"] = preview.TargetDirectory,
                    ["commitSha"] = outcome.CommitSha,
                    ["commitUrl"] = outcome.CommitHtmlUrl,
                    ["files"] = outcome.UploadedPaths,
                    ["generated"] = outcome.GeneratedCount,
                    ["bytes"] = outcome.TotalBytes,
                    ["overwritten"] = outcome.OverwrittenPaths,
                    ["lfsFiles"] = outcome.LfsFiles,
                };
                return res;
            }
            case "branch.create":
            {
                var created = await _admin.CreateBranchAsync(op.AccountId, owner, repo, op.Branch ?? string.Empty, op.From, ct).ConfigureAwait(false);
                var res = Ok(action, $"已创建分支 {created.Name}。");
                res["newBranch"] = BranchDto(created);
                return res;
            }
            case "branch.delete":
            {
                await _admin.DeleteBranchAsync(op.AccountId, owner, repo, op.Branch ?? string.Empty, ct).ConfigureAwait(false);
                var res = Ok(action, $"已删除分支 {op.Branch}。");
                res["deleted"] = op.Branch;
                return res;
            }
            case "release.list":
            {
                var releases = await _admin.ListReleasesAsync(op.AccountId, owner, repo, ct).ConfigureAwait(false);
                var res = Ok(action, $"仓库 {owner}/{repo} 共有 {releases.Count} 个 Release。");
                res["releases"] = releases.Select(ReleaseDto).ToList();
                return res;
            }
            case "release.create":
            {
                var created = await _admin.CreateReleaseAsync(op.AccountId, owner, repo, op.Tag ?? string.Empty, op.Name, op.Body, op.Draft ?? false, op.Prerelease ?? false, ct).ConfigureAwait(false);
                var res = Ok(action, $"已创建 Release {created.TagName}（id={created.Id}）。");
                res["release"] = ReleaseDto(created);
                return res;
            }
            case "release.update":
            {
                if (op.ReleaseId is null) throw new UploadException("invalid_args", "release.update 需要 releaseId；可先调用 release.list 查看。");
                var updated = await _admin.UpdateReleaseAsync(op.AccountId, owner, repo, op.ReleaseId.Value, op.Tag, op.Name, op.Body, op.Draft, op.Prerelease, ct).ConfigureAwait(false);
                var res = Ok(action, $"已修改 Release {updated.TagName}（id={updated.Id}）。");
                res["release"] = ReleaseDto(updated);
                return res;
            }
            case "release.delete":
            {
                if (op.ReleaseId is null) throw new UploadException("invalid_args", "release.delete 需要 releaseId；可先调用 release.list 查看。");
                if (op.Confirm != true) throw new UploadException("confirmation_required", "删除 Release 需要显式传入 confirm=true 确认（不会自动删除 git tag）。");
                await _admin.DeleteReleaseAsync(op.AccountId, owner, repo, op.ReleaseId.Value, ct).ConfigureAwait(false);
                var res = Ok(action, $"已删除 Release id={op.ReleaseId.Value}（对应的 git tag 仍保留）。");
                res["deleted"] = "release:" + op.ReleaseId.Value;
                res["releaseId"] = op.ReleaseId.Value;
                return res;
            }
            case "release.delete_asset":
            {
                if (op.AssetId is null) throw new UploadException("invalid_args", "release.delete_asset 需要 assetId；可先调用 release.list 查看附件编号。");
                if (op.Confirm != true) throw new UploadException("confirmation_required", "删除 Release 附件需要显式传入 confirm=true 确认。");
                await _admin.DeleteReleaseAssetAsync(op.AccountId, owner, repo, op.AssetId.Value, ct).ConfigureAwait(false);
                var res = Ok(action, $"已删除 Release 附件 id={op.AssetId.Value}。");
                res["deleted"] = "asset:" + op.AssetId.Value;
                res["assetId"] = op.AssetId.Value;
                return res;
            }
            case "repo.list":
            {
                var repos = await _workbench.ListRepositoriesAsync(op.AccountId, ct).ConfigureAwait(false);
                var type = (op.RepoType ?? op.Filter ?? "all").Trim().ToLowerInvariant();
                if (type.StartsWith("type:", StringComparison.Ordinal)) type = type[5..];
                var login = op.AccountId is null
                    ? _accounts.Accounts.FirstOrDefault(a => a.IsDefault)?.Login ?? _accounts.Accounts.FirstOrDefault()?.Login ?? string.Empty
                    : _accounts.Accounts.FirstOrDefault(a => a.Id == op.AccountId)?.Login ?? string.Empty;
                bool internalRepo(GitHubRepo r) => string.Equals(r.Visibility, "internal", StringComparison.OrdinalIgnoreCase);
                IEnumerable<GitHubRepo> query = repos;
                query = type switch
                {
                    "public" => query.Where(r => !r.Private && !internalRepo(r)),
                    "private" => query.Where(r => r.Private && !internalRepo(r)),
                    "internal" => query.Where(internalRepo),
                    "mine" => query.Where(r => string.Equals(r.Owner?.Login ?? r.FullName.Split('/').FirstOrDefault(), login, StringComparison.OrdinalIgnoreCase)),
                    "org" => query.Where(r => string.Equals(r.Owner?.Type, "Organization", StringComparison.OrdinalIgnoreCase)),
                    "fork" => query.Where(r => r.Fork),
                    "archived" => query.Where(r => r.Archived),
                    _ => query,
                };
                if (type is not ("all" or "public" or "private" or "internal" or "mine" or "org" or "fork" or "archived") && type.Length > 0)
                {
                    throw new UploadException("invalid_args", "repoType 只能是 all、public、private、internal、mine、org、fork 或 archived。");
                }

                if (!string.IsNullOrWhiteSpace(op.Filter))
                {
                    var f = op.Filter.Trim();
                    query = query.Where(r => r.FullName.Contains(f, StringComparison.OrdinalIgnoreCase) || (r.Description ?? string.Empty).Contains(f, StringComparison.OrdinalIgnoreCase));
                }

                var list = query.OrderBy(r => r.FullName, StringComparer.OrdinalIgnoreCase).ToList();
                var res = Ok(action, $"账号 {login} 可访问 {repos.Count} 个仓库，筛选后 {list.Count} 个（类型 {type}）。");
                res["account"] = login;
                res["repoType"] = type;
                res["total"] = repos.Count;
                res["count"] = list.Count;
                res["repositories"] = list.Select(RepoDto).ToList();
                return res;
            }
            case "repo.starred":
            {
                var starred = await _workbench.IsStarredAsync(op.AccountId, owner, repo, ct).ConfigureAwait(false);
                var res = Ok(action, starred ? $"已 Star {owner}/{repo}。" : $"尚未 Star {owner}/{repo}。");
                res["starred"] = starred;
                return res;
            }
            case "repo.star":
            case "repo.unstar":
            {
                var star = action == "repo.star";
                await _workbench.SetStarredAsync(op.AccountId, owner, repo, star, ct).ConfigureAwait(false);
                var res = Ok(action, star ? $"已 Star {owner}/{repo}。" : $"已取消 Star {owner}/{repo}。");
                res["starred"] = star;
                return res;
            }
            case "repo.fork":
            {
                var forked = await _workbench.ForkRepoAsync(op.AccountId, owner, repo, ct).ConfigureAwait(false);
                var res = Ok(action, $"已请求 Fork {owner}/{repo} → {forked.FullName}。");
                res["repository"] = RepoDto(forked);
                return res;
            }
            case "repo.download":
            {
                if (string.IsNullOrWhiteSpace(op.Destination)) throw new UploadException("invalid_args", "repo.download 需要 destination（本机目标文件夹完整路径；文件将按仓库原目录结构直接保存为真实文件夹，不压缩）。");
                var session = await _repositories.OpenAsync(op.AccountId, owner, repo, branch, ct).ConfigureAwait(false);
                var outcome = await _repositories.DownloadFolderAsync(session, op.Path ?? string.Empty, op.Destination!, null, ct).ConfigureAwait(false);
                var res = Ok(action, $"已从 {owner}/{repo}@{session.Branch} 的{(string.IsNullOrEmpty(op.Path) ? "根目录" : "/" + op.Path.Trim('/'))} 下载 {outcome.Files} 个文件到真实文件夹 {outcome.DestinationPath}（不压缩；其中 Git LFS 还原 {outcome.LfsFiles} 个）。");
                res["branch"] = session.Branch;
                res["destinationPath"] = outcome.DestinationPath;
                res["files"] = outcome.Files;
                res["bytes"] = outcome.Bytes;
                res["lfsFiles"] = outcome.LfsFiles;
                return res;
            }
            case "file.download":
            {
                if (string.IsNullOrWhiteSpace(op.Destination)) throw new UploadException("invalid_args", "file.download 需要 destination（本机保存的完整文件路径）。");
                var session = await _repositories.OpenAsync(op.AccountId, owner, repo, branch, ct).ConfigureAwait(false);
                var outcome = await _repositories.DownloadFileAsync(session, op.Path ?? string.Empty, op.Destination!, null, ct).ConfigureAwait(false);
                var res = Ok(action, $"已下载 {op.Path}（{outcome.Bytes} 字节）到 {outcome.DestinationPath}（Git LFS 还原 {outcome.LfsFiles} 个）。");
                res["branch"] = session.Branch;
                res["path"] = op.Path;
                res["destinationPath"] = outcome.DestinationPath;
                res["bytes"] = outcome.Bytes;
                res["files"] = outcome.Files;
                res["lfsFiles"] = outcome.LfsFiles;
                return res;
            }
            case "branch.list":
            {
                var session = await _repositories.OpenAsync(op.AccountId, owner, repo, branch, ct).ConfigureAwait(false);
                var res = Ok(action, $"仓库 {owner}/{repo} 有 {session.Branches.Count} 个分支（当前 {session.Branch}）。");
                res["branch"] = session.Branch;
                res["branches"] = session.Branches.Select(BranchDto).ToList();
                return res;
            }
            case "tag.list":
            {
                var tags = await _workbench.ListTagsAsync(op.AccountId, owner, repo, ct).ConfigureAwait(false);
                var res = Ok(action, $"仓库 {owner}/{repo} 有 {tags.Count} 个 Tag。");
                res["tags"] = tags.Select(t => new Dictionary<string, object?> { ["name"] = t.Name, ["sha"] = t.Sha }).ToList();
                return res;
            }
            case "tag.create":
            {
                var name = (op.Tag ?? op.Name ?? string.Empty).Trim();
                var created = await _workbench.CreateTagAsync(op.AccountId, owner, repo, name, op.From, ct).ConfigureAwait(false);
                var res = Ok(action, $"已创建 Tag {created.Name}（指向 {Short(created.Sha)}）。");
                res["tagInfo"] = new Dictionary<string, object?> { ["name"] = created.Name, ["sha"] = created.Sha };
                return res;
            }
            case "tag.delete":
            {
                var name = (op.Tag ?? op.Name ?? string.Empty).Trim();
                if (op.Confirm != true) throw new UploadException("confirmation_required", "删除 Tag 需要显式传入 confirm=true 确认。");
                await _workbench.DeleteTagAsync(op.AccountId, owner, repo, name, ct).ConfigureAwait(false);
                var res = Ok(action, $"已删除 Tag {name}。");
                res["deleted"] = "tag:" + name;
                return res;
            }
            case "commit.list":
            {
                var commits = await _workbench.ListCommitsAsync(op.AccountId, owner, repo, op.Branch, op.Path, 30, 1, ct).ConfigureAwait(false);
                var res = Ok(action, $"已获取 {owner}/{repo} 的 {commits.Count} 条提交记录。");
                res["commits"] = commits.Select(CommitInfoDto).ToList();
                return res;
            }
            case "commit.get":
            {
                var sha = (op.Sha ?? string.Empty).Trim();
                if (sha.Length == 0) throw new UploadException("invalid_args", "commit.get 需要 sha。");
                var detail = await _workbench.GetCommitAsync(op.AccountId, owner, repo, sha, ct).ConfigureAwait(false);
                var res = Ok(action, $"提交 {Short(detail.Info.Sha)}：{FirstLine(detail.Info.Message)}（{detail.Files.Count} 个文件变更）。");
                res["commit"] = CommitInfoDto(detail.Info);
                res["files"] = detail.Files.Select(CommitFileDto).ToList();
                return res;
            }
            case "commit.compare":
            {
                var baseRef = (op.BaseRef ?? op.Base ?? string.Empty).Trim();
                var headRef = (op.Head ?? string.Empty).Trim();
                if (baseRef.Length == 0 || headRef.Length == 0) throw new UploadException("invalid_args", "commit.compare 需要 base 与 head。");
                var cmp = await _workbench.CompareCommitsAsync(op.AccountId, owner, repo, baseRef, headRef, ct).ConfigureAwait(false);
                var res = Ok(action, $"{baseRef}…{headRef}：状态 {cmp.Status}，领先 {cmp.AheadBy}、落后 {cmp.BehindBy}，共 {cmp.TotalCommits} 个提交、{cmp.Files.Count} 个文件变更。");
                res["status"] = cmp.Status;
                res["aheadBy"] = cmp.AheadBy;
                res["behindBy"] = cmp.BehindBy;
                res["totalCommits"] = cmp.TotalCommits;
                res["htmlUrl"] = cmp.HtmlUrl;
                res["commits"] = cmp.Commits.Select(CommitInfoDto).ToList();
                res["files"] = cmp.Files.Select(CommitFileDto).ToList();
                return res;
            }
            case "issue.list":
            {
                var issues = await _workbench.ListIssuesAsync(op.AccountId, owner, repo, op.State ?? "open", 1, ct).ConfigureAwait(false);
                var only = issues.Where(i => !i.IsPullRequest).ToList();
                var res = Ok(action, $"已获取 {owner}/{repo} 的 {only.Count} 个 Issue（状态 {op.State ?? "open"}）。");
                res["issues"] = only.Select(IssueDto).ToList();
                return res;
            }
            case "issue.create":
            {
                var created = await _workbench.CreateIssueAsync(op.AccountId, owner, repo, op.Title ?? string.Empty, op.Body ?? string.Empty, ct).ConfigureAwait(false);
                var res = Ok(action, $"已创建 Issue #{created.Number}：{created.Title}。");
                res["issue"] = IssueDto(created);
                return res;
            }
            case "issue.update":
            {
                if (op.IssueNumber is null) throw new UploadException("invalid_args", "issue.update 需要 issueNumber。");
                var updated = await _workbench.UpdateIssueAsync(op.AccountId, owner, repo, op.IssueNumber.Value, op.Title, op.Body, op.State, ct).ConfigureAwait(false);
                var res = Ok(action, $"已更新 Issue #{updated.Number}（状态 {updated.State}）。");
                res["issue"] = IssueDto(updated);
                return res;
            }
            case "issue.comment":
            {
                if (op.IssueNumber is null) throw new UploadException("invalid_args", "issue.comment 需要 issueNumber。");
                var comment = await _workbench.AddIssueCommentAsync(op.AccountId, owner, repo, op.IssueNumber.Value, op.Body ?? string.Empty, ct).ConfigureAwait(false);
                var res = Ok(action, $"已评论 Issue #{op.IssueNumber}（评论 id={comment.Id}）。");
                res["comment"] = CommentDto(comment);
                return res;
            }
            case "issue.comments":
            {
                if (op.IssueNumber is null) throw new UploadException("invalid_args", "issue.comments 需要 issueNumber。");
                var comments = await _workbench.ListIssueCommentsAsync(op.AccountId, owner, repo, op.IssueNumber.Value, ct).ConfigureAwait(false);
                var res = Ok(action, $"Issue #{op.IssueNumber} 有 {comments.Count} 条评论。");
                res["comments"] = comments.Select(CommentDto).ToList();
                return res;
            }
            case "pull.list":
            {
                var pulls = await _workbench.ListPullRequestsAsync(op.AccountId, owner, repo, op.State ?? "open", 1, ct).ConfigureAwait(false);
                var res = Ok(action, $"已获取 {owner}/{repo} 的 {pulls.Count} 个 Pull Request（状态 {op.State ?? "open"}）。");
                res["pulls"] = pulls.Select(PullDto).ToList();
                return res;
            }
            case "pull.create":
            {
                var created = await _workbench.CreatePullRequestAsync(op.AccountId, owner, repo, op.Title ?? string.Empty, op.Head ?? string.Empty, op.BaseRef ?? op.Base ?? string.Empty, op.Body ?? string.Empty, op.Draft ?? false, ct).ConfigureAwait(false);
                var res = Ok(action, $"已创建 Pull Request #{created.Number}：{created.Title}（{created.HeadRef} → {created.BaseRef}）。");
                res["pull"] = PullDto(created);
                return res;
            }
            case "pull.update":
            {
                if (op.PullNumber is null) throw new UploadException("invalid_args", "pull.update 需要 pullNumber。");
                var updated = await _workbench.UpdatePullRequestAsync(op.AccountId, owner, repo, op.PullNumber.Value, op.Title, op.Body, op.State, ct).ConfigureAwait(false);
                var res = Ok(action, $"已更新 Pull Request #{updated.Number}（状态 {updated.State}）。");
                res["pull"] = PullDto(updated);
                return res;
            }
            case "pull.merge":
            {
                if (op.PullNumber is null) throw new UploadException("invalid_args", "pull.merge 需要 pullNumber。");
                var merged = await _workbench.MergePullRequestAsync(op.AccountId, owner, repo, op.PullNumber.Value, op.CommitTitle, op.CommitMessage, op.MergeMethod ?? "merge", ct).ConfigureAwait(false);
                var res = Ok(action, merged.Merged ? $"已合并 Pull Request #{op.PullNumber}（{Short(merged.Sha)}）：{merged.Message}" : $"GitHub 未合并 Pull Request #{op.PullNumber}：{merged.Message}");
                res["merge"] = new Dictionary<string, object?> { ["sha"] = merged.Sha, ["merged"] = merged.Merged, ["message"] = merged.Message };
                return res;
            }
            case "pull.files":
            {
                if (op.PullNumber is null) throw new UploadException("invalid_args", "pull.files 需要 pullNumber。");
                var files = await _workbench.ListPullRequestFilesAsync(op.AccountId, owner, repo, op.PullNumber.Value, ct).ConfigureAwait(false);
                var res = Ok(action, $"Pull Request #{op.PullNumber} 有 {files.Count} 个文件变更。");
                res["files"] = files.Select(f => new Dictionary<string, object?> { ["filename"] = f.Filename, ["status"] = f.Status, ["additions"] = f.Additions, ["deletions"] = f.Deletions, ["changes"] = f.Changes, ["patch"] = f.Patch, ["rawUrl"] = f.RawUrl, ["blobUrl"] = f.BlobUrl }).ToList();
                return res;
            }
            case "action.list":
            {
                var runs = await _workbench.ListWorkflowRunsAsync(op.AccountId, owner, repo, 1, ct).ConfigureAwait(false);
                var res = Ok(action, $"仓库 {owner}/{repo} 最近有 {runs.Count} 次 Actions 运行记录。");
                res["runs"] = runs.Select(RunDto).ToList();
                return res;
            }
            case "action.rerun":
            {
                if (op.RunId is null) throw new UploadException("invalid_args", "action.rerun 需要 runId。");
                await _workbench.RerunWorkflowRunAsync(op.AccountId, owner, repo, op.RunId.Value, ct).ConfigureAwait(false);
                var res = Ok(action, $"已请求重新运行 Actions run {op.RunId}。");
                res["runId"] = op.RunId.Value;
                res["rerun"] = true;
                return res;
            }
            case "action.cancel":
            {
                if (op.RunId is null) throw new UploadException("invalid_args", "action.cancel 需要 runId。");
                await _workbench.CancelWorkflowRunAsync(op.AccountId, owner, repo, op.RunId.Value, ct).ConfigureAwait(false);
                var res = Ok(action, $"已请求取消 Actions run {op.RunId}。");
                res["runId"] = op.RunId.Value;
                res["cancelled"] = true;
                return res;
            }
            case "label.list":
            {
                var labels = await _workbench.ListLabelsAsync(op.AccountId, owner, repo, ct).ConfigureAwait(false);
                var res = Ok(action, $"仓库 {owner}/{repo} 有 {labels.Count} 个 Label。");
                res["labels"] = labels.Select(LabelDto).ToList();
                return res;
            }
            case "label.create":
            {
                var label = await _workbench.CreateLabelAsync(op.AccountId, owner, repo, op.Name ?? op.Title ?? string.Empty, op.Color ?? string.Empty, op.Description, ct).ConfigureAwait(false);
                var res = Ok(action, $"已创建 Label {label.Name}（#{label.Color}）。");
                res["label"] = LabelDto(label);
                return res;
            }
            case "label.update":
            {
                var label = await _workbench.UpdateLabelAsync(op.AccountId, owner, repo, op.Name ?? op.Title ?? string.Empty, op.Title is null ? null : op.Title, op.Color, op.Description, ct).ConfigureAwait(false);
                var res = Ok(action, $"已更新 Label {label.Name}（#{label.Color}）。");
                res["label"] = LabelDto(label);
                return res;
            }
            case "label.delete":
            {
                var name = op.Name ?? op.Title ?? string.Empty;
                if (op.Confirm != true) throw new UploadException("confirmation_required", "删除 Label 需要显式传入 confirm=true。");
                await _workbench.DeleteLabelAsync(op.AccountId, owner, repo, name, ct).ConfigureAwait(false);
                var res = Ok(action, $"已删除 Label {name}。");
                res["deleted"] = "label:" + name;
                return res;
            }
            case "issue.labels":
            {
                if (op.IssueNumber is null) throw new UploadException("invalid_args", "issue.labels 需要 issueNumber。");
                var labels = await _workbench.ListIssueLabelsAsync(op.AccountId, owner, repo, op.IssueNumber.Value, ct).ConfigureAwait(false);
                var res = Ok(action, $"Issue #{op.IssueNumber} 有 {labels.Count} 个标签：" + string.Join("、", labels.Select(l => l.Name)));
                res["labels"] = labels.Select(LabelDto).ToList();
                res["names"] = labels.Select(l => l.Name).ToList();
                return res;
            }
            case "issue.add_labels":
            {
                if (op.IssueNumber is null) throw new UploadException("invalid_args", "issue.add_labels 需要 issueNumber。");
                var labels = await _workbench.AddIssueLabelsAsync(op.AccountId, owner, repo, op.IssueNumber.Value, op.Labels ?? new List<string>(), ct).ConfigureAwait(false);
                var res = Ok(action, $"已给 Issue #{op.IssueNumber} 添加标签，当前标签：" + string.Join("、", labels.Select(l => l.Name)));
                res["labels"] = labels.Select(LabelDto).ToList();
                res["names"] = labels.Select(l => l.Name).ToList();
                return res;
            }
            case "issue.remove_label":
            {
                if (op.IssueNumber is null) throw new UploadException("invalid_args", "issue.remove_label 需要 issueNumber。");
                var labelName = op.Label ?? op.Name ?? string.Empty;
                var labels = await _workbench.RemoveIssueLabelAsync(op.AccountId, owner, repo, op.IssueNumber.Value, labelName, ct).ConfigureAwait(false);
                var res = Ok(action, $"已从 Issue #{op.IssueNumber} 移除标签 {labelName}，当前标签：" + string.Join("、", labels.Select(l => l.Name)));
                res["labels"] = labels.Select(LabelDto).ToList();
                res["names"] = labels.Select(l => l.Name).ToList();
                return res;
            }
            case "milestone.list":
            {
                var list = await _workbench.ListMilestonesAsync(op.AccountId, owner, repo, op.State ?? "open", ct).ConfigureAwait(false);
                var res = Ok(action, $"仓库 {owner}/{repo} 有 {list.Count} 个 Milestone（状态 {op.State ?? "open"}）。");
                res["milestones"] = list.Select(MilestoneDto).ToList();
                return res;
            }
            case "milestone.create":
            {
                var m = await _workbench.CreateMilestoneAsync(op.AccountId, owner, repo, op.Title ?? string.Empty, op.Description ?? op.Body, op.DueOn, ct).ConfigureAwait(false);
                var res = Ok(action, $"已创建 Milestone #{m.Number}：{m.Title}。");
                res["milestone"] = MilestoneDto(m);
                return res;
            }
            case "milestone.update":
            {
                if (op.MilestoneNumber is null) throw new UploadException("invalid_args", "milestone.update 需要 milestoneNumber。");
                var m = await _workbench.UpdateMilestoneAsync(op.AccountId, owner, repo, op.MilestoneNumber.Value, op.Title, op.State, op.Description ?? op.Body, ct).ConfigureAwait(false);
                var res = Ok(action, $"已更新 Milestone #{m.Number}（状态 {m.State}）。");
                res["milestone"] = MilestoneDto(m);
                return res;
            }
            case "milestone.delete":
            {
                if (op.MilestoneNumber is null) throw new UploadException("invalid_args", "milestone.delete 需要 milestoneNumber。");
                if (op.Confirm != true) throw new UploadException("confirmation_required", "删除 Milestone 需要显式传入 confirm=true。");
                await _workbench.DeleteMilestoneAsync(op.AccountId, owner, repo, op.MilestoneNumber.Value, ct).ConfigureAwait(false);
                var res = Ok(action, $"已删除 Milestone #{op.MilestoneNumber}。");
                res["deleted"] = "milestone:" + op.MilestoneNumber.Value;
                return res;
            }
            case "hook.list":
            {
                var hooks = await _workbench.ListHooksAsync(op.AccountId, owner, repo, ct).ConfigureAwait(false);
                var res = Ok(action, $"仓库 {owner}/{repo} 有 {hooks.Count} 个 Webhook。");
                res["hooks"] = hooks.Select(HookDto).ToList();
                return res;
            }
            case "hook.create":
            {
                var hook = await _workbench.CreateHookAsync(op.AccountId, owner, repo, op.HookUrl ?? op.Destination ?? string.Empty, op.Events ?? new List<string>(), op.ContentType, op.Secret, op.Active ?? true, ct).ConfigureAwait(false);
                var res = Ok(action, $"已创建 Webhook id={hook.Id}（{hook.Config?.Url}）。");
                res["hook"] = HookDto(hook);
                return res;
            }
            case "hook.update":
            {
                if (op.HookId is null) throw new UploadException("invalid_args", "hook.update 需要 hookId。");
                var hook = await _workbench.UpdateHookAsync(op.AccountId, owner, repo, op.HookId.Value, op.HookUrl ?? op.Destination, op.Events, op.ContentType, op.Secret, op.Active, ct).ConfigureAwait(false);
                var res = Ok(action, $"已更新 Webhook id={hook.Id}。");
                res["hook"] = HookDto(hook);
                return res;
            }
            case "hook.delete":
            {
                if (op.HookId is null) throw new UploadException("invalid_args", "hook.delete 需要 hookId。");
                if (op.Confirm != true) throw new UploadException("confirmation_required", "删除 Webhook 需要显式传入 confirm=true。");
                await _workbench.DeleteHookAsync(op.AccountId, owner, repo, op.HookId.Value, ct).ConfigureAwait(false);
                var res = Ok(action, $"已删除 Webhook id={op.HookId}。");
                res["deleted"] = "hook:" + op.HookId.Value;
                return res;
            }
            case "collaborator.list":
            {
                var list = await _workbench.ListCollaboratorsAsync(op.AccountId, owner, repo, ct).ConfigureAwait(false);
                var res = Ok(action, $"仓库 {owner}/{repo} 有 {list.Count} 个协作者。");
                res["collaborators"] = list.Select(c => new Dictionary<string, object?> { ["id"] = c.Id, ["login"] = c.Login, ["type"] = c.Type, ["htmlUrl"] = c.HtmlUrl, ["roleName"] = c.RoleName, ["admin"] = c.Permissions?.Admin ?? false, ["push"] = c.Permissions?.Push ?? false, ["pull"] = c.Permissions?.Pull ?? false }).ToList();
                return res;
            }
            case "collaborator.add":
            {
                var user = op.Username ?? op.Name ?? string.Empty;
                await _workbench.AddCollaboratorAsync(op.AccountId, owner, repo, user, op.Permission ?? "push", ct).ConfigureAwait(false);
                var res = Ok(action, $"已添加/邀请协作者 {user}（权限 {op.Permission ?? "push"}）。");
                res["username"] = user;
                res["permission"] = op.Permission ?? "push";
                return res;
            }
            case "collaborator.remove":
            {
                var user = op.Username ?? op.Name ?? string.Empty;
                if (op.Confirm != true) throw new UploadException("confirmation_required", "移除协作者需要显式传入 confirm=true。");
                await _workbench.RemoveCollaboratorAsync(op.AccountId, owner, repo, user, ct).ConfigureAwait(false);
                var res = Ok(action, $"已移除协作者 {user}。");
                res["deleted"] = "collaborator:" + user;
                return res;
            }
            case "topic.get":
            {
                var topics = await _workbench.GetTopicsAsync(op.AccountId, owner, repo, ct).ConfigureAwait(false);
                var res = Ok(action, $"仓库 {owner}/{repo} 有 {topics.Count} 个 Topics。");
                res["topics"] = topics;
                return res;
            }
            case "topic.set":
            {
                var topics = await _workbench.SetTopicsAsync(op.AccountId, owner, repo, op.Topics ?? new List<string>(), ct).ConfigureAwait(false);
                var res = Ok(action, $"已更新仓库 Topics（{topics.Count} 个）。");
                res["topics"] = topics;
                return res;
            }
            case "page.get":
            {
                var pages = await _workbench.GetPagesAsync(op.AccountId, owner, repo, ct).ConfigureAwait(false);
                var res = Ok(action, pages is null ? $"仓库 {owner}/{repo} 未启用 GitHub Pages。" : $"GitHub Pages 已启用：{pages.Url}（状态 {pages.Status}）。");
                res["enabled"] = pages is not null;
                res["pages"] = pages is null ? null : new Dictionary<string, object?> { ["url"] = pages.Url, ["status"] = pages.Status, ["htmlUrl"] = pages.HtmlUrl, ["buildType"] = pages.BuildType, ["cname"] = pages.CName, ["sourceBranch"] = pages.SourceBranch, ["sourcePath"] = pages.SourcePath };
                return res;
            }
            case "page.build":
            {
                var build = await _workbench.RequestPagesBuildAsync(op.AccountId, owner, repo, ct).ConfigureAwait(false);
                var res = Ok(action, $"已请求重建 GitHub Pages（状态 {build.Status}）。");
                res["build"] = new Dictionary<string, object?> { ["status"] = build.Status, ["url"] = build.Url, ["commit"] = build.Commit, ["createdAt"] = build.CreatedAt, ["updatedAt"] = build.UpdatedAt };
                return res;
            }
            case "page.enable":
            {
                await _workbench.EnablePagesAsync(op.AccountId, owner, repo, op.Branch ?? "main", op.Path ?? "/", ct).ConfigureAwait(false);
                var res = Ok(action, $"已启用/设置 GitHub Pages 来源 {op.Branch ?? "main"}{op.Path ?? "/"}。");
                res["enabled"] = true;
                return res;
            }
            case "page.disable":
            {
                if (op.Confirm != true) throw new UploadException("confirmation_required", "停用 GitHub Pages 需要显式传入 confirm=true。");
                await _workbench.DisablePagesAsync(op.AccountId, owner, repo, ct).ConfigureAwait(false);
                var res = Ok(action, $"已停用仓库 {owner}/{repo} 的 GitHub Pages。");
                res["deleted"] = "pages";
                return res;
            }
            case "org.list":
            {
                var orgs = await _workbench.ListOrganizationsAsync(op.AccountId, ct).ConfigureAwait(false);
                var res = Ok(action, $"当前账号加入了 {orgs.Count} 个组织。");
                res["organizations"] = orgs.Select(o => new Dictionary<string, object?> { ["id"] = o.Id, ["login"] = o.Login, ["description"] = o.Description, ["url"] = o.Url }).ToList();
                return res;
            }
            case "team.list":
            {
                if (string.IsNullOrWhiteSpace(op.Org)) throw new UploadException("invalid_args", "team.list 需要 org（组织登录名）。");
                var teams = await _workbench.ListOrgTeamsAsync(op.AccountId, op.Org!.Trim(), ct).ConfigureAwait(false);
                var res = Ok(action, $"组织 {op.Org} 有 {teams.Count} 个团队。");
                res["teams"] = teams.Select(TeamDto).ToList();
                return res;
            }
            case "team.members":
            {
                if (string.IsNullOrWhiteSpace(op.Org) || string.IsNullOrWhiteSpace(op.TeamSlug)) throw new UploadException("invalid_args", "team.members 需要 org 与 teamSlug。");
                var members = await _workbench.ListTeamMembersAsync(op.AccountId, op.Org!.Trim(), op.TeamSlug!.Trim(), ct).ConfigureAwait(false);
                var res = Ok(action, $"团队 {op.TeamSlug} 有 {members.Count} 个成员。");
                res["members"] = members.Select(m => new Dictionary<string, object?> { ["id"] = m.Id, ["login"] = m.Login, ["htmlUrl"] = m.HtmlUrl, ["type"] = m.Type }).ToList();
                return res;
            }
            case "team.repos":
            {
                if (string.IsNullOrWhiteSpace(op.Org) || string.IsNullOrWhiteSpace(op.TeamSlug)) throw new UploadException("invalid_args", "team.repos 需要 org 与 teamSlug。");
                var repos = await _workbench.ListTeamReposAsync(op.AccountId, op.Org!.Trim(), op.TeamSlug!.Trim(), ct).ConfigureAwait(false);
                var res = Ok(action, $"团队 {op.TeamSlug} 关联 {repos.Count} 个仓库。");
                res["repositories"] = repos.Select(RepoDto).ToList();
                return res;
            }
            case "team.create":
            {
                if (string.IsNullOrWhiteSpace(op.Org)) throw new UploadException("invalid_args", "team.create 需要 org。");
                var team = await _workbench.CreateTeamAsync(op.AccountId, op.Org!.Trim(), op.Name ?? string.Empty, op.Description ?? op.Body, op.Privacy ?? "closed", ct).ConfigureAwait(false);
                var res = Ok(action, $"已创建团队 {team.Name}（slug={team.Slug}）。");
                res["team"] = TeamDto(team);
                return res;
            }
            case "team.delete":
            {
                if (string.IsNullOrWhiteSpace(op.Org) || string.IsNullOrWhiteSpace(op.TeamSlug)) throw new UploadException("invalid_args", "team.delete 需要 org 与 teamSlug。");
                if (op.Confirm != true) throw new UploadException("confirmation_required", "删除团队需要显式传入 confirm=true。");
                await _workbench.DeleteTeamAsync(op.AccountId, op.Org!.Trim(), op.TeamSlug!.Trim(), ct).ConfigureAwait(false);
                var res = Ok(action, $"已删除团队 {op.TeamSlug}。");
                res["deleted"] = "team:" + op.TeamSlug;
                return res;
            }
            default:
                throw new UploadException("invalid_args", "未知的 action：" + (op.Action ?? "(空)") + "。可用：upload、repo.get/list/update/delete/upload/download/star/unstar/starred/fork、file.read/write/delete/download、branch.list/create/delete、tag.list/create/delete、commit.list/get/compare、release.list/create/update/delete/delete_asset、issue.list/create/update/comment/comments、pull.list/create/update/merge/files、action.list/rerun/cancel。");
        }
    }

    private static string Short(string? sha) => string.IsNullOrEmpty(sha) ? string.Empty : sha.Length <= 7 ? sha : sha[..7];

    private static string FirstLine(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var line = text.Split('\n')[0].Trim();
        return line.Length <= 100 ? line : line[..100] + "…";
    }

    private static Dictionary<string, object?> CommitInfoDto(GitHubCommitInfo c) => new()
    {
        ["sha"] = c.Sha,
        ["htmlUrl"] = c.HtmlUrl,
        ["message"] = c.Message,
        ["authorName"] = c.AuthorName,
        ["authorEmail"] = c.AuthorEmail,
        ["authorDate"] = c.AuthorDate,
        ["parents"] = c.Parents.Select(p => p.Sha).ToList(),
    };

    private static Dictionary<string, object?> CommitFileDto(GitHubCommitFile f) => new()
    {
        ["filename"] = f.Filename,
        ["status"] = f.Status,
        ["additions"] = f.Additions,
        ["deletions"] = f.Deletions,
        ["changes"] = f.Changes,
        ["patch"] = f.Patch,
        ["rawUrl"] = f.RawUrl,
        ["blobUrl"] = f.BlobUrl,
    };

    private static Dictionary<string, object?> IssueDto(GitHubIssue i) => new()
    {
        ["id"] = i.Id,
        ["number"] = i.Number,
        ["title"] = i.Title,
        ["body"] = i.Body,
        ["state"] = i.State,
        ["stateReason"] = i.StateReason,
        ["htmlUrl"] = i.HtmlUrl,
        ["user"] = i.UserLogin,
        ["labels"] = i.Labels,
        ["comments"] = i.Comments,
        ["isPullRequest"] = i.IsPullRequest,
        ["createdAt"] = i.CreatedAt,
        ["updatedAt"] = i.UpdatedAt,
        ["closedAt"] = i.ClosedAt,
    };

    private static Dictionary<string, object?> CommentDto(GitHubIssueComment c) => new()
    {
        ["id"] = c.Id,
        ["body"] = c.Body,
        ["htmlUrl"] = c.HtmlUrl,
        ["user"] = c.UserLogin,
        ["createdAt"] = c.CreatedAt,
        ["updatedAt"] = c.UpdatedAt,
    };

    private static Dictionary<string, object?> PullDto(GitHubPullRequest p) => new()
    {
        ["id"] = p.Id,
        ["number"] = p.Number,
        ["title"] = p.Title,
        ["body"] = p.Body,
        ["state"] = p.State,
        ["draft"] = p.Draft,
        ["merged"] = p.Merged,
        ["mergeable"] = p.Mergeable,
        ["mergedAt"] = p.MergedAt,
        ["htmlUrl"] = p.HtmlUrl,
        ["user"] = p.UserLogin,
        ["headRef"] = p.HeadRef,
        ["headSha"] = p.HeadSha,
        ["baseRef"] = p.BaseRef,
        ["baseSha"] = p.BaseSha,
        ["createdAt"] = p.CreatedAt,
        ["updatedAt"] = p.UpdatedAt,
        ["comments"] = p.Comments,
        ["commits"] = p.Commits,
        ["additions"] = p.Additions,
        ["deletions"] = p.Deletions,
        ["changedFiles"] = p.ChangedFiles,
    };

    private static Dictionary<string, object?> RunDto(GitHubWorkflowRun r) => new()
    {
        ["id"] = r.Id,
        ["name"] = r.Name,
        ["displayTitle"] = r.DisplayTitle,
        ["runNumber"] = r.RunNumber,
        ["event"] = r.Event,
        ["status"] = r.Status,
        ["conclusion"] = r.Conclusion,
        ["htmlUrl"] = r.HtmlUrl,
        ["headBranch"] = r.HeadBranch,
        ["headSha"] = r.HeadSha,
        ["actor"] = r.ActorLogin,
        ["createdAt"] = r.CreatedAt,
        ["updatedAt"] = r.UpdatedAt,
    };

    private static Dictionary<string, object?> LabelDto(GitHubLabel l) => new() { ["name"] = l.Name, ["color"] = l.Color, ["description"] = l.Description };
    private static Dictionary<string, object?> MilestoneDto(GitHubMilestone m) => new() { ["number"] = m.Number, ["title"] = m.Title, ["description"] = m.Description, ["state"] = m.State, ["openIssues"] = m.OpenIssues, ["closedIssues"] = m.ClosedIssues, ["dueOn"] = m.DueOn, ["htmlUrl"] = m.HtmlUrl };
    private static Dictionary<string, object?> HookDto(GitHubHook h) => new() { ["id"] = h.Id, ["name"] = h.Name, ["active"] = h.Active, ["events"] = h.Events, ["config"] = h.Config is null ? null : new Dictionary<string, object?> { ["url"] = h.Config.Url, ["contentType"] = h.Config.ContentType, ["insecureSsl"] = h.Config.InsecureSsl }, ["htmlUrl"] = h.HtmlUrl, ["createdAt"] = h.CreatedAt, ["updatedAt"] = h.UpdatedAt };
    private static Dictionary<string, object?> TeamDto(GitHubTeam t) => new() { ["id"] = t.Id, ["name"] = t.Name, ["slug"] = t.Slug, ["description"] = t.Description, ["privacy"] = t.Privacy, ["permission"] = t.Permission };

    private static Dictionary<string, object?> RepoDto(GitHubRepo r) => new()
    {
        ["id"] = r.Id,
        ["fullName"] = r.FullName,
        ["name"] = r.Name,
        ["owner"] = r.Owner?.Login,
        ["ownerType"] = r.Owner?.Type,
        ["description"] = r.Description,
        ["private"] = r.Private,
        ["visibility"] = !string.IsNullOrEmpty(r.Visibility) ? r.Visibility : (r.Private ? "private" : "public"),
        ["fork"] = r.Fork,
        ["archived"] = r.Archived,
        ["updatedAt"] = r.UpdatedAt,
        ["defaultBranch"] = r.DefaultBranch,
        ["htmlUrl"] = r.HtmlUrl,
    };

    private static Dictionary<string, object?> BranchDto(GitHubBranch b) => new()
    {
        ["name"] = b.Name,
        ["sha"] = b.Commit?.Sha,
    };

    private static Dictionary<string, object?> CommitDto(FileCommitOutcome o) => new()
    {
        ["action"] = o.Action,
        ["path"] = o.Path,
        ["contentSha"] = o.ContentSha,
        ["commitSha"] = o.CommitSha,
        ["commitUrl"] = o.CommitHtmlUrl,
    };

    private static Dictionary<string, object?> ReleaseDto(GitHubRelease r) => new()
    {
        ["id"] = r.Id,
        ["tagName"] = r.TagName,
        ["name"] = r.Name,
        ["body"] = r.Body,
        ["draft"] = r.Draft,
        ["prerelease"] = r.Prerelease,
        ["htmlUrl"] = r.HtmlUrl,
        ["createdAt"] = r.CreatedAt,
        ["publishedAt"] = r.PublishedAt,
        ["assets"] = (r.Assets ?? new List<GitHubAsset>()).Select(a => new Dictionary<string, object?> { ["id"] = a.Id, ["name"] = a.Name, ["size"] = a.Size }).ToList(),
    };

    private object BuildPlanResponse(TaskRequest task)
    {
        if (task.Mode == UploadMode.Sync)
        {
            return new
            {
                ok = true,
                valid = task.Paths.Count == 1 && Directory.Exists(task.Paths[0]),
                mode = "sync",
                note = "仓库同步会在上传时读取 git 改动清单（忽略规则、大小上限与疑似密钥文件仍会检查）。",
                errors = task.Paths.Count != 1 ? new[] { "仓库同步一次只能选择一个本地 Git 仓库目录。" } : Array.Empty<string>(),
            };
        }

        var planner = new UploadPlanner(new IgnoreMatcher(_settings.Current.ExtraIgnores));
        var plan = planner.Plan(task);
        return new
        {
            ok = true,
            valid = plan.IsValid && plan.SensitiveFiles.Count == 0,
            mode = ModeNames.ToApi(task.Mode),
            includedPaths = plan.IncludedPaths,
            generatedPaths = plan.GeneratedPaths,
            ignoredCount = plan.IgnoredCount,
            ignoredSamples = plan.IgnoredPaths,
            totalBytes = plan.TotalBytes,
            fileCount = plan.Files.Count,
            assets = plan.Assets.Select(a => new { name = a.AssetName, isFolder = a.IsFolder, size = a.Size, fileCount = a.Files.Count }).ToList(),
            sensitiveFiles = plan.SensitiveFiles,
            conflicts = plan.Conflicts,
            errors = plan.Errors,
        };
    }

    private static object TaskResponse(TaskSnapshot s)
    {
        return new
        {
            ok = true,
            taskId = s.Id,
            status = StatusText(s.Status),
            mode = ModeNames.ToApi(s.Mode),
            owner = s.Owner,
            repo = s.Repo,
            target = s.Target,
            stage = s.Progress.Stage,
            percent = Math.Round(s.Progress.Percent, 2),
            speedBytesPerSec = Math.Round(s.Progress.BytesPerSecond, 1),
            transferredBytes = s.Progress.TransferredBytes,
            totalBytes = s.Progress.TotalBytes,
            etaSeconds = s.Progress.EtaSeconds is { } e ? Math.Round(e, 1) : (double?)null,
            currentItem = s.Progress.CurrentItem,
            result = s.Result,
            error = s.Error,
        };
    }

    private static string StatusText(TaskStatus status) => status switch
    {
        TaskStatus.Running => "running",
        TaskStatus.Succeeded => "succeeded",
        TaskStatus.Failed => "failed",
        TaskStatus.Cancelled => "cancelled",
        _ => "unknown",
    };

    private static T Deserialize<T>(byte[] body)
    {
        if (body.Length == 0)
        {
            throw new UploadException("invalid_json", "请求体不能为空。");
        }

        return JsonSerializer.Deserialize<T>(body, JsonStore.Options) ?? throw new UploadException("invalid_json", "请求体不是合法的 JSON。");
    }

    private static readonly JsonSerializerOptions Wire = new(JsonStore.Options) { WriteIndented = false };

    private static string Json(object value) => JsonSerializer.Serialize(value, Wire);

    private static string Error(string code, string message) => Json(new { ok = false, error = new { code, message } });

    private static bool FixedEquals(string a, string b)
    {
        var ba = Encoding.UTF8.GetBytes(a);
        var bb = Encoding.UTF8.GetBytes(b);
        return ba.Length == bb.Length && CryptographicOperations.FixedTimeEquals(ba, bb);
    }

    private async Task WriteResponseAsync(Stream stream, int status, string body, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var reason = status switch
        {
            200 => "OK",
            202 => "Accepted",
            400 => "Bad Request",
            401 => "Unauthorized",
            403 => "Forbidden",
            404 => "Not Found",
            405 => "Method Not Allowed",
            409 => "Conflict",
            413 => "Payload Too Large",
            _ => "Internal Server Error",
        };
        var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
        var headBytes = Encoding.ASCII.GetBytes(head);
        await stream.WriteAsync(headBytes, ct).ConfigureAwait(false);
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private sealed class HttpRequest
    {
        public string Method { get; set; } = string.Empty;
        public string Path { get; set; } = string.Empty;
        public Dictionary<string, string> Query { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Headers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public byte[] Body { get; set; } = Array.Empty<byte>();
    }

    private static async Task<HttpRequest?> ReadRequestAsync(Stream stream, CancellationToken ct)
    {
        const int maxHeaderBytes = 64 * 1024;
        const int maxBodyBytes = 4 * 1024 * 1024;
        var buffer = new byte[8192];
        using var headerBytes = new MemoryStream();
        var headerEnd = -1;
        while (headerEnd < 0)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
            if (n == 0)
            {
                return null;
            }

            headerBytes.Write(buffer, 0, n);
            if (headerBytes.Length > maxHeaderBytes)
            {
                return null;
            }

            var arr = headerBytes.GetBuffer();
            var len = (int)headerBytes.Length;
            for (var i = 0; i <= len - 4; i++)
            {
                if (arr[i] == '\r' && arr[i + 1] == '\n' && arr[i + 2] == '\r' && arr[i + 3] == '\n')
                {
                    headerEnd = i + 4;
                    break;
                }
            }
        }

        var all = headerBytes.GetBuffer();
        var headerText = Encoding.ASCII.GetString(all, 0, headerEnd - 4);
        var lines = headerText.Split("\r\n");
        var requestLine = lines[0].Split(' ');
        if (requestLine.Length < 2)
        {
            return null;
        }

        var request = new HttpRequest { Method = requestLine[0].ToUpperInvariant() };
        var target = requestLine[1];
        var q = target.IndexOf('?');
        var rawPath = q >= 0 ? target[..q] : target;
        request.Path = rawPath;
        if (q >= 0)
        {
            foreach (var part in target[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = part.IndexOf('=');
                var k = eq >= 0 ? part[..eq] : part;
                var v = eq >= 0 ? part[(eq + 1)..] : string.Empty;
                request.Query[Uri.UnescapeDataString(k.Replace('+', ' '))] = Uri.UnescapeDataString(v.Replace('+', ' '));
            }
        }

        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon > 0)
            {
                request.Headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
            }
        }

        if (request.Headers.TryGetValue("transfer-encoding", out var te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
        {
            // 本机扩展的 fetch 会带 Content-Length；这里也不接受分块请求体，避免不完整的实现。
            throw new IOException("不支持的 Transfer-Encoding");
        }

        var contentLength = 0;
        if (request.Headers.TryGetValue("content-length", out var cl))
        {
            if (!int.TryParse(cl, out contentLength) || contentLength < 0)
            {
                return null;
            }
        }

        if (contentLength > maxBodyBytes)
        {
            throw new IOException("请求体过大");
        }

        var already = (int)headerBytes.Length - headerEnd;
        var body = new byte[contentLength];
        var copied = Math.Min(already, contentLength);
        if (copied > 0)
        {
            Array.Copy(all, headerEnd, body, 0, copied);
        }

        while (copied < contentLength)
        {
            var n = await stream.ReadAsync(body.AsMemory(copied, contentLength - copied), ct).ConfigureAwait(false);
            if (n == 0)
            {
                break;
            }

            copied += n;
        }

        request.Body = body;
        return request;
    }
}
