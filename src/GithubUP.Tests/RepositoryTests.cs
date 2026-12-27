using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GithubUP.Core;

namespace GithubUP.Tests;

internal static class RepositoryTests
{
    public static void Register(Action<string, Func<Task>> add)
    {
        add("仓库访问：分支/目录树/中文与二进制及超大文件只读规则", RepositoryBrowse);
        add("仓库编辑：新建/更新(SHA 保护)/删除都生成提交，路径与大小上限校验", RepositoryEdit);
        add("仓库上传：本地文件与文件夹一次提交、空目录标记、覆盖、敏感拒绝与分支冲突", RepositoryUpload);
        add("仓库上传（Git LFS）：超过阈值走 LFS 对象与指针、.gitattributes 追加与去重、关闭 LFS 拒绝", RepositoryUploadLfs);
        add("仓库上传分卷：仅单个超大文件转 .7z 分卷走 LFS，其余原文件逐个保留格式，可解压还原", RepositoryUploadSplit);
        add("仓库下载：单文件原样保存、Git LFS 对象还原、文件夹递归落盘不打包、覆盖保留与路径安全", RepositoryDownload);
        add("仓库管理：修改仓库设置与删除仓库，权限错误透传", RepoAdminSettings);
        add("仓库列表：获取当前账号可访问仓库（公开/私人/内部/派生/归档/组织）与 /user/repos 查询参数", AccountRepositoriesList);
        add("分支管理：创建、删除与默认分支保护", BranchAdmin);
        add("Release 管理：列出、创建、修改、删除附件与 Release", ReleaseAdmin);
        add("GitHub API（假 HTTP）：仓库/分支/Release 管理的请求与 409 冲突", AdminHttpClient);
        add("回环 /v1/ops：仓库、文件、分支、Release 操作与 confirm 保护", LoopbackOps);
    }

    private static (FakeRepositoryApi Api, RepositoryService Repo, GitHubAdminService Admin, AccountService Accounts, SettingsService Settings) Setup(string name, FakeRepositoryApi? api = null)
    {
        var root = Path.Combine(Program.TempRoot, "repo-tests", name);
        Program.DeleteDirHard(root);
        var data = Path.Combine(root, "data");
        Directory.CreateDirectory(data);
        Environment.SetEnvironmentVariable("GITHUBUP_DATA_DIR", data);
        var accounts = new AccountService(Path.Combine(root, "accounts.bin"));
        accounts.Add("测试账号", "ghp_RepoTestToken1234567890abcdefghij", "tester");
        var settings = new SettingsService(Path.Combine(root, "settings.json"));
        var s = settings.Current;
        s.WorkDir = Path.Combine(data, "work");
        settings.Save(s);
        api ??= new FakeRepositoryApi();
        var repo = new RepositoryService(accounts, settings, _ => api);
        var admin = new GitHubAdminService(accounts, settings, _ => api);
        return (api, repo, admin, accounts, settings);
    }

