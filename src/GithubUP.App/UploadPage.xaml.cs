using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GithubUP.Core;
using Microsoft.Win32;
using TaskStatus = GithubUP.Core.TaskStatus;

namespace GithubUP.App;

public sealed class SelectionItem
{
    public string DisplayName { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public bool IsFolder { get; init; }
    public string KindText => IsFolder ? "文件夹" : "文件";
}

internal sealed class AccountVm
{
    public AccountVm(AccountInfo info)
    {
        Info = info;
        Label = $"{info.DisplayName} · {info.Login}" + (info.IsDefault ? "（默认）" : string.Empty);
    }

    public AccountInfo Info { get; }
    public string Label { get; }
}

public partial class UploadPage : UserControl, INavigable
{
    private readonly MainWindow _host;
    private readonly ObservableCollection<SelectionItem> _items = new();
    private bool _ready;
    private bool _starting;
    private bool _initialized;
    private UploadMode _mode = UploadMode.Quick;
    private string _lastLoginAuto = string.Empty;
    private UploadPlan? _lastPlan;

    public UploadPage(MainWindow host)
    {
        InitializeComponent();
        _host = host;
        SelectionList.ItemsSource = _items;
        AppHost.Tasks.StateChanged += OnTaskStateChanged;
        RepoPicker.RepositoryPicked += OnRepositoryPicked;
        _ready = true;
    }

    public void OnShown()
    {
        RefreshFromSettingsAndAccounts();
    }

    public void RefreshFromSettingsAndAccounts()
    {
        if (!_ready)
        {
            return;
        }

        var s = AppHost.Settings.Current;
        if (!_initialized)
        {
            _initialized = true;
            PublicRadio.IsChecked = s.DefaultPublic;
            PrivateRadio.IsChecked = !s.DefaultPublic;
            BranchBox.Text = _mode == UploadMode.Quick ? s.DefaultBranch : string.Empty;
        }

        RefreshAccounts();
    }

    public void OnSettingsSaved()
    {
        if (AppHost.Tasks.IsBusy)
        {
            return;
        }

        var s = AppHost.Settings.Current;
        PublicRadio.IsChecked = s.DefaultPublic;
        PrivateRadio.IsChecked = !s.DefaultPublic;
        BranchBox.Text = _mode == UploadMode.Quick ? s.DefaultBranch : _mode == UploadMode.Sync ? string.Empty : BranchBox.Text;
        RefreshPlan();
    }

    private void RefreshAccounts()
    {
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

        RefreshPlan();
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
        if (_mode == UploadMode.Quick && !string.IsNullOrWhiteSpace(repo.DefaultBranch))
        {
            BranchBox.Text = repo.DefaultBranch;
        }

        RefreshPlan();
    }

    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not RadioButton rb || rb.Tag is not string tag || !Enum.TryParse<UploadMode>(tag, out var mode))
        {
            return;
        }

        if (AppHost.Tasks.IsBusy)
        {
            System.Windows.MessageBox.Show(Window.GetWindow(this), "上传任务进行中，结束后才能切换模式。当前任务可以在「进度与日志」页取消。", "GithubUP", MessageBoxButton.OK, MessageBoxImage.Information);
            RestoreModeRadio();
            return;
        }

        if (_mode == mode)
        {
            return;
        }

        _mode = mode;
        _items.Clear();
        _lastPlan = null;
        var s = AppHost.Settings.Current;
        if (_mode == UploadMode.Quick)
        {
            BranchBox.Text = s.DefaultBranch;
        }
        else
        {
            BranchBox.Text = string.Empty;
        }

