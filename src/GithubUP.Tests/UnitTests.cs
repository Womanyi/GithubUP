using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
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
        add("上传上限边界：恰好 100 MiB 允许，超出 1 字节拒绝", PlannerBoundary);
        add("规划器：Release 模式不压缩文件夹，逐个原文件作为附件、空目录跳过、散文件原名", PlannerRelease);
        add("规划器：禁止选择本程序数据目录，嵌套时自动排除", PlannerDataDir);
        add("DPAPI 与账号：加密落盘、只暴露后四位、默认账号切换", AccountsVault);
        add("设置与历史：默认公开、历史最多 20 条", SettingsAndHistory);
        add("GitHub API：404、公开/私人创建、401/403/422 映射", GitHubApiErrorsAndCreate);
        add("GitHub API：Release 上传带真实 Content-Length 与进度", GitHubReleaseUpload);
        add("GitHub API：流式 base64 blob 上传（分块对齐、精确 Content-Length、进度与内容一致）", GitHubBlobStreaming);
        add("规划器：超过阈值进入 Git LFS、超过 2GB 拒绝、关闭 LFS 时拒绝", PlannerLfs);
        add("规划器：Git 上传只有单个文件超过分卷阈值才进入 LargeFilesForSplit，其余走 LFS 或原样", PlannerGitSplit);
        add("规划器：Release 文件夹展开为原文件附件、忽略规则与附件重名冲突", PlannerReleaseNonMerged);
        add("中文文件名转换：仅汉字转小写全拼，ASCII、扩展名、空格与符号原样，路径逐段转换", PinyinNameConversion);
        add("中文文件名冲突：同音字或与英文名转全拼后重名时计划拒绝，不覆盖", PinyinCollision);
        add("GitHub API：Git LFS Batch 请求与上传对象（认证、头、进度、权限错误映射）", GitHubLfsClient);
        add("分卷服务：超过阈值生成仅存储 7z 分卷（Method=Copy、每卷上限、连续命名、可还原）", SplitArchiveStoreOnly);
        add("GitHub API：下载仓库文件（raw blob）与 Git LFS 下载对象", GitHubDownloadClient);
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
        Check.True(plan.IncludedPaths.Contains("ziliaojia/a.txt"), "中文文件夹名转全拼，保留内部结构");
        Check.True(plan.IncludedPaths.Contains("ziliaojia/zimulu/shuoming.md"), "中文子路径");
        Check.True(plan.IncludedPaths.Contains("sanwenjian.txt"), "散落文件放在根上");
        Check.True(plan.GeneratedPaths.Contains("ziliaojia/kongmulu/zaiyiceng/.gitkeep"), "嵌套空目录生成 .gitkeep");
        Check.Equal(1, plan.GeneratedPaths.Count, "只有真正为空的叶子目录生成 .gitkeep，并把父目录一起留在 Git 里");
        Check.Equal(2, plan.IgnoredCount, "node_modules 下 1 个文件与 1 个 *.user 被忽略");
        Check.Equal(1, plan.SensitiveFiles.Count, "id_rsa 被标记为疑似密钥");
        Check.True(plan.SensitiveFiles.Contains("资料夹/id_rsa"), "敏感文件路径（按本地原始相对路径检测）");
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
        Check.True(again.IncludedPaths.Contains("jia/tongming.txt") && again.IncludedPaths.Contains("yi/tongming.txt"), "各自保留自己的目录结构");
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

    private static async Task PlannerRelease()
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
        Check.Equal(3, plan.Assets.Count, "文件夹内 2 个未忽略文件各自作为附件 + 1 个散文件");
        Check.True(plan.Assets.All(a => !a.IsFolder), "不再生成文件夹打包（zip）资产");
        Check.True(plan.Assets.All(a => a.Files.Count == 1), "每个附件只对应一个原始文件");
        var names = plan.Assets.Select(a => a.AssetName).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Check.True(names.SequenceEqual(new[] { "fabubao__zhuchengxu.exe", "fabubao__wendang__readme.txt", "duliwenjian.7z" }.OrderBy(n => n, StringComparer.Ordinal)), "附件名保留 __ 层级与原扩展名：" + string.Join(",", names));
        Check.True(!names.Any(n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)), "Release 模式绝不生成 zip 附件");
        Check.Equal("MZ", await File.ReadAllTextAsync(plan.Assets.Single(a => a.AssetName == "fabubao__zhuchengxu.exe").SourcePath), "附件源路径指向原始文件（原格式、原字节）");
        Check.Equal(1, plan.IgnoredCount, "文件夹内 bin/ 被忽略");
        Check.True(plan.Assets.Any(a => a.AssetName == "duliwenjian.7z"), "散落文件按原名成为资产（即使原本就是 .7z 也不二次打包）");
        var emptyOnly = Path.Combine(root, "只有空目录");
        Directory.CreateDirectory(Path.Combine(emptyOnly, "内部"));
        var emptyPlan = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Release, Paths = new List<string> { emptyOnly } });
        Check.True(emptyPlan.Errors.Any(e => e.Contains("没有可上传的文件")), "Release 空文件夹没有可上传内容");
        var folderWithEmpty = Path.Combine(root, "带空目录");
        Program.WriteUtf8(Path.Combine(folderWithEmpty, "a.txt"), "a");
        Directory.CreateDirectory(Path.Combine(folderWithEmpty, "空"));
        var withEmpty = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Release, Paths = new List<string> { folderWithEmpty } });
        Check.True(withEmpty.Assets.Count == 1 && withEmpty.Assets[0].AssetName == "daikongmulu__a.txt", "文件夹内只有真实文件成为附件，空目录不会生成 zip 或附件");
        Check.Equal("a", await File.ReadAllTextAsync(withEmpty.Assets[0].SourcePath), "文件内容保持原样");
    }

    private static Task PlannerBoundary()
    {
        var root = NewDir("planner-boundary");
        var exact = Path.Combine(root, "恰好100MiB.bin");
        using (var fs = new FileStream(exact, FileMode.Create, FileAccess.Write))
        {
            fs.SetLength(UploadPlanner.DefaultMaxFileBytes);
        }

        Check.Equal(104857600L, UploadPlanner.DefaultMaxFileBytes, "100 MiB = 104,857,600 字节");
        var planner = new UploadPlanner(new IgnoreMatcher(string.Empty));
        var okPlan = planner.Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { exact } });
        Check.Equal(0, okPlan.Errors.Count, "恰好 100 MiB 的文件应允许：" + string.Join("；", okPlan.Errors));
        Check.Equal(0, okPlan.TooLargeFiles.Count, "恰好 100 MiB 不进入超限列表");
        var overFile = Path.Combine(root, "超出1字节.bin");
        using (var fs = new FileStream(overFile, FileMode.Create, FileAccess.Write))
        {
            fs.SetLength(UploadPlanner.DefaultMaxFileBytes + 1);
        }

        var badPlan = planner.Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { overFile } });
        Check.Equal(1, badPlan.TooLargeFiles.Count, "超出 1 字节应被拒绝");
        Check.True(badPlan.Errors.Any(e => e.Contains("104,857,600") && e.Contains("Release")), "超限提示写明字节边界与 Release 备选");
        var releasePlan = planner.Plan(new TaskRequest { Mode = UploadMode.Release, Paths = new List<string> { exact } });
        Check.Equal(0, releasePlan.Errors.Count, "Release 附件模式不受普通 Git 100 MiB 限制（单附件 2GB 上限）");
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
        Check.True(nested.IncludedPaths.Contains("fumulu/keep.txt"), "正常文件包含");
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

    private static async Task GitHubBlobStreaming()
    {
        var dir = Path.Combine(Program.TempRoot, "unit", "blob-stream");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "大文件.bin");
        var payload = new byte[300_000 + 17];
        new Random(11).NextBytes(payload);
        await File.WriteAllBytesAsync(file, payload);
        var handler = new FakeHttpHandler();
        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.Created, "{\"sha\":\"bigblobsha\"}");
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var client = new GitHubClient(http, "https://api.github.com", "https://uploads.github.com", "GithubUP.Tests/0.8.0");
        var progress = new List<long>();
        var sha = await client.CreateBlobFromFileAsync("t", "tester", "demo", file, p => progress.Add(p), CancellationToken.None);
        Check.Equal("bigblobsha", sha, "流式上传返回 blob SHA");
        var req = handler.Requests.Single();
        Check.Equal("POST", req.Method, "POST");
        Check.Equal("https://api.github.com/repos/tester/demo/git/blobs", req.Url, "blob 接口地址");
        Check.Equal("Bearer t", req.Auth, "Bearer 认证头");
        var expectedLength = 12L + 4 * ((payload.LongLength + 2) / 3) + 22;
        Check.Equal(expectedLength, req.ContentLength, "精确 Content-Length 等于 base64 JSON 的字节数");
        var body = req.Body ?? string.Empty;
        Check.True(body.StartsWith("{\"content\":\"", StringComparison.Ordinal), "JSON 前缀");
        Check.True(body.EndsWith("\",\"encoding\":\"base64\"}", StringComparison.Ordinal), "JSON 后缀");
        using (var doc = JsonDocument.Parse(body))
        {
            Check.Equal("base64", doc.RootElement.GetProperty("encoding").GetString(), "base64 编码声明");
            Check.Equal(Convert.ToBase64String(payload), doc.RootElement.GetProperty("content").GetString(), "分块 base64 拼接后与整个文件逐字节一致（非 3 倍数长度）");
        }

        Check.True(progress.Count > 10, "大文件分块多次报告进度");
        Check.Equal((long)payload.Length, progress[^1], "进度最终到达文件字节数");

        var small = Encoding.UTF8.GetBytes("你好 blob：字节数组重载");
        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.Created, "{\"sha\":\"smallsha\"}");
        var smallSha = await client.CreateBlobAsync("t", "tester", "demo", small, CancellationToken.None);
        Check.Equal("smallsha", smallSha, "字节数组重载返回 SHA");
        using (var smallDoc = JsonDocument.Parse(handler.Requests[^1].Body ?? "{}"))
        {
            Check.Equal(Convert.ToBase64String(small), smallDoc.RootElement.GetProperty("content").GetString(), "字节数组重载 base64 正确（含中文 UTF-8）");
        }
    }

    private static Task PlannerLfs()
    {
        var root = NewDir("planner-lfs");
        var small = Path.Combine(root, "小文件.bin");
        Program.WriteUtf8(small, "12345");
        var exact = Path.Combine(root, "恰好等于阈值.bin");
        Program.WriteUtf8(exact, new string('e', 10));
        var big = Path.Combine(root, "超过阈值.bin");
        Program.WriteUtf8(big, new string('b', 50));
        var huge = Path.Combine(root, "超过LFS上限.bin");
        Program.WriteUtf8(huge, new string('h', 150));

        var enabled = new UploadPlanner(new IgnoreMatcher(string.Empty), maxFileBytes: 10, maxLfsFileBytes: 100);
        var plan = enabled.Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { small, exact, big, huge } });
        Check.True(plan.LargeFilesForLfs.SequenceEqual(new[] { "chaoguoyuzhi.bin" }), "仅超过阈值且在 LFS 上限内的文件进入 LFS：" + string.Join(",", plan.LargeFilesForLfs));
        Check.True(plan.TooLargeFiles.SequenceEqual(new[] { "chaoguoLFSshangxian.bin" }), "超过 LFS 上限的文件被拒绝");
        Check.True(!plan.LargeFilesForLfs.Contains("恰好等于阈值.bin"), "恰好等于阈值不走 LFS");
        Check.True(plan.Errors.Any(e => e.Contains("超过 2GB") && e.Contains("chaoguoLFSshangxian.bin")), "超限提示写明 2GB 与文件名");
        Check.True(!plan.Errors.Any(e => e.Contains("chaoguoyuzhi.bin")), "LFS 文件本身不产生错误");

        var disabled = new UploadPlanner(new IgnoreMatcher(string.Empty), maxFileBytes: 10, maxLfsFileBytes: 0);
        var off = disabled.Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { big, huge } });
        Check.Equal(0, off.LargeFilesForLfs.Count, "关闭 LFS 时不进入 LFS 列表");
        Check.True(off.TooLargeFiles.Contains("chaoguoyuzhi.bin") && off.TooLargeFiles.Contains("chaoguoLFSshangxian.bin"), "关闭 LFS 时超过阈值即拒绝");
        Check.True(off.Errors.Any(e => e.Contains("104,857,600") && e.Contains("Git LFS") && e.Contains("Release")), "关闭 LFS 提示可开启 LFS 或改用 Release");
        return Task.CompletedTask;
    }

    private static Task PlannerReleaseNonMerged()
    {
        var root = NewDir("planner-release-nonmerge");
        var folder = Path.Combine(root, "发布包");
        Program.WriteUtf8(Path.Combine(folder, "主程序.exe"), "MZ");
        Program.WriteUtf8(Path.Combine(folder, "文档", "readme.txt"), "hi");
        Program.WriteUtf8(Path.Combine(folder, "文档", "深层", "嵌套.txt"), "deep");
        Program.WriteUtf8(Path.Combine(folder, "bin", "debug.pdb"), "ignored");
        var exe = Path.Combine(root, "独立文件.7z");
        Program.WriteUtf8(exe, "7z");
        var request = new TaskRequest { Mode = UploadMode.Release, Paths = new List<string> { folder, exe } };
        var plan = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(request);
        Check.Equal(0, plan.Errors.Count + plan.Conflicts.Count, "计划有效：" + string.Join("；", plan.Errors.Concat(plan.Conflicts)));
        Check.Equal(4, plan.Assets.Count, "文件夹内 3 个文件各自成为附件 + 1 个散文件");
        Check.True(plan.Assets.All(a => !a.IsFolder), "所有附件都不是文件夹打包资产");
        Check.True(plan.Assets.All(a => a.Files.Count == 1), "每个附件只对应一个原始文件");
        var names = plan.Assets.Select(a => a.AssetName).ToList();
        Check.True(names.Contains("fabubao__zhuchengxu.exe"), "顶层文件附件名：文件夹__文件名");
        Check.True(names.Contains("fabubao__wendang__readme.txt"), "嵌套文件附件名用 __ 表示目录层级");
        Check.True(names.Contains("fabubao__wendang__shenceng__qiantao.txt"), "多层嵌套附件名");
        Check.True(names.Contains("duliwenjian.7z"), "散文件保持原名");
        Check.True(!names.Any(n => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)), "不生成 zip 附件");
        Check.Equal(1, plan.IgnoredCount, "沿用忽略规则（bin/ 被忽略）");
        var docAsset = plan.Assets.Single(a => a.AssetName == "fabubao__wendang__readme.txt");
        Check.Equal("发布包/文档/readme.txt", docAsset.SourcePath.Replace('\\', '/').Replace(root.Replace('\\', '/') + "/", ""), "附件指向真实源文件");
        Check.Equal(2L, docAsset.Size, "单文件附件大小取原文件大小");

        // 无论选多少次、是否包含空目录，都只展开为单个原文件；没有“合并为 zip”的开关或默认行为。
        var repeatPlan = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Release, Paths = new List<string> { folder } });
        Check.Equal(3, repeatPlan.Assets.Count, "单个文件夹也只产生逐个原文件附件");
        Check.True(repeatPlan.Assets.All(a => !a.IsFolder && !a.AssetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)), "不存在任何 zip 合并资产");

        var clash = Path.Combine(root, "重名");
        Program.WriteUtf8(Path.Combine(clash, "a__b.txt"), "1");
        Program.WriteUtf8(Path.Combine(clash, "a", "b.txt"), "2");
        var clashPlan = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Release, Paths = new List<string> { clash } });
        Check.True(clashPlan.Conflicts.Any(c => c.Contains("zhongming__a__b.txt") && c.Contains("Release 附件名")), "附件名冲突被列出（不会自动打包规避）");

        var emptyOnly = Path.Combine(root, "只有空目录");
        Directory.CreateDirectory(Path.Combine(emptyOnly, "内部"));
        var emptyPlan = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Release, Paths = new List<string> { emptyOnly } });
        Check.True(emptyPlan.Errors.Any(e => e.Contains("没有可上传的文件")), "空文件夹没有可上传内容");
        return Task.CompletedTask;
    }

    private static Task PlannerGitSplit()
    {
        var root = NewDir("planner-git-split");
        var small = Path.Combine(root, "原样小文件.bin");
        Program.WriteUtf8(small, "12345");
        var lfs = Path.Combine(root, "进入LFS.bin");
        Program.WriteUtf8(lfs, new string('l', 50));
        var atLimit = Path.Combine(root, "恰好等于上限.bin");
        Program.WriteUtf8(atLimit, new string('e', 100));
        var over = Path.Combine(root, "超过单文件上限.bin");
        Program.WriteUtf8(over, new string('s', 150));
        var all = new List<string> { small, lfs, atLimit, over };
        var planner = new UploadPlanner(new IgnoreMatcher(string.Empty), maxFileBytes: 10, maxLfsFileBytes: 100, maxSplitFileBytes: 100);
        var plan = planner.Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = all });
        Check.Equal(0, plan.Errors.Count, "超过单文件上限的文件不再报错：" + string.Join("；", plan.Errors));
        Check.True(plan.LargeFilesForSplit.SequenceEqual(new[] { "chaoguodanwenjianshangxian.bin" }), "只有严格超过分卷阈值的单个文件进入分卷：" + string.Join(",", plan.LargeFilesForSplit));
        Check.True(plan.LargeFilesForLfs.SequenceEqual(new[] { "jinruLFS.bin", "qiahaodengyushangxian.bin" }), "未超过分卷阈值、超过普通 Git 上限的文件走 LFS（含恰好等于阈值）：" + string.Join(",", plan.LargeFilesForLfs));
        Check.Equal(0, plan.TooLargeFiles.Count, "没有超限拒绝项");
        var off = new UploadPlanner(new IgnoreMatcher(string.Empty), maxFileBytes: 10, maxLfsFileBytes: 0, maxSplitFileBytes: 100).Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { over, small } });
        Check.Equal(0, off.LargeFilesForSplit.Count, "关闭 Git LFS 时不做分卷（分卷无法通过普通 Git 限制）");
        Check.True(off.TooLargeFiles.SequenceEqual(new[] { "chaoguodanwenjianshangxian.bin" }), "关闭 LFS 时超限文件被拒绝");
        Check.True(off.Errors.Any(e => e.Contains("100 MiB") && e.Contains("Release")), "关闭 LFS 的报错说明限制与 Release 备选");
        return Task.CompletedTask;
    }

    private static Task PinyinNameConversion()
    {
        Check.Equal("fabushuoming.txt", UploadNameConverter.ToPinyinFileName("发布说明.txt"), "常见中文文件名转小写全拼");
        Check.Equal("fabubao__wendang__readme.txt", UploadNameConverter.ToPinyinFileName("发布包__文档__readme.txt"), "Release 附件扁平名保留 __ 并转换中文");
        Check.Equal("fabubao/wendang/shuoming.md", UploadNameConverter.ToPinyinPath("发布包\\文档\\说明.md"), "相对路径逐段转换并统一正斜杠");
        Check.Equal("MyFile_zhongwen-ceshi 2026.TXT", UploadNameConverter.ToPinyinFileName("MyFile_中文-测试 2026.TXT"), "非中文 ASCII 大小写、空格、符号与扩展名原样保留");
        Check.Equal("README.TXT", UploadNameConverter.ToPinyinFileName("README.TXT"), "纯英文文件名完全不变");
        Check.Equal("report_2026-v2.final.tar.gz", UploadNameConverter.ToPinyinFileName("report_2026-v2.final.tar.gz"), "纯 ASCII 文件名不变");
        Check.Equal("fabushuoming.txt", UploadNameConverter.ToPinyinFileName(UploadNameConverter.ToPinyinFileName("发布说明.txt")), "已转换的名称再次转换保持不变");
        Check.True(UploadNameConverter.ContainsChinese("说明.txt") && !UploadNameConverter.ContainsChinese("shuoming.txt"), "中文检测");
        Check.Equal("", UploadNameConverter.ToPinyinFileName(""), "空字符串保持为空");
        Check.True(!UploadNameConverter.ToPinyinFileName("中文.txt").Any(c => c >= 0x4E00 && c <= 0x9FFF), "转换结果不含汉字");
        return Task.CompletedTask;
    }

    private static Task PinyinCollision()
    {
        var root = NewDir("pinyin-collision");
        var folder = Path.Combine(root, "同音字");
        Program.WriteUtf8(Path.Combine(folder, "张三.txt"), "一");
        Program.WriteUtf8(Path.Combine(folder, "张伞.txt"), "二");
        var plan = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { folder } });
        Check.True(plan.Conflicts.Any(c => c.Contains("zhangsan.txt") && c.Contains("英文全拼") && c.Contains("重名")), "同音字转全拼后重名被列出冲突：" + string.Join("；", plan.Conflicts));
        Check.Equal(1, plan.Files.Count, "冲突文件只保留第一个，不悄悄覆盖");
        Check.True(plan.Files[0].RelativePath == "tongyinzi/zhangsan.txt", "保留文件夹与先加入文件的转换名");
        Check.True(!plan.IsValid, "有冲突的计划无效");

        var mixed = Path.Combine(root, "混合命名");
        Program.WriteUtf8(Path.Combine(mixed, "中文.txt"), "中文内容");
        Program.WriteUtf8(Path.Combine(mixed, "zhongwen.txt"), "英文内容");
        var mixedPlan = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { mixed } });
        Check.True(mixedPlan.Conflicts.Any(c => c.Contains("zhongwen.txt") && c.Contains("重名")), "中文名与已有英文名转换后重名同样拒绝");
        Check.Equal(1, mixedPlan.Files.Count, "只保留一个 zhongwen.txt，不覆盖");

        var fileClash = Path.Combine(root, "文件撞目录");
        Program.WriteUtf8(Path.Combine(fileClash, "紫木路"), "文件");
        Program.WriteUtf8(Path.Combine(fileClash, "子目录", "a.txt"), "内部文件");
        var fileClashPlan = new UploadPlanner(new IgnoreMatcher(string.Empty)).Plan(new TaskRequest { Mode = UploadMode.Quick, Paths = new List<string> { fileClash } });
        Check.True(fileClashPlan.Conflicts.Any(c => c.Contains("wenjianzhuangmulu/zimulu") && c.Contains("重名")), "转换后的文件与同拼音文件夹路径冲突被拒绝：" + string.Join("；", fileClashPlan.Conflicts));
        Check.True(!fileClashPlan.IsValid, "路径冲突计划无效");
        return Task.CompletedTask;
    }

    private static Task GitHubLfsClient()
    {
        return GitHubLfsClientCore();
    }

    private static async Task GitHubLfsClientCore()
    {
        var dir = Path.Combine(Program.TempRoot, "unit", "lfs");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "大对象.bin");
        var payload = Encoding.ASCII.GetBytes("lfs-object-payload-123");
        await File.WriteAllBytesAsync(file, payload);
        var handler = new FakeHttpHandler();
        var batchHits = 0;
        var putHits = 0;
        handler.Responder = (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (req.Method.Method == "POST" && path == "/tester/demo.git/info/lfs/objects/batch")
            {
                batchHits++;
                return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"transfer\":\"basic\",\"objects\":[{\"oid\":\"abc123\",\"size\":11,\"actions\":{\"upload\":{\"href\":\"https://lfs.example.test/up/abc123\",\"header\":{\"Authorization\":\"RemoteAuth lfs-token\",\"Content-Type\":\"application/octet-stream\",\"X-Extra\":\"yes\"}}}},{\"oid\":\"def456\",\"size\":22}]}");
            }

            if (req.Method.Method == "PUT" && req.RequestUri.Host == "lfs.example.test") { putHits++; return new HttpResponseMessage(HttpStatusCode.OK); }
            return FakeHttpHandler.Json(HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}");
        };
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var client = new GitHubClient(http, "https://api.github.com", "https://uploads.github.com", "GithubUP.Tests/0.8.0", "https://github.com");
        var token = "ghp_LfsUnitToken1234567890abcdefghij";
        var batch = await client.LfsBatchUploadAsync(token, "tester", "demo", new[] { new LfsObjectSpec { Oid = "abc123", Size = 11 }, new LfsObjectSpec { Oid = "def456", Size = 22 } }, CancellationToken.None);
        Check.Equal("basic", batch.Transfer, "解析 transfer");
        Check.Equal(2, batch.Objects.Count, "解析全部对象");
        var batchReq = handler.Requests[0];
        Check.Equal("POST", batchReq.Method, "batch 使用 POST");
        Check.Equal("https://github.com/tester/demo.git/info/lfs/objects/batch", batchReq.Url, "LFS batch 地址");
        Check.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + token)), batchReq.Auth, "LFS Basic 认证");
        using (var body = JsonDocument.Parse(batchReq.Body ?? "{}"))
        {
            Check.Equal("upload", body.RootElement.GetProperty("operation").GetString(), "operation=upload");
            Check.Equal("sha256", body.RootElement.GetProperty("hash_algo").GetString(), "hash_algo=sha256");
            Check.Equal("basic", body.RootElement.GetProperty("transfers")[0].GetString(), "transfers=[basic]");
            Check.Equal("abc123", body.RootElement.GetProperty("objects")[0].GetProperty("oid").GetString(), "第一个对象 oid");
            Check.Equal(22L, body.RootElement.GetProperty("objects")[1].GetProperty("size").GetInt64(), "第二个对象 size");
        }

        var action = batch.Objects[0].Actions!.Upload!;
        Check.Equal("https://lfs.example.test/up/abc123", action.Href, "解析上传地址");
        var progress = new List<long>();
        await client.LfsUploadObjectAsync(action, file, p => progress.Add(p), CancellationToken.None);
        var putReq = handler.Requests[1];
        Check.Equal("PUT", putReq.Method, "LFS 上传使用 PUT");
        Check.Equal("https://lfs.example.test/up/abc123", putReq.Url, "上传到 batch 返回的地址");
        Check.Equal("RemoteAuth lfs-token", putReq.Auth, "合并 LFS 动作返回的 Authorization 头");
        Check.Equal((long)payload.Length, putReq.ContentLength, "LFS 对象 Content-Length 等于文件大小");
        Check.Equal(Encoding.ASCII.GetString(payload), putReq.Body ?? string.Empty, "LFS 对象内容一致");
        Check.True(progress.Count >= 1 && progress[^1] == payload.Length, "LFS 上传报告进度到末尾");
        Check.Equal(2, handler.Requests.Count, "两次请求：batch 与对象上传");

        // 缺少 Authorization 头时拒绝上传，不发任何 PUT。
        var before = handler.Requests.Count;
        var noAuthAction = new LfsUploadAction { Href = "https://lfs.example.test/up/noauth", Header = new Dictionary<string, string> { ["Content-Type"] = "application/octet-stream" } };
        await Check.ThrowsAsync(() => client.LfsUploadObjectAsync(noAuthAction, file, null, CancellationToken.None), "lfs_failed", "缺少 Authorization 头的上传动作被拒绝");
        Check.Equal(before, handler.Requests.Count, "缺少认证头时没有发出请求");
        var badScheme = new LfsUploadAction { Href = "http://insecure.example.test/up/x", Header = new Dictionary<string, string> { ["Authorization"] = "RemoteAuth x" } };
        await Check.ThrowsAsync(() => client.LfsUploadObjectAsync(badScheme, file, null, CancellationToken.None), "lfs_failed", "非 HTTPS 上传地址被拒绝");
        Check.Equal(before, handler.Requests.Count, "拒绝不安全地址时没有发出请求");

        // 403/401 映射为 lfs_permission（额度或权限），422 映射为 lfs_failed。
        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.Forbidden, "{\"message\":\"Insufficient LFS quota\"}");
        var denied = await Check.ThrowsAsync(() => client.LfsBatchUploadAsync(token, "tester", "demo", new[] { new LfsObjectSpec { Oid = "x", Size = 1 } }, CancellationToken.None), "lfs_permission", "403 映射为 lfs_permission");
        Check.Contains("配额", denied.Message, "权限错误提示提到 LFS 配额");
        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.Unauthorized, "{\"message\":\"Bad credentials\"}");
        await Check.ThrowsAsync(() => client.LfsBatchUploadAsync(token, "tester", "demo", new[] { new LfsObjectSpec { Oid = "x", Size = 1 } }, CancellationToken.None), "lfs_permission", "401 映射为 lfs_permission");
        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.UnprocessableEntity, "{\"message\":\"bad oid\"}");
        await Check.ThrowsAsync(() => client.LfsBatchUploadAsync(token, "tester", "demo", new[] { new LfsObjectSpec { Oid = "x", Size = 1 } }, CancellationToken.None), "lfs_failed", "422 映射为 lfs_failed");

        // 对象的 error 字段被反序列化，交由上层报错。
        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.OK, "{\"transfer\":\"basic\",\"objects\":[{\"oid\":\"q\",\"size\":9,\"error\":{\"code\":404,\"message\":\"object missing\"}}]}");
        var withError = await client.LfsBatchUploadAsync(token, "tester", "demo", new[] { new LfsObjectSpec { Oid = "q", Size = 9 } }, CancellationToken.None);
        Check.True(withError.Objects.Single().Error is { Code: 404, Message: "object missing" }, "解析对象级 error");
        Check.True(withError.Objects.Single().Actions is null, "对象级 error 时没有上传动作");
        Check.Equal(1, batchHits, "首次 batch 命中一次");
        Check.Equal(1, putHits, "首次对象上传命中一次");
    }

    private static async Task SplitArchiveStoreOnly()
    {
        Check.Equal(2000L * 1024 * 1024, SplitArchiveService.ParseVolumeBytes("2000m"), "2000m = 2000 × 1024 × 1024 字节");
        Check.Equal(150L * 1024, SplitArchiveService.ParseVolumeBytes("150k"), "k 后缀按 1024");
        var root = NewDir("split-store-only");
        var sourceDir = Path.Combine(root, "源");
        Directory.CreateDirectory(sourceDir);
        var payload = new byte[400_000 + 123];
        new Random(21).NextBytes(payload);
        var source = Path.Combine(sourceDir, "演示 文件.bin");
        await File.WriteAllBytesAsync(source, payload);
        var outDir = Path.Combine(root, "分卷输出");
        var progress = new List<long>();
        var result = await SplitArchiveService.SplitAsync(source, outDir, "演示 文件.bin", "150k", null, null, p => progress.Add(p), CancellationToken.None);
        var expectedVolumes = (int)Math.Ceiling(payload.Length / (150.0 * 1024));
        Check.Equal(expectedVolumes, result.Volumes.Count, "按每卷 150KiB 分卷得到的卷数");
        Check.True(result.Volumes.Count >= 3, "大文件被拆成多卷");
        Check.Equal(payload.LongLength, result.SourceSize, "记录原始大小");
        for (var i = 0; i < result.Volumes.Count; i++)
        {
            var volume = result.Volumes[i];
            Check.Equal($"演示 文件.bin.7z.{i + 1:D3}", volume.AssetName, "分卷连续命名为 .7z.001、.7z.002…");
            Check.Equal(volume.AssetName, Path.GetFileName(volume.FilePath), "分卷文件名与附件名一致");
            Check.True(volume.Size > 0 && volume.Size <= 150L * 1024, "每卷不超过设定上限：" + volume.Size);
            Check.Equal(new FileInfo(volume.FilePath).Length, volume.Size, "分卷大小与磁盘文件一致");
        }

        Check.True(progress.Count >= 1 && progress[^1] == payload.Length, "分卷进度最终到达原始文件大小");
        var listing = await Program.RunSevenZipAsync(root, "l", "-slt", result.Volumes[0].FilePath);
        Check.Equal(0, listing.ExitCode, "7z l 可读取分卷：" + listing.StdErr);
        Check.Contains("Method = Copy", listing.StdOut, "分卷使用仅存储（Copy）方式，没有压缩算法改写数据");
        Check.Contains($"Packed Size = {payload.Length}", listing.StdOut, "打包大小与原始大小一致（仅存储）");

        var extractDir = Path.Combine(root, "解压还原");
        Directory.CreateDirectory(extractDir);
        var extract = await Program.RunSevenZipAsync(extractDir, "x", "-y", "-bso0", "-bsp0", "-o" + extractDir, result.Volumes[0].FilePath);
        Check.Equal(0, extract.ExitCode, "7z 可从第一卷解压还原：" + extract.StdErr);
        var restored = Path.Combine(extractDir, "演示 文件.bin");
        Check.True(File.Exists(restored), "解压得到原始文件名：" + restored);
        Check.True((await File.ReadAllBytesAsync(restored)).SequenceEqual(payload), "解压还原内容逐字节一致");
    }

    private static async Task GitHubDownloadClient()
    {
        var payload = new byte[100_000 + 7];
        new Random(31).NextBytes(payload);
        var lfsPayload = new byte[50_000 + 3];
        new Random(37).NextBytes(lfsPayload);
        var handler = new FakeHttpHandler();
        var rawAccept = false;
        var downloadOperation = false;
        handler.Responder = (req, body) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (req.Method.Method == "GET" && path == "/repos/tester/demo/git/blobs/blobsha123")
            {
                rawAccept = req.Headers.Accept.Any(a => string.Equals(a.MediaType, "application/vnd.github.raw+json", StringComparison.Ordinal));
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
            }

            if (req.Method.Method == "POST" && path == "/tester/demo.git/info/lfs/objects/batch")
            {
                using var doc = JsonDocument.Parse(body ?? "{}");
                downloadOperation = doc.RootElement.GetProperty("operation").GetString() == "download";
                return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"transfer\":\"basic\",\"objects\":[{\"oid\":\"oid123\",\"size\":50003,\"actions\":{\"download\":{\"href\":\"https://lfs.example.test/dl/oid123\",\"header\":{\"Authorization\":\"RemoteAuth dl-token\"}}}}]}");
            }

            if (req.Method.Method == "GET" && req.RequestUri.Host == "lfs.example.test")
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(lfsPayload) };
            }

            return FakeHttpHandler.Json(HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}");
        };
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var client = new GitHubClient(http, "https://api.github.com", "https://uploads.github.com", "GithubUP.Tests/0.8.0", "https://github.com");

        using var blobOut = new MemoryStream();
        var blobProgress = new List<long>();
        await client.DownloadBlobToFileAsync("tok", "tester", "demo", "blobsha123", blobOut, p => blobProgress.Add(p), CancellationToken.None);
        Check.True(rawAccept, "请求 Accept 为 application/vnd.github.raw+json");
        Check.Equal("Bearer tok", handler.Requests[0].Auth, "下载 blob 使用 Bearer 认证");
        Check.Equal("GET", handler.Requests[0].Method, "下载 blob 使用 GET");
        Check.True(blobOut.ToArray().SequenceEqual(payload), "下载的 blob 内容逐字节一致");
        Check.True(blobProgress.Count >= 1 && blobProgress[^1] == payload.Length, "blob 下载进度到达文件末尾");

        var batch = await client.LfsBatchDownloadAsync("tok", "tester", "demo", new[] { new LfsObjectSpec { Oid = "oid123", Size = lfsPayload.Length } }, CancellationToken.None);
        Check.True(downloadOperation, "LFS batch 请求 operation=download");
        var action = batch.Objects.Single().Actions!.Download!;
        Check.Equal("https://lfs.example.test/dl/oid123", action.Href, "解析下载动作地址");
        using var lfsOut = new MemoryStream();
        var lfsProgress = new List<long>();
        await client.LfsDownloadObjectAsync(action, lfsOut, p => lfsProgress.Add(p), CancellationToken.None);
        Check.True(lfsOut.ToArray().SequenceEqual(lfsPayload), "LFS 下载对象内容逐字节一致");
        Check.True(lfsProgress.Count >= 1 && lfsProgress[^1] == lfsPayload.Length, "LFS 下载进度到达对象末尾");
        var lfsReq = handler.Requests[^1];
        Check.Equal("GET", lfsReq.Method, "LFS 下载使用 GET");
        Check.Equal("RemoteAuth dl-token", lfsReq.Auth, "合并下载动作返回的 Authorization 头");

        var before = handler.Requests.Count;
        var noAuth = new LfsUploadAction { Href = "https://lfs.example.test/dl/noauth", Header = new Dictionary<string, string>() };
        await Check.ThrowsAsync(() => client.LfsDownloadObjectAsync(noAuth, lfsOut, null, CancellationToken.None), "lfs_failed", "缺少 Authorization 头的下载动作被拒绝");
        var badScheme = new LfsUploadAction { Href = "http://insecure.example.test/dl/x", Header = new Dictionary<string, string> { ["Authorization"] = "RemoteAuth x" } };
        await Check.ThrowsAsync(() => client.LfsDownloadObjectAsync(badScheme, lfsOut, null, CancellationToken.None), "lfs_failed", "非 HTTPS 下载地址被拒绝");
        Check.Equal(before, handler.Requests.Count, "被拒绝的下载动作没有发出请求");

        handler.Responder = (_, _) => FakeHttpHandler.Json(HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}");
        await Check.ThrowsAsync(() => client.DownloadBlobToFileAsync("tok", "tester", "demo", "missing", new MemoryStream(), null, CancellationToken.None), "not_found", "blob 404 映射为 not_found");
    }
}
