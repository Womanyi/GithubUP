using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GithubUP.Core;
using TaskStatus = GithubUP.Core.TaskStatus;

namespace GithubUP.Tests;

internal static class IntegrationTests
{
    public static void Register(Action<string, Func<Task>> add)
    {
        add("回环服务：/health 公开、其余需口令、账号响应不含令牌", LoopbackAuth);
        add("快速上传（整合）：中文路径混合、空目录 .gitkeep、新公开仓库、提交作者", QuickIntegration);
        add("快速上传：远程分支已存在时停止，不强推", QuickDiverged);
        add("仓库同步（整合）：提交并推送、应用内作者身份、无改动不造空提交", SyncIntegration);
        add("仓库同步：本地与远程分歧时停止，远程保持不变", SyncDiverged);
        add("取消任务：取消令牌贯穿 HTTP 调用，状态为已取消", CancelTask);
        add("发布附件（整合）：文件夹不压缩逐个原文件作附件、同名自动改名、不覆盖旧附件、无 zip", ReleaseIntegration);
        add("发布附件（文件夹原格式）：独立附件用 __ 表示层级、忽略规则、同名改名、字节一致", ReleaseNonMergedIntegration);
        add("Release 自动分卷（真实 7-Zip）：超过阈值转仅存储 7z 分卷、整组改名/覆盖、解压还原", ReleaseAutoSplitIntegration);
        add("Release 附件 already_exists 自动恢复：列表延迟时自动改名不覆盖、覆盖策略删除重试、分卷组回滚整组改名", ReleaseAlreadyExistsRecovery);
        add("回环 /v1/tasks：Release 文件夹始终不压缩逐个原文件，无 zip（旧 mergeFolders 参数不再生效）", LoopbackReleaseOriginalFiles);
        add("Git LFS（仓库同步，真实 git）：大文件写入指针与 .gitattributes，对象推入远程", SyncLfsIntegration);
        add("Git LFS（快速上传，真实 git）：临时仓库自动 track、提交指针并推送对象", QuickLfsIntegration);
        add("Git 快速上传分卷（真实 git + 7-Zip）：仅单个超大文件转分卷走 LFS，其余文件原样保留原格式", QuickSplitIntegration);
        add("回环 + 快速上传：完整走通 /v1/tasks、轮询进度与 /v1/tasks/{id}/log", LoopbackTaskEndToEnd);
        add("扩展状态：启用、配对、口令失效提示", ExtensionStatus);
    }

    private sealed class Env : IDisposable
    {
        public string Root { get; }
        public string DataDir { get; }
        public AccountService Accounts { get; }
        public SettingsService Settings { get; }
        public HistoryService History { get; }
        public LogService Log { get; }
        public FakeGitHubApi Fake { get; } = new();
        public TaskManager Tasks { get; }
        public readonly string Token = "ghp_IntegrationToken1234567890abcdefghij";

        public Env(string name, Action<AppSettings>? tweak = null, long lfsThresholdBytes = UploadPlanner.DefaultMaxFileBytes, long releaseSplitThresholdBytes = UploadPlanner.DefaultMaxReleaseAssetBytes, string releaseSplitVolumeSize = SplitArchiveService.DefaultVolumeSize)
        {
            Root = Path.Combine(Program.TempRoot, "integration", name);
            Program.DeleteDirHard(Root);

            DataDir = Path.Combine(Root, "data");
            Directory.CreateDirectory(DataDir);
            Environment.SetEnvironmentVariable("GITHUBUP_DATA_DIR", DataDir);
            Accounts = new AccountService(Path.Combine(DataDir, "accounts.bin"));
            Accounts.Add("测试账号", Token, "tester");
            Settings = new SettingsService(Path.Combine(DataDir, "settings.json"));
            var s = Settings.Current;
            s.WorkDir = Path.Combine(DataDir, "work");
            s.DeleteTempAfterSuccess = false;
            tweak?.Invoke(s);
            Settings.Save(s);
            History = new HistoryService(Path.Combine(DataDir, "history.json"));
            Log = new LogService(null, Path.Combine(DataDir, "logs"));
            Tasks = new TaskManager(Accounts, Settings, History, Log, new GitRunner(), _ => Fake, lfsThresholdBytes, releaseSplitThresholdBytes, releaseSplitVolumeSize);
        }

        public Task<TaskSnapshot> RunToEnd(TaskRequest request, TaskRunOptions? options = null)
        {
            return RunToEnd(this, request, options);
        }

        public static async Task<TaskSnapshot> RunToEnd(Env env, TaskRequest request, TaskRunOptions? options = null)
        {
            var started = await env.Tasks.StartAsync(request, options);
            return await env.Tasks.WaitForCompletionAsync(started.Id);
        }

        public void Dispose()
        {
            Tasks.Dispose();
        }
    }

    private static TaskRequest QuickRequest(params string[] paths) => new()
    {
        Mode = UploadMode.Quick,
        Paths = paths.ToList(),
        Owner = "tester",
        Repo = "demo-repo",
        Branch = "main",
        Visibility = RepoVisibility.Public,
    };

    private static async Task LoopbackAuth()
    {
        using var env = new Env("loopback-auth");
        var secret = "unit-test-secret-0123456789abcdef";
        await using var server = new LoopbackServer(env.Tasks, env.Accounts, env.Log, env.Settings, secret);
        var port = await server.StartAsync(48300 + Random.Shared.Next(0, 300));
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        var health = await http.GetStringAsync("/health");
        Check.Contains("\"ok\":true", health, "/health 无需口令");
        Check.Contains(AppPaths.Version, health, "/health 含版本");
        Check.True(!health.Contains(secret), "/health 不泄露口令");

        var noAuth = await http.GetAsync("/v1/accounts");
        Check.Equal(401, (int)noAuth.StatusCode, "缺少口令 → 401");
        var wrongReq = new HttpRequestMessage(HttpMethod.Get, "/v1/accounts");
        wrongReq.Headers.Add("X-GithubUP-Secret", "wrong-secret");
        Check.Equal(401, (int)(await http.SendAsync(wrongReq)).StatusCode, "错误口令 → 401");

        var okReq = new HttpRequestMessage(HttpMethod.Get, "/v1/accounts");
        okReq.Headers.Add("X-GithubUP-Secret", secret);
        var ok = await http.SendAsync(okReq);
        var body = await ok.Content.ReadAsStringAsync();
        Check.Equal(200, (int)ok.StatusCode, "正确口令 → 200");
        Check.Contains("tester", body, "返回登录名");
        Check.Contains("测试账号", body, "返回备注名");
        Check.True(!body.Contains(env.Token) && !body.Contains("ghp_"), "账号响应不含令牌");
        Check.True(!body.Contains("ijkl"), "账号响应连后四位也不返回");

        var notFound = new HttpRequestMessage(HttpMethod.Get, "/v1/nope");
        notFound.Headers.Add("X-GithubUP-Secret", secret);
        Check.Equal(404, (int)(await http.SendAsync(notFound)).StatusCode, "未知路由 404");
        Check.True(File.Exists(AppPaths.ServerStateFile), "写入状态文件 server.json");
        await server.StopAsync();
        Check.True(!File.Exists(AppPaths.ServerStateFile), "停止后删除状态文件");
    }

    private static async Task QuickIntegration()
    {
        using var env = new Env("quick");
        var sel = Path.Combine(env.Root, "sources", "项目资料");
        Program.WriteUtf8(Path.Combine(sel, "说明.txt"), "hello");
        Program.WriteUtf8(Path.Combine(sel, "子目录", "中文文件.md"), "# 标题");
        Directory.CreateDirectory(Path.Combine(sel, "空资料"));
        Program.WriteUtf8(Path.Combine(sel, "node_modules", "pkg", "index.js"), "ignored");
        var loose = Path.Combine(env.Root, "sources", "顶层散文件.txt");
        Program.WriteUtf8(loose, "loose");
        var remotes = Path.Combine(env.Root, "remotes");
        var bare = Path.Combine(remotes, "tester", "demo-repo.git");
        Directory.CreateDirectory(Path.GetDirectoryName(bare)!);
        var init = await Program.RunGitAsync(env.Root, "init", "--bare", "-b", "main", bare);
        Check.Equal(0, init.ExitCode, "创建裸仓库失败：" + init.StdErr);

        var req = QuickRequest(sel, loose);
        req.Message = "首次上传：中文提交";
        var result = await env.RunToEnd(req, new TaskRunOptions { RemoteBaseUrl = remotes });
        Check.Equal(TaskStatus.Succeeded, result.Status, "任务应成功：" + result.Error?.Message);
        Check.True(result.Result is not null, "有结果");
        Check.True(result.Result!.RepoCreated, "新建了仓库");
        Check.Equal("public", result.Result.Visibility, "默认公开");
        Check.Equal("https://github.com/tester/demo-repo", result.Result.RepoUrl, "仓库链接");
        Check.Contains("/commit/", result.Result.CommitUrl ?? string.Empty, "提交链接");
        Check.Equal(3, result.Result.UploadedPaths, "上传 3 个文件");
        Check.Equal(1, result.Result.IgnoredCount, "忽略 1 个文件");

        var author = await Program.RunGitAsync(bare, "log", "-1", "--format=%an|%ae|%s");
        Check.Equal("ManYi（LuLu）|womanyi2023@outlook.com|首次上传：中文提交", author.StdOut.Trim(), "提交作者与说明");
        var tree = await Program.RunGitAsync(bare, "-c", "core.quotepath=false", "ls-tree", "-r", "--name-only", "HEAD");
        var files = tree.StdOut.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Check.True(files.Contains("xiangmuziliao/shuoming.txt"), "文件夹与文件名中的中文转全拼后上传");
        Check.True(files.Contains("xiangmuziliao/zimulu/zhongwenwenjian.md"), "嵌套中文路径逐段转全拼");
        Check.True(files.Contains("xiangmuziliao/kongziliao/.gitkeep"), "空目录转全拼后 .gitkeep");
        Check.True(files.Contains("dingcengsanwenjian.txt"), "散落中文文件名转全拼在根上");
        Check.True(File.Exists(Path.Combine(sel, "说明.txt")) && File.Exists(Path.Combine(sel, "子目录", "中文文件.md")) && Directory.Exists(Path.Combine(sel, "空资料")), "本地源文件夹与中文文件名完全保持原样");
        Check.True(!files.Any(f => f.Any(c => c >= 0x4E00 && c <= 0x9FFF)), "远端仓库路径不含中文（全部为全拼）");
        Check.True(!files.Any(f => f.Contains("node_modules")), "忽略项没有上传");
        var head = await Program.RunGitAsync(bare, "rev-parse", "HEAD");
        Check.Equal(head.StdOut.Trim(), result.Result.CommitSha, "远程 HEAD 与结果提交号一致");

        var workDir = Path.Combine(env.DataDir, "work", "quick-" + result.Id);
        Check.True(Directory.Exists(workDir), "按设置成功后保留临时副本");
        var logText = string.Join("\n", env.Tasks.GetLogTail(result.Id, 300));
        Check.True(!logText.Contains(env.Token), "任务日志不出现令牌");
        var diskLog = string.Concat(Directory.GetFiles(Path.Combine(env.DataDir, "logs")).Select(File.ReadAllText));
        Check.True(!diskLog.Contains(env.Token) && !diskLog.Contains("ghp_"), "磁盘日志不出现令牌");
        Check.Contains("仓库地址", logText, "日志含仓库地址");
    }

