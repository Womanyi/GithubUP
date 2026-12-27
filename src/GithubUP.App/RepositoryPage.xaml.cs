using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GithubUP.Core;

namespace GithubUP.App;

public partial class RepositoryPage : UserControl, INavigable
{
    private readonly MainWindow _host;
    private readonly RepositoryService _service;
    private readonly GitHubAdminService _admin;
    private bool _ready;
    private bool _busy;
    private RepoSession? _session;
    private EditableFile? _file;
    private bool _isNewFile;
    private bool _dirty;
    private bool _settingEditor;
    private bool _loadingList;
    private bool _loadingBranch;
    private string _currentDir = string.Empty;
    private string _originalText = string.Empty;
    private string _baseFileInfo = string.Empty;
    private string _lastLoginAuto = string.Empty;
    private static readonly Brush ReadOnlyBackground = new SolidColorBrush(Color.FromRgb(0xF6, 0xF7, 0xF9));

    public RepositoryPage(MainWindow host)
    {
        InitializeComponent();
        _host = host;
        _service = new RepositoryService(AppHost.Accounts, AppHost.Settings);
        _admin = new GitHubAdminService(AppHost.Accounts, AppHost.Settings);
        AppHost.Accounts.Changed += () => Dispatcher.BeginInvoke(RefreshAccounts);
        Loaded += (_, _) => RefreshAccounts();
        RepoPicker.RepositoryPicked += OnRepositoryPicked;
        _ready = true;
    }

    public void OnShown() => RefreshAccounts();

    private void RefreshAccounts()
    {
        if (!_ready)
        {
            return;
        }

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
            SetStatus("填写所有者、仓库名与分支（可留空），然后点击「访问仓库」。", false);
        }

