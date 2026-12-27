using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GithubUP.Core;
using Microsoft.Win32;

namespace GithubUP.App;

public partial class SettingsPage : UserControl, INavigable
{
    private readonly MainWindow _host;
    private bool _ready;

    public SettingsPage(MainWindow host)
    {
        InitializeComponent();
        _host = host;
        Loaded += (_, _) => LoadFromSettings();
        _ready = true;
    }

    public void OnShown() => LoadFromSettings();

    private void LoadFromSettings()
    {
        if (!_ready) return;
        var s = AppHost.Settings.Current;
        GitPathBox.Text = s.GitPath;
        ProxyUrlBox.Text = s.ProxyUrl;
        foreach (var item in ProxyCombo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag as string, s.ProxyMode, StringComparison.OrdinalIgnoreCase))
            {
                ProxyCombo.SelectedItem = item;
                break;
            }
        }

        ProxyUrlBox.IsEnabled = s.ProxyMode == "manual";
        DefaultBranchBox.Text = s.DefaultBranch;
        DefaultPublicCheck.IsChecked = s.DefaultPublic;
        WorkDirBox.Text = s.WorkDir;
        DeleteTempCheck.IsChecked = s.DeleteTempAfterSuccess;
        LfsCheck.IsChecked = s.UseLfsForLargeFiles;
        ReleaseMergeCheck.IsChecked = s.ReleaseMergeFolders;
        ExtraIgnoresBox.Text = s.ExtraIgnores;
        AuthorNameBox.Text = s.CommitAuthorName;
        AuthorEmailBox.Text = s.CommitAuthorEmail;
        GitDetectText.Text = new GitRunner().AutoDetect(s);
        SaveStatus.Text = string.Empty;
    }

    private void ProxyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || ProxyUrlBox is null) return;
        ProxyUrlBox.IsEnabled = SelectedProxyMode() == "manual";
    }

    private string SelectedProxyMode()
    {
        return (ProxyCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "system";
    }

    private void BrowseGit_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "选择 git.exe", Filter = "git.exe|git.exe|可执行文件 (*.exe)|*.exe" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            GitPathBox.Text = dialog.FileName;
            GitDetectText.Text = new GitRunner().AutoDetect(new AppSettings { GitPath = GitPathBox.Text.Trim() });
        }
    }

    private void AutoDetect_Click(object sender, RoutedEventArgs e)
    {
        GitDetectText.Text = new GitRunner().AutoDetect(new AppSettings { GitPath = GitPathBox.Text.Trim() });
    }

    private void BrowseWorkDir_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "选择快速上传临时目录" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            WorkDirBox.Text = dialog.FolderName;
        }
    }

    private void Reload_Click(object sender, RoutedEventArgs e)
    {
        LoadFromSettings();
        SaveStatus.Text = "已恢复为当前保存的设置。";
        SaveStatus.Foreground = (Brush)FindResource("MutedBrush");
    }

    private void SetError(string message)
    {
        SaveStatus.Text = message;
        SaveStatus.Foreground = (Brush)FindResource("DangerBrush");
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var branch = DefaultBranchBox.Text.Trim();
        var branchError = NameValidator.ValidateBranchName(branch);
        if (branchError is not null)
        {
            SetError("默认分支：" + branchError);
            return;
        }

        var email = AuthorEmailBox.Text.Trim();
        var emailError = NameValidator.ValidateEmail(email);
        if (emailError is not null)
        {
            SetError(emailError);
            return;
        }

        var mode = SelectedProxyMode();
        var proxy = ProxyUrlBox.Text.Trim();
        if (mode == "manual" && (!Uri.TryCreate(proxy, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https") || string.IsNullOrEmpty(uri.Host)))
        {
            SetError("手动代理地址需形如 http://127.0.0.1:7890（支持 http 与 https）。");
            return;
        }

        var workDir = WorkDirBox.Text.Trim();
        if (workDir.Length > 0)
        {
            try
            {
                workDir = Path.GetFullPath(Environment.ExpandEnvironmentVariables(workDir));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                SetError("临时目录路径无效。");
                return;
            }

            if (string.Equals(workDir.TrimEnd('\\', '/'), Path.GetPathRoot(workDir)?.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            {
                SetError("临时目录不能直接使用磁盘根目录，请选择或填写一个子目录。");
                return;
            }
        }

        var s = AppHost.Settings.Current;
        s.GitPath = GitPathBox.Text.Trim();
        s.ProxyMode = mode;
        s.ProxyUrl = proxy;
        s.DefaultBranch = branch;
        s.DefaultPublic = DefaultPublicCheck.IsChecked == true;
        s.WorkDir = workDir;
        s.DeleteTempAfterSuccess = DeleteTempCheck.IsChecked == true;
        s.UseLfsForLargeFiles = LfsCheck.IsChecked == true;
        s.ReleaseMergeFolders = ReleaseMergeCheck.IsChecked == true;
        s.ExtraIgnores = (ExtraIgnoresBox.Text ?? string.Empty).Replace("\r\n", "\n");
        s.CommitAuthorName = AuthorNameBox.Text.Trim();
        s.CommitAuthorEmail = email;
        try
        {
            AppHost.Settings.Save(s);
        }
        catch (Exception ex)
        {
            SetError("保存设置失败：" + ex.Message);
            return;
        }

        SaveStatus.Foreground = (Brush)FindResource("SuccessBrush");
        SaveStatus.Text = "设置已保存。";
        GitDetectText.Text = new GitRunner().AutoDetect(s);
        WorkDirBox.Text = s.WorkDir;
        _host.Upload.OnSettingsSaved();
    }
}
