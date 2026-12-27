using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GithubUP.Core;

namespace GithubUP.App;

public sealed class ReleaseVm
{
    public ReleaseVm(GitHubRelease release)
    {
        Release = release;
    }

    public GitHubRelease Release { get; }
    public long Id => Release.Id;
    public string TagText => Release.TagName;
    public string TitleText => string.IsNullOrWhiteSpace(Release.Name) ? Release.TagName : Release.Name!;
    public string SummaryText => $"{(Release.Draft ? "草稿" : Release.Prerelease ? "预发布" : "已发布")} · {(Release.Assets?.Count ?? 0)} 个附件 · id {Release.Id}";
    public Visibility DraftVisibility => Release.Draft ? Visibility.Visible : Visibility.Collapsed;
    public Visibility PrereleaseVisibility => Release.Prerelease ? Visibility.Visible : Visibility.Collapsed;
}

public sealed class ReleaseAssetVm
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string SizeText { get; init; } = string.Empty;
}

public partial class ReleasesPage : UserControl, INavigable
{
    private readonly MainWindow _host;
    private readonly GitHubAdminService _admin;
    private bool _ready;
    private bool _busy;
    private bool _loadingList;
    private bool _loadingEditor;
    private bool _editorEnabled;
    private string _ownerLoaded = string.Empty;
    private string _repoLoaded = string.Empty;
    private GitHubRelease? _current;
    private bool _isNewRelease;
    private string _lastLoginAuto = string.Empty;

    public ReleasesPage(MainWindow host)
    {
        InitializeComponent();
        _host = host;
        _admin = new GitHubAdminService(AppHost.Accounts, AppHost.Settings);
        AppHost.Accounts.Changed += () => Dispatcher.BeginInvoke(RefreshAccounts);
        RepoPicker.RepositoryPicked += OnRepositoryPicked;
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
        AccountCombo.DisplayMemberPath = "Label";
        AccountCombo.ItemsSource = vms;
        var pick = vms.FirstOrDefault(v => v.Info.Id == previous) ?? vms.FirstOrDefault(v => v.Info.IsDefault) ?? vms.FirstOrDefault();
        AccountCombo.SelectedItem = pick;
        RepoPicker.SetAccount(pick?.Info.Id);
        if (pick is not null && (string.IsNullOrWhiteSpace(OwnerBox.Text) || string.Equals(OwnerBox.Text.Trim(), _lastLoginAuto, StringComparison.OrdinalIgnoreCase)))
        {
            OwnerBox.Text = pick.Info.Login;
            _lastLoginAuto = pick.Info.Login;
        }

        if (accounts.Count == 0)
        {
            SetStatus("还没有可用账号。请先到「账号」页添加 GitHub 令牌。", true);
        }
        else if (StatusText.Text.StartsWith("还没有可用账号", StringComparison.Ordinal))
        {
            SetStatus("填写所有者与仓库名，然后点击「加载 Releases」。", false);
        }

        UpdateButtons();
    }

