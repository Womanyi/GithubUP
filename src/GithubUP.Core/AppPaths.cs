namespace GithubUP.Core;

/// <summary>所有数据都放在当前用户目录：%AppData%\GithubUP\。</summary>
public static class AppPaths
{
    public const string AppName = "GithubUP";
    public const string Version = "0.4.0";
    public const string Author = "ManYi（LuLu）";
    public const string AuthorEmail = "womanyi2023@outlook.com";
    public const string License = "GPL-3.0-or-later";
    public const string DefaultBranch = "main";
    public const string DefaultCommitMessage = "Upload via GithubUP";
    public const string ExtensionPackageName = "@local/dsh-github-up";
    public const string ExtensionFolderName = "Dsh-GitHub-UP";
    public const int DefaultLoopbackPort = 47631;

    public static string BaseDir => AppContext.BaseDirectory;

    public static string DataDir
    {
        get
        {
            var overridden = Environment.GetEnvironmentVariable("GITHUBUP_DATA_DIR");
            return string.IsNullOrWhiteSpace(overridden)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName)
                : Path.GetFullPath(overridden);
        }
    }

    public static string AccountsFile => Path.Combine(DataDir, "accounts.bin");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string HistoryFile => Path.Combine(DataDir, "history.json");
    public static string SecretFile => Path.Combine(DataDir, "link.secret");
    /// <summary>扩展自己的配置文件（exe 路径、回环端口、配对口令）。</summary>
    public static string ExtensionConfigFile => Path.Combine(DataDir, "extension.json");
    /// <summary>本机回环当前监听状态（端口、版本、进程号）。</summary>
    public static string ServerStateFile => Path.Combine(DataDir, "server.json");
    public static string LogsDir => Path.Combine(DataDir, "logs");
    public static string BundledGit => Path.Combine(BaseDir, "git", "cmd", "git.exe");
    /// <summary>随安装包内置的 7-Zip 命令行（仅用于把 Release 超大附件打成仅存储分卷）。</summary>
    public static string BundledSevenZip => Path.Combine(BaseDir, "tools", "7z", "7z.exe");
    public static string BundledExtensionDir => Path.Combine(BaseDir, "extensions", ExtensionFolderName);
    public static string AskPassPath => Path.Combine(BaseDir, "GithubUP.AskPass.exe");

    public static string EnsureDataDirs()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(LogsDir);
        return DataDir;
    }

    public static string EffectiveWorkDir(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        return Path.Combine(DataDir, "work");
    }
}