    private static async Task RepositoryBrowse()
    {
        var (api, repo, _, _, _) = Setup("browse");
        api.AddRepo("tester", "demo", isPrivate: true);
        api.AddFile("tester", "demo", "main", "README.md", "# 根说明");
        api.AddFile("tester", "demo", "main", "docs/说明.md", "你好，世界");
        api.AddFile("tester", "demo", "main", "docs/sub/a.txt", "a");
        api.AddFile("tester", "demo", "main", "assets/图片.png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x00, 0x01, 0x02 });
        api.AddFile("tester", "demo", "main", "big.bin", new byte[1_000_001]);
        api.AddBranch("tester", "demo", "dev", "main");
        api.AddFile("tester", "demo", "dev", "docs/说明.md", "开发分支里的内容");

        var session = await repo.OpenAsync(null, "tester", "demo", null);
        Check.Equal("main", session.Branch, "省略分支用默认分支");
        Check.True(session.Repo.Private, "私人仓库标记");
        Check.Equal(2, session.Branches.Count, "两个分支");
        var rootEntries = RepositoryTree.ListDirectory(session.Files, "");
        Check.True(rootEntries[0].IsDirectory && rootEntries[1].IsDirectory, "文件夹排在前面");
        Check.Equal("assets", rootEntries[0].Name, "按名称排序的目录 assets");
        Check.True(rootEntries.Any(e => !e.IsDirectory && e.Name == "README.md"), "根文件出现在目录列表");
        var docs = RepositoryTree.ListDirectory(session.Files, "docs");
        Check.True(docs.Any(e => e.IsDirectory && e.Name == "sub" && e.Path == "docs/sub"), "子目录");
        var md = docs.Single(e => !e.IsDirectory && e.Name == "说明.md");
        Check.Equal(TaskManager.FormatBytes(Encoding.UTF8.GetByteCount("你好，世界")), md.SizeText, "文件大小显示");
        Check.Equal("docs", RepositoryTree.ParentPath("docs/sub"), "父目录");
        Check.Equal("", RepositoryTree.ParentPath("docs"), "根目录的父目录为空");
        Check.Equal("docs/新.md", RepositoryTree.Combine("docs", "新.md"), "拼接目录");

        var file = await repo.ReadFileAsync(session, "docs/说明.md");
        Check.True(file.Editable, "UTF-8 文本可编辑");
        Check.Equal("你好，世界", file.Text, "中文内容正确解码");
        Check.True(file.Sha.Length > 10 && file.HtmlUrl!.Contains("/blob/main/docs/"), "返回 SHA 与网页链接");

        var binary = await repo.ReadFileAsync(session, "assets/图片.png");
        Check.True(binary.IsBinary && !binary.Editable, "含 NUL 的二进制文件只读");
        Check.True(binary.ReadOnlyReason!.Contains("二进制"), "说明只读原因");
        Check.Equal(string.Empty, binary.Text, "二进制不返回文本");
        var big = await repo.ReadFileAsync(session, "big.bin");
        Check.True(big.IsTooLarge && !big.Editable, "超过 1MB 的文件只读");
        Check.True(big.ReadOnlyReason!.Contains("1 MB"), "说明大小上限");

        var devSession = await repo.OpenAsync(null, "tester", "demo", "dev");
        Check.Equal("dev", devSession.Branch, "指定分支");
        Check.Equal("开发分支里的内容", (await repo.ReadFileAsync(devSession, "docs/说明.md")).Text, "按分支读取不同内容");
        await Check.ThrowsAsync(() => repo.OpenAsync(null, "tester", "demo", "no-such-branch"), "branch_not_found", "分支不存在");
        await Check.ThrowsAsync(() => repo.OpenAsync(null, "tester", "missing", null), "repo_not_found", "仓库不存在");
        await Check.ThrowsAsync(() => repo.OpenAsync(null, "bad owner", "demo", null), "invalid_args", "非法所有者");
        await Check.ThrowsAsync(() => repo.ReadFileAsync(session, "docs/没有.md"), "not_found", "文件不存在");
    }

    private static async Task RepositoryEdit()
    {
        var (api, repo, _, _, settings) = Setup("edit");
        api.AddRepo("tester", "demo");
        api.AddFile("tester", "demo", "main", "docs/readme.md", "旧内容");
        var session = await repo.OpenAsync(null, "tester", "demo", null);
        var old = await repo.ReadFileAsync(session, "docs/readme.md");

        var created = await repo.SaveFileAsync(session, "notes/新建 文件.md", "# 新文件\n中文内容", null, "添加新文件");
        Check.Equal("created", created.Action, "新建动作");
        Check.True(created.CommitSha.Length > 5 && created.CommitHtmlUrl!.Contains("/commit/"), "返回提交编号与链接");
        var last = api.Commits[^1];
        Check.Equal("添加新文件", last.Message, "自定义提交说明");
        Check.Equal("ManYi（LuLu）", last.AuthorName, "使用应用内提交作者名");
        Check.Equal("womanyi2023@outlook.com", last.AuthorEmail, "使用应用内提交邮箱");
        Check.Equal("main", last.Branch, "提交到当前分支");
        var newFile = await repo.ReadFileAsync(session, "notes/新建 文件.md");
        Check.Equal("# 新文件\n中文内容", newFile.Text, "新文件内容可读回");
        Check.Equal(created.ContentSha, newFile.Sha, "返回的 blob SHA 与仓库一致");

        await Check.ThrowsAsync(() => repo.SaveFileAsync(session, "notes/新建 文件.md", "覆盖", null, "不该成功"), "conflict", "不带 SHA 覆盖已有文件被拒绝");
        await Check.ThrowsAsync(() => repo.SaveFileAsync(session, "notes/新建 文件.md", "覆盖", "wrong-sha", "不该成功"), "conflict", "SHA 不匹配被拒绝");
        var updated = await repo.SaveFileAsync(session, "notes/新建 文件.md", "更新后的内容", newFile.Sha, "更新内容");
        Check.Equal("updated", updated.Action, "更新动作");
        Check.Equal("更新内容", api.Commits[^1].Message, "更新提交说明");
        Check.Equal("更新后的内容", (await repo.ReadFileAsync(session, "notes/新建 文件.md")).Text, "更新后内容一致");

        var current = await repo.ReadFileAsync(session, "notes/新建 文件.md");
        await Check.ThrowsAsync(() => repo.DeleteFileAsync(session, "notes/新建 文件.md", "wrong-sha", "删除"), "conflict", "删除时 SHA 不匹配被拒绝");
        var deleted = await repo.DeleteFileAsync(session, "notes/新建 文件.md", current.Sha, "删除新文件");
        Check.Equal("deleted", deleted.Action, "删除动作");
        Check.Equal("deleted", api.Commits[^1].Action, "记录删除提交");
        await Check.ThrowsAsync(() => repo.ReadFileAsync(session, "notes/新建 文件.md"), "not_found", "删除后文件不存在");

        var before = api.Commits.Count;
        await Check.ThrowsAsync(() => repo.SaveFileAsync(session, "too-big.txt", new string('a', 1_000_001), null, "太大"), "validation", "超过 1MB 的文本不能保存");
        Check.Equal(before, api.Commits.Count, "超限内容没有触发 API 提交");
        var cleared = await repo.SaveFileAsync(session, "docs/readme.md", "", old.Sha, "");
        Check.Equal("updated", cleared.Action, "空内容更新成功");
        Check.Equal("Update docs/readme.md via GithubUP", api.Commits[^1].Message, "默认更新说明");
        Check.Equal("", (await repo.ReadFileAsync(session, "docs/readme.md")).Text, "空内容文件可保存");

        Check.Equal("docs/指南/a.md", RepositoryService.NormalizeRepoPath("docs\\指南\\a.md"), "反斜杠规范为正斜杠");
        foreach (var bad in new[] { "", "  ", "/abs", "dir/", "a//b", "a/../b", "./a", ".git/config", ".GIT/hooks/x", "dir./x", "bad<.txt", "a:b" })
        {
            var invalidPath = bad;
            await Check.ThrowsAsync(() => { RepositoryService.NormalizeRepoPath(invalidPath); return Task.CompletedTask; }, "invalid_path", "非法路径应被拒绝：" + bad);
        }
    }

    private static async Task RepoAdminSettings()
    {
        var (api, repo, admin, _, _) = Setup("admin-repo");
        api.AddRepo("tester", "demo", isPrivate: false);
        var updated = await admin.UpdateRepoSettingsAsync(null, "tester", "demo", "新的描述", true, "https://example.com/demo", true);
        Check.Equal("新的描述", updated.Description, "描述已修改");
        Check.True(updated.Private, "可见性已改为私人");
        Check.Equal("https://example.com/demo", updated.Homepage, "主页已修改");
        Check.True(updated.Archived, "可归档仓库");
        var partial = await admin.UpdateRepoSettingsAsync(null, "tester", "demo", null, null, null, false);
        Check.Equal("新的描述", partial.Description, "未提供的字段保持不变");
        Check.True(!partial.Archived && partial.Private, "取消归档不影响私人可见性");
        await Check.ThrowsAsync(() => admin.UpdateRepoSettingsAsync(null, "tester", "demo", null, null, null, null), "invalid_args", "没有任何修改字段时报错");

        api.FailUpdateWithPermission = true;
        var denied = await Check.ThrowsAsync(() => admin.UpdateRepoSettingsAsync(null, "tester", "demo", "x", false, null, null), "permission", "无权限修改仓库设置");
        Check.Contains("Administration", denied.Message, "权限提示写明 Administration");
        api.FailUpdateWithPermission = false;
        api.FailDeleteWithPermission = true;
        var deniedDelete = await Check.ThrowsAsync(() => admin.DeleteRepoAsync(null, "tester", "demo"), "permission", "无权限删除仓库");
        Check.Contains("Administration", deniedDelete.Message, "删除权限提示");
        api.FailDeleteWithPermission = false;

        Check.True(await admin.DeleteRepoAsync(null, "tester", "demo"), "删除仓库返回成功");
        await Check.ThrowsAsync(() => repo.OpenAsync(null, "tester", "demo", null), "repo_not_found", "删除后无法再访问仓库");
        await Check.ThrowsAsync(() => admin.DeleteRepoAsync(null, "tester", "不存在"), null, "删除不存在的仓库报错");
    }

    private static async Task AccountRepositoriesList()
    {
        var (api, _, admin, _, _) = Setup("account-repos");
        api.AddRepo("tester", "pub-repo");
        var priv = api.AddRepo("tester", "secret-repo", isPrivate: true);
        priv.Fork = true;
        priv.Archived = true;
        priv.DefaultBranch = "dev";
        var org = api.AddRepo("acme", "org-repo", isPrivate: true);
        org.Owner = new GitHubOwner { Login = "acme", Type = "Organization" };
        org.Visibility = "internal";
        var fakeList = await admin.ListAccountRepositoriesAsync(null);
        Check.Equal(3, fakeList.Count, "服务返回当前账号可访问的全部仓库");
        Check.True(api.Calls.Contains("ListRepositories"), "调用了列表接口");
        Check.True(fakeList.Any(r => r.FullName == "tester/secret-repo" && r.Private && r.Fork && r.Archived && r.DefaultBranch == "dev"), "私人/派生/归档等类型标记保留");
        Check.True(fakeList.Any(r => r.FullName == "acme/org-repo" && r.Visibility == "internal" && r.Owner?.Type == "Organization"), "组织仓库与内部可见性解析");

        var handler = new FakeHttpHandler();
        handler.Responder = (req, _) =>
        {
            if (req.Method.Method == "GET" && req.RequestUri!.AbsolutePath == "/user/repos")
            {
                return FakeHttpHandler.Json(HttpStatusCode.OK, "[{\"id\":1,\"name\":\"pub\",\"full_name\":\"tester/pub\",\"private\":false,\"fork\":false,\"archived\":false,\"visibility\":\"public\",\"default_branch\":\"main\",\"owner\":{\"login\":\"tester\",\"type\":\"User\"}},{\"id\":2,\"name\":\"secret\",\"full_name\":\"tester/secret\",\"private\":true,\"fork\":true,\"archived\":true,\"visibility\":\"private\",\"default_branch\":\"dev\",\"owner\":{\"login\":\"tester\",\"type\":\"User\"}},{\"id\":3,\"name\":\"inner\",\"full_name\":\"acme/inner\",\"private\":true,\"fork\":false,\"archived\":false,\"visibility\":\"internal\",\"default_branch\":\"main\",\"owner\":{\"login\":\"acme\",\"type\":\"Organization\"}}]");
            }

            return FakeHttpHandler.Json(HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}");
        };
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var client = new GitHubClient(http, "https://api.github.com", "https://uploads.github.com", "GithubUP.Tests/0.7.0");
        var list = await client.ListRepositoriesAsync("tok", CancellationToken.None);
        Check.Equal(3, list.Count, "HTTP 列表返回 3 个仓库");
        Check.True(list[0].FullName == "tester/pub" && !list[0].Private && list[0].Visibility == "public", "公开仓库");
        Check.True(list[1].Private && list[1].Fork && list[1].Archived && list[1].Visibility == "private" && list[1].DefaultBranch == "dev", "私人/派生/归档/默认分支字段");
        Check.True(list[2].Visibility == "internal" && list[2].Owner?.Type == "Organization", "内部可见性与组织所有者字段");
        var req = handler.Requests.Single();
        Check.Equal("Bearer tok", req.Auth, "列表请求使用账号令牌");
        Check.Contains("/user/repos?", req.Url, "调用 /user/repos");
        Check.Contains("per_page=100", req.Url, "每页 100");
        Check.Contains("sort=updated", req.Url, "按最近更新排序");
        Check.Contains("affiliation=owner,collaborator,organization_member", req.Url, "包含自己的、协作者与组织成员仓库");
        Check.Contains("visibility=all", req.Url, "包含公开、私人等全部可见性");
    }

    private static async Task RepositoryUpload()
    {
        var (api, repo, _, _, settings) = Setup("upload-files");
        var local = Path.Combine(Path.GetDirectoryName(AppPaths.DataDir)!, "本地资料");
        Program.DeleteDirHard(local);
        Directory.CreateDirectory(local);
        Program.WriteUtf8(Path.Combine(local, "新文件.txt"), "新内容：中文");
        Program.WriteUtf8(Path.Combine(local, "资料夹", "子目录", "嵌套.txt"), "嵌套内容");
        Directory.CreateDirectory(Path.Combine(local, "资料夹", "空目录"));
        Program.WriteUtf8(Path.Combine(local, "资料夹", "node_modules", "x.js"), "ignored");
        Program.WriteUtf8(Path.Combine(local, "说明.md"), "新的说明内容");
        Program.WriteUtf8(Path.Combine(local, "id_rsa"), "private-key-should-not-upload-by-default");
        api.AddRepo("tester", "demo");
        api.AddFile("tester", "demo", "main", "docs/shuoming.md", "旧的说明内容");
        api.AddFile("tester", "demo", "main", "docs/keep.txt", "保留");
        var session = await repo.OpenAsync(null, "tester", "demo", null);
        Check.True(!string.IsNullOrEmpty(session.HeadCommitSha) && !string.IsNullOrEmpty(session.TreeSha), "会话带有分支头提交与目录树 SHA");

        var preview = repo.PreviewUpload(session, "docs", new List<string> { Path.Combine(local, "新文件.txt"), Path.Combine(local, "资料夹"), Path.Combine(local, "说明.md") });
        Check.Equal("docs", preview.TargetDirectory, "目标目录");
        Check.Equal(0, preview.Plan.Errors.Count + preview.Plan.Conflicts.Count, "上传计划有效");
        Check.Equal(3, preview.Plan.Files.Count, "三个文件（嵌套文件夹保留结构）");
        Check.Equal(1, preview.Plan.IgnoredCount, "node_modules 被忽略");
        Check.True(preview.TargetPaths.Contains("docs/xinwenjian.txt"), "散文件中文名转全拼后进入目标目录");
        Check.True(preview.TargetPaths.Contains("docs/ziliaojia/zimulu/qiantao.txt"), "中文文件夹与嵌套路径逐段转全拼后保留结构");
        Check.True(preview.TargetPaths.Contains("docs/ziliaojia/kongmulu/.gitkeep"), "空目录转全拼后生成 .gitkeep");
        Check.True(preview.TargetPaths.Contains("docs/shuoming.md"), "本地 说明.md 转全拼为 shuoming.md 并匹配已有文件");
        Check.True(preview.OverwrittenPaths.SequenceEqual(new[] { "docs/shuoming.md" }), "只有转全拼后同名的已有文件会被覆盖");
        Check.True(preview.NewPaths.Contains("docs/xinwenjian.txt") && preview.NewPaths.Contains("docs/ziliaojia/zimulu/qiantao.txt"), "新文件清单（全拼远端路径）");
        Check.True(preview.Plan.HasConvertedNames && File.Exists(Path.Combine(local, "新文件.txt")) && Directory.Exists(Path.Combine(local, "资料夹", "空目录")), "转换只影响远端名称，本地中文文件/文件夹保持不变");

        var sensitivePreview = repo.PreviewUpload(session, "docs", new List<string> { Path.Combine(local, "id_rsa") });
        Check.Equal(1, sensitivePreview.Plan.SensitiveFiles.Count, "疑似密钥被标记");
        var commitsBefore = api.Commits.Count;
        await Check.ThrowsAsync(() => repo.UploadAsync(session, sensitivePreview, null, allowSensitive: false), "sensitive", "未确认时拒绝上传疑似密钥");
        Check.Equal(commitsBefore, api.Commits.Count, "拒绝时没有生成提交");

        var progress = new List<RepoUploadProgress>();
        var outcome = await repo.UploadAsync(session, preview, "仓库页上传测试", allowSensitive: false, onProgress: p => progress.Add(p));
        Check.Equal(3, outcome.UploadedPaths, "上传 3 个文件");
        Check.Equal(1, outcome.GeneratedCount, "1 个空目录标记");
        Check.True(outcome.CommitSha.StartsWith("commit:", StringComparison.Ordinal) && outcome.CommitHtmlUrl.Contains("/commit/"), "返回提交编号与链接");
        Check.Equal("仓库页上传测试", outcome.Message, "提交说明");
        Check.True(outcome.OverwrittenPaths.Contains("docs/shuoming.md"), "结果列出被覆盖文件（全拼远端名）");
        Check.Equal("upload", api.Commits[^1].Action, "一次上传只生成一个提交");
        Check.Equal("ManYi（LuLu）", api.Commits[^1].AuthorName, "上传提交使用应用内作者");
        Check.Equal("womanyi2023@outlook.com", api.Commits[^1].AuthorEmail, "上传提交作者邮箱");
        Check.True(progress.Count >= 2 && progress[^1].Percent == 100, "进度回调到达 100%");
        Check.Equal(commitsBefore + 1, api.Commits.Count, "全部文件与空目录标记合并在一个提交里");
        Check.True(api.Calls.Contains("CreateBlobFromFile"), "普通文件走流式 CreateBlobFromFile（不整文件读入内存）");

        var updated = await repo.OpenAsync(null, "tester", "demo", null);
        Check.True(updated.HeadCommitSha != session.HeadCommitSha, "分支头已前进");
        Check.Equal("新内容：中文", (await repo.ReadFileAsync(updated, "docs/xinwenjian.txt")).Text, "散文件上传内容一致");
        Check.Equal("嵌套内容", (await repo.ReadFileAsync(updated, "docs/ziliaojia/zimulu/qiantao.txt")).Text, "嵌套文件夹上传内容一致");
        var marker = await repo.ReadFileAsync(updated, "docs/ziliaojia/kongmulu/.gitkeep");
        Check.Equal(0L, marker.Size, "空目录标记是零字节文件");
        Check.Equal("新的说明内容", (await repo.ReadFileAsync(updated, "docs/shuoming.md")).Text, "转全拼后同名的远程文件被新内容覆盖");
        Check.Equal("保留", (await repo.ReadFileAsync(updated, "docs/keep.txt")).Text, "未涉及的已有文件保持不变");
        Check.True(!updated.Files.Any(f => f.Path.Contains("node_modules", StringComparison.Ordinal)), "被忽略内容没有上传");

        var preview2 = repo.PreviewUpload(updated, "", new List<string> { Path.Combine(local, "新文件.txt") });
        Check.Equal("xinwenjian.txt", preview2.TargetPaths.Single(), "上传到根目录时文件名转全拼");
        api.AddFile("tester", "demo", "main", "external.txt", "别人提交的新文件");
        await Check.ThrowsAsync(() => repo.UploadAsync(updated, preview2, "冲突测试"), "conflict", "分支在会话打开后被更新时拒绝覆盖");
        var after = await repo.OpenAsync(null, "tester", "demo", null);
        Check.True(after.Files.Any(f => f.Path == "external.txt"), "外部提交的文件仍在");
        Check.True(!after.Files.Any(f => f.Path == "xinwenjian.txt"), "冲突时没有写入本次上传的文件");
        await Check.ThrowsAsync(() => { repo.PreviewUpload(after, "../escape", new List<string> { Path.Combine(local, "新文件.txt") }); return Task.CompletedTask; }, "invalid_path", "非法目标目录被拒绝");
    }

    private static async Task RepositoryUploadLfs()
    {
        var (api, _, _, accounts, settings) = Setup("upload-lfs");
        var lfsRepo = new RepositoryService(accounts, settings, _ => api, maxInlineFileBytes: 10);
        var local = Path.Combine(Path.GetDirectoryName(AppPaths.DataDir)!, "本地LFS资料");
        Program.DeleteDirHard(local);
        Directory.CreateDirectory(local);
        var bigBytes = Enumerable.Repeat((byte)'A', 200).ToArray();
        var spaceBytes = Enumerable.Repeat((byte)'B', 100).ToArray();
        Program.WriteUtf8(Path.Combine(local, "大文件.bin"), Encoding.ASCII.GetString(bigBytes));
        Program.WriteUtf8(Path.Combine(local, "带空格 目录", "大 文件.bin"), Encoding.ASCII.GetString(spaceBytes));
        Program.WriteUtf8(Path.Combine(local, "小文件.txt"), "hi");
        api.AddRepo("tester", "demo");
        api.AddFile("tester", "demo", "main", ".gitattributes", "*.log text\n");
        api.AddFile("tester", "demo", "main", "已有.txt", "保留");
        var session = await lfsRepo.OpenAsync(null, "tester", "demo", null);
        var paths = new List<string> { Path.Combine(local, "大文件.bin"), Path.Combine(local, "带空格 目录"), Path.Combine(local, "小文件.txt") };
        var preview = lfsRepo.PreviewUpload(session, "资料", paths);
        Check.Equal(0, preview.Plan.Errors.Count + preview.Plan.Conflicts.Count, "LFS 预览计划有效：" + string.Join("；", preview.Plan.Errors.Concat(preview.Plan.Conflicts)));
        Check.True(preview.Plan.LargeFilesForLfs.SequenceEqual(new[] { "dawenjian.bin", "daikongge mulu/da wenjian.bin" }), "超过阈值的两个文件中文转全拼后进入 LFS：" + string.Join(",", preview.Plan.LargeFilesForLfs));
        Check.Equal(0, preview.Plan.TooLargeFiles.Count, "阈值内的大文件不算超限");

        var progress = new List<RepoUploadProgress>();
        var commitsBefore = api.Commits.Count;
        var outcome = await lfsRepo.UploadAsync(session, preview, "仓库页 LFS 上传测试", onProgress: p => progress.Add(p));
        Check.Equal(3, outcome.UploadedPaths, "三个文件计入上传路径");
        Check.Equal(1, api.Commits.Count - commitsBefore, "LFS 对象、指针与 .gitattributes 合并在一个提交里");
        Check.True(outcome.LfsFiles.Count == 2 && outcome.LfsFiles.Contains("资料/dawenjian.bin") && outcome.LfsFiles.Contains("资料/daikongge mulu/da wenjian.bin"), "结果列出两个转全拼后的 LFS 文件：" + string.Join(",", outcome.LfsFiles));
        var bigOid = Convert.ToHexString(SHA256.HashData(bigBytes)).ToLowerInvariant();
        var spaceOid = Convert.ToHexString(SHA256.HashData(spaceBytes)).ToLowerInvariant();
        Check.True(api.Calls.Contains("LfsBatch"), "调用了 Git LFS Batch API");
        Check.Equal(2, api.LfsObjects.Count, "两个大文件作为 LFS 对象上传");
        Check.True(api.LfsObjects.TryGetValue(bigOid, out var storedBig) && storedBig.SequenceEqual(bigBytes), "大文件 LFS 对象内容与 SHA-256 一致");
        Check.True(api.LfsObjects.TryGetValue(spaceOid, out var storedSpace) && storedSpace.SequenceEqual(spaceBytes), "带空格文件夹内大文件的 LFS 对象正确");
        Check.True(progress.Count >= 2 && Math.Abs(progress[^1].Percent - 100) < 0.001, "进度到达 100%");
        Check.Equal(3, progress[^1].CompletedFiles, "完成文件计数包含 LFS 文件");

        var updated = await lfsRepo.OpenAsync(null, "tester", "demo", null);
        var pointerBig = await lfsRepo.ReadFileAsync(updated, "资料/dawenjian.bin");
        Check.Equal($"version https://git-lfs.github.com/spec/v1\noid sha256:{bigOid}\nsize {bigBytes.Length}\n", pointerBig.Text, "大文件在仓库中是标准 LFS 指针");
        var pointerSpace = await lfsRepo.ReadFileAsync(updated, "资料/daikongge mulu/da wenjian.bin");
        Check.Equal($"version https://git-lfs.github.com/spec/v1\noid sha256:{spaceOid}\nsize {spaceBytes.Length}\n", pointerSpace.Text, "带空格路径的大文件也是 LFS 指针");
        Check.Equal("hi", (await lfsRepo.ReadFileAsync(updated, "资料/xiaowenjian.txt")).Text, "小文件中文转全拼后仍走普通 blob 且内容正确");
        Check.Equal("保留", (await lfsRepo.ReadFileAsync(updated, "已有.txt")).Text, "已有文件保持不变");
        var expectedAttributes = "*.log text\n" +
                                 "资料/dawenjian.bin filter=lfs diff=lfs merge=lfs -text\n" +
                                 "资料/daikongge[[:space:]]mulu/da[[:space:]]wenjian.bin filter=lfs diff=lfs merge=lfs -text\n";
        Check.Equal(expectedAttributes, (await lfsRepo.ReadFileAsync(updated, ".gitattributes")).Text, "保留已有规则、追加 LFS 规则并转义路径中的空格");

        // 同一个 LFS 对象再次上传：Batch 不再返回上传动作，不应重复上传对象或重复追加 .gitattributes 规则。
        var previewAgain = lfsRepo.PreviewUpload(updated, "资料", new List<string> { Path.Combine(local, "大文件.bin") });
        var outcomeAgain = await lfsRepo.UploadAsync(updated, previewAgain, "再次上传同一大文件");
        Check.True(outcomeAgain.LfsFiles.SequenceEqual(new[] { "资料/dawenjian.bin" }), "再次上传仍归入 LFS");
        Check.Equal(2, api.LfsObjects.Count, "已存在的 LFS 对象不重复上传");
        var updatedAgain = await lfsRepo.OpenAsync(null, "tester", "demo", null);
        Check.Equal(expectedAttributes, (await lfsRepo.ReadFileAsync(updatedAgain, ".gitattributes")).Text, "已存在的同一 LFS 规则不重复追加");

        // 关闭 Git LFS：预览即报超限，执行阶段也拒绝且不产生新提交。
        var s = settings.Current;
        s.UseLfsForLargeFiles = false;
        settings.Save(s);
        var disabledPreview = lfsRepo.PreviewUpload(updatedAgain, "关闭LFS", new List<string> { Path.Combine(local, "大文件.bin") });
        Check.Equal(1, disabledPreview.Plan.TooLargeFiles.Count, "关闭 LFS 时超过阈值的文件被列为超限");
        Check.True(disabledPreview.Plan.Errors.Any(e => e.Contains("Git LFS") || e.Contains("Release")), "关闭 LFS 的提示给出备选方案");
        var commitsBeforeDisabled = api.Commits.Count;
        await Check.ThrowsAsync(() => lfsRepo.UploadAsync(updatedAgain, previewAgain, "不应上传"), "too_large", "关闭 LFS 后执行阶段拒绝超阈值文件");
        Check.Equal(commitsBeforeDisabled, api.Commits.Count, "拒绝时没有生成提交");
    }

    private static async Task RepositoryDownload()
    {
        var (api, repo, _, accounts, settings) = Setup("download");
        api.AddRepo("tester", "demo");
        api.AddFile("tester", "demo", "main", "docs/说明.txt", "下载中文内容");
        var imageBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x00, 0x01, 0xFE, 0x7F };
        api.AddFile("tester", "demo", "main", "assets/图片.png", imageBytes);
        api.AddFile("tester", "demo", "main", "external/keep.txt", "保留");

        // 先用很小的阈值让 Fake API 走一遍 Git LFS 上传，准备一个真实的 LFS 指针文件。
        var lfsRepo = new RepositoryService(accounts, settings, _ => api, maxInlineFileBytes: 4);
        var sourceDir = Path.Combine(Path.GetDirectoryName(AppPaths.DataDir)!, "下载测试源");
        Program.DeleteDirHard(sourceDir);
        Directory.CreateDirectory(sourceDir);
        var bigBytes = Enumerable.Range(0, 4000).Select(i => (byte)(i * 11 % 256)).ToArray();
        var bigSource = Path.Combine(sourceDir, "大文件.bin");
        await File.WriteAllBytesAsync(bigSource, bigBytes);
        Program.WriteUtf8(Path.Combine(sourceDir, "小文件.txt"), "hi");
        var session = await repo.OpenAsync(null, "tester", "demo", null);
        var prepared = lfsRepo.PreviewUpload(session, "资料", new List<string> { bigSource, Path.Combine(sourceDir, "小文件.txt") });
        var uploaded = await lfsRepo.UploadAsync(session, prepared, "准备 LFS 文件");
        Check.True(uploaded.LfsFiles.SequenceEqual(new[] { "资料/dawenjian.bin" }), "准备阶段通过 Git LFS 上传大文件（文件名转全拼）");
        session = await repo.OpenAsync(null, "tester", "demo", null);
        Check.Equal(6, session.Files.Count, "仓库共 6 个文件（含 .gitattributes 与 LFS 指针）");

        var targetRoot = Path.Combine(Path.GetDirectoryName(AppPaths.DataDir)!, "下载目标文件夹");
        Program.DeleteDirHard(targetRoot);
        Directory.CreateDirectory(targetRoot);
        var singleDest = Path.Combine(targetRoot, "单个", "说明.txt");
        var singleProgress = new List<long>();
        var single = await repo.DownloadFileAsync(session, "docs/说明.txt", singleDest, p => singleProgress.Add(p));
        Check.Equal(1, single.Files, "单文件下载计数为 1");
        Check.Equal(0, single.LfsFiles, "普通文本不是 LFS 对象");
        Check.Equal("下载中文内容", await File.ReadAllTextAsync(singleDest, Encoding.UTF8), "单文件内容一致（自动创建父目录）");
        Check.Equal(new FileInfo(singleDest).Length, single.Bytes, "返回字节数与磁盘文件一致");
        Check.Equal(single.Bytes, singleProgress[^1], "单文件进度最终到达文件大小");
        Check.True(!Directory.EnumerateFiles(Path.GetDirectoryName(singleDest)!, "*.githubup-part-*").Any(), "下载完成后无临时残余");

        await File.WriteAllTextAsync(singleDest, "旧内容长长长长长长长长长长长长长长长长", new UTF8Encoding(false));
        var overwritten = await repo.DownloadFileAsync(session, "docs/说明.txt", singleDest);
        Check.Equal("下载中文内容", await File.ReadAllTextAsync(singleDest, Encoding.UTF8), "已有本地文件被完整覆盖为下载内容");
        Check.Equal(1, overwritten.Files, "覆盖下载成功");
        Check.True(!Directory.EnumerateFiles(Path.GetDirectoryName(singleDest)!, "*.githubup-part-*").Any(), "覆盖下载后无临时残余");

        var imageDest = Path.Combine(targetRoot, "图片.png");
        var image = await repo.DownloadFileAsync(session, "assets/图片.png", imageDest);
        Check.True((await File.ReadAllBytesAsync(imageDest)).SequenceEqual(imageBytes), "二进制文件逐字节一致");
        Check.Equal((long)imageBytes.Length, image.Bytes, "二进制文件大小一致");

        var lfsDest = Path.Combine(targetRoot, "还原的大文件.bin");
        var lfsProgress = new List<long>();
        var lfsSingle = await repo.DownloadFileAsync(session, "资料/dawenjian.bin", lfsDest, p => lfsProgress.Add(p));
        Check.Equal(1, lfsSingle.LfsFiles, "单文件下载识别并还原 Git LFS 对象");
        Check.True((await File.ReadAllBytesAsync(lfsDest)).SequenceEqual(bigBytes), "LFS 文件还原为原始内容（不是指针文本）");
        Check.Equal((long)bigBytes.Length, lfsSingle.Bytes, "LFS 返回原始对象大小");
        Check.Equal((long)bigBytes.Length, lfsProgress[^1], "LFS 下载进度最终为原始对象大小");
        Check.True(api.Calls.Contains("LfsBatchDownload") && api.Calls.Contains("LfsDownload"), "Fake API 收到 LFS 下载请求");
        Check.Equal($"version https://git-lfs.github.com/spec/v1\noid sha256:{Convert.ToHexString(SHA256.HashData(bigBytes)).ToLowerInvariant()}\nsize {bigBytes.Length}\n", (await repo.ReadFileAsync(session, "资料/dawenjian.bin")).Text, "仓库中仍是标准 LFS 指针（下载不修改远端）");

        // 文件夹：递归落盘为真实文件夹，不生成 zip / 7z。
        var folderDest = Path.Combine(targetRoot, "下载的资料");
        var folderProgress = new List<RepoDownloadProgress>();
        var folder = await repo.DownloadFolderAsync(session, "资料", folderDest, p => folderProgress.Add(p));
        Check.Equal(2, folder.Files, "文件夹内 2 个文件全部下载");
        Check.Equal(1, folder.LfsFiles, "文件夹下载还原 1 个 LFS 文件");
        Check.Equal(Path.GetFullPath(folderDest), folder.DestinationPath, "返回目标文件夹路径");
        Check.True((await File.ReadAllBytesAsync(Path.Combine(folderDest, "dawenjian.bin"))).SequenceEqual(bigBytes), "文件夹内 LFS 大文件内容逐字节一致");
        Check.Equal("hi", await File.ReadAllTextAsync(Path.Combine(folderDest, "xiaowenjian.txt"), Encoding.UTF8), "文件夹内普通文件保留内容");
        var folderFiles = Directory.GetFiles(folderDest, "*", SearchOption.AllDirectories);
        Check.True(folderFiles.Length == 2 && folderFiles.All(f => !f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)), "文件夹直接下载为目录，不压缩打包");
        Check.True(folderProgress.Count >= 2 && folderProgress[^1].CompletedFiles == 2 && folderProgress[^1].TotalFiles == 2 && Math.Abs(folderProgress[^1].Percent - 100) < 0.001, "文件夹进度到达 100%");
        Check.True(!Directory.EnumerateFiles(folderDest, "*.githubup-part-*", SearchOption.AllDirectories).Any(), "文件夹下载无临时残余");