    private static async Task QuickDiverged()
    {
        using var env = new Env("quick-diverged");
        env.Fake.SeedRepo("tester", "demo-repo");
        env.Fake.ExistingBranches.Add("tester/demo-repo@main");
        var file = Path.Combine(env.Root, "a.txt");
        Program.WriteUtf8(file, "a");
        var result = await env.RunToEnd(QuickRequest(file));
        Check.Equal(TaskStatus.Failed, result.Status, "应失败");
        Check.Equal("diverged", result.Error?.Code, "错误码 diverged");
        Check.Contains("不会强推", result.Error?.Message ?? string.Empty, "说明不强推");
        Check.True(!env.Fake.Calls.Contains("CreateRepo"), "不重复创建仓库");
        Check.True(!Directory.Exists(Path.Combine(env.DataDir, "work", "quick-" + result.Id)), "未进行 git 操作");
    }

    private static async Task<(string Local, string Bare)> MakeSyncedRepo(Env env, string name, string initialFile = "旧文件.txt")
    {
        var local = Path.Combine(env.Root, "local", name);
        Directory.CreateDirectory(local);
        await Program.RunGitAsync(local, "init", "-b", "main");
        Program.WriteUtf8(Path.Combine(local, initialFile), "初始内容");
        await Program.RunGitAsync(local, "add", "-A");
        var c = await Program.RunGitAsync(local, "-c", "user.name=本地用户", "-c", "user.email=local@example.com", "-c", "commit.gpgsign=false", "commit", "-m", "初始提交");
        Check.Equal(0, c.ExitCode, "本地初始提交失败：" + c.StdErr);
        var bare = Path.Combine(env.Root, "remotes", name + "-origin.git");
        Directory.CreateDirectory(Path.GetDirectoryName(bare)!);
        await Program.RunGitAsync(env.Root, "init", "--bare", "-b", "main", bare);
        await Program.RunGitAsync(local, "remote", "add", "origin", bare);
        var push = await Program.RunGitAsync(local, "push", "-u", "origin", "main");
        Check.Equal(0, push.ExitCode, "初始推送失败：" + push.StdErr);
        return (local, bare);
    }

    private static async Task SyncIntegration()
    {
        using var env = new Env("sync");
        var (local, bare) = await MakeSyncedRepo(env, "我的项目");
        Program.WriteUtf8(Path.Combine(local, "旧文件.txt"), "版本二");
        Program.WriteUtf8(Path.Combine(local, "新文件.txt"), "新内容 中文");
        Program.WriteUtf8(Path.Combine(local, "子目录", "更多.txt"), "更多");

        var req = new TaskRequest { Mode = UploadMode.Sync, Paths = new List<string> { local }, Owner = "tester", Repo = "demo-repo", Branch = "", Message = "" };
        var result = await env.RunToEnd(req);
        Check.Equal(TaskStatus.Succeeded, result.Status, "同步应成功：" + result.Error?.Message);
        Check.True(result.Result is not null && result.Result.Mode == "sync", "sync 结果");
        Check.Equal("main", result.Result!.Branch, "使用当前分支");
        Check.Equal(3, result.Result.UploadedPaths, "3 个改动文件");
        Check.True(!result.Result.NothingToCommit, "有提交");
        Check.True(result.Result.CommitUrl is null, "非 GitHub 远程不生成提交网页链接");

        var author = await Program.RunGitAsync(local, "log", "-1", "--format=%an|%ae|%s");
        Check.Equal("ManYi（LuLu）|womanyi2023@outlook.com|Upload via GithubUP", author.StdOut.Trim(), "sync 提交使用应用内作者与默认说明，不改全局配置");
        var status = await Program.RunGitAsync(local, "status", "--porcelain");
        Check.Equal("", status.StdOut.Trim(), "提交后工作区干净");
        var localHead = (await Program.RunGitAsync(local, "rev-parse", "HEAD")).StdOut.Trim();
        var bareHead = (await Program.RunGitAsync(bare, "rev-parse", "HEAD")).StdOut.Trim();
        Check.Equal(bareHead, localHead, "远程分支已更新到本地 HEAD");
        Check.Equal("2", (await Program.RunGitAsync(bare, "rev-list", "--count", "HEAD")).StdOut.Trim(), "共 2 个提交");

        var again = await env.RunToEnd(new TaskRequest { Mode = UploadMode.Sync, Paths = new List<string> { local }, Owner = "tester", Repo = "demo-repo", Branch = "", Message = "不应创建" });
        Check.Equal(TaskStatus.Succeeded, again.Status, "无改动仍为成功：" + again.Error?.Message);
        Check.True(again.Result!.NothingToCommit, "标记没有需要提交的内容");
        Check.Contains("没有需要提交的内容", again.Result.Message, "提示文案");
        Check.Equal("2", (await Program.RunGitAsync(bare, "rev-list", "--count", "HEAD")).StdOut.Trim(), "没有制造空提交");
    }

    private static async Task SyncDiverged()
    {
        using var env = new Env("sync-diverged");
        var (local, bare) = await MakeSyncedRepo(env, "分歧项目");
        var other = Path.Combine(env.Root, "other");
        var clone = await Program.RunGitAsync(env.Root, "clone", bare, other);
        Check.Equal(0, clone.ExitCode, "克隆失败：" + clone.StdErr);
        Program.WriteUtf8(Path.Combine(other, "远程改动.txt"), "remote");
        await Program.RunGitAsync(other, "add", "-A");
        await Program.RunGitAsync(other, "-c", "user.name=远程用户", "-c", "user.email=remote@example.com", "-c", "commit.gpgsign=false", "commit", "-m", "远程提交");
        Check.Equal(0, (await Program.RunGitAsync(other, "push", "origin", "main")).ExitCode, "远程推送");
        var remoteHeadBefore = (await Program.RunGitAsync(bare, "rev-parse", "HEAD")).StdOut.Trim();

        Program.WriteUtf8(Path.Combine(local, "本地改动.txt"), "local");
        var result = await env.RunToEnd(new TaskRequest { Mode = UploadMode.Sync, Paths = new List<string> { local }, Owner = "tester", Repo = "demo-repo", Branch = "", Message = "本地提交" });
        Check.Equal(TaskStatus.Failed, result.Status, "分歧应失败");
        Check.Equal("diverged", result.Error?.Code, "错误码 diverged");
        Check.Contains("不会强推", result.Error?.Message ?? string.Empty, "说明不会强推");
        var remoteHeadAfter = (await Program.RunGitAsync(bare, "rev-parse", "HEAD")).StdOut.Trim();
        Check.Equal(remoteHeadBefore, remoteHeadAfter, "远程分支没有被覆盖");
    }

    private static async Task CancelTask()
    {
        using var env = new Env("cancel");
        env.Fake.SeedRepo("tester", "demo-repo");
        env.Fake.GetRepoHook = async ct => await Task.Delay(TimeSpan.FromSeconds(20), ct);
        var file = Path.Combine(env.Root, "a.txt");
        Program.WriteUtf8(file, "a");
        var started = await env.Tasks.StartAsync(QuickRequest(file));
        for (var i = 0; i < 100 && !env.Fake.Calls.Contains("GetRepo"); i++)
        {
            await Task.Delay(20);
        }

        Check.True(env.Tasks.Cancel(started.Id), "请求取消成功");
        var result = await env.Tasks.WaitForCompletionAsync(started.Id);
        Check.Equal(TaskStatus.Cancelled, result.Status, "最终状态为已取消");
        Check.Equal("cancelled", result.Error?.Code, "错误码 cancelled");
        Check.True(!env.Tasks.IsBusy, "取消后回到可开始状态");
        var logTail = string.Join("\n", env.Tasks.GetLogTail(started.Id, 200));
        Check.Contains("已取消", logTail, "日志写明取消");
        Check.True(!logTail.Contains(env.Token), "取消日志不含令牌");

        // 取消后还能再开始新任务。
        env.Fake.GetRepoHook = null;
        var next = await env.Tasks.StartAsync(QuickRequest(file), new TaskRunOptions { RemoteBaseUrl = Path.Combine(env.Root, "remotes") });
        Check.True(next.Id != started.Id, "新任务有新编号");
        Check.True(env.Tasks.Cancel(next.Id), "立即取消第二个任务");
        var second = await env.Tasks.WaitForCompletionAsync(next.Id);
        Check.Equal(TaskStatus.Cancelled, second.Status, "第二个任务取消");
    }

