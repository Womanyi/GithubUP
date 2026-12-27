using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GithubUP.Core;

namespace GithubUP.App;

public partial class WorkbenchPage : UserControl, INavigable
{
    private sealed class ItemVm
    {
        public string Label { get; init; } = string.Empty;
    }

    private readonly GitHubWorkbenchService _wb;
    private readonly RepositoryService _repo;
    private readonly GitHubAdminService _admin;
    private readonly MainWindow _host;
    private bool _ready;
    private bool _busy;
    private string _lastLoginAuto = string.Empty;
    private List<GitHubBranch> _branches = new();
    private List<GitHubTag> _tags = new();
    private List<GitHubCommitInfo> _commits = new();
    private List<GitHubIssue> _issues = new();
    private List<GitHubPullRequest> _pulls = new();
    private List<GitHubWorkflowRun> _runs = new();

    public WorkbenchPage(MainWindow host)
    {
        _host = host;
        _wb = new GitHubWorkbenchService(AppHost.Accounts, AppHost.Settings);
        _repo = new RepositoryService(AppHost.Accounts, AppHost.Settings);
        _admin = new GitHubAdminService(AppHost.Accounts, AppHost.Settings);
        InitializeComponent();
        AccountCombo.DisplayMemberPath = "Label";
        RepoPicker.RepositoryPicked += OnRepositoryPicked;
        AppHost.Accounts.Changed += () => Dispatcher.BeginInvoke(RefreshAccounts);
        Loaded += (_, _) => RefreshAccounts();
        _ready = true;
    }

    public void OnShown() => RefreshAccounts();

    private void RefreshAccounts()
    {
        if (!_ready) return;
        var accounts = AppHost.Accounts.Accounts;
        var previous = (AccountCombo.SelectedItem as AccountVm)?.Info.Id;
        var vms = accounts.Select(a => new AccountVm(a)).ToList();
        AccountCombo.ItemsSource = vms;
        var pick = vms.FirstOrDefault(v => v.Info.Id == previous) ?? vms.FirstOrDefault(v => v.Info.IsDefault) ?? vms.FirstOrDefault();
        AccountCombo.SelectedItem = pick;
        RepoPicker.SetAccount(pick?.Info.Id);
        if (pick is not null && (string.IsNullOrWhiteSpace(OwnerBox.Text) || string.Equals(OwnerBox.Text.Trim(), _lastLoginAuto, StringComparison.OrdinalIgnoreCase)))
        {
            OwnerBox.Text = pick.Info.Login;
            _lastLoginAuto = pick.Info.Login;
        }
    }

