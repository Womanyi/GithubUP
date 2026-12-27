using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GithubUP.Core;

namespace GithubUP.App;

public partial class RepositorySettingsDialog : Window
{
    private readonly GitHubAdminService _admin;
    private readonly string? _accountId;
    private readonly GitHubRepo _repo;
    private readonly string _owner;
    private readonly string _repoName;
    private bool _busy;

    public GitHubRepo? UpdatedRepo { get; private set; }
    public bool Deleted { get; private set; }

    public RepositorySettingsDialog(GitHubAdminService admin, string? accountId, GitHubRepo repo)
    {
        InitializeComponent();
        _admin = admin;
        _accountId = accountId;
        _repo = repo;
        var slash = repo.FullName.IndexOf('/');
        _owner = repo.Owner?.Login is { Length: > 0 } login ? login : (slash > 0 ? repo.FullName[..slash] : string.Empty);
        _repoName = string.IsNullOrWhiteSpace(repo.Name) ? (slash >= 0 ? repo.FullName[(slash + 1)..] : repo.FullName) : repo.Name;
        HeaderText.Text = $"仓库设置 · {repo.FullName}";
        DescriptionBox.Text = repo.Description ?? string.Empty;
        HomepageBox.Text = repo.Homepage ?? string.Empty;
        ArchivedCheck.IsChecked = repo.Archived;
        PublicRadio.IsChecked = !repo.Private;
        PrivateRadio.IsChecked = repo.Private;
        ConfirmPromptText.Text = $"如确认要永久删除，请在下方输入完整仓库名：{repo.FullName}";
        ConfirmBox.ToolTip = repo.FullName;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        SaveButton.IsEnabled = !busy;
        DeleteButton.IsEnabled = !busy && string.Equals(ConfirmBox.Text.Trim(), _repo.FullName, StringComparison.OrdinalIgnoreCase);
    }

    private void ConfirmBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (DeleteButton is not null)
        {
            DeleteButton.IsEnabled = !_busy && string.Equals(ConfirmBox.Text.Trim(), _repo.FullName, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var homepage = HomepageBox.Text.Trim();
        if (homepage.Length > 0 && (!Uri.TryCreate(homepage, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https")))
        {
            SaveErrorText.Text = "主页地址需要是完整的 http:// 或 https:// 链接，或留空。";
            SaveErrorText.Visibility = Visibility.Visible;
            return;
        }

        var isPrivate = PrivateRadio.IsChecked == true;
        if (isPrivate != _repo.Private)
        {
            var toPublic = !isPrivate;
            var warning = toPublic
                ? $"将把 {_repo.FullName} 改为公开仓库。\n\n任何人都能看到其中的源码、提交历史、分支、Releases 与附件。公开可见性可能被 GitHub 记录。确定继续吗？"
                : $"将把 {_repo.FullName} 改为私人仓库。\n\n之后只有你、被邀请的协作者与有权限的令牌可以访问；现有链接对未授权的人会变成 404。确定继续吗？";
            if (MessageBox.Show(this, warning, "修改仓库可见性", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }
        }

        SaveErrorText.Visibility = Visibility.Collapsed;
        SetBusy(true);
        try
        {
            UpdatedRepo = await _admin.UpdateRepoSettingsAsync(_accountId, _owner, _repoName, DescriptionBox.Text ?? string.Empty, isPrivate, homepage, ArchivedCheck.IsChecked == true);
            DialogResult = true;
        }
        catch (UploadException ex)
        {
            SaveErrorText.Text = ex.Message;
            SaveErrorText.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            SaveErrorText.Text = "保存失败：" + ex.Message;
            SaveErrorText.Visibility = Visibility.Visible;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!string.Equals(ConfirmBox.Text.Trim(), _repo.FullName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var answer = MessageBox.Show(this,
            $"最后确认：永久删除 GitHub 仓库 {_repo.FullName}？\n\n它的全部分支、提交历史、Issues、Pull Requests、Releases 与附件都会被删除，无法恢复。本机文件不受影响。",
            "永久删除仓库", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        DeleteErrorText.Visibility = Visibility.Collapsed;
        SetBusy(true);
        try
        {
            await _admin.DeleteRepoAsync(_accountId, _owner, _repoName);
            Deleted = true;
            DialogResult = true;
        }
        catch (UploadException ex)
        {
            DeleteErrorText.Text = ex.Message;
            DeleteErrorText.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            DeleteErrorText.Text = "删除失败：" + ex.Message;
            DeleteErrorText.Visibility = Visibility.Visible;
        }
        finally
        {
            SetBusy(false);
        }
    }
}