    private static async Task ReleaseIntegration()
    {
        using var env = new Env("release");
        env.Fake.SeedRepo("tester", "demo-repo");
        var release = new GitHubRelease { Id = 777, TagName = "v0.1.0", Name = "v0.1.0", HtmlUrl = "https://github.com/tester/demo-repo/releases/tag/v0.1.0" };
        env.Fake.Releases.Add(release);
        env.Fake.Assets[777] = new List<GitHubAsset> { new() { Id = 1, Name = "anzhuangbao.exe", Size = 3 } };

        var folder = Path.Combine(env.Root, "发布资料");
        Program.WriteUtf8(Path.Combine(folder, "说明.txt"), "发布说明：中文");
        var data = Enumerable.Range(0, 30000).Select(i => (byte)(i % 251)).ToArray();
        Directory.CreateDirectory(Path.Combine(folder, "子目录"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "子目录", "数据.bin"), data);
        var exe = Path.Combine(env.Root, "安装包.exe");
        Program.WriteUtf8(exe, "exe-bytes");

        var req = new TaskRequest
        {
            Mode = UploadMode.Release,
            Paths = new List<string> { folder, exe },
            Owner = "tester",
            Repo = "demo-repo",
            Tag = "v0.1.0",
            AssetConflict = AssetConflictPolicy.Rename,
        };
        var result = await env.RunToEnd(req);
        Check.Equal(TaskStatus.Succeeded, result.Status, "发布应成功：" + result.Error?.Message);
        Check.Equal("release", result.Result!.Mode, "模式");
        Check.Equal("https://github.com/tester/demo-repo/releases/tag/v0.1.0", result.Result.ReleaseUrl, "Release 链接");
        Check.Equal(3, result.Result.Assets.Count, "文件夹内 2 个原文件 + 1 个散文件 = 3 个附件");
        Check.True(result.Result.Assets.Contains("fabuziliao__shuoming.txt"), "文件夹内文本文件原样成为独立附件");
        Check.True(result.Result.Assets.Contains("fabuziliao__zimulu__shuju.bin"), "嵌套二进制文件保留原扩展名成为独立附件");
        Check.True(result.Result.Assets.Contains("anzhuangbao-2.exe"), "同名附件自动改名");
        Check.True(!env.Fake.UploadedNames.Any(n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)), "没有生成或上传任何 zip/7z 打包文件");
        Check.True(env.Fake.Assets[777].Any(a => a.Id == 1 && a.Name == "anzhuangbao.exe"), "旧附件未被覆盖");
        Check.True(!env.Fake.DeletedNames.Contains("anzhuangbao.exe"), "没有删除旧附件");
        Check.Equal("发布说明：中文", Encoding.UTF8.GetString(env.Fake.UploadedBytes["fabuziliao__shuoming.txt"]), "独立文本附件内容与原格式一致");
        Check.True(env.Fake.UploadedBytes["fabuziliao__zimulu__shuju.bin"].SequenceEqual(data), "独立二进制附件逐字节一致（未压缩改写）");
        Check.Equal("exe-bytes", Encoding.UTF8.GetString(env.Fake.UploadedBytes["anzhuangbao-2.exe"]), "改名后的散文件内容一致");
        Check.Equal(3, result.Result.UploadedPaths, "上传路径数为 3");
        Check.Equal(env.Fake.UploadedBytes.Values.Sum(b => (long)b.Length), result.Result.TotalBytes, "合计字节与实际上传一致");
        Check.True(!Directory.Exists(Path.Combine(env.DataDir, "work", "release-" + result.Id)), "临时目录清理");

