using System.Net;
using System.Net.Http.Headers;
using System.Text;
using GithubUP.Core;

namespace GithubUP.Tests;

internal static class UnitTests
{
    public static void Register(Action<string, Func<Task>> add)
    {
        add("脱敏：令牌、Authorization、配对口令与 URL 凭据", RedactorRedacts);
        add("校验：仓库名、所有者、分支、tag、邮箱", Validators);
        add("忽略规则：内置、额外、目录与锚定", IgnoreRules);
        add("规划器：文件与文件夹混合、中文路径、空目录 .gitkeep、忽略计数", PlannerMixed);
        add("规划器：重名冲突不覆盖", PlannerConflicts);
        add("规划器：超过大小上限、只有被忽略的内容、敏感文件名", PlannerLimits);
        add("规划器：Release 模式文件夹成为单个 zip 资产", PlannerRelease);
        add("规划器：禁止选择本程序数据目录，嵌套时自动排除", PlannerDataDir);
        add("DPAPI 与账号：加密落盘、只暴露后四位、默认账号切换", AccountsVault);
        add("设置与历史：默认公开、历史最多 20 条", SettingsAndHistory);
        add("GitHub API：404、公开/私人创建、401/403/422 映射", GitHubApiErrorsAndCreate);
        add("GitHub API：Release 上传带真实 Content-Length 与进度", GitHubReleaseUpload);
    }

    private static Task RedactorRedacts()
    {
        var r = new Redactor();
        r.AddSecret("ghp_UnitTestToken1234567890abcdefghijkl");
        var raw = "Authorization: Bearer ghp_UnitTestToken1234567890abcdefghijkl\n" +
                  "x-githubup-secret: abcd1234efgh5678\n" +
                  "url=https://user:pass@example.com/x\n" +
                  "{\"token\":\"github_pat_11ABCDEFG0123456789_abcdefghijklmnop\"}\n" +
                  "plain ghp_AnotherToken1234567890abcdefghijklmnop";
        var safe = r.Redact(raw);
        Check.True(!safe.Contains("ghp_UnitTestToken1234567890abcdefghijkl"), "完整令牌应被替换");
        Check.True(!safe.Contains("github_pat_11ABCDEFG"), "github_pat 令牌应被替换");
        Check.True(!safe.Contains("ghp_AnotherToken"), "未登记的 ghp 令牌也应被模式替换");
        Check.True(!safe.Contains("abcd1234efgh5678"), "配对口令请求头应被替换");
        Check.True(!safe.Contains("user:pass@"), "URL 内嵌凭据应被替换");
        Check.Contains("Authorization: ***", safe, "Authorization 头被打码");
        Check.Contains("x-githubup-secret: ***", safe, "保留请求头名");
        Check.Contains("https://***", safe, "URL 前缀保留");
        return Task.CompletedTask;
    }

    private static Task Validators()
    {
        Check.True(NameValidator.ValidateRepoName("GithubUP") is null, "GithubUP 合法");
        Check.True(NameValidator.ValidateRepoName("my-repo_1.0") is null, "含点与下划线合法");
        foreach (var bad in new[] { "", "a b", "中文仓库", ".", "..", new string('a', 101), "repo/name", "repo?" })
        {
            Check.True(NameValidator.ValidateRepoName(bad) is not null, "仓库名应被拒绝：" + bad);
        }

        Check.True(NameValidator.ValidateOwner("Womanyi") is null, "所有者合法");
        Check.True(NameValidator.ValidateOwner("my-org-2") is null, "组织名合法");
        foreach (var bad in new[] { "", "-bad", "bad-", "bad--x", "a b", "组织" })
        {
            Check.True(NameValidator.ValidateOwner(bad) is not null, "所有者应被拒绝：" + bad);
        }

        foreach (var good in new[] { "main", "feature/登录", "release/v0.1.0", "fix_1" })
        {
            Check.True(NameValidator.ValidateBranchName(good) is null, "分支名应合法：" + good);
        }

        foreach (var bad in new[] { "", "@", "-x", "a..b", "a b", "a~b", "a^b", "a:b", "a?b", "a*b", "a[b", "x.lock", "/x", "x/", "x//y", "x@{y}", "a\\b", "x." })
        {
            Check.True(NameValidator.ValidateBranchName(bad) is not null, "分支名应被拒绝：" + bad);
        }

        Check.True(NameValidator.ValidateTagName("v0.1.0") is null, "tag v0.1.0 合法");
        Check.True(NameValidator.ValidateTagName("发布/候选") is null, "中文 tag 合法");
        Check.True(NameValidator.ValidateTagName("bad..tag") is not null, "含 .. 的 tag 被拒绝");
        Check.True(NameValidator.ValidateEmail("womanyi2023@outlook.com") is null, "作者邮箱合法");
        Check.True(NameValidator.ValidateEmail("not-an-email") is not null, "无效邮箱被拒绝");
        return Task.CompletedTask;
    }

