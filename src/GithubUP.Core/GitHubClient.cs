using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GithubUP.Core;

public sealed class GitHubUser
{
    [JsonPropertyName("login")] public string Login { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("html_url")] public string HtmlUrl { get; set; } = string.Empty;
}

public sealed class GitHubRepo
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("full_name")] public string FullName { get; set; } = string.Empty;
    [JsonPropertyName("html_url")] public string HtmlUrl { get; set; } = string.Empty;
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("homepage")] public string? Homepage { get; set; }
    [JsonPropertyName("archived")] public bool Archived { get; set; }
    [JsonPropertyName("private")] public bool Private { get; set; }
    [JsonPropertyName("fork")] public bool Fork { get; set; }
    [JsonPropertyName("visibility")] public string? Visibility { get; set; }
    [JsonPropertyName("updated_at")] public DateTimeOffset? UpdatedAt { get; set; }
    [JsonPropertyName("permissions")] public GitHubRepoPermissions? Permissions { get; set; }
    [JsonPropertyName("default_branch")] public string DefaultBranch { get; set; } = "main";
    [JsonPropertyName("owner")] public GitHubOwner? Owner { get; set; }
}

public sealed class GitHubRepoPermissions
{
    [JsonPropertyName("admin")] public bool Admin { get; set; }
    [JsonPropertyName("maintain")] public bool Maintain { get; set; }
    [JsonPropertyName("push")] public bool Push { get; set; }
    [JsonPropertyName("triage")] public bool Triage { get; set; }
    [JsonPropertyName("pull")] public bool Pull { get; set; }
}

public sealed class GitHubOwner
{
    [JsonPropertyName("login")] public string Login { get; set; } = string.Empty;
    [JsonPropertyName("type")] public string Type { get; set; } = string.Empty;
}

public sealed class GitHubRelease
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("tag_name")] public string TagName { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("html_url")] public string HtmlUrl { get; set; } = string.Empty;
    [JsonPropertyName("upload_url")] public string UploadUrl { get; set; } = string.Empty;
    [JsonPropertyName("assets_url")] public string AssetsUrl { get; set; } = string.Empty;
    [JsonPropertyName("body")] public string? Body { get; set; }
    [JsonPropertyName("draft")] public bool Draft { get; set; }
    [JsonPropertyName("prerelease")] public bool Prerelease { get; set; }
    [JsonPropertyName("target_commitish")] public string? TargetCommitish { get; set; }
    [JsonPropertyName("created_at")] public DateTimeOffset? CreatedAt { get; set; }
    [JsonPropertyName("published_at")] public DateTimeOffset? PublishedAt { get; set; }
    [JsonPropertyName("assets")] public List<GitHubAsset> Assets { get; set; } = new();
}

public sealed class GitHubAsset
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("browser_download_url")] public string? BrowserDownloadUrl { get; set; }
}

public sealed class GitHubBranchCommit
{
    [JsonPropertyName("sha")] public string Sha { get; set; } = string.Empty;
}

public sealed class GitHubBranch
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("commit")] public GitHubBranchCommit? Commit { get; set; }
}

public sealed class GitHubTreeEntry
{
    [JsonPropertyName("path")] public string Path { get; set; } = string.Empty;
    [JsonPropertyName("mode")] public string Mode { get; set; } = string.Empty;
    [JsonPropertyName("type")] public string Type { get; set; } = string.Empty;
    [JsonPropertyName("sha")] public string Sha { get; set; } = string.Empty;
    [JsonPropertyName("size")] public long Size { get; set; }
}

public sealed class GitHubTree
{
    [JsonPropertyName("sha")] public string Sha { get; set; } = string.Empty;
    [JsonPropertyName("truncated")] public bool Truncated { get; set; }
    [JsonPropertyName("tree")] public List<GitHubTreeEntry> Tree { get; set; } = new();
}

public sealed class GitHubContentFile
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("path")] public string Path { get; set; } = string.Empty;
    [JsonPropertyName("sha")] public string Sha { get; set; } = string.Empty;
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("encoding")] public string? Encoding { get; set; }
    [JsonPropertyName("content")] public string? Content { get; set; }
    [JsonPropertyName("type")] public string Type { get; set; } = string.Empty;
    [JsonPropertyName("download_url")] public string? DownloadUrl { get; set; }
    [JsonPropertyName("html_url")] public string? HtmlUrl { get; set; }
}

public sealed class GitHubFileCommit
{
    public string Action { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string ContentSha { get; set; } = string.Empty;
    public string CommitSha { get; set; } = string.Empty;
    public string? CommitHtmlUrl { get; set; }
}

public sealed class LfsObjectSpec
{
    [JsonPropertyName("oid")] public string Oid { get; set; } = string.Empty;
    [JsonPropertyName("size")] public long Size { get; set; }
}

public sealed class LfsUploadAction
{
    [JsonPropertyName("href")] public string Href { get; set; } = string.Empty;
    [JsonPropertyName("header")] public Dictionary<string, string> Header { get; set; } = new();
}

public sealed class LfsActions
{
    [JsonPropertyName("upload")] public LfsUploadAction? Upload { get; set; }
    [JsonPropertyName("download")] public LfsUploadAction? Download { get; set; }
}

public sealed class LfsError
{
    [JsonPropertyName("code")] public int Code { get; set; }
    [JsonPropertyName("message")] public string? Message { get; set; }
}

public sealed class LfsBatchResponseObject
{
    [JsonPropertyName("oid")] public string Oid { get; set; } = string.Empty;
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("actions")] public LfsActions? Actions { get; set; }
    [JsonPropertyName("error")] public LfsError? Error { get; set; }
}

public sealed class LfsBatchResponse
{
    [JsonPropertyName("transfer")] public string? Transfer { get; set; }
    [JsonPropertyName("objects")] public List<LfsBatchResponseObject> Objects { get; set; } = new();
}

