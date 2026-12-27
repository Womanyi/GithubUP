using System.Windows;
using System.Windows.Threading;
using GithubUP.Core;

namespace GithubUP.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        var command = e.Args.FirstOrDefault(a => string.Equals(a, "--uninstall-cleanup", StringComparison.OrdinalIgnoreCase)
                                                 || string.Equals(a, "--enable-extension", StringComparison.OrdinalIgnoreCase)
                                                 || string.Equals(a, "--disable-extension", StringComparison.OrdinalIgnoreCase));
        if (command is not null)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = RunCliAsync(command);
            return;
        }

        ShutdownMode = ShutdownMode.OnMainWindowClose;
        AppHost.Initialize();
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            AppHost.Log?.Error("界面未处理异常：" + e.Exception);
        }
        catch
        {
        }

        MessageBox.Show("发生未预期的错误：" + e.Exception.Message + "\n详细信息已写入日志。", "GithubUP", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    /// <summary>无窗口命令行模式：供卸载器清理扩展登记，也便于自动化/脚本启用或停用扩展。</summary>
    private static async Task RunCliAsync(string command)
    {
        var exitCode = 1;
        var initialized = false;
        try
        {
            if (command == "--uninstall-cleanup")
            {
                var log = new LogService(null);
                var manager = new ExtensionManager(log);
                var ok = await manager.CleanupForUninstallAsync();
                exitCode = ok ? 0 : 1;
            }
            else
            {
                AppHost.Initialize();
                initialized = true;
                if (command == "--enable-extension")
                {
                    await AppHost.EnsureServerStartedAsync();
                    if (AppHost.Server is null)
                    {
                        throw new UploadException("server_not_ready", "本机回环服务没有启动：" + (AppHost.StartupError ?? "未知原因"));
                    }

                    var status = await AppHost.Extensions.EnableAsync();
                    exitCode = status.Enabled && status.Paired ? 0 : 1;
                }
                else
                {
                    var status = await AppHost.Extensions.DisableAsync();
                    exitCode = status.Enabled ? 1 : 0;
                }
            }
        }
        catch (Exception ex)
        {
            try
            {
                AppHost.Log?.Error("命令行模式 " + command + " 失败：" + ex.Message);
            }
            catch
            {
            }

            exitCode = 1;
        }
        finally
        {
            if (initialized)
            {
                try
                {
                    await AppHost.ShutdownAsync();
                }
                catch
                {
                }
            }
        }

        Current.Shutdown(exitCode);
    }
}
