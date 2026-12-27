using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GithubUP.Core;

namespace GithubUP.Tests;

internal static class Check
{
    public static void True(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception("断言失败：" + message);
        }
    }

    public static void Equal<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"断言失败：{message}。期望 [{expected}]，实际 [{actual}]");
        }
    }

    public static void Contains(string expectedPart, string actual, string message)
    {
        if (!actual.Contains(expectedPart, StringComparison.Ordinal))
        {
            throw new Exception($"断言失败：{message}。在 [{actual}] 中找不到 [{expectedPart}]");
        }
    }

    public static async Task<UploadException> ThrowsAsync(Func<Task> action, string? expectedCode, string message)
    {
        try
        {
            await action();
        }
        catch (UploadException ex)
        {
            if (expectedCode is not null && ex.Code != expectedCode)
            {
                throw new Exception($"断言失败：{message}。期望错误码 {expectedCode}，实际 {ex.Code}（{ex.Message}）");
            }

            return ex;
        }

        throw new Exception("断言失败：" + message + "。没有抛出 UploadException");
    }
}

internal sealed class FakeHttpHandler : HttpMessageHandler
{
    public Func<HttpRequestMessage, string?, HttpResponseMessage> Responder { get; set; } = (_, _) => new HttpResponseMessage(HttpStatusCode.NotFound);
    public List<(string Method, string Url, string? Auth, string? Body, long? ContentLength)> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string? body = null;
        if (request.Content is not null)
        {
            body = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }

        Requests.Add((request.Method.Method, request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString(), body, request.Content?.Headers.ContentLength));
        return Responder(request, body);
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string json)
    {
        return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}