        UpdateModeUi();
        RefreshPlan();
    }

    private void RestoreModeRadio()
    {
        QuickRadio.IsChecked = _mode == UploadMode.Quick;
        SyncRadio.IsChecked = _mode == UploadMode.Sync;
        ReleaseRadio.IsChecked = _mode == UploadMode.Release;
    }

    private void UpdateModeUi()
    {
        var sync = _mode == UploadMode.Sync;
        var release = _mode == UploadMode.Release;
        AddFilesButton.IsEnabled = !sync;
        BranchLabel.Text = release ? "Tag（发布标签）" : sync ? "分支（留空表示当前分支）" : "分支";
        MessagePanel.Visibility = release ? Visibility.Collapsed : Visibility.Visible;
        VisibilityPanel.Visibility = _mode == UploadMode.Quick ? Visibility.Visible : Visibility.Collapsed;
        ExistingRepoNote.Visibility = _mode == UploadMode.Quick ? Visibility.Collapsed : Visibility.Visible;
        ExistingRepoNote.Text = sync
            ? "仓库同步只针对本地已有的 Git 仓库目录（里面有 .git）；远程仓库需要已存在。已有 origin 时按 origin 推送，没有时用上面的所有者/仓库名补上。"
            : "发布附件要求仓库已存在；tag 没有对应 Release 时会自动创建，标题默认等于 tag。同名附件不会悄悄覆盖。";
        ModeHint.Text = _mode switch
        {
            UploadMode.Quick => "提交到指定仓库分支；仓库不存在时自动创建。在你的原文件夹之外准备临时副本，不会偷偷 git init。",
            UploadMode.Sync => "在已有的本地 Git 仓库里提交并推送当前分支；与远程分歧时停下来说明原因，绝不强推。",
            _ => "把安装包、压缩包等作为 Release 附件上传：文件夹不打包、不压缩，里面的每个文件都作为独立附件保留原格式上传（名称用 __ 表示目录层级）；只有单个文件超过 2GB 时才自动分成仅存储 7z 分卷。",
        };
        DropHint.Text = sync
            ? "仓库同步一次只选择一个本地 Git 仓库目录，请拖入文件夹。"
            : release ? "文件原样成为独立附件；文件夹内每个文件也分别作为独立附件，保留原目录层级与原格式，不压缩、不打包。支持中文路径。" : "文件、文件夹或两者混合都可以；支持中文路径。";
    }

    private void DropZone_DragEnter(object sender, DragEventArgs e) => HandleDrag(e);

    private void DropZone_DragOver(object sender, DragEventArgs e) => HandleDrag(e);

    private void HandleDrag(DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && !AppHost.Tasks.IsBusy)
        {
            e.Effects = DragDropEffects.Copy;
            DropZone.BorderBrush = (Brush)FindResource("AccentBrush");
            DropZone.Background = (Brush)FindResource("AccentSoftBrush");
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void DropZone_DragLeave(object sender, DragEventArgs e) => ResetDropZone();

    private void ResetDropZone()
    {
        DropZone.BorderBrush = new SolidColorBrush(Color.FromRgb(0xB9, 0xDC, 0xD8));
        DropZone.Background = new SolidColorBrush(Color.FromRgb(0xF3, 0xF8, 0xF7));
    }

    private void DropZone_Drop(object sender, DragEventArgs e)
    {
        ResetDropZone();
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            AddPaths(paths);
        }

        e.Handled = true;
    }

    private void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        if (AppHost.Tasks.IsBusy)
        {
            return;
        }

        var dialog = new OpenFileDialog { Multiselect = true, Title = "选择要上传的文件", Filter = "所有文件 (*.*)|*.*" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            AddPaths(dialog.FileNames);
        }
    }

    private void AddFolders_Click(object sender, RoutedEventArgs e)
    {
        if (AppHost.Tasks.IsBusy)
        {
            return;
        }

        var dialog = new OpenFolderDialog { Multiselect = true, Title = "选择要上传的文件夹" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            AddPaths(dialog.FolderNames);
        }
    }

    private void AddPaths(IEnumerable<string> rawPaths)
    {
        var paths = rawPaths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (paths.Count == 0)
        {
            return;
        }

        if (_mode == UploadMode.Sync)
        {
            if (paths.Count != 1 || !Directory.Exists(paths[0]))
            {
                System.Windows.MessageBox.Show(Window.GetWindow(this), "仓库同步一次只能选择一个本地 Git 仓库目录（文件夹）。", "仓库同步", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _items.Clear();
            _items.Add(ToItem(paths[0]));
            RefreshPlan();
            return;
        }

        foreach (var raw in paths)
        {
            string full;
            try
            {
                full = Path.GetFullPath(raw.Trim());
            }
            catch
            {
                continue;
            }

            if (!File.Exists(full) && !Directory.Exists(full))
            {
                continue;
            }

            if (_items.Any(i => string.Equals(i.FullPath, full, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            _items.Add(ToItem(full));
        }

        RefreshPlan();
    }

    private static SelectionItem ToItem(string fullPath)
    {
        var isDir = Directory.Exists(fullPath);
        var trimmed = fullPath.TrimEnd('\\', '/');
        var name = Path.GetFileName(trimmed);
        if (string.IsNullOrEmpty(name))
        {
            name = fullPath;
        }

        return new SelectionItem { DisplayName = name, FullPath = fullPath, IsFolder = isDir };
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (AppHost.Tasks.IsBusy)
        {
            return;
        }

        if (sender is FrameworkElement fe && fe.DataContext is SelectionItem item)
        {
            _items.Remove(item);
            RefreshPlan();
        }
    }

    private void RefreshPlan()
    {
        if (!_ready)
        {
            return;
        }

        var hasAccount = AppHost.Accounts.Accounts.Count > 0;
        var busy = AppHost.Tasks.IsBusy || _starting;

        if (_mode == UploadMode.Sync)
        {
            _lastPlan = null;
            PlanSummary.Text = _items.Count == 1
                ? "仓库同步：改动清单会在上传时由 git 读出。"
                : "还没有选择要同步的 Git 仓库目录。";
            PlanSize.Text = string.Empty;
            PlanPathsList.ItemsSource = _items.Count == 1 ? new[] { _items[0].FullPath + "   ← 将在上传时读取 git status / add / commit / push" } : null;
            PlanListScroller.Visibility = _items.Count == 1 ? Visibility.Visible : Visibility.Collapsed;
            PlanWarnings.Visibility = Visibility.Collapsed;
            StartButton.Content = _starting && !AppHost.Tasks.IsBusy ? "准备中…" : "开始上传";
            StartButton.IsEnabled = !busy && _items.Count == 1 && hasAccount;
            SetHint(hasAccount ? (_items.Count == 0 ? "请选择一个本地 Git 仓库文件夹。" : "同步会使用应用内的提交作者，只影响本次提交，不改你的全局 git 配置。") : "还没有可用账号。请先到「账号」页添加 GitHub 令牌。", false);
            return;
        }

        if (_items.Count == 0)
        {
            _lastPlan = null;
            PlanSummary.Text = "将包含的路径、被忽略的数量与合计大小会显示在这里。";
            PlanSize.Text = string.Empty;
            PlanPathsList.ItemsSource = null;
            PlanListScroller.Visibility = Visibility.Collapsed;
            PlanWarnings.Visibility = Visibility.Collapsed;
            StartButton.Content = _starting && !AppHost.Tasks.IsBusy ? "准备中…" : "开始上传";
            StartButton.IsEnabled = false;
            SetHint(hasAccount ? "把文件或文件夹拖进来，或点击上方按钮选择。" : "还没有可用账号。请先到「账号」页添加 GitHub 令牌。", false);
            return;
        }

        var settings = AppHost.Settings.Current;
        var planner = new UploadPlanner(new IgnoreMatcher(settings.ExtraIgnores), maxLfsFileBytes: settings.UseLfsForLargeFiles ? UploadPlanner.DefaultMaxLfsFileBytes : 0);
        var plan = planner.Plan(new TaskRequest { Mode = _mode, Paths = _items.Select(i => i.FullPath).ToList() });
        _lastPlan = plan;
        var warnings = new List<string>();
        warnings.AddRange(plan.Errors);
        warnings.AddRange(plan.Conflicts);
        if (plan.SensitiveFiles.Count > 0)
        {
            warnings.Add("发现疑似密钥或证书文件：" + string.Join("、", plan.SensitiveFiles.Take(5)) + (plan.SensitiveFiles.Count > 5 ? " 等" : string.Empty) + "。开始上传前会再次询问，默认不上传。");
        }

        if (plan.HasConvertedNames)
        {
            var converted = plan.Files.Where(f => !string.Equals(f.RelativePath, f.OriginalRelativePath, StringComparison.Ordinal)).ToList();
            var samples = converted.Take(4).Select(f => $"{f.OriginalRelativePath} → {f.RelativePath}");
            warnings.Add($"中文文件名将转换为英文全拼后上传到远端（本地源文件与文件夹保持不变）：{string.Join("；", samples)}" + (converted.Count > 4 ? $" 等 {converted.Count} 个" : string.Empty));
        }

        if (_mode == UploadMode.Quick && plan.LargeFilesForLfs.Count > 0)
        {
            warnings.Add($"超过 100 MiB 的大文件 {plan.LargeFilesForLfs.Count} 个将使用 Git LFS 上传（占用 GitHub LFS 存储/带宽额度）：" + string.Join("、", plan.LargeFilesForLfs.Take(4)) + (plan.LargeFilesForLfs.Count > 4 ? " 等" : string.Empty));
        }

        if (_mode == UploadMode.Quick && plan.LargeFilesForSplit.Count > 0)
        {
            warnings.Add($"超过 2GB 的单个文件 {plan.LargeFilesForSplit.Count} 个将只对这些文件自动生成仅存储 7z 分卷（每卷 2000MB）后上传，其他文件保留原格式不变：" + string.Join("、", plan.LargeFilesForSplit.Take(4)) + (plan.LargeFilesForSplit.Count > 4 ? " 等" : string.Empty));
        }

        if (_mode == UploadMode.Release)
        {
            PlanSummary.Text = $"将发布 {plan.Assets.Count} 个附件（不压缩，逐个原文件；单个文件超过 2GB 才自动分卷） · 忽略 {plan.IgnoredCount} 项";
            PlanSize.Text = plan.TotalBytes > 0 ? "原始合计 " + TaskManager.FormatBytes(plan.TotalBytes) : string.Empty;
            PlanPathsList.ItemsSource = plan.Assets.Select(a =>
                $"{a.AssetName}   ← 原文件 {a.DisplayName}（{TaskManager.FormatBytes(a.Size)}）" + (a.Size > UploadPlanner.DefaultMaxReleaseAssetBytes ? " · 单个文件超过 2GB，将自动分卷" : string.Empty)).ToList();
        }
        else
        {
            var extras = plan.GeneratedPaths.Count > 0 ? $"（另有 {plan.GeneratedPaths.Count} 个空目录标记 .gitkeep）" : string.Empty;
            PlanSummary.Text = $"将上传 {plan.Files.Count} 个文件{extras} · 忽略 {plan.IgnoredCount} 项";
            PlanSize.Text = "合计 " + TaskManager.FormatBytes(plan.TotalBytes);
            var lines = plan.IncludedPaths.Concat(plan.GeneratedPaths.Select(p => p + "   （空目录标记）")).ToList();
            PlanPathsList.ItemsSource = lines;
        }

        var hasThings = _mode == UploadMode.Release ? plan.Assets.Count > 0 : plan.Files.Count > 0 || plan.GeneratedPaths.Count > 0;
        PlanListScroller.Visibility = hasThings ? Visibility.Visible : Visibility.Collapsed;
        PlanWarnings.Text = string.Join("\n", warnings);
        PlanWarnings.Visibility = warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PlanWarnings.Foreground = plan.IsValid ? (Brush)FindResource("WarnBrush") : (Brush)FindResource("DangerBrush");

        StartButton.Content = _starting && !AppHost.Tasks.IsBusy ? "准备中…" : "开始上传";
        StartButton.IsEnabled = !busy && plan.IsValid && hasAccount;
        if (!hasAccount)
        {
            SetHint("还没有可用账号。请先到「账号」页添加 GitHub 令牌。", false);
        }
        else if (!plan.IsValid)
        {
            SetHint("清单有问题，请先按上面的提示调整。", true);
        }
        else if (plan.SensitiveFiles.Count > 0)
        {
            SetHint("含有疑似密钥文件；按下开始后会先询问是否仍要上传。", false);
        }
        else
        {
            SetHint("令牌只保存在这台电脑的当前用户下，不会写入仓库。", false);
        }
    }

    private void SetHint(string text, bool isError)
    {
        ActionHint.Text = text;
        ActionHint.Foreground = isError ? (Brush)FindResource("DangerBrush") : (Brush)FindResource("MutedBrush");
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (AppHost.Tasks.IsBusy)
        {
            AppHost.Tasks.Cancel();
            return;
        }

        if (_starting || _items.Count == 0)
        {
            return;
        }

        if (!AppHost.Settings.Current.AgreementAccepted)
        {
            System.Windows.MessageBox.Show(Window.GetWindow(this), "请先阅读并同意用户协议与免责声明。", "GithubUP", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_mode == UploadMode.Sync)
        {
            var dir = _items[0].FullPath;
            var hasGit = Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git"));
            if (!hasGit)
            {
                var answer = System.Windows.MessageBox.Show(Window.GetWindow(this),
                    "这个目录里没有 .git，它不是 Git 仓库。\n\n是否改用「快速上传」把整个文件夹上传？快速上传只会在 GithubUP 的数据目录里准备临时副本，不会在你的文件夹里偷偷 git init。",
                    "不是 Git 仓库", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
                if (answer == MessageBoxResult.Yes)
                {
                    _mode = UploadMode.Quick;
                    QuickRadio.IsChecked = true;
                    BranchBox.Text = AppHost.Settings.Current.DefaultBranch;
                    UpdateModeUi();
                    RefreshPlan();
                }

                return;
            }
        }

        var req = new TaskRequest
        {
            Mode = _mode,
            Paths = _items.Select(i => i.FullPath).ToList(),
            Owner = OwnerBox.Text.Trim(),
            Repo = RepoBox.Text.Trim(),
            Message = MessageBox.Text.Trim(),
            Visibility = PrivateRadio.IsChecked == true ? RepoVisibility.Private : RepoVisibility.Public,
            AccountId = (AccountCombo.SelectedItem as AccountVm)?.Info.Id,
            AssetConflict = AssetConflictPolicy.Ask,
        };
        if (_mode == UploadMode.Release)
        {
            req.Tag = BranchBox.Text.Trim();
        }
        else
        {
            req.Branch = BranchBox.Text.Trim();
        }

        var error = NameValidator.ValidateOwner(req.Owner) ?? NameValidator.ValidateRepoName(req.Repo);
        if (error is null)
        {
            error = _mode == UploadMode.Release
                ? NameValidator.ValidateTagName(req.Tag)
                : _mode == UploadMode.Sync ? (string.IsNullOrEmpty(req.Branch) ? null : NameValidator.ValidateBranchName(req.Branch)) : NameValidator.ValidateBranchName(string.IsNullOrEmpty(req.Branch) ? AppHost.Settings.Current.DefaultBranch : req.Branch);
        }

        if (error is not null)
        {
            System.Windows.MessageBox.Show(Window.GetWindow(this), error, "请检查填写内容", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (AppHost.Accounts.Accounts.Count == 0)
        {
            System.Windows.MessageBox.Show(Window.GetWindow(this), "还没有可用账号。请先到「账号」页添加 GitHub 令牌。", "GithubUP", MessageBoxButton.OK, MessageBoxImage.Information);
            _host.Navigate("accounts");
            return;
        }

        if (_mode != UploadMode.Sync)
        {
            var sNow = AppHost.Settings.Current;
            var plan = _lastPlan ?? new UploadPlanner(new IgnoreMatcher(sNow.ExtraIgnores), maxLfsFileBytes: sNow.UseLfsForLargeFiles ? UploadPlanner.DefaultMaxLfsFileBytes : 0).Plan(req);
            if (plan.Errors.Count > 0 || plan.Conflicts.Count > 0)
            {
                System.Windows.MessageBox.Show(Window.GetWindow(this), string.Join("\n", plan.Errors.Concat(plan.Conflicts)), "清单有问题", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (plan.SensitiveFiles.Count > 0)
            {
                var sample = string.Join("\n  ", plan.SensitiveFiles.Take(8));
                var more = plan.SensitiveFiles.Count > 8 ? $"\n  …等 {plan.SensitiveFiles.Count} 个" : string.Empty;
                var answer = System.Windows.MessageBox.Show(Window.GetWindow(this),
                    $"发现疑似密钥或证书文件：\n  {sample}{more}\n\n这些文件通常不应该上传到仓库。仍要上传它们吗？",
                    "疑似密钥文件", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (answer != MessageBoxResult.Yes)
                {
                    return;
                }

                req.AllowSensitive = true;
            }
        }

        _starting = true;
        StartButton.Content = "准备中…";
        StartButton.IsEnabled = false;
        SetHint("正在检查并创建任务…", false);
        try
        {
            var options = new TaskRunOptions { ConflictDecision = AskConflictAsync };
            await AppHost.Tasks.StartAsync(req, options);
            _host.Navigate("progress");
        }
        catch (UploadException ex)
        {
            _starting = false;
            StartButton.Style = (Style)FindResource("PrimaryButton");
            RefreshPlan();
            var detail = string.IsNullOrWhiteSpace(ex.Detail) ? string.Empty : "\n\n原始输出：\n" + Shorten(ex.Detail, 900);
            System.Windows.MessageBox.Show(Window.GetWindow(this), ex.Message + detail, "无法开始上传", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            _starting = false;
            StartButton.Style = (Style)FindResource("PrimaryButton");
            RefreshPlan();
            System.Windows.MessageBox.Show(Window.GetWindow(this), "无法开始上传：" + ex.Message, "GithubUP", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _starting = false;
            if (!AppHost.Tasks.IsBusy)
            {
                StartButton.Style = (Style)FindResource("PrimaryButton");
                RefreshPlan();
            }
        }
    }

    private Task<AssetConflictPolicy> AskConflictAsync(AssetConflictRequest request)
    {
        return Dispatcher.InvokeAsync(() =>
        {
            var dialog = new ConflictDialog(request) { Owner = _host };
            dialog.ShowDialog();
            return dialog.Policy;
        }).Task;
    }

    /// <summary>由 Releases 页调用：带入仓库与 tag，切换到「发布附件」模式，选择文件后即可上传到该 Release。</summary>
    public void PrepareReleaseUpload(string owner, string repo, string tag, string? accountId)
    {
        if (AppHost.Tasks.IsBusy)
        {
            System.Windows.MessageBox.Show(Window.GetWindow(this), "已有上传任务在进行中，请等待它结束或先取消，再切换到发布附件。", "GithubUP", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _mode = UploadMode.Release;
        ReleaseRadio.IsChecked = true;
        _items.Clear();
        _lastPlan = null;
        OwnerBox.Text = owner;
        RepoBox.Text = repo;
        BranchBox.Text = tag;
        if (!string.IsNullOrEmpty(accountId) && AccountCombo.ItemsSource is IEnumerable<AccountVm> vms)
        {
            var pick = vms.FirstOrDefault(v => v.Info.Id == accountId);
            if (pick is not null)
            {
                AccountCombo.SelectedItem = pick;
            }
        }

        UpdateModeUi();
        RefreshPlan();
        SetHint("已带入 Releases 页的仓库与 tag；请选择要上传的文件或文件夹，然后点击「开始上传」。", false);
    }

    private void OnTaskStateChanged(TaskSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (AppHost.Tasks.IsBusy || snapshot.Status == TaskStatus.Running)
            {
                _starting = false;
                StartButton.Style = (Style)FindResource("DangerButton");
                StartButton.Content = "取消上传";
                StartButton.IsEnabled = true;
                ActionHint.Foreground = (Brush)FindResource("MutedBrush");
                ActionHint.Text = "任务进行中：可在这里或「进度与日志」页取消。";
            }
            else
            {
                _starting = false;
                StartButton.Style = (Style)FindResource("PrimaryButton");
                StartButton.Content = "开始上传";
                RefreshPlan();
            }
        });
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}