/// <summary>仓库浏览与图形化编辑所需的只读/写入接口（Contents 与 Git Trees）。</summary>
public interface IGitHubRepositoryApi
{
    Task<GitHubRepo?> GetRepoAsync(string token, string owner, string repo, CancellationToken ct);
    Task<List<GitHubBranch>> GetBranchesAsync(string token, string owner, string repo, CancellationToken ct);
    Task<GitHubTree> GetTreeAsync(string token, string owner, string repo, string treeShaOrRef, bool recursive, CancellationToken ct);
    Task<GitHubContentFile?> GetFileAsync(string token, string owner, string repo, string path, string gitRef, CancellationToken ct);
    Task<GitHubFileCommit> PutFileAsync(string token, string owner, string repo, string path, string base64Content, string message, string branch, string? existingSha, string authorName, string authorEmail, CancellationToken ct);
    Task<GitHubFileCommit> DeleteFileAsync(string token, string owner, string repo, string path, string sha, string message, string branch, string authorName, string authorEmail, CancellationToken ct);
    // Git Data API：一次上传多个文件/文件夹只生成一个提交。
    Task<string> CreateBlobAsync(string token, string owner, string repo, byte[] content, CancellationToken ct);
    /// <summary>流式读取本地文件并以 base64 JSON 上传为 Git blob（支持到 100 MiB，不把整个文件读进内存，不套用普通 API 的 45 秒超时）。</summary>
    Task<string> CreateBlobFromFileAsync(string token, string owner, string repo, string filePath, Action<long>? onProgress, CancellationToken ct);
    Task<string> CreateTreeAsync(string token, string owner, string repo, string baseTreeSha, IReadOnlyList<GitTreeUploadEntry> entries, CancellationToken ct);
    Task<string> CreateCommitAsync(string token, string owner, string repo, string message, string treeSha, string parentSha, string authorName, string authorEmail, CancellationToken ct);
    Task UpdateRefAsync(string token, string owner, string repo, string branch, string commitSha, CancellationToken ct);
    /// <summary>Git LFS Batch API：为大于 100 MiB 的文件申请上传地址。</summary>
    Task<LfsBatchResponse> LfsBatchUploadAsync(string token, string owner, string repo, IReadOnlyList<LfsObjectSpec> objects, CancellationToken ct);
    /// <summary>把本地文件流式 PUT 到 LFS Batch 返回的上传地址。</summary>
    Task LfsUploadObjectAsync(LfsUploadAction action, string filePath, Action<long>? onProgress, CancellationToken ct);
    /// <summary>把仓库中的 Git blob 原样流式下载到目标流（支持最大 100 MiB 的普通文件，不占内存）。</summary>
    Task DownloadBlobToFileAsync(string token, string owner, string repo, string blobSha, Stream destination, Action<long>? onProgress, CancellationToken ct);
    /// <summary>Git LFS Batch API：为下载 LFS 对象申请下载地址。</summary>
    Task<LfsBatchResponse> LfsBatchDownloadAsync(string token, string owner, string repo, IReadOnlyList<LfsObjectSpec> objects, CancellationToken ct);
    /// <summary>把 LFS 对象流式下载到目标流。</summary>
    Task LfsDownloadObjectAsync(LfsUploadAction action, Stream destination, Action<long>? onProgress, CancellationToken ct);
}

public sealed class GitTreeUploadEntry
{
    public string Path { get; set; } = string.Empty;
    public string Sha { get; set; } = string.Empty;
    public string Mode { get; set; } = "100644";
}

/// <summary>仓库设置、分支与 Release 管理所需的扩展接口。</summary>
public interface IGitHubAdminApi : IGitHubRepositoryApi
{
    /// <summary>当前账号可访问的仓库（含自己的、协作者与组织成员仓库，含私人仓库），按最近更新排序。</summary>
    Task<List<GitHubRepo>> ListRepositoriesAsync(string token, CancellationToken ct);
    Task<GitHubRepo> UpdateRepoAsync(string token, string owner, string repo, IDictionary<string, object?> fields, CancellationToken ct);
    Task DeleteRepoAsync(string token, string owner, string repo, CancellationToken ct);
    Task<GitHubBranch> CreateBranchAsync(string token, string owner, string repo, string branchName, string fromSha, CancellationToken ct);
    Task DeleteBranchAsync(string token, string owner, string repo, string branchName, CancellationToken ct);
    Task<List<GitHubRelease>> ListReleasesAsync(string token, string owner, string repo, CancellationToken ct);
    Task<GitHubRelease> CreateReleaseAsync(string token, string owner, string repo, string tag, string name, string body, bool draft, bool prerelease, CancellationToken ct);
    Task<GitHubRelease> UpdateReleaseAsync(string token, string owner, string repo, long releaseId, IDictionary<string, object?> fields, CancellationToken ct);
    Task DeleteReleaseAsync(string token, string owner, string repo, long releaseId, CancellationToken ct);
    Task DeleteReleaseAssetAsync(string token, string owner, string repo, long assetId, CancellationToken ct);
}

public interface IGitHubApi
{
    Task<GitHubUser> GetUserAsync(string token, CancellationToken ct);
    Task<GitHubRepo?> GetRepoAsync(string token, string owner, string repo, CancellationToken ct);
    Task<GitHubRepo> CreateRepoAsync(string token, string owner, string name, bool isPrivate, bool ownerIsOrganization, CancellationToken ct);
    Task<bool> CanCreateInOrganizationAsync(string token, string organization, CancellationToken ct);
    Task<bool> BranchExistsAsync(string token, string owner, string repo, string branch, CancellationToken ct);
    Task<GitHubRelease?> GetReleaseByTagAsync(string token, string owner, string repo, string tag, CancellationToken ct);
    Task<GitHubRelease> CreateReleaseAsync(string token, string owner, string repo, string tag, CancellationToken ct);
    Task<List<GitHubAsset>> ListReleaseAssetsAsync(string token, string owner, string repo, long releaseId, CancellationToken ct);
    Task DeleteReleaseAssetAsync(string token, string owner, string repo, long assetId, CancellationToken ct);
    Task<GitHubAsset> UploadReleaseAssetAsync(string token, string owner, string repo, long releaseId, string filePath, string assetName, Action<long>? onProgress, CancellationToken ct);
}

/// <summary>GitHub REST 客户端：建仓库、查分支、Release 与分块流式上传。日志里绝不出现令牌。</summary>
public sealed partial class GitHubClient : IGitHubApi, IGitHubRepositoryApi, IGitHubAdminApi, IGitHubWorkbenchApi, IDisposable
{
    private readonly HttpClient _http;
    private readonly string _apiBase;
    private readonly string _uploadBase;
    private readonly string _userAgent;
    private readonly string _lfsBase;
    private readonly bool _ownedByFactory;

    public GitHubClient(HttpClient http, string apiBase = "https://api.github.com", string? uploadBase = null, string userAgent = "GithubUP/" + AppPaths.Version, string? lfsBase = null)
    {
        _http = http;
        _apiBase = apiBase.TrimEnd('/');
        _uploadBase = (uploadBase ?? "https://uploads.github.com").TrimEnd('/');
        _userAgent = userAgent;
        _lfsBase = (lfsBase ?? Environment.GetEnvironmentVariable("GITHUBUP_LFS_BASE") ?? "https://github.com").TrimEnd('/');
        _ownedByFactory = false;
    }

