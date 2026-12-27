using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GithubUP.Core;
using TaskStatus = GithubUP.Core.TaskStatus;

namespace GithubUP.App;

public partial class ConnectionPage : UserControl, INavigable
{
    private readonly MainWindow _host;
    private bool _busy;
    private readonly DispatcherTimer _timer;

    public ConnectionPage(MainWindow host)
    {
        InitializeComponent();
        _host = host;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _timer.Tick += (_, _) => { _timer.Stop(); if (CopyFeedback is not null) CopyFeedback.Visibility = Visibility.Collapsed; };
        Loaded += async (_, _) => await RefreshAsync();
    }

    public void OnShown()
    {
        _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        await AppHost.EnsureServerStartedAsync();
        var status = AppHost.Extensions.GetStatus();
        StateText.Text = status.Enabled
            ? (status.Paired ? "已启用并配对" : "已登记，但配对无效")
            : "扩展未启用";
        StateText.Foreground = status.Enabled && status.Paired ? (Brush)FindResource("SuccessBrush") : (Brush)FindResource("TextBrush");
        PortText.Text = AppHost.Server is not null && AppHost.Port is { } port
            ? $"127.0.0.1:{port}（只监听本机回环）"
            : "本机回环服务未运行" + (AppHost.StartupError is null ? string.Empty : "：" + AppHost.StartupError);
        VersionText.Text = $"GithubUP {AppPaths.Version} · 扩展 Dsh-GitHub-UP v{status.PackagedVersion}";
        ProfileText.Text = status.DshFound
            ? $"{status.ProfileDir}（发现 DeepSeek Harness）"
            : (string.IsNullOrEmpty(status.ProfileDir) ? "未找到当前 DeepSeek Harness 配置" : $"{status.ProfileDir}（未找到桌面程序或配置文件）");
        var last = AppHost.Tasks.LastSnapshot;
        if (last is null)
        {
            LastTaskText.Text = "尚未运行任务";
        }
        else
        {
            var state = last.Status switch
            {
                TaskStatus.Running => "进行中",
                TaskStatus.Succeeded => last.Result?.NothingToCommit == true ? "成功 · 没有需要提交的内容" : "成功",
                TaskStatus.Failed => "失败",
                TaskStatus.Cancelled => "已取消",
                _ => last.Status.ToString(),
            };
            var mode = last.Mode == UploadMode.Quick ? "快速上传" : last.Mode == UploadMode.Sync ? "仓库同步" : "发布附件";
            LastTaskText.Text = $"{state} · {mode} → {last.Owner}/{last.Repo}" + (string.IsNullOrEmpty(last.Target) ? string.Empty : " @ " + last.Target);
            LastTaskText.ToolTip = last.Error?.Message ?? last.Result?.Message;
        }

        NoticeText.Text = status.Notice is null ? string.Empty : "提示：" + status.Notice;
        NoticeText.Visibility = status.Notice is null ? Visibility.Collapsed : Visibility.Visible;
        EnableButton.Content = status.Enabled ? "重新启用扩展" : "启用扩展";
        EnableButton.IsEnabled = !_busy;
        DisableButton.IsEnabled = !_busy && (status.Enabled || AppHost.Extensions.ReadConfig() is not null || status.Notice is not null);
        DisconnectButton.IsEnabled = !_busy && File.Exists(AppPaths.ExtensionConfigFile);
        CopyStatusButton.IsEnabled = true;
    }

    private void SetBusy(bool busy, string statusText)
    {
        _busy = busy;
        EnableButton.IsEnabled = !busy;
        DisableButton.IsEnabled = !busy;
        DisconnectButton.IsEnabled = !busy;
        ActionStatus.Text = statusText;
        ActionStatus.Foreground = (Brush)FindResource("MutedBrush");
    }