        var second = await env.RunToEnd(req);
        Check.Equal(TaskStatus.Succeeded, second.Status, "第二次发布成功：" + second.Error?.Message);
        Check.True(second.Result!.Assets.Count == 3 && second.Result.Assets.Contains("fabuziliao__shuoming-2.txt") && second.Result.Assets.Contains("fabuziliao__zimulu__shuju-2.bin") && second.Result.Assets.Contains("anzhuangbao-3.exe"), "再次同名继续逐个自动改名：" + string.Join(",", second.Result.Assets));
        Check.Equal(7, env.Fake.Assets[777].Count, "旧附件全部保留（1 个原有 + 两次各 3 个新附件）");
    }

    private static async Task ReleaseNonMergedIntegration()
    {
        using var env = new Env("release-non-merged");
        env.Fake.SeedRepo("tester", "demo-repo");
        var release = new GitHubRelease { Id = 778, TagName = "v0.2.0", Name = "v0.2.0", HtmlUrl = "https://github.com/tester/demo-repo/releases/tag/v0.2.0" };
        env.Fake.Releases.Add(release);
        env.Fake.Assets[778] = new List<GitHubAsset> { new() { Id = 11, Name = "fabuziliao__shuoming.txt", Size = 3 } };

        var folder = Path.Combine(env.Root, "发布资料");
        Program.WriteUtf8(Path.Combine(folder, "说明.txt"), "新说明：中文");
        var data = Enumerable.Range(0, 5000).Select(i => (byte)(i % 251)).ToArray();
        Directory.CreateDirectory(Path.Combine(folder, "子目录", "更深"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "子目录", "更深", "数据.bin"), data);
        Program.WriteUtf8(Path.Combine(folder, "bin", "debug.pdb"), "ignored");
        var exe = Path.Combine(env.Root, "安装包.exe");
        Program.WriteUtf8(exe, "exe-bytes");
        Directory.CreateDirectory(Path.Combine(folder, "空目录"));

        var req = new TaskRequest
        {
            Mode = UploadMode.Release,
            Paths = new List<string> { folder, exe },
            Owner = "tester",
            Repo = "demo-repo",
            Tag = "v0.2.0",
            AssetConflict = AssetConflictPolicy.Rename,
        };
        var result = await env.RunToEnd(req);
        Check.Equal(TaskStatus.Succeeded, result.Status, "非合并发布应成功：" + result.Error?.Message);
        Check.Equal("release", result.Result!.Mode, "模式为 release");
        Check.Equal(3, result.Result.Assets.Count, "文件夹内 2 个未忽略文件各自成为附件 + 1 个散文件：" + string.Join("、", result.Result.Assets));
        Check.True(result.Result.Assets.Contains("fabuziliao__shuoming-2.txt"), "与已有独立附件同名时自动改名，不覆盖旧附件");
        Check.True(result.Result.Assets.Contains("fabuziliao__zimulu__gengshen__shuju.bin"), "嵌套目录用 __ 表示并作为独立附件上传");
        Check.True(result.Result.Assets.Contains("anzhuangbao.exe"), "散文件保持原名");
        Check.True(!env.Fake.UploadedNames.Any(n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)), "非合并传输没有生成或上传任何 zip");
        Check.Equal("新说明：中文", Encoding.UTF8.GetString(env.Fake.UploadedBytes["fabuziliao__shuoming-2.txt"]), "改名后的文本附件内容一致");
        Check.True(env.Fake.UploadedBytes["fabuziliao__zimulu__gengshen__shuju.bin"].SequenceEqual(data), "嵌套二进制附件逐字节一致");
        Check.Equal("exe-bytes", Encoding.UTF8.GetString(env.Fake.UploadedBytes["anzhuangbao.exe"]), "散文件附件内容一致");
        Check.True(env.Fake.Assets[778].Any(a => a.Id == 11 && a.Name == "fabuziliao__shuoming.txt"), "原有附件未被覆盖或删除");
        Check.Equal(4, env.Fake.Assets[778].Count, "原有 1 个附件 + 本次 3 个独立附件");
        Check.True(!env.Fake.UploadedNames.Any(n => n.Contains("debug.pdb") || n.Contains("空目录") || n.Contains("kongmulu")), "忽略文件与空目录不产生附件");
        Check.Equal(3, result.Result.UploadedPaths, "上传路径数为 3");
        Check.Equal(env.Fake.UploadedBytes.Values.Sum(b => (long)b.Length), result.Result.TotalBytes, "合计字节与实际上传一致");
        Check.True(!Directory.Exists(Path.Combine(env.DataDir, "work", "release-" + result.Id)), "临时目录清理");
        var logText = string.Join("\n", env.Tasks.GetLogTail(result.Id, 300));
        Check.True(!logText.Contains(env.Token) && !logText.Contains("ghp_"), "日志不含令牌");
    }

    private static async Task ReleaseAutoSplitIntegration()
    {
        const long threshold = 150 * 1024;
        const long volumeBytes = 100 * 1024;
        using var env = new Env("release-auto-split", releaseSplitThresholdBytes: threshold, releaseSplitVolumeSize: "100k");
        env.Fake.SeedRepo("tester", "demo-repo");
        var release = new GitHubRelease { Id = 999, TagName = "v0.3.0", Name = "v0.3.0", HtmlUrl = "https://github.com/tester/demo-repo/releases/tag/v0.3.0" };
        env.Fake.Releases.Add(release);
        env.Fake.Assets[999] = new List<GitHubAsset>();

        // 1) 散落的超大单个文件 -> 分卷。
        var bigBytes = new byte[400_000 + 77];
        new Random(5).NextBytes(bigBytes);
        var big = Path.Combine(env.Root, "数据.bin");
        await File.WriteAllBytesAsync(big, bigBytes);

        // 2) 文件夹：只有其中“单个文件”超阈值才分卷；其余原文件逐个上传；空目录跳过。
        var folder = Path.Combine(env.Root, "混合资料");
        var hugeBytes = new byte[300_000 + 13];
        new Random(9).NextBytes(hugeBytes);
        var mediumBytes = new byte[90_000 + 7];
        new Random(13).NextBytes(mediumBytes);
        Directory.CreateDirectory(Path.Combine(folder, "子目录"));
        Directory.CreateDirectory(Path.Combine(folder, "空目录"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "超大单个文件.dat"), hugeBytes);
        await File.WriteAllBytesAsync(Path.Combine(folder, "子目录", "中等文件.bin"), mediumBytes);
        Program.WriteUtf8(Path.Combine(folder, "小文件.txt"), "小文件原文：不压缩");
        Program.WriteUtf8(Path.Combine(folder, "子目录", "另一个.txt"), "另一个原文件");

        // 3) 整个文件夹合计超阈值、但每个单文件都未超阈值 -> 全部原样逐个上传，不分卷、不打包。
        var normalFolder = Path.Combine(env.Root, "普通文件夹");
        var oneBytes = new byte[90_000 + 1];
        var twoBytes = new byte[90_000 + 2];
        new Random(17).NextBytes(oneBytes);
        new Random(19).NextBytes(twoBytes);
        Directory.CreateDirectory(normalFolder);
        await File.WriteAllBytesAsync(Path.Combine(normalFolder, "一.bin"), oneBytes);
        await File.WriteAllBytesAsync(Path.Combine(normalFolder, "二.bin"), twoBytes);

        var small = Path.Combine(env.Root, "说明.txt");
        Program.WriteUtf8(small, "普通附件");

        var req = new TaskRequest
        {
            Mode = UploadMode.Release,
            Paths = new List<string> { big, folder, normalFolder, small },
            Owner = "tester",
            Repo = "demo-repo",
            Tag = "v0.3.0",
            AssetConflict = AssetConflictPolicy.Rename,
        };

        async Task<string> ExtractAllAsync(IEnumerable<string> volumeNames, string expectedInner, string label)
        {
            var names = volumeNames.OrderBy(n => n, StringComparer.Ordinal).ToList();
            var box = Path.Combine(env.Root, "extract", label, Guid.NewGuid().ToString("N")[..6]);
            var outDir = Path.Combine(box, "out");
            Directory.CreateDirectory(outDir);
            foreach (var name in names)
            {
                await File.WriteAllBytesAsync(Path.Combine(box, name), env.Fake.UploadedBytes[name]);
            }

            var unpack = await Program.RunSevenZipAsync(box, "x", "-y", "-bso0", "-bsp0", "-o" + outDir, Path.Combine(box, names[0]));
            Check.Equal(0, unpack.ExitCode, "7z 解压分卷失败：" + unpack.StdErr);
            var restored = Path.Combine(outDir, expectedInner);
            Check.True(File.Exists(restored), "解压得到原始文件：" + expectedInner);
            return restored;
        }

        List<string> VolumesOf(IEnumerable<string> assets, string baseAsset) =>
            assets.Where(n => n.StartsWith(baseAsset + ".7z.", StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal).ToList();

        var result = await env.RunToEnd(req);
        Check.Equal(TaskStatus.Succeeded, result.Status, "发布应成功：" + result.Error?.Message + "\n" + string.Join("\n", env.Tasks.GetLogTail(result.Id, 40)));
        var assets1 = result.Result!.Assets.ToList();
        var expectedBigVolumes = (int)Math.Ceiling(bigBytes.Length / (double)volumeBytes);
        var expectedHugeVolumes = (int)Math.Ceiling(hugeBytes.Length / (double)volumeBytes);
        var bigVolumes1 = VolumesOf(assets1, "shuju.bin");
        var hugeVolumes1 = VolumesOf(assets1, "hunheziliao__chaodadangewenjian.dat");
        Check.Equal(expectedBigVolumes, bigVolumes1.Count, "散落大文件按每卷 100KiB 分成 5 卷：" + string.Join(",", assets1));
        Check.True(bigVolumes1.SequenceEqual(Enumerable.Range(1, expectedBigVolumes).Select(i => $"shuju.bin.7z.{i:D3}")), "分卷按 .7z.001 起连续命名");
        Check.Equal(expectedHugeVolumes, hugeVolumes1.Count, "文件夹内超大单个文件单独分卷（以原文件名 .7z.001 命名）");
        Check.True(hugeVolumes1.SequenceEqual(Enumerable.Range(1, expectedHugeVolumes).Select(i => $"hunheziliao__chaodadangewenjian.dat.7z.{i:D3}")), "文件夹内单个文件分卷名保留 __ 层级与原扩展名");
        Check.True(!assets1.Any(n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)), "Release 绝不生成或上传任何 zip 打包文件");
        Check.True(!env.Fake.UploadedNames.Contains("hunheziliao__chaodadangewenjian.dat") && !env.Fake.UploadedNames.Contains("shuju.bin"), "超过阈值的单个文件本身不直接上传，只上传其分卷");
        var expectedNormals = new[]
        {
            "hunheziliao__xiaowenjian.txt",
            "hunheziliao__zimulu__zhongdengwenjian.bin",
            "hunheziliao__zimulu__lingyige.txt",
            "putongwenjianjia__yi.bin",
            "putongwenjianjia__er.bin",
            "shuoming.txt",
        };
        Check.True(expectedNormals.All(assets1.Contains), "未超阈值的文件全部作为独立原文件附件：" + string.Join(",", assets1));
        Check.Equal(expectedNormals.Length + expectedBigVolumes + expectedHugeVolumes, assets1.Count, "附件总数 = 6 个原文件 + 两组分卷");
        Check.True(expectedNormals.All(env.Fake.UploadedNames.Contains), "普通文件直接作为附件上传，没有被 7z/zip 包装");
        Check.Equal("小文件原文：不压缩", Encoding.UTF8.GetString(env.Fake.UploadedBytes["hunheziliao__xiaowenjian.txt"]), "文件夹内普通文本原格式原内容上传");
        Check.Equal("另一个原文件", Encoding.UTF8.GetString(env.Fake.UploadedBytes["hunheziliao__zimulu__lingyige.txt"]), "嵌套普通文本保持原内容");
        Check.True(env.Fake.UploadedBytes["hunheziliao__zimulu__zhongdengwenjian.bin"].SequenceEqual(mediumBytes), "未超阈值的二进制附件逐字节一致");
        Check.True(env.Fake.UploadedBytes["putongwenjianjia__yi.bin"].SequenceEqual(oneBytes) && env.Fake.UploadedBytes["putongwenjianjia__er.bin"].SequenceEqual(twoBytes), "文件夹合计超过阈值但单文件未超限时全部原样逐个上传，不分卷");
        Check.True(expectedNormals.All(n => !n.EndsWith(".zip") && !n.EndsWith(".7z") && !n.Contains(".7z.")), "普通附件名就是原文件（仅用 __ 表示目录层级），没有压缩包扩展名");
        Check.True(assets1.All(n => env.Fake.UploadedBytes[n].LongLength <= volumeBytes || expectedNormals.Contains(n)), "每个分卷都不超过 100KiB 上限");
        Check.True(assets1.Where(n => bigVolumes1.Contains(n) || hugeVolumes1.Contains(n)).All(n => env.Fake.UploadedBytes[n].LongLength <= volumeBytes), "所有分卷均不超过每卷上限");
        Check.Equal(env.Fake.UploadedBytes.Values.Sum(b => (long)b.Length), result.Result.TotalBytes, "合计字节为实际上传的原文件与分卷之和");
        Check.Contains("仅存储 7z 分卷", result.Result.Message, "结果说明自动转为仅存储 7z 分卷");
        Check.Contains("2 个超过", result.Result.Message, "只统计单个文件超限的 2 个附件（不按文件夹总大小）");
        Check.Contains($"共 {expectedBigVolumes + expectedHugeVolumes} 卷", result.Result.Message, "总卷数正确");
        Check.Equal(assets1.Count, result.Result.UploadedPaths, "上传路径数为附件（含分卷）数量");
        var log1 = string.Join("\n", env.Tasks.GetLogTail(result.Id, 300));
        Check.Contains("仅存储（-mx=0）7z 分卷", log1, "日志写明仅存储（-mx=0）分卷");
        Check.True(!log1.Contains(env.Token) && !log1.Contains("ghp_"), "分卷任务日志不含令牌");
        Check.True(!Directory.Exists(Path.Combine(env.DataDir, "work", "release-" + result.Id)), "分卷临时目录已清理");
        Check.True(!env.Fake.Assets[999].Any(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || a.Name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)), "Release 里只有原文件与 .7z.001… 分卷");

        var restoredBig = await ExtractAllAsync(bigVolumes1, "数据.bin", "first-big");
        Check.True((await File.ReadAllBytesAsync(restoredBig)).SequenceEqual(bigBytes), "散落大文件分卷可解压还原为逐字节一致的原始文件");
        var restoredHuge = await ExtractAllAsync(hugeVolumes1, "超大单个文件.dat", "first-huge");
        Check.True((await File.ReadAllBytesAsync(restoredHuge)).SequenceEqual(hugeBytes), "文件夹内超大单个文件分卷可解压还原为原始文件（原文件名与原格式）");

        // 再次发布（自动改名）：每个附件（含整组分卷）一起改名，不覆盖旧附件，仍可解压。
        var second = await env.RunToEnd(req);
        Check.Equal(TaskStatus.Succeeded, second.Status, "第二次发布应成功：" + second.Error?.Message);
        var assets2 = second.Result!.Assets.ToList();
        var renamedBig = VolumesOf(assets2, "shuju.bin-2");
        var renamedHuge = VolumesOf(assets2, "hunheziliao__chaodadangewenjian.dat-2");
        Check.True(renamedBig.SequenceEqual(Enumerable.Range(1, expectedBigVolumes).Select(i => $"shuju.bin-2.7z.{i:D3}")), "整组分卷改名为 数据.bin-2.7z.001…（保持卷号连续）");
        Check.True(renamedHuge.SequenceEqual(Enumerable.Range(1, expectedHugeVolumes).Select(i => $"hunheziliao__chaodadangewenjian.dat-2.7z.{i:D3}")), "文件夹内超大单文件分卷也整组改名为 …-2.7z.001…");
        Check.True(assets2.Contains("hunheziliao__xiaowenjian-2.txt") && assets2.Contains("putongwenjianjia__yi-2.bin") && assets2.Contains("shuoming-2.txt"), "原文件附件按 -2 后缀逐个改名");
        Check.True(env.Fake.Assets[999].Any(a => a.Name == "shuju.bin.7z.001") && env.Fake.Assets[999].Any(a => a.Name == "hunheziliao__chaodadangewenjian.dat.7z.001"), "旧分卷附件没有被覆盖或删除");
        Check.Equal(assets1.Count * 2, env.Fake.Assets[999].Count, "两次发布后全部附件都在");
        var restoredRenamedBig = await ExtractAllAsync(renamedBig, "数据.bin", "second-big");
        Check.True((await File.ReadAllBytesAsync(restoredRenamedBig)).SequenceEqual(bigBytes), "整组改名后的分卷仍可正常解压");

        // 第三次选择覆盖：只替换原名的附件/分卷组；改过名的另一组不受影响。
        req.AssetConflict = AssetConflictPolicy.Overwrite;
        var third = await env.RunToEnd(req);
        Check.Equal(TaskStatus.Succeeded, third.Status, "覆盖发布应成功：" + third.Error?.Message);
        Check.True(third.Result!.Assets.Contains("shuju.bin.7z.001") && third.Result.Assets.Contains("hunheziliao__chaodadangewenjian.dat.7z.001") && third.Result.Assets.Contains("shuoming.txt"), "覆盖时使用原名附件/分卷");
        Check.Equal(assets1.Count * 2, env.Fake.Assets[999].Count, "覆盖原名附件后附件总数保持不变");
        Check.Equal(env.Fake.Assets[999].Count, env.Fake.Assets[999].Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count(), "Release 中没有重名附件");
        Check.True(env.Fake.Assets[999].Any(a => a.Name == "shuju.bin-2.7z.001") && env.Fake.Assets[999].Any(a => a.Name == "shuoming-2.txt"), "覆盖原名附件不影响改名后的另一组附件");
    }

    private static async Task ReleaseAlreadyExistsRecovery()
    {
        // 情形一：GitHub 返回 ReleaseAsset already_exists（列表延迟看不到旧附件）且策略为自动改名。
        using (var env = new Env("release-already-exists-rename"))
        {
            env.Fake.SeedRepo("tester", "demo-repo");
            var release = new GitHubRelease { Id = 1001, TagName = "v0.6.0", Name = "v0.6.0", HtmlUrl = "https://github.com/tester/demo-repo/releases/tag/v0.6.0" };
            env.Fake.Releases.Add(release);
            env.Fake.Assets[1001] = new List<GitHubAsset>
            {
                new() { Id = 101, Name = "alpha.txt", Size = 5 },
                new() { Id = 102, Name = "beta.txt", Size = 4 },
            };
            env.Fake.HiddenOnFirstList.Add("alpha.txt");
            env.Fake.HiddenOnFirstList.Add("beta.txt");
            var dir = Path.Combine(env.Root, "files");
            Program.WriteUtf8(Path.Combine(dir, "alpha.txt"), "new-alpha");
            Program.WriteUtf8(Path.Combine(dir, "beta.txt"), "new-beta");
            Program.WriteUtf8(Path.Combine(dir, "gamma.txt"), "new-gamma");
            var req = new TaskRequest
            {
                Mode = UploadMode.Release,
                Paths = new List<string> { Path.Combine(dir, "alpha.txt"), Path.Combine(dir, "beta.txt"), Path.Combine(dir, "gamma.txt") },
                Owner = "tester",
                Repo = "demo-repo",
                Tag = "v0.6.0",
                AssetConflict = AssetConflictPolicy.Rename,
            };
            var result = await env.RunToEnd(req);
            Check.Equal(TaskStatus.Succeeded, result.Status, "already_exists 后应自动改名并成功：" + result.Error?.Message + "\n" + string.Join("\n", env.Tasks.GetLogTail(result.Id, 60)));
            var assets = result.Result!.Assets.ToList();
            Check.True(assets.Count == 3 && assets.Contains("alpha-2.txt") && assets.Contains("beta-2.txt") && assets.Contains("gamma.txt"), "冲突的两个附件自动加 -2 重试，另一个原样上传：" + string.Join(",", assets));
            Check.True(env.Fake.Assets[1001].Any(a => a.Id == 101 && a.Name == "alpha.txt") && env.Fake.Assets[1001].Any(a => a.Id == 102 && a.Name == "beta.txt"), "旧附件没有被覆盖或删除");
            Check.Equal(5, env.Fake.Assets[1001].Count, "旧 2 个 + 新 3 个附件均在");
            Check.Equal("new-alpha", Encoding.UTF8.GetString(env.Fake.UploadedBytes["alpha-2.txt"]), "改名后上传的内容是本次新文件");
            Check.Equal("new-beta", Encoding.UTF8.GetString(env.Fake.UploadedBytes["beta-2.txt"]), "第二个冲突附件内容正确");
            var log = string.Join("\n", env.Tasks.GetLogTail(result.Id, 300));
            Check.True(log.Contains("already_exists", StringComparison.OrdinalIgnoreCase) && log.Contains("ReleaseAsset", StringComparison.Ordinal), "日志记录了 GitHub 的 ReleaseAsset already_exists 识别信息");
            Check.Contains("自动改名为 alpha-2.txt 后重试", log, "日志说明自动改名重试");
        }

        // 情形二：已经选择了覆盖策略：重新读取列表、删除旧附件后以原名重试，成功后只保留一份。
        using (var env = new Env("release-already-exists-overwrite"))
        {
            env.Fake.SeedRepo("tester", "demo-repo");
            var release = new GitHubRelease { Id = 1002, TagName = "v0.6.0", Name = "v0.6.0", HtmlUrl = "https://github.com/tester/demo-repo/releases/tag/v0.6.0" };
            env.Fake.Releases.Add(release);
            env.Fake.Assets[1002] = new List<GitHubAsset>
            {
                new() { Id = 201, Name = "beta.txt", Size = 4 },
                new() { Id = 202, Name = "keep.txt", Size = 4 },
            };
            env.Fake.HiddenOnFirstList.Add("beta.txt");
            var beta = Path.Combine(env.Root, "beta.txt");
            Program.WriteUtf8(beta, "new-beta-longer");
            var req = new TaskRequest
            {
                Mode = UploadMode.Release,
                Paths = new List<string> { beta },
                Owner = "tester",
                Repo = "demo-repo",
                Tag = "v0.6.0",
                AssetConflict = AssetConflictPolicy.Overwrite,
            };
            var result = await env.RunToEnd(req);
            Check.Equal(TaskStatus.Succeeded, result.Status, "覆盖策略遇到 already_exists 应删除旧附件并重试成功：" + result.Error?.Message + "\n" + string.Join("\n", env.Tasks.GetLogTail(result.Id, 60)));
            Check.True(result.Result!.Assets.SequenceEqual(new[] { "beta.txt" }), "最终以原名上传成功");
            var remaining = env.Fake.Assets[1002];
            Check.Equal(2, remaining.Count, "同名旧附件被替换，无关附件保留");
            var newBeta = remaining.Single(a => a.Name == "beta.txt");
            Check.True(newBeta.Id != 201 && newBeta.Size == "new-beta-longer".Length, "beta.txt 是本次新上传的附件（旧 id 已删除）");
            Check.True(remaining.Any(a => a.Id == 202 && a.Name == "keep.txt"), "无关附件 keep.txt 没有被删除");
            Check.Equal("new-beta-longer", Encoding.UTF8.GetString(env.Fake.UploadedBytes["beta.txt"]), "新附件内容正确");
            Check.True(env.Fake.DeletedNames.Contains("beta.txt") && !env.Fake.DeletedNames.Contains("keep.txt"), "只删除了冲突的旧附件");
        }

        // 情形三：分卷组中途（.002）才遇到 already_exists：先回滚本轮已上传的 .001，再整组改名后全部重试。
        using (var env = new Env("release-already-exists-split", releaseSplitThresholdBytes: 150 * 1024, releaseSplitVolumeSize: "100k"))
        {
            env.Fake.SeedRepo("tester", "demo-repo");
            var release = new GitHubRelease { Id = 1003, TagName = "v0.6.0", Name = "v0.6.0", HtmlUrl = "https://github.com/tester/demo-repo/releases/tag/v0.6.0" };
            env.Fake.Releases.Add(release);
            env.Fake.Assets[1003] = new List<GitHubAsset> { new() { Id = 301, Name = "shuju.bin.7z.002", Size = 102400 } };
            env.Fake.HiddenOnFirstList.Add("shuju.bin.7z.002");
            var big = new byte[300_000 + 17];
            new Random(47).NextBytes(big);
            var bigFile = Path.Combine(env.Root, "数据.bin");
            await File.WriteAllBytesAsync(bigFile, big);
            var req = new TaskRequest
            {
                Mode = UploadMode.Release,
                Paths = new List<string> { bigFile },
                Owner = "tester",
                Repo = "demo-repo",
                Tag = "v0.6.0",
                AssetConflict = AssetConflictPolicy.Rename,
            };
            var result = await env.RunToEnd(req);
            Check.Equal(TaskStatus.Succeeded, result.Status, "分卷组 already_exists 后应回滚并整组改名重试成功：" + result.Error?.Message + "\n" + string.Join("\n", env.Tasks.GetLogTail(result.Id, 80)));
            var assets = result.Result!.Assets.ToList();
            Check.True(assets.SequenceEqual(new[] { "shuju.bin-2.7z.001", "shuju.bin-2.7z.002", "shuju.bin-2.7z.003" }), "整组改名为 -2.7z.001… 保持连续：" + string.Join(",", assets));
            var names = env.Fake.Assets[1003].Select(a => a.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
            Check.True(names.SequenceEqual(new[] { "shuju.bin-2.7z.001", "shuju.bin-2.7z.002", "shuju.bin-2.7z.003", "shuju.bin.7z.002" }), "本轮已上传的 shuju.bin.7z.001 被回滚删除，旧 .002 保留，新整组完整：" + string.Join(",", names));
            Check.True(env.Fake.DeletedNames.Contains("shuju.bin.7z.001") && !env.Fake.DeletedNames.Contains("shuju.bin.7z.002"), "只回滚刚上传的本轮分卷，不删除旧附件");
            Check.Equal("shuju.bin-2.7z.001", assets[0], "结果以整组改名后的卷名返回");
        }
    }

    private static async Task SyncLfsIntegration()
    {
        using var env = new Env("sync-lfs", s => s.UseLfsForLargeFiles = true, lfsThresholdBytes: 64);
        var (local, bare) = await MakeSyncedRepo(env, "我的LFS项目");
        var big = Enumerable.Range(0, 4096).Select(i => (byte)(i * 7 % 251)).ToArray();
        await File.WriteAllBytesAsync(Path.Combine(local, "大文件.bin"), big);
        Program.WriteUtf8(Path.Combine(local, "普通改动.txt"), "普通中文改动");

        var result = await env.RunToEnd(new TaskRequest { Mode = UploadMode.Sync, Paths = new List<string> { local }, Owner = "tester", Repo = "demo-repo", Branch = "", Message = "LFS 同步测试" });
        Check.Equal(TaskStatus.Succeeded, result.Status, "同步 LFS 应成功：" + result.Error?.Message + "\n" + string.Join("\n", env.Tasks.GetLogTail(result.Id, 40)));
        var oid = Convert.ToHexString(SHA256.HashData(big)).ToLowerInvariant();

        var attrs = await Program.RunGitAsync(local, "show", "HEAD:.gitattributes");
        Check.Contains("大文件.bin filter=lfs diff=lfs merge=lfs -text", attrs.StdOut, "本地提交包含 .gitattributes 的 LFS 规则");
        var pointer = await Program.RunGitAsync(local, "show", "HEAD:大文件.bin");
        Check.Contains("version https://git-lfs.github.com/spec/v1", pointer.StdOut, "本地提交中的大文件是 LFS 指针");
        Check.Contains("oid sha256:" + oid, pointer.StdOut, "指针中的 oid 等于文件 SHA-256");
        Check.Contains("size " + big.Length, pointer.StdOut, "指针记录原始文件大小");
        var plain = await Program.RunGitAsync(local, "show", "HEAD:普通改动.txt");
        Check.True(plain.StdOut.Contains("普通中文改动"), $"同一提交中的普通文件正常提交 exit={plain.ExitCode} out=[{plain.StdOut}] err=[{plain.StdErr}]");

        var barePointer = await Program.RunGitAsync(bare, "show", "main:大文件.bin");
        Check.Contains("oid sha256:" + oid, barePointer.StdOut, "远程分支保存的是指针而非原始大文件");
        var bareAttrs = await Program.RunGitAsync(bare, "show", "main:.gitattributes");
        Check.Contains("大文件.bin filter=lfs diff=lfs merge=lfs -text", bareAttrs.StdOut, "远程提交包含 LFS 规则");
        var objectPath = Path.Combine(bare, "lfs", "objects", oid[..2], oid[2..4], oid);
        Check.True(File.Exists(objectPath), "远程 LFS 对象库中存在该对象：" + objectPath);
        Check.True((await File.ReadAllBytesAsync(objectPath)).SequenceEqual(big), "远程 LFS 对象内容逐字节一致");
        var clean = await Program.RunGitAsync(local, "config", "--local", "--get", "filter.lfs.clean");
        Check.Contains("git-lfs clean", clean.StdOut, "仅在当前仓库配置 filter.lfs.clean");
        var head = (await Program.RunGitAsync(bare, "rev-parse", "HEAD")).StdOut.Trim();
        Check.Equal(head, result.Result!.CommitSha, "结果提交号与远程 HEAD 一致");
        var logText = string.Join("\n", env.Tasks.GetLogTail(result.Id, 300));
        Check.True(!logText.Contains(env.Token) && !logText.Contains("ghp_"), "LFS 任务日志不含令牌");

        // 关闭 LFS 后同一个大文件必须被拒绝，不能悄悄提交或推送。
        using var envOff = new Env("sync-lfs-disabled", s => s.UseLfsForLargeFiles = false, lfsThresholdBytes: 64);
        var (localOff, bareOff) = await MakeSyncedRepo(envOff, "禁用LFS项目");
        await File.WriteAllBytesAsync(Path.Combine(localOff, "大文件.bin"), big);
        var headBefore = (await Program.RunGitAsync(bareOff, "rev-parse", "HEAD")).StdOut.Trim();
        var failed = await envOff.RunToEnd(new TaskRequest { Mode = UploadMode.Sync, Paths = new List<string> { localOff }, Owner = "tester", Repo = "demo-repo", Branch = "", Message = "不应提交" });
        Check.Equal(TaskStatus.Failed, failed.Status, "关闭 LFS 时超过阈值应失败");
        Check.Equal("too_large", failed.Error?.Code, "错误码 too_large");
        Check.Contains("Git LFS", failed.Error?.Message ?? string.Empty, "错误提示可在设置开启 Git LFS 或改用 Release");
        var headAfter = (await Program.RunGitAsync(bareOff, "rev-parse", "HEAD")).StdOut.Trim();
        Check.Equal(headBefore, headAfter, "拒绝后远程分支不变");
        Check.True(!File.Exists(Path.Combine(localOff, ".gitattributes")), "拒绝后没有写入 .gitattributes");
    }

    private static async Task QuickLfsIntegration()
    {
        using var env = new Env("quick-lfs", s => s.UseLfsForLargeFiles = true, lfsThresholdBytes: 16);
        var sel = Path.Combine(env.Root, "sources", "LFS资料");
        var big = Enumerable.Range(0, 8192).Select(i => (byte)(i * 13 % 256)).ToArray();
        Directory.CreateDirectory(Path.Combine(sel, "子目录"));
        await File.WriteAllBytesAsync(Path.Combine(sel, "子目录", "二进制大文件.dat"), big);
        Program.WriteUtf8(Path.Combine(sel, "说明.txt"), "hello lfs");
        var remotes = Path.Combine(env.Root, "remotes");
        var bare = Path.Combine(remotes, "tester", "demo-repo.git");
        Directory.CreateDirectory(Path.GetDirectoryName(bare)!);
        var init = await Program.RunGitAsync(env.Root, "init", "--bare", "-b", "main", bare);
        Check.Equal(0, init.ExitCode, "创建裸仓库失败：" + init.StdErr);

        var result = await env.RunToEnd(QuickRequest(sel), new TaskRunOptions { RemoteBaseUrl = remotes });
        Check.Equal(TaskStatus.Succeeded, result.Status, "快速上传 LFS 应成功：" + result.Error?.Message + "\n" + string.Join("\n", env.Tasks.GetLogTail(result.Id, 40)));
        var oid = Convert.ToHexString(SHA256.HashData(big)).ToLowerInvariant();
        var attrs = await Program.RunGitAsync(bare, "show", "main:.gitattributes");
        Check.Equal("LFSziliao/zimulu/erjinzhidawenjian.dat filter=lfs diff=lfs merge=lfs -text", attrs.StdOut.Replace("\r\n", "\n").Trim(), "快速上传在仓库根生成 .gitattributes 并匹配转全拼后的相对路径");
        var pointer = await Program.RunGitAsync(bare, "show", "main:LFSziliao/zimulu/erjinzhidawenjian.dat");
        Check.Contains("oid sha256:" + oid, pointer.StdOut, "快速上传远程保存 LFS 指针");
        var objectPath = Path.Combine(bare, "lfs", "objects", oid[..2], oid[2..4], oid);
        Check.True(File.Exists(objectPath), "快速上传把 LFS 对象推入远程对象库");
        Check.True((await File.ReadAllBytesAsync(objectPath)).SequenceEqual(big), "快速上传远程 LFS 对象内容一致");
        var plain = await Program.RunGitAsync(bare, "show", "main:LFSziliao/shuoming.txt");
        Check.Contains("hello lfs", plain.StdOut, "普通文件内容不变");
        var head = (await Program.RunGitAsync(bare, "rev-parse", "HEAD")).StdOut.Trim();
        Check.Equal(head, result.Result!.CommitSha, "结果提交号与远程 HEAD 一致");
        var logText = string.Join("\n", env.Tasks.GetLogTail(result.Id, 300));
        Check.True(!logText.Contains(env.Token) && !logText.Contains("ghp_"), "快速上传 LFS 日志不含令牌");
    }

    private static async Task QuickSplitIntegration()
    {
        using var env = new Env("quick-split", s => s.UseLfsForLargeFiles = true, lfsThresholdBytes: 64 * 1024, releaseSplitThresholdBytes: 150 * 1024, releaseSplitVolumeSize: "100k");
        var sel = Path.Combine(env.Root, "sources", "项目");
        var bigBytes = new byte[300_000 + 17];
        new Random(23).NextBytes(bigBytes);
        var smallBytes = new byte[50_000 + 9];
        new Random(29).NextBytes(smallBytes);
        Directory.CreateDirectory(Path.Combine(sel, "子目录"));
        await File.WriteAllBytesAsync(Path.Combine(sel, "超大.bin"), bigBytes);
        await File.WriteAllBytesAsync(Path.Combine(sel, "子目录", "小文件.bin"), smallBytes);
        Program.WriteUtf8(Path.Combine(sel, "说明.txt"), "普通文件保留原格式原内容");
        var remotes = Path.Combine(env.Root, "remotes");
        var bare = Path.Combine(remotes, "tester", "demo-repo.git");
        Directory.CreateDirectory(Path.GetDirectoryName(bare)!);
        var init = await Program.RunGitAsync(env.Root, "init", "--bare", "-b", "main", bare);
        Check.Equal(0, init.ExitCode, "创建裸仓库失败：" + init.StdErr);
        var expectedVolumes = (int)Math.Ceiling(bigBytes.Length / (double)(100 * 1024));
        Check.True(expectedVolumes >= 3, "测试文件应分成多卷");

        var result = await env.RunToEnd(QuickRequest(sel), new TaskRunOptions { RemoteBaseUrl = remotes });
        Check.Equal(TaskStatus.Succeeded, result.Status, "快速上传分卷应成功：" + result.Error?.Message + "\n" + string.Join("\n", env.Tasks.GetLogTail(result.Id, 50)));
        var tree = await Program.RunGitAsync(bare, "-c", "core.quotepath=false", "ls-tree", "-r", "--name-only", "HEAD");
        var files = tree.StdOut.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        var volumeNames = Enumerable.Range(1, expectedVolumes).Select(i => $"xiangmu/chaoda.bin.7z.{i:D3}").ToList();
        Check.True(volumeNames.All(files.Contains), "仓库里只对超大单文件生成连续的 .7z.001… 分卷：" + string.Join(",", files));
        Check.True(!files.Contains("xiangmu/chaoda.bin"), "超过上限的原文件不再直接提交（仓库中只有其分卷）");
        Check.True(files.Contains("xiangmu/shuoming.txt") && files.Contains("xiangmu/zimulu/xiaowenjian.bin"), "其他文件保留原目录结构，文件名中文转全拼后提交");
        Check.True(!files.Any(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)), "快速上传文件夹没有生成 zip 打包文件");

        var attrs = (await Program.RunGitAsync(bare, "show", "main:.gitattributes")).StdOut.Replace("\r\n", "\n");
        foreach (var volume in volumeNames)
        {
            Check.Contains($"{volume} filter=lfs diff=lfs merge=lfs -text", attrs, "每一卷作为独立大文件纳入 Git LFS：" + volume);
        }

        Check.True(!attrs.Contains("shuoming.txt") && !attrs.Contains("xiaowenjian.bin") && !attrs.Contains("xiangmu/chaoda.bin filter"), "普通文件与不存在的原文件没有被 LFS 跟踪");
        var plain = await Program.RunGitAsync(bare, "show", "main:xiangmu/shuoming.txt");
        Check.Contains("普通文件保留原格式原内容", plain.StdOut, "普通文本原样提交（不是 LFS 指针、不是压缩包）");
        var smallSize = await Program.RunGitAsync(bare, "cat-file", "-s", "main:xiangmu/zimulu/xiaowenjian.bin");
        Check.Equal(smallBytes.Length.ToString(), smallSize.StdOut.Trim(), "普通二进制文件以原始字节大小直接存储在仓库中");
        Check.True(!(await Program.RunGitAsync(bare, "show", "main:xiangmu/zimulu/xiaowenjian.bin")).StdOut.Contains("git-lfs.github.com"), "普通二进制文件不是 LFS 指针");

        // 从远程 LFS 对象库按指针取回每一卷，合并解压应还原出原始超大文件。
        var restoreDir = Path.Combine(env.Root, "restore");
        Directory.CreateDirectory(restoreDir);
        long totalVolumeSize = 0;
        foreach (var volume in volumeNames)
        {
            var pointer = (await Program.RunGitAsync(bare, "show", "main:" + volume)).StdOut.Replace("\r\n", "\n");
            var oidLine = pointer.Split('\n').Single(l => l.StartsWith("oid sha256:", StringComparison.Ordinal));
            var oid = oidLine["oid sha256:".Length..].Trim();
            var sizeLine = pointer.Split('\n').Single(l => l.StartsWith("size ", StringComparison.Ordinal));
            var volumeSize = long.Parse(sizeLine["size ".Length..].Trim());
            Check.True(volumeSize > 0 && volumeSize <= 100 * 1024, "远程分卷大小不超过 100KiB 上限");
            totalVolumeSize += volumeSize;
            var objectPath = Path.Combine(bare, "lfs", "objects", oid[..2], oid[2..4], oid);
            Check.True(File.Exists(objectPath), "远程 Git LFS 对象库存在分卷对象：" + volume);
            await File.WriteAllBytesAsync(Path.Combine(restoreDir, Path.GetFileName(volume)), await File.ReadAllBytesAsync(objectPath));
        }

        Check.True(totalVolumeSize >= bigBytes.Length && totalVolumeSize < bigBytes.Length + 4096, "分卷总量约等于原文件大小（仅存储，无压缩缩小）");
        var outDir = Path.Combine(restoreDir, "out");
        Directory.CreateDirectory(outDir);
        var unpack = await Program.RunSevenZipAsync(restoreDir, "x", "-y", "-bso0", "-bsp0", "-o" + outDir, Path.Combine(restoreDir, "chaoda.bin.7z.001"));
        Check.Equal(0, unpack.ExitCode, "7z 解压远程还原的分卷失败：" + unpack.StdErr);
        Check.True((await File.ReadAllBytesAsync(Path.Combine(outDir, "超大.bin"))).SequenceEqual(bigBytes), "从 Git 远程 LFS 取回全部分卷并解压后，还原出原中文文件名与原超大文件逐字节一致");
        Check.True(File.Exists(Path.Combine(sel, "超大.bin")), "本地中文源文件名保持不变");

        Check.Contains("仅存储 7z 分卷", result.Result!.Message, "结果消息说明只对超大单文件自动分卷");
        Check.Contains("其余文件保留原格式", result.Result.Message, "结果消息说明其余文件保留原格式");
        var logText = string.Join("\n", env.Tasks.GetLogTail(result.Id, 300));
        Check.Contains("其他文件保留原格式原样上传", logText, "日志写明其余文件未压缩");
        Check.True(!logText.Contains(env.Token) && !logText.Contains("ghp_"), "分卷快速上传日志不含令牌");
    }

    private static async Task LoopbackReleaseOriginalFiles()
    {
        using var env = new Env("loopback-release-original");
        env.Fake.SeedRepo("tester", "demo-repo");
        var release = new GitHubRelease { Id = 888, TagName = "v0.5.0-rc1", Name = "v0.5.0-rc1", HtmlUrl = "https://github.com/tester/demo-repo/releases/tag/v0.5.0-rc1" };
        env.Fake.Releases.Add(release);
        env.Fake.Assets[888] = new List<GitHubAsset>();
        var folder = Path.Combine(env.Root, "发布包");
        Program.WriteUtf8(Path.Combine(folder, "主程序.exe"), "MZ");
        Program.WriteUtf8(Path.Combine(folder, "文档", "readme.txt"), "hi");

        var secret = "loopback-original-secret-0123456789abcdef";
        await using var server = new LoopbackServer(env.Tasks, env.Accounts, env.Log, env.Settings, secret);
        var port = await server.StartAsync(48700 + Random.Shared.Next(0, 200));
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        http.DefaultRequestHeaders.Add("X-GithubUP-Secret", secret);

        async Task<JsonDocument> RunBody(object body)
        {
            var res = await http.PostAsync("/v1/tasks", new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"));
            var text = await res.Content.ReadAsStringAsync();
            Check.Equal(202, (int)res.StatusCode, "回环创建任务应返回 202：" + text);
            string id;
            using (var created = JsonDocument.Parse(text))
            {
                id = created.RootElement.GetProperty("taskId").GetString() ?? string.Empty;
            }

            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < deadline)
            {
                var finalText = await http.GetStringAsync($"/v1/tasks/{id}");
                var doc = JsonDocument.Parse(finalText);
                var status = doc.RootElement.GetProperty("status").GetString();
                if (status != "running")
                {
                    return doc;
                }

                doc.Dispose();
                await Task.Delay(80);
            }

            throw new Exception("回环任务超时未结束");
        }

        using (var doc = await RunBody(new { mode = "release", paths = new[] { folder }, owner = "tester", repo = "demo-repo", tag = "v0.5.0-rc1", mergeFolders = true }))
        {
            Check.Equal("succeeded", doc.RootElement.GetProperty("status").GetString(), "回环任务成功：" + doc.RootElement.ToString());
            var assets = doc.RootElement.GetProperty("result").GetProperty("assets").EnumerateArray().Select(a => a.GetString()).ToList();
            Check.True(assets.Count == 2 && assets.Contains("fabubao__zhuchengxu.exe") && assets.Contains("fabubao__wendang__readme.txt"), "文件夹逐个原文件作为附件（即使旧请求带 mergeFolders=true 也不压缩）：" + string.Join(",", assets));
            Check.True(!env.Fake.UploadedNames.Any(n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)), "没有生成 zip/7z 打包文件");
            Check.Equal("MZ", Encoding.UTF8.GetString(env.Fake.UploadedBytes["fabubao__zhuchengxu.exe"]), "原文件字节未被压缩改写");
        }

        using (var doc = await RunBody(new { mode = "release", paths = new[] { folder }, owner = "tester", repo = "demo-repo", tag = "v0.5.0-rc1" }))
        {
            Check.Equal("succeeded", doc.RootElement.GetProperty("status").GetString(), "省略参数的回环任务成功");
            var assets = doc.RootElement.GetProperty("result").GetProperty("assets").EnumerateArray().Select(a => a.GetString()).ToList();
            Check.True(assets.Count == 2 && assets.Contains("fabubao__zhuchengxu-2.exe") && assets.Contains("fabubao__wendang__readme-2.txt"), "再次发布仍逐个文件附件并自动改名：" + string.Join(",", assets));
            Check.True(!env.Fake.UploadedNames.Any(n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)), "两次都没有生成任何压缩包附件");
        }

        Check.Equal(4, env.Fake.Assets[888].Count, "两次发布共新增 4 个原文件附件");
    }

    private static async Task LoopbackTaskEndToEnd()
    {
        using var env = new Env("loopback-e2e");
        var secret = "e2e-secret-0123456789abcdef0123456789";
        var sel = Path.Combine(env.Root, "要上传的目录");
        Program.WriteUtf8(Path.Combine(sel, "文件一.txt"), "一");
        Program.WriteUtf8(Path.Combine(sel, "嵌套", "文件二.txt"), "二");
        var remotes = Path.Combine(env.Root, "remotes");
        Directory.CreateDirectory(Path.Combine(remotes, "tester"));
        var bare = Path.Combine(remotes, "tester", "loop-repo.git");
        var initBare = await Program.RunGitAsync(env.Root, "init", "--bare", "-b", "main", bare);
        Check.Equal(0, initBare.ExitCode, "裸仓库创建失败：" + initBare.StdErr);
        await using var server = new LoopbackServer(env.Tasks, env.Accounts, env.Log, env.Settings, secret, new TaskRunOptions { RemoteBaseUrl = remotes });
        var port = await server.StartAsync(48500 + Random.Shared.Next(0, 200));
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        http.DefaultRequestHeaders.Add("X-GithubUP-Secret", secret);

        var bad = await http.PostAsync("/v1/tasks", new StringContent("{\"mode\":\"nope\",\"paths\":[],\"owner\":\"tester\",\"repo\":\"demo\"}", Encoding.UTF8, "application/json"));
        Check.Equal(400, (int)bad.StatusCode, "非法 mode → 400");
        var badText = await bad.Content.ReadAsStringAsync();
        Check.Contains("invalid_args", badText, "错误码 invalid_args");

        var missingPath = await http.PostAsync("/v1/tasks", new StringContent(System.Text.Json.JsonSerializer.Serialize(new { mode = "quick", paths = new[] { Path.Combine(env.Root, "不存在") }, owner = "tester", repo = "demo" }), Encoding.UTF8, "application/json"));
        Check.Equal(400, (int)missingPath.StatusCode, "路径不存在 → 400");
        Check.Contains("路径不存在", await missingPath.Content.ReadAsStringAsync(), "原因写明路径不存在");

        var sensitiveDir = Path.Combine(env.Root, "含密钥");
        Program.WriteUtf8(Path.Combine(sensitiveDir, "id_rsa"), "dummy");
        var sensitive = await http.PostAsync("/v1/tasks", new StringContent(System.Text.Json.JsonSerializer.Serialize(new { mode = "quick", paths = new[] { sensitiveDir }, owner = "tester", repo = "demo" }), Encoding.UTF8, "application/json"));
        Check.Equal(400, (int)sensitive.StatusCode, "疑似密钥 → 400 直接拒绝");
        Check.Contains("sensitive", await sensitive.Content.ReadAsStringAsync(), "错误码 sensitive");

        var planBody = System.Text.Json.JsonSerializer.Serialize(new { mode = "quick", paths = new[] { sel }, owner = "tester", repo = "demo" });
        var planRes = await http.PostAsync("/v1/plan", new StringContent(planBody, Encoding.UTF8, "application/json"));
        var planText = await planRes.Content.ReadAsStringAsync();
        Check.Equal(200, (int)planRes.StatusCode, "/v1/plan 200");
        Check.Contains("yaoshangchuandemulu/qiantao/wenjianer.txt", planText, "计划列出将上传的转全拼路径");
        Check.Contains("\"valid\":true", planText, "计划有效");

        var createBody = JsonSerializer.Serialize(new { mode = "quick", paths = new[] { sel }, owner = "tester", repo = "loop-repo", branch = "main", visibility = "public", message = "回环上传" });
        var create = await http.PostAsync("/v1/tasks", new StringContent(createBody, Encoding.UTF8, "application/json"));
        var createText = await create.Content.ReadAsStringAsync();
        Check.Equal(202, (int)create.StatusCode, "/v1/tasks 应返回 202：" + createText);
        string id;
        using (var createDoc = JsonDocument.Parse(createText))
        {
            id = createDoc.RootElement.GetProperty("taskId").GetString() ?? string.Empty;
            Check.Equal("running", createDoc.RootElement.GetProperty("status").GetString(), "创建后为 running");
        }

        Check.True(id.Length > 0, "返回任务编号");
        var status = string.Empty;
        var finalText = string.Empty;
        var deadline = DateTime.UtcNow.AddSeconds(40);
        while (DateTime.UtcNow < deadline)
        {
            finalText = await http.GetStringAsync($"/v1/tasks/{id}");
            using var doc = JsonDocument.Parse(finalText);
            status = doc.RootElement.GetProperty("status").GetString() ?? string.Empty;
            if (status != "running")
            {
                break;
            }

            await Task.Delay(100);
        }

        Check.Equal("succeeded", status, "回环任务成功：" + finalText);
        using (var doc = JsonDocument.Parse(finalText))
        {
            var root = doc.RootElement;
            Check.True(root.TryGetProperty("stage", out _) && root.TryGetProperty("percent", out _) && root.TryGetProperty("speedBytesPerSec", out _), "进度字段齐全");
            Check.Equal(100, root.GetProperty("percent").GetDouble(), "完成后百分比 100");
            var result = root.GetProperty("result");
            Check.Equal("public", result.GetProperty("visibility").GetString(), "省略之外的 public 仍为公开");
            Check.Equal(2, result.GetProperty("uploadedPaths").GetInt32(), "上传路径数");
            Check.Equal("https://github.com/tester/loop-repo", result.GetProperty("repoUrl").GetString(), "仓库网页链接");
        }

        var logText = await http.GetStringAsync($"/v1/tasks/{id}/log?tail=50");
        Check.Contains("完成", logText, "日志尾部含完成记录");
        Check.True(!logText.Contains(env.Token) && !logText.Contains("ghp_"), "日志尾部已脱敏");
        var bareLog = await Program.RunGitAsync(bare, "log", "-1", "--format=%s");
        Check.Equal("回环上传", bareLog.StdOut.Trim(), "本地推送的提交说明来自回环任务");
        Check.Equal(404, (int)(await http.GetAsync("/v1/tasks/不存在")).StatusCode, "未知任务 404");
    }

    private static Task ExtensionStatus()
    {
        var root = Path.Combine(Program.TempRoot, "extension-status");
        Directory.CreateDirectory(root);
        var dshHome = Path.Combine(root, "dsh-home");
        var profileDir = Path.Combine(dshHome, "profiles", "desktop");
        Directory.CreateDirectory(Path.Combine(profileDir, "node_modules", "@local", "dsh-github-up"));
        Program.WriteUtf8(Path.Combine(profileDir, "package.json"), """
        {
          "name": "dsh-profile-desktop",
          "private": true,
          "dependencies": { "@local/dsh-github-up": "file:../../../extensions/Dsh-GitHub-UP" },
          "dsh": { "profile": { "bundles": ["@deepseek-ai/dsh-base", "@local/dsh-github-up"] } }
        }
        """);
        Program.WriteUtf8(Path.Combine(profileDir, "node_modules", "@local", "dsh-github-up", "package.json"), "{\"name\":\"@local/dsh-github-up\",\"version\":\"0.5.0\"}");
        var fakeExeDir = Path.Combine(root, "DeepSeek");
        Directory.CreateDirectory(Path.Combine(fakeExeDir, "resources"));
        var fakeExe = Path.Combine(fakeExeDir, "DeepSeek Harness.exe");
        File.WriteAllBytes(fakeExe, new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(fakeExeDir, "resources", "app.asar"), new byte[] { 2 });
        var dataDir = Path.Combine(root, "data");
        Directory.CreateDirectory(dataDir);
        Environment.SetEnvironmentVariable("GITHUBUP_DATA_DIR", dataDir);
        Environment.SetEnvironmentVariable("GITHUBUP_DSH_HOME", dshHome);
        Environment.SetEnvironmentVariable("GITHUBUP_DSH_EXE", fakeExe);
        Environment.SetEnvironmentVariable("GITHUBUP_DSH_PROFILE", "desktop");
        try
        {
            var log = new LogService(null, Path.Combine(dataDir, "logs"));
            var mgr = new ExtensionManager(log);
            var secret = mgr.EnsureSecret();
            Check.Equal(64, secret.Length, "配对口令 256 位十六进制");
            Check.Equal(secret, mgr.EnsureSecret(), "重复读取口令不变");
            mgr.CurrentPort = 47999;
            mgr.CurrentSecret = secret;
            JsonStore.Save(AppPaths.ExtensionConfigFile, new ExtensionConfig
            {
                ExePath = Path.Combine(root, "GithubUP.exe"),
                Port = 47999,
                Secret = secret,
                ExtensionVersion = "0.6.0",
            });
            var status = mgr.GetStatus();
            Check.True(status.DshFound, "找到模拟的 DSH");
            Check.True(status.Enabled, "启用列表与文件均存在 → 已启用");
            Check.True(status.Paired, "口令、端口匹配 → 已配对");
            Check.True(status.Notice is null, "没有提示：" + status.Notice);
            Check.Contains("已启用并配对", status.Detail, "状态说明");

            mgr.CurrentSecret = "another-secret-0123456789abcdef";
            var unpaired = mgr.GetStatus();
            Check.True(!unpaired.Paired, "口令不匹配 → 未配对");
            Check.Contains("重新启用", unpaired.Notice ?? string.Empty, "提示重新启用");

            var loc = DshLocator.Locate();
            Check.Equal(profileDir, loc.ProfileDir, "定位当前用户 profile");
            Check.True(loc.CliPath!.EndsWith("dsh-desktop-host\\lib\\cli.js", StringComparison.OrdinalIgnoreCase), "CLI 入口路径");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GITHUBUP_DSH_HOME", null);
            Environment.SetEnvironmentVariable("GITHUBUP_DSH_EXE", null);
            Environment.SetEnvironmentVariable("GITHUBUP_DSH_PROFILE", null);
            Environment.SetEnvironmentVariable("GITHUBUP_DATA_DIR", Path.Combine(Program.TempRoot, "default-data"));
        }

        return Task.CompletedTask;
    }
}