        // 再次下载到同一文件夹：同名文件被覆盖还原，额外文件保留，不删除整个目录。
        await File.WriteAllTextAsync(Path.Combine(folderDest, "xiaowenjian.txt"), "本地改动", new UTF8Encoding(false));
        await File.WriteAllTextAsync(Path.Combine(folderDest, "额外.txt"), "保留我", new UTF8Encoding(false));
        var folderAgain = await repo.DownloadFolderAsync(session, "资料", folderDest);
        Check.Equal(2, folderAgain.Files, "再次下载成功");
        Check.Equal("hi", await File.ReadAllTextAsync(Path.Combine(folderDest, "xiaowenjian.txt"), Encoding.UTF8), "同名本地文件被覆盖为远端内容");
        Check.Equal("保留我", await File.ReadAllTextAsync(Path.Combine(folderDest, "额外.txt"), Encoding.UTF8), "目标文件夹内与仓库无关的已有文件保留");

        // 根目录下载：保留整个目录层级。
        var allDest = Path.Combine(targetRoot, "整个仓库");
        var all = await repo.DownloadFolderAsync(session, "", allDest);
        Check.Equal(session.Files.Count, all.Files, "根目录下载包含全部文件");
        Check.Equal(1, all.LfsFiles, "根目录下载同样还原 LFS 文件");
        Check.Equal("下载中文内容", await File.ReadAllTextAsync(Path.Combine(allDest, "docs", "说明.txt"), Encoding.UTF8), "保留嵌套目录层级与中文文件名");
        Check.True((await File.ReadAllBytesAsync(Path.Combine(allDest, "assets", "图片.png"))).SequenceEqual(imageBytes), "嵌套二进制文件正确");
        Check.True((await File.ReadAllBytesAsync(Path.Combine(allDest, "资料", "dawenjian.bin"))).SequenceEqual(bigBytes), "嵌套 LFS 文件恢复原始内容");
        Check.True(File.Exists(Path.Combine(allDest, ".gitattributes")), ".gitattributes 等点文件也能下载");

