using System.IO.Compression;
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
        add("发布附件（整合）：文件夹打 zip、同名自动改名、不覆盖旧附件、临时 zip 清理", ReleaseIntegration);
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

        public Env(string name, Action<AppSettings>? tweak = null)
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
            Tasks = new TaskManager(Accounts, Settings, History, Log, new GitRunner(), _ => Fake);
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
        Check.True(files.Contains("项目资料/说明.txt"), "保留文件夹与文件名");
        Check.True(files.Contains("项目资料/子目录/中文文件.md"), "嵌套中文路径");
        Check.True(files.Contains("项目资料/空资料/.gitkeep"), "空目录 .gitkeep");
        Check.True(files.Contains("顶层散文件.txt"), "散落文件在根上");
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
        env.Fake.Assets[777] = new List<GitHubAsset> { new() { Id = 1, Name = "安装包.exe", Size = 3 } };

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
        Check.Equal(2, result.Result.Assets.Count, "两个附件");
        Check.True(result.Result.Assets.Contains("发布资料.zip"), "文件夹打成一个 zip");
        Check.True(result.Result.Assets.Contains("安装包-2.exe"), "同名附件自动改名");
        Check.True(env.Fake.Assets[777].Any(a => a.Id == 1 && a.Name == "安装包.exe"), "旧附件未被覆盖");
        Check.True(!env.Fake.DeletedNames.Contains("安装包.exe"), "没有删除旧附件");

        using (var zip = new ZipArchive(new MemoryStream(env.Fake.UploadedBytes["发布资料.zip"]), ZipArchiveMode.Read))
        {
            var names = zip.Entries.Select(e => e.FullName.Replace('\\', '/')).ToList();
            Check.True(names.Contains("发布资料/说明.txt"), "zip 含中文说明");
            Check.True(names.Contains("发布资料/子目录/数据.bin"), "zip 保留目录结构与文件夹名");
            using var entryStream = zip.Entries.Single(e => e.FullName.Replace('\\', '/') == "发布资料/子目录/数据.bin").Open();
            using var ms = new MemoryStream();
            await entryStream.CopyToAsync(ms);
            Check.True(ms.ToArray().SequenceEqual(data), "zip 内二进制内容一致");
        }

        Check.Equal("exe-bytes", Encoding.UTF8.GetString(env.Fake.UploadedBytes["安装包-2.exe"]), "改名后的散文件内容一致");
        Check.Equal(2, result.Result.UploadedPaths, "上传路径数");
        Check.Equal(env.Fake.UploadedBytes.Values.Sum(b => (long)b.Length), result.Result.TotalBytes, "合计字节与实际上传一致");
        Check.True(!Directory.Exists(Path.Combine(env.DataDir, "work", "release-" + result.Id)), "临时打包目录清理");

        var second = await env.RunToEnd(req);
        Check.Equal(TaskStatus.Succeeded, second.Status, "第二次发布成功：" + second.Error?.Message);
        Check.True(second.Result!.Assets.SequenceEqual(new[] { "发布资料-2.zip", "安装包-3.exe" }), "再次同名继续自动改名：" + string.Join(",", second.Result.Assets));
        Check.Equal(5, env.Fake.Assets[777].Count, "旧附件全部保留（1 个原有 + 两次各 2 个新附件）");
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
        Check.Contains("要上传的目录/文件一.txt", planText, "计划列出将上传的路径");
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
        Program.WriteUtf8(Path.Combine(profileDir, "node_modules", "@local", "dsh-github-up", "package.json"), "{\"name\":\"@local/dsh-github-up\",\"version\":\"0.3.0\"}");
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
                ExtensionVersion = "0.3.0",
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
