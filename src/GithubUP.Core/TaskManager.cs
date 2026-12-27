using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace GithubUP.Core;

public sealed class TaskRunOptions
{
    /// <summary>同名 Release 附件时询问使用者；没有回调且策略为 Ask 时不会覆盖。</summary>
    public Func<AssetConflictRequest, Task<AssetConflictPolicy>>? ConflictDecision { get; set; }
    public string? AskPassPath { get; set; }
    /// <summary>仅测试使用：把快速上传的远程地址指向本地裸仓库根目录。</summary>
    public string? RemoteBaseUrl { get; set; }
}

/// <summary>应用服务：一次只跑一个上传任务；进度用事件回到界面与回环客户端；取消令牌贯穿 git 与 HTTP。</summary>
public sealed class TaskManager : IDisposable
{
    private readonly AccountService _accounts;
    private readonly SettingsService _settings;
    private readonly HistoryService _history;
    private readonly LogService _log;
    private readonly GitRunner _git;
    private readonly Func<AppSettings, IGitHubApi> _apiFactory;
    private readonly long _lfsThresholdBytes;
    private readonly long _releaseSplitThresholdBytes;
    private readonly string _releaseSplitVolumeSize;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sync = new();
    private Run? _current;
    private Run? _lastRun;
    private TaskSnapshot? _lastSnapshot;

    private static readonly Regex WritingRegex = new(@"Writing objects:\s*(\d+)%\s*\((\d+)/(\d+)\),\s*([\d.]+)\s+([KMG]?i?B)", RegexOptions.Compiled);
    private static readonly Regex CompressingRegex = new(@"Compressing objects:\s*(\d+)%", RegexOptions.Compiled);
    private static readonly Regex CountingRegex = new(@"(?:remote:\s*)?(?:Enumerating|Counting|Compressing|Total \d+)", RegexOptions.Compiled);
    private static readonly Regex LfsUploadRegex = new(@"Uploading LFS objects:\s*(\d+)%", RegexOptions.Compiled);

    public TaskManager(AccountService accounts, SettingsService settings, HistoryService history, LogService log, GitRunner? git = null, Func<AppSettings, IGitHubApi>? apiFactory = null, long lfsThresholdBytes = UploadPlanner.DefaultMaxFileBytes, long releaseSplitThresholdBytes = UploadPlanner.DefaultMaxReleaseAssetBytes, string releaseSplitVolumeSize = SplitArchiveService.DefaultVolumeSize)
    {
        _accounts = accounts;
        _settings = settings;
        _history = history;
        _log = log;
        _git = git ?? new GitRunner();
        _apiFactory = apiFactory ?? (s => GitHubClient.Create(s));
        _lfsThresholdBytes = lfsThresholdBytes;
        _releaseSplitThresholdBytes = releaseSplitThresholdBytes > 0 ? releaseSplitThresholdBytes : UploadPlanner.DefaultMaxReleaseAssetBytes;
        _releaseSplitVolumeSize = string.IsNullOrWhiteSpace(releaseSplitVolumeSize) ? SplitArchiveService.DefaultVolumeSize : releaseSplitVolumeSize.Trim();
        _log.LineWritten += OnLogLine;
    }

    public event Action<TaskSnapshot>? StateChanged;

    public bool IsBusy
    {
        get
        {
            lock (_sync)
            {
                return _current is not null && !_current.Completion.Task.IsCompleted;
            }
        }
    }

    public TaskSnapshot? LastSnapshot
    {
        get
        {
            lock (_sync)
            {
                return _lastSnapshot;
            }
        }
    }

    public string? CurrentTaskId
    {
        get
        {
            lock (_sync)
            {
                return (_current ?? _lastRun)?.Id;
            }
        }
    }

    public Task<TaskSnapshot> WaitForCompletionAsync(string id)
    {
        lock (_sync)
        {
            var run = _current ?? _lastRun;
            if (run is not null && run.Id == id)
            {
                return run.Completion.Task;
            }
        }

        return Task.FromResult(new TaskSnapshot { Id = id, Status = TaskStatus.Failed, Error = new TaskErrorInfo { Code = "not_found", Message = "找不到这个任务。" } });
    }

    public async Task<TaskSnapshot> StartAsync(TaskRequest request, TaskRunOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await _gate.WaitAsync(0, ct).ConfigureAwait(false))
        {
            throw new UploadException("busy", "已有上传任务在进行中，请等它结束或先取消。");
        }

        var run = new Run
        {
            Id = Guid.NewGuid().ToString("N")[..12],
            Request = CloneRequest(request),
            Options = options ?? new TaskRunOptions(),
            StartedAt = DateTimeOffset.Now,
        };

        try
        {
            await PrepareAsync(run, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            run.Cts.Dispose();
            _gate.Release();
            if (ex is UploadException ue)
            {
                _log.Error("任务未能开始：" + ue.Message);
                throw;
            }

            if (ex is OperationCanceledException)
            {
                throw new UploadException("cancelled", "已取消。");
            }

            _log.Error("启动任务失败：" + ex.Message);
            throw new UploadException("internal", "启动任务失败：" + ex.Message, ex.ToString());
        }

        lock (_sync)
        {
            _current = run;
            _lastSnapshot = SnapshotOf(run);
        }

        RaiseState(run);
        _ = Task.Run(() => ExecuteAsync(run));
        return SnapshotOf(run);
    }