internal sealed class FakeGitHubApi : IGitHubApi
{
    public GitHubUser User { get; set; } = new() { Login = "tester", HtmlUrl = "https://github.com/tester" };
    public Dictionary<string, GitHubRepo> Repos { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ExistingBranches { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool CanCreateOrg { get; set; } = true;
    public List<GitHubRelease> Releases { get; } = new();
    public Dictionary<long, List<GitHubAsset>> Assets { get; } = new();
    public Dictionary<string, byte[]> UploadedBytes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> UploadedNames { get; } = new();
    public List<string> DeletedNames { get; } = new();
    public Func<CancellationToken, Task>? GetRepoHook { get; set; }
    public List<string> Calls { get; } = new();
    /// <summary>测试用：模拟列表缓存延迟，这些名字在第一次 ListAssets 时不可见，但上传时已存在会触发 already_exists。</summary>
    public HashSet<string> HiddenOnFirstList { get; } = new(StringComparer.OrdinalIgnoreCase);
    private int _listAssetsCalls;
    private long _nextId = 5000;

    public GitHubRepo SeedRepo(string owner, string repo, bool isPrivate = false)
    {
        var r = new GitHubRepo { Id = ++_nextId, Name = repo, FullName = owner + "/" + repo, HtmlUrl = $"https://github.com/{owner}/{repo}", Private = isPrivate, DefaultBranch = "main" };
        Repos[owner + "/" + repo] = r;
        return r;
    }

    public Task<GitHubUser> GetUserAsync(string token, CancellationToken ct)
    {
        Calls.Add("GetUser");
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(User);
    }

    public async Task<GitHubRepo?> GetRepoAsync(string token, string owner, string repo, CancellationToken ct)
    {
        Calls.Add("GetRepo");
        if (GetRepoHook is not null)
        {
            await GetRepoHook(ct).ConfigureAwait(false);
        }

        Repos.TryGetValue(owner + "/" + repo, out var r);
        return r;
    }

    public Task<GitHubRepo> CreateRepoAsync(string token, string owner, string name, bool isPrivate, bool ownerIsOrganization, CancellationToken ct)
    {
        Calls.Add("CreateRepo");
        var r = SeedRepo(owner, name, isPrivate);
        return Task.FromResult(r);
    }

    public Task<bool> CanCreateInOrganizationAsync(string token, string organization, CancellationToken ct)
    {
        Calls.Add("CanCreateOrg");
        return Task.FromResult(CanCreateOrg);
    }

    public Task<bool> BranchExistsAsync(string token, string owner, string repo, string branch, CancellationToken ct)
    {
        Calls.Add("BranchExists");
        return Task.FromResult(ExistingBranches.Contains($"{owner}/{repo}@{branch}"));
    }

    public Task<GitHubRelease?> GetReleaseByTagAsync(string token, string owner, string repo, string tag, CancellationToken ct)
    {
        Calls.Add("GetRelease");
        var rel = Releases.FirstOrDefault(r => r.TagName == tag);
        return Task.FromResult(rel);
    }

    public Task<GitHubRelease> CreateReleaseAsync(string token, string owner, string repo, string tag, CancellationToken ct)
    {
        Calls.Add("CreateRelease");
        var rel = new GitHubRelease { Id = ++_nextId, TagName = tag, Name = tag, HtmlUrl = $"https://github.com/{owner}/{repo}/releases/tag/{Uri.EscapeDataString(tag)}" };
        Releases.Add(rel);
        Assets[rel.Id] = new List<GitHubAsset>();
        return Task.FromResult(rel);
    }

    public Task<List<GitHubAsset>> ListReleaseAssetsAsync(string token, string owner, string repo, long releaseId, CancellationToken ct)
    {
        Calls.Add("ListAssets");
        _listAssetsCalls++;
        var list = Assets.TryGetValue(releaseId, out var found) ? found.ToList() : new List<GitHubAsset>();
        if (_listAssetsCalls == 1 && HiddenOnFirstList.Count > 0)
        {
            list = list.Where(a => !HiddenOnFirstList.Contains(a.Name)).ToList();
        }

        return Task.FromResult(list);
    }

    public Task DeleteReleaseAssetAsync(string token, string owner, string repo, long assetId, CancellationToken ct)
    {
        Calls.Add("DeleteAsset");
        foreach (var list in Assets.Values)
        {
            var old = list.FirstOrDefault(a => a.Id == assetId);
            if (old is not null)
            {
                DeletedNames.Add(old.Name);
                list.Remove(old);
            }
        }

        return Task.CompletedTask;
    }

    public Task<GitHubAsset> UploadReleaseAssetAsync(string token, string owner, string repo, long releaseId, string filePath, string assetName, Action<long>? onProgress, CancellationToken ct)
    {
        Calls.Add("UploadAsset:" + assetName);
        var bytes = File.ReadAllBytes(filePath);
        for (long done = 0; done < bytes.Length;)
        {
            ct.ThrowIfCancellationRequested();
            done = Math.Min(bytes.Length, done + 4096);
            onProgress?.Invoke(done);
        }

        var asset = new GitHubAsset { Id = ++_nextId, Name = assetName, Size = bytes.Length };
        if (!Assets.TryGetValue(releaseId, out var list))
        {
            list = new List<GitHubAsset>();
            Assets[releaseId] = list;
        }

        if (list.Any(a => string.Equals(a.Name, assetName, StringComparison.OrdinalIgnoreCase)))
        {
            throw new UploadException("release_asset_exists", $"Release 附件已存在同名文件：{assetName}（GitHub 返回 ReleaseAsset already_exists）。", "Validation Failed: ReleaseAsset already_exists name");
        }

        list.Add(asset);
        UploadedBytes[assetName] = bytes;
        UploadedNames.Add(assetName);
        return Task.FromResult(asset);
    }
}

/// <summary>内存版 GitHub 仓库/管理接口：供 RepositoryService、GitHubAdminService 与回环 /v1/ops 测试使用，不访问网络。</summary>
internal sealed class FakeRepositoryApi : IGitHubWorkbenchApi
{
    private sealed class FakeFile
    {
        public byte[] Bytes { get; set; } = Array.Empty<byte>();
        public string Sha { get; set; } = string.Empty;
    }

    private sealed class RepoState
    {
        public GitHubRepo Repo { get; set; } = new();
        public Dictionary<string, Dictionary<string, FakeFile>> Branches { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> BranchHeads { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> HeadBranch { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Dictionary<string, FakeFile>> Snapshots { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, byte[]> Blobs { get; } = new(StringComparer.Ordinal);
        public List<GitHubRelease> Releases { get; } = new();
    }

    public sealed class CommitRecord
    {
        public string Owner { get; init; } = string.Empty;
        public string Repo { get; init; } = string.Empty;
        public string Branch { get; init; } = string.Empty;
        public string Path { get; init; } = string.Empty;
        public string Action { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
        public string AuthorName { get; init; } = string.Empty;
        public string AuthorEmail { get; init; } = string.Empty;
        public string CommitSha { get; init; } = string.Empty;
    }

    private readonly Dictionary<string, RepoState> _repos = new(StringComparer.OrdinalIgnoreCase);
    private sealed class PendingCommit
    {
        public string Owner { get; init; } = string.Empty;
        public string Repo { get; init; } = string.Empty;
        public string TreeSha { get; init; } = string.Empty;
        public string ParentSha { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
        public string AuthorName { get; init; } = string.Empty;
        public string AuthorEmail { get; init; } = string.Empty;
    }

    private readonly Dictionary<string, PendingCommit> _pendingCommits = new(StringComparer.Ordinal);
    private long _nextId = 9000;
    public List<CommitRecord> Commits { get; } = new();
    public List<string> Calls { get; } = new();
    public bool FailUpdateWithPermission { get; set; }
    public bool FailDeleteWithPermission { get; set; }
    public Dictionary<string, byte[]> LfsObjects { get; } = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _lfsHrefToOid = new(StringComparer.Ordinal);

    private static string Key(string owner, string repo) => owner + "/" + repo;
    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static Dictionary<string, FakeFile> CloneFiles(Dictionary<string, FakeFile> source) =>
        source.ToDictionary(p => p.Key, p => new FakeFile { Bytes = p.Value.Bytes.ToArray(), Sha = p.Value.Sha }, StringComparer.Ordinal);
    private static void SaveSnapshot(RepoState state, string branch) => state.Snapshots["tree:" + state.BranchHeads[branch]] = CloneFiles(state.Branches[branch]);

    public GitHubRepo AddRepo(string owner, string repo, bool isPrivate = false, string defaultBranch = "main")
    {
        var state = new RepoState
        {
            Repo = new GitHubRepo { Id = ++_nextId, Name = repo, FullName = owner + "/" + repo, HtmlUrl = $"https://github.com/{owner}/{repo}", Private = isPrivate, DefaultBranch = defaultBranch, Owner = new GitHubOwner { Login = owner, Type = "User" } },
        };
        state.Branches[defaultBranch] = new Dictionary<string, FakeFile>(StringComparer.Ordinal);
        state.BranchHeads[defaultBranch] = $"seed:{owner}/{repo}:{defaultBranch}";
        state.HeadBranch[state.BranchHeads[defaultBranch]] = defaultBranch;
        SaveSnapshot(state, defaultBranch);
        _repos[Key(owner, repo)] = state;
        return state.Repo;
    }

    public void AddFile(string owner, string repo, string branch, string path, byte[] bytes)
    {
        var state = GetState(owner, repo);
        if (!state.Branches.ContainsKey(branch))
        {
            throw new InvalidOperationException("fake branch missing: " + branch);
        }

        var sha = Sha(bytes);
        state.Blobs[sha] = bytes.ToArray();
        state.Branches[branch][path] = new FakeFile { Bytes = bytes, Sha = sha };
        BumpHead(state, branch);
        SaveSnapshot(state, branch);
    }

    public void AddFile(string owner, string repo, string branch, string path, string text) => AddFile(owner, repo, branch, path, Encoding.UTF8.GetBytes(text));

    public void AddBranch(string owner, string repo, string branch, string fromBranch)
    {
        var state = GetState(owner, repo);
        state.Branches[branch] = state.Branches[fromBranch].ToDictionary(p => p.Key, p => new FakeFile { Bytes = p.Value.Bytes.ToArray(), Sha = p.Value.Sha }, StringComparer.Ordinal);
        state.BranchHeads[branch] = $"seed:{owner}/{repo}:{branch}";
        state.HeadBranch[state.BranchHeads[branch]] = branch;
        SaveSnapshot(state, branch);
    }

    public GitHubRelease AddRelease(string owner, string repo, string tag, string? name = null, string? body = null, bool draft = false, bool prerelease = false, params string[] assetNames)
    {
        var state = GetState(owner, repo);
        var release = new GitHubRelease
        {
            Id = ++_nextId,
            TagName = tag,
            Name = name ?? tag,
            Body = body ?? string.Empty,
            HtmlUrl = $"https://github.com/{owner}/{repo}/releases/tag/{tag}",
            Draft = draft,
            Prerelease = prerelease,
            CreatedAt = DateTimeOffset.Now,
            Assets = assetNames.Select(n => new GitHubAsset { Id = ++_nextId, Name = n, Size = 1234 }).ToList(),
        };
        state.Releases.Add(release);
        return release;
    }

    private RepoState GetState(string owner, string repo)
    {
        if (!_repos.TryGetValue(Key(owner, repo), out var state))
        {
            throw new UploadException("not_found", "Not Found");
        }

        return state;
    }

    private void BumpHead(RepoState state, string branch, string? oldHead = null)
    {
        var old = oldHead ?? state.BranchHeads[branch];
        var next = "commit:" + Guid.NewGuid().ToString("N");
        state.BranchHeads[branch] = next;
        state.HeadBranch[next] = branch;
        if (oldHead is null && state.HeadBranch.ContainsKey(old) && state.BranchHeads.All(p => p.Value != old || string.Equals(p.Key, branch, StringComparison.Ordinal)))
        {
            state.HeadBranch.Remove(old);
        }
    }

    public Task<GitHubRepo?> GetRepoAsync(string token, string owner, string repo, CancellationToken ct)
    {
        Calls.Add("GetRepo");
        _repos.TryGetValue(Key(owner, repo), out var state);
        return Task.FromResult(state?.Repo);
    }

    public Task<List<GitHubBranch>> GetBranchesAsync(string token, string owner, string repo, CancellationToken ct)
    {
        Calls.Add("GetBranches");
        var state = GetState(owner, repo);
        var list = state.BranchHeads.Select(p => new GitHubBranch { Name = p.Key, Commit = new GitHubBranchCommit { Sha = p.Value } }).ToList();
        return Task.FromResult(list);
    }

    public Task<GitHubTree> GetTreeAsync(string token, string owner, string repo, string treeShaOrRef, bool recursive, CancellationToken ct)
    {
        Calls.Add("GetTree");
        var state = GetState(owner, repo);
        if (!state.HeadBranch.TryGetValue(treeShaOrRef, out var branch))
        {
            throw new UploadException("not_found", "Not Found");
        }

        var tree = new GitHubTree
        {
            Sha = "tree:" + treeShaOrRef,
            Truncated = false,
            Tree = state.Branches[branch].Select(p => new GitHubTreeEntry { Path = p.Key, Type = "blob", Sha = p.Value.Sha, Size = p.Value.Bytes.Length }).ToList(),
        };
        return Task.FromResult(tree);
    }

    public Task<GitHubContentFile?> GetFileAsync(string token, string owner, string repo, string path, string gitRef, CancellationToken ct)
    {
        Calls.Add("GetFile");
        var state = GetState(owner, repo);
        if (!state.Branches.TryGetValue(gitRef, out var files) || !files.TryGetValue(path, out var file))
        {
            return Task.FromResult<GitHubContentFile?>(null);
        }

        return Task.FromResult<GitHubContentFile?>(new GitHubContentFile
        {
            Name = path[(path.LastIndexOf('/') + 1)..],
            Path = path,
            Sha = file.Sha,
            Size = file.Bytes.Length,
            Type = "file",
            Encoding = "base64",
            Content = Convert.ToBase64String(file.Bytes),
            HtmlUrl = $"https://github.com/{owner}/{repo}/blob/{gitRef}/{path}",
        });
    }

    public Task<GitHubFileCommit> PutFileAsync(string token, string owner, string repo, string path, string base64Content, string message, string branch, string? existingSha, string authorName, string authorEmail, CancellationToken ct)
    {
        Calls.Add("PutFile");
        var state = GetState(owner, repo);
        if (!state.Branches.TryGetValue(branch, out var files))
        {
            throw new UploadException("validation", "Branch not found: " + branch);
        }

        files.TryGetValue(path, out var existing);
        if (existingSha is not null)
        {
            if (existing is null || existing.Sha != existingSha)
            {
                throw new UploadException("conflict", "sha does not match");
            }
        }
        else if (existing is not null)
        {
            throw new UploadException("validation", "Invalid request. \"sha\" wasn't supplied.");
        }

        var bytes = Convert.FromBase64String(base64Content);
        var action = existingSha is null ? "created" : "updated";
        var oldHead = state.BranchHeads[branch];
        var file = new FakeFile { Bytes = bytes, Sha = Sha(bytes) };
        files[path] = file;
        state.Blobs[file.Sha] = bytes.ToArray();
        var commitSha = "commit:" + Guid.NewGuid().ToString("N");
        state.BranchHeads[branch] = commitSha;
        state.HeadBranch[commitSha] = branch;
        state.HeadBranch.Remove(oldHead);
        SaveSnapshot(state, branch);
        Commits.Add(new CommitRecord { Owner = owner, Repo = repo, Branch = branch, Path = path, Action = action, Message = message, AuthorName = authorName, AuthorEmail = authorEmail, CommitSha = commitSha });
        return Task.FromResult(new GitHubFileCommit { Action = action, Path = path, ContentSha = file.Sha, CommitSha = commitSha, CommitHtmlUrl = $"https://github.com/{owner}/{repo}/commit/{commitSha}" });
    }

    public Task<GitHubFileCommit> DeleteFileAsync(string token, string owner, string repo, string path, string sha, string message, string branch, string authorName, string authorEmail, CancellationToken ct)
    {
        Calls.Add("DeleteFile");
        var state = GetState(owner, repo);
        if (!state.Branches.TryGetValue(branch, out var files) || !files.TryGetValue(path, out var existing))
        {
            throw new UploadException("not_found", "Not Found");
        }

        if (existing.Sha != sha)
        {
            throw new UploadException("conflict", "sha does not match");
        }

        var oldHead = state.BranchHeads[branch];
        files.Remove(path);
        var commitSha = "commit:" + Guid.NewGuid().ToString("N");
        state.BranchHeads[branch] = commitSha;
        state.HeadBranch[commitSha] = branch;
        state.HeadBranch.Remove(oldHead);
        SaveSnapshot(state, branch);
        Commits.Add(new CommitRecord { Owner = owner, Repo = repo, Branch = branch, Path = path, Action = "deleted", Message = message, AuthorName = authorName, AuthorEmail = authorEmail, CommitSha = commitSha });
        return Task.FromResult(new GitHubFileCommit { Action = "deleted", Path = path, ContentSha = string.Empty, CommitSha = commitSha, CommitHtmlUrl = $"https://github.com/{owner}/{repo}/commit/{commitSha}" });
    }

    public Task<string> CreateBlobAsync(string token, string owner, string repo, byte[] content, CancellationToken ct)
    {
        Calls.Add("CreateBlob");
        var state = GetState(owner, repo);
        var sha = Sha(content);
        state.Blobs[sha] = content.ToArray();
        return Task.FromResult(sha);
    }

    public async Task<string> CreateBlobFromFileAsync(string token, string owner, string repo, string filePath, Action<long>? onProgress, CancellationToken ct)
    {
        Calls.Add("CreateBlobFromFile");
        var state = GetState(owner, repo);
        var bytes = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);
        // 模拟流式进度：分块报告已读取原始字节数
        for (long done = 0; done < bytes.LongLength; done += 8192)
        {
            onProgress?.Invoke(Math.Min(bytes.LongLength, done + 8192));
        }

        onProgress?.Invoke(bytes.LongLength);
        var sha = Sha(bytes);
        state.Blobs[sha] = bytes;
        return sha;
    }

    public Task<string> CreateTreeAsync(string token, string owner, string repo, string baseTreeSha, IReadOnlyList<GitTreeUploadEntry> entries, CancellationToken ct)
    {
        Calls.Add("CreateTree");
        var state = GetState(owner, repo);
        if (!state.Snapshots.TryGetValue(baseTreeSha, out var baseFiles))
        {
            throw new UploadException("not_found", "Not Found");
        }

        var files = CloneFiles(baseFiles);
        foreach (var entry in entries)
        {
            if (!state.Blobs.TryGetValue(entry.Sha, out var bytes))
            {
                throw new UploadException("validation", "blob missing: " + entry.Sha);
            }

            files[entry.Path] = new FakeFile { Bytes = bytes.ToArray(), Sha = entry.Sha };
        }

        var treeSha = "tree:" + Guid.NewGuid().ToString("N");
        state.Snapshots[treeSha] = files;
        return Task.FromResult(treeSha);
    }

    public Task<string> CreateCommitAsync(string token, string owner, string repo, string message, string treeSha, string parentSha, string authorName, string authorEmail, CancellationToken ct)
    {
        Calls.Add("CreateCommit");
        var state = GetState(owner, repo);
        if (!state.Snapshots.ContainsKey(treeSha))
        {
            throw new UploadException("validation", "tree missing");
        }

        var commitSha = "commit:" + Guid.NewGuid().ToString("N");
        _pendingCommits[commitSha] = new PendingCommit { Owner = owner, Repo = repo, TreeSha = treeSha, ParentSha = parentSha, Message = message, AuthorName = authorName, AuthorEmail = authorEmail };
        return Task.FromResult(commitSha);
    }

    public Task UpdateRefAsync(string token, string owner, string repo, string branch, string commitSha, CancellationToken ct)
    {
        Calls.Add("UpdateRef");
        var state = GetState(owner, repo);
        if (!_pendingCommits.TryGetValue(commitSha, out var pending) || !string.Equals(pending.Owner, owner, StringComparison.OrdinalIgnoreCase) || !string.Equals(pending.Repo, repo, StringComparison.OrdinalIgnoreCase))
        {
            throw new UploadException("validation", "Object does not exist");
        }

        if (!state.Branches.ContainsKey(branch))
        {
            throw new UploadException("not_found", "Branch not found");
        }

        if (!string.Equals(pending.ParentSha, state.BranchHeads[branch], StringComparison.Ordinal))
        {
            throw new UploadException("validation", "Update is not a fast forward");
        }

        var oldHead = state.BranchHeads[branch];
        state.Branches[branch] = CloneFiles(state.Snapshots[pending.TreeSha]);
        state.BranchHeads[branch] = commitSha;
        state.HeadBranch[commitSha] = branch;
        state.HeadBranch.Remove(oldHead);
        state.Snapshots["tree:" + commitSha] = CloneFiles(state.Branches[branch]);
        Commits.Add(new CommitRecord { Owner = owner, Repo = repo, Branch = branch, Path = string.Empty, Action = "upload", Message = pending.Message, AuthorName = pending.AuthorName, AuthorEmail = pending.AuthorEmail, CommitSha = commitSha });
        _pendingCommits.Remove(commitSha);
        return Task.CompletedTask;
    }

    public Task<LfsBatchResponse> LfsBatchUploadAsync(string token, string owner, string repo, IReadOnlyList<LfsObjectSpec> objects, CancellationToken ct)
    {
        Calls.Add("LfsBatch");
        GetState(owner, repo);
        var response = new LfsBatchResponse { Transfer = "basic" };
        foreach (var o in objects)
        {
            if (LfsObjects.ContainsKey(o.Oid))
            {
                // 已存在的对象无需重复上传，GitHub 会省略 actions。
                response.Objects.Add(new LfsBatchResponseObject { Oid = o.Oid, Size = o.Size });
                continue;
            }

            var href = "https://lfs.fake/upload/" + o.Oid;
            _lfsHrefToOid[href] = o.Oid;
            response.Objects.Add(new LfsBatchResponseObject
            {
                Oid = o.Oid,
                Size = o.Size,
                Actions = new LfsActions
                {
                    Upload = new LfsUploadAction
                    {
                        Href = href,
                        Header = new Dictionary<string, string> { ["Authorization"] = "RemoteAuth mock", ["Content-Type"] = "application/octet-stream" },
                    },
                },
            });
        }

        return Task.FromResult(response);
    }

    public async Task LfsUploadObjectAsync(LfsUploadAction action, string filePath, Action<long>? onProgress, CancellationToken ct)
    {
        Calls.Add("LfsUpload");
        if (!_lfsHrefToOid.TryGetValue(action.Href, out var oid))
        {
            throw new UploadException("lfs_failed", "unknown LFS upload href");
        }

        var bytes = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);
        if (Sha(bytes) != oid)
        {
            throw new UploadException("lfs_failed", "LFS object sha mismatch");
        }

        for (long done = 0; done < bytes.LongLength; done += 8192)
        {
            onProgress?.Invoke(Math.Min(bytes.LongLength, done + 8192));
        }

        LfsObjects[oid] = bytes;
    }

    public async Task DownloadBlobToFileAsync(string token, string owner, string repo, string blobSha, Stream destination, Action<long>? onProgress, CancellationToken ct)
    {
        Calls.Add("DownloadBlob");
        var state = GetState(owner, repo);
        if (!state.Blobs.TryGetValue(blobSha, out var bytes))
        {
            throw new UploadException("not_found", "blob not found: " + blobSha);
        }

        const int chunk = 8192;
        for (var offset = 0; offset < bytes.Length; offset += chunk)
        {
            ct.ThrowIfCancellationRequested();
            var count = Math.Min(chunk, bytes.Length - offset);
            await destination.WriteAsync(bytes.AsMemory(offset, count), ct).ConfigureAwait(false);
            onProgress?.Invoke(offset + count);
        }

        await destination.FlushAsync(ct).ConfigureAwait(false);
    }

    public Task<LfsBatchResponse> LfsBatchDownloadAsync(string token, string owner, string repo, IReadOnlyList<LfsObjectSpec> objects, CancellationToken ct)
    {
        Calls.Add("LfsBatchDownload");
        GetState(owner, repo);
        var response = new LfsBatchResponse { Transfer = "basic" };
        foreach (var o in objects)
        {
            if (LfsObjects.ContainsKey(o.Oid))
            {
                response.Objects.Add(new LfsBatchResponseObject
                {
                    Oid = o.Oid,
                    Size = o.Size,
                    Actions = new LfsActions
                    {
                        Download = new LfsUploadAction
                        {
                            Href = "https://lfs.fake/download/" + o.Oid,
                            Header = new Dictionary<string, string> { ["Authorization"] = "RemoteAuth download-token" },
                        },
                    },
                });
            }
            else
            {
                response.Objects.Add(new LfsBatchResponseObject { Oid = o.Oid, Size = o.Size, Error = new LfsError { Code = 404, Message = "object not found" } });
            }
        }

        return Task.FromResult(response);
    }

    public async Task LfsDownloadObjectAsync(LfsUploadAction action, Stream destination, Action<long>? onProgress, CancellationToken ct)
    {
        Calls.Add("LfsDownload");
        const string prefix = "https://lfs.fake/download/";
        if (!action.Href.StartsWith(prefix, StringComparison.Ordinal) || !LfsObjects.TryGetValue(action.Href[prefix.Length..], out var bytes))
        {
            throw new UploadException("lfs_failed", "unknown LFS download href");
        }

        const int chunk = 8192;
        for (var offset = 0; offset < bytes.Length; offset += chunk)
        {
            ct.ThrowIfCancellationRequested();
            var count = Math.Min(chunk, bytes.Length - offset);
            await destination.WriteAsync(bytes.AsMemory(offset, count), ct).ConfigureAwait(false);
            onProgress?.Invoke(offset + count);
        }

        await destination.FlushAsync(ct).ConfigureAwait(false);
    }

    public Task<List<GitHubRepo>> ListRepositoriesAsync(string token, CancellationToken ct)
    {
        Calls.Add("ListRepositories");
        return Task.FromResult(_repos.Values.Select(s => s.Repo).OrderByDescending(r => r.FullName, StringComparer.OrdinalIgnoreCase).ToList());
    }

    public Task<GitHubRepo> UpdateRepoAsync(string token, string owner, string repo, IDictionary<string, object?> fields, CancellationToken ct)
    {
        Calls.Add("UpdateRepo");
        if (FailUpdateWithPermission)
        {
            throw new UploadException("permission", "Resource not accessible by personal access token");
        }

        var state = GetState(owner, repo);
        if (fields.TryGetValue("description", out var d)) state.Repo.Description = d as string;
        if (fields.TryGetValue("homepage", out var h)) state.Repo.Homepage = h as string;
        if (fields.TryGetValue("private", out var p) && p is bool priv) state.Repo.Private = priv;
        if (fields.TryGetValue("archived", out var a) && a is bool arch) state.Repo.Archived = arch;
        return Task.FromResult(state.Repo);
    }

    public Task DeleteRepoAsync(string token, string owner, string repo, CancellationToken ct)
    {
        Calls.Add("DeleteRepo");
        if (FailDeleteWithPermission)
        {
            throw new UploadException("permission", "Resource not accessible by personal access token");
        }

        var state = GetState(owner, repo);
        _repos.Remove(Key(owner, repo));
        return Task.CompletedTask;
    }

    public Task<GitHubBranch> CreateBranchAsync(string token, string owner, string repo, string branchName, string fromSha, CancellationToken ct)
    {
        Calls.Add("CreateBranch");
        var state = GetState(owner, repo);
        if (state.Branches.ContainsKey(branchName))
        {
            throw new UploadException("validation", "Reference already exists");
        }

        if (!state.HeadBranch.TryGetValue(fromSha, out var fromBranch))
        {
            throw new UploadException("validation", "Object does not exist");
        }

        AddBranch(owner, repo, branchName, fromBranch);
        var head = state.BranchHeads[branchName];
        return Task.FromResult(new GitHubBranch { Name = branchName, Commit = new GitHubBranchCommit { Sha = head } });
    }

    public Task DeleteBranchAsync(string token, string owner, string repo, string branchName, CancellationToken ct)
    {
        Calls.Add("DeleteBranch");
        var state = GetState(owner, repo);
        if (!state.Branches.ContainsKey(branchName))
        {
            throw new UploadException("validation", "Reference does not exist");
        }

        state.Branches.Remove(branchName);
        var head = state.BranchHeads[branchName];
        state.HeadBranch.Remove(head);
        state.BranchHeads.Remove(branchName);
        return Task.CompletedTask;
    }

    public Task<List<GitHubRelease>> ListReleasesAsync(string token, string owner, string repo, CancellationToken ct)
    {
        Calls.Add("ListReleases");
        return Task.FromResult(GetState(owner, repo).Releases.OrderByDescending(r => r.Id).ToList());
    }

    public Task<GitHubRelease> CreateReleaseAsync(string token, string owner, string repo, string tag, string name, string body, bool draft, bool prerelease, CancellationToken ct)
    {
        Calls.Add("CreateRelease");
        var state = GetState(owner, repo);
        if (state.Releases.Any(r => string.Equals(r.TagName, tag, StringComparison.Ordinal)))
        {
            throw new UploadException("validation", "Validation Failed: already_exists");
        }

        var release = new GitHubRelease { Id = ++_nextId, TagName = tag, Name = string.IsNullOrWhiteSpace(name) ? tag : name, Body = body, Draft = draft, Prerelease = prerelease, HtmlUrl = $"https://github.com/{owner}/{repo}/releases/tag/{tag}" };
        state.Releases.Add(release);
        return Task.FromResult(release);
    }

    public Task<GitHubRelease> UpdateReleaseAsync(string token, string owner, string repo, long releaseId, IDictionary<string, object?> fields, CancellationToken ct)
    {
        Calls.Add("UpdateRelease");
        var state = GetState(owner, repo);
        var release = state.Releases.FirstOrDefault(r => r.Id == releaseId) ?? throw new UploadException("not_found", "Not Found");
        if (fields.TryGetValue("tag_name", out var t) && t is string tag) release.TagName = tag;
        if (fields.TryGetValue("name", out var n)) release.Name = n as string;
        if (fields.TryGetValue("body", out var b)) release.Body = b as string;
        if (fields.TryGetValue("draft", out var d) && d is bool draft) release.Draft = draft;
        if (fields.TryGetValue("prerelease", out var p) && p is bool pre) release.Prerelease = pre;
        return Task.FromResult(release);
    }

    public Task DeleteReleaseAsync(string token, string owner, string repo, long releaseId, CancellationToken ct)
    {
        Calls.Add("DeleteRelease");
        var state = GetState(owner, repo);
        var release = state.Releases.FirstOrDefault(r => r.Id == releaseId) ?? throw new UploadException("not_found", "Not Found");
        state.Releases.Remove(release);
        return Task.CompletedTask;
    }

    public Task DeleteReleaseAssetAsync(string token, string owner, string repo, long assetId, CancellationToken ct)
    {
        Calls.Add("DeleteReleaseAsset");
        var state = GetState(owner, repo);
        foreach (var release in state.Releases)
        {
            var asset = release.Assets.FirstOrDefault(a => a.Id == assetId);
            if (asset is not null)
            {
                release.Assets.Remove(asset);
                return Task.CompletedTask;
            }
        }

        throw new UploadException("not_found", "Not Found");
    }

    // ───────── GitHub 工作台（Tag / 提交 / Issue / PR / Actions / Star / Fork）测试实现 ─────────
    public bool IsStarred { get; set; }
    public List<GitHubTag> Tags { get; } = new();
    public List<GitHubCommitInfo> WorkbenchCommits { get; } = new();
    public List<GitHubCommitFile> WorkbenchCommitFiles { get; } = new();
    public GitHubCompareResult NextCompare { get; set; } = new();
    public List<GitHubIssue> Issues { get; } = new();
    public List<GitHubIssueComment> IssueComments { get; } = new();
    public List<GitHubPullRequest> PullRequests { get; } = new();
    public List<GitHubPullFile> PullFiles { get; } = new();
    public List<GitHubWorkflowRun> WorkflowRuns { get; } = new();
    private int _nextIssueNumber = 1;
    private int _nextPullNumber = 1;
    private long _nextCommentId = 9000;

    public Task<bool> IsStarredAsync(string token, string owner, string repo, CancellationToken ct) { Calls.Add("IsStarred"); return Task.FromResult(IsStarred); }

    public Task SetStarredAsync(string token, string owner, string repo, bool starred, CancellationToken ct)
    {
        Calls.Add(starred ? "Star" : "Unstar");
        IsStarred = starred;
        return Task.CompletedTask;
    }

    public Task<GitHubRepo> ForkRepoAsync(string token, string owner, string repo, CancellationToken ct)
    {
        Calls.Add("Fork");
        var source = GetState(owner, repo).Repo;
        var forkName = repo + "-fork";
        var fork = new GitHubRepo { Id = ++_nextId, Name = forkName, FullName = "tester/" + forkName, HtmlUrl = $"https://github.com/tester/{forkName}", DefaultBranch = source.DefaultBranch, Fork = true, Owner = new GitHubOwner { Login = "tester", Type = "User" } };
        _repos[Key("tester", forkName)] = new RepoState { Repo = fork };
        return Task.FromResult(fork);
    }

    public Task<List<GitHubTag>> ListTagsAsync(string token, string owner, string repo, CancellationToken ct)
    {
        Calls.Add("ListTags");
        GetState(owner, repo);
        return Task.FromResult(Tags.ToList());
    }

    public Task<GitHubTag> CreateTagAsync(string token, string owner, string repo, string tagName, string? fromRef, CancellationToken ct)
    {
        Calls.Add("CreateTag");
        GetState(owner, repo);
        if (Tags.Any(t => t.Name == tagName)) throw new UploadException("validation", "Reference already exists");
        var sha = string.IsNullOrWhiteSpace(fromRef) ? "headsha" : fromRef.Trim();
        var tag = new GitHubTag { Name = tagName, Commit = new GitHubBranchCommit { Sha = sha } };
        Tags.Add(tag);
        return Task.FromResult(tag);
    }

    public Task DeleteTagAsync(string token, string owner, string repo, string tagName, CancellationToken ct)
    {
        Calls.Add("DeleteTag");
        GetState(owner, repo);
        var tag = Tags.FirstOrDefault(t => t.Name == tagName) ?? throw new UploadException("not_found", "Not Found");
        Tags.Remove(tag);
        return Task.CompletedTask;
    }

    public Task<List<GitHubCommitInfo>> ListCommitsAsync(string token, string owner, string repo, string? sha, string? path, int perPage, int page, CancellationToken ct)
    {
        Calls.Add("ListCommits:" + (sha ?? "default") + ":" + (path ?? ""));
        GetState(owner, repo);
        return Task.FromResult(WorkbenchCommits.ToList());
    }

    public Task<GitHubCommitDetail> GetCommitAsync(string token, string owner, string repo, string sha, CancellationToken ct)
    {
        Calls.Add("GetCommit:" + sha);
        GetState(owner, repo);
        var info = WorkbenchCommits.FirstOrDefault(c => c.Sha == sha) ?? new GitHubCommitInfo { Sha = sha, Message = "提交 " + sha };
        return Task.FromResult(new GitHubCommitDetail { Info = info, Files = WorkbenchCommitFiles.ToList() });
    }

    public Task<GitHubCompareResult> CompareCommitsAsync(string token, string owner, string repo, string baseRef, string headRef, CancellationToken ct)
    {
        Calls.Add("Compare:" + baseRef + "..." + headRef);
        GetState(owner, repo);
        return Task.FromResult(NextCompare);
    }

    public Task<List<GitHubIssue>> ListIssuesAsync(string token, string owner, string repo, string state, int page, CancellationToken ct)
    {
        Calls.Add("ListIssues:" + state + ":page" + page);
        GetState(owner, repo);
        return Task.FromResult(Issues.Where(i => state == "all" || string.Equals(i.State, state, StringComparison.OrdinalIgnoreCase)).ToList());
    }

    public Task<GitHubIssue> CreateIssueAsync(string token, string owner, string repo, string title, string body, CancellationToken ct)
    {
        Calls.Add("CreateIssue");
        GetState(owner, repo);
        if (string.IsNullOrWhiteSpace(title)) throw new UploadException("invalid_args", "title required");
        var issue = new GitHubIssue { Id = ++_nextId, Number = _nextIssueNumber++, Title = title, Body = body, State = "open", HtmlUrl = $"https://github.com/{owner}/{repo}/issues/{_nextIssueNumber}", CreatedAt = DateTimeOffset.UtcNow };
        Issues.Add(issue);
        return Task.FromResult(issue);
    }

    public Task<GitHubIssue> UpdateIssueAsync(string token, string owner, string repo, int number, string? title, string? body, string? state, CancellationToken ct)
    {
        Calls.Add("UpdateIssue:" + number);
        GetState(owner, repo);
        var issue = Issues.FirstOrDefault(i => i.Number == number) ?? throw new UploadException("not_found", "Not Found");
        if (title is not null) issue.Title = title;
        if (body is not null) issue.Body = body;
        if (state is not null) issue.State = state;
        return Task.FromResult(issue);
    }

    public Task<List<GitHubIssueComment>> ListIssueCommentsAsync(string token, string owner, string repo, int number, CancellationToken ct)
    {
        Calls.Add("ListIssueComments:" + number);
        GetState(owner, repo);
        return Task.FromResult(IssueComments.ToList());
    }

    public Task<GitHubIssueComment> AddIssueCommentAsync(string token, string owner, string repo, int number, string body, CancellationToken ct)
    {
        Calls.Add("AddIssueComment:" + number);
        GetState(owner, repo);
        if (string.IsNullOrWhiteSpace(body)) throw new UploadException("invalid_args", "body required");
        var comment = new GitHubIssueComment { Id = ++_nextCommentId, Body = body, UserLogin = "tester", HtmlUrl = $"https://github.com/{owner}/{repo}/issues/{number}#issuecomment-{_nextCommentId}", CreatedAt = DateTimeOffset.UtcNow };
        IssueComments.Add(comment);
        return Task.FromResult(comment);
    }

    public Task<List<GitHubPullRequest>> ListPullRequestsAsync(string token, string owner, string repo, string state, int page, CancellationToken ct)
    {
        Calls.Add("ListPulls:" + state + ":page" + page);
        GetState(owner, repo);
        return Task.FromResult(PullRequests.Where(p => state == "all" || string.Equals(p.State, state, StringComparison.OrdinalIgnoreCase)).ToList());
    }

    public Task<GitHubPullRequest> CreatePullRequestAsync(string token, string owner, string repo, string title, string head, string baseRef, string body, bool draft, CancellationToken ct)
    {
        Calls.Add("CreatePull");
        GetState(owner, repo);
        var pr = new GitHubPullRequest { Id = ++_nextId, Number = _nextPullNumber++, Title = title, Body = body, State = "open", Draft = draft, HeadRef = head, BaseRef = baseRef, HtmlUrl = $"https://github.com/{owner}/{repo}/pull/{_nextPullNumber}" };
        PullRequests.Add(pr);
        return Task.FromResult(pr);
    }

    public Task<GitHubPullRequest> UpdatePullRequestAsync(string token, string owner, string repo, int number, string? title, string? body, string? state, CancellationToken ct)
    {
        Calls.Add("UpdatePull:" + number);
        GetState(owner, repo);
        var pr = PullRequests.FirstOrDefault(p => p.Number == number) ?? throw new UploadException("not_found", "Not Found");
        if (title is not null) pr.Title = title;
        if (body is not null) pr.Body = body;
        if (state is not null) pr.State = state;
        return Task.FromResult(pr);
    }

    public Task<GitHubMergeResult> MergePullRequestAsync(string token, string owner, string repo, int number, string? commitTitle, string? commitMessage, string method, CancellationToken ct)
    {
        Calls.Add("MergePull:" + number + ":" + method);
        GetState(owner, repo);
        var pr = PullRequests.FirstOrDefault(p => p.Number == number) ?? throw new UploadException("not_found", "Not Found");
        pr.Merged = true;
        pr.State = "closed";
        pr.MergedAt = DateTimeOffset.UtcNow;
        return Task.FromResult(new GitHubMergeResult { Sha = "merge" + number, Merged = true, Message = "Pull Request successfully merged" });
    }

    public Task<List<GitHubPullFile>> ListPullRequestFilesAsync(string token, string owner, string repo, int number, CancellationToken ct)
    {
        Calls.Add("PullFiles:" + number);
        GetState(owner, repo);
        return Task.FromResult(PullFiles.ToList());
    }

    public Task<List<GitHubWorkflowRun>> ListWorkflowRunsAsync(string token, string owner, string repo, int page, CancellationToken ct)
    {
        Calls.Add("ListRuns:page" + page);
        GetState(owner, repo);
        return Task.FromResult(WorkflowRuns.ToList());
    }

    public Task RerunWorkflowRunAsync(string token, string owner, string repo, long runId, CancellationToken ct)
    {
        Calls.Add("Rerun:" + runId);
        GetState(owner, repo);
        return Task.CompletedTask;
    }

    public Task CancelWorkflowRunAsync(string token, string owner, string repo, long runId, CancellationToken ct)
    {
        Calls.Add("CancelRun:" + runId);
        GetState(owner, repo);
        return Task.CompletedTask;
    }

    public List<GitHubLabel> Labels { get; } = new();
    public Dictionary<int, List<string>> IssueLabelMap { get; } = new();

    public Task<List<GitHubLabel>> ListLabelsAsync(string token, string owner, string repo, CancellationToken ct)
    {
        Calls.Add("ListLabels");
        GetState(owner, repo);
        return Task.FromResult(Labels.ToList());
    }

    public Task<GitHubLabel> CreateLabelAsync(string token, string owner, string repo, string name, string color, string? description, CancellationToken ct)
    {
        Calls.Add("CreateLabel:" + name);
        GetState(owner, repo);
        if (Labels.Any(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase))) throw new UploadException("validation", "already_exists");
        var label = new GitHubLabel { Name = name, Color = color.TrimStart('#'), Description = description };
        Labels.Add(label);
        return Task.FromResult(label);
    }

    public Task<GitHubLabel> UpdateLabelAsync(string token, string owner, string repo, string name, string? newName, string? color, string? description, CancellationToken ct)
    {
        Calls.Add("UpdateLabel:" + name);
        GetState(owner, repo);
        var label = Labels.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)) ?? throw new UploadException("not_found", "Not Found");
        if (newName is not null) label.Name = newName;
        if (color is not null) label.Color = color.TrimStart('#');
        if (description is not null) label.Description = description;
        return Task.FromResult(label);
    }

    public Task DeleteLabelAsync(string token, string owner, string repo, string name, CancellationToken ct)
    {
        Calls.Add("DeleteLabel:" + name);
        GetState(owner, repo);
        var label = Labels.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase)) ?? throw new UploadException("not_found", "Not Found");
        Labels.Remove(label);
        return Task.CompletedTask;
    }

    public Task<List<GitHubLabel>> ListIssueLabelsAsync(string token, string owner, string repo, int number, CancellationToken ct)
    {
        Calls.Add("ListIssueLabels:" + number);
        GetState(owner, repo);
        var names = IssueLabelMap.TryGetValue(number, out var list) ? list : new List<string>();
        return Task.FromResult(names.Select(n => Labels.FirstOrDefault(l => l.Name == n) ?? new GitHubLabel { Name = n }).ToList());
    }

    public Task<List<GitHubLabel>> AddIssueLabelsAsync(string token, string owner, string repo, int number, IReadOnlyList<string> labels, CancellationToken ct)
    {
        Calls.Add("AddIssueLabels:" + number + ":" + string.Join(",", labels));
        GetState(owner, repo);
        var issue = Issues.FirstOrDefault(i => i.Number == number) ?? throw new UploadException("not_found", "Not Found");
        if (!IssueLabelMap.TryGetValue(number, out var list)) { list = new List<string>(); IssueLabelMap[number] = list; }
        foreach (var name in labels.Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            if (!Labels.Any(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase))) throw new UploadException("validation", "label does not exist: " + name);
            if (!list.Contains(name, StringComparer.OrdinalIgnoreCase)) list.Add(name);
        }
        issue.Labels = list.ToList();
        return Task.FromResult(list.Select(n => Labels.First(l => string.Equals(l.Name, n, StringComparison.OrdinalIgnoreCase))).ToList());
    }

    public Task<List<GitHubLabel>> RemoveIssueLabelAsync(string token, string owner, string repo, int number, string name, CancellationToken ct)
    {
        Calls.Add("RemoveIssueLabel:" + number + ":" + name);
        GetState(owner, repo);
        var issue = Issues.FirstOrDefault(i => i.Number == number) ?? throw new UploadException("not_found", "Not Found");
        if (!IssueLabelMap.TryGetValue(number, out var list)) { list = new List<string>(); IssueLabelMap[number] = list; }
        list.RemoveAll(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        issue.Labels = list.ToList();
        return Task.FromResult(list.Select(n => Labels.First(l => string.Equals(l.Name, n, StringComparison.OrdinalIgnoreCase))).ToList());
    }
}