    private static Task IgnoreRules()
    {
        var m = new IgnoreMatcher("dist/\n*.tmp\ncache/**\n/docs/*.bak\n!keep-ignored");
        Check.True(m.IsIgnored("bin", true), "bin/ 目录");
        Check.True(m.IsIgnored("src/bin", true), "任意深度的 bin/ 目录");
        Check.True(!m.IsIgnored("src/bin", false), "bin/ 不匹配文件");
        Check.True(m.IsIgnored("node_modules", true), "node_modules/");
        Check.True(m.IsIgnored("app.user", false), "*.user");
        Check.True(m.IsIgnored("a/b/项目.user", false), "任意深度的 *.user");
        Check.True(m.IsIgnored(".git", true) && m.IsIgnored(".git", false), ".git 始终忽略");
        Check.True(!m.IsIgnored(".gitignore", false), ".gitignore 不忽略");
        Check.True(m.IsIgnored("dist", true) && m.IsIgnored("sub/dist", true), "额外目录规则");
        Check.True(m.IsIgnored("notes.tmp", false), "额外通配 *.tmp");
        Check.True(m.IsIgnored("cache/a/b.bin", false), "** 匹配多级");
        Check.True(m.IsIgnored("docs/a.bak", false), "锚定 docs/*.bak");
        Check.True(!m.IsIgnored("other/docs/a.bak", false), "锚定规则不匹配其他目录");
        Check.True(!m.IsIgnored("keep-ignored", false), "不支持取反，! 开头的行被跳过");
        Check.True(new IgnoreMatcher("").IsIgnored("obj", true), "默认忽略 obj/");
        return Task.CompletedTask;
    }

