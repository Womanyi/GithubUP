using System.Net;
using System.Text.Json;

namespace GithubUP.Core;

public sealed partial class GitHubClient
{
    private async Task<List<JsonElement>> GetAllPagesAsync(string token, string pathWithQuery, CancellationToken ct, int maxPages = 20)
    {
        var all = new List<JsonElement>();
        var sep = pathWithQuery.Contains('?') ? "&" : "?";
        for (var page = 1; page <= maxPages; page++)
        {
            using var doc = await SendJsonAsync(HttpMethod.Get, $"{pathWithQuery}{sep}per_page=100&page={page}", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) break;
            var items = doc.RootElement.EnumerateArray().ToList();
            all.AddRange(items);
            if (items.Count < 100) break;
        }
        return all;
    }

    public async Task<List<GitHubLabel>> ListLabelsAsync(string token, string owner, string repo, CancellationToken ct)
    {
        var list = new List<GitHubLabel>();
        foreach (var e in await GetAllPagesAsync(token, $"/repos/{E(owner)}/{E(repo)}/labels", ct).ConfigureAwait(false))
            list.Add(ParseLabel(e));
        return list;
    }

    public async Task<GitHubLabel> CreateLabelAsync(string token, string owner, string repo, string name, string color, string? description, CancellationToken ct)
    {
        name = (name ?? string.Empty).Trim();
        color = (color ?? string.Empty).Trim().TrimStart('#');
        if (name.Length == 0) throw new UploadException("invalid_args", "创建 Label 需要 name。");
        if (color.Length == 0) throw new UploadException("invalid_args", "创建 Label 需要 6 位十六进制颜色 color（不含 #）。");
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/labels", token, new Dictionary<string, object?> { ["name"] = name, ["color"] = color, ["description"] = description ?? string.Empty }, ct, HttpStatusCode.Created).ConfigureAwait(false);
        return ParseLabel(doc.RootElement);
    }

    public async Task<GitHubLabel> UpdateLabelAsync(string token, string owner, string repo, string name, string? newName, string? color, string? description, CancellationToken ct)
    {
        var payload = new Dictionary<string, object?>();
        if (newName is not null) { if (newName.Trim().Length == 0) throw new UploadException("invalid_args", "Label 新名称不能为空。"); payload["new_name"] = newName.Trim(); }
        if (color is not null) payload["color"] = color.Trim().TrimStart('#');
        if (description is not null) payload["description"] = description;
        if (payload.Count == 0) throw new UploadException("invalid_args", "label.update 没有提供要修改的字段。");
        using var doc = await SendJsonAsync(new HttpMethod("PATCH"), $"/repos/{E(owner)}/{E(repo)}/labels/{E(name)}", token, payload, ct, HttpStatusCode.OK).ConfigureAwait(false);
        return ParseLabel(doc.RootElement);
    }

    public async Task DeleteLabelAsync(string token, string owner, string repo, string name, CancellationToken ct)
        => await SendJsonAllowAsync(HttpMethod.Delete, $"/repos/{E(owner)}/{E(repo)}/labels/{E(name)}", token, null, ct, HttpStatusCode.NoContent).ConfigureAwait(false);

    public async Task<List<GitHubLabel>> ListIssueLabelsAsync(string token, string owner, string repo, int number, CancellationToken ct)
    {
        var list = new List<GitHubLabel>();
        using var doc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/issues/{number}/labels?per_page=100", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
            foreach (var e in doc.RootElement.EnumerateArray())
                list.Add(ParseLabel(e));
        return list;
    }

    public async Task<List<GitHubLabel>> AddIssueLabelsAsync(string token, string owner, string repo, int number, IReadOnlyList<string> labels, CancellationToken ct)
    {
        var names = (labels ?? Array.Empty<string>()).Select(l => l.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count == 0) throw new UploadException("invalid_args", "添加标签需要至少一个非空标签名。");
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/issues/{number}/labels", token, new Dictionary<string, object?> { ["labels"] = names }, ct, HttpStatusCode.OK).ConfigureAwait(false);
        var list = new List<GitHubLabel>();
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
            foreach (var e in doc.RootElement.EnumerateArray())
                list.Add(ParseLabel(e));
        return list;
    }