    private void AccountCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || AccountCombo.SelectedItem is not AccountVm vm) return;
        if (string.IsNullOrWhiteSpace(OwnerBox.Text) || string.Equals(OwnerBox.Text.Trim(), _lastLoginAuto, StringComparison.OrdinalIgnoreCase))
        {
            OwnerBox.Text = vm.Info.Login;
            _lastLoginAuto = vm.Info.Login;
        }

        RepoPicker.SetAccount(vm.Info.Id);
    }

    private void OnRepositoryPicked(object? sender, RepoPickedEventArgs e)
    {
        var repo = e.Repo;
        OwnerBox.Text = repo.Owner?.Login ?? repo.FullName.Split('/').FirstOrDefault() ?? string.Empty;
        RepoBox.Text = repo.Name;
        _lastLoginAuto = OwnerBox.Text.Trim();
        SetStatus($"已选择仓库 {repo.FullName}，点击「加载 Releases」查看该仓库的发布。", false);
        UpdateButtons();
    }

    private void Target_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_ready) UpdateButtons();
    }

    private void SetStatus(string text, bool error = false, bool success = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = (Brush)FindResource(error ? "DangerBrush" : success ? "SuccessBrush" : "MutedBrush");
    }

    private void SetBusy(bool busy, string? status = null)
    {
        _busy = busy;
        if (status is not null) SetStatus(status, false);
        ApplyEditorEnabled();
        UpdateButtons();
    }

    private void SetEditorEnabled(bool enabled)
    {
        _editorEnabled = enabled;
        ApplyEditorEnabled();
    }

    private void ApplyEditorEnabled()
    {
        var en = _editorEnabled && !_busy;
        TagBox.IsEnabled = en;
        NameBox.IsEnabled = en;
        BodyBox.IsEnabled = en;
        DraftCheck.IsEnabled = en;
        PrereleaseCheck.IsEnabled = en;
    }

    private void UpdateButtons()
    {
        if (!_ready) return;
        var hasAccount = AppHost.Accounts.Accounts.Count > 0;
        var validTarget = NameValidator.ValidateOwner(OwnerBox.Text) is null && NameValidator.ValidateRepoName(RepoBox.Text) is null;
        LoadButton.IsEnabled = !_busy && hasAccount && validTarget;
        OpenRepoButton.IsEnabled = !_busy && validTarget;
        NewReleaseButton.IsEnabled = !_busy && hasAccount && validTarget;
        SaveReleaseButton.IsEnabled = !_busy && hasAccount && validTarget && _editorEnabled && (_isNewRelease || _current is not null);
        DeleteReleaseButton.IsEnabled = !_busy && !_isNewRelease && _current is not null;
        UploadAssetsButton.IsEnabled = !_busy && !_isNewRelease && _current is not null && hasAccount;
        OpenReleaseButton.IsEnabled = !_busy && !_isNewRelease && _current is not null;
    }

    private void ShowError(string title, UploadException ex)
    {
        var detail = string.IsNullOrWhiteSpace(ex.Detail) ? string.Empty : "\n\n原始输出（尾部）：\n" + (ex.Detail.Length > 800 ? ex.Detail[^800..] : ex.Detail);
        MessageBox.Show(Window.GetWindow(this), ex.Message + AppHost.Log.Redactor.Redact(detail), title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private bool EnsureLoadedTarget()
    {
        if (_ownerLoaded.Length == 0 || _repoLoaded.Length == 0)
        {
            SetStatus("请先点击「加载 Releases」。", true);
            return false;
        }

        if (!string.Equals(OwnerBox.Text.Trim(), _ownerLoaded, StringComparison.OrdinalIgnoreCase) || !string.Equals(RepoBox.Text.Trim(), _repoLoaded, StringComparison.OrdinalIgnoreCase))
        {
            SetStatus("上方仓库已经更改，请先点击「加载 Releases」刷新列表后再操作。", true);
            return false;
        }

        return true;
    }

    private async void LoadButton_Click(object sender, RoutedEventArgs e) => await LoadReleasesAsync();

    private async Task LoadReleasesAsync(long? selectReleaseId = null)
    {
        if (_busy) return;
        if (AppHost.Accounts.Accounts.Count == 0)
        {
            SetStatus("还没有可用账号。请先到「账号」页添加 GitHub 令牌。", true);
            return;
        }

        var owner = OwnerBox.Text.Trim();
        var repo = RepoBox.Text.Trim();
        var error = NameValidator.ValidateOwner(owner) ?? NameValidator.ValidateRepoName(repo);
        if (error is not null)
        {
            SetStatus(error, true);
            return;
        }

        var accountId = (AccountCombo.SelectedItem as AccountVm)?.Info.Id;
        SetBusy(true, $"正在加载 {owner}/{repo} 的 Releases…");
        try
        {
            var list = await _admin.ListReleasesAsync(accountId, owner, repo);
            _ownerLoaded = owner;
            _repoLoaded = repo;
            var vms = list.Select(r => new ReleaseVm(r)).ToList();
            _loadingList = true;
            ReleaseList.ItemsSource = vms;
            _loadingList = false;
            EmptyText.Visibility = vms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = "这个仓库还没有 Release。\n\n点击「新建 Release」，或到「上传」页用发布附件模式自动创建。";
            SetBusy(false);
            var pick = selectReleaseId.HasValue ? vms.FirstOrDefault(v => v.Id == selectReleaseId.Value) : vms.FirstOrDefault();
            if (pick is not null)
            {
                ReleaseList.SelectedItem = pick;
                ReleaseList.ScrollIntoView(pick);
            }
            else
            {
                ShowNoSelection(vms.Count == 0 ? "这个仓库还没有 Release。点击「新建 Release」，或到「上传」页用发布附件模式自动创建。" : "从左侧选择一个 Release 查看或修改，或点击「新建 Release」。");
            }

            SetStatus($"{owner}/{repo} 共有 {vms.Count} 个 Release。", false, true);
        }
        catch (UploadException ex)
        {
            SetBusy(false);
            SetStatus(ex.Message, true);
            ShowError("加载 Releases 失败", ex);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            SetStatus("加载 Releases 失败：" + ex.Message, true);
        }
    }

    private void ShowNoSelection(string placeholder)
    {
        _current = null;
        _isNewRelease = false;
        _loadingEditor = true;
        TagBox.Text = string.Empty;
        NameBox.Text = string.Empty;
        BodyBox.Text = string.Empty;
        DraftCheck.IsChecked = false;
        PrereleaseCheck.IsChecked = false;
        ReleaseIdText.Text = string.Empty;
        _loadingEditor = false;
        BodyBox.Visibility = Visibility.Collapsed;
        EditorPlaceholder.Text = placeholder;
        EditorPlaceholder.Visibility = Visibility.Visible;
        AssetsList.ItemsSource = null;
        AssetsHeader.Text = "附件（0）";
        NoAssetsText.Text = "还没有附件。点击「上传附件到此 Release →」选择文件或文件夹。";
        NoAssetsText.Visibility = Visibility.Visible;
        SaveReleaseButton.Content = "保存修改";
        EditorHint.Text = string.Empty;
        SetEditorEnabled(false);
        UpdateButtons();
    }

    private void PopulateEditor(GitHubRelease r)
    {
        _loadingEditor = true;
        TagBox.Text = r.TagName;
        NameBox.Text = r.Name ?? string.Empty;
        BodyBox.Text = r.Body ?? string.Empty;
        DraftCheck.IsChecked = r.Draft;
        PrereleaseCheck.IsChecked = r.Prerelease;
        ReleaseIdText.Text = $"id {r.Id} · {(r.Draft ? "草稿" : r.Prerelease ? "预发布" : "已发布")}";
        ReleaseIdText.ToolTip = r.HtmlUrl;
        _loadingEditor = false;
        BodyBox.Visibility = Visibility.Visible;
        EditorPlaceholder.Visibility = Visibility.Collapsed;
        SaveReleaseButton.Content = "保存修改";
        EditorHint.Text = $"id {r.Id}";
        var assets = (r.Assets ?? new List<GitHubAsset>()).Select(a => new ReleaseAssetVm { Id = a.Id, Name = a.Name, SizeText = TaskManager.FormatBytes(a.Size) }).ToList();
        AssetsList.ItemsSource = assets;
        AssetsHeader.Text = $"附件（{assets.Count}）";
        NoAssetsText.Text = "还没有附件。点击「上传附件到此 Release →」选择文件或文件夹。";
        NoAssetsText.Visibility = assets.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SetEditorEnabled(true);
        UpdateButtons();
    }

    private void ReleaseList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _loadingList || _busy) return;
        if (ReleaseList.SelectedItem is not ReleaseVm vm)
        {
            return;
        }

        _isNewRelease = false;
        _current = vm.Release;
        PopulateEditor(vm.Release);
    }

    private void NewRelease_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (AppHost.Accounts.Accounts.Count == 0)
        {
            SetStatus("还没有可用账号。请先到「账号」页添加 GitHub 令牌。", true);
            return;
        }

        if (NameValidator.ValidateOwner(OwnerBox.Text) is not null || NameValidator.ValidateRepoName(RepoBox.Text) is not null)
        {
            SetStatus("请先填写有效的所有者与仓库名。", true);
            return;
        }

        if (!string.Equals(OwnerBox.Text.Trim(), _ownerLoaded, StringComparison.OrdinalIgnoreCase) || !string.Equals(RepoBox.Text.Trim(), _repoLoaded, StringComparison.OrdinalIgnoreCase))
        {
            // 允许在尚未加载列表时新建：以当前字段为目标。
            _ownerLoaded = OwnerBox.Text.Trim();
            _repoLoaded = RepoBox.Text.Trim();
        }

        _loadingList = true;
        ReleaseList.SelectedItem = null;
        _loadingList = false;
        _current = null;
        _isNewRelease = true;
        _loadingEditor = true;
        TagBox.Text = string.Empty;
        NameBox.Text = string.Empty;
        BodyBox.Text = string.Empty;
        DraftCheck.IsChecked = false;
        PrereleaseCheck.IsChecked = false;
        ReleaseIdText.Text = "新 Release（尚未创建）";
        _loadingEditor = false;
        BodyBox.Visibility = Visibility.Visible;
        EditorPlaceholder.Visibility = Visibility.Collapsed;
        AssetsList.ItemsSource = null;
        AssetsHeader.Text = "附件（0）";
        NoAssetsText.Text = "新建并保存 Release 后，可点击「上传附件到此 Release →」上传文件。";
        NoAssetsText.Visibility = Visibility.Visible;
        SaveReleaseButton.Content = "创建 Release";
        EditorHint.Text = "新建";
        SetEditorEnabled(true);
        UpdateButtons();
        SetStatus("填写 tag、标题与说明后点击「创建 Release」。", false);
        TagBox.Focus();
    }

    private async void SaveRelease_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!_isNewRelease && _current is null) return;
        if (!EnsureLoadedTarget()) return;
        var tag = TagBox.Text.Trim();
        var tagError = NameValidator.ValidateTagName(tag);
        if (tagError is not null)
        {
            SetStatus(tagError, true);
            return;
        }

        var creating = _isNewRelease;
        var owner = _ownerLoaded;
        var repo = _repoLoaded;
        var accountId = (AccountCombo.SelectedItem as AccountVm)?.Info.Id;
        var name = NameBox.Text.Trim();
        var body = BodyBox.Text ?? string.Empty;
        var draft = DraftCheck.IsChecked == true;
        var prerelease = PrereleaseCheck.IsChecked == true;
        SetBusy(true, creating ? $"正在创建 Release {tag}…" : $"正在保存 Release {tag}…");
        try
        {
            GitHubRelease saved;
            if (creating)
            {
                saved = await _admin.CreateReleaseAsync(accountId, owner, repo, tag, name, body, draft, prerelease);
            }
            else
            {
                saved = await _admin.UpdateReleaseAsync(accountId, owner, repo, _current!.Id, tag, name, body, draft, prerelease);
            }

            AppHost.Log.Info($"Releases 页面{(creating ? "创建" : "修改")} {owner}/{repo} {saved.TagName}（id={saved.Id}）");
            SetBusy(false);
            await LoadReleasesAsync(saved.Id);
            SetStatus($"{(creating ? "已创建" : "已保存")} Release {saved.TagName}（id={saved.Id}）· {saved.HtmlUrl}", false, true);
        }
        catch (UploadException ex)
        {
            SetBusy(false);
            SetStatus(ex.Message, true);
            ShowError(creating ? "创建 Release 失败" : "保存 Release 失败", ex);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            SetStatus("保存 Release 失败：" + ex.Message, true);
        }
    }

    private async void DeleteRelease_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _current is null || _isNewRelease) return;
        if (!EnsureLoadedTarget()) return;
        var release = _current;
        var owner = _ownerLoaded;
        var repo = _repoLoaded;
        var answer = MessageBox.Show(Window.GetWindow(this),
            $"永久删除 Release {release.TagName}（id={release.Id}）？\n\n它的标题、说明与 Releases 中的附件记录会从 GitHub 移除；git tag 不会被删除，已下载到本地的附件不受影响。此操作不可恢复。",
            "删除 Release", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        var accountId = (AccountCombo.SelectedItem as AccountVm)?.Info.Id;
        SetBusy(true, $"正在删除 Release {release.TagName}…");
        try
        {
            await _admin.DeleteReleaseAsync(accountId, owner, repo, release.Id);
            AppHost.Log.Info($"Releases 页面删除 {owner}/{repo} Release {release.TagName}（id={release.Id}）");
            SetBusy(false);
            await LoadReleasesAsync();
            SetStatus($"已删除 Release {release.TagName}（id={release.Id}）；对应的 git tag 仍保留。", false, true);
        }
        catch (UploadException ex)
        {
            SetBusy(false);
            SetStatus(ex.Message, true);
            ShowError("删除 Release 失败", ex);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            SetStatus("删除 Release 失败：" + ex.Message, true);
        }
    }

    private async void DeleteAsset_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _current is null || _isNewRelease) return;
        if (!EnsureLoadedTarget()) return;
        if (sender is not FrameworkElement fe || fe.DataContext is not ReleaseAssetVm asset) return;
        var release = _current;
        var owner = _ownerLoaded;
        var repo = _repoLoaded;
        var answer = MessageBox.Show(Window.GetWindow(this),
            $"删除 Release {release.TagName} 的附件 {asset.Name}（{asset.SizeText}）？\n\n只删除 GitHub Release 上的这个附件；不影响 git 仓库里的源码与你已经下载到本地的文件。此操作不可恢复。",
            "删除 Release 附件", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        var accountId = (AccountCombo.SelectedItem as AccountVm)?.Info.Id;
        SetBusy(true, $"正在删除附件 {asset.Name}…");
        try
        {
            await _admin.DeleteReleaseAssetAsync(accountId, owner, repo, asset.Id);
            AppHost.Log.Info($"Releases 页面删除 {owner}/{repo} Release {release.TagName} 的附件 {asset.Name}");
            SetBusy(false);
            await LoadReleasesAsync(release.Id);
            SetStatus($"已删除附件 {asset.Name}（Release {release.TagName}）。", false, true);
        }
        catch (UploadException ex)
        {
            SetBusy(false);
            SetStatus(ex.Message, true);
            ShowError("删除附件失败", ex);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            SetStatus("删除附件失败：" + ex.Message, true);
        }
    }

    private void UploadAssets_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _current is null || _isNewRelease) return;
        if (!EnsureLoadedTarget()) return;
        var accountId = (AccountCombo.SelectedItem as AccountVm)?.Info.Id;
        _host.Upload.PrepareReleaseUpload(_ownerLoaded, _repoLoaded, _current.TagName, accountId);
        _host.Navigate("upload");
    }

    private void OpenRelease_Click(object sender, RoutedEventArgs e)
    {
        if (_current is not null) OpenUrl(_current.HtmlUrl);
    }

    private void OpenRepoClick(object sender, RoutedEventArgs e)
    {
        if (NameValidator.ValidateOwner(OwnerBox.Text) is null && NameValidator.ValidateRepoName(RepoBox.Text) is null)
        {
            OpenUrl($"https://github.com/{OwnerBox.Text.Trim()}/{RepoBox.Text.Trim()}");
        }
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show("无法打开浏览器：" + ex.Message, "GithubUP", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
