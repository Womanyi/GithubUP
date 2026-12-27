using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GithubUP.Core;

namespace GithubUP.App;

public partial class AboutPage : UserControl, INavigable
{
    private readonly MainWindow _host;
    private readonly DispatcherTimer _timer;

    public AboutPage(MainWindow host)
    {
        InitializeComponent();
        _host = host;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _timer.Tick += (_, _) => { _timer.Stop(); DiagnosticsFeedback.Visibility = Visibility.Collapsed; };
        VersionBadge.Text = "v" + AppPaths.Version;
        DataDirText.Text = "数据目录：" + AppPaths.DataDir;
        Loaded += (_, _) => RefreshPortableCard();
    }

    public void OnShown() => RefreshPortableCard();

    private void RefreshPortableCard()
    {
        var portable = !File.Exists(Path.Combine(AppPaths.BaseDir, "unins000.exe"));
        PortableCard.Visibility = portable ? Visibility.Visible : Visibility.Collapsed;
        VersionBadge.Text = "v" + AppPaths.Version;
    }

    private void ShowText(string title, string text)
    {
        new TextWindow(title, text) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void Agreement_Click(object sender, RoutedEventArgs e) => ShowText("用户协议", Docs.ReadUserAgreement());
    private void Disclaimer_Click(object sender, RoutedEventArgs e) => ShowText("免责声明", Docs.ReadDisclaimer());
    private void License_Click(object sender, RoutedEventArgs e) => ShowText("GNU 通用公共许可证 v3.0", Docs.ReadLicense());
    private void ThirdParty_Click(object sender, RoutedEventArgs e) => ShowText("第三方与资源版权声明", Docs.ReadThirdParty());
    private void Changelog_Click(object sender, RoutedEventArgs e) => ShowText("更新日志", Docs.ReadChangelog());
    private void Readme_Click(object sender, RoutedEventArgs e) => ShowText("使用说明", Docs.ReadReadme());

    private void OpenAgreementFile_Click(object sender, RoutedEventArgs e) => Docs.OpenText("用户协议.txt");
    private void OpenChangelogFile_Click(object sender, RoutedEventArgs e) => Docs.OpenText("CHANGELOG.md");
    private void OpenLicenseFile_Click(object sender, RoutedEventArgs e) => Docs.OpenText("LICENSE.txt");

    private void CopyDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        var settings = AppHost.Settings.Current;
        var git = new GitRunner().AutoDetect(settings);
        var accounts = AppHost.Accounts.Accounts;
        var ext = AppHost.Extensions.GetStatus();
        var last = AppHost.Tasks.LastSnapshot;
        var sb = new StringBuilder();
        sb.AppendLine("GithubUP 诊断信息");
        sb.AppendLine("版本：" + AppPaths.Version);
        sb.AppendLine("系统：" + Environment.OSVersion.VersionString + " · " + (Environment.Is64BitOperatingSystem ? "64 位" : "32 位") + " · " + RuntimeInformation.ProcessArchitecture);
        sb.AppendLine("程序目录：" + AppPaths.BaseDir);
        sb.AppendLine("数据目录：" + AppPaths.DataDir);
        sb.AppendLine("Git 检测：" + git);
        sb.AppendLine("代理模式：" + settings.ProxyMode + (settings.ProxyMode == "manual" ? "（手动地址已设置）" : string.Empty));
        sb.AppendLine("默认分支：" + settings.DefaultBranch + "；默认新建公开：" + settings.DefaultPublic);
        sb.AppendLine("删除成功后临时副本：" + settings.DeleteTempAfterSuccess);
        sb.AppendLine("已保存账号数量：" + accounts.Count + "（不列出登录名与令牌）");
        sb.AppendLine("本机回环：" + (AppHost.Port is { } p ? "127.0.0.1:" + p : "未运行"));
        sb.AppendLine("扩展：" + (ext.Enabled ? "已启用" : "未启用") + "；配对：" + (ext.Paired ? "有效" : "无效或未配对"));
        sb.AppendLine("最近任务：" + (last is null ? "尚未运行" : last.Status + "  " + ModeName(last.Mode) + "  " + last.Owner + "/" + last.Repo));
        if (last?.Error is not null)
        {
            sb.AppendLine("最近错误：" + last.Error.Code + " · " + last.Error.Message);
        }

        Clipboard.SetText(AppHost.Log.Redactor.Redact(sb.ToString()));
        DiagnosticsFeedback.Visibility = Visibility.Visible;
        _timer.Stop();
        _timer.Start();
    }

    private static string ModeName(UploadMode mode) => mode == UploadMode.Quick ? "快速上传" : mode == UploadMode.Sync ? "仓库同步" : "发布附件";

    private async void DisableExtension_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var status = AppHost.Extensions.GetStatus();
            if (!status.Enabled)
            {
                MessageBox.Show(Window.GetWindow(this), "扩展本来就没有启用。", "GithubUP", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            await AppHost.Extensions.DisableAsync();
            MessageBox.Show(Window.GetWindow(this), "已从 DSH 停用 Dsh-GitHub-UP，扩展文件夹仍然保留。", "GithubUP", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), "停用扩展失败：" + ex.Message, "GithubUP", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void DeletePortableData_Click(object sender, RoutedEventArgs e)
    {
        if (AppHost.Tasks.IsBusy)
        {
            MessageBox.Show(Window.GetWindow(this), "有上传任务在进行中，请先取消并等待结束。", "GithubUP", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (AppHost.Extensions.GetStatus().Enabled)
        {
            var disable = MessageBox.Show(Window.GetWindow(this),
                "扩展 Dsh-GitHub-UP 当前仍然启用。删除本机数据后它将无法上传。\n\n是否先停用扩展？",
                "扩展仍启用", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Yes);
            if (disable == MessageBoxResult.Cancel) return;
            if (disable == MessageBoxResult.Yes)
            {
                try
                {
                    await AppHost.Extensions.DisableAsync();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(Window.GetWindow(this), "停用扩展失败：" + ex.Message + "\n请先手动处理扩展后再删除数据。", "GithubUP", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }
        }

        var answer = MessageBox.Show(Window.GetWindow(this),
            "将删除本机保存的 GitHub 账号、令牌、设置、历史、日志、配对口令与临时副本，不可恢复。\n\nGitHub 上已经上传的内容不受影响；解压出来的程序目录仍需你手工删除。\n\n确定继续？",
            "删除本机账号数据", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        try
        {
            if (AppHost.Server is not null)
            {
                await AppHost.Server.StopAsync();
            }

            AppHost.Tasks.Dispose();
        }
        catch
        {
        }

        try
        {
            var dir = AppPaths.DataDir;
            if (Directory.Exists(dir))
            {
                foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
                }

                Directory.Delete(dir, true);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), "删除数据目录时遇到问题：" + ex.Message + "\n\n请关闭程序后手工删除：\n" + AppPaths.DataDir, "GithubUP", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(AppPaths.BaseDir) { UseShellExecute = true });
        }
        catch
        {
        }

        MessageBox.Show(Window.GetWindow(this),
            $"已删除本机数据目录：\n{AppPaths.DataDir}\n\n解压出来的绿色目录仍然保留，请手工删除它：\n{AppPaths.BaseDir}",
            "本机账号数据已删除", MessageBoxButton.OK, MessageBoxImage.Information);
        Application.Current.Shutdown();
    }
}