    private void AccountCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || AccountCombo.SelectedItem is not AccountVm vm) return;
        RepoPicker.SetAccount(vm.Info.Id);
        if (string.IsNullOrWhiteSpace(OwnerBox.Text) || string.Equals(OwnerBox.Text.Trim(), _lastLoginAuto, StringComparison.OrdinalIgnoreCase))
        {
            OwnerBox.Text = vm.Info.Login;
            _lastLoginAuto = vm.Info.Login;
        }
    }

    private void OnRepositoryPicked(object? sender, RepoPickedEventArgs e)
    {
        var repo = e.Repo;
        OwnerBox.Text = repo.Owner?.Login ?? repo.FullName.Split('/').FirstOrDefault() ?? string.Empty;
        RepoBox.Text = repo.Name;
        _lastLoginAuto = OwnerBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(repo.DefaultBranch))
        {
            CommitBranchBox.Text = repo.DefaultBranch;
            PullBaseBox.Text = repo.DefaultBranch;
            CompareBaseBox.Text = repo.DefaultBranch;
        }

        SetStatus($"已选择仓库 {repo.FullName}（默认分支 {repo.DefaultBranch}），点击「读取概览」或各标签页的加载按钮。", false);
    }

    private string? AccountId => (AccountCombo.SelectedItem as AccountVm)?.Info.Id;

    private (string Owner, string Repo)? Target()
    {
        var owner = OwnerBox.Text.Trim();
        var repo = RepoBox.Text.Trim();
        var error = NameValidator.ValidateOwner(owner) ?? NameValidator.ValidateRepoName(repo);
        if (error is not null)
        {
            SetStatus(error, true);
            return null;
        }

        return (owner, repo);
    }

    private void SetStatus(string text, bool error = false, bool success = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = (Brush)FindResource(error ? "DangerBrush" : success ? "SuccessBrush" : "MutedBrush");
    }

    private async Task GuardAsync(Func<Task> action, string? okMessage = null)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            await action();
            if (okMessage is not null) SetStatus(okMessage, false, true);
        }
        catch (UploadException ex)
        {
            SetStatus(ex.Message, true);
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, true);
        }
        finally
        {
            _busy = false;
        }
    }

    private static string Short(string? sha) => string.IsNullOrEmpty(sha) ? string.Empty : sha.Length <= 7 ? sha : sha[..7];
    private static string FirstLine(string? text) => string.IsNullOrEmpty(text) ? string.Empty : text.Replace("\r", "").Split('\n')[0];

    private void OpenBrowserButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        try
        {
            Process.Start(new ProcessStartInfo($"https://github.com/{target.Value.Owner}/{target.Value.Repo}") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetStatus("打开浏览器失败：" + ex.Message, true);
        }
    }

    private async void LoadOverviewButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        await GuardAsync(async () =>
        {
            var (owner, repo) = target.Value;
            await LoadBranchesCoreAsync(owner, repo);
            await LoadTagsCoreAsync(owner, repo);
            await LoadCommitsCoreAsync(owner, repo);
            SetStatus($"已读取 {owner}/{repo} 概览：{_branches.Count} 个分支、{_tags.Count} 个 Tag、最近 {_commits.Count} 条提交。", false, true);
        });
    }

    // ───────── 分支 / Tag ─────────
    private async Task LoadBranchesCoreAsync(string owner, string repo)
    {
        var session = await _repo.OpenAsync(AccountId, owner, repo, null);
        _branches = session.Branches.ToList();
        BranchList.ItemsSource = _branches.Select(b => new ItemVm { Label = $"{b.Name}  ·  {Short(b.Commit?.Sha)}" }).ToList();
        if (string.IsNullOrWhiteSpace(CommitBranchBox.Text)) CommitBranchBox.Text = session.Branch;
    }

    private async Task LoadTagsCoreAsync(string owner, string repo)
    {
        _tags = await _wb.ListTagsAsync(AccountId, owner, repo);
        TagList.ItemsSource = _tags.Select(t => new ItemVm { Label = $"{t.Name}  ·  {Short(t.Sha)}" }).ToList();
    }

    private async void LoadBranchesButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        await GuardAsync(async () => { await LoadBranchesCoreAsync(target.Value.Owner, target.Value.Repo); SetStatus($"已加载 {_branches.Count} 个分支。", false, true); });
    }

    private async void CreateBranchButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        await GuardAsync(async () =>
        {
            var from = string.IsNullOrWhiteSpace(BranchFromBox.Text) ? null : BranchFromBox.Text.Trim();
            var created = await _admin.CreateBranchAsync(AccountId, target.Value.Owner, target.Value.Repo, NewBranchBox.Text.Trim(), from);
            NewBranchBox.Text = string.Empty;
            await LoadBranchesCoreAsync(target.Value.Owner, target.Value.Repo);
            SetStatus($"已创建分支 {created.Name}。", false, true);
        });
    }

    private async void DeleteBranchButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        if (BranchList.SelectedIndex < 0 || BranchList.SelectedIndex >= _branches.Count) { SetStatus("请先在列表中选择要删除的分支。", true); return; }
        var name = _branches[BranchList.SelectedIndex].Name;
        if (MessageBox.Show(Window.GetWindow(this), $"确定删除远程分支 {name} 吗？此操作不可恢复。", "删除分支", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await GuardAsync(async () => { await _admin.DeleteBranchAsync(AccountId, target.Value.Owner, target.Value.Repo, name); await LoadBranchesCoreAsync(target.Value.Owner, target.Value.Repo); SetStatus($"已删除分支 {name}。", false, true); });
    }

    private async void LoadTagsButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        await GuardAsync(async () => { await LoadTagsCoreAsync(target.Value.Owner, target.Value.Repo); SetStatus($"已加载 {_tags.Count} 个 Tag。", false, true); });
    }

    private async void CreateTagButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        await GuardAsync(async () =>
        {
            var from = string.IsNullOrWhiteSpace(TagFromBox.Text) ? null : TagFromBox.Text.Trim();
            var created = await _wb.CreateTagAsync(AccountId, target.Value.Owner, target.Value.Repo, NewTagBox.Text.Trim(), from);
            NewTagBox.Text = string.Empty;
            await LoadTagsCoreAsync(target.Value.Owner, target.Value.Repo);
            SetStatus($"已创建 Tag {created.Name}（{Short(created.Sha)}）。", false, true);
        });
    }

    private async void DeleteTagButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        if (TagList.SelectedIndex < 0 || TagList.SelectedIndex >= _tags.Count) { SetStatus("请先在列表中选择要删除的 Tag。", true); return; }
        var name = _tags[TagList.SelectedIndex].Name;
        if (MessageBox.Show(Window.GetWindow(this), $"确定删除 Tag {name} 吗？此操作不可恢复。", "删除 Tag", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await GuardAsync(async () => { await _wb.DeleteTagAsync(AccountId, target.Value.Owner, target.Value.Repo, name); await LoadTagsCoreAsync(target.Value.Owner, target.Value.Repo); SetStatus($"已删除 Tag {name}。", false, true); });
    }

    // ───────── 提交 ─────────
    private async Task LoadCommitsCoreAsync(string owner, string repo)
    {
        var branch = string.IsNullOrWhiteSpace(CommitBranchBox.Text) ? null : CommitBranchBox.Text.Trim();
        var path = string.IsNullOrWhiteSpace(CommitPathBox.Text) ? null : CommitPathBox.Text.Trim();
        _commits = await _wb.ListCommitsAsync(AccountId, owner, repo, branch, path, 30, 1);
        CommitList.ItemsSource = _commits.Select(c => new ItemVm { Label = $"{Short(c.Sha)} · {c.AuthorDate?.ToLocalTime():MM-dd HH:mm} · {c.AuthorName} · {FirstLine(c.Message)}" }).ToList();
    }

    private async void LoadCommitsButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        await GuardAsync(async () => { await LoadCommitsCoreAsync(target.Value.Owner, target.Value.Repo); SetStatus($"已加载 {_commits.Count} 条提交。", false, true); });
    }

    private async void ViewCommitButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        if (CommitList.SelectedIndex < 0 || CommitList.SelectedIndex >= _commits.Count) { SetStatus("请先在列表中选择一个提交。", true); return; }
        await GuardAsync(async () =>
        {
            var detail = await _wb.GetCommitAsync(AccountId, target.Value.Owner, target.Value.Repo, _commits[CommitList.SelectedIndex].Sha);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"提交：{detail.Info.Sha}");
            sb.AppendLine($"作者：{detail.Info.AuthorName} <{detail.Info.AuthorEmail}>  {detail.Info.AuthorDate:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"链接：{detail.Info.HtmlUrl}");
            sb.AppendLine().AppendLine(detail.Info.Message).AppendLine();
            sb.AppendLine($"文件变更（{detail.Files.Count} 个）{(detail.Stats is null ? string.Empty : $"：+{detail.Stats.Additions} -{detail.Stats.Deletions}")}");
            foreach (var f in detail.Files)
            {
                sb.AppendLine($"── {f.Status}  {f.Filename}  (+{f.Additions} -{f.Deletions})");
                if (!string.IsNullOrEmpty(f.Patch)) sb.AppendLine(f.Patch).AppendLine();
            }

            CommitOutputBox.Text = sb.ToString();
            SetStatus($"已查看提交 {Short(detail.Info.Sha)}：{detail.Files.Count} 个文件变更。", false, true);
        });
    }

    private async void CompareButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        var baseRef = CompareBaseBox.Text.Trim();
        var headRef = CompareHeadBox.Text.Trim();
        if (baseRef.Length == 0 || headRef.Length == 0) { SetStatus("比较需要填写基准 base 与目标 head（分支/Tag/SHA）。", true); return; }
        await GuardAsync(async () =>
        {
            var cmp = await _wb.CompareCommitsAsync(AccountId, target.Value.Owner, target.Value.Repo, baseRef, headRef);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"比较：{baseRef} … {headRef}");
            sb.AppendLine($"状态：{cmp.Status} · 领先 {cmp.AheadBy} 个提交 · 落后 {cmp.BehindBy} 个提交 · 共 {cmp.TotalCommits} 个提交");
            sb.AppendLine(cmp.HtmlUrl).AppendLine();
            sb.AppendLine($"提交（{cmp.Commits.Count}）");
            foreach (var c in cmp.Commits) sb.AppendLine($"  {Short(c.Sha)} · {c.AuthorName} · {FirstLine(c.Message)}");
            sb.AppendLine().AppendLine($"文件变更（{cmp.Files.Count}）");
            foreach (var f in cmp.Files)
            {
                sb.AppendLine($"── {f.Status}  {f.Filename}  (+{f.Additions} -{f.Deletions})");
                if (!string.IsNullOrEmpty(f.Patch)) sb.AppendLine(f.Patch).AppendLine();
            }

            CommitOutputBox.Text = sb.ToString();
            SetStatus($"比较完成：{baseRef}…{headRef}，领先 {cmp.AheadBy}、落后 {cmp.BehindBy}，{cmp.Files.Count} 个文件变更。", false, true);
        });
    }

    // ───────── Issues ─────────
    private static string SelectedCombo(ComboBox combo) => (combo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "open";

    private async Task LoadIssuesCoreAsync(string owner, string repo)
    {
        var list = await _wb.ListIssuesAsync(AccountId, owner, repo, SelectedCombo(IssueStateCombo), 1);
        _issues = list.Where(i => !i.IsPullRequest).ToList();
        IssueList.ItemsSource = _issues.Select(i => new ItemVm { Label = $"#{i.Number}  [{i.State}]  {i.Title}  ·  {i.UserLogin}  ·  {i.Comments} 条评论" }).ToList();
        IssueOutputBox.Text = string.Empty;
    }

    private async void LoadIssuesButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        await GuardAsync(async () => { await LoadIssuesCoreAsync(target.Value.Owner, target.Value.Repo); SetStatus($"已加载 {_issues.Count} 个 Issue（状态 {SelectedCombo(IssueStateCombo)}）。", false, true); });
    }

    private async void IssueList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || IssueList.SelectedIndex < 0 || IssueList.SelectedIndex >= _issues.Count) return;
        var target = Target();
        if (target is null) return;
        var issue = _issues[IssueList.SelectedIndex];
        try
        {
            var comments = await _wb.ListIssueCommentsAsync(AccountId, target.Value.Owner, target.Value.Repo, issue.Number);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"#{issue.Number} [{issue.State}] {issue.Title}");
            sb.AppendLine($"作者：{issue.UserLogin} · 创建 {issue.CreatedAt:yyyy-MM-dd HH:mm} · 更新 {issue.UpdatedAt:yyyy-MM-dd HH:mm}");
            if (issue.Labels.Count > 0) sb.AppendLine("标签：" + string.Join("、", issue.Labels));
            sb.AppendLine($"链接：{issue.HtmlUrl}").AppendLine().AppendLine(string.IsNullOrEmpty(issue.Body) ? "（无正文）" : issue.Body).AppendLine();
            sb.AppendLine($"评论（{comments.Count}）");
            foreach (var c in comments) sb.AppendLine($"── {c.UserLogin} · {c.CreatedAt:yyyy-MM-dd HH:mm}").AppendLine(c.Body).AppendLine();
            IssueOutputBox.Text = sb.ToString();
            IssueTitleBox.Text = issue.Title;
            IssueBodyBox.Text = issue.Body;
        }
        catch (UploadException ex)
        {
            SetStatus(ex.Message, true);
        }
    }

    private async void CreateIssueButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        await GuardAsync(async () =>
        {
            var created = await _wb.CreateIssueAsync(AccountId, target.Value.Owner, target.Value.Repo, IssueTitleBox.Text, IssueBodyBox.Text);
            IssueTitleBox.Text = string.Empty;
            IssueBodyBox.Text = string.Empty;
            await LoadIssuesCoreAsync(target.Value.Owner, target.Value.Repo);
            SetStatus($"已创建 Issue #{created.Number}：{created.Title}。", false, true);
        });
    }

    private async void CloseIssueButton_Click(object sender, RoutedEventArgs e) => await ChangeIssueStateAsync("closed");
    private async void ReopenIssueButton_Click(object sender, RoutedEventArgs e) => await ChangeIssueStateAsync("open");

    private async Task ChangeIssueStateAsync(string state)
    {
        var target = Target();
        if (target is null) return;
        if (IssueList.SelectedIndex < 0 || IssueList.SelectedIndex >= _issues.Count) { SetStatus("请先选择一个 Issue。", true); return; }
        var number = _issues[IssueList.SelectedIndex].Number;
        await GuardAsync(async () =>
        {
            var updated = await _wb.UpdateIssueAsync(AccountId, target.Value.Owner, target.Value.Repo, number, null, null, state);
            await LoadIssuesCoreAsync(target.Value.Owner, target.Value.Repo);
            SetStatus($"Issue #{updated.Number} 已{(state == "closed" ? "关闭" : "重新打开")}。", false, true);
        });
    }

    private async void CommentIssueButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        if (IssueList.SelectedIndex < 0 || IssueList.SelectedIndex >= _issues.Count) { SetStatus("请先选择一个 Issue。", true); return; }
        var number = _issues[IssueList.SelectedIndex].Number;
        await GuardAsync(async () =>
        {
            var comment = await _wb.AddIssueCommentAsync(AccountId, target.Value.Owner, target.Value.Repo, number, IssueCommentBox.Text);
            IssueCommentBox.Text = string.Empty;
            await LoadIssuesCoreAsync(target.Value.Owner, target.Value.Repo);
            SetStatus($"已给 Issue #{number} 添加评论（id={comment.Id}）。", false, true);
        });
    }

    // ───────── Pull Requests ─────────
    private async Task LoadPullsCoreAsync(string owner, string repo)
    {
        _pulls = await _wb.ListPullRequestsAsync(AccountId, owner, repo, SelectedCombo(PullStateCombo), 1);
        PullList.ItemsSource = _pulls.Select(p => new ItemVm { Label = $"#{p.Number}  [{p.State}{(p.Merged ? " · merged" : string.Empty)}{(p.Draft ? " · draft" : string.Empty)}]  {p.Title}  ·  {p.HeadRef} → {p.BaseRef}  ·  {p.UserLogin}" }).ToList();
        PullOutputBox.Text = string.Empty;
    }

    private async void LoadPullsButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        await GuardAsync(async () => { await LoadPullsCoreAsync(target.Value.Owner, target.Value.Repo); SetStatus($"已加载 {_pulls.Count} 个 Pull Request（状态 {SelectedCombo(PullStateCombo)}）。", false, true); });
    }

    private void PullList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || PullList.SelectedIndex < 0 || PullList.SelectedIndex >= _pulls.Count) return;
        var p = _pulls[PullList.SelectedIndex];
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"#{p.Number} [{p.State}{(p.Merged ? " · merged" : string.Empty)}{(p.Draft ? " · draft" : string.Empty)}] {p.Title}");
        sb.AppendLine($"作者：{p.UserLogin} · {p.HeadRef} ({Short(p.HeadSha)}) → {p.BaseRef} ({Short(p.BaseSha)})");
        sb.AppendLine($"提交 {p.Commits} · 文件 {p.ChangedFiles} · +{p.Additions} -{p.Deletions} · 评论 {p.Comments} · 可合并：{p.Mergeable?.ToString() ?? "未知"}");
        sb.AppendLine($"链接：{p.HtmlUrl}").AppendLine().AppendLine(string.IsNullOrEmpty(p.Body) ? "（无正文）" : p.Body);
        PullOutputBox.Text = sb.ToString();
    }

    private async void CreatePullButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        await GuardAsync(async () =>
        {
            var created = await _wb.CreatePullRequestAsync(AccountId, target.Value.Owner, target.Value.Repo, PullTitleBox.Text, PullHeadBox.Text, PullBaseBox.Text, PullBodyBox.Text);
            PullTitleBox.Text = string.Empty;
            PullBodyBox.Text = string.Empty;
            await LoadPullsCoreAsync(target.Value.Owner, target.Value.Repo);
            SetStatus($"已创建 Pull Request #{created.Number}：{created.Title}（{created.HeadRef} → {created.BaseRef}）。", false, true);
        });
    }

    private async void ClosePullButton_Click(object sender, RoutedEventArgs e) => await ChangePullStateAsync("closed");
    private async void ReopenPullButton_Click(object sender, RoutedEventArgs e) => await ChangePullStateAsync("open");

    private async Task ChangePullStateAsync(string state)
    {
        var target = Target();
        if (target is null) return;
        if (PullList.SelectedIndex < 0 || PullList.SelectedIndex >= _pulls.Count) { SetStatus("请先选择一个 Pull Request。", true); return; }
        var number = _pulls[PullList.SelectedIndex].Number;
        await GuardAsync(async () =>
        {
            var updated = await _wb.UpdatePullRequestAsync(AccountId, target.Value.Owner, target.Value.Repo, number, null, null, state);
            await LoadPullsCoreAsync(target.Value.Owner, target.Value.Repo);
            SetStatus($"Pull Request #{updated.Number} 已{(state == "closed" ? "关闭" : "重新打开")}。", false, true);
        });
    }

    private async void MergePullButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        if (PullList.SelectedIndex < 0 || PullList.SelectedIndex >= _pulls.Count) { SetStatus("请先选择一个 Pull Request。", true); return; }
        var pr = _pulls[PullList.SelectedIndex];
        var method = SelectedCombo(MergeMethodCombo);
        if (MessageBox.Show(Window.GetWindow(this), $"确定以 {method} 方式合并 Pull Request #{pr.Number}「{pr.Title}」吗？", "合并 Pull Request", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await GuardAsync(async () =>
        {
            var merged = await _wb.MergePullRequestAsync(AccountId, target.Value.Owner, target.Value.Repo, pr.Number, null, null, method);
            await LoadPullsCoreAsync(target.Value.Owner, target.Value.Repo);
            PullOutputBox.Text = $"合并结果：merged={merged.Merged} · sha={merged.Sha}\n{merged.Message}";
            SetStatus(merged.Merged ? $"已合并 Pull Request #{pr.Number}（{Short(merged.Sha)}）。" : $"GitHub 未合并 Pull Request #{pr.Number}：{merged.Message}", !merged.Merged, merged.Merged);
        });
    }

    private async void PullFilesButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        if (PullList.SelectedIndex < 0 || PullList.SelectedIndex >= _pulls.Count) { SetStatus("请先选择一个 Pull Request。", true); return; }
        var number = _pulls[PullList.SelectedIndex].Number;
        await GuardAsync(async () =>
        {
            var files = await _wb.ListPullRequestFilesAsync(AccountId, target.Value.Owner, target.Value.Repo, number);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Pull Request #{number} 文件变更（{files.Count} 个）").AppendLine();
            foreach (var f in files)
            {
                sb.AppendLine($"── {f.Status}  {f.Filename}  (+{f.Additions} -{f.Deletions})");
                if (!string.IsNullOrEmpty(f.Patch)) sb.AppendLine(f.Patch).AppendLine();
            }

            PullOutputBox.Text = sb.ToString();
            SetStatus($"Pull Request #{number} 有 {files.Count} 个文件变更。", false, true);
        });
    }

    // ───────── Actions ─────────
    private async Task LoadRunsCoreAsync(string owner, string repo)
    {
        _runs = await _wb.ListWorkflowRunsAsync(AccountId, owner, repo, 1);
        RunList.ItemsSource = _runs.Select(r => new ItemVm { Label = $"#{r.RunNumber}  {r.Name}  ·  {r.Status}/{r.Conclusion ?? "-"}  ·  {r.HeadBranch}  ·  {r.Event}  ·  {r.CreatedAt?.ToLocalTime():MM-dd HH:mm}  ·  run {r.Id}" }).ToList();
    }

    private async void LoadRunsButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        await GuardAsync(async () => { await LoadRunsCoreAsync(target.Value.Owner, target.Value.Repo); SetStatus($"已加载 {_runs.Count} 条 Actions 运行记录。", false, true); });
    }

    private async void RerunButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        if (RunList.SelectedIndex < 0 || RunList.SelectedIndex >= _runs.Count) { SetStatus("请先选择一条 Actions 运行记录。", true); return; }
        var run = _runs[RunList.SelectedIndex];
        await GuardAsync(async () => { await _wb.RerunWorkflowRunAsync(AccountId, target.Value.Owner, target.Value.Repo, run.Id); SetStatus($"已请求重新运行 Actions run {run.Id}（{run.Name}）。", false, true); });
    }

    private async void CancelRunButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        if (RunList.SelectedIndex < 0 || RunList.SelectedIndex >= _runs.Count) { SetStatus("请先选择一条 Actions 运行记录。", true); return; }
        var run = _runs[RunList.SelectedIndex];
        if (MessageBox.Show(Window.GetWindow(this), $"确定取消 Actions run {run.Id}（{run.Name}）吗？", "取消运行", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await GuardAsync(async () => { await _wb.CancelWorkflowRunAsync(AccountId, target.Value.Owner, target.Value.Repo, run.Id); SetStatus($"已请求取消 Actions run {run.Id}（{run.Name}）。", false, true); });
    }

    // ───────── 标签（仓库 Labels / Issue 与 PR 标签） ─────────
    private List<GitHubLabel> _labels = new();

    private static List<string> SplitLabels(string text) => text.Split(new[] { ',', '，', ';', '；' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    private static string LabelNames(IEnumerable<GitHubLabel> labels) => string.Join("、", labels.Select(l => l.Name));

    private async void AddIssueLabelButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        if (IssueList.SelectedIndex < 0 || IssueList.SelectedIndex >= _issues.Count) { SetStatus("请先在 Issues 列表中选择一个 Issue 或 PR。", true); return; }
        var number = _issues[IssueList.SelectedIndex].Number;
        var names = SplitLabels(IssueLabelBox.Text);
        if (names.Count == 0) { SetStatus("请在标签输入框中填写标签名（多个用逗号分隔）。", true); return; }
        await GuardAsync(async () =>
        {
            var labels = await _wb.AddIssueLabelsAsync(AccountId, target.Value.Owner, target.Value.Repo, number, names);
            IssueLabelBox.Text = string.Empty;
            await LoadIssuesCoreAsync(target.Value.Owner, target.Value.Repo);
            IssueOutputBox.Text = $"Issue #{number} 当前标签：{(labels.Count == 0 ? "（无）" : LabelNames(labels))}";
            SetStatus($"已给 #{number} 添加标签：{string.Join("、", names)}。", false, true);
        });
    }

    private async void RemoveIssueLabelButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        if (IssueList.SelectedIndex < 0 || IssueList.SelectedIndex >= _issues.Count) { SetStatus("请先在 Issues 列表中选择一个 Issue 或 PR。", true); return; }
        var number = _issues[IssueList.SelectedIndex].Number;
        var names = SplitLabels(IssueLabelBox.Text);
        if (names.Count == 0) { SetStatus("请在标签输入框中填写要移除的标签名（多个用逗号分隔）。", true); return; }
        await GuardAsync(async () =>
        {
            List<GitHubLabel> remaining = _issues[IssueList.SelectedIndex].Labels.Select(n => new GitHubLabel { Name = n }).ToList();
            foreach (var name in names)
            {
                remaining = await _wb.RemoveIssueLabelAsync(AccountId, target.Value.Owner, target.Value.Repo, number, name);
            }

            IssueLabelBox.Text = string.Empty;
            await LoadIssuesCoreAsync(target.Value.Owner, target.Value.Repo);
            IssueOutputBox.Text = $"Issue #{number} 当前标签：{(remaining.Count == 0 ? "（无）" : LabelNames(remaining))}";
            SetStatus($"已从 #{number} 移除标签：{string.Join("、", names)}。", false, true);
        });
    }

    private async Task LoadLabelsCoreAsync(string owner, string repo)
    {
        _labels = await _wb.ListLabelsAsync(AccountId, owner, repo);
        LabelList.ItemsSource = _labels.Select(l => new ItemVm { Label = $"{l.Name}  #{l.Color}  {(string.IsNullOrEmpty(l.Description) ? string.Empty : "· " + l.Description)}" }).ToList();
        LabelOutputBox.Text = $"仓库 {owner}/{repo} 共有 {_labels.Count} 个标签：\n" + string.Join("\n", _labels.Select(l => $"  {l.Name}  #{l.Color}  {l.Description}"));
    }

    private async void LoadLabelsButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        await GuardAsync(async () => { await LoadLabelsCoreAsync(target.Value.Owner, target.Value.Repo); SetStatus($"已加载 {_labels.Count} 个仓库标签。", false, true); });
    }

    private async void CreateLabelButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        await GuardAsync(async () =>
        {
            var created = await _wb.CreateLabelAsync(AccountId, target.Value.Owner, target.Value.Repo, LabelNameBox.Text, LabelColorBox.Text, LabelDescBox.Text);
            LabelNameBox.Text = string.Empty;
            LabelColorBox.Text = string.Empty;
            LabelDescBox.Text = string.Empty;
            await LoadLabelsCoreAsync(target.Value.Owner, target.Value.Repo);
            SetStatus($"已新建标签 {created.Name}（#{created.Color}）。", false, true);
        });
    }

    private async void DeleteLabelButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        if (LabelList.SelectedIndex < 0 || LabelList.SelectedIndex >= _labels.Count) { SetStatus("请先在列表中选择要删除的标签。", true); return; }
        var name = _labels[LabelList.SelectedIndex].Name;
        if (MessageBox.Show(Window.GetWindow(this), $"确定删除仓库标签「{name}」吗？所有 Issue/PR 上该标签也会被移除。", "删除标签", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await GuardAsync(async () => { await _wb.DeleteLabelAsync(AccountId, target.Value.Owner, target.Value.Repo, name); await LoadLabelsCoreAsync(target.Value.Owner, target.Value.Repo); SetStatus($"已删除标签 {name}。", false, true); });
    }

    private async void RenameLabelButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        if (LabelList.SelectedIndex < 0 || LabelList.SelectedIndex >= _labels.Count) { SetStatus("请先在列表中选择要重命名的标签。", true); return; }
        var oldName = _labels[LabelList.SelectedIndex].Name;
        var newName = string.IsNullOrWhiteSpace(LabelNameBox.Text) ? null : LabelNameBox.Text.Trim();
        if (newName is null && string.IsNullOrWhiteSpace(LabelColorBox.Text) && string.IsNullOrWhiteSpace(LabelDescBox.Text)) { SetStatus("请在名称框填写新名称（或在颜色/说明框填写要更新的值）。", true); return; }
        await GuardAsync(async () =>
        {
            var updated = await _wb.UpdateLabelAsync(AccountId, target.Value.Owner, target.Value.Repo, oldName, newName, string.IsNullOrWhiteSpace(LabelColorBox.Text) ? null : LabelColorBox.Text, string.IsNullOrWhiteSpace(LabelDescBox.Text) ? null : LabelDescBox.Text);
            LabelNameBox.Text = string.Empty;
            LabelColorBox.Text = string.Empty;
            LabelDescBox.Text = string.Empty;
            await LoadLabelsCoreAsync(target.Value.Owner, target.Value.Repo);
            SetStatus($"已更新标签：{oldName} → {updated.Name}（#{updated.Color}）。", false, true);
        });
    }

    private async void UpdateLabelButton_Click(object sender, RoutedEventArgs e)
    {
        var target = Target();
        if (target is null) return;
        if (LabelList.SelectedIndex < 0 || LabelList.SelectedIndex >= _labels.Count) { SetStatus("请先在列表中选择要更新的标签。", true); return; }
        var name = _labels[LabelList.SelectedIndex].Name;
        if (string.IsNullOrWhiteSpace(LabelColorBox.Text) && string.IsNullOrWhiteSpace(LabelDescBox.Text)) { SetStatus("请在颜色框或说明框填写要更新的内容。", true); return; }
        await GuardAsync(async () =>
        {
            var updated = await _wb.UpdateLabelAsync(AccountId, target.Value.Owner, target.Value.Repo, name, null, string.IsNullOrWhiteSpace(LabelColorBox.Text) ? null : LabelColorBox.Text, string.IsNullOrWhiteSpace(LabelDescBox.Text) ? null : LabelDescBox.Text);
            LabelColorBox.Text = string.Empty;
            LabelDescBox.Text = string.Empty;
            await LoadLabelsCoreAsync(target.Value.Owner, target.Value.Repo);
            SetStatus($"已更新标签 {updated.Name} 的颜色/说明。", false, true);
        });
    }
}
