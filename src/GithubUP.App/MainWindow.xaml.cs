using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using GithubUP.Core;

namespace GithubUP.App;

public interface INavigable
{
    void OnShown();
}

public partial class MainWindow : Window
{
    private readonly Dictionary<string, UserControl> _pages = new();
    private readonly Dictionary<string, RadioButton> _nav = new();
    private string _current = "upload";
    private bool _ready;
    private bool _navigating;

    public UploadPage Upload { get; }
    public RepositoryPage Repository { get; }
    public ReleasesPage Releases { get; }
    public WorkbenchPage Workbench { get; }
    public ProgressPage Progress { get; }
    public AccountsPage Accounts { get; }
    public SettingsPage SettingsView { get; }
    public ConnectionPage Connection { get; }
    public AboutPage About { get; }

    public MainWindow()
    {
        InitializeComponent();
        AppHost.Initialize();
        Upload = new UploadPage(this);
        Repository = new RepositoryPage(this);
        Releases = new ReleasesPage(this);
        Workbench = new WorkbenchPage(this);
        Progress = new ProgressPage(this);
        Accounts = new AccountsPage(this);
        SettingsView = new SettingsPage(this);
        Connection = new ConnectionPage(this);
        About = new AboutPage(this);
        _pages["upload"] = Upload;
        _pages["repo"] = Repository;
        _pages["releases"] = Releases;
        _pages["workbench"] = Workbench;
        _pages["progress"] = Progress;
        _pages["accounts"] = Accounts;
        _pages["settings"] = SettingsView;
        _pages["connection"] = Connection;
        _pages["about"] = About;
        _nav["upload"] = NavUpload;
        _nav["repo"] = NavRepo;
        _nav["releases"] = NavReleases;
        _nav["workbench"] = NavWorkbench;
        _nav["progress"] = NavProgress;
        _nav["accounts"] = NavAccounts;
        _nav["settings"] = NavSettings;
        _nav["connection"] = NavConnection;
        _nav["about"] = NavAbout;
        PageHost.Content = Upload;
        AppHost.Log.LineWritten += _ => Dispatcher.BeginInvoke(() => UpdateFooter());
        _ready = true;
    }

    public void Navigate(string key)
    {
        if (!_ready || _navigating || !_pages.TryGetValue(key, out var page))
        {
            return;
        }

        _navigating = true;
        try
        {
        _current = key;
        PageHost.Content = page;
        if (_nav.TryGetValue(key, out var radio))
        {
            radio.IsChecked = true;
        }

        if (page is INavigable navigable)
        {
            navigable.OnShown();
        }
        }
        finally
        {
            _navigating = false;
        }
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string tag)
        {
            Navigate(tag);
        }
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await AppHost.EnsureServerStartedAsync();
        UpdateFooter();
        if (!AppHost.Settings.Current.AgreementAccepted)
        {
            var dialog = new AgreementWindow { Owner = this };
            var accepted = dialog.ShowDialog() == true;
            if (!accepted)
            {
                Close();
                return;
            }

            Upload.RefreshFromSettingsAndAccounts();
        }
    }

    private void UpdateFooter()
    {
        if (FooterStatus is null)
        {
            return;
        }

        if (AppHost.StartupError is not null)
        {
            FooterStatus.Text = "本机服务启动失败 · 查看日志";
            FooterStatus.ToolTip = AppHost.StartupError;
        }
        else if (AppHost.Port is { } port)
        {
            FooterStatus.Text = $"本机回环 127.0.0.1:{port}";
            FooterStatus.ToolTip = "只监听本机回环地址，供 DSH 扩展在配对后调用。";
        }
        else
        {
            FooterStatus.Text = "本机服务启动中…";
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        try
        {
            AppHost.ShutdownAsync().Wait(TimeSpan.FromSeconds(3));
        }
        catch
        {
        }
    }
}
