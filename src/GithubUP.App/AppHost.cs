using GithubUP.Core;

namespace GithubUP.App;

/// <summary>界面与后台服务共用的应用容器。</summary>
public static class AppHost
{
    public static AccountService Accounts { get; private set; } = null!;
    public static SettingsService Settings { get; private set; } = null!;
    public static HistoryService History { get; private set; } = null!;
    public static LogService Log { get; private set; } = null!;
    public static TaskManager Tasks { get; private set; } = null!;
    public static GitHubAdminService Admin { get; private set; } = null!;
    public static ExtensionManager Extensions { get; private set; } = null!;
    public static LoopbackServer? Server { get; private set; }
    public static string Secret { get; private set; } = string.Empty;
    public static int? Port { get; private set; }
    public static string? StartupError { get; private set; }
    private static readonly SemaphoreSlim ServerGate = new(1, 1);

    public static void Initialize()
    {
        if (Accounts is not null)
        {
            return;
        }

        AppPaths.EnsureDataDirs();
        Log = new LogService();
        Accounts = new AccountService();
        Settings = new SettingsService();
        History = new HistoryService();
        Tasks = new TaskManager(Accounts, Settings, History, Log);
        Admin = new GitHubAdminService(Accounts, Settings);
        Extensions = new ExtensionManager(Log);
        Secret = Extensions.EnsureSecret();
        Log.Redactor.AddSecret(Secret);
    }

    public static async Task EnsureServerStartedAsync()
    {
        if (Server is not null && Server.IsRunning)
        {
            return;
        }

        await ServerGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Server is not null && Server.IsRunning)
            {
                return;
            }

            var server = new LoopbackServer(Tasks, Accounts, Log, Settings, Secret);
            var port = await server.StartAsync(AppPaths.DefaultLoopbackPort).ConfigureAwait(false);
            Server = server;
            Port = port;
            Extensions.CurrentPort = port;
            Extensions.CurrentSecret = Secret;

            // 若已配对，且口令没变只是端口因为占用顺延，更新插件配置里的端口。
            var config = Extensions.ReadConfig();
            if (config is not null && string.Equals(config.Secret, Secret, StringComparison.Ordinal) && config.Port != port)
            {
                config.Port = port;
                JsonStore.Save(AppPaths.ExtensionConfigFile, config);
                Log.Info($"已把扩展配对端口更新为 {port}");
            }

            StartupError = null;
        }
        catch (Exception ex)
        {
            StartupError = ex.Message;
            Log.Error("本机回环服务启动失败：" + ex.Message);
        }
        finally
        {
            ServerGate.Release();
        }
    }

    public static async Task DisconnectAsync()
    {
        try
        {
            if (File.Exists(AppPaths.ExtensionConfigFile))
            {
                File.Delete(AppPaths.ExtensionConfigFile);
            }
        }
        catch (IOException)
        {
        }

        Secret = Extensions.RegenerateSecret();
        Log.Redactor.AddSecret(Secret);
        if (Server is not null)
        {
            Server.UpdateSecret(Secret);
        }

        Extensions.CurrentSecret = Secret;
        Log.Info("已断开配对：删除配对信息并更换本机口令。");
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public static async Task ShutdownAsync()
    {
        try
        {
            if (Server is not null)
            {
                await Server.StopAsync().ConfigureAwait(false);
            }
        }
        catch
        {
        }

        Tasks?.Dispose();
    }
}