    private static string NewDir(string name)
    {
        var dir = Path.Combine(Program.TempRoot, "unit", name);
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, true);
        }

        Directory.CreateDirectory(dir);
        return dir;
    }

    private static Task PlannerMixed()
    {
        var root = NewDir("planner-mixed");
        var sel = Path.Combine(root, "资料夹");
        Program.WriteUtf8(Path.Combine(sel, "a.txt"), "hello");
        Program.WriteUtf8(Path.Combine(sel, "子目录", "说明.md"), "中文内容");
        Directory.CreateDirectory(Path.Combine(sel, "空目录"));
        Directory.CreateDirectory(Path.Combine(sel, "空目录", "再一层"));
        Program.WriteUtf8(Path.Combine(sel, "node_modules", "pkg", "index.js"), "ignored");
        Program.WriteUtf8(Path.Combine(sel, "工具.user"), "ignored");
        Program.WriteUtf8(Path.Combine(sel, "id_rsa"), "private-key-content-not-read");
        var loose = Path.Combine(root, "散文件.txt");
        Program.WriteUtf8(loose, "loose");

        var plan = new UploadPlanner(new IgnoreMatcher(string.Empty), dataDir: Path.Combine(root, "data")).Plan(new TaskRequest
        {
            Mode = UploadMode.Quick,
            Paths = new List<string> { sel, loose, loose },
        });
        Check.True(plan.Errors.Count == 0, "不应有错误：" + string.Join("；", plan.Errors));
        Check.True(plan.IsValid, "计划应有效");
        Check.True(plan.IncludedPaths.Contains("资料夹/a.txt"), "保留文件夹名与内部结构");
        Check.True(plan.IncludedPaths.Contains("资料夹/子目录/说明.md"), "中文子路径");
        Check.True(plan.IncludedPaths.Contains("散文件.txt"), "散落文件放在根上");
        Check.True(plan.GeneratedPaths.Contains("资料夹/空目录/再一层/.gitkeep"), "嵌套空目录生成 .gitkeep");
        Check.Equal(1, plan.GeneratedPaths.Count, "只有真正为空的叶子目录生成 .gitkeep，并把父目录一起留在 Git 里");
        Check.Equal(2, plan.IgnoredCount, "node_modules 下 1 个文件与 1 个 *.user 被忽略");
        Check.Equal(1, plan.SensitiveFiles.Count, "id_rsa 被标记为疑似密钥");
        Check.True(plan.SensitiveFiles.Contains("资料夹/id_rsa"), "敏感文件路径");
        Check.Equal(5 + Encoding.UTF8.GetByteCount("中文内容") + 5 + Encoding.UTF8.GetByteCount("private-key-content-not-read"), plan.TotalBytes, "合计大小（含被标记的敏感文件，由调用方确认后才上传）");
        Check.Equal(4, plan.Files.Count, "去重后的文件数（a.txt、说明.md、id_rsa、散文件.txt；路径重复项只算一次）");
        return Task.CompletedTask;
    }

    private static Task PlannerConflicts()
    {
        var root = NewDir("planner-conflict");
        var a = Path.Combine(root, "甲");
        var b = Path.Combine(root, "乙");
        Program.WriteUtf8(Path.Combine(a, "同名.txt"), "a");
        Program.WriteUtf8(Path.Combine(b, "同名.txt"), "b");
        Directory.CreateDirectory(Path.Combine(a, "重名目录"));
        Directory.CreateDirectory(Path.Combine(b, "重名目录"));
        Program.WriteUtf8(Path.Combine(a, "重名目录", "x.txt"), "x");
        var plan = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest
        {
            Mode = UploadMode.Quick,
            Paths = new List<string> { Path.Combine(a, "同名.txt"), Path.Combine(b, "同名.txt"), Path.Combine(a, "重名目录"), Path.Combine(b, "重名目录") },
        });
        Check.True(plan.Conflicts.Count == 2, "两个散落文件重名与两个顶层文件夹重名都应报告：" + plan.Conflicts.Count);
        Check.True(plan.Conflicts.All(c => c.Contains("重名冲突")), "冲突文案");
        var again = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { a, b } });
        Check.True(again.Conflicts.Count == 0, "不同名顶层文件夹内部同名不冲突：" + string.Join("；", again.Conflicts));
        Check.True(again.IncludedPaths.Contains("甲/同名.txt") && again.IncludedPaths.Contains("乙/同名.txt"), "各自保留自己的目录结构");
        return Task.CompletedTask;
    }

    private static Task PlannerLimits()
    {
        var root = NewDir("planner-limits");
        var big = Path.Combine(root, "big.bin");
        Program.WriteUtf8(big, "1234567890");
        var small = new UploadPlanner(new IgnoreMatcher(string.Empty), maxFileBytes: 5);
        var plan = small.Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { big } });
        Check.True(plan.TooLargeFiles.Count == 1, "超过上限被标记");
        Check.True(plan.Errors.Any(e => e.Contains("超过 100MB")), "错误信息说明 100MB 与 Git LFS/Release");
        Check.True(!plan.IsValid, "计划无效");

        var onlyIgnored = Path.Combine(root, "只有忽略项");
        Program.WriteUtf8(Path.Combine(onlyIgnored, "node_modules", "x.js"), "x");
        var emptyPlan = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { onlyIgnored } });
        Check.True(emptyPlan.Errors.Any(e => e.Contains("没有可上传的文件")), "没有可上传内容时报错");
        var missing = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { Path.Combine(root, "不存在.txt") } });
        Check.True(missing.Errors.Any(e => e.Contains("路径不存在")), "不存在的路径报错");
        var secret = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { big } });
        Check.True(secret.SensitiveFiles.Count == 0, "普通文件不触发敏感");
        var pem = Path.Combine(root, "证书.pem");
        Program.WriteUtf8(pem, "x");
        Check.True(new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { pem } }).SensitiveFiles.Count == 1, "*.pem 被标记");
        return Task.CompletedTask;
    }

    private static Task PlannerRelease()
    {
        var root = NewDir("planner-release");
        var folder = Path.Combine(root, "发布包");
        Program.WriteUtf8(Path.Combine(folder, "主程序.exe"), "MZ");
        Program.WriteUtf8(Path.Combine(folder, "文档", "readme.txt"), "hi");
        Program.WriteUtf8(Path.Combine(folder, "bin", "debug.pdb"), "ignored");
        var exe = Path.Combine(root, "独立文件.7z");
        Program.WriteUtf8(exe, "7z");
        var plan = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest
        {
            Mode = UploadMode.Release,
            Paths = new List<string> { folder, exe },
        });
        Check.True(plan.Errors.Count == 0, "不应有错误：" + string.Join("；", plan.Errors));
        Check.Equal(2, plan.Assets.Count, "一个文件夹 zip + 一个文件");
        var zipAsset = plan.Assets.Single(a => a.IsFolder);
        Check.Equal("发布包.zip", zipAsset.AssetName, "文件夹成为单个 zip 资产");
        Check.Equal(2, zipAsset.Files.Count, "zip 包含 2 个未忽略文件");
        Check.True(zipAsset.Files.All(f => f.RelativePath.StartsWith("发布包/")), "zip 内保留文件夹顶层目录名");
        Check.Equal(1, plan.IgnoredCount, "文件夹内 bin/ 被忽略");
        Check.True(plan.Assets.Any(a => !a.IsFolder && a.AssetName == "独立文件.7z"), "散落文件按原名成为资产");
        var emptyOnly = Path.Combine(root, "只有空目录");
        Directory.CreateDirectory(Path.Combine(emptyOnly, "内部"));
        var emptyPlan = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Release, Paths = new List<string> { emptyOnly } });
        Check.True(emptyPlan.Errors.Any(e => e.Contains("没有可上传的文件")), "Release 空文件夹没有可上传内容");
        var folderWithEmpty = Path.Combine(root, "带空目录");
        Program.WriteUtf8(Path.Combine(folderWithEmpty, "a.txt"), "a");
        Directory.CreateDirectory(Path.Combine(folderWithEmpty, "空"));
        var withEmpty = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Release, Paths = new List<string> { folderWithEmpty } });
        Check.True(withEmpty.Assets.Single().EmptyDirs.Contains("带空目录/空/"), "zip 保留空目录条目");
        return Task.CompletedTask;
    }

    private static Task PlannerDataDir()
    {
        var root = NewDir("planner-data");
        var data = Path.Combine(root, "父目录", "data");
        Program.WriteUtf8(Path.Combine(data, "accounts.bin"), "secret");
        Program.WriteUtf8(Path.Combine(root, "父目录", "keep.txt"), "ok");
        var planner = new UploadPlanner(new IgnoreMatcher(string.Empty), dataDir: data);
        var direct = planner.Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { data, Path.Combine(data, "accounts.bin") } });
        Check.True(direct.Errors.Count >= 1 && direct.Errors[0].Contains("不能选择 GithubUP 自己的数据目录"), "直接选择数据目录被拒绝");
        var nested = planner.Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { Path.Combine(root, "父目录") } });
        Check.True(nested.Errors.Count == 0, "父目录可上传");
        Check.True(nested.IncludedPaths.Contains("父目录/keep.txt"), "正常文件包含");
        Check.True(!nested.IncludedPaths.Any(p => p.Contains("accounts.bin")), "嵌套的数据目录被排除");
        Check.Equal(1, nested.IgnoredCount, "数据目录里的文件计入忽略");
        return Task.CompletedTask;
    }

    private static Task AccountsVault()
    {
        var path = Path.Combine(NewDir("vault"), "accounts.bin");
        var plain = Encoding.UTF8.GetBytes("GithubUP DPAPI 测试明文");
        var blob = Dpapi.Protect(plain);
        Check.True(!blob.SequenceEqual(plain), "密文不同于明文");
        Check.True(Dpapi.Unprotect(blob).SequenceEqual(plain), "DPAPI 往返一致");

        var svc = new AccountService(path);
        var tokenA = "ghp_UnitTestToken1234567890abcdefghijkl";
        var tokenB = "github_pat_11ABCDEFG0123456789_abcdefghijklmnop";
        var a = svc.Add("主账号", tokenA, "alice");
        var b = svc.Add("备用", tokenB, "bob");
        Check.True(a.IsDefault && !b.IsDefault, "第一个账号默认");
        Check.Equal("ijkl", a.TokenTail, "只暴露后四位");
        Check.Equal(2, svc.Accounts.Count, "两个账号");
        var bytes = File.ReadAllBytes(path);
        var asText = Encoding.UTF8.GetString(bytes);
        Check.True(!asText.Contains("ghp_UnitTestToken"), "accounts.bin 不含明文令牌");
        Check.True(!asText.Contains("alice"), "accounts.bin 整体被加密（连登录名也不明文）");
        var reloaded = new AccountService(path);
        Check.Equal("alice", reloaded.Default!.Login, "重新加载后默认账号正确");
        Check.Equal(tokenA, reloaded.GetToken(a.Id), "重新加载后令牌可解密");
        reloaded.SetDefault(b.Id);
        Check.Equal("bob", reloaded.Default!.Login, "切换默认账号");
        reloaded.Remove(b.Id);
        Check.Equal("alice", reloaded.Default!.Login, "移除默认账号后其余账号接任默认");
        var dup = reloaded.Add("改名", tokenA, "alice");
        Check.Equal(1, reloaded.Accounts.Count, "重复令牌不产生重复账号");
        Check.Equal("改名", dup.DisplayName, "重复添加更新备注名");
        return Task.CompletedTask;
    }

    private static Task SettingsAndHistory()
    {
        var dir = NewDir("settings");
        var svc = new SettingsService(Path.Combine(dir, "settings.json"));
        var s = svc.Current;
        Check.True(s.DefaultPublic, "默认公开");
        Check.Equal("main", s.DefaultBranch, "默认分支 main");
        Check.Equal("ManYi（LuLu）", s.CommitAuthorName, "默认提交作者名");
        Check.Equal("womanyi2023@outlook.com", s.CommitAuthorEmail, "默认提交邮箱");
        Check.True(!s.AgreementAccepted, "首次启动未同意协议");
        s.ExtraIgnores = "*.tmp";
        s.ProxyMode = "invalid-mode";
        s.DefaultPublic = false;
        svc.Save(s);
        var back = new SettingsService(Path.Combine(dir, "settings.json")).Current;
        Check.Equal("*.tmp", back.ExtraIgnores, "保存额外忽略规则");
        Check.Equal("system", back.ProxyMode, "无效代理模式回退 system");
        Check.True(!back.DefaultPublic, "可设置默认私人");

        var history = new HistoryService(Path.Combine(dir, "history.json"));
        for (var i = 0; i < 25; i++)
        {
            history.Record(new HistoryItem { Mode = UploadMode.Quick, Owner = "tester", Repo = "repo-" + i, Branch = "main" });
        }

        Check.Equal(20, history.Items.Count, "历史最多 20 条");
        Check.Equal("repo-24", history.Items[0].Repo, "最新记录在最前");
        Check.Equal("repo-5", history.Items[^1].Repo, "最旧被挤出");
        history.Record(new HistoryItem { Mode = UploadMode.Quick, Owner = "tester", Repo = "repo-24", Branch = "main" });
        Check.Equal(20, history.Items.Count, "重复目标不新增条目");
        return Task.CompletedTask;
    }

    private static Task GitHubApiErrorsAndCreate()
    {
        using var token = new CancellationTokenSource();
        var handler = new FakeHttpHandler();
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var client = new GitHubClient(http, "https://api.github.com", "https://uploads.github.com", "GithubUP.Tests/0.1.0");
        var tokenStr = "test-token";

        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}");
        Check.True(client.GetRepoAsync(tokenStr, "tester", "missing", token.Token).GetAwaiter().GetResult() is null, "404 → null");
        Check.Contains("repos/tester/missing", handler.Requests[^1].Url, "请求路径");
        Check.Equal("Bearer test-token", handler.Requests[^1].Auth, "Bearer 认证头");

        handler.Responder = (_, _) => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("{\"message\":\"Bad credentials\"}") };
        Check.ThrowsAsync(() => client.GetUserAsync(tokenStr, token.Token), "auth", "401 → auth").GetAwaiter().GetResult();

        var forbidden = new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("{\"message\":\"Resource not accessible by integration\"}") };
        forbidden.Headers.TryAddWithoutValidation("x-ratelimit-remaining", "0");
        handler.Responder = (_, _) => forbidden;
        Check.ThrowsAsync(() => client.GetUserAsync(tokenStr, token.Token), "rate_limit", "403 且剩余 0 → rate_limit").GetAwaiter().GetResult();

        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.Forbidden, "{\"message\":\"Resource not accessible by integration\"}");
        var perm = Check.ThrowsAsync(() => client.GetUserAsync(tokenStr, token.Token), "permission", "403 → permission").GetAwaiter().GetResult();
        Check.Contains("权限不足", perm.Message, "403 文案");

        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.Created, "{\"id\":1,\"name\":\"demo\",\"full_name\":\"tester/demo\",\"html_url\":\"https://github.com/tester/demo\",\"private\":false,\"default_branch\":\"main\"}");
        var repo = client.CreateRepoAsync(tokenStr, "tester", "demo", isPrivate: false, ownerIsOrganization: false, token.Token).GetAwaiter().GetResult();
        Check.Equal("tester/demo", repo.FullName, "创建仓库响应");
        Check.Contains("POST /user/repos", handler.Requests[^1].Method + " " + new Uri(handler.Requests[^1].Url).AbsolutePath, "个人仓库路径");
        Check.Contains("\"private\":false", handler.Requests[^1].Body ?? "", "默认公开：private=false");

        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.Created, "{\"id\":2,\"name\":\"demo\",\"full_name\":\"acme/demo\",\"html_url\":\"https://github.com/acme/demo\",\"private\":true}");
        var orgRepo = client.CreateRepoAsync(tokenStr, "acme", "demo", isPrivate: true, ownerIsOrganization: true, token.Token).GetAwaiter().GetResult();
        Check.Contains("/orgs/acme/repos", new Uri(handler.Requests[^1].Url).AbsolutePath, "组织仓库路径");
        Check.Contains("\"private\":true", handler.Requests[^1].Body ?? "", "显式私人：private=true");
        Check.True(orgRepo.Private, "私人仓库标记");

        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.UnprocessableEntity, "{\"message\":\"Repository creation failed.\",\"errors\":[{\"message\":\"name already exists on this account\"}]}");
        Check.ThrowsAsync(() => client.CreateRepoAsync(tokenStr, "tester", "demo", false, false, token.Token), "repo_conflict", "422 已存在 → repo_conflict").GetAwaiter().GetResult();

        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.OK, "{\"role\":\"admin\",\"state\":\"active\"}");
        Check.True(client.CanCreateInOrganizationAsync(tokenStr, "acme", token.Token).GetAwaiter().GetResult(), "组织管理员可创建");
        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.OK, "{\"role\":\"member\",\"state\":\"active\"}");
        Check.True(!client.CanCreateInOrganizationAsync(tokenStr, "acme", token.Token).GetAwaiter().GetResult(), "组织普通成员不可创建");
        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}");
        Check.True(!client.CanCreateInOrganizationAsync(tokenStr, "other", token.Token).GetAwaiter().GetResult(), "非成员不可创建");
        return Task.CompletedTask;
    }

    private static async Task GitHubReleaseUpload()
    {
        var dir = Path.Combine(Program.TempRoot, "unit", "upload");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "安装包.bin");
        var payload = new byte[20000];
        new Random(7).NextBytes(payload);
        await File.WriteAllBytesAsync(file, payload);

        var handler = new FakeHttpHandler();
        handler.Responder = (_, _) =>
        {
            var assetName = "安装包.bin";
            return FakeHttpHandler.Json(HttpStatusCode.Created, $"{{\"id\":77,\"name\":\"{assetName}\",\"size\":20000}}");
        };
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var client = new GitHubClient(http, "https://api.github.com", "https://uploads.github.com", "GithubUP.Tests/0.1.0");
        var progress = new List<long>();
        var asset = await client.UploadReleaseAssetAsync("test-token", "tester", "demo", 123, file, "安装包.bin", p => progress.Add(p), CancellationToken.None);
        Check.Equal(77L, asset.Id, "上传响应解析");
        var req = handler.Requests.Single();
        Check.Equal("POST", req.Method, "上传方法");
        Check.Equal("https://uploads.github.com/repos/tester/demo/releases/123/assets?name=" + Uri.EscapeDataString("安装包.bin"), req.Url, "上传地址与 URL 编码");
        Check.Equal(20000L, req.ContentLength, "真实 Content-Length");
        Check.Equal("Bearer test-token", req.Auth, "上传认证头");
        Check.True(progress.Count >= 1, "进度回调触发");
        Check.True(progress.SequenceEqual(progress.OrderBy(x => x)), "进度单调不减");
        Check.Equal(20000L, progress[^1], "进度到达文件末尾");
    }
}
