namespace GithubUP.Core;

public sealed class GitHubLabel
{
    public string Name { get; set; } = string.Empty;
    public string Color { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Default { get; set; }
}

public sealed class GitHubMilestone
{
    public int Number { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string State { get; set; } = string.Empty;
    public int OpenIssues { get; set; }
    public int ClosedIssues { get; set; }
    public DateTimeOffset? DueOn { get; set; }
    public string HtmlUrl { get; set; } = string.Empty;
}

public sealed class GitHubHookConfig
{
    public string Url { get; set; } = string.Empty;
    public string? ContentType { get; set; }
    public string? InsecureSsl { get; set; }
}

public sealed class GitHubHook
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool Active { get; set; }
    public List<string> Events { get; set; } = new();
    public GitHubHookConfig? Config { get; set; }
    public string HtmlUrl { get; set; } = string.Empty;
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

public sealed class GitHubCollaborator
{
    public long Id { get; set; }
    public string Login { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string? HtmlUrl { get; set; }
    public GitHubRepoPermissions? Permissions { get; set; }
    public string? RoleName { get; set; }
}

public sealed class GitHubPagesInfo
{
    public string Url { get; set; } = string.Empty;
    public string? Status { get; set; }
    public string? HtmlUrl { get; set; }
    public string? BuildType { get; set; }
    public string? CName { get; set; }
    public string? SourceBranch { get; set; }
    public string? SourcePath { get; set; }
}

public sealed class GitHubPagesBuild
{
    public string Status { get; set; } = string.Empty;
    public string? Url { get; set; }
    public string? Commit { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

public sealed class GitHubOrganization
{
    public long Id { get; set; }
    public string Login { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Url { get; set; }
}

public sealed class GitHubTeam
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Privacy { get; set; }
    public string? Permission { get; set; }
    public int MembersCount { get; set; }
    public int ReposCount { get; set; }
}

public sealed class GitHubUserSummary
{
    public long Id { get; set; }
    public string Login { get; set; } = string.Empty;
    public string? HtmlUrl { get; set; }
    public string? Type { get; set; }
}

/// <summary>第二批 GitHub 扩展能力：Labels、Milestones、Webhooks、协作者、Topics、Pages、组织与 Teams。</summary>
public interface IGitHubExtraApi
{
    Task<List<GitHubLabel>> ListLabelsAsync(string token, string owner, string repo, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Label 操作。");
    Task<GitHubLabel> CreateLabelAsync(string token, string owner, string repo, string name, string color, string? description, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Label 操作。");
    Task<GitHubLabel> UpdateLabelAsync(string token, string owner, string repo, string name, string? newName, string? color, string? description, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Label 操作。");
    Task DeleteLabelAsync(string token, string owner, string repo, string name, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Label 操作。");
    Task<List<GitHubLabel>> ListIssueLabelsAsync(string token, string owner, string repo, int number, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Issue 标签操作。");
    Task<List<GitHubLabel>> AddIssueLabelsAsync(string token, string owner, string repo, int number, IReadOnlyList<string> labels, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Issue 标签操作。");
    Task<List<GitHubLabel>> RemoveIssueLabelAsync(string token, string owner, string repo, int number, string name, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Issue 标签操作。");
    Task<List<GitHubMilestone>> ListMilestonesAsync(string token, string owner, string repo, string state, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Milestone 操作。");
    Task<GitHubMilestone> CreateMilestoneAsync(string token, string owner, string repo, string title, string? description, string? dueOn, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Milestone 操作。");
    Task<GitHubMilestone> UpdateMilestoneAsync(string token, string owner, string repo, int number, string? title, string? state, string? description, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Milestone 操作。");
    Task DeleteMilestoneAsync(string token, string owner, string repo, int number, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Milestone 操作。");
    Task<List<GitHubHook>> ListHooksAsync(string token, string owner, string repo, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Webhook 操作。");
    Task<GitHubHook> CreateHookAsync(string token, string owner, string repo, string url, IReadOnlyList<string> events, string? contentType, string? secret, bool active, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Webhook 操作。");
    Task<GitHubHook> UpdateHookAsync(string token, string owner, string repo, long hookId, string? url, IReadOnlyList<string>? events, string? contentType, string? secret, bool? active, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Webhook 操作。");
    Task DeleteHookAsync(string token, string owner, string repo, long hookId, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Webhook 操作。");
    Task<List<GitHubCollaborator>> ListCollaboratorsAsync(string token, string owner, string repo, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持协作者操作。");
    Task AddCollaboratorAsync(string token, string owner, string repo, string username, string permission, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持协作者操作。");
    Task RemoveCollaboratorAsync(string token, string owner, string repo, string username, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持协作者操作。");
    Task<List<string>> GetTopicsAsync(string token, string owner, string repo, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Topics 操作。");
    Task<List<string>> SetTopicsAsync(string token, string owner, string repo, IReadOnlyList<string> topics, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 Topics 操作。");
    Task<GitHubPagesInfo?> GetPagesAsync(string token, string owner, string repo, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 GitHub Pages 操作。");
    Task<GitHubPagesBuild> RequestPagesBuildAsync(string token, string owner, string repo, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 GitHub Pages 操作。");
    Task EnablePagesAsync(string token, string owner, string repo, string branch, string path, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 GitHub Pages 操作。");
    Task DisablePagesAsync(string token, string owner, string repo, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持 GitHub Pages 操作。");
    Task<List<GitHubOrganization>> ListOrganizationsAsync(string token, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持组织操作。");
    Task<List<GitHubTeam>> ListOrgTeamsAsync(string token, string org, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持团队操作。");
    Task<List<GitHubUserSummary>> ListTeamMembersAsync(string token, string org, string teamSlug, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持团队操作。");
    Task<List<GitHubRepo>> ListTeamReposAsync(string token, string org, string teamSlug, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持团队操作。");
    Task<GitHubTeam> CreateTeamAsync(string token, string org, string name, string? description, string privacy, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持团队操作。");
    Task DeleteTeamAsync(string token, string org, string teamSlug, CancellationToken ct) => throw new UploadException("not_supported", "当前 API 实现不支持团队操作。");
}