    public async Task<List<GitHubLabel>> RemoveIssueLabelAsync(string token, string owner, string repo, int number, string name, CancellationToken ct)
    {
        name = (name ?? string.Empty).Trim();
        if (name.Length == 0) throw new UploadException("invalid_args", "移除标签需要标签名。");
        using var doc = await SendJsonAsync(HttpMethod.Delete, $"/repos/{E(owner)}/{E(repo)}/issues/{number}/labels/{E(name)}", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
        var list = new List<GitHubLabel>();
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
            foreach (var e in doc.RootElement.EnumerateArray())
                list.Add(ParseLabel(e));
        return list;
    }

    public async Task<List<GitHubMilestone>> ListMilestonesAsync(string token, string owner, string repo, string state, CancellationToken ct)
    {
        var st = state is "all" or "closed" or "open" ? state : "open";
        var list = new List<GitHubMilestone>();
        foreach (var e in await GetAllPagesAsync(token, $"/repos/{E(owner)}/{E(repo)}/milestones?state={st}", ct).ConfigureAwait(false))
            list.Add(ParseMilestone(e));
        return list;
    }

    public async Task<GitHubMilestone> CreateMilestoneAsync(string token, string owner, string repo, string title, string? description, string? dueOn, CancellationToken ct)
    {
        title = (title ?? string.Empty).Trim();
        if (title.Length == 0) throw new UploadException("invalid_args", "创建 Milestone 需要 title。");
        var payload = new Dictionary<string, object?> { ["title"] = title, ["description"] = description ?? string.Empty };
        if (!string.IsNullOrWhiteSpace(dueOn)) payload["due_on"] = dueOn.Trim();
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/milestones", token, payload, ct, HttpStatusCode.Created).ConfigureAwait(false);
        return ParseMilestone(doc.RootElement);
    }

    public async Task<GitHubMilestone> UpdateMilestoneAsync(string token, string owner, string repo, int number, string? title, string? state, string? description, CancellationToken ct)
    {
        var payload = new Dictionary<string, object?>();
        if (title is not null) payload["title"] = title.Trim();
        if (description is not null) payload["description"] = description;
        if (state is not null) { if (state is not ("open" or "closed")) throw new UploadException("invalid_args", "Milestone 状态只能是 open 或 closed。"); payload["state"] = state; }
        if (payload.Count == 0) throw new UploadException("invalid_args", "milestone.update 没有提供要修改的字段。");
        using var doc = await SendJsonAsync(new HttpMethod("PATCH"), $"/repos/{E(owner)}/{E(repo)}/milestones/{number}", token, payload, ct, HttpStatusCode.OK).ConfigureAwait(false);
        return ParseMilestone(doc.RootElement);
    }

    public async Task DeleteMilestoneAsync(string token, string owner, string repo, int number, CancellationToken ct)
        => await SendJsonAllowAsync(HttpMethod.Delete, $"/repos/{E(owner)}/{E(repo)}/milestones/{number}", token, null, ct, HttpStatusCode.NoContent).ConfigureAwait(false);

    public async Task<List<GitHubHook>> ListHooksAsync(string token, string owner, string repo, CancellationToken ct)
    {
        var list = new List<GitHubHook>();
        foreach (var e in await GetAllPagesAsync(token, $"/repos/{E(owner)}/{E(repo)}/hooks", ct).ConfigureAwait(false))
            list.Add(ParseHook(e));
        return list;
    }

    public async Task<GitHubHook> CreateHookAsync(string token, string owner, string repo, string url, IReadOnlyList<string> events, string? contentType, string? secret, bool active, CancellationToken ct)
    {
        if (!Uri.TryCreate((url ?? string.Empty).Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))) throw new UploadException("invalid_args", "Webhook URL 必须是有效的 https 地址。");
        var ev = (events ?? Array.Empty<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().ToList();
        if (ev.Count == 0) ev.Add("push");
        var config = new Dictionary<string, object?> { ["url"] = uri.AbsoluteUri, ["content_type"] = string.Equals(contentType, "form", StringComparison.OrdinalIgnoreCase) ? "form" : "json", ["insecure_ssl"] = "0" };
        if (!string.IsNullOrEmpty(secret)) config["secret"] = secret;
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/hooks", token, new Dictionary<string, object?> { ["name"] = "web", ["active"] = active, ["events"] = ev, ["config"] = config }, ct, HttpStatusCode.Created).ConfigureAwait(false);
        return ParseHook(doc.RootElement);
    }

    public async Task<GitHubHook> UpdateHookAsync(string token, string owner, string repo, long hookId, string? url, IReadOnlyList<string>? events, string? contentType, string? secret, bool? active, CancellationToken ct)
    {
        var payload = new Dictionary<string, object?>();
        var config = new Dictionary<string, object?>();
        if (!string.IsNullOrWhiteSpace(url)) { if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))) throw new UploadException("invalid_args", "Webhook URL 必须是有效的 https 地址。"); config["url"] = uri.AbsoluteUri; }
        if (!string.IsNullOrEmpty(contentType)) config["content_type"] = string.Equals(contentType, "form", StringComparison.OrdinalIgnoreCase) ? "form" : "json";
        if (!string.IsNullOrEmpty(secret)) config["secret"] = secret;
        if (config.Count > 0) payload["config"] = config;
        if (events is not null) payload["events"] = events.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().ToList();
        if (active is not null) payload["active"] = active.Value;
        if (payload.Count == 0) throw new UploadException("invalid_args", "hook.update 没有提供要修改的字段。");
        using var doc = await SendJsonAsync(new HttpMethod("PATCH"), $"/repos/{E(owner)}/{E(repo)}/hooks/{hookId}", token, payload, ct, HttpStatusCode.OK).ConfigureAwait(false);
        return ParseHook(doc.RootElement);
    }

    public async Task DeleteHookAsync(string token, string owner, string repo, long hookId, CancellationToken ct)
        => await SendJsonAllowAsync(HttpMethod.Delete, $"/repos/{E(owner)}/{E(repo)}/hooks/{hookId}", token, null, ct, HttpStatusCode.NoContent).ConfigureAwait(false);

    public async Task<List<GitHubCollaborator>> ListCollaboratorsAsync(string token, string owner, string repo, CancellationToken ct)
    {
        var list = new List<GitHubCollaborator>();
        foreach (var e in await GetAllPagesAsync(token, $"/repos/{E(owner)}/{E(repo)}/collaborators", ct).ConfigureAwait(false))
        {
            var c = new GitHubCollaborator { Id = Long(e, "id"), Login = Str(e, "login"), Type = Str(e, "type"), HtmlUrl = StrOrNull(e, "html_url"), RoleName = StrOrNull(e, "role_name") };
            if (e.TryGetProperty("permissions", out var p) && p.ValueKind == JsonValueKind.Object) c.Permissions = new GitHubRepoPermissions { Admin = Bool(p, "admin"), Maintain = Bool(p, "maintain"), Push = Bool(p, "push"), Triage = Bool(p, "triage"), Pull = Bool(p, "pull") };
            list.Add(c);
        }
        return list;
    }

    public async Task AddCollaboratorAsync(string token, string owner, string repo, string username, string permission, CancellationToken ct)
    {
        username = (username ?? string.Empty).Trim();
        permission = string.IsNullOrWhiteSpace(permission) ? "push" : permission.Trim().ToLowerInvariant();
        if (username.Length == 0) throw new UploadException("invalid_args", "添加协作者需要 username。");
        if (permission is not ("pull" or "triage" or "push" or "maintain" or "admin")) throw new UploadException("invalid_args", "permission 只能是 pull、triage、push、maintain 或 admin。");
        await SendJsonAllowAsync(HttpMethod.Put, $"/repos/{E(owner)}/{E(repo)}/collaborators/{E(username)}", token, new Dictionary<string, object?> { ["permission"] = permission }, ct, HttpStatusCode.Created, HttpStatusCode.NoContent).ConfigureAwait(false);
    }

    public async Task RemoveCollaboratorAsync(string token, string owner, string repo, string username, CancellationToken ct)
        => await SendJsonAllowAsync(HttpMethod.Delete, $"/repos/{E(owner)}/{E(repo)}/collaborators/{E(username)}", token, null, ct, HttpStatusCode.NoContent).ConfigureAwait(false);

    public async Task<List<string>> GetTopicsAsync(string token, string owner, string repo, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/topics", token, null, ct, HttpStatusCode.OK).ConfigureAwait(false);
        return doc.RootElement.TryGetProperty("names", out var arr) && arr.ValueKind == JsonValueKind.Array ? arr.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(x => x.Length > 0).ToList() : new List<string>();
    }

    public async Task<List<string>> SetTopicsAsync(string token, string owner, string repo, IReadOnlyList<string> topics, CancellationToken ct)
    {
        var names = (topics ?? Array.Empty<string>()).Select(t => t.Trim().ToLowerInvariant()).Where(t => t.Length > 0).Distinct().Take(20).ToList();
        using var doc = await SendJsonAsync(HttpMethod.Put, $"/repos/{E(owner)}/{E(repo)}/topics", token, new Dictionary<string, object?> { ["names"] = names }, ct, HttpStatusCode.OK).ConfigureAwait(false);
        return doc.RootElement.TryGetProperty("names", out var arr) && arr.ValueKind == JsonValueKind.Array ? arr.EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToList() : names;
    }

    public async Task<GitHubPagesInfo?> GetPagesAsync(string token, string owner, string repo, CancellationToken ct)
    {
        var (status, doc) = await SendJsonAllowAsync(HttpMethod.Get, $"/repos/{E(owner)}/{E(repo)}/pages", token, null, ct, HttpStatusCode.OK, HttpStatusCode.NotFound).ConfigureAwait(false);
        using (doc)
        {
            if (status == HttpStatusCode.NotFound || doc is null) return null;
            var e = doc.RootElement;
            var info = new GitHubPagesInfo { Url = Str(e, "url"), Status = StrOrNull(e, "status"), HtmlUrl = StrOrNull(e, "html_url"), BuildType = StrOrNull(e, "build_type"), CName = StrOrNull(e, "cname") };
            if (e.TryGetProperty("source", out var src) && src.ValueKind == JsonValueKind.Object) { info.SourceBranch = StrOrNull(src, "branch"); info.SourcePath = StrOrNull(src, "path"); }
            return info;
        }
    }

    public async Task<GitHubPagesBuild> RequestPagesBuildAsync(string token, string owner, string repo, CancellationToken ct)
    {
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/pages/builds", token, new Dictionary<string, object?>(), ct, HttpStatusCode.Created).ConfigureAwait(false);
        var e = doc.RootElement;
        return new GitHubPagesBuild { Status = Str(e, "status"), Url = StrOrNull(e, "url"), Commit = StrOrNull(e, "commit"), CreatedAt = Date(e, "created_at"), UpdatedAt = Date(e, "updated_at") };
    }

    public async Task EnablePagesAsync(string token, string owner, string repo, string branch, string path, CancellationToken ct)
    {
        branch = string.IsNullOrWhiteSpace(branch) ? "main" : branch.Trim();
        path = string.IsNullOrWhiteSpace(path) ? "/" : path.Trim();
        if (!path.StartsWith('/')) path = "/" + path;
        await SendJsonAllowAsync(HttpMethod.Post, $"/repos/{E(owner)}/{E(repo)}/pages", token, new Dictionary<string, object?> { ["source"] = new Dictionary<string, object?> { ["branch"] = branch, ["path"] = path } }, ct, HttpStatusCode.Created, HttpStatusCode.NoContent, HttpStatusCode.Conflict).ConfigureAwait(false);
    }

    public async Task DisablePagesAsync(string token, string owner, string repo, CancellationToken ct)
        => await SendJsonAllowAsync(HttpMethod.Delete, $"/repos/{E(owner)}/{E(repo)}/pages", token, null, ct, HttpStatusCode.NoContent).ConfigureAwait(false);

    public async Task<List<GitHubOrganization>> ListOrganizationsAsync(string token, CancellationToken ct)
    {
        var list = new List<GitHubOrganization>();
        foreach (var e in await GetAllPagesAsync(token, "/user/orgs", ct).ConfigureAwait(false))
            list.Add(new GitHubOrganization { Id = Long(e, "id"), Login = Str(e, "login"), Description = StrOrNull(e, "description"), Url = StrOrNull(e, "url") });
        return list;
    }

    public async Task<List<GitHubTeam>> ListOrgTeamsAsync(string token, string org, CancellationToken ct)
    {
        var list = new List<GitHubTeam>();
        foreach (var e in await GetAllPagesAsync(token, $"/orgs/{E(org)}/teams", ct).ConfigureAwait(false))
            list.Add(ParseTeam(e));
        return list;
    }

    public async Task<List<GitHubUserSummary>> ListTeamMembersAsync(string token, string org, string teamSlug, CancellationToken ct)
    {
        var list = new List<GitHubUserSummary>();
        foreach (var e in await GetAllPagesAsync(token, $"/orgs/{E(org)}/teams/{E(teamSlug)}/members", ct).ConfigureAwait(false))
            list.Add(new GitHubUserSummary { Id = Long(e, "id"), Login = Str(e, "login"), HtmlUrl = StrOrNull(e, "html_url"), Type = StrOrNull(e, "type") });
        return list;
    }

    public async Task<List<GitHubRepo>> ListTeamReposAsync(string token, string org, string teamSlug, CancellationToken ct)
    {
        var list = new List<GitHubRepo>();
        foreach (var e in await GetAllPagesAsync(token, $"/orgs/{E(org)}/teams/{E(teamSlug)}/repos", ct).ConfigureAwait(false))
            list.Add(new GitHubRepo { Id = Long(e, "id"), Name = Str(e, "name"), FullName = Str(e, "full_name"), Private = Bool(e, "private"), Fork = Bool(e, "fork"), Archived = Bool(e, "archived"), HtmlUrl = Str(e, "html_url"), DefaultBranch = string.IsNullOrEmpty(Str(e, "default_branch")) ? "main" : Str(e, "default_branch") });
        return list;
    }

    public async Task<GitHubTeam> CreateTeamAsync(string token, string org, string name, string? description, string privacy, CancellationToken ct)
    {
        name = (name ?? string.Empty).Trim();
        if (name.Length == 0) throw new UploadException("invalid_args", "创建团队需要 name。");
        privacy = string.Equals(privacy, "secret", StringComparison.OrdinalIgnoreCase) ? "secret" : "closed";
        using var doc = await SendJsonAsync(HttpMethod.Post, $"/orgs/{E(org)}/teams", token, new Dictionary<string, object?> { ["name"] = name, ["description"] = description ?? string.Empty, ["privacy"] = privacy }, ct, HttpStatusCode.Created).ConfigureAwait(false);
        return ParseTeam(doc.RootElement);
    }

    public async Task DeleteTeamAsync(string token, string org, string teamSlug, CancellationToken ct)
        => await SendJsonAllowAsync(HttpMethod.Delete, $"/orgs/{E(org)}/teams/{E(teamSlug)}", token, null, ct, HttpStatusCode.NoContent).ConfigureAwait(false);

    private static GitHubLabel ParseLabel(JsonElement e) => new() { Name = Str(e, "name"), Color = Str(e, "color"), Description = StrOrNull(e, "description"), Default = null };
    private static GitHubMilestone ParseMilestone(JsonElement e) => new() { Number = Int(e, "number"), Title = Str(e, "title"), Description = StrOrNull(e, "description"), State = Str(e, "state"), OpenIssues = Int(e, "open_issues"), ClosedIssues = Int(e, "closed_issues"), DueOn = Date(e, "due_on"), HtmlUrl = Str(e, "html_url") };
    private static GitHubTeam ParseTeam(JsonElement e) => new() { Id = Long(e, "id"), Name = Str(e, "name"), Slug = Str(e, "slug"), Description = StrOrNull(e, "description"), Privacy = StrOrNull(e, "privacy"), Permission = StrOrNull(e, "permission") };
    private static GitHubHook ParseHook(JsonElement e)
    {
        var h = new GitHubHook { Id = Long(e, "id"), Name = Str(e, "name"), Active = Bool(e, "active"), HtmlUrl = Str(e, "html_url"), CreatedAt = Date(e, "created_at"), UpdatedAt = Date(e, "updated_at") };
        if (e.TryGetProperty("events", out var ev) && ev.ValueKind == JsonValueKind.Array) h.Events = ev.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(x => x.Length > 0).ToList();
        if (e.TryGetProperty("config", out var cfg) && cfg.ValueKind == JsonValueKind.Object) h.Config = new GitHubHookConfig { Url = Str(cfg, "url"), ContentType = StrOrNull(cfg, "content_type"), InsecureSsl = StrOrNull(cfg, "insecure_ssl") };
        return h;
    }
}
