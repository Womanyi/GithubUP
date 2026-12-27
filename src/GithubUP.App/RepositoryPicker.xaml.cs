using System.Windows;
using System.Windows.Controls;
using GithubUP.Core;

namespace GithubUP.App;

public sealed class RepoPickedEventArgs : EventArgs
{
    public GitHubRepo Repo { get; }
    public RepoPickedEventArgs(GitHubRepo repo) => Repo = repo;
}

public sealed class RepoPickItem
{
    public GitHubRepo Repo { get; }
    public string Label { get; }
    public RepoPickItem(GitHubRepo repo)
    {
        Repo = repo;
        var visibility = string.Equals(repo.Visibility, "internal", StringComparison.OrdinalIgnoreCase) ? "内部" : repo.Private ? "私人" : "公开";
        var extras = (repo.Fork ? " · 派生" : string.Empty) + (repo.Archived ? " · 已归档" : string.Empty);
        Label = $"{repo.FullName}  ·  {visibility}{extras}";
    }
}

/// <summary>
/// 通用「获取当前账号仓库列表 + 按类型筛选 + 快速选择」控件：可在上传、仓库、Releases 页面复用。
/// 只读取仓库元数据，不修改仓库；选择后由页面填入所有者、仓库名与默认分支。
/// </summary>
public partial class RepositoryPicker : UserControl
{
    private sealed class FilterOption
    {
        public string Key { get; init; } = "all";
        public string Label { get; init; } = string.Empty;
    }

    private static readonly FilterOption[] Filters =
    {
        new() { Key = "all", Label = "全部类型" },
        new() { Key = "public", Label = "公开仓库" },
        new() { Key = "private", Label = "私人仓库" },
        new() { Key = "internal", Label = "内部仓库" },
        new() { Key = "mine", Label = "我创建的" },
        new() { Key = "org", Label = "组织仓库" },
        new() { Key = "fork", Label = "派生（Fork）" },
        new() { Key = "archived", Label = "已归档" },
    };

    private string? _accountId;
    private List<GitHubRepo> _all = new();
    private bool _loading;
    private bool _updating;

    public event EventHandler<RepoPickedEventArgs>? RepositoryPicked;

    public RepositoryPicker()
    {
        InitializeComponent();
        _updating = true;
        RepoTypeCombo.ItemsSource = Filters;
        RepoTypeCombo.DisplayMemberPath = "Label";
        RepoTypeCombo.SelectedIndex = 0;
        RepoCombo.DisplayMemberPath = "Label";
        _updating = false;
        UpdateUi();
    }

    public void SetAccount(string? accountId)
    {
        if (string.Equals(_accountId, accountId, StringComparison.Ordinal))
        {
            UpdateUi();
            return;
        }

        _accountId = accountId;
        _all = new List<GitHubRepo>();
        _updating = true;
        RepoCombo.ItemsSource = null;
        _updating = false;
        HintText.Text = string.IsNullOrEmpty(accountId)
            ? "请选择账号后再获取仓库列表。"
            : "点击「获取仓库列表」加载当前账号可访问的仓库（含私人仓库与组织仓库）。";
        UpdateUi();
    }

    private void UpdateUi()
    {
        LoadButton.IsEnabled = !_loading && !string.IsNullOrEmpty(_accountId) && AppHost.Accounts.Accounts.Count > 0;
        RepoCombo.IsEnabled = !_loading && _all.Count > 0;
    }

    private async void LoadButton_Click(object sender, RoutedEventArgs e)
    {
        await LoadRepositoriesAsync();
    }

    public async Task LoadRepositoriesAsync()
    {
        if (_loading || string.IsNullOrEmpty(_accountId))
        {
            return;
        }

        _loading = true;
        UpdateUi();
        var accountId = _accountId;
        HintText.Text = "正在获取当前账号的仓库列表…";
        try
        {
            var repos = await AppHost.Admin.ListAccountRepositoriesAsync(accountId);
            if (!string.Equals(_accountId, accountId, StringComparison.Ordinal))
            {
                return;
            }

            _all = repos;
            ApplyFilter();
            if (_all.Count == 0)
            {
                HintText.Text = "当前账号没有可访问的仓库（或令牌没有相应权限）。可直接手动填写所有者与仓库名。";
            }
            else
            {
                var pub = _all.Count(r => !r.Private && !IsInternal(r));
                var priv = _all.Count(r => r.Private && !IsInternal(r));
                var internalCount = _all.Count(IsInternal);
                var forks = _all.Count(r => r.Fork);
                var archived = _all.Count(r => r.Archived);
                HintText.Text = $"已获取 {_all.Count} 个仓库：公开 {pub}、私人 {priv}、内部 {internalCount}、派生 {forks}、已归档 {archived}。选择仓库即可快速填入所有者、仓库名与默认分支。";
            }
        }
        catch (UploadException ex)
        {
            HintText.Text = "获取仓库列表失败：" + ex.Message;
        }
        catch (Exception ex)
        {
            HintText.Text = "获取仓库列表失败：" + ex.Message;
        }
        finally
        {
            _loading = false;
            UpdateUi();
        }
    }

    private void RepoTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var key = (RepoTypeCombo.SelectedItem as FilterOption)?.Key ?? "all";
        var login = AppHost.Accounts.Accounts.FirstOrDefault(a => string.Equals(a.Id, _accountId, StringComparison.Ordinal))?.Login ?? string.Empty;
        IEnumerable<GitHubRepo> query = _all;
        query = key switch
        {
            "public" => query.Where(r => !r.Private && !IsInternal(r)),
            "private" => query.Where(r => r.Private && !IsInternal(r)),
            "internal" => query.Where(IsInternal),
            "mine" => query.Where(r => string.Equals(r.Owner?.Login ?? r.FullName.Split('/').FirstOrDefault(), login, StringComparison.OrdinalIgnoreCase)),
            "org" => query.Where(r => string.Equals(r.Owner?.Type, "Organization", StringComparison.OrdinalIgnoreCase)),
            "fork" => query.Where(r => r.Fork),
            "archived" => query.Where(r => r.Archived),
            _ => query,
        };
        var items = query.OrderBy(r => r.FullName, StringComparer.OrdinalIgnoreCase).Select(r => new RepoPickItem(r)).ToList();
        _updating = true;
        RepoCombo.ItemsSource = items;
        RepoCombo.SelectedIndex = -1;
        _updating = false;
        RepoCombo.IsEnabled = !_loading && items.Count > 0;
        if (_all.Count > 0 && items.Count == 0)
        {
            HintText.Text = "当前类型筛选下没有仓库，请切换「全部类型」或其他类型。";
        }
        else if (items.Count > 0 && _all.Count > 0)
        {
            var label = (RepoTypeCombo.SelectedItem as FilterOption)?.Label ?? "全部类型";
            HintText.Text = $"当前类型「{label}」共 {items.Count} 个仓库（全部 {_all.Count} 个）。选择仓库即可快速填入所有者、仓库名与默认分支。";
        }
    }

    private void RepoCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        if (RepoCombo.SelectedItem is RepoPickItem item)
        {
            RepositoryPicked?.Invoke(this, new RepoPickedEventArgs(item.Repo));
        }
    }

    private static bool IsInternal(GitHubRepo repo) => string.Equals(repo.Visibility, "internal", StringComparison.OrdinalIgnoreCase);
}
