using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GithubUP.Core;
using TaskStatus = GithubUP.Core.TaskStatus;

namespace GithubUP.App;

public partial class ProgressPage : UserControl, INavigable
{
    private readonly MainWindow _host;
    private string? _lastTaskId;
    private string _primaryLink = string.Empty;
    private string _repoLink = string.Empty;
    private readonly DispatcherTimer _copyTimer;

    public ProgressPage(MainWindow host)
    {
        InitializeComponent();
        _host = host;
        _copyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.2) };
        _copyTimer.Tick += (_, _) => { _copyTimer.Stop(); LinkCopiedText.Visibility = Visibility.Collapsed; LogFeedbackText.Visibility = Visibility.Collapsed; };
        AppHost.Tasks.StateChanged += OnTaskStateChanged;
        AppHost.Log.LineWritten += OnLogLine;
        Loaded += (_, _) => RefreshFromLast();
    }

    public void OnShown()
    {
        RefreshFromLast();
        LogBox.ScrollToEnd();
    }

    private void RefreshFromLast()
    {
        var snapshot = AppHost.Tasks.LastSnapshot;
        if (snapshot is null)
        {
            Apply(new TaskSnapshot { Status = TaskStatus.Running, Progress = new TaskProgress { Stage = "等待任务" } }, false);
            return;
        }

        if (_lastTaskId != snapshot.Id)
        {
            _lastTaskId = snapshot.Id;
            LogBox.Text = string.Join(Environment.NewLine, AppHost.Tasks.GetLogTail(snapshot.Id, 900)) + (LogBox.Text.Length > 0 ? Environment.NewLine : string.Empty);
        }

        Apply(snapshot, true);
        LogBox.ScrollToEnd();
    }

    private void OnTaskStateChanged(TaskSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!string.Equals(_lastTaskId, snapshot.Id, StringComparison.Ordinal))
            {
                _lastTaskId = snapshot.Id;
                LogBox.Clear();
                var tail = AppHost.Tasks.GetLogTail(snapshot.Id, 900);
                if (tail.Count > 0)
                {
                    LogBox.Text = string.Join(Environment.NewLine, tail) + Environment.NewLine;
                }

                LogBox.ScrollToEnd();
            }

            Apply(snapshot, true);
        });
    }

    private void OnLogLine(string line)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnLogLine(line));
            return;
        }

        var currentId = AppHost.Tasks.CurrentTaskId;
        if (_lastTaskId is null || !string.Equals(currentId, _lastTaskId, StringComparison.Ordinal) && AppHost.Tasks.IsBusy)
        {
            return;
        }

        if (string.IsNullOrEmpty(_lastTaskId))
        {
            return;
        }

        // 任务结束后仍可能收到收尾日志（完成/错误），只在属于当前显示任务时追加。
        if (LogBox.Text.Length > 450000)
        {
            LogBox.Text = LogBox.Text[^300000..];
        }

        LogBox.AppendText(line + Environment.NewLine);
        LogBox.ScrollToEnd();
    }

    private void Apply(TaskSnapshot s, bool hasTask)
    {
        if (!hasTask)
        {
            StageText.Text = "等待任务";
            TaskTitle.Text = "还没有开始任何任务。到「上传」页选择文件并开始吧。";
            PercentText.Text = "0%";
            ProgressBar.Value = 0;
            CurrentText.Text = "—";
            TransferredText.Text = "—";
            SpeedText.Text = "—";
            EtaText.Text = "—";
            CancelProgressButton.Visibility = Visibility.Collapsed;
            ResultCard.Visibility = Visibility.Collapsed;
            return;
        }

        var p = s.Progress;
        var running = s.Status == TaskStatus.Running;
        TaskTitle.Text = ModeLabel(s.Mode) + " → " + s.Owner + "/" + s.Repo + (string.IsNullOrEmpty(s.Target) ? string.Empty : "  @ " + s.Target);
        StageText.Text = running ? (string.IsNullOrEmpty(p.Stage) ? "准备中" : p.Stage) : s.Status switch
        {
            TaskStatus.Succeeded => s.Result?.NothingToCommit == true ? "没有需要提交的内容" : "完成",
            TaskStatus.Failed => "上传失败",
            TaskStatus.Cancelled => "已取消",
            _ => p.Stage,
        };
        PercentText.Text = $"{p.Percent:0}%";
        ProgressBar.Value = Math.Clamp(p.Percent, 0, 100);
        CurrentText.Text = string.IsNullOrEmpty(p.CurrentItem) ? (running ? "…" : "—") : p.CurrentItem;
        CurrentText.ToolTip = p.CurrentItem;
        TransferredText.Text = p.TotalBytes > 0
            ? $"{TaskManager.FormatBytes(p.TransferredBytes)} / {TaskManager.FormatBytes(p.TotalBytes)}"
            : p.TransferredBytes > 0 ? TaskManager.FormatBytes(p.TransferredBytes) : "—";
        SpeedText.Text = running && p.BytesPerSecond > 0.01 ? TaskManager.FormatBytes((long)p.BytesPerSecond) + "/s" : "—";
        EtaText.Text = running && p.EtaSeconds is { } e ? FormatDuration(e) : "—";
        CancelProgressButton.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        CancelProgressButton.IsEnabled = running;
        CancelProgressButton.Content = "取消任务";

        if (running)
        {
            ResultCard.Visibility = Visibility.Collapsed;
            return;
        }

        ResultCard.Visibility = Visibility.Visible;
        LinkRow.Visibility = Visibility.Collapsed;
        DetailExpander.Visibility = Visibility.Collapsed;
        _primaryLink = string.Empty;
        _repoLink = string.Empty;

        if (s.Status == TaskStatus.Succeeded && s.Result is not null)
        {
            ResultTitle.Text = s.Result.NothingToCommit ? "没有需要提交的内容" : "上传成功";
            ResultTitle.Foreground = (Brush)FindResource("SuccessBrush");
            ResultMessage.Text = s.Result.Message;
            _repoLink = s.Result.RepoUrl ?? string.Empty;
            _primaryLink = !string.IsNullOrEmpty(s.Result.ReleaseUrl) ? s.Result.ReleaseUrl : !string.IsNullOrEmpty(s.Result.CommitUrl) ? s.Result.CommitUrl : _repoLink;
            if (!string.IsNullOrEmpty(_primaryLink))
            {
                LinkText.Text = _primaryLink;
                LinkRow.Visibility = Visibility.Visible;
                OpenLinkButton.Visibility = IsWebLink(_primaryLink) ? Visibility.Visible : Visibility.Collapsed;
                OpenRepoButton.Visibility = _repoLink.Length > 0 && _repoLink != _primaryLink && IsWebLink(_repoLink) ? Visibility.Visible : Visibility.Collapsed;
            }

            if (s.Result.Assets.Count > 0)
            {
                ResultMessage.Text = s.Result.Message + "\n附件：" + string.Join("、", s.Result.Assets);
            }
        }
        else if (s.Status == TaskStatus.Failed && s.Error is not null)
        {
            ResultTitle.Text = "上传失败";
            ResultTitle.Foreground = (Brush)FindResource("DangerBrush");
            ResultMessage.Text = s.Error.Message;
            if (!string.IsNullOrWhiteSpace(s.Error.Detail))
            {
                DetailText.Text = s.Error.Detail;
                DetailExpander.Visibility = Visibility.Visible;
                DetailExpander.IsExpanded = false;
            }
        }
        else if (s.Status == TaskStatus.Cancelled)
        {
            ResultTitle.Text = "已取消";
            ResultTitle.Foreground = (Brush)FindResource("WarnBrush");
            ResultMessage.Text = s.Error?.Message ?? "已取消上传。";
        }
    }

    private static bool IsWebLink(string link) => link.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || link.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    private static string ModeLabel(UploadMode mode) => mode switch
    {
        UploadMode.Quick => "快速上传",
        UploadMode.Sync => "仓库同步",
        UploadMode.Release => "发布附件",
        _ => mode.ToString(),
    };

    private static string FormatDuration(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0)
        {
            return "—";
        }

        if (seconds < 1) return "不到 1 秒";
        if (seconds < 60) return $"{seconds:0} 秒";
        if (seconds < 3600) return $"{(int)(seconds / 60)} 分 {(int)(seconds % 60)} 秒";
        return $"{(int)(seconds / 3600)} 小时 {(int)((seconds % 3600) / 60)} 分";
    }

    private void CancelProgress_Click(object sender, RoutedEventArgs e)
    {
        CancelProgressButton.IsEnabled = false;
        CancelProgressButton.Content = "正在取消…";
        AppHost.Tasks.Cancel();
    }

    private void CopyLink_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_primaryLink)) return;
        Clipboard.SetText(_primaryLink);
        LinkCopiedText.Visibility = Visibility.Visible;
        _copyTimer.Stop();
        _copyTimer.Start();
    }

    private void OpenLink_Click(object sender, RoutedEventArgs e) => OpenUrl(_primaryLink);

    private void OpenRepo_Click(object sender, RoutedEventArgs e) => OpenUrl(_repoLink);

    private static void OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show("无法打开链接：" + ex.Message, "GithubUP", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void CopyLog_Click(object sender, RoutedEventArgs e)
    {
        if (LogBox.Text.Length == 0) return;
        Clipboard.SetText(LogBox.Text);
        LogFeedbackText.Visibility = Visibility.Visible;
        _copyTimer.Stop();
        _copyTimer.Start();
    }

    private void OpenLogFile_Click(object sender, RoutedEventArgs e)
    {
        var file = Path.Combine(AppPaths.LogsDir, $"uploader-{DateTime.Now:yyyy-MM-dd}.log");
        if (!File.Exists(file))
        {
            MessageBox.Show(Window.GetWindow(this), "今天的日志文件还不存在。", "GithubUP", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), "无法打开日志文件：" + ex.Message, "GithubUP", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
}
