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
    /// <summary>Release 模式：省略或 true=文件夹合并为 zip；false=非合并传输（逐个文件作为独立附件）。</summary>
    public bool? MergeFolders { get; set; }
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
            MergeReleaseFolders = MergeFolders ?? true,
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
    private string _secret;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;

    public LoopbackServer(TaskManager tasks, AccountService accounts, LogService log, SettingsService settings, string secret, TaskRunOptions? taskOptions = null, RepositoryService? repositories = null, GitHubAdminService? admin = null)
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
            default:
                throw new UploadException("invalid_args", "未知的 action：" + (op.Action ?? "(空)") + "。可用：repo.get、repo.update、repo.delete、repo.upload、file.read、file.write、file.delete、branch.create、branch.delete、release.list、release.create、release.update、release.delete、release.delete_asset。");
        }
    }

    private static string Short(string? sha) => string.IsNullOrEmpty(sha) ? string.Empty : sha.Length <= 7 ? sha : sha[..7];

    private static Dictionary<string, object?> RepoDto(GitHubRepo r) => new()
    {
        ["fullName"] = r.FullName,
        ["name"] = r.Name,
        ["owner"] = r.Owner?.Login,
        ["description"] = r.Description,
        ["private"] = r.Private,
        ["visibility"] = r.Private ? "private" : "public",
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