    public static GitHubClient Create(AppSettings settings, string? apiBase = null, string? uploadBase = null)
    {
        var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All };
        switch (settings.ProxyMode)
        {
            case "none":
                handler.UseProxy = false;
                break;
            case "manual":
                if (!Uri.TryCreate(settings.ProxyUrl, UriKind.Absolute, out var proxyUri))
                {
                    throw new UploadException("settings", "手动代理地址无效，请到「设置」页填写形如 http://127.0.0.1:7890 的地址。");
                }

                handler.UseProxy = true;
                handler.Proxy = new WebProxy(proxyUri);
                break;
            default:
                handler.UseProxy = true;
                break;
        }

        var http = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("GithubUP/" + AppPaths.Version);
        return new GitHubClient(
            http,
            apiBase ?? Environment.GetEnvironmentVariable("GITHUBUP_API_BASE") ?? "https://api.github.com",
            uploadBase ?? Environment.GetEnvironmentVariable("GITHUBUP_UPLOAD_BASE") ?? "https://uploads.github.com",
            "GithubUP/" + AppPaths.Version,
            ownsHttp: true);
    }

    private GitHubClient(HttpClient http, string apiBase, string uploadBase, string userAgent, bool ownsHttp)
    {
        _http = http;
        _apiBase = apiBase;
        _uploadBase = uploadBase;
        _userAgent = userAgent;
        _lfsBase = (Environment.GetEnvironmentVariable("GITHUBUP_LFS_BASE") ?? "https://github.com").TrimEnd('/');
        _ownedByFactory = ownsHttp;
    }

    public void Dispose()
    {
        if (_ownedByFactory)
        {
            _http.Dispose();
        }
    }

    public async Task<GitHubUser> GetUserAsync(string token, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Get, "/user", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
        return doc.RootElement.Deserialize<GitHubUser>(JsonOpts) ?? throw new UploadException("api", "GitHub 返回了无法解析的用户信息。");
    }

    public async Task<GitHubRepo?> GetRepoAsync(string token, string owner, string repo, CancellationToken ct)
    {
        var (status, doc) = await SendJsonAllowAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}", token, null, ct, HttpStatusCode.OK, HttpStatusCode.NotFound).ConfigureAwait(false);
        if (status == HttpStatusCode.NotFound)
        {
            return null;
        }

        return doc!.RootElement.Deserialize<GitHubRepo>(JsonOpts);
    }

    public async Task<List<GitHubRepo>> ListRepositoriesAsync(string token, CancellationToken ct)
    {
        var all = new List<GitHubRepo>();
        for (var page = 1; page <= 20; page++)
        {
            var path = $"/user/repos?per_page=100&page={page}&sort=updated&affiliation=owner,collaborator,organization_member&visibility=all";
            using var doc = await SendJsonAsync(HttpMethod.Get, path, token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
            var items = doc.RootElement.Deserialize<List<GitHubRepo>>(JsonOpts) ?? new List<GitHubRepo>();
            all.AddRange(items);
            if (items.Count < 100)
            {
                break;
            }
        }

        return all.Where(r => !string.IsNullOrWhiteSpace(r.FullName)).GroupBy(r => r.FullName, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    }

    public async Task<GitHubRepo> CreateRepoAsync(string token, string owner, string name, bool isPrivate, bool ownerIsOrganization, CancellationToken ct)
    {
        var body = new Dictionary<string, object?>
        {
            ["name"] = name,
            ["private"] = isPrivate,
            ["auto_init"] = false,
            ["description"] = "Created by GithubUP",
            ["has_issues"] = true,
        };
        var path = ownerIsOrganization ? $"/orgs/{E(owner)}/repos" : "/user/repos";
        try
        {
            using var doc = await SendJsonAsync(HttpMethod.Post, path, token, body, ct, HttpStatusCode.Created).ConfigureAwait(false);
            return doc.RootElement.Deserialize<GitHubRepo>(JsonOpts) ?? throw new UploadException("api", "GitHub 返回了无法解析的仓库信息。");
        }
        catch (UploadException ex) when (ex.Code == "validation" && ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase))
        {
            throw new UploadException("repo_conflict", "仓库已存在，但当前令牌无权访问它（或名称已被占用）。请检查所有者、仓库名与令牌权限。", ex.Detail);
        }
    }

    public async Task<bool> CanCreateInOrganizationAsync(string token, string organization, CancellationToken ct)
    {
        try
        {
            using var doc = await SendJsonAsync(HttpMethod.Get, $"/user/memberships/orgs/{E(organization)}", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
            var root = doc.RootElement;
            var role = root.TryGetProperty("role", out var r) ? r.GetString() : null;
            var state = root.TryGetProperty("state", out var s) ? s.GetString() : null;
            return string.Equals(role, "admin", StringComparison.OrdinalIgnoreCase) && string.Equals(state, "active", StringComparison.OrdinalIgnoreCase);
        }
        catch (UploadException ex) when (ex.Code == "not_found" || ex.Code == "permission")
        {
            return false;
        }
    }

    public async Task<bool> BranchExistsAsync(string token, string owner, string repo, string branch, CancellationToken ct)
    {
        var (status, _) = await SendJsonAllowAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/branches/{Uri.EscapeDataString(branch)}", token, null, ct, HttpStatusCode.OK, HttpStatusCode.NotFound).ConfigureAwait(false);
        return status == HttpStatusCode.OK;
    }

    public async Task<List<GitHubBranch>> GetBranchesAsync(string token, string owner, string repo, CancellationToken ct)
    {
        var all = new List<GitHubBranch>();
        for (var page = 1; page <= 10; page++)
        {
            using var doc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/branches?per_page=100&page={page}", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
            var items = doc.RootElement.Deserialize<List<GitHubBranch>>(JsonOpts) ?? new List<GitHubBranch>();
            all.AddRange(items);
            if (items.Count < 100)
            {
                break;
            }
        }

        return all;
    }

    public async Task<GitHubTree> GetTreeAsync(string token, string owner, string repo, string treeShaOrRef, bool recursive, CancellationToken ct)
    {
        var path = $"/repos/{E(owner)}/{E(repo)}/git/trees/{Uri.EscapeDataString(treeShaOrRef)}" + (recursive ? "?recursive=1" : string.Empty);
        using var doc = await SendJsonAsync(HttpMethod.Get, path, token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
        return doc.RootElement.Deserialize<GitHubTree>(JsonOpts) ?? throw new UploadException("api", "GitHub 返回了无法解析的目录树。");
    }

    public async Task<GitHubContentFile?> GetFileAsync(string token, string owner, string repo, string path, string gitRef, CancellationToken ct)
    {
        var url = $"/repos/{E(owner)}/{E(repo)}/contents/{EncodeRepoPath(path)}?ref={Uri.EscapeDataString(gitRef)}";
        var (status, doc) = await SendJsonAllowAsync(HttpMethod.Get, url, token, null, ct, HttpStatusCode.OK, HttpStatusCode.NotFound).ConfigureAwait(false);
        using (doc)
        {
            if (status == HttpStatusCode.NotFound || doc is null)
            {
                return null;
            }

            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                throw new UploadException("not_a_file", "该路径是一个目录，不是可以打开的文件。");
            }

            return doc.RootElement.Deserialize<GitHubContentFile>(JsonOpts);
        }
    }

    public async Task<GitHubFileCommit> PutFileAsync(string token, string owner, string repo, string path, string base64Content, string message, string branch, string? existingSha, string authorName, string authorEmail, CancellationToken ct)
    {
        var identity = new Dictionary<string, string> { ["name"] = authorName, ["email"] = authorEmail };
        var body = new Dictionary<string, object?>
        {
            ["message"] = message,
            ["content"] = base64Content,
            ["branch"] = branch,
            ["author"] = identity,
            ["committer"] = identity,
        };
        if (existingSha is not null)
        {
            body["sha"] = existingSha;
        }

        var (status, doc) = await SendJsonAllowAsync(HttpMethod.Put, $"/repos/{E(owner)}/{E(repo)}/contents/{EncodeRepoPath(path)}", token, body, ct, HttpStatusCode.OK, HttpStatusCode.Created).ConfigureAwait(false);
        using (doc)
        {
            return ParseFileCommit(doc, status == HttpStatusCode.Created ? "created" : "updated", path);
        }
    }

    public async Task<GitHubFileCommit> DeleteFileAsync(string token, string owner, string repo, string path, string sha, string message, string branch, string authorName, string authorEmail, CancellationToken ct)
    {
        var identity = new Dictionary<string, string> { ["name"] = authorName, ["email"] = authorEmail };
        var body = new Dictionary<string, object?>
        {
            ["message"] = message,
            ["sha"] = sha,
            ["branch"] = branch,
            ["author"] = identity,
            ["committer"] = identity,
        };
        var (status, doc) = await SendJsonAllowAsync(HttpMethod.Delete, $"/repos/{E(owner)}/{E(repo)}/contents/{EncodeRepoPath(path)}", token, body, ct, HttpStatusCode.OK).ConfigureAwait(false);
        using (doc)
        {
            var commit = ParseFileCommit(doc, "deleted", path);
            _ = status;
            return commit;
        }
    }

    public async Task<string> CreateBlobAsync(string token, string owner, string repo, byte[] content, CancellationToken ct)
    {
        return await UploadBlobContentAsync(token, owner, repo, new BlobUploadContent(content, null), ct).ConfigureAwait(false);
    }

    public async Task<string> CreateBlobFromFileAsync(string token, string owner, string repo, string filePath, Action<long>? onProgress, CancellationToken ct)
    {
        return await UploadBlobContentAsync(token, owner, repo, new BlobUploadContent(filePath, onProgress), ct).ConfigureAwait(false);
    }

    private async Task<string> UploadBlobContentAsync(string token, string owner, string repo, BlobUploadContent content, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // 大文件（最多 100 MiB，base64 后约 133 MiB）在较慢的上传带宽下需要更多时间；允许用户随时取消。
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_apiBase}/repos/{E(owner)}/{E(repo)}/git/blobs") { Content = content };
        AddHeaders(request, token);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UploadException("network", "上传文件内容到 GitHub 超时（30 分钟），请检查网络或代理后重试；已上传的内容不会被提交。");
        }
        catch (HttpRequestException ex)
        {
            throw new UploadException("network", "上传文件内容到 GitHub 时网络中断：" + ex.Message + " 请检查网络或代理后重试。");
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.Created)
            {
                throw MapError(response.StatusCode, text, response.Headers, response.Content.Headers);
            }

            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("sha", out var sha) && sha.GetString() is { Length: > 0 } value)
                {
                    return value;
                }
            }
            catch (JsonException)
            {
            }

            throw new UploadException("api", "GitHub 没有返回 blob 的 SHA。", text);
        }
    }

    public async Task<string> CreateTreeAsync(string token, string owner, string repo, string baseTreeSha, IReadOnlyList<GitTreeUploadEntry> entries, CancellationToken ct)
    {
        var tree = entries.Select(e => new Dictionary<string, object?>
        {
            ["path"] = e.Path,
            ["mode"] = string.IsNullOrEmpty(e.Mode) ? "100644" : e.Mode,
            ["type"] = "blob",
            ["sha"] = e.Sha,
        }).ToList();
        var body = new Dictionary<string, object?> { ["base_tree"] = baseTreeSha, ["tree"] = tree };
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/git/trees", token, body, ct, HttpStatusCode.Created).ConfigureAwait(false);
        if (doc.RootElement.TryGetProperty("sha", out var sha) && sha.GetString() is { Length: > 0 } value)
        {
            return value;
        }

        throw new UploadException("api", "GitHub 没有返回目录树的 SHA。");
    }

    public async Task<string> CreateCommitAsync(string token, string owner, string repo, string message, string treeSha, string parentSha, string authorName, string authorEmail, CancellationToken ct)
    {
        var identity = new Dictionary<string, string> { ["name"] = authorName, ["email"] = authorEmail };
        var body = new Dictionary<string, object?>
        {
            ["message"] = message,
            ["tree"] = treeSha,
            ["parents"] = new[] { parentSha },
            ["author"] = identity,
            ["committer"] = identity,
        };
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/git/commits", token, body, ct, HttpStatusCode.Created).ConfigureAwait(false);
        if (doc.RootElement.TryGetProperty("sha", out var sha) && sha.GetString() is { Length: > 0 } value)
        {
            return value;
        }

        throw new UploadException("api", "GitHub 没有返回提交的 SHA。");
    }

    public async Task UpdateRefAsync(string token, string owner, string repo, string branch, string commitSha, CancellationToken ct)
    {
        var encoded = string.Join("/", branch.Split('/').Select(Uri.EscapeDataString));
        var body = new Dictionary<string, object?> { ["sha"] = commitSha, ["force"] = false };
        await SendJsonAllowAsync(new HttpMethod("PATCH"), $"/repos/{E(owner)}/{E(repo)}/git/refs/heads/{encoded}", token, body, ct, HttpStatusCode.OK).ConfigureAwait(false);
    }

    // ───────────── Git LFS（仓库页上传大于 100 MiB 的文件） ─────────────

    public async Task<LfsBatchResponse> LfsBatchUploadAsync(string token, string owner, string repo, IReadOnlyList<LfsObjectSpec> objects, CancellationToken ct)
    {
        return await LfsBatchAsync(token, owner, repo, "upload", objects, ct).ConfigureAwait(false);
    }

    public async Task<LfsBatchResponse> LfsBatchDownloadAsync(string token, string owner, string repo, IReadOnlyList<LfsObjectSpec> objects, CancellationToken ct)
    {
        return await LfsBatchAsync(token, owner, repo, "download", objects, ct).ConfigureAwait(false);
    }

    private async Task<LfsBatchResponse> LfsBatchAsync(string token, string owner, string repo, string operation, IReadOnlyList<LfsObjectSpec> objects, CancellationToken ct)
    {
        var url = $"{_lfsBase}/{E(owner)}/{E(repo)}.git/info/lfs/objects/batch";
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + token)));
        request.Headers.Accept.ParseAdd("application/vnd.git-lfs+json");
        request.Headers.UserAgent.ParseAdd(_userAgent);
        var payload = new Dictionary<string, object?>
        {
            ["operation"] = operation,
            ["transfers"] = new[] { "basic" },
            ["objects"] = objects.Select(o => new Dictionary<string, object?> { ["oid"] = o.Oid, ["size"] = o.Size }).ToList(),
            ["hash_algo"] = "sha256",
        };
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/vnd.git-lfs+json");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UploadException("network", "连接 GitHub LFS 服务超时，请检查网络或代理后重试。");
        }
        catch (HttpRequestException ex)
        {
            throw new UploadException("network", "无法连接 GitHub LFS 服务：" + ex.Message);
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw MapLfsError(response.StatusCode, text);
            }

            try
            {
                return JsonSerializer.Deserialize<LfsBatchResponse>(text, JsonOpts) ?? new LfsBatchResponse();
            }
            catch (JsonException)
            {
                throw new UploadException("lfs_failed", "GitHub LFS 返回了无法解析的批量响应。", text);
            }
        }
    }

    public async Task LfsUploadObjectAsync(LfsUploadAction action, string filePath, Action<long>? onProgress, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(action.Href))
        {
            throw new UploadException("lfs_failed", "GitHub LFS 没有返回上传地址（actions.upload.href 为空）。");
        }

        var uri = Uri.TryCreate(action.Href, UriKind.Absolute, out var absolute) ? absolute : new Uri(new Uri(_lfsBase + "/"), action.Href.TrimStart('/'));
        // 只允许 https 上传地址（除非是测试用的本机回环），避免把内容发到不可信位置。
        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
        {
            throw new UploadException("lfs_failed", "GitHub LFS 返回的上传地址不是 HTTPS：" + uri.Scheme);
        }

        using var content = new FileProgressContent(filePath, onProgress);
        using var request = new HttpRequestMessage(HttpMethod.Put, uri) { Content = content };
        request.Headers.UserAgent.ParseAdd(_userAgent);
        var hasAuthorization = false;
        foreach (var header in action.Header ?? new Dictionary<string, string>())
        {
            if (string.Equals(header.Key, "Authorization", StringComparison.OrdinalIgnoreCase))
            {
                hasAuthorization = true;
            }

            if (header.Key.StartsWith("Content-", StringComparison.OrdinalIgnoreCase))
            {
                content.Headers.Remove(header.Key);
                content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
            else
            {
                request.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        if (!hasAuthorization)
        {
            throw new UploadException("lfs_failed", "GitHub LFS 返回的上传动作缺少 Authorization 头，无法安全上传。");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UploadException("network", "上传 Git LFS 对象超时（30 分钟），请检查网络或代理后重试。");
        }
        catch (HttpRequestException ex)
        {
            throw new UploadException("network", "上传 Git LFS 对象时网络中断：" + ex.Message);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                throw MapLfsError(response.StatusCode, text);
            }
        }
    }

    public async Task DownloadBlobToFileAsync(string token, string owner, string repo, string blobSha, Stream destination, Action<long>? onProgress, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // 普通文件最大 100 MiB，但慢速网络中给足时间；调用方可以随时取消。
        timeout.CancelAfter(TimeSpan.FromMinutes(60));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{_apiBase}/repos/{E(owner)}/{E(repo)}/git/blobs/{Uri.EscapeDataString(blobSha)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd("application/vnd.github.raw+json");
        request.Headers.UserAgent.ParseAdd(_userAgent);
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        request.Headers.ExpectContinue = false;
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UploadException("network", "下载仓库文件超时，请检查网络或代理后重试。");
        }
        catch (HttpRequestException ex)
        {
            throw new UploadException("network", "下载仓库文件时网络中断：" + ex.Message);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                throw MapError(response.StatusCode, text, response.Headers, response.Content.Headers);
            }

            try
            {
                await using var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                await CopyDownloadAsync(source, destination, onProgress, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new UploadException("network", "下载仓库文件超时，请检查网络或代理后重试。");
            }
            catch (HttpRequestException ex)
            {
                throw new UploadException("network", "下载仓库文件时网络中断：" + ex.Message);
            }
        }
    }

    public async Task LfsDownloadObjectAsync(LfsUploadAction action, Stream destination, Action<long>? onProgress, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(action.Href))
        {
            throw new UploadException("lfs_failed", "Git LFS 没有返回下载地址（actions.download.href 为空）。");
        }

        var uri = Uri.TryCreate(action.Href, UriKind.Absolute, out var absolute) ? absolute : new Uri(new Uri(_lfsBase + "/"), action.Href.TrimStart('/'));
        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
        {
            throw new UploadException("lfs_failed", "GitHub LFS 返回的下载地址不是 HTTPS：" + uri.Scheme);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd(_userAgent);
        var hasAuthorization = false;
        foreach (var header in action.Header ?? new Dictionary<string, string>())
        {
            if (string.Equals(header.Key, "Authorization", StringComparison.OrdinalIgnoreCase))
            {
                hasAuthorization = true;
            }

            request.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        if (!hasAuthorization)
        {
            throw new UploadException("lfs_failed", "GitHub LFS 返回的下载动作缺少 Authorization 头，无法安全下载。");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // LFS 对象最大 2GB，给足下载时间；可随时取消。
        timeout.CancelAfter(TimeSpan.FromHours(2));
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UploadException("network", "下载 Git LFS 对象超时，请检查网络或代理后重试。");
        }
        catch (HttpRequestException ex)
        {
            throw new UploadException("network", "下载 Git LFS 对象时网络中断：" + ex.Message);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                throw MapLfsError(response.StatusCode, text);
            }

            try
            {
                await using var source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                await CopyDownloadAsync(source, destination, onProgress, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new UploadException("network", "下载 Git LFS 对象超时，请检查网络或代理后重试。");
            }
            catch (HttpRequestException ex)
            {
                throw new UploadException("network", "下载 Git LFS 对象时网络中断：" + ex.Message);
            }
        }
    }

    private static async Task CopyDownloadAsync(Stream source, Stream destination, Action<long>? onProgress, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(0, 81920), ct).ConfigureAwait(false)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                total += read;
                onProgress?.Invoke(total);
            }

            await destination.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static UploadException MapLfsError(HttpStatusCode status, string body)
    {
        var message = string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var m)) message = m.GetString() ?? string.Empty;
            else if (doc.RootElement.TryGetProperty("error", out var e)) message = e.GetString() ?? string.Empty;
        }
        catch (JsonException)
        {
        }

        var raw = body.Length > 4000 ? body[..4000] : body;
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new UploadException("lfs_permission", $"Git LFS 拒绝了请求（HTTP {(int)status}）：{message} 可能是令牌缺少 Contents 写权限，或 GitHub LFS 存储/带宽配额不足。可以查看 GitHub 的 LFS 用量，或改用 Release 附件（单附件上限 2GB）。", raw);
        }

        return new UploadException("lfs_failed", $"Git LFS 返回错误（HTTP {(int)status}）：{message}", raw);
    }

    private static GitHubFileCommit ParseFileCommit(JsonDocument? doc, string action, string path)
    {
        if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new UploadException("api", "GitHub 没有返回提交结果。");
        }

        var root = doc.RootElement;
        var contentSha = string.Empty;
        if (root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Object
            && content.TryGetProperty("sha", out var contentShaElement))
        {
            contentSha = contentShaElement.GetString() ?? string.Empty;
        }

        var commitSha = string.Empty;
        string? htmlUrl = null;
        if (root.TryGetProperty("commit", out var commit) && commit.ValueKind == JsonValueKind.Object)
        {
            if (commit.TryGetProperty("sha", out var shaElement))
            {
                commitSha = shaElement.GetString() ?? string.Empty;
            }

            if (commit.TryGetProperty("html_url", out var htmlElement))
            {
                htmlUrl = htmlElement.GetString();
            }
        }

        if (string.IsNullOrEmpty(commitSha))
        {
            throw new UploadException("api", "GitHub 没有返回新提交的编号，无法确认是否提交成功。");
        }

        return new GitHubFileCommit { Action = action, Path = path, ContentSha = contentSha, CommitSha = commitSha, CommitHtmlUrl = htmlUrl };
    }

    private static string EncodeRepoPath(string path) => string.Join("/", path.Split('/').Select(Uri.EscapeDataString));

    // ───────────── 仓库设置、分支与 Release 管理（IGitHubAdminApi） ─────────────

    public async Task<GitHubRepo> UpdateRepoAsync(string token, string owner, string repo, IDictionary<string, object?> fields, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(new HttpMethod("PATCH"), $"/repos/{E(owner)}/{E(repo)}", token, fields, ct, HttpStatusCode.OK).ConfigureAwait(false);
        return doc.RootElement.Deserialize<GitHubRepo>(JsonOpts) ?? throw new UploadException("api", "GitHub 返回了无法解析的仓库信息。");
    }

    public async Task DeleteRepoAsync(string token, string owner, string repo, CancellationToken ct)
    {
        await SendJsonAllowAsync(HttpMethod.Delete, $"/repos/{E(owner)}/{E(repo)}", token, null, ct, HttpStatusCode.NoContent).ConfigureAwait(false);
    }

    public async Task<GitHubBranch> CreateBranchAsync(string token, string owner, string repo, string branchName, string fromSha, CancellationToken ct)
    {
        var body = new Dictionary<string, object?> { ["ref"] = "refs/heads/" + branchName, ["sha"] = fromSha };
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/git/refs", token, body, ct, HttpStatusCode.Created).ConfigureAwait(false);
        var root = doc.RootElement;
        var sha = string.Empty;
        if (root.TryGetProperty("object", out var obj) && obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty("sha", out var shaEl))
        {
            sha = shaEl.GetString() ?? string.Empty;
        }

        return new GitHubBranch { Name = branchName, Commit = new GitHubBranchCommit { Sha = string.IsNullOrEmpty(sha) ? fromSha : sha } };
    }

    public async Task DeleteBranchAsync(string token, string owner, string repo, string branchName, CancellationToken ct)
    {
        var encoded = string.Join("/", branchName.Split('/').Select(Uri.EscapeDataString));
        await SendJsonAllowAsync(HttpMethod.Delete, $"/repos/{E(owner)}/{E(repo)}/git/refs/heads/{encoded}", token, null, ct, HttpStatusCode.NoContent).ConfigureAwait(false);
    }

    public async Task<List<GitHubRelease>> ListReleasesAsync(string token, string owner, string repo, CancellationToken ct)
    {
        var all = new List<GitHubRelease>();
        for (var page = 1; page <= 20; page++)
        {
            using var doc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/releases?per_page=100&page={page}", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
            var items = doc.RootElement.Deserialize<List<GitHubRelease>>(JsonOpts) ?? new List<GitHubRelease>();
            all.AddRange(items);
            if (items.Count < 100)
            {
                break;
            }
        }

        return all;
    }

    public async Task<GitHubRelease> CreateReleaseAsync(string token, string owner, string repo, string tag, string name, string body, bool draft, bool prerelease, CancellationToken ct)
    {
        var payload = new Dictionary<string, object?>
        {
            ["tag_name"] = tag,
            ["name"] = string.IsNullOrWhiteSpace(name) ? tag : name,
            ["body"] = body ?? string.Empty,
            ["draft"] = draft,
            ["prerelease"] = prerelease,
        };
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/releases", token, payload, ct, HttpStatusCode.Created).ConfigureAwait(false);
        return doc.RootElement.Deserialize<GitHubRelease>(JsonOpts) ?? throw new UploadException("api", "GitHub 返回了无法解析的 Release 信息。");
    }

    public async Task<GitHubRelease> UpdateReleaseAsync(string token, string owner, string repo, long releaseId, IDictionary<string, object?> fields, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(new HttpMethod("PATCH"), $"/repos/{E(owner)}/{E(repo)}/releases/{releaseId}", token, fields, ct, HttpStatusCode.OK).ConfigureAwait(false);
        return doc.RootElement.Deserialize<GitHubRelease>(JsonOpts) ?? throw new UploadException("api", "GitHub 返回了无法解析的 Release 信息。");
    }

    public async Task DeleteReleaseAsync(string token, string owner, string repo, long releaseId, CancellationToken ct)
    {
        await SendJsonAllowAsync(HttpMethod.Delete, $"/repos/{E(owner)}/{E(repo)}/releases/{releaseId}", token, null, ct, HttpStatusCode.NoContent).ConfigureAwait(false);
    }

    public async Task<GitHubRelease?> GetReleaseByTagAsync(string token, string owner, string repo, string tag, CancellationToken ct)
    {
        var (status, doc) = await SendJsonAllowAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/releases/tags/{Uri.EscapeDataString(tag)}", token, null, ct, HttpStatusCode.OK, HttpStatusCode.NotFound).ConfigureAwait(false);
        return status == HttpStatusCode.NotFound ? null : doc!.RootElement.Deserialize<GitHubRelease>(JsonOpts);
    }

    public async Task<GitHubRelease> CreateReleaseAsync(string token, string owner, string repo, string tag, CancellationToken ct)
    {
        var body = new Dictionary<string, object?>
        {
            ["tag_name"] = tag,
            ["name"] = tag,
            ["body"] = string.Empty,
            ["draft"] = false,
            ["prerelease"] = false,
        };
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/releases", token, body, ct, HttpStatusCode.Created).ConfigureAwait(false);
        return doc.RootElement.Deserialize<GitHubRelease>(JsonOpts) ?? throw new UploadException("api", "GitHub 返回了无法解析的 Release 信息。");
    }

    public async Task<List<GitHubAsset>> ListReleaseAssetsAsync(string token, string owner, string repo, long releaseId, CancellationToken ct)
    {
        var all = new List<GitHubAsset>();
        for (var page = 1; page <= 100; page++)
        {
            using var doc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/releases/{releaseId}/assets?per_page=100&page={page}", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
            var items = doc.RootElement.Deserialize<List<GitHubAsset>>(JsonOpts) ?? new List<GitHubAsset>();
            all.AddRange(items);
            if (items.Count < 100)
            {
                break;
            }
        }

        return all;
    }

    public async Task DeleteReleaseAssetAsync(string token, string owner, string repo, long assetId, CancellationToken ct)
    {
        await SendJsonAllowAsync(HttpMethod.Delete, $"/repos/{E(owner)}/{E(repo)}/releases/assets/{assetId}", token, null, ct, HttpStatusCode.NoContent, HttpStatusCode.NotFound).ConfigureAwait(false);
    }

    public async Task<GitHubAsset> UploadReleaseAssetAsync(string token, string owner, string repo, long releaseId, string filePath, string assetName, Action<long>? onProgress, CancellationToken ct)
    {
        var url = $"{_uploadBase}/repos/{E(owner)}/{E(repo)}/releases/{releaseId}/assets?name={Uri.EscapeDataString(assetName)}";
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        AddHeaders(request, token);
        using var content = new FileProgressContent(filePath, onProgress);
        request.Content = content;
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == HttpStatusCode.UnprocessableEntity &&
                text.Contains("already_exists", StringComparison.OrdinalIgnoreCase) &&
                text.Contains("ReleaseAsset", StringComparison.OrdinalIgnoreCase))
            {
                throw new UploadException("release_asset_exists", $"Release 附件已存在同名文件：{assetName}（GitHub 返回 ReleaseAsset already_exists）。", text);
            }

            throw MapError(response.StatusCode, text, response.Headers, response.Content.Headers);
        }

        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Deserialize<GitHubAsset>(JsonOpts) ?? throw new UploadException("api", "GitHub 返回了无法解析的附件信息。");
    }

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = true };

    private void AddHeaders(HttpRequestMessage request, string token)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.UserAgent.ParseAdd(_userAgent);
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        request.Headers.ExpectContinue = false;
    }

    private async Task<JsonDocument> SendJsonAsync(HttpMethod method, string path, string token, object? body, CancellationToken ct, HttpStatusCode expected)
    {
        var (status, doc) = await SendJsonAllowAsync(method, path, token, body, ct, expected).ConfigureAwait(false);
        return doc!;
    }

    private async Task<(HttpStatusCode Status, JsonDocument? Doc)> SendJsonAllowAsync(HttpMethod method, string path, string token, object? body, CancellationToken ct, params HttpStatusCode[] allowed)
    {
        var url = path.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? path : _apiBase + path;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        using var request = new HttpRequestMessage(method, url);
        AddHeaders(request, token);
        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new UploadException("network", "连接 GitHub 超时，请检查网络或代理设置后重试。");
        }
        catch (HttpRequestException ex)
        {
            throw new UploadException("network", "无法连接 GitHub：" + ex.Message + " 请检查网络或代理设置。");
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            if (allowed.Contains(response.StatusCode))
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    return (response.StatusCode, null);
                }

                try
                {
                    return (response.StatusCode, JsonDocument.Parse(text));
                }
                catch (JsonException)
                {
                    throw new UploadException("api", "GitHub 返回了意外的内容。", text);
                }
            }

            throw MapError(response.StatusCode, text, response.Headers, response.Content.Headers);
        }
    }

    private static UploadException MapError(HttpStatusCode status, string body, HttpResponseHeaders headers, HttpContentHeaders contentHeaders)
    {
        string message = string.Empty;
        string? details = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var m))
            {
                message = m.GetString() ?? string.Empty;
            }

            if (doc.RootElement.TryGetProperty("errors", out var errors))
            {
                details = errors.GetRawText();
            }
        }
        catch (JsonException)
        {
        }

        var detail = string.IsNullOrEmpty(details) ? message : message + " " + details;
        var raw = body.Length > 4000 ? body[..4000] : body;

        if (status == HttpStatusCode.Unauthorized)
        {
            return new UploadException("auth", "GitHub 令牌无效或已过期（401）。请到「账号」页更新令牌并测试连接。", raw);
        }

        if (status == HttpStatusCode.Forbidden)
        {
            if (headers.TryGetValues("x-ratelimit-remaining", out var remaining) && remaining.FirstOrDefault() == "0")
            {
                return new UploadException("rate_limit", "已触发 GitHub API 速率限制，请稍后再试。", raw);
            }

            return new UploadException("permission", "令牌权限不足（403）：" + (string.IsNullOrEmpty(message) ? "需要目标仓库的写入权限；创建仓库还需要 Administration 或相应的组织权限。" : message), raw);
        }

        if (status == HttpStatusCode.NotFound)
        {
            if (message.Contains("Not Found", StringComparison.OrdinalIgnoreCase) || message.Length == 0)
            {
                return new UploadException("not_found", "GitHub 找不到目标（404）。可能是仓库不存在、令牌无权访问该私有仓库，或该功能需要更细的权限。", raw);
            }

            return new UploadException("not_found", "GitHub 找不到目标（404）：" + message, raw);
        }

        if (status == HttpStatusCode.UnprocessableEntity)
        {
            return new UploadException("validation", "GitHub 拒绝了请求（422）：" + message + (string.IsNullOrEmpty(details) ? string.Empty : " " + details), raw);
        }

        if (status == HttpStatusCode.Conflict)
        {
            return new UploadException("conflict", "GitHub 返回冲突（409）：" + (string.IsNullOrEmpty(message) ? "目标可能已被其他人修改，请刷新后重试。" : message), raw);
        }

        if ((int)status == 429)
        {
            return new UploadException("rate_limit", "GitHub 请求过于频繁（429），请稍后再试。", raw);
        }

        return new UploadException("api", $"GitHub 返回错误（{(int)status}）：{message}", raw);
    }

    private static string E(string segment) => Uri.EscapeDataString(segment);

    /// <summary>
    /// 流式生成 {"content":"&lt;base64&gt;","encoding":"base64"} 请求体：每次只读约 24 KiB 原始字节，
    /// 边读边编码边写出，并带精确 Content-Length，适合最大 100 MiB 的文件。
    /// </summary>
    private sealed class BlobUploadContent : HttpContent
    {
        private const int PrefixLen = 12; // {"content":"
        private const int SuffixLen = 22; // ","encoding":"base64"}
        private static readonly byte[] PrefixBytes = Encoding.ASCII.GetBytes("{\"content\":\"");
        private static readonly byte[] SuffixBytes = Encoding.ASCII.GetBytes("\",\"encoding\":\"base64\"}");
        private readonly byte[]? _bytes;
        private readonly string? _filePath;
        private readonly long _rawLength;
        private readonly Action<long>? _onProgress;

        public BlobUploadContent(byte[] bytes, Action<long>? onProgress)
        {
            _bytes = bytes;
            _rawLength = bytes.LongLength;
            _onProgress = onProgress;
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
            Headers.ContentLength = PrefixLen + 4 * ((_rawLength + 2) / 3) + SuffixLen;
        }

        public BlobUploadContent(string filePath, Action<long>? onProgress)
        {
            _filePath = filePath;
            _rawLength = new FileInfo(filePath).Length;
            _onProgress = onProgress;
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
            Headers.ContentLength = PrefixLen + 4 * ((_rawLength + 2) / 3) + SuffixLen;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await SerializeToStreamAsync(stream, context, CancellationToken.None).ConfigureAwait(false);
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            await stream.WriteAsync(PrefixBytes, cancellationToken).ConfigureAwait(false);
            // 3 字节对齐：每次读取 24576 字节（3 的倍数），各分块 base64 直接拼接就是完整合法 base64。
            const int chunk = 24576;
            var buffer = ArrayPool<byte>.Shared.Rent(chunk);
            try
            {
                long sentRaw = 0;
                if (_bytes is not null)
                {
                    for (var offset = 0; offset < _bytes.Length; offset += chunk)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var count = Math.Min(chunk, _bytes.Length - offset);
                        var b64 = Convert.ToBase64String(_bytes, offset, count);
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(b64), cancellationToken).ConfigureAwait(false);
                        sentRaw += count;
                        _onProgress?.Invoke(sentRaw);
                    }
                }
                else
                {
                    await using var file = new FileStream(_filePath!, FileMode.Open, FileAccess.Read, FileShare.Read, chunk, useAsync: true);
                    var readTotal = 0;
                    while (true)
                    {
                        // 填满 3 的倍数个字节（最后一块除外），保证各块 base64 可拼接。
                        var got = 0;
                        while (got < chunk)
                        {
                            var n = await file.ReadAsync(buffer.AsMemory(got, chunk - got), cancellationToken).ConfigureAwait(false);
                            if (n == 0)
                            {
                                break;
                            }

                            got += n;
                        }

                        if (got == 0)
                        {
                            break;
                        }

                        var b64 = Convert.ToBase64String(buffer, 0, got);
                        await stream.WriteAsync(Encoding.ASCII.GetBytes(b64), cancellationToken).ConfigureAwait(false);
                        readTotal += got;
                        sentRaw += got;
                        _onProgress?.Invoke(sentRaw);
                        if (got < chunk)
                        {
                            break;
                        }
                    }

                    _ = readTotal;
                }

                await stream.WriteAsync(SuffixBytes, cancellationToken).ConfigureAwait(false);
                _onProgress?.Invoke(_rawLength);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = Headers.ContentLength ?? 0;
            return true;
        }
    }

    private sealed class FileProgressContent : HttpContent
    {
        private readonly string _path;
        private readonly Action<long>? _onProgress;
        private readonly long _length;

        public FileProgressContent(string path, Action<long>? onProgress)
        {
            _path = path;
            _onProgress = onProgress;
            _length = new FileInfo(path).Length;
            Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            Headers.ContentLength = _length;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await SerializeToStreamAsync(stream, context, CancellationToken.None).ConfigureAwait(false);
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct)
        {
            await using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            var buffer = ArrayPool<byte>.Shared.Rent(81920);
            try
            {
                long total = 0;
                int read;
                while ((read = await fs.ReadAsync(buffer.AsMemory(0, 81920), ct).ConfigureAwait(false)) > 0)
                {
                    await stream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    total += read;
                    _onProgress?.Invoke(total);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _length;
            return true;
        }
    }
}
