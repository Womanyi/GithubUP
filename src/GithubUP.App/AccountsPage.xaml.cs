using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GithubUP.Core;

namespace GithubUP.App;

public partial class AccountsPage : UserControl, INavigable
{
    private readonly MainWindow _host;
    private string? _lastTestedToken;
    private string? _lastTestedLogin;
    private bool _busy;

    public AccountsPage(MainWindow host)
    {
        InitializeComponent();
        _host = host;
        AppHost.Accounts.Changed += () => Dispatcher.BeginInvoke(RefreshList);
        Loaded += (_, _) => RefreshList();
    }

    public void OnShown() => RefreshList();

    private void RefreshList()
    {
        var accounts = AppHost.Accounts.Accounts;
        AccountsList.ItemsSource = accounts;
        AccountsHeader.Text = $"已保存的账号（{accounts.Count}）";
        EmptyText.Visibility = accounts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (AppHost.Accounts.LoadError is not null)
        {
            SetStatus(AppHost.Accounts.LoadError, true);
        }
    }

    private void SetStatus(string text, bool error)
    {
        InlineStatus.Text = text;
        InlineStatus.Foreground = error ? (Brush)FindResource("DangerBrush") : (Brush)FindResource("SuccessBrush");
    }

    private async Task<(string? Login, string? Error)> TestTokenAsync(string token)
    {
        try
        {
            using var client = GitHubClient.Create(AppHost.Settings.Current);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            var user = await client.GetUserAsync(token, cts.Token);
            return (user.Login, null);
        }
        catch (UploadException ex)
        {
            return (null, ex.Message);
        }
        catch (OperationCanceledException)
        {
            return (null, "测试连接超时，请检查网络或代理设置。");
        }
        catch (Exception ex)
        {
            return (null, "测试连接失败：" + ex.Message);
        }
    }

    private async void TestButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var token = TokenBox.Password.Trim();
        if (token.Length == 0)
        {
            SetStatus("请先粘贴 GitHub 令牌。", true);
            return;
        }

        _busy = true;
        TestButton.IsEnabled = SaveButton.IsEnabled = false;
        SetStatus("正在测试连接（只请求 GET /user）…", false);
        InlineStatus.Foreground = (Brush)FindResource("MutedBrush");
        try
        {
            var (login, error) = await TestTokenAsync(token);
            if (login is null)
            {
                _lastTestedToken = null;
                SetStatus(error ?? "连接失败。", true);
                return;
            }

            _lastTestedToken = token;
            _lastTestedLogin = login;
            var kind = token.StartsWith("github_pat_", StringComparison.Ordinal) ? "fine-grained" : token.StartsWith("ghp_", StringComparison.Ordinal) ? "经典" : "其他格式";
            SetStatus($"连接成功：登录为 {login}（识别为{kind}令牌）。可以点击「保存账号」。", false);
        }
        finally
        {
            _busy = false;
            TestButton.IsEnabled = SaveButton.IsEnabled = true;
        }
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var token = TokenBox.Password.Trim();
        if (token.Length == 0)
        {
            SetStatus("请先粘贴 GitHub 令牌，并点击「测试连接」。", true);
            return;
        }

        _busy = true;
        TestButton.IsEnabled = SaveButton.IsEnabled = false;
        try
        {
            var login = _lastTestedToken == token ? _lastTestedLogin : null;
            if (string.IsNullOrEmpty(login))
            {
                SetStatus("保存前先测试连接…", false);
                InlineStatus.Foreground = (Brush)FindResource("MutedBrush");
                var (testedLogin, error) = await TestTokenAsync(token);
                if (testedLogin is null)
                {
                    _lastTestedToken = null;
                    SetStatus(error ?? "连接失败，未保存账号。", true);
                    return;
                }

                _lastTestedToken = token;
                _lastTestedLogin = testedLogin;
                login = testedLogin;
            }

            try
            {
                var info = AppHost.Accounts.Add(NameBox.Text, token, login);
                TokenBox.Clear();
                NameBox.Clear();
                _lastTestedToken = null;
                _lastTestedLogin = null;
                SetStatus($"已保存账号「{info.DisplayName}」（{info.Login}），令牌尾号 ••••{info.TokenTail}。", false);
                RefreshList();
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                SetStatus("保存失败：" + ex.Message, true);
            }
        }
        finally
        {
            _busy = false;
            TestButton.IsEnabled = SaveButton.IsEnabled = true;
        }
    }

    private void SetDefault_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is AccountInfo info)
        {
            AppHost.Accounts.SetDefault(info.Id);
            SetStatus($"已将「{info.DisplayName}」（{info.Login}）设为默认账号。", false);
            RefreshList();
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is AccountInfo info)
        {
            var answer = MessageBox.Show(Window.GetWindow(this),
                $"删除本机保存的账号「{info.DisplayName}」（{info.Login}）？\n\n令牌会从本机删除，不会撤销 GitHub 上的授权，也不影响已上传的仓库。",
                "删除账号", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }

            AppHost.Accounts.Remove(info.Id);
            SetStatus($"已删除本机账号「{info.DisplayName}」。", false);
            RefreshList();
        }
    }
}