        UpdateButtons();
    }

    private void AccountCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || AccountCombo.SelectedItem is not AccountVm vm)
        {
            return;
        }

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
        SetStatus($"已选择仓库 {repo.FullName}（默认分支 {repo.DefaultBranch}），点击「访问仓库」即可打开。", false);
        UpdateButtons();
    }

    private void SetStatus(string text, bool error = false, bool success = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = (Brush)FindResource(error ? "DangerBrush" : success ? "SuccessBrush" : "MutedBrush");
    }

    private void SetBusy(bool busy, string? status = null)
    {
        _busy = busy;
        if (status is not null)
        {
            SetStatus(status, false);
        }

        UpdateButtons();
    }

    private void UpdateButtons()
    {
        if (!_ready)
        {
            return;
        }

        var hasAccount = AppHost.Accounts.Accounts.Count > 0;
        var fileOpen = _file is not null || _isNewFile;
        AccessButton.IsEnabled = !_busy && hasAccount;
        RefreshButton.IsEnabled = !_busy && hasAccount;
        var validTarget = NameValidator.ValidateOwner(OwnerBox.Text) is null && NameValidator.ValidateRepoName(RepoBox.Text) is null;
        OpenRepoButton.IsEnabled = !_busy && (_session is not null || validTarget);
        NewFileButton.IsEnabled = !_busy && _session is not null && !_session.IsEmpty;
        UploadFilesButton.IsEnabled = !_busy && _session is not null && !_session.IsEmpty;
        UploadFoldersButton.IsEnabled = !_busy && _session is not null && !_session.IsEmpty;
        DownloadFolderButton.IsEnabled = !_busy && _session is not null && !_session.IsEmpty;
        DownloadFileButton.IsEnabled = !_busy && _session is not null && !_session.IsEmpty && _file is not null && !_isNewFile;
        UpButton.IsEnabled = !_busy && _session is not null && _currentDir.Length > 0;
        RepoSettingsButton.IsEnabled = !_busy && _session is not null && hasAccount;
        SaveButton.IsEnabled = !_busy && ((_isNewFile && !string.IsNullOrWhiteSpace(FilePathBox.Text)) || (_file is not null && _file.Editable));
        DiscardButton.IsEnabled = !_busy && fileOpen;
        DeleteButton.IsEnabled = !_busy && fileOpen;
    }

    private static string ShortSha(string? sha) => string.IsNullOrEmpty(sha) ? string.Empty : sha.Length <= 7 ? sha : sha[..7];

    private void ShowError(string title, UploadException ex)
    {
        var detail = string.IsNullOrWhiteSpace(ex.Detail) ? string.Empty : "\n\n原始输出（尾部）：\n" + (ex.Detail.Length > 800 ? ex.Detail[^800..] : ex.Detail);
        MessageBox.Show(Window.GetWindow(this), ex.Message + AppHost.Log.Redactor.Redact(detail), title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static (string Owner, string Repo) OwnerRepo(RepoSession session)
    {
        var owner = session.Repo.Owner?.Login;
        if (string.IsNullOrWhiteSpace(owner))
        {
            var slash = session.Repo.FullName.IndexOf('/');
            owner = slash > 0 ? session.Repo.FullName[..slash] : string.Empty;
        }

        var repo = session.Repo.Name;
        if (string.IsNullOrWhiteSpace(repo))
        {
            var slash = session.Repo.FullName.IndexOf('/');
            repo = slash >= 0 ? session.Repo.FullName[(slash + 1)..] : session.Repo.FullName;
        }

        return (owner ?? string.Empty, repo);
    }

    private static string RepoSummary(RepoSession session)
    {
        var parts = new List<string>
        {
            $"{session.Repo.FullName} · {(session.Repo.Private ? "私人仓库（仅自己和被邀请的人可见）" : "公开仓库（任何人可见）")}",
        };
        if (!string.IsNullOrWhiteSpace(session.Repo.Description))
        {
            parts.Add(session.Repo.Description!);
        }

        parts.Add($"默认分支 {session.Repo.DefaultBranch}");
        parts.Add($"当前分支 {session.Branch}");
        if (session.IsEmpty)
        {
            parts.Add("空仓库：还没有任何提交");
        }
        else
        {
            parts.Add($"{session.Files.Count} 个文件");
        }

        return string.Join(" · ", parts);
    }

    private void SyncSessionToUi(RepoSession session)
    {
        _session = session;
        _loadingBranch = true;
        BranchCombo.ItemsSource = session.Branches.Select(b => b.Name).ToList();
        BranchCombo.Text = session.Branch;
        _loadingBranch = false;
        SetStatus(RepoSummary(session), false, !session.IsEmpty);
    }

    private void ApplySession(RepoSession session, bool preserveEditor)
    {
        SyncSessionToUi(session);
        if (!preserveEditor)
        {
            _currentDir = string.Empty;
            ClearEditor();
            RefreshDirectory();
        }
    }

    private void RefreshDirectory()
    {
        if (!_ready)
        {
            return;
        }

        _loadingList = true;
        try
        {
            if (_session is null)
            {
                EntryList.ItemsSource = null;
                DirPathText.Text = "/";
                EntryList.Visibility = Visibility.Collapsed;
                EmptyText.Text = "填写上方信息并点击「访问仓库」。\n\n打开后，这里会列出当前文件夹里的目录与文件。";
                EmptyText.Visibility = Visibility.Visible;
                return;
            }

            if (_session.IsEmpty)
            {
                EntryList.ItemsSource = null;
                EntryList.SelectedItem = null;
                DirPathText.Text = "（空仓库）";
                EntryList.Visibility = Visibility.Collapsed;
                EmptyText.Text = "空仓库：还没有任何提交，暂时没有分支内容可以浏览或编辑。\n\n请先到「上传」页用快速上传推送第一个文件，再回来编辑。";
                EmptyText.Visibility = Visibility.Visible;
                return;
            }

            var entries = RepositoryTree.ListDirectory(_session.Files, _currentDir);
            EntryList.ItemsSource = entries;
            EntryList.SelectedItem = null;
            DirPathText.Text = "/" + _currentDir + (_session.Truncated ? "   （目录过大，GitHub 只返回了部分内容）" : string.Empty);
            DirPathText.ToolTip = DirPathText.Text;
            EntryList.Visibility = entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = "这个文件夹是空的。";
            EmptyText.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _loadingList = false;
            UpdateButtons();
        }
    }

    private void UpdateFileInfo()
    {
        FileInfoText.Text = _baseFileInfo + (_dirty ? "  ·  ● 有未保存的修改" : string.Empty);
        FileInfoText.Foreground = _dirty ? (Brush)FindResource("WarnBrush") : (Brush)FindResource("MutedBrush");
    }

    private void ClearEditor()
    {
        _file = null;
        _isNewFile = false;
        _dirty = false;
        _originalText = string.Empty;
        _baseFileInfo = string.Empty;
        _settingEditor = true;
        EditorBox.Text = string.Empty;
        _settingEditor = false;
        EditorBox.IsReadOnly = true;
        EditorBox.Background = Brushes.Transparent;
        FilePathBox.IsReadOnly = true;
        FilePathBox.Text = string.Empty;
        EditorBox.Visibility = Visibility.Collapsed;
        EditorPlaceholder.Visibility = Visibility.Visible;
        EditorPlaceholder.Text = _session is null
            ? "填写上方信息并点击「访问仓库」。\n\n打开仓库后，从左侧选择一个文件查看或编辑，或点击「新建文件」。"
            : "从左侧选择一个文件查看或编辑，或点击「新建文件」。";
        _baseFileInfo = string.Empty;
        FileInfoText.Text = string.Empty;
        FileInfoText.Foreground = (Brush)FindResource("MutedBrush");
        FileInfoText.ToolTip = null;
        CommitMessageBox.Text = string.Empty;
        UpdateButtons();
    }

    private async Task<bool> ConfirmDiscardAsync()
    {
        if (!_dirty)
        {
            return true;
        }

        var answer = MessageBox.Show(Window.GetWindow(this), "当前文件有尚未保存的修改。继续操作将放弃这些修改，确定继续吗？", "未保存的修改", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        return answer == MessageBoxResult.Yes;
    }

    private void RestoreBranchText()
    {
        if (_session is null)
        {
            return;
        }

        _loadingBranch = true;
        BranchCombo.Text = _session.Branch;
        _loadingBranch = false;
    }

    private async void AccessButton_Click(object sender, RoutedEventArgs e) => await AccessFromFieldsAsync();

    private async Task AccessFromFieldsAsync()
    {
        if (_busy)
        {
            return;
        }

        if (AppHost.Accounts.Accounts.Count == 0)
        {
            SetStatus("还没有可用账号。请先到「账号」页添加 GitHub 令牌。", true);
            return;
        }

        var owner = OwnerBox.Text.Trim();
        var repo = RepoBox.Text.Trim();
        var branch = BranchCombo.Text.Trim();
        var error = NameValidator.ValidateOwner(owner) ?? NameValidator.ValidateRepoName(repo);
        if (error is null && branch.Length > 0)
        {
            error = NameValidator.ValidateBranchName(branch);
        }

        if (error is not null)
        {
            SetStatus(error, true);
            return;
        }

        if (!await ConfirmDiscardAsync())
        {
            return;
        }

        var accountId = (AccountCombo.SelectedItem as AccountVm)?.Info.Id;
        SetBusy(true, $"正在访问 {owner}/{repo}…");
        try
        {
            var session = await _service.OpenAsync(accountId, owner, repo, string.IsNullOrEmpty(branch) ? null : branch);
            ApplySession(session, preserveEditor: false);
            SetBusy(false);
            AppHost.Log.Info($"仓库页面打开 {owner}/{repo}@{session.Branch}（{session.Files.Count} 个文件）");
        }
        catch (UploadException ex)
        {
            SetBusy(false);
            SetStatus(ex.Message, true);
            ShowError("无法访问仓库", ex);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            SetStatus("无法访问仓库：" + ex.Message, true);
            MessageBox.Show(Window.GetWindow(this), "无法访问仓库：" + ex.Message, "GithubUP", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void BranchCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _loadingBranch || _busy || _session is null)
        {
            return;
        }

        if (BranchCombo.SelectedItem is string name && !string.IsNullOrEmpty(name) && !string.Equals(name, _session.Branch, StringComparison.Ordinal))
        {
            await SwitchBranchAsync(name);
        }
    }

    private async Task SwitchBranchAsync(string name)
    {
        if (_session is null)
        {
            return;
        }

        if (!await ConfirmDiscardAsync())
        {
            RestoreBranchText();
            return;
        }

        var accountId = _session.AccountId;
        var (owner, repo) = OwnerRepo(_session);
        SetBusy(true, $"正在切换到分支 {name}…");
        try
        {
            var session = await _service.OpenAsync(accountId, owner, repo, name);
            ApplySession(session, preserveEditor: false);
            SetStatus($"已切换到分支 {session.Branch}。", false, true);
            SetBusy(false);
        }
        catch (UploadException ex)
        {
            SetBusy(false);
            RestoreBranchText();
            SetStatus(ex.Message, true);
            ShowError("无法切换分支", ex);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            RestoreBranchText();
            SetStatus("切换分支失败：" + ex.Message, true);
        }
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (_session is null)
        {
            await AccessFromFieldsAsync();
            return;
        }

        if (!await ConfirmDiscardAsync())
        {
            return;
        }

        var reopen = _isNewFile ? null : _file?.Path;
        var dir = _currentDir;
        SetBusy(true, "正在刷新仓库…");
        try
        {
            var updated = await _service.RefreshAsync(_session);
            SyncSessionToUi(updated);
            _currentDir = dir;
            _dirty = false;
            if (reopen is not null)
            {
                RefreshDirectory();
                var ok = await OpenFileInternalAsync(reopen, keepBusy: true);
                SetBusy(false);
                if (ok)
                {
                    SetStatus($"已刷新（分支 {_session.Branch}，{_session.Files.Count} 个文件）。", false, true);
                }
            }
            else
            {
                ClearEditor();
                RefreshDirectory();
                SetBusy(false);
                SetStatus($"已刷新（分支 {_session.Branch}，{_session.Files.Count} 个文件）。", false, true);
            }
        }
        catch (UploadException ex)
        {
            SetBusy(false);
            SetStatus(ex.Message, true);
            ShowError("刷新失败", ex);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            SetStatus("刷新失败：" + ex.Message, true);
        }
    }

    private void OpenRepoButton_Click(object sender, RoutedEventArgs e)
    {
        string? url = null;
        if (_file?.HtmlUrl is { Length: > 0 } fileUrl)
        {
            url = fileUrl;
        }
        else if (_session is not null)
        {
            url = _session.Repo.HtmlUrl;
        }
        else if (NameValidator.ValidateOwner(OwnerBox.Text) is null && NameValidator.ValidateRepoName(RepoBox.Text) is null)
        {
            url = $"https://github.com/{OwnerBox.Text.Trim()}/{RepoBox.Text.Trim()}";
        }

        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), "无法打开浏览器：" + ex.Message, "GithubUP", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private async void EntryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingList || _busy || !_ready)
        {
            return;
        }

        if (EntryList.SelectedItem is not RepoTreeEntry entry)
        {
            return;
        }

        if (entry.IsDirectory)
        {
            _loadingList = true;
            EntryList.SelectedItem = null;
            _loadingList = false;
            _currentDir = entry.Path;
            RefreshDirectory();
            return;
        }

        if (_busy)
        {
            return;
        }

        if (!await ConfirmDiscardAsync())
        {
            _loadingList = true;
            EntryList.SelectedItem = null;
            _loadingList = false;
            return;
        }

        var ok = await OpenFileInternalAsync(entry.Path);
        if (!ok)
        {
            _loadingList = true;
            EntryList.SelectedItem = null;
            _loadingList = false;
        }
    }

    private async Task<bool> OpenFileInternalAsync(string path, bool keepBusy = false)
    {
        if (_session is null)
        {
            return false;
        }

        if (!keepBusy)
        {
            SetBusy(true, $"正在读取 {path}…");
        }

        try
        {
            var file = await _service.ReadFileAsync(_session, path);
            _file = file;
            _isNewFile = false;
            _dirty = false;
            var display = file.Editable
                ? file.Text
                : (file.ReadOnlyReason ?? "只读文件") + "\n\n（只读：不能在这里编辑；可点击「在浏览器打开」查看或下载。）";
            _originalText = display;
            _settingEditor = true;
            FilePathBox.IsReadOnly = true;
            FilePathBox.Text = file.Path;
            EditorBox.Text = display;
            EditorBox.IsReadOnly = !file.Editable;
            EditorBox.Background = file.Editable ? Brushes.White : ReadOnlyBackground;
            _settingEditor = false;
            EditorBox.Visibility = Visibility.Visible;
            EditorPlaceholder.Visibility = Visibility.Collapsed;
            _baseFileInfo = $"分支 {_session.Branch} · {TaskManager.FormatBytes(file.Size)} · SHA {ShortSha(file.Sha)} · {(file.Editable ? "可编辑" : "只读")}";
            FileInfoText.ToolTip = file.ReadOnlyReason;
            UpdateFileInfo();
            CommitMessageBox.Text = $"更新 {file.Path}";
            if (!keepBusy)
            {
                SetBusy(false);
            }

            if (!file.Editable)
            {
                SetStatus(file.ReadOnlyReason ?? "只读文件。", false);
            }

            return true;
        }
        catch (UploadException ex)
        {
            _file = null;
            if (!keepBusy)
            {
                SetBusy(false);
                SetStatus(ex.Message, true);
                UpdateButtons();
                ShowError("无法打开文件", ex);
            }
            else
            {
                SetStatus(ex.Message, true);
            }

            return false;
        }
        catch (Exception ex)
        {
            _file = null;
            if (!keepBusy)
            {
                SetBusy(false);
            }

            SetStatus("读取文件失败：" + ex.Message, true);
            UpdateButtons();
            return false;
        }
    }

    private async void NewFileButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is null || _session.IsEmpty)
        {
            return;
        }

        if (!await ConfirmDiscardAsync())
        {
            return;
        }

        BeginNewFile();
    }

    private void BeginNewFile()
    {
        if (_session is null)
        {
            return;
        }

        var dir = RepositoryTree.Combine(_currentDir, string.Empty);
        _file = null;
        _isNewFile = true;
        _dirty = false;
        _originalText = string.Empty;
        _settingEditor = true;
        FilePathBox.IsReadOnly = false;
        FilePathBox.Text = dir.Length > 0 ? dir + "/" : string.Empty;
        EditorBox.Text = string.Empty;
        EditorBox.IsReadOnly = false;
        EditorBox.Background = Brushes.White;
        _settingEditor = false;
        EditorBox.Visibility = Visibility.Visible;
        EditorPlaceholder.Visibility = Visibility.Collapsed;
        _baseFileInfo = $"新文件（尚未提交）· 分支 {_session.Branch} · 保存后会出现在仓库里";
        FileInfoText.ToolTip = null;
        UpdateFileInfo();
        CommitMessageBox.Text = "新建文件";
        SetStatus("输入仓库内的相对路径（可用 / 创建子目录）与内容，然后点击「保存并提交」。", false);
        UpdateButtons();
        FilePathBox.Focus();
        FilePathBox.CaretIndex = FilePathBox.Text.Length;
    }

    private void UpButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is null || _currentDir.Length == 0)
        {
            return;
        }

        _currentDir = RepositoryTree.ParentPath(_currentDir);
        RefreshDirectory();
    }

    private void FilePathBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_ready && !_settingEditor)
        {
            UpdateButtons();
        }
    }

    private void EditorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_ready || _settingEditor || _busy)
        {
            return;
        }

        if (_file is null && !_isNewFile)
        {
            return;
        }

        _dirty = !string.Equals(EditorBox.Text, _originalText, StringComparison.Ordinal);
        UpdateFileInfo();
        UpdateButtons();
    }

    private void DiscardButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (_isNewFile)
        {
            ClearEditor();
            SetStatus("已放弃新建文件。", false);
            return;
        }

        if (_file is not null)
        {
            _settingEditor = true;
            EditorBox.Text = _originalText;
            _settingEditor = false;
            _dirty = false;
            UpdateFileInfo();
            UpdateButtons();
            SetStatus($"已放弃对 {_file.Path} 的未保存修改。", false);
        }
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is null)
        {
            return;
        }

        if (!_isNewFile && _file is null)
        {
            return;
        }

        if (_file is not null && !_file.Editable)
        {
            SetStatus("当前文件是只读的，不能保存修改。", true);
            return;
        }

        string normalized;
        try
        {
            normalized = RepositoryService.NormalizeRepoPath(FilePathBox.Text);
        }
        catch (UploadException ex)
        {
            SetStatus(ex.Message, true);
            return;
        }

        if (!_isNewFile && !string.Equals(normalized, _file!.Path, StringComparison.Ordinal))
        {
            SetStatus("已有文件不能直接改名；请用「新建文件」保存到新的路径。", true);
            return;
        }

        var creating = _isNewFile;
        var existingSha = creating ? null : _file!.Sha;
        var branch = _session.Branch;
        SetBusy(true, creating ? $"正在创建 {normalized}…" : $"正在保存 {normalized}…");
        FileCommitOutcome? outcome = null;
        try
        {
            outcome = await _service.SaveFileAsync(_session, normalized, EditorBox.Text, existingSha, CommitMessageBox.Text);
            _dirty = false;
            AppHost.Log.Info($"仓库页面{(outcome.Action == "created" ? "创建" : "更新")} {_session.Repo.FullName}@{branch}:{normalized} 提交 {ShortSha(outcome.CommitSha)}");
            var updated = await _service.RefreshAsync(_session);
            SyncSessionToUi(updated);
            _currentDir = RepositoryTree.ParentPath(normalized);
            RefreshDirectory();
            var ok = await OpenFileInternalAsync(normalized, keepBusy: true);
            SetBusy(false);
            if (ok)
            {
                SetStatus($"{(creating ? "已创建" : "已保存")} {normalized} · 提交 {ShortSha(outcome.CommitSha)}（分支 {_session.Branch}）", false, true);
            }
            else
            {
                SetStatus($"已提交 {ShortSha(outcome.CommitSha)}，但重新打开 {normalized} 失败，请点击「刷新」。", true);
            }
        }
        catch (UploadException ex)
        {
            SetBusy(false);
            if (outcome is not null && !string.IsNullOrEmpty(outcome.CommitSha))
            {
                SetStatus($"已提交 {ShortSha(outcome.CommitSha)}，但刷新列表失败：{ex.Message} 请点击「刷新」。", true);
            }
            else
            {
                SetStatus(ex.Message, true);
                ShowError("保存失败", ex);
            }
        }
        catch (Exception ex)
        {
            SetBusy(false);
            SetStatus(outcome is not null ? $"已提交 {ShortSha(outcome.CommitSha)}，但刷新失败：{ex.Message}" : "保存失败：" + ex.Message, true);
        }
    }

    private async void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is null)
        {
            return;
        }

        if (_isNewFile)
        {
            ClearEditor();
            SetStatus("已放弃尚未提交的新文件。", false);
            return;
        }

        if (_file is null)
        {
            return;
        }

        var path = _file.Path;
        var sha = _file.Sha;
        var branch = _session.Branch;
        var answer = MessageBox.Show(Window.GetWindow(this),
            $"删除仓库中的文件 {path}？\n\n将在分支 {branch} 上创建一次删除提交（提交说明使用下方输入框）。删除后可在 GitHub 历史中恢复。",
            "删除文件", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        SetBusy(true, $"正在删除 {path}…");
        FileCommitOutcome? outcome = null;
        try
        {
            outcome = await _service.DeleteFileAsync(_session, path, sha, CommitMessageBox.Text);
            _dirty = false;
            AppHost.Log.Info($"仓库页面删除 {_session.Repo.FullName}@{branch}:{path} 提交 {ShortSha(outcome.CommitSha)}");
            var updated = await _service.RefreshAsync(_session);
            SyncSessionToUi(updated);
            _currentDir = RepositoryTree.ParentPath(path);
            ClearEditor();
            RefreshDirectory();
            SetBusy(false);
            SetStatus($"已删除 {path} · 提交 {ShortSha(outcome.CommitSha)}（分支 {_session.Branch}）", false, true);
        }
        catch (UploadException ex)
        {
            SetBusy(false);
            if (outcome is not null && !string.IsNullOrEmpty(outcome.CommitSha))
            {
                SetStatus($"已提交删除 {ShortSha(outcome.CommitSha)}，但刷新列表失败：{ex.Message} 请点击「刷新」。", true);
            }
            else
            {
                SetStatus(ex.Message, true);
                ShowError("删除失败", ex);
            }
        }
        catch (Exception ex)
        {
            SetBusy(false);
            SetStatus(outcome is not null ? $"已提交删除 {ShortSha(outcome.CommitSha)}，但刷新失败：{ex.Message}" : "删除失败：" + ex.Message, true);
        }
    }

    private async void RepoSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is null)
        {
            return;
        }

        if (AppHost.Accounts.Accounts.Count == 0)
        {
            SetStatus("还没有可用账号。请先到「账号」页添加 GitHub 令牌。", true);
            return;
        }

        var dialog = new RepositorySettingsDialog(_admin, _session.AccountId, _session.Repo) { Owner = Window.GetWindow(this) };
        var ok = dialog.ShowDialog() == true;
        if (!ok)
        {
            return;
        }

        if (dialog.Deleted)
        {
            var deletedName = _session.Repo.FullName;
            _session = null;
            _file = null;
            _isNewFile = false;
            _dirty = false;
            _loadingBranch = true;
            BranchCombo.ItemsSource = null;
            BranchCombo.Text = string.Empty;
            _loadingBranch = false;
            _currentDir = string.Empty;
            ClearEditor();
            RefreshDirectory();
            SetStatus($"已永久删除仓库 {deletedName}。GitHub 上的这个仓库及其分支、Releases 不再存在，本机文件不受影响。", false, true);
            AppHost.Log.Info($"仓库页面删除仓库 {deletedName}");
            return;
        }

        if (dialog.UpdatedRepo is not null && _session is not null)
        {
            _session.Repo = dialog.UpdatedRepo;
            SyncSessionToUi(_session);
            SetStatus("仓库设置已更新 · " + RepoSummary(_session), false, true);
            AppHost.Log.Info($"仓库页面更新仓库设置 {_session.Repo.FullName}");
        }
    }

    private async void DownloadFileButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is null || _isNewFile || _file is null) return;
        var path = _file.Path;
        var suggested = RepositoryService.SanitizeLocalName(path.Split('/').Last());
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = $"下载 {path} 到…",
            FileName = suggested,
            OverwritePrompt = true,
            AddExtension = false,
            Filter = "所有文件 (*.*)|*.*",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var target = dialog.FileName;
        SetBusy(true, $"正在下载 {path}…");
        try
        {
            var last = -1L;
            Action<long> onBytes = sent =>
            {
                if (sent - last < 512 * 1024 && sent > 0)
                {
                    return;
                }

                last = sent;
                Dispatcher.BeginInvoke(() =>
                {
                    if (_busy)
                    {
                        SetStatus($"正在下载 {path}（{TaskManager.FormatBytes(sent)}）…", false);
                    }
                });
            };
            var outcome = await _service.DownloadFileAsync(_session, path, target, onBytes);
            AppHost.Log.Info($"仓库页面下载文件 {path} 到 {target}（{outcome.Bytes} 字节）");
            SetBusy(false);
            var lfs = outcome.LfsFiles > 0 ? "（已从 Git LFS 还原原始对象）" : string.Empty;
            SetStatus($"已下载 {path}（{TaskManager.FormatBytes(outcome.Bytes)}）{lfs} → {outcome.DestinationPath}", false, true);
        }
        catch (UploadException ex)
        {
            SetBusy(false);
            SetStatus("下载失败：" + ex.Message, true);
            ShowError("下载失败", ex);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            SetStatus("下载失败：" + ex.Message, true);
        }
    }

    private async void DownloadFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is null || _session.IsEmpty) return;
        var session = _session;
        var dir = _currentDir;
        var dirLabel = dir.Length == 0 ? "仓库根目录 /" : "/" + dir;
        if (session.Truncated)
        {
            MessageBox.Show(Window.GetWindow(this), "这个仓库的目录树太大，GitHub 只返回了部分内容，无法保证整文件夹下载完整。请进入更小的子文件夹再下载，或单独下载文件。", "无法整文件夹下载", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var folderName = dir.Length == 0
            ? RepositoryService.SanitizeLocalName(session.Repo.Name)
            : RepositoryService.SanitizeLocalName(dir.Split('/').Last());
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = $"选择下载到的位置（将在其中创建文件夹「{folderName}」）",
            Multiselect = false,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var targetRoot = Path.Combine(dialog.FolderName, folderName);
        if (Directory.Exists(targetRoot) && Directory.EnumerateFileSystemEntries(targetRoot).Any())
        {
            var confirm = MessageBox.Show(Window.GetWindow(this),
                $"目标文件夹已存在且不为空：\n{targetRoot}\n\n同名文件会被覆盖，文件夹里的其他现有文件会保留。要继续下载吗？",
                "文件夹已存在", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;
        }

        SetBusy(true, $"正在下载 {dirLabel} 到 {targetRoot}…");
        try
        {
            Action<RepoDownloadProgress> progress = p => Dispatcher.BeginInvoke(() =>
            {
                if (!_busy)
                {
                    return;
                }

                if (p.TotalFiles == 0)
                {
                    SetStatus($"正在下载 {dirLabel} …", false);
                }
                else
                {
                    SetStatus($"正在下载（{p.Percent:0}%）：{p.CurrentItem}（{p.CompletedFiles}/{p.TotalFiles}）", false);
                }
            });
            var outcome = await _service.DownloadFolderAsync(session, dir, targetRoot, progress);
            AppHost.Log.Info($"仓库页面下载文件夹 {dirLabel} 到 {targetRoot}：{outcome.Files} 个文件（{outcome.Bytes} 字节，其中 Git LFS 还原 {outcome.LfsFiles} 个）");
            SetBusy(false);
            if (outcome.Files == 0)
            {
                SetStatus($"该文件夹为空，已创建空文件夹：{outcome.DestinationPath}", false, true);
            }
            else
            {
                var lfs = outcome.LfsFiles > 0 ? $"，其中 {outcome.LfsFiles} 个 Git LFS 文件已还原为原始内容" : string.Empty;
                SetStatus($"已下载 {outcome.Files} 个文件（{TaskManager.FormatBytes(outcome.Bytes)}）{lfs} 到文件夹：{outcome.DestinationPath}", false, true);
            }
        }
        catch (UploadException ex)
        {
            SetBusy(false);
            SetStatus("下载失败：" + ex.Message, true);
            ShowError("下载失败", ex);
        }
        catch (Exception ex)
        {
            SetBusy(false);
            SetStatus("下载失败：" + ex.Message, true);
        }
    }

    private void UploadFilesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is null || _session.IsEmpty) return;
        var dirLabel = _currentDir.Length == 0 ? "根目录" : "/" + _currentDir;
        var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = $"选择要上传到 {dirLabel} 的文件", Filter = "所有文件 (*.*)|*.*" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            _ = UploadLocalPathsAsync(dialog.FileNames);
        }
    }

    private void UploadFoldersButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _session is null || _session.IsEmpty) return;
        var dirLabel = _currentDir.Length == 0 ? "根目录" : "/" + _currentDir;
        var dialog = new Microsoft.Win32.OpenFolderDialog { Multiselect = true, Title = $"选择要上传到 {dirLabel} 的文件夹" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            _ = UploadLocalPathsAsync(dialog.FolderNames);
        }
    }

    /// <summary>把本地文件/文件夹一次提交上传到当前仓库的当前目录（文件夹保留自身名字；沿用忽略规则与敏感文件确认）。</summary>
    private async Task UploadLocalPathsAsync(IReadOnlyList<string> paths)
    {
        if (_busy || _session is null || paths.Count == 0) return;
        if (_session.IsEmpty)
        {
            SetStatus("空仓库暂时不能在这里上传，请先到「上传」页用快速上传推送第一次提交。", true);
            return;
        }

        if (!await ConfirmDiscardAsync()) return;
        if (_dirty)
        {
            // 使用者已确认放弃未保存的文本修改
            if (_isNewFile)
            {
                ClearEditor();
            }
            else if (_file is not null)
            {
                _settingEditor = true;
                EditorBox.Text = _originalText;
                _settingEditor = false;
            }

            _dirty = false;
            UpdateFileInfo();
            UpdateButtons();
        }

        RepoUploadPreview preview;
        try
        {
            preview = _service.PreviewUpload(_session, _currentDir, paths.ToList());
        }
        catch (UploadException ex)
        {
            SetStatus(ex.Message, true);
            ShowError("无法上传", ex);
            return;
        }

        var plan = preview.Plan;
        if (plan.Errors.Count > 0 || plan.Conflicts.Count > 0 || plan.TooLargeFiles.Count > 0)
        {
            var message = string.Join("\n", plan.Errors.Concat(plan.Conflicts).Distinct());
            SetStatus(message, true);
            MessageBox.Show(Window.GetWindow(this), message, "无法上传", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var filesCount = plan.Files.Count;
        var generated = plan.GeneratedPaths.Count;
        var dirLabel = string.IsNullOrEmpty(preview.TargetDirectory) ? "根目录" : "/" + preview.TargetDirectory;
        var allowSensitive = false;
        if (plan.SensitiveFiles.Count > 0)
        {
            var sample = string.Join("\n  ", plan.SensitiveFiles.Take(8));
            var more = plan.SensitiveFiles.Count > 8 ? $"\n  …等 {plan.SensitiveFiles.Count} 个" : string.Empty;
            var answer = MessageBox.Show(Window.GetWindow(this),
                $"发现疑似密钥或证书文件：\n  {sample}{more}\n\n这些文件通常不应该上传到仓库。仍要把它们上传到 {dirLabel} 吗？",
                "疑似密钥文件", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
            allowSensitive = true;
        }

        if (preview.OverwrittenPaths.Count > 0)
        {
            var list = string.Join("\n  ", preview.OverwrittenPaths.Take(8));
            var more = preview.OverwrittenPaths.Count > 8 ? $"\n  …等 {preview.OverwrittenPaths.Count} 个" : string.Empty;
            var answer = MessageBox.Show(Window.GetWindow(this),
                $"目标位置已有 {preview.OverwrittenPaths.Count} 个同名文件，本次上传会覆盖它们：\n  {list}{more}\n\n目标：{_session.Repo.FullName} @ {_session.Branch} · {dirLabel}\n将作为一次提交推送。确定覆盖并上传吗？",
                "确认覆盖并上传", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
        }

        if (plan.HasConvertedNames)
        {
            var converted = plan.Files.Where(f => !string.Equals(f.RelativePath, f.OriginalRelativePath, StringComparison.Ordinal)).ToList();
            var samples = converted.Take(6).Select(f => $"{f.OriginalRelativePath}  →  {f.RelativePath}");
            var convertedMore = converted.Count > 6 ? $"\n  …等 {converted.Count} 个" : string.Empty;
            var answer = MessageBox.Show(Window.GetWindow(this),
                $"以下中文文件名将转换为英文全拼（小写、无声调）后上传到远端，本地文件与文件夹不会被修改：\n  {string.Join("\n  ", samples)}{convertedMore}\n\n目标：{_session.Repo.FullName} @ {_session.Branch} · {dirLabel}\n仍要继续吗？",
                "中文文件名转英文全拼", MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes);
            if (answer != MessageBoxResult.Yes) return;
        }

        if (plan.LargeFilesForLfs.Count > 0)
        {
            var lfsList = string.Join("\n  ", plan.LargeFilesForLfs.Take(5));
            var lfsMore = plan.LargeFilesForLfs.Count > 5 ? $"\n  …等 {plan.LargeFilesForLfs.Count} 个" : string.Empty;
            var answer = MessageBox.Show(Window.GetWindow(this),
                $"以下 {plan.LargeFilesForLfs.Count} 个文件超过 100 MiB，将通过 Git LFS 上传（GitHub 仓库里保存指针文件，实际内容存入 LFS）：\n  {lfsList}{lfsMore}\n\n注意：Git LFS 会占用当前 GitHub 账号的 LFS 存储与带宽额度，超额时 GitHub 可能拒绝上传。仍要继续吗？",
                "大文件将使用 Git LFS", MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes);
            if (answer != MessageBoxResult.Yes) return;
        }

        if (plan.LargeFilesForSplit.Count > 0)
        {
            var splitList = string.Join("\n  ", plan.LargeFilesForSplit.Take(5));
            var splitMore = plan.LargeFilesForSplit.Count > 5 ? $"\n  …等 {plan.LargeFilesForSplit.Count} 个" : string.Empty;
            var answer = MessageBox.Show(Window.GetWindow(this),
                $"以下 {plan.LargeFilesForSplit.Count} 个单个文件超过 2GB：\n  {splitList}{splitMore}\n\n将只把这些文件自动转为仅存储 7z 分卷（每卷 2000MB，经 Git LFS 提交）；其他文件保持原格式原样上传。分卷只存储不压缩，不会减小总体积。仍要继续吗？",
                "超大单文件将自动分卷", MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes);
            if (answer != MessageBoxResult.Yes) return;
        }

        var branch = _session.Branch;
        var repoName = _session.Repo.FullName;
        SetBusy(true, $"正在上传 {filesCount} 个文件到 {dirLabel}…");
        RepoUploadOutcome? outcome = null;
        try
        {
            Action<RepoUploadProgress> progress = p => Dispatcher.BeginInvoke(() =>
            {
                if (_busy)
                {
                    SetStatus($"正在上传（{p.Percent:0}%）：{p.CurrentItem}（{p.CompletedFiles}/{p.TotalFiles}）", false);
                }
            });
            outcome = await _service.UploadAsync(_session, preview, null, allowSensitive, progress);
            AppHost.Log.Info($"仓库页面上传 {outcome.UploadedPaths} 个文件到 {repoName}@{branch} {dirLabel}，提交 {ShortSha(outcome.CommitSha)}");
            var updated = await _service.RefreshAsync(_session);
            SyncSessionToUi(updated);
            _currentDir = preview.TargetDirectory;
            RefreshDirectory();
            if (_file is not null && !_isNewFile && !_dirty)
            {
                await OpenFileInternalAsync(_file.Path, keepBusy: true);
            }

            SetBusy(false);
            var extra = outcome.GeneratedCount > 0 ? $"、{outcome.GeneratedCount} 个空目录标记" : string.Empty;
            var overwritten = outcome.OverwrittenPaths.Count > 0 ? $"、覆盖 {outcome.OverwrittenPaths.Count} 个已有文件" : string.Empty;
            var lfsNote = outcome.LfsFiles.Count > 0 ? $"、{outcome.LfsFiles.Count} 个大文件经 Git LFS 上传" : string.Empty;
            SetStatus($"已上传 {outcome.UploadedPaths} 个文件{extra}{overwritten}{lfsNote}到 {dirLabel} · 提交 {ShortSha(outcome.CommitSha)}（分支 {_session.Branch}）", false, true);
        }
        catch (UploadException ex)
        {
            SetBusy(false);
            if (outcome is not null && !string.IsNullOrEmpty(outcome.CommitSha))
            {
                SetStatus($"已提交 {ShortSha(outcome.CommitSha)}，但刷新列表失败：{ex.Message} 请点击「刷新」。", true);
            }
            else
            {
                SetStatus(ex.Message, true);
                ShowError("上传失败", ex);
            }
        }
        catch (Exception ex)
        {
            SetBusy(false);
            SetStatus(outcome is not null ? $"已提交 {ShortSha(outcome.CommitSha)}，但刷新失败：{ex.Message}" : "上传失败：" + ex.Message, true);
        }
    }
}
