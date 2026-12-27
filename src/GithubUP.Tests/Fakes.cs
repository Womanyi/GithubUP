using System.Collections.Concurrent;
using System.Net;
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
        return Task.FromResult(Assets.TryGetValue(releaseId, out var list) ? list.ToList() : new List<GitHubAsset>());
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

        list.Add(asset);
        UploadedBytes[assetName] = bytes;
        UploadedNames.Add(assetName);
        return Task.FromResult(asset);
    }
}