        // 远端空目录：创建本地空文件夹，不报错。
        var emptyDest = Path.Combine(targetRoot, "空文件夹下载");
        var empty = await repo.DownloadFolderAsync(session, "没有内容的目录", emptyDest);
        Check.Equal(0, empty.Files, "空文件夹下载 0 个文件");
        Check.True(Directory.Exists(emptyDest), "空文件夹仍创建本地目录");
        Check.True(!Directory.EnumerateFiles(emptyDest, "*", SearchOption.AllDirectories).Any(), "空文件夹内没有生成压缩包");

        var missingDest = Path.Combine(targetRoot, "不存在.txt");
        await Check.ThrowsAsync(() => repo.DownloadFileAsync(session, "docs/没有这个文件.txt", missingDest), "not_found", "下载不存在的文件报 not_found");
        Check.True(!File.Exists(missingDest), "失败时没有写出目标文件");

        Check.Equal("a_b.txt", RepositoryService.SanitizeLocalName("a:b.txt"), "建议保存名替换 Windows 非法字符");
        Check.Equal("_CON", RepositoryService.SanitizeLocalName("CON"), "建议保存名避开 Windows 保留设备名");
        Check.Equal("_CON.txt", RepositoryService.SanitizeLocalName("CON.txt"), "带扩展名的保留设备名也被处理");
        Check.Equal("download", RepositoryService.SanitizeLocalName("..."), "空名称回退为 download");