    private async void Enable_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!AppHost.Settings.Current.AgreementAccepted)
        {
            MessageBox.Show(Window.GetWindow(this), "请先同意用户协议与免责声明。", "GithubUP", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SetBusy(true, "正在登记扩展，请稍候…（DSH 插件管理器可能需要几秒到几十秒）");
        try
        {
            await AppHost.EnsureServerStartedAsync();
            if (AppHost.Server is null)
            {
                throw new UploadException("server_not_ready", "本机回环服务没有启动：" + (AppHost.StartupError ?? "未知原因"));
            }

            var status = await AppHost.Extensions.EnableAsync();
            SetBusy(false, "已登记扩展。");
            await RefreshAsync();
            MessageBox.Show(Window.GetWindow(this),
                "扩展 Dsh-GitHub-UP 已启用并完成配对。\n\n请新开一个 DeepSeek Harness 会话，会话里就会出现工具 github_up。\n默认新建公开仓库；调用即上传，不再二次确认；令牌不会交给 DSH。",
                "扩展已启用", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (UploadException ex)
        {
            SetBusy(false, string.Empty);
            await RefreshAsync();
            ActionStatus.Text = "启用失败：" + ex.Message;
            ActionStatus.Foreground = (Brush)FindResource("DangerBrush");
            var detail = string.IsNullOrWhiteSpace(ex.Detail) ? string.Empty : "\n\n原始输出（尾部）：\n" + (ex.Detail.Length > 900 ? ex.Detail[^900..] : ex.Detail);
            MessageBox.Show(Window.GetWindow(this), "扩展没有启用成功：" + ex.Message + detail, "启用失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            SetBusy(false, string.Empty);
            await RefreshAsync();
            ActionStatus.Text = "启用失败：" + ex.Message;
            ActionStatus.Foreground = (Brush)FindResource("DangerBrush");
            MessageBox.Show(Window.GetWindow(this), "扩展没有启用成功：" + ex.Message, "启用失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Disable_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var answer = MessageBox.Show(Window.GetWindow(this),
            "停用扩展 Dsh-GitHub-UP？\n\n只会去掉当前 DeepSeek Harness 配置里的这一项登记与配对信息；不会删除 GithubUP、扩展文件夹或其他插件。",
            "停用扩展", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        SetBusy(true, "正在停用扩展…");
        try
        {
            await AppHost.Extensions.DisableAsync();
            SetBusy(false, "已停用扩展。");
            ActionStatus.Foreground = (Brush)FindResource("MutedBrush");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            SetBusy(false, string.Empty);
            await RefreshAsync();
            ActionStatus.Text = "停用失败：" + ex.Message;
            ActionStatus.Foreground = (Brush)FindResource("DangerBrush");
        }
    }

    private async void Disconnect_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var answer = MessageBox.Show(Window.GetWindow(this),
            "断开配对会删除配对信息并更换本机口令；已登记的扩展需要回到这里重新启用后才能上传。继续？",
            "断开配对", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        await AppHost.DisconnectAsync();
        ActionStatus.Foreground = (Brush)FindResource("MutedBrush");
        ActionStatus.Text = "已断开配对并更换本机口令。";
        await RefreshAsync();
    }

    private async void CopyStatus_Click(object sender, RoutedEventArgs e)
    {
        await AppHost.EnsureServerStartedAsync();
        var status = AppHost.Extensions.GetStatus();
        var last = AppHost.Tasks.LastSnapshot;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("GithubUP 本机状态");
        sb.AppendLine("程序版本：" + AppPaths.Version);
        sb.AppendLine("本机回环：" + (AppHost.Port is { } p ? "127.0.0.1:" + p : "未运行"));
        sb.AppendLine("DSH 程序：" + (status.DshExe ?? "未找到"));
        sb.AppendLine("DSH 配置目录：" + (status.ProfileDir ?? "未找到"));
        sb.AppendLine("扩展登记：" + (status.Enabled ? "已启用" : "未启用"));
        sb.AppendLine("配对状态：" + (status.Paired ? "有效" : "无效或未配对"));
        sb.AppendLine("扩展版本：" + status.EnabledVersion + "（随程序版本 " + status.PackagedVersion + "）");
        if (status.Notice is not null) sb.AppendLine("提示：" + status.Notice);
        sb.AppendLine("最近任务：" + (last is null ? "尚未运行" : $"{last.Status} {last.Owner}/{last.Repo}"));
        var text = AppHost.Log.Redactor.Redact(sb.ToString());
        Clipboard.SetText(text);
        CopyFeedback.Visibility = Visibility.Visible;
        _timer.Stop();
        _timer.Start();
    }
}