    public bool Cancel(string? taskId = null)
    {
        Run? run;
        lock (_sync)
        {
            run = _current;
        }

        if (run is null || run.Completion.Task.IsCompleted)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(taskId) && !string.Equals(taskId, run.Id, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            _log.Warn($"已请求取消任务 {run.Id}。");
            run.Cts.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    public TaskSnapshot? Get(string? taskId)
    {
        lock (_sync)
        {
            var run = _current ?? _lastRun;
            if (run is null)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(taskId) && !string.Equals(taskId, run.Id, StringComparison.Ordinal))
            {
                return null;
            }

            return SnapshotOf(run);
        }
    }

    public IReadOnlyList<string> GetLogTail(string taskId, int tail)
    {
        tail = Math.Clamp(tail, 1, 500);
        lock (_sync)
        {
            var run = _current ?? _lastRun;
            if (run is null || !string.Equals(run.Id, taskId, StringComparison.Ordinal))
            {
                return Array.Empty<string>();
            }

            return run.LogLines.Skip(Math.Max(0, run.LogLines.Count - tail)).ToList();
        }
    }

    public void Dispose()
    {
        _log.LineWritten -= OnLogLine;
        try
        {
            Cancel();
        }
        catch
        {
        }
    }

    private void OnLogLine(string line)
    {
        lock (_sync)
        {
            var run = _current;
            if (run is null)
            {
                return;
            }

            run.LogLines.Add(line);
            if (run.LogLines.Count > 4000)
            {
                run.LogLines.RemoveRange(0, run.LogLines.Count - 4000);
            }
        }
    }

    private async Task PrepareAsync(Run run, CancellationToken ct)
    {
        var req = run.Request;
        run.Settings = _settings.Current;
        var settings = run.Settings;

        if (req.Paths is null || req.Paths.Count == 0)
        {
            throw new UploadException("invalid_args", "至少要提供一个文件或文件夹路径。");
        }

        req.Owner = (req.Owner ?? string.Empty).Trim();
        req.Repo = (req.Repo ?? string.Empty).Trim();
        req.Branch = (req.Branch ?? string.Empty).Trim();
        req.Tag = (req.Tag ?? string.Empty).Trim();
        req.Message = string.IsNullOrWhiteSpace(req.Message) ? AppPaths.DefaultCommitMessage : req.Message.Trim();

        var ownerError = NameValidator.ValidateOwner(req.Owner);
        if (ownerError is not null)
        {
            throw new UploadException("invalid_args", ownerError);
        }

        var repoError = NameValidator.ValidateRepoName(req.Repo);
        if (repoError is not null)
        {
            throw new UploadException("invalid_args", repoError);
        }

        switch (req.Mode)
        {
            case UploadMode.Quick:
                if (string.IsNullOrEmpty(req.Branch))
                {
                    req.Branch = settings.DefaultBranch;
                }

                var branchError = NameValidator.ValidateBranchName(req.Branch);
                if (branchError is not null)
                {
                    throw new UploadException("invalid_args", branchError);
                }

                break;
            case UploadMode.Sync:
                if (!string.IsNullOrEmpty(req.Branch))
                {
                    var syncBranchError = NameValidator.ValidateBranchName(req.Branch);
                    if (syncBranchError is not null)
                    {
                        throw new UploadException("invalid_args", syncBranchError);
                    }
                }

                if (req.Paths.Count != 1)
                {
                    throw new UploadException("invalid_args", "仓库同步一次只能选择一个本地 Git 仓库目录。");
                }

                if (!Directory.Exists(req.Paths[0]))
                {
                    throw new UploadException("invalid_args", "仓库同步需要一个已存在的本地 Git 仓库目录：" + req.Paths[0]);
                }

                break;
            case UploadMode.Release:
                var tagError = NameValidator.ValidateTagName(req.Tag);
                if (tagError is not null)
                {
                    throw new UploadException("invalid_args", tagError);
                }

                break;
        }

        var (account, token) = _accounts.Resolve(req.AccountId);
        run.Account = account;
        run.Token = token;
        _log.Redactor.AddSecret(token);

        var gitError = string.Empty;
        var gitLocation = _git.Resolve(settings, null, out gitError);
        if (gitLocation is null)
        {
            throw new UploadException("git_missing", gitError ?? "找不到 git.exe。");
        }

        run.Git = gitLocation;

        if (req.Mode != UploadMode.Sync)
        {
            var planner = new UploadPlanner(new IgnoreMatcher(settings.ExtraIgnores), maxFileBytes: _lfsThresholdBytes, maxLfsFileBytes: settings.UseLfsForLargeFiles ? UploadPlanner.DefaultMaxLfsFileBytes : 0, maxSplitFileBytes: _releaseSplitThresholdBytes);
            var plan = planner.Plan(req);
            run.Plan = plan;
            if (plan.Errors.Count > 0)
            {
                throw new UploadException("invalid_args", string.Join("\n", plan.Errors));
            }

            if (plan.Conflicts.Count > 0)
            {
                throw new UploadException("name_conflict", string.Join("\n", plan.Conflicts));
            }

            if (plan.SensitiveFiles.Count > 0 && !req.AllowSensitive)
            {
                var sample = string.Join("、", plan.SensitiveFiles.Take(6));
                var more = plan.SensitiveFiles.Count > 6 ? $" 等 {plan.SensitiveFiles.Count} 个" : string.Empty;
                throw new UploadException("sensitive", $"发现疑似密钥或证书文件：{sample}{more}。已停止，没有上传任何内容。如确认要上传，请在界面上再次确认后重试。");
            }
        }

        run.Snapshot = new TaskSnapshot
        {
            Id = run.Id,
            Status = TaskStatus.Running,
            StartedAt = run.StartedAt,
            Mode = req.Mode,
            Owner = req.Owner,
            Repo = req.Repo,
            Target = req.Mode == UploadMode.Release ? req.Tag : req.Branch,
            Progress = new TaskProgress { Stage = "准备中", Percent = 0, CurrentItem = "等待开始" },
        };
        run.LastPublish = Stopwatch.GetTimestamp();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    private async Task ExecuteAsync(Run run)
    {
        var ct = run.Cts.Token;
        try
        {
            _log.Info($"任务 {run.Id} 开始：{ModeLabel(run.Request.Mode)} → {run.Request.Owner}/{run.Request.Repo}");
            switch (run.Request.Mode)
            {
                case UploadMode.Quick:
                    await RunQuickAsync(run, ct).ConfigureAwait(false);
                    break;
                case UploadMode.Sync:
                    await RunSyncAsync(run, ct).ConfigureAwait(false);
                    break;
                case UploadMode.Release:
                    await RunReleaseAsync(run, ct).ConfigureAwait(false);
                    break;
            }

            run.Snapshot.Status = TaskStatus.Succeeded;
            run.Snapshot.FinishedAt = DateTimeOffset.Now;
            run.Snapshot.Progress.Stage = "完成";
            run.Snapshot.Progress.Percent = 100;
            run.Snapshot.Progress.CurrentItem = string.Empty;
            run.Snapshot.Progress.EtaSeconds = 0;
            _log.Info($"任务 {run.Id} 完成：" + (run.Snapshot.Result?.Message ?? "成功"));
            try
            {
                _history.Record(new HistoryItem
                {
                    Mode = run.Request.Mode,
                    Owner = run.Request.Owner,
                    Repo = run.Request.Repo,
                    Branch = run.Request.Mode == UploadMode.Release ? string.Empty : (run.ResultBranch ?? run.Request.Branch),
                    Tag = run.Request.Mode == UploadMode.Release ? run.Request.Tag : string.Empty,
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warn("写入历史记录失败：" + ex.Message);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            run.Snapshot.Status = TaskStatus.Cancelled;
            run.Snapshot.Error = new TaskErrorInfo { Code = "cancelled", Message = "已取消上传，没有把任务显示为成功。" };
            run.Snapshot.FinishedAt = DateTimeOffset.Now;
            run.Snapshot.Progress.Stage = "已取消";
            run.Snapshot.Progress.CurrentItem = string.Empty;
            _log.Warn($"任务 {run.Id} 已取消。");
        }
        catch (UploadException ex)
        {
            Fail(run, ex.Code, ex.Message, ex.Detail);
        }
        catch (Exception ex)
        {
            Fail(run, "internal", "发生未预期的错误：" + ex.Message, ex.ToString());
        }
        finally
        {
            try
            {
                (run.Api as IDisposable)?.Dispose();
            }
            catch
            {
            }

            lock (_sync)
            {
                _lastRun = run;
                _lastSnapshot = SnapshotOf(run);
                if (ReferenceEquals(_current, run))
                {
                    _current = null;
                }
            }

            RaiseState(run, force: true);
            run.Cts.Dispose();
            _gate.Release();
            run.Completion.TrySetResult(SnapshotOf(run));
        }
    }

    private void Fail(Run run, string code, string message, string? detail)
    {
        run.Snapshot.Status = TaskStatus.Failed;
        run.Snapshot.Error = new TaskErrorInfo { Code = code, Message = message, Detail = _log.Redactor.Redact(detail) };
        run.Snapshot.FinishedAt = DateTimeOffset.Now;
        run.Snapshot.Progress.Stage = "失败";
        run.Snapshot.Progress.CurrentItem = string.Empty;
        _log.Error("任务失败：" + message);
        if (!string.IsNullOrWhiteSpace(detail))
        {
            _log.Error("原始输出：" + detail);
        }
    }

    // ───────────────────────────── 快速上传 ─────────────────────────────

    private async Task RunQuickAsync(Run run, CancellationToken ct)
    {
        var req = run.Request;
        var settings = run.Settings;
        var plan = run.Plan!;
        var api = _apiFactory(settings);
        run.Api = api;
        var token = run.Token;
        var loc = run.Git!;

        Report(run, "检查账号", 2, "GET /user", force: true);
        var user = await api.GetUserAsync(token, ct).ConfigureAwait(false);
        _log.Info("账号已确认：" + user.Login);

        Report(run, "检查仓库", 4, $"{req.Owner}/{req.Repo}", force: true);
        var repo = await api.GetRepoAsync(token, req.Owner, req.Repo, ct).ConfigureAwait(false);
        var created = false;
        if (repo is null)
        {
            var isOrg = !string.Equals(req.Owner, user.Login, StringComparison.OrdinalIgnoreCase);
            if (isOrg)
            {
                var can = await api.CanCreateInOrganizationAsync(token, req.Owner, ct).ConfigureAwait(false);
                if (!can)
                {
                    throw new UploadException("permission", $"当前账号没有在组织 {req.Owner} 下创建仓库的权限（需要组织管理员角色）。请先在 GitHub 上创建仓库，或换一个所有者。");
                }
            }

            var isPrivate = req.Visibility == RepoVisibility.Private;
            _log.Info($"仓库 {req.Owner}/{req.Repo} 不存在，正在创建（{(isPrivate ? "私人" : "公开")}）…");
            Report(run, "检查仓库", 5, "创建仓库…", force: true);
            repo = await api.CreateRepoAsync(token, req.Owner, req.Repo, isPrivate, isOrg, ct).ConfigureAwait(false);
            created = true;
            _log.Info("已创建仓库：" + repo.HtmlUrl);
        }
        else if (repo.Private != (req.Visibility == RepoVisibility.Private))
        {
            _log.Info("仓库已存在，沿用其现有可见性：" + (repo.Private ? "私人" : "公开"));
        }

        Report(run, "检查仓库", 8, "检查分支…", force: true);
        if (await api.BranchExistsAsync(token, req.Owner, req.Repo, req.Branch, ct).ConfigureAwait(false))
        {
            throw new UploadException("diverged", $"远程分支 {req.Branch} 已存在且有提交。快速上传不会强推；请改用「仓库同步」更新已有仓库，或换一个分支名/新仓库名。");
        }

        var workDir = Path.Combine(AppPaths.EffectiveWorkDir(settings.WorkDir), "quick-" + run.Id);
        run.WorkDir = workDir;
        if (Directory.Exists(workDir))
        {
            Directory.Delete(workDir, true);
        }

        Directory.CreateDirectory(workDir);
        _log.Info("正在准备临时工作副本：" + workDir);
        Report(run, "准备文件", 10, "复制到临时仓库…", force: true);

        var copied = 0;
        long done = 0;
        var copyMeter = new SpeedMeter();
        var splitSet = new HashSet<string>(plan.LargeFilesForSplit, StringComparer.Ordinal);
        foreach (var file in plan.Files)
        {
            ct.ThrowIfCancellationRequested();
            if (splitSet.Contains(file.RelativePath))
            {
                // 超过单个文件上限的文件不复制原文件；稍后在临时仓库内生成仅存储 7z 分卷，其余文件保持原样。
                continue;
            }

            var dest = Path.Combine(workDir, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            var destDir = Path.GetDirectoryName(dest);
            if (!string.IsNullOrEmpty(destDir))
            {
                Directory.CreateDirectory(destDir);
            }

            await CopyFileAsync(file.SourcePath, dest, async chunk =>
            {
                done += chunk;
                var speed = copyMeter.Update(done);
                var pct = 10 + 25.0 * SafeRatio(done, Math.Max(1, plan.TotalBytes));
                Report(run, "准备文件", pct, file.RelativePath, done, plan.TotalBytes, speed, copyMeter.Eta(plan.TotalBytes, done));
                await Task.CompletedTask;
            }, ct).ConfigureAwait(false);
            copied++;
        }

        foreach (var rel in plan.GeneratedPaths)
        {
            var dest = Path.Combine(workDir, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            await File.WriteAllBytesAsync(dest, Array.Empty<byte>(), ct).ConfigureAwait(false);
        }

        _log.Info($"已复制 {copied} 个原文件，空文件夹标记 {plan.GeneratedPaths.Count} 个。");

        var lfsTargets = plan.LargeFilesForLfs.ToList();
        if (plan.LargeFilesForSplit.Count > 0)
        {
            _log.Info($"检测到 {plan.LargeFilesForSplit.Count} 个超过单个文件上限（{FormatBytes(_releaseSplitThresholdBytes)}）的文件，将只对这些文件生成仅存储 7z 分卷（每卷 {_releaseSplitVolumeSize}）；其他文件保留原格式原样上传：{string.Join("、", plan.LargeFilesForSplit.Take(5))}");
            foreach (var rel in plan.LargeFilesForSplit)
            {
                ct.ThrowIfCancellationRequested();
                var file = plan.Files.First(f => string.Equals(f.RelativePath, rel, StringComparison.Ordinal));
                var destPath = Path.Combine(workDir, rel.Replace('/', Path.DirectorySeparatorChar));
                var destDir = Path.GetDirectoryName(destPath)!;
                Directory.CreateDirectory(destDir);
                var displayName = rel;
                var sourceSize = file.Size;
                Report(run, "分卷压缩", 25, $"仅对超大单文件分卷：{displayName}", 0, sourceSize, force: true);
                var split = await SplitArchiveService.SplitAsync(file.SourcePath, destDir, Path.GetFileName(rel), _releaseSplitVolumeSize, null, _log, bytes =>
                {
                    Report(run, "分卷压缩", 25 + 11.0 * SafeRatio(bytes, Math.Max(1, sourceSize)), displayName, bytes, sourceSize);
                }, ct).ConfigureAwait(false);
                foreach (var volume in split.Volumes)
                {
                    var volumeRel = Path.GetRelativePath(workDir, volume.FilePath).Replace('\\', '/');
                    if (volume.Size > _lfsThresholdBytes)
                    {
                        lfsTargets.Add(volumeRel);
                    }
                }

                _log.Info($"超大单文件 {displayName} 已分为 {split.Volumes.Count} 个仅存储 7z 分卷，其他文件未做任何压缩。");
            }
        }

        Report(run, "准备文件", 36, string.Empty, force: true);

        Report(run, "提交", 38, "git init", force: true);
        await GitCheckedAsync(run, loc, workDir, new[] { "init", "-b", req.Branch }, "初始化临时仓库", null, ct).ConfigureAwait(false);
        if (lfsTargets.Count > 0)
        {
            var trackTargets = lfsTargets.Distinct(StringComparer.Ordinal).ToList();
            _log.Info($"检测到 {trackTargets.Count} 个超过 Git LFS 阈值的文件/分卷，将使用 Git LFS 上传：{string.Join("、", trackTargets.Take(5))}");
            Report(run, "配置 Git LFS", 39, "git lfs track …", force: true);
            await GitLfsConfigurator.ConfigureAsync(_git, loc, workDir, trackTargets, _log, ct).ConfigureAwait(false);
        }

        var identity = new[]
        {
            "-c", "user.name=" + settings.CommitAuthorName,
            "-c", "user.email=" + settings.CommitAuthorEmail,
            "-c", "commit.gpgsign=false",
            "-c", "core.autocrlf=false",
            "-c", "core.safecrlf=false",
            "-c", "core.quotepath=false",
        };
        await GitCheckedAsync(run, loc, workDir, identity.Concat(new[] { "add", "-A", "--", "." }).ToArray(), "git add", null, ct).ConfigureAwait(false);
        Report(run, "提交", 48, "git commit", force: true);
        var commit = await GitCheckedAsync(run, loc, workDir, identity.Concat(new[] { "-c", "core.hooksPath=NUL", "commit", "-m", req.Message }).ToArray(), "git commit", null, ct).ConfigureAwait(false);
        var commitLine = commit.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        _log.Info("已提交：" + (string.IsNullOrEmpty(commitLine) ? req.Message : commitLine));

        var sha = (await GitCheckedAsync(run, loc, workDir, new[] { "rev-parse", "HEAD" }, "读取提交编号", null, ct).ConfigureAwait(false)).StdOut.Trim();
        var remoteUrl = BuildQuickRemoteUrl(run, req.Owner, req.Repo);
        await GitCheckedAsync(run, loc, workDir, new[] { "remote", "add", "origin", remoteUrl }, "设置 remote", null, ct).ConfigureAwait(false);

        Report(run, "推送到 GitHub", 60, "git push", force: true);
        var pushArgs = new List<string>();
        pushArgs.AddRange(ProxyConfig(run, network: true));
        pushArgs.AddRange(new[] { "-c", "credential.helper=", "push", "-u", "origin", req.Branch, "--progress" });
        var pushEnv = BuildAuthEnv(run, IsGitHubHttps(remoteUrl), user.Login, loc);
        var push = await _git.RunAsync(loc, workDir, pushArgs, pushEnv, ct, null, line => OnPushLine(run, line, 62, 33)).ConfigureAwait(false);
        if (push.ExitCode != 0)
        {
            _log.Error("git push 失败，临时副本保留在：" + workDir);
            throw GitRunner.Classify("git push", push);
        }

        _log.Info("推送完成。");
        var repoHtml = repo.HtmlUrl;
        run.ResultBranch = req.Branch;
        run.Snapshot.Result = new TaskResultInfo
        {
            Mode = "quick",
            RepoUrl = repoHtml,
            CommitUrl = repoHtml.TrimEnd('/') + "/commit/" + sha,
            CommitSha = sha,
            Branch = req.Branch,
            Visibility = repo.Private ? "private" : "public",
            UploadedPaths = plan.IncludedPaths.Count,
            IgnoredCount = plan.IgnoredCount,
            TotalBytes = plan.TotalBytes,
            RepoCreated = created,
            Message = $"已上传到 {req.Owner}/{req.Repo} @ {req.Branch}" + (plan.LargeFilesForSplit.Count > 0 ? $"（{plan.LargeFilesForSplit.Count} 个超过上限的单文件已自动转为仅存储 7z 分卷，其余文件保留原格式）" : string.Empty),
        };
        _log.Info("仓库地址：" + repoHtml);

        if (settings.DeleteTempAfterSuccess)
        {
            TryDeleteDir(workDir, "临时副本");
        }
        else
        {
            _log.Info("按设置保留临时副本：" + workDir);
        }
    }

    // ───────────────────────────── 仓库同步 ─────────────────────────────

    private async Task RunSyncAsync(Run run, CancellationToken ct)
    {
        var req = run.Request;
        var settings = run.Settings;
        var loc = run.Git!;
        var api = _apiFactory(settings);
        run.Api = api;
        var token = run.Token;
        var selectedDir = Path.GetFullPath(req.Paths[0]);

        Report(run, "检查账号", 2, "GET /user", force: true);
        var user = await api.GetUserAsync(token, ct).ConfigureAwait(false);
        _log.Info("账号已确认：" + user.Login);

        Report(run, "检查仓库", 5, selectedDir, force: true);
        var cwd = selectedDir;
        var top = await _git.RunAsync(loc, cwd, new[] { "-c", "core.quotepath=false", "rev-parse", "--show-toplevel" }, null, ct).ConfigureAwait(false);
        if (top.ExitCode != 0)
        {
            throw GitRunner.Classify("读取本地仓库", top);
        }

        var toplevel = top.StdOut.Trim().TrimEnd('\\', '/').Trim();
        if (string.IsNullOrEmpty(toplevel) || !Directory.Exists(toplevel))
        {
            throw new UploadException("not_a_repo", "无法确定这个目录所属的 Git 仓库根目录。");
        }

        cwd = toplevel;
        run.WorkDir = cwd;
        _log.Info("本地仓库根目录：" + cwd);

        string currentBranch;
        var headRef = await _git.RunAsync(loc, cwd, new[] { "symbolic-ref", "--quiet", "--short", "HEAD" }, null, ct).ConfigureAwait(false);
        currentBranch = headRef.ExitCode == 0 ? headRef.StdOut.Trim() : string.Empty;
        if (!string.IsNullOrEmpty(currentBranch) && NameValidator.ValidateBranchName(currentBranch) is not null)
        {
            currentBranch = string.Empty;
        }

        var target = string.IsNullOrEmpty(req.Branch) ? currentBranch : req.Branch;
        if (string.IsNullOrEmpty(target))
        {
            throw new UploadException("detached_head", "当前仓库处于游离 HEAD（或尚未有任何提交），无法确定要推送的分支。请先切换到某个分支，或在分支栏填写目标分支名。");
        }

        var branchError = NameValidator.ValidateBranchName(target);
        if (branchError is not null)
        {
            throw new UploadException("invalid_args", branchError);
        }

        var origin = await _git.RunAsync(loc, cwd, new[] { "remote", "get-url", "origin" }, null, ct).ConfigureAwait(false);
        var hasOrigin = origin.ExitCode == 0 && !string.IsNullOrWhiteSpace(origin.StdOut);
        var originUrl = hasOrigin ? origin.StdOut.Trim() : string.Empty;
        string? slugOwner = null;
        string? slugRepo = null;
        var githubRemote = false;
        GitHubRepo? repo = null;

        if (hasOrigin)
        {
            if (TryParseGitHubRemote(originUrl, out var o, out var r))
            {
                slugOwner = o;
                slugRepo = r;
                githubRemote = true;
            }
            else
            {
                _log.Info("origin 指向非 GitHub 地址，将按原远程推送：" + originUrl);
            }
        }
        else
        {
            slugOwner = req.Owner;
            slugRepo = req.Repo;
            githubRemote = !string.IsNullOrEmpty(run.Options.RemoteBaseUrl);
        }

        string repoHtml;
        if (githubRemote || !hasOrigin)
        {
            repo = await api.GetRepoAsync(token, slugOwner!, slugRepo!, ct).ConfigureAwait(false);
            if (repo is null)
            {
                throw new UploadException("repo_not_found", $"远程仓库 {slugOwner}/{slugRepo} 不存在，或当前令牌无权访问。请确认仓库名；如果是新项目，请先用「快速上传」创建。");
            }

            repoHtml = repo.HtmlUrl;
            if (!hasOrigin)
            {
                var url = BuildSyncRemoteUrl(run, slugOwner!, slugRepo!);
                await GitCheckedAsync(run, loc, cwd, new[] { "remote", "add", "origin", url }, "补上 origin", null, ct).ConfigureAwait(false);
                _log.Info("本地仓库原本没有 origin，已补上：" + url);
                originUrl = url;
                hasOrigin = true;
            }
        }
        else
        {
            repoHtml = originUrl;
        }

        string pushRemote;
        if (run.Options.RemoteBaseUrl is { Length: > 0 } && !hasOrigin)
        {
            pushRemote = "origin";
        }
        else if (githubRemote)
        {
            pushRemote = (run.Options.RemoteBaseUrl is { Length: > 0 } && !originUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                ? "origin"
                : $"https://github.com/{slugOwner}/{slugRepo}.git";
        }
        else
        {
            pushRemote = "origin";
        }

        // 改动清单、敏感文件与大小检查（只统计未忽略的改动）。
        Report(run, "检查改动", 15, "git status", force: true);
        var status = await _git.RunAsync(loc, cwd, new[] { "-c", "core.quotepath=false", "status", "--porcelain=v1", "-z", "-uall", "--no-renames" }, null, ct).ConfigureAwait(false);
        if (status.ExitCode != 0)
        {
            throw GitRunner.Classify("读取本地改动", status);
        }

        var entries = ParsePorcelainZ(status.StdOut);
        var tooLarge = new List<string>();
        var lfsOversize = new List<string>();
        var largeForLfs = new List<string>();
        var sensitive = new List<string>();
        long changedBytes = 0;
        var existingChanged = 0;
        foreach (var (code, path) in entries)
        {
            if (code.Length >= 2 && code[1] == 'D')
            {
                continue;
            }

            var full = Path.Combine(cwd, path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
            {
                continue;
            }

            var info = new FileInfo(full);
            changedBytes += info.Length;
            existingChanged++;
            if (info.Length > _lfsThresholdBytes)
            {
                if (!settings.UseLfsForLargeFiles)
                {
                    tooLarge.Add(path + "（" + FormatBytes(info.Length) + "）");
                }
                else if (info.Length > UploadPlanner.DefaultMaxLfsFileBytes)
                {
                    lfsOversize.Add(path + "（" + FormatBytes(info.Length) + "）");
                }
                else
                {
                    largeForLfs.Add(path);
                }
            }

            if (SensitiveFileDetector.Detect(path) is not null)
            {
                sensitive.Add(path);
            }
        }

        if (tooLarge.Count > 0)
        {
            throw new UploadException("too_large", "超过 100MB（100 MiB = 104,857,600 字节）的改动不能放进普通 Git 提交：" + string.Join("、", tooLarge.Take(3)) + "。可在「设置」中开启「超过 100 MiB 使用 Git LFS」后重试，或改为 Release 附件（单附件上限 2GB）。");
        }

        if (lfsOversize.Count > 0)
        {
            throw new UploadException("too_large", "超过 2GB 的文件无法通过 GitHub 普通 Git 或 Git LFS 提交：" + string.Join("、", lfsOversize.Take(3)) + "。GitHub Release 单附件上限同样为 2GB，请先拆分文件。");
        }

        if (sensitive.Count > 0 && !req.AllowSensitive)
        {
            throw new UploadException("sensitive", "改动中包含疑似密钥或证书文件：" + string.Join("、", sensitive.Take(6)) + "。已停止，没有提交也没有推送。");
        }

        if (entries.Count == 0)
        {
            FinishNothingToCommit(run, repoHtml, target, githubRemote ? (repo?.Private ?? false) : false);
            return;
        }

        Report(run, "提交", 28, "git add -A", force: true);
        if (largeForLfs.Count > 0)
        {
            _log.Info($"检测到 {largeForLfs.Count} 个超过 100 MiB 的改动，将使用 Git LFS 跟踪（会写入/更新 .gitattributes 并随本次一起提交）：{string.Join("、", largeForLfs.Take(5))}");
            Report(run, "配置 Git LFS", 30, "git lfs track …", force: true);
            await GitLfsConfigurator.ConfigureAsync(_git, loc, cwd, largeForLfs, _log, ct).ConfigureAwait(false);
        }
        var identity = new[]
        {
            "-c", "user.name=" + settings.CommitAuthorName,
            "-c", "user.email=" + settings.CommitAuthorEmail,
            "-c", "commit.gpgsign=false",
            "-c", "core.quotepath=false",
        };
        await GitCheckedAsync(run, loc, cwd, identity.Concat(new[] { "add", "-A" }).ToArray(), "git add", null, ct).ConfigureAwait(false);
        var staged = await _git.RunAsync(loc, cwd, new[] { "diff", "--cached", "--quiet" }, null, ct).ConfigureAwait(false);
        if (staged.ExitCode == 0)
        {
            FinishNothingToCommit(run, repoHtml, target, githubRemote ? (repo?.Private ?? false) : false);
            return;
        }

        if (staged.ExitCode != 1)
        {
            throw GitRunner.Classify("检查暂存区", staged);
        }

        Report(run, "提交", 40, "git commit", force: true);
        var commit = await GitCheckedAsync(run, loc, cwd, identity.Concat(new[] { "commit", "-m", req.Message }).ToArray(), "git commit", null, ct).ConfigureAwait(false);
        var commitLine = commit.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        _log.Info("已提交：" + (string.IsNullOrEmpty(commitLine) ? req.Message : commitLine));
        var sha = (await GitCheckedAsync(run, loc, cwd, new[] { "rev-parse", "HEAD" }, "读取提交编号", null, ct).ConfigureAwait(false)).StdOut.Trim();

        var useAuth = githubRemote && pushRemote.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        var authEnv = BuildAuthEnv(run, useAuth, user.Login, loc);

        Report(run, "检查远程分支", 55, "git fetch", force: true);
        var fetchArgs = new List<string>();
        fetchArgs.AddRange(ProxyConfig(run, network: true));
        fetchArgs.AddRange(new[] { "-c", "credential.helper=", "fetch", "--no-tags", pushRemote, target });
        var fetch = await _git.RunAsync(loc, cwd, fetchArgs, authEnv, ct).ConfigureAwait(false);
        if (fetch.ExitCode != 0)
        {
            var fetchText = fetch.Combined.ToLowerInvariant();
            var missingRef = fetchText.Contains("couldn't find remote ref") || fetchText.Contains("could not find remote ref");
            if (!missingRef)
            {
                throw GitRunner.Classify("读取远程分支", fetch);
            }

            _log.Info("远程还没有分支 " + target + "，将作为新分支推送。");
        }
        else
        {
            var ancestor = await _git.RunAsync(loc, cwd, new[] { "merge-base", "--is-ancestor", "FETCH_HEAD", sha }, null, ct).ConfigureAwait(false);
            if (ancestor.ExitCode == 1)
            {
                throw new UploadException("diverged", $"本地分支与远程 {target} 已分歧：远程有本地没有的提交。已停止，不会强推。请先拉取并合并远程改动后再试，或放弃本次上传。", ancestor.Combined);
            }

            if (ancestor.ExitCode != 0)
            {
                throw GitRunner.Classify("检查分支关系", ancestor);
            }
        }

        Report(run, "推送到 GitHub", 62, "git push", force: true);
        var pushArgs = new List<string>();
        pushArgs.AddRange(ProxyConfig(run, network: true));
        pushArgs.AddRange(new[] { "-c", "credential.helper=", "push" });
        if (pushRemote == "origin" && string.Equals(target, currentBranch, StringComparison.Ordinal))
        {
            pushArgs.AddRange(new[] { "-u", "origin", target, "--progress" });
        }
        else
        {
            pushArgs.AddRange(new[] { pushRemote, $"HEAD:refs/heads/{target}", "--progress" });
        }

        var push = await _git.RunAsync(loc, cwd, pushArgs, authEnv, ct, null, line => OnPushLine(run, line, 62, 33)).ConfigureAwait(false);
        if (push.ExitCode != 0)
        {
            throw GitRunner.Classify("git push", push);
        }

        _log.Info("推送完成。");
        run.ResultBranch = target;
        run.Snapshot.Result = new TaskResultInfo
        {
            Mode = "sync",
            RepoUrl = repoHtml,
            CommitUrl = githubRemote ? repoHtml.TrimEnd('/') + "/commit/" + sha : null,
            CommitSha = sha,
            Branch = target,
            Visibility = repo is not null ? (repo.Private ? "private" : "public") : "public",
            UploadedPaths = existingChanged,
            IgnoredCount = 0,
            TotalBytes = changedBytes,
            RepoCreated = false,
            Message = $"已同步 {req.Owner}/{req.Repo} @ {target}",
        };
        _log.Info("仓库地址：" + repoHtml);
    }

    private void FinishNothingToCommit(Run run, string repoHtml, string target, bool isPrivate)
    {
        run.ResultBranch = target;
        _log.Info("没有需要提交的内容，未创建空提交。");
        run.Snapshot.Result = new TaskResultInfo
        {
            Mode = "sync",
            RepoUrl = repoHtml,
            Branch = target,
            Visibility = isPrivate ? "private" : "public",
            NothingToCommit = true,
            Message = "没有需要提交的内容。",
        };
    }

    // ───────────────────────────── Release 附件 ─────────────────────────────

    private async Task RunReleaseAsync(Run run, CancellationToken ct)
    {
        var req = run.Request;
        var settings = run.Settings;
        var plan = run.Plan!;
        var api = _apiFactory(settings);
        run.Api = api;
        var token = run.Token;
        var workDir = Path.Combine(AppPaths.EffectiveWorkDir(settings.WorkDir), "release-" + run.Id);
        Directory.CreateDirectory(workDir);
        try
        {
            Report(run, "检查账号", 2, "GET /user", force: true);
            var user = await api.GetUserAsync(token, ct).ConfigureAwait(false);
            _log.Info("账号已确认：" + user.Login);

            Report(run, "检查仓库", 4, $"{req.Owner}/{req.Repo}", force: true);
            var repo = await api.GetRepoAsync(token, req.Owner, req.Repo, ct).ConfigureAwait(false);
            if (repo is null)
            {
                throw new UploadException("repo_not_found", $"仓库 {req.Owner}/{req.Repo} 不存在，或当前令牌无权访问。发布附件需要一个已有的仓库，请先用「快速上传」创建。");
            }

            Report(run, "准备发布", 6, "查找 Release…", force: true);
            var release = await api.GetReleaseByTagAsync(token, req.Owner, req.Repo, req.Tag, ct).ConfigureAwait(false);
            if (release is null)
            {
                _log.Info($"tag {req.Tag} 还没有对应的 Release，正在创建（标题使用 tag 名）…");
                release = await api.CreateReleaseAsync(token, req.Owner, req.Repo, req.Tag, ct).ConfigureAwait(false);
                _log.Info("已创建 Release：" + release.HtmlUrl);
            }
            else
            {
                _log.Info("使用已有 Release：" + release.HtmlUrl);
            }

            var existing = await api.ListReleaseAssetsAsync(token, req.Owner, req.Repo, release.Id, ct).ConfigureAwait(false);
            var taken = new HashSet<string>(existing.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);

            // 1. 准备：Release 附件一律使用原始文件，不压缩、不打包（文件夹已在计划阶段展开为逐个文件）。
            var prepared = new List<(PlanAsset Asset, string Path, long Size)>();
            for (var i = 0; i < plan.Assets.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var asset = plan.Assets[i];
                if (asset.IsFolder || !File.Exists(asset.SourcePath))
                {
                    throw new UploadException("io", $"找不到 Release 附件源文件：{asset.AssetName}（{asset.SourcePath}）");
                }

                var size = new FileInfo(asset.SourcePath).Length;
                prepared.Add((asset, asset.SourcePath, size));
            }

            // 1.5 超过分卷阈值的附件（默认 2GB）：自动打成仅存储 7z 分卷（默认每卷 2000MB），不直接上传原始大文件。
            var units = new List<ReleaseUnit>();
            var splitSourceCount = 0;
            var splitVolumeCount = 0;
            for (var i = 0; i < prepared.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var item = prepared[i];
                if (item.Size > _releaseSplitThresholdBytes)
                {
                    Report(run, "压缩分卷", 25, item.Asset.AssetName + " → 仅存储 7z 分卷", 0, item.Size, force: true);
                    _log.Info($"附件 {item.Asset.AssetName} 为 {FormatBytes(item.Size)}，超过 {FormatBytes(_releaseSplitThresholdBytes)}，将自动转为仅存储（-mx=0）7z 分卷，每卷 {_releaseSplitVolumeSize}。");
                    var outDir = Path.Combine(workDir, "split", i.ToString());
                    var sourceSize = item.Size;
                    var displayName = item.Asset.AssetName;
                    var split = await SplitArchiveService.SplitAsync(item.Path, outDir, displayName, _releaseSplitVolumeSize, null, _log, bytes =>
                    {
                        Report(run, "压缩分卷", 25 + 5.0 * SafeRatio(bytes, Math.Max(1, sourceSize)), displayName, bytes, sourceSize);
                    }, ct).ConfigureAwait(false);
                    splitSourceCount++;
                    splitVolumeCount += split.Volumes.Count;
                    var unit = new ReleaseUnit { OriginName = displayName, IsSplit = true };
                    foreach (var volume in split.Volumes)
                    {
                        unit.Items.Add((volume.FilePath, volume.AssetName, volume.Size));
                    }

                    units.Add(unit);
                    Report(run, "压缩分卷", 30, $"{displayName} 已分成 {split.Volumes.Count} 卷", sourceSize, sourceSize, force: true);
                }
                else
                {
                    var unit = new ReleaseUnit { OriginName = item.Asset.AssetName, IsSplit = false };
                    unit.Items.Add((item.Path, item.Asset.AssetName, item.Size));
                    units.Add(unit);
                }
            }

            // 2. 解决同名附件（不悄悄覆盖）：自动分卷的多个卷作为一组一起改名或覆盖，保持 .7z.001/.002 连续命名。
            foreach (var unit in units)
            {
                ct.ThrowIfCancellationRequested();
                var splitBase = unit.OriginName + ".7z.";
                unit.ConflictPolicy = req.AssetConflict == AssetConflictPolicy.Ask ? AssetConflictPolicy.Rename : req.AssetConflict;
                var hasConflict = unit.Items.Any(it => taken.Contains(it.Name)) ||
                                  (unit.IsSplit && existing.Any(a => IsVolumeOfBase(a.Name, splitBase)));
                if (hasConflict)
                {
                    var policy = req.AssetConflict;
                    while (policy == AssetConflictPolicy.Ask)
                    {
                        if (run.Options.ConflictDecision is null)
                        {
                            policy = AssetConflictPolicy.Rename;
                            break;
                        }

                        var existingAsset = existing.FirstOrDefault(a => unit.IsSplit ? IsVolumeOfBase(a.Name, splitBase) : string.Equals(a.Name, unit.OriginName, StringComparison.OrdinalIgnoreCase));
                        policy = await run.Options.ConflictDecision(new AssetConflictRequest { AssetName = unit.OriginName + (unit.IsSplit ? $"（分卷 {unit.Items.Count} 个）" : string.Empty), ExistingSize = existingAsset?.Size ?? 0 }).ConfigureAwait(false);
                        if (policy == AssetConflictPolicy.Ask)
                        {
                            throw new UploadException("cancelled_by_user", "已取消：同名附件未覆盖，也没有上传。");
                        }
                    }

                    unit.ConflictPolicy = policy;
                    if (policy == AssetConflictPolicy.Overwrite)
                    {
                        var oldOnes = existing.Where(a => unit.IsSplit ? IsVolumeOfBase(a.Name, splitBase) : unit.Items.Any(it => string.Equals(it.Name, a.Name, StringComparison.OrdinalIgnoreCase))).ToList();
                        foreach (var old in oldOnes)
                        {
                            _log.Info($"按你的选择覆盖同名附件：{old.Name}（删除旧附件 id={old.Id}）");
                            await api.DeleteReleaseAssetAsync(token, req.Owner, req.Repo, old.Id, ct).ConfigureAwait(false);
                            existing.Remove(old);
                            taken.Remove(old.Name);
                        }
                    }
                    else
                    {
                        var renamed = RenameReleaseUnit(unit, taken, existing);
                        _log.Info(unit.IsSplit
                            ? $"同名附件与已有分卷冲突，整组自动改名为 {renamed[0]} 等 {renamed.Count} 卷（不覆盖旧附件）。"
                            : $"同名附件 {unit.OriginName} 已存在，自动改名为 {renamed[0]}（不覆盖旧附件）。");
                        for (var j = 0; j < unit.Items.Count; j++)
                        {
                            var old = unit.Items[j];
                            unit.Items[j] = (old.Path, renamed[j], old.Size);
                        }
                    }
                }

                foreach (var item in unit.Items)
                {
                    taken.Add(item.Name);
                }
            }

            var totalBytes = units.Sum(u => u.Items.Sum(i => i.Size));

            // 3. 逐个上传，带真实 Content-Length 与进度
            Report(run, "上传附件", 30, string.Empty, 0, totalBytes, force: true);
            var meter = new SpeedMeter();
            long uploadedBase = 0;
            var finalNames = new List<string>();
            foreach (var unit in units)
            {
                ct.ThrowIfCancellationRequested();
                var recoveries = 0;
                while (true)
                {
                    var attemptUploaded = new List<(GitHubAsset Asset, string Name, long Size)>();
                    try
                    {
                        foreach (var item in unit.Items)
                        {
                            ct.ThrowIfCancellationRequested();
                            var baseBytes = uploadedBase;
                            var name = item.Name;
                            _log.Info($"正在上传附件 {name}（{FormatBytes(item.Size)}）…");
                            Report(run, "上传附件", 30 + 65.0 * SafeRatio(baseBytes, Math.Max(1, totalBytes)), name, baseBytes, totalBytes, meter.Speed, meter.Eta(totalBytes, baseBytes), force: true);
                            var asset = await api.UploadReleaseAssetAsync(token, req.Owner, req.Repo, release.Id, item.Path, name, sent =>
                            {
                                var current = baseBytes + sent;
                                var speed = meter.Update(current);
                                Report(run, "上传附件", 30 + 65.0 * SafeRatio(current, Math.Max(1, totalBytes)), name, current, totalBytes, speed, meter.Eta(totalBytes, current));
                            }, ct).ConfigureAwait(false);
                            attemptUploaded.Add((asset, name, item.Size));
                            uploadedBase += item.Size;
                            finalNames.Add(name);
                            _log.Info($"附件已上传：{name}（GitHub id={asset.Id}）");
                        }

                        break;
                    }
                    catch (UploadException ex) when (ex.Code == "release_asset_exists" && recoveries < 4)
                    {
                        recoveries++;
                        _log.Warn($"GitHub 提示附件名已存在（{ex.Message}）。可能是附件列表延迟或上传期间被他人改动；正在重新读取附件列表并自动处理（第 {recoveries} 次）…");
                        // 若是分卷组中途冲突，先撤回本轮刚上传的前几卷，保证同一组只保留一套连续分卷。
                        foreach (var uploaded in attemptUploaded)
                        {
                            try
                            {
                                await api.DeleteReleaseAssetAsync(token, req.Owner, req.Repo, uploaded.Asset.Id, ct).ConfigureAwait(false);
                                finalNames.Remove(uploaded.Name);
                                uploadedBase -= uploaded.Size;
                                _log.Warn($"已回滚本轮刚上传的附件 {uploaded.Name}（id={uploaded.Asset.Id}），准备整组重试。");
                            }
                            catch (Exception rollbackEx) when (rollbackEx is UploadException or HttpRequestException or IOException)
                            {
                                _log.Warn($"回滚附件 {uploaded.Name} 失败：{rollbackEx.Message}");
                            }
                        }

                        existing = await api.ListReleaseAssetsAsync(token, req.Owner, req.Repo, release.Id, ct).ConfigureAwait(false);
                        taken = new HashSet<string>(existing.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
                        if (unit.ConflictPolicy == AssetConflictPolicy.Overwrite && recoveries <= 2)
                        {
                            var oldOnes = existing.Where(a => unit.IsSplit
                                ? IsVolumeOfBase(a.Name, unit.OriginName + ".7z.")
                                : string.Equals(a.Name, unit.OriginName, StringComparison.OrdinalIgnoreCase)).ToList();
                            foreach (var old in oldOnes)
                            {
                                _log.Info($"根据覆盖策略删除 GitHub 已存在的同名附件：{old.Name}（id={old.Id}）");
                                await api.DeleteReleaseAssetAsync(token, req.Owner, req.Repo, old.Id, ct).ConfigureAwait(false);
                                existing.Remove(old);
                                taken.Remove(old.Name);
                            }

                            if (oldOnes.Count > 0)
                            {
                                // 给 GitHub 一点时间让删除生效，然后用原名重试。
                                await Task.Delay(700, ct).ConfigureAwait(false);
                            }

                            continue;
                        }

                        var renamed = RenameReleaseUnit(unit, taken, existing);
                        _log.Info(unit.IsSplit
                            ? $"同名冲突无法用原名完成，分卷整组自动改名为 {renamed[0]} 等 {renamed.Count} 卷后重试（不覆盖旧附件）。"
                            : $"同名冲突无法用原名完成，附件自动改名为 {renamed[0]} 后重试（不覆盖旧附件）。");
                        for (var j = 0; j < unit.Items.Count; j++)
                        {
                            var old = unit.Items[j];
                            unit.Items[j] = (old.Path, renamed[j], old.Size);
                        }

                        await Task.Delay(250, ct).ConfigureAwait(false);
                    }
                }
            }

            var splitNote = splitSourceCount > 0 ? $"（其中 {splitSourceCount} 个超过 {FormatBytes(_releaseSplitThresholdBytes)} 的附件已自动转为仅存储 7z 分卷，共 {splitVolumeCount} 卷，每卷上限 {_releaseSplitVolumeSize}）" : string.Empty;
            run.Snapshot.Result = new TaskResultInfo
            {
                Mode = "release",
                RepoUrl = repo.HtmlUrl,
                ReleaseUrl = release.HtmlUrl,
                Tag = req.Tag,
                Visibility = repo.Private ? "private" : "public",
                UploadedPaths = finalNames.Count,
                IgnoredCount = plan.IgnoredCount,
                TotalBytes = totalBytes,
                Assets = finalNames,
                Message = $"已发布 {finalNames.Count} 个附件到 {req.Owner}/{req.Repo} @ {req.Tag}{splitNote}",
            };
            _log.Info("Release 页面：" + release.HtmlUrl);
        }
        finally
        {
            TryDeleteDir(workDir, "Release 临时打包目录");
        }
    }

    // ───────────────────────────── 工具 ─────────────────────────────

    private string BuildQuickRemoteUrl(Run run, string owner, string repo)
    {
        if (!string.IsNullOrEmpty(run.Options.RemoteBaseUrl))
        {
            return Path.Combine(run.Options.RemoteBaseUrl, owner, repo + ".git");
        }

        return $"https://github.com/{owner}/{repo}.git";
    }

    private string BuildSyncRemoteUrl(Run run, string owner, string repo)
    {
        if (!string.IsNullOrEmpty(run.Options.RemoteBaseUrl))
        {
            return Path.Combine(run.Options.RemoteBaseUrl, owner, repo + ".git");
        }

        return $"https://github.com/{owner}/{repo}.git";
    }

    private static bool IsGitHubHttps(string remoteUrl) =>
        remoteUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && remoteUrl.Contains("github", StringComparison.OrdinalIgnoreCase) ||
        remoteUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Environment.GetEnvironmentVariable("GITHUBUP_TRUST_HTTPS_ASKPASS") == "1";

    private static Dictionary<string, string?> BuildAuthEnv(Run run, bool useAuth, string login, GitLocation loc)
    {
        var env = new Dictionary<string, string?>();
        if (!useAuth)
        {
            return env;
        }

        var askpass = run.Options.AskPassPath ?? AppPaths.AskPassPath;
        if (!File.Exists(askpass))
        {
            throw new UploadException("config", "找不到一次性凭据辅助程序 GithubUP.AskPass.exe（" + askpass + "），无法安全地把令牌交给 git。");
        }

        env["GIT_ASKPASS"] = askpass;
        env["GITHUBUP_GIT_USERNAME"] = login;
        env["GITHUBUP_GIT_TOKEN"] = run.Token;
        return env;
    }

    private static List<string> ProxyConfig(Run run, bool network)
    {
        var args = new List<string>();
        if (network && run.Settings.ProxyMode == "manual" && !string.IsNullOrWhiteSpace(run.Settings.ProxyUrl))
        {
            args.Add("-c");
            args.Add("http.proxy=" + run.Settings.ProxyUrl);
            args.Add("-c");
            args.Add("https.proxy=" + run.Settings.ProxyUrl);
        }

        return args;
    }

    private async Task<GitResult> GitCheckedAsync(Run run, GitLocation loc, string cwd, IReadOnlyList<string> args, string action, IReadOnlyDictionary<string, string?>? env, CancellationToken ct)
    {
        var result = await _git.RunAsync(loc, cwd, args, env, ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw GitRunner.Classify(action, result);
        }

        return result;
    }

    private void OnPushLine(Run run, string line, double basePercent, double span)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        var lfs = LfsUploadRegex.Match(line);
        if (lfs.Success && int.TryParse(lfs.Groups[1].Value, out var lfsPercent))
        {
            Report(run, "上传 Git LFS 对象", basePercent + span * 0.85 * (lfsPercent / 100.0), "git-lfs", force: false);
            return;
        }

        var m = WritingRegex.Match(line);
        if (m.Success)
        {
            var pct = int.Parse(m.Groups[1].Value);
            var bytes = ParseHumanBytes(m.Groups[4].Value, m.Groups[5].Value);
            var meter = run.PushMeter ??= new SpeedMeter();
            var speed = meter.Update(bytes);
            long totalEstimate = pct > 0 ? (long)(bytes / Math.Max(0.01, pct / 100.0)) : Math.Max(bytes, 1);
            var eta = speed > 0.01 && pct > 0 ? (totalEstimate - bytes) / speed : (double?)null;
            Report(run, "推送到 GitHub", basePercent + span * (pct / 100.0), "git push", bytes, Math.Max(totalEstimate, bytes), speed, eta);
            return;
        }

        var c = CompressingRegex.Match(line);
        if (c.Success)
        {
            Report(run, "推送到 GitHub", basePercent + span * 0.05, "压缩提交对象", force: false);
            return;
        }

        if (CountingRegex.IsMatch(line))
        {
            return;
        }

        _log.Info("git: " + line);
    }

    private void Report(Run run, string stage, double percent, string current, long transferred = 0, long total = 0, double speed = 0, double? eta = null, bool force = false)
    {
        var p = run.Snapshot.Progress;
        p.Stage = stage;
        p.Percent = Math.Clamp(percent, 0, 100);
        p.CurrentItem = current;
        p.TransferredBytes = Math.Max(0, transferred);
        p.TotalBytes = Math.Max(0, total);
        p.BytesPerSecond = speed > 0 ? speed : 0;
        p.EtaSeconds = eta is { } e && !double.IsNaN(e) && !double.IsInfinity(e) && e >= 0 ? Math.Min(e, 86400 * 30) : null;
        var now = Stopwatch.GetTimestamp();
        var elapsed = (now - run.LastPublish) / (double)Stopwatch.Frequency;
        if (force || elapsed >= 0.09)
        {
            run.LastPublish = now;
            RaiseState(run);
        }
    }

    private void RaiseState(Run run, bool force = false)
    {
        var snapshot = SnapshotOf(run);
        lock (_sync)
        {
            _lastSnapshot = snapshot;
        }

        try
        {
            StateChanged?.Invoke(snapshot);
        }
        catch
        {
            // 订阅者异常不能打断上传任务。
        }
    }

    private static async Task CopyFileAsync(string source, string dest, Func<long, Task> onChunk, CancellationToken ct)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        await using var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        var buffer = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            await onChunk(read).ConfigureAwait(false);
        }
    }

    private static List<(string Code, string Path)> ParsePorcelainZ(string output)
    {
        var list = new List<(string, string)>();
        foreach (var raw in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (raw.Length < 4 || raw[2] != ' ')
            {
                continue;
            }

            list.Add((raw[..2], raw[3..]));
        }

        return list;
    }

    private sealed class ReleaseUnit
    {
        public string OriginName { get; init; } = string.Empty;
        public bool IsSplit { get; init; }
        public AssetConflictPolicy ConflictPolicy { get; set; } = AssetConflictPolicy.Rename;
        public List<(string Path, string Name, long Size)> Items { get; } = new();
    }

    private static bool IsVolumeOfBase(string name, string splitBase)
    {
        return name.Length > splitBase.Length &&
               name.StartsWith(splitBase, StringComparison.OrdinalIgnoreCase) &&
               SplitArchiveService.IsVolumeSuffix(name[splitBase.Length..]);
    }

    /// <summary>为整个 Release 附件（或整组分卷）生成不与现有附件及已占用名字冲突的新名字。</summary>
    private static List<string> RenameReleaseUnit(ReleaseUnit unit, HashSet<string> taken, List<GitHubAsset> existing)
    {
        if (!unit.IsSplit)
        {
            return new List<string> { MakeUniqueName(unit.OriginName, taken) };
        }

        for (var n = 2; n < 100000; n++)
        {
            var candidateBase = $"{unit.OriginName}-{n}";
            var prefix = candidateBase + ".7z.";
            if (existing.Any(a => IsVolumeOfBase(a.Name, prefix)))
            {
                continue;
            }

            var names = new List<string>();
            var free = true;
            for (var j = 0; j < unit.Items.Count; j++)
            {
                var candidate = prefix + (j + 1).ToString("D3", CultureInfo.InvariantCulture);
                if (taken.Contains(candidate))
                {
                    free = false;
                    break;
                }

                names.Add(candidate);
            }

            if (free)
            {
                return names;
            }
        }

        var fallbackBase = $"{unit.OriginName}-{Guid.NewGuid().ToString("N")[..6]}";
        return unit.Items.Select((_, j) => fallbackBase + ".7z." + (j + 1).ToString("D3", CultureInfo.InvariantCulture)).ToList();
    }

    private static string MakeUniqueName(string name, HashSet<string> taken)
    {
        var dot = name.LastIndexOf('.');
        var (baseName, ext) = dot > 0 ? (name[..dot], name[dot..]) : (name, string.Empty);
        for (var n = 2; n < 100000; n++)
        {
            var candidate = $"{baseName}-{n}{ext}";
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }

        return name + "-" + Guid.NewGuid().ToString("N")[..6];
    }

    public static bool TryParseGitHubRemote(string url, out string owner, out string repo)
    {
        owner = string.Empty;
        repo = string.Empty;
        url = url.Trim();
        var m = Regex.Match(url, @"^(?:https?://(?:[^/@]+@)?github\.com/|git@github\.com:|ssh://git@github\.com/)([^/]+)/([^/]+?)(?:\.git)?/?$", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            owner = m.Groups[1].Value;
            repo = m.Groups[2].Value;
            return owner.Length > 0 && repo.Length > 0 && repo != ".git";
        }

        return false;
    }

    private static void TryDeleteDir(string dir, string label)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(f, FileAttributes.Normal);
                }

                Directory.Delete(dir, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static double SafeRatio(long done, long total) => total <= 0 ? 0 : Math.Clamp(done / (double)total, 0, 1);

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return bytes + " B";
        }

        string[] units = { "KB", "MB", "GB", "TB" };
        double value = bytes / 1024.0;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024.0;
            unit++;
        }

        return value.ToString(value >= 100 ? "0" : value >= 10 ? "0.0" : "0.00") + " " + units[unit];
    }

    private static long ParseHumanBytes(string number, string unit)
    {
        double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value);
        var u = unit.ToLowerInvariant();
        var factor = u.StartsWith("g") ? 1024d * 1024 * 1024 : u.StartsWith("m") ? 1024d * 1024 : u.StartsWith("k") ? 1024d : 1d;
        return (long)(value * factor);
    }

    private static string ModeLabel(UploadMode mode) => mode switch
    {
        UploadMode.Quick => "快速上传",
        UploadMode.Sync => "仓库同步",
        UploadMode.Release => "发布附件",
        _ => mode.ToString(),
    };

    private static TaskRequest CloneRequest(TaskRequest r) => new()
    {
        Mode = r.Mode,
        Paths = r.Paths.ToList(),
        Owner = r.Owner,
        Repo = r.Repo,
        Branch = r.Branch,
        Tag = r.Tag,
        Message = r.Message,
        Visibility = r.Visibility,
        AssetConflict = r.AssetConflict,
        AllowSensitive = r.AllowSensitive,
        AccountId = r.AccountId,
    };

    private static TaskSnapshot SnapshotOf(Run run)
    {
        lock (run.Sync)
        {
            var s = run.Snapshot;
            return new TaskSnapshot
            {
                Id = s.Id,
                Status = s.Status,
                Mode = s.Mode,
                Owner = s.Owner,
                Repo = s.Repo,
                Target = s.Target,
                StartedAt = s.StartedAt,
                FinishedAt = s.FinishedAt,
                Progress = new TaskProgress
                {
                    Stage = s.Progress.Stage,
                    Percent = s.Progress.Percent,
                    CurrentItem = s.Progress.CurrentItem,
                    TransferredBytes = s.Progress.TransferredBytes,
                    TotalBytes = s.Progress.TotalBytes,
                    BytesPerSecond = s.Progress.BytesPerSecond,
                    EtaSeconds = s.Progress.EtaSeconds,
                },
                Result = s.Result is null ? null : new TaskResultInfo
                {
                    Mode = s.Result.Mode,
                    RepoUrl = s.Result.RepoUrl,
                    CommitUrl = s.Result.CommitUrl,
                    CommitSha = s.Result.CommitSha,
                    ReleaseUrl = s.Result.ReleaseUrl,
                    Branch = s.Result.Branch,
                    Tag = s.Result.Tag,
                    Visibility = s.Result.Visibility,
                    UploadedPaths = s.Result.UploadedPaths,
                    IgnoredCount = s.Result.IgnoredCount,
                    TotalBytes = s.Result.TotalBytes,
                    NothingToCommit = s.Result.NothingToCommit,
                    RepoCreated = s.Result.RepoCreated,
                    Assets = s.Result.Assets.ToList(),
                    Message = s.Result.Message,
                },
                Error = s.Error is null ? null : new TaskErrorInfo { Code = s.Error.Code, Message = s.Error.Message, Detail = s.Error.Detail },
            };
        }
    }

    private sealed class Run
    {
        public string Id { get; init; } = string.Empty;
        public TaskRequest Request { get; init; } = new();
        public TaskRunOptions Options { get; init; } = new();
        public CancellationTokenSource Cts { get; } = new();
        public TaskCompletionSource<TaskSnapshot> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public DateTimeOffset StartedAt { get; init; }
        public AppSettings Settings { get; set; } = new();
        public AccountInfo Account { get; set; } = new();
        public string Token { get; set; } = string.Empty;
        public GitLocation? Git { get; set; }
        public UploadPlan? Plan { get; set; }
        public IGitHubApi? Api { get; set; }
        public TaskSnapshot Snapshot { get; set; } = new();
        public List<string> LogLines { get; } = new();
        public object Sync { get; } = new();
        public long LastPublish { get; set; }
        public SpeedMeter? PushMeter { get; set; }
        public string? WorkDir { get; set; }
        public string? ResultBranch { get; set; }
    }

    private sealed class SpeedMeter
    {
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private long _bytes;

        public double Speed { get; private set; }

        public double Update(long cumulativeBytes)
        {
            _bytes = cumulativeBytes;
            var seconds = _watch.Elapsed.TotalSeconds;
            Speed = seconds > 0.001 ? _bytes / seconds : 0;
            return Speed;
        }

        public double? Eta(long totalBytes, long doneBytes)
        {
            if (Speed <= 0.01 || totalBytes <= doneBytes)
            {
                return null;
            }

            return (totalBytes - doneBytes) / Speed;
        }
    }
}