        // 仓库中不兼容 Windows 的路径必须在写盘前被拒绝。
        api.AddRepo("tester", "bad");
        api.AddFile("tester", "bad", "main", "正常/ok.txt", "ok");
        api.AddFile("tester", "bad", "main", "危险/bad:name.txt", "x");
        api.AddFile("tester", "bad", "main", "保留名/CON.txt", "x");
        api.AddFile("tester", "bad", "main", "../逃逸.txt", "x");
        var badSession = await repo.OpenAsync(null, "tester", "bad", null);
        var badOut = Path.Combine(targetRoot, "不合规下载");
        var badEx = await Check.ThrowsAsync(() => repo.DownloadFolderAsync(badSession, "", badOut), "invalid_path", "含 Windows 不支持的路径时拒绝文件夹下载");
        Check.True(badEx.Message.Contains("::") || badEx.Message.Contains("Windows"), "错误说明 Windows 路径不兼容");
        Check.True(!Directory.Exists(badOut), "路径校验失败时尚未创建目标文件夹或写入任何文件");
        var badSingleOut = Path.Combine(targetRoot, "另存为_ok.txt");
        await repo.DownloadFileAsync(badSession, "正常/ok.txt", badSingleOut);
        Check.Equal("ok", await File.ReadAllTextAsync(badSingleOut, Encoding.UTF8), "同一仓库里路径合法的文件仍可单独下载");
    }

    private static async Task RepositoryUploadSplit()
    {
        var (api, _, _, accounts, settings) = Setup("upload-split");
        api.AddRepo("tester", "demo");
        var splitRepo = new RepositoryService(accounts, settings, _ => api, maxInlineFileBytes: 64 * 1024, maxSplitFileBytes: 150 * 1024, splitVolumeSize: "100k");
        var local = Path.Combine(Path.GetDirectoryName(AppPaths.DataDir)!, "本地分卷资料");
        Program.DeleteDirHard(local);
        var bigBytes = new byte[300_000 + 17];
        new Random(41).NextBytes(bigBytes);
        var smallBytes = new byte[50_000 + 9];
        new Random(43).NextBytes(smallBytes);
        Directory.CreateDirectory(Path.Combine(local, "包", "子目录"));
        await File.WriteAllBytesAsync(Path.Combine(local, "包", "超大.bin"), bigBytes);
        await File.WriteAllBytesAsync(Path.Combine(local, "包", "子目录", "小文件.bin"), smallBytes);
        Program.WriteUtf8(Path.Combine(local, "包", "说明.txt"), "正常文本保留原格式");
        var session = await splitRepo.OpenAsync(null, "tester", "demo", null);
        var preview = splitRepo.PreviewUpload(session, "资料", new List<string> { Path.Combine(local, "包") });
        Check.Equal(0, preview.Plan.Errors.Count + preview.Plan.Conflicts.Count, "分卷预览计划有效：" + string.Join("；", preview.Plan.Errors.Concat(preview.Plan.Conflicts)));
        Check.True(preview.Plan.LargeFilesForSplit.SequenceEqual(new[] { "bao/chaoda.bin" }), "仅单个超限文件中文转全拼后进入分卷清单：" + string.Join(",", preview.Plan.LargeFilesForSplit));
        Check.Equal(0, preview.Plan.LargeFilesForLfs.Count + preview.Plan.TooLargeFiles.Count, "其余文件既不进 LFS 也不超限");
        Check.True(!preview.TargetPaths.Contains("资料/bao/chaoda.bin"), "预览不会声称在原路径写入超大原文件");
        Check.True(preview.TargetPaths.Contains("资料/bao/shuoming.txt") && preview.TargetPaths.Contains("资料/bao/zimulu/xiaowenjian.bin"), "预览列出其余原文件转全拼后的目标路径");
        var expectedVolumes = (int)Math.Ceiling(bigBytes.Length / (double)(100 * 1024));

        var progress = new List<RepoUploadProgress>();
        var outcome = await splitRepo.UploadAsync(session, preview, "仓库页分卷测试", onProgress: p => progress.Add(p));
        Check.Equal(3, outcome.UploadedPaths, "上传路径数仍为 3 个原始文件");
        Check.Equal(0, outcome.GeneratedCount, "没有空目录标记");
        Check.Equal(expectedVolumes, outcome.LfsFiles.Count, "只上传了超大单文件对应的分卷（数量正确）");
        Check.True(outcome.LfsFiles.All(p => p.StartsWith("资料/bao/chaoda.bin.7z.", StringComparison.Ordinal)), "LFS 清单里只有转全拼的分卷，没有普通文件：" + string.Join(",", outcome.LfsFiles));
        Check.True(progress.Count >= 2 && progress[^1].Percent >= 99.999, "进度到达 100%");
        Check.Equal(1, api.Commits.Count(c => c.Action == "upload"), "所有原文件与分卷合并在一次提交");

        var updated = await splitRepo.OpenAsync(null, "tester", "demo", null);
        var paths = updated.Files.Select(f => f.Path).ToList();
        Check.True(!paths.Contains("资料/bao/chaoda.bin"), "原超大文件不在仓库中（被全拼分卷替代）");
        Check.True(!paths.Any(p => p.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)), "没有生成或上传任何 zip 压缩包");
        Check.Equal("正常文本保留原格式", (await splitRepo.ReadFileAsync(updated, "资料/bao/shuoming.txt")).Text, "普通文本中文名转全拼，内容保持原格式原内容");
        var smallRead = await splitRepo.ReadFileAsync(updated, "资料/bao/zimulu/xiaowenjian.bin");
        Check.True(smallRead.IsBinary && !smallRead.IsTooLarge, "普通二进制文件以原始二进制存储（不是 LFS 指针文本）");
        Check.Equal((long)smallBytes.Length, updated.Files.Single(f => f.Path == "资料/bao/zimulu/xiaowenjian.bin").Size, "普通二进制文件大小等于原文件字节数");
        var attrs = (await splitRepo.ReadFileAsync(updated, ".gitattributes")).Text;
        var volumeNames = Enumerable.Range(1, expectedVolumes).Select(i => $"资料/bao/chaoda.bin.7z.{i:D3}").ToList();
        foreach (var volume in volumeNames)
        {
            Check.True(paths.Contains(volume), "仓库中存在分卷文件：" + volume);
            Check.Contains(volume + " filter=lfs diff=lfs merge=lfs -text", attrs, "分卷写入 .gitattributes（LFS）：" + volume);
        }

        Check.True(!attrs.Contains("shuoming.txt") && !attrs.Contains("xiaowenjian.bin") && !attrs.Contains("资料/bao/chaoda.bin filter"), ".gitattributes 不包含普通文件或不存在的原文件");
        Check.Equal(expectedVolumes, api.LfsObjects.Count, "Fake LFS 对象库只存有分卷对象");
        var restoreDir = Path.Combine(Path.GetDirectoryName(AppPaths.DataDir)!, "还原分卷资料");
        Program.DeleteDirHard(restoreDir);
        Directory.CreateDirectory(restoreDir);
        long totalVolumeBytes = 0;
        foreach (var volume in volumeNames)
        {
            var pointer = (await splitRepo.ReadFileAsync(updated, volume)).Text;
            Check.Contains("version https://git-lfs.github.com/spec/v1", pointer, "分卷在仓库中以 Git LFS 指针保存");
            var lines = pointer.Replace("\r\n", "\n").Split('\n');
            var oid = lines.Single(l => l.StartsWith("oid sha256:", StringComparison.Ordinal))["oid sha256:".Length..].Trim();
            var size = long.Parse(lines.Single(l => l.StartsWith("size ", StringComparison.Ordinal))["size ".Length..].Trim());
            Check.True(size > 0 && size <= 100 * 1024, "分卷指针大小不超过每卷上限");
            Check.True(api.LfsObjects.TryGetValue(oid, out var objBytes) && objBytes.LongLength == size, "LFS 对象与指针 oid/大小匹配");
            totalVolumeBytes += size;
            await File.WriteAllBytesAsync(Path.Combine(restoreDir, Path.GetFileName(volume)), objBytes!);
        }

        Check.True(totalVolumeBytes >= bigBytes.Length && totalVolumeBytes < bigBytes.Length + 4096, "仅存储分卷总量约等于原文件（未压缩缩小）");
        var outDir = Path.Combine(restoreDir, "out");
        Directory.CreateDirectory(outDir);
        var unpack = await Program.RunSevenZipAsync(restoreDir, "x", "-y", "-bso0", "-bsp0", "-o" + outDir, Path.Combine(restoreDir, "chaoda.bin.7z.001"));
        Check.Equal(0, unpack.ExitCode, "7z 解压还原分卷失败：" + unpack.StdErr);
        Check.True((await File.ReadAllBytesAsync(Path.Combine(outDir, "超大.bin"))).SequenceEqual(bigBytes), "从 LFS 对象取回全部分卷并解压后，还原出原中文文件名与原超大单文件逐字节一致");
        Check.True(File.Exists(Path.Combine(local, "包", "超大.bin")), "本地中文源文件名保持不变");
        var workRoot = settings.Current.WorkDir!;
        Check.True(!Directory.Exists(workRoot) || !Directory.EnumerateDirectories(workRoot, "repo-split-*").Any(), "仓库页分卷临时目录已清理");
    }

    private static async Task BranchAdmin()
    {
        var (api, repo, admin, _, _) = Setup("admin-branch");
        api.AddRepo("tester", "demo");
        api.AddFile("tester", "demo", "main", "README.md", "hi");
        var created = await admin.CreateBranchAsync(null, "tester", "demo", "feature/新功能", null);
        Check.Equal("feature/新功能", created.Name, "创建中文斜杠分支");
        Check.True(!string.IsNullOrEmpty(created.Commit?.Sha), "新分支带提交 SHA");
        var session = await repo.OpenAsync(null, "tester", "demo", "feature/新功能");
        Check.Equal("hi", (await repo.ReadFileAsync(session, "README.md")).Text, "新分支继承来源分支内容");
        await Check.ThrowsAsync(() => admin.CreateBranchAsync(null, "tester", "demo", "feature/新功能", null), "branch_exists", "重复分支");
        await Check.ThrowsAsync(() => admin.CreateBranchAsync(null, "tester", "demo", "another", "ghost"), "branch_not_found", "来源分支不存在");
        await Check.ThrowsAsync(() => admin.CreateBranchAsync(null, "tester", "demo", "-bad", null), "invalid_args", "非法分支名");
        await Check.ThrowsAsync(() => admin.DeleteBranchAsync(null, "tester", "demo", "main"), "invalid_args", "不能删除默认分支");
        Check.Contains("默认分支", (await Check.ThrowsAsync(() => admin.DeleteBranchAsync(null, "tester", "demo", "main"), null, "默认分支保护提示")).Message, "默认分支保护原因");
        await Check.ThrowsAsync(() => admin.DeleteBranchAsync(null, "tester", "demo", "no-such"), "not_found", "删除不存在的分支");
        Check.True(await admin.DeleteBranchAsync(null, "tester", "demo", "feature/新功能"), "删除非默认分支成功");
        await Check.ThrowsAsync(() => repo.OpenAsync(null, "tester", "demo", "feature/新功能"), "branch_not_found", "删除后的分支无法访问");
    }

    private static async Task ReleaseAdmin()
    {
        var (api, _, admin, _, _) = Setup("admin-release");
        api.AddRepo("tester", "demo");
        var seeded = api.AddRelease("tester", "demo", "v0.1.0", "旧标题", "旧说明", false, false, "app.zip", "extra.txt");
        var list = await admin.ListReleasesAsync(null, "tester", "demo");
        Check.Equal(1, list.Count, "列出一个 Release");
        Check.Equal(2, list[0].Assets.Count, "包含两个附件");

        var created = await admin.CreateReleaseAsync(null, "tester", "demo", "v0.4.0", "", "新版本说明", true, true);
        Check.Equal("v0.4.0", created.Name, "标题为空时默认等于 tag");
        Check.True(created.Draft && created.Prerelease, "草稿与预发布标记");
        Check.Contains("/releases/tag/v0.4.0", created.HtmlUrl, "Release 链接");
        await Check.ThrowsAsync(() => admin.CreateReleaseAsync(null, "tester", "demo", "v0.4.0", null, null, false, false), "release_exists", "重复 tag 不能创建 Release");
        await Check.ThrowsAsync(() => admin.CreateReleaseAsync(null, "tester", "demo", "bad..tag", null, null, false, false), "invalid_args", "非法 tag");

        var updated = await admin.UpdateReleaseAsync(null, "tester", "demo", created.Id, "v0.4.0-rc1", "候选版", "正文已修改", false, true);
        Check.Equal("v0.4.0-rc1", updated.TagName, "tag 可修改");
        Check.Equal("候选版", updated.Name, "标题可修改");
        Check.Equal("正文已修改", updated.Body, "正文可修改");
        Check.True(!updated.Draft && updated.Prerelease, "草稿可取消、预发布保持");
        await Check.ThrowsAsync(() => admin.UpdateReleaseAsync(null, "tester", "demo", 0, "v1", null, null, null, null), "invalid_args", "releaseId 无效");
        await Check.ThrowsAsync(() => admin.UpdateReleaseAsync(null, "tester", "demo", created.Id, null, null, null, null, null), "invalid_args", "没有任何更新字段");

        var assetId = seeded.Assets[0].Id;
        Check.True(await admin.DeleteReleaseAssetAsync(null, "tester", "demo", assetId), "删除附件");
        list = await admin.ListReleasesAsync(null, "tester", "demo");
        Check.Equal(1, seeded.Assets.Count, "附件删除后只剩一个");
        await Check.ThrowsAsync(() => admin.DeleteReleaseAssetAsync(null, "tester", "demo", 999999), "not_found", "删除不存在的附件");
        Check.True(await admin.DeleteReleaseAsync(null, "tester", "demo", created.Id), "删除 Release");
        list = await admin.ListReleasesAsync(null, "tester", "demo");
        Check.Equal(1, list.Count, "删除后列表减少");
        await Check.ThrowsAsync(() => admin.DeleteReleaseAsync(null, "tester", "demo", 999999), "not_found", "删除不存在的 Release");
        await Check.ThrowsAsync(() => admin.DeleteReleaseAsync(null, "tester", "demo", 0), "invalid_args", "无效 releaseId");
    }

    private static async Task AdminHttpClient()
    {
        var handler = new FakeHttpHandler();
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var client = new GitHubClient(http, "https://api.github.com", "https://uploads.github.com", "GithubUP.Tests/0.7.0");
        using var cts = new CancellationTokenSource();
        var token = cts.Token;

        handler.Responder = (req, _) =>
        {
            var method = req.Method.Method;
            var path = req.RequestUri!.AbsolutePath;
            if (method == "PATCH" && path == "/repos/tester/demo")
                return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"id\":1,\"name\":\"demo\",\"full_name\":\"tester/demo\",\"html_url\":\"https://github.com/tester/demo\",\"private\":true,\"description\":\"new\",\"homepage\":\"https://example.com\",\"archived\":true,\"default_branch\":\"main\"}");
            if (method == "DELETE" && path == "/repos/tester/demo") return new HttpResponseMessage(HttpStatusCode.NoContent);
            if (method == "POST" && path == "/repos/tester/demo/git/refs")
                return FakeHttpHandler.Json(HttpStatusCode.Created, "{\"ref\":\"refs/heads/feature/x\",\"object\":{\"sha\":\"abc123\"}}");
            if (method == "DELETE" && path == "/repos/tester/demo/git/refs/heads/feature/x") return new HttpResponseMessage(HttpStatusCode.NoContent);
            if (method == "GET" && path == "/repos/tester/demo/releases")
                return FakeHttpHandler.Json(HttpStatusCode.OK, "[{\"id\":42,\"tag_name\":\"v0.4.0\",\"name\":\"标题\",\"body\":\"正文\",\"draft\":false,\"prerelease\":true,\"html_url\":\"https://github.com/tester/demo/releases/tag/v0.4.0\",\"assets\":[{\"id\":7,\"name\":\"a.zip\",\"size\":12}]}]");
            if (method == "POST" && path == "/repos/tester/demo/releases")
                return FakeHttpHandler.Json(HttpStatusCode.Created, "{\"id\":43,\"tag_name\":\"v0.4.0\",\"name\":\"候选\",\"body\":\"说明\",\"draft\":true,\"prerelease\":true,\"html_url\":\"https://github.com/tester/demo/releases/tag/v0.4.0\"}");
            if (method == "PATCH" && path == "/repos/tester/demo/releases/43")
                return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"id\":43,\"tag_name\":\"v0.3.1\",\"name\":\"新标题\",\"body\":\"新正文\",\"draft\":false,\"prerelease\":true,\"html_url\":\"https://github.com/tester/demo/releases/tag/v0.3.1\"}");
            if (method == "DELETE" && path == "/repos/tester/demo/releases/43") return new HttpResponseMessage(HttpStatusCode.NoContent);
            if (method == "DELETE" && path == "/repos/tester/demo/releases/assets/7") return new HttpResponseMessage(HttpStatusCode.NoContent);
            if (method == "POST" && path == "/repos/tester/demo/git/blobs") return FakeHttpHandler.Json(HttpStatusCode.Created, "{\"sha\":\"blobsha1\"}");
            if (method == "POST" && path == "/repos/tester/demo/git/trees") return FakeHttpHandler.Json(HttpStatusCode.Created, "{\"sha\":\"treesha1\"}");
            if (method == "POST" && path == "/repos/tester/demo/git/commits") return FakeHttpHandler.Json(HttpStatusCode.Created, "{\"sha\":\"commitsha1\"}");
            if (method == "PATCH" && path == "/repos/tester/demo/git/refs/heads/main") return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"ref\":\"refs/heads/main\",\"object\":{\"sha\":\"commitsha1\"}}");
            if (method == "PATCH" && path == "/repos/tester/conflict")
                return FakeHttpHandler.Json(HttpStatusCode.Conflict, "{\"message\":\"sha does not match\"}");
            return FakeHttpHandler.Json(HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}");
        };

        var repo = await client.UpdateRepoAsync("t", "tester", "demo", new Dictionary<string, object?> { ["description"] = "new", ["private"] = true, ["homepage"] = "https://example.com", ["archived"] = true }, token);
        Check.Equal("new", repo.Description, "PATCH 仓库响应");
        Check.True(repo.Private && repo.Archived, "仓库属性反序列化");
        var patchReq = handler.Requests[^1];
        Check.Equal("PATCH /repos/tester/demo", patchReq.Method + " " + new Uri(patchReq.Url).AbsolutePath, "仓库设置使用 PATCH");
        Check.Contains("\"private\":true", patchReq.Body ?? "", "请求体包含 private");
        await client.DeleteRepoAsync("t", "tester", "demo", token);
        Check.Equal("DELETE /repos/tester/demo", handler.Requests[^1].Method + " " + new Uri(handler.Requests[^1].Url).AbsolutePath, "删除仓库使用 DELETE");

        var branch = await client.CreateBranchAsync("t", "tester", "demo", "feature/x", "abc123", token);
        Check.Equal("abc123", branch.Commit?.Sha, "创建分支响应");
        var branchReq = handler.Requests[^1];
        Check.Contains("\"ref\":\"refs/heads/feature/x\"", branchReq.Body ?? "", "创建分支 ref 前缀");
        Check.Contains("\"sha\":\"abc123\"", branchReq.Body ?? "", "创建分支来源 SHA");
        await client.DeleteBranchAsync("t", "tester", "demo", "feature/x", token);
        Check.Equal("DELETE /repos/tester/demo/git/refs/heads/feature/x", handler.Requests[^1].Method + " " + new Uri(handler.Requests[^1].Url).AbsolutePath, "删除分支路径");

        var releases = await client.ListReleasesAsync("t", "tester", "demo", token);
        Check.Equal(1, releases.Count, "列出 Release");
        Check.Equal("正文", releases[0].Body, "Release 正文字段");
        Check.True(releases[0].Prerelease && releases[0].Assets.Count == 1, "预发布与附件反序列化");
        Check.Contains("/releases?", handler.Requests[^1].Url, "列表分页参数");

        var created = await client.CreateReleaseAsync("t", "tester", "demo", "v0.4.0", "候选", "说明", true, true, token);
        Check.Equal(43L, created.Id, "创建 Release 响应");
        var createBody = handler.Requests[^1].Body ?? "";
        Check.Contains("\"tag_name\":\"v0.4.0\"", createBody, "创建 tag_name");
        Check.Contains("\"draft\":true", createBody, "创建 draft");
        using (var createDoc = JsonDocument.Parse(createBody))
        {
            Check.Equal("说明", createDoc.RootElement.GetProperty("body").GetString(), "创建正文（JSON 中的中文编码不影响值）");
        }
        var updated = await client.UpdateReleaseAsync("t", "tester", "demo", 43, new Dictionary<string, object?> { ["tag_name"] = "v0.3.1", ["name"] = "新标题", ["body"] = "新正文", ["draft"] = false }, token);
        Check.Equal("v0.3.1", updated.TagName, "修改 Release 响应");
        Check.Equal("PATCH /repos/tester/demo/releases/43", handler.Requests[^1].Method + " " + new Uri(handler.Requests[^1].Url).AbsolutePath, "修改 Release 使用 PATCH");
        using (var patchDoc = JsonDocument.Parse(handler.Requests[^1].Body ?? "{}"))
        {
            Check.Equal("新正文", patchDoc.RootElement.GetProperty("body").GetString(), "修改正文");
        }
        await client.DeleteReleaseAsync("t", "tester", "demo", 43, token);
        Check.Equal("DELETE /repos/tester/demo/releases/43", handler.Requests[^1].Method + " " + new Uri(handler.Requests[^1].Url).AbsolutePath, "删除 Release 路径");
        await client.DeleteReleaseAssetAsync("t", "tester", "demo", 7, token);
        Check.Equal("DELETE /repos/tester/demo/releases/assets/7", handler.Requests[^1].Method + " " + new Uri(handler.Requests[^1].Url).AbsolutePath, "删除附件路径");
        await Check.ThrowsAsync(() => client.UpdateRepoAsync("t", "tester", "conflict", new Dictionary<string, object?> { ["description"] = "x" }, token), "conflict", "409 映射为 conflict");

        // Git Data API：blob → tree（base_tree + 条目）→ commit（parent）→ 非强推更新引用
        var payload = Encoding.UTF8.GetBytes("你好，Git Data");
        var blobSha = await client.CreateBlobAsync("t", "tester", "demo", payload, token);
        Check.Equal("blobsha1", blobSha, "create blob 响应");
        var blobReq = handler.Requests[^1];
        Check.Equal("POST /repos/tester/demo/git/blobs", blobReq.Method + " " + new Uri(blobReq.Url).AbsolutePath, "创建 blob 路径");
        using (var bd = JsonDocument.Parse(blobReq.Body ?? "{}"))
        {
            Check.Equal("base64", bd.RootElement.GetProperty("encoding").GetString(), "blob 使用 base64 编码");
            Check.Equal(Convert.ToBase64String(payload), bd.RootElement.GetProperty("content").GetString(), "blob 内容");
        }
        var treeSha = await client.CreateTreeAsync("t", "tester", "demo", "oldtree", new[] { new GitTreeUploadEntry { Path = "docs/新文件.md", Sha = "blobsha1" } }, token);
        Check.Equal("treesha1", treeSha, "create tree 响应");
        var treeReq = handler.Requests[^1];
        Check.Equal("POST /repos/tester/demo/git/trees", treeReq.Method + " " + new Uri(treeReq.Url).AbsolutePath, "创建 tree 路径");
        using (var td = JsonDocument.Parse(treeReq.Body ?? "{}"))
        {
            Check.Equal("oldtree", td.RootElement.GetProperty("base_tree").GetString(), "base_tree 保持已有内容");
            var first = td.RootElement.GetProperty("tree")[0];
            Check.Equal("docs/新文件.md", first.GetProperty("path").GetString(), "tree 条目路径");
            Check.Equal("100644", first.GetProperty("mode").GetString(), "普通文件模式");
            Check.Equal("blob", first.GetProperty("type").GetString(), "tree 条目类型");
            Check.Equal("blobsha1", first.GetProperty("sha").GetString(), "tree 条目 blob SHA");
        }
        var commitSha = await client.CreateCommitAsync("t", "tester", "demo", "提交说明", "treesha1", "parentsha1", "ManYi（LuLu）", "womanyi2023@outlook.com", token);
        Check.Equal("commitsha1", commitSha, "create commit 响应");
        var commitReq = handler.Requests[^1];
        Check.Equal("POST /repos/tester/demo/git/commits", commitReq.Method + " " + new Uri(commitReq.Url).AbsolutePath, "创建 commit 路径");
        using (var cd = JsonDocument.Parse(commitReq.Body ?? "{}"))
        {
            Check.Equal("treesha1", cd.RootElement.GetProperty("tree").GetString(), "commit 指向新 tree");
            Check.Equal("parentsha1", cd.RootElement.GetProperty("parents")[0].GetString(), "commit 只有一个父提交");
            Check.Equal("提交说明", cd.RootElement.GetProperty("message").GetString(), "commit 说明");
            Check.Equal("ManYi（LuLu）", cd.RootElement.GetProperty("author").GetProperty("name").GetString(), "commit 作者");
            Check.Equal("womanyi2023@outlook.com", cd.RootElement.GetProperty("committer").GetProperty("email").GetString(), "commit 提交者邮箱");
        }
        await client.UpdateRefAsync("t", "tester", "demo", "main", "commitsha1", token);
        var refReq = handler.Requests[^1];
        Check.Equal("PATCH /repos/tester/demo/git/refs/heads/main", refReq.Method + " " + new Uri(refReq.Url).AbsolutePath, "更新分支引用路径");
        using (var rd = JsonDocument.Parse(refReq.Body ?? "{}"))
        {
            Check.Equal("commitsha1", rd.RootElement.GetProperty("sha").GetString(), "引用指向新提交");
            Check.True(!rd.RootElement.GetProperty("force").GetBoolean(), "force=false 禁止强推");
        }
    }

    private static async Task LoopbackOps()
    {
        var (api, repo, admin, accounts, settings) = Setup("loopback-ops");
        api.AddRepo("tester", "demo");
        api.AddFile("tester", "demo", "main", "README.md", "原始内容");
        var log = new LogService(null, Path.Combine(AppPaths.DataDir, "logs"));
        var history = new HistoryService(Path.Combine(AppPaths.DataDir, "history.json"));
        using var tasks = new TaskManager(accounts, settings, history, log, new GitRunner(), _ => new FakeGitHubApi());
        var secret = "ops-test-secret-0123456789abcdef";
        await using var server = new LoopbackServer(tasks, accounts, log, settings, secret, null, repo, admin);
        var port = await server.StartAsync(48900 + Random.Shared.Next(0, 60));
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

        async Task<JsonDocument> Op(object body, HttpStatusCode expected = HttpStatusCode.OK, bool withSecret = true)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/v1/ops") { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
            if (withSecret) request.Headers.Add("X-GithubUP-Secret", secret);
            var response = await http.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            Check.Equal(expected, response.StatusCode, "回环 /v1/ops 状态码：" + text);
            return JsonDocument.Parse(text);
        }

        using (var noAuth = await Op(new { action = "repo.get", owner = "tester", repo = "demo" }, HttpStatusCode.Unauthorized, withSecret: false))
        {
            Check.Contains("unauthorized", noAuth.RootElement.GetProperty("error").GetProperty("code").GetString() ?? "", "缺少口令被拒绝");
        }

        using (var got = await Op(new { action = "repo.get", owner = "tester", repo = "demo" }))
        {
            var root = got.RootElement;
            Check.True(root.GetProperty("ok").GetBoolean(), "repo.get 成功");
            Check.Equal("tester/demo", root.GetProperty("repository").GetProperty("fullName").GetString(), "返回仓库信息");
            Check.Equal("main", root.GetProperty("branch").GetString(), "返回当前分支");
            Check.True(root.GetProperty("files").GetArrayLength() == 1, "返回文件树");
        }

        string readSha;
        using (var read = await Op(new { action = "file.read", owner = "tester", repo = "demo", path = "README.md" }))
        {
            var f = read.RootElement.GetProperty("file");
            Check.Equal("原始内容", f.GetProperty("text").GetString(), "file.read 返回文本");
            Check.True(f.GetProperty("editable").GetBoolean(), "可编辑");
            readSha = f.GetProperty("sha").GetString() ?? "";
        }

        using (var write = await Op(new { action = "file.write", owner = "tester", repo = "demo", path = "docs/新文件.md", content = "来自回环的新文件", message = "回环创建" }))
        {
            var commit = write.RootElement.GetProperty("commit");
            Check.Equal("created", commit.GetProperty("action").GetString(), "file.write 新建");
            Check.Equal("回环创建", api.Commits[^1].Message, "提交说明来自请求");
        }

        using (var bad = await Op(new { action = "file.write", owner = "tester", repo = "demo", path = "README.md", content = "无 SHA 覆盖" }, HttpStatusCode.Conflict))
        {
            Check.Contains("conflict", bad.RootElement.GetProperty("error").GetProperty("code").GetString() ?? "", "不带 SHA 覆盖返回 409 conflict");
        }

        using (var del = await Op(new { action = "file.delete", owner = "tester", repo = "demo", path = "README.md", sha = readSha, message = "回环删除" }))
        {
            Check.Equal("deleted", del.RootElement.GetProperty("commit").GetProperty("action").GetString(), "file.delete 成功");
        }

        var uploadSrc = Path.Combine(Path.GetDirectoryName(AppPaths.DataDir)!, "回环本地");
        Program.DeleteDirHard(uploadSrc);
        Directory.CreateDirectory(uploadSrc);
        Program.WriteUtf8(Path.Combine(uploadSrc, "回环上传.txt"), "来自回环上传的新文件");
        Program.WriteUtf8(Path.Combine(uploadSrc, "回环文件夹", "内层.txt"), "文件夹内容");
        using (var uploaded = await Op(new { action = "repo.upload", owner = "tester", repo = "demo", path = "docs", paths = new[] { Path.Combine(uploadSrc, "回环上传.txt"), Path.Combine(uploadSrc, "回环文件夹") }, message = "回环上传文件和文件夹" }))
        {
            var commit = uploaded.RootElement.GetProperty("commit");
            Check.Equal("upload", commit.GetProperty("action").GetString(), "repo.upload 动作");
            Check.Equal(2, commit.GetProperty("files").GetInt32(), "repo.upload 上传文件数");
            Check.Equal("docs", commit.GetProperty("path").GetString(), "repo.upload 目标目录");
            Check.Contains("/commit/", commit.GetProperty("commitUrl").GetString() ?? "", "repo.upload 返回提交链接");
            Check.Equal("回环上传文件和文件夹", api.Commits[^1].Message, "repo.upload 提交说明");
        }
        using (var read = await Op(new { action = "file.read", owner = "tester", repo = "demo", path = "docs/huihuanshangchuan.txt" }))
        {
            Check.Equal("来自回环上传的新文件", read.RootElement.GetProperty("file").GetProperty("text").GetString(), "repo.upload 后文件可读");
        }
        using (var read = await Op(new { action = "file.read", owner = "tester", repo = "demo", path = "docs/huihuanwenjianjia/neiceng.txt" }))
        {
            Check.Equal("文件夹内容", read.RootElement.GetProperty("file").GetProperty("text").GetString(), "repo.upload 文件夹内容正确");
        }

        using (var branch = await Op(new { action = "branch.create", owner = "tester", repo = "demo", branch = "dev" }))
        {
            Check.Equal("dev", branch.RootElement.GetProperty("newBranch").GetProperty("name").GetString(), "branch.create 成功");
        }
        using (var branch = await Op(new { action = "branch.delete", owner = "tester", repo = "demo", branch = "dev" }))
        {
            Check.Equal("dev", branch.RootElement.GetProperty("deleted").GetString(), "branch.delete 成功");
        }

        long releaseId;
        using (var created = await Op(new { action = "release.create", owner = "tester", repo = "demo", tag = "v1.0.0", name = "首个版本", body = "说明正文", prerelease = true }))
        {
            var rel = created.RootElement.GetProperty("release");
            releaseId = rel.GetProperty("id").GetInt64();
            Check.Equal("首个版本", rel.GetProperty("name").GetString(), "release.create 标题");
            Check.True(rel.GetProperty("prerelease").GetBoolean(), "release.create 预发布");
        }
        using (var updated = await Op(new { action = "release.update", owner = "tester", repo = "demo", releaseId, name = "改名后的版本", prerelease = false }))
        {
            var rel = updated.RootElement.GetProperty("release");
            Check.Equal("改名后的版本", rel.GetProperty("name").GetString(), "release.update 标题");
            Check.True(!rel.GetProperty("prerelease").GetBoolean(), "release.update 预发布取消");
        }
        using (var listed = await Op(new { action = "release.list", owner = "tester", repo = "demo" }))
        {
            Check.Equal(1, listed.RootElement.GetProperty("releases").GetArrayLength(), "release.list 数量");
        }
        using (var denied = await Op(new { action = "release.delete", owner = "tester", repo = "demo", releaseId }, HttpStatusCode.BadRequest))
        {
            Check.Equal("confirmation_required", denied.RootElement.GetProperty("error").GetProperty("code").GetString(), "缺少 confirm 拒绝删除 Release");
        }
        using (var deleted = await Op(new { action = "release.delete", owner = "tester", repo = "demo", releaseId, confirm = true }))
        {
            Check.Equal("release:" + releaseId, deleted.RootElement.GetProperty("deleted").GetString(), "release.delete 成功");
        }
        using (var denied = await Op(new { action = "repo.delete", owner = "tester", repo = "demo" }, HttpStatusCode.BadRequest))
        {
            Check.Equal("confirmation_required", denied.RootElement.GetProperty("error").GetProperty("code").GetString(), "缺少 confirm 拒绝删除仓库");
        }
        using (var updatedRepo = await Op(new { action = "repo.update", owner = "tester", repo = "demo", description = "回环修改描述", visibility = "private" }))
        {
            Check.Equal("回环修改描述", updatedRepo.RootElement.GetProperty("repository").GetProperty("description").GetString(), "repo.update 修改描述");
            Check.Equal("private", updatedRepo.RootElement.GetProperty("repository").GetProperty("visibility").GetString(), "repo.update 修改可见性");
        }
        using (var deleted = await Op(new { action = "repo.delete", owner = "tester", repo = "demo", confirm = true }))
        {
            Check.Equal("tester/demo", deleted.RootElement.GetProperty("deleted").GetString(), "repo.delete 成功");
        }
        using (var unknown = await Op(new { action = "no.such.op", owner = "tester", repo = "demo" }, HttpStatusCode.BadRequest))
        {
            Check.Equal("invalid_args", unknown.RootElement.GetProperty("error").GetProperty("code").GetString(), "未知操作被拒绝");
        }
    }
}
