namespace GithubUP.Core;

public sealed class AppSettings
{
    public string GitPath { get; set; } = string.Empty;
    /// <summary>none / system / manual</summary>
    public string ProxyMode { get; set; } = "system";
    public string ProxyUrl { get; set; } = string.Empty;
    public string DefaultBranch { get; set; } = AppPaths.DefaultBranch;
    public bool DefaultPublic { get; set; } = true;
    public string WorkDir { get; set; } = string.Empty;
    public bool DeleteTempAfterSuccess { get; set; } = true;
    /// <summary>超过 100 MiB 的文件自动用 Git LFS 上传（快速上传 / 仓库同步 / 仓库页上传）。需要 GitHub LFS 存储与带宽额度。</summary>
    public bool UseLfsForLargeFiles { get; set; } = true;
    /// <summary>Release 模式默认把文件夹合并为单个 .zip；false 表示默认非合并传输（逐个文件上传）。</summary>
    public bool ReleaseMergeFolders { get; set; } = true;
    public string ExtraIgnores { get; set; } = string.Empty;
    public string CommitAuthorName { get; set; } = AppPaths.Author;
    public string CommitAuthorEmail { get; set; } = AppPaths.AuthorEmail;
    public bool AgreementAccepted { get; set; }
    public string AgreementAcceptedVersion { get; set; } = string.Empty;
    public string Language { get; set; } = "zh-CN";
}

public sealed class SettingsService
{
    private readonly string _path;
    private readonly object _sync = new();
    private AppSettings _current;

    public SettingsService(string? path = null)
    {
        _path = path ?? AppPaths.SettingsFile;
        _current = Load();
        Normalize(_current);
    }

    public event Action? Changed;

    public AppSettings Current
    {
        get
        {
            lock (_sync)
            {
                return Clone(_current);
            }
        }
    }

    public void Save(AppSettings settings)
    {
        Normalize(settings);
        lock (_sync)
        {
            JsonStore.Save(_path, settings);
            _current = Clone(settings);
        }

        Changed?.Invoke();
    }

    public static void Normalize(AppSettings s)
    {
        s.ProxyMode = (s.ProxyMode ?? "system").ToLowerInvariant() is var mode && mode is "none" or "system" or "manual" ? mode : "system";
        s.ProxyUrl = (s.ProxyUrl ?? string.Empty).Trim();
        s.DefaultBranch = string.IsNullOrWhiteSpace(s.DefaultBranch) ? AppPaths.DefaultBranch : s.DefaultBranch.Trim();
        s.WorkDir = (s.WorkDir ?? string.Empty).Trim();
        s.GitPath = (s.GitPath ?? string.Empty).Trim();
        s.ExtraIgnores = s.ExtraIgnores ?? string.Empty;
        s.CommitAuthorName = string.IsNullOrWhiteSpace(s.CommitAuthorName) ? AppPaths.Author : s.CommitAuthorName.Trim();
        s.CommitAuthorEmail = string.IsNullOrWhiteSpace(s.CommitAuthorEmail) ? AppPaths.AuthorEmail : s.CommitAuthorEmail.Trim();
        s.Language = s.Language == "en-US" ? "en-US" : "zh-CN";
    }

    private AppSettings Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(_path);
            return System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, JsonStore.Options) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException)
        {
            return new AppSettings();
        }
    }

    private static AppSettings Clone(AppSettings s) => new()
    {
        GitPath = s.GitPath,
        ProxyMode = s.ProxyMode,
        ProxyUrl = s.ProxyUrl,
        DefaultBranch = s.DefaultBranch,
        DefaultPublic = s.DefaultPublic,
        WorkDir = s.WorkDir,
        DeleteTempAfterSuccess = s.DeleteTempAfterSuccess,
        UseLfsForLargeFiles = s.UseLfsForLargeFiles,
        ReleaseMergeFolders = s.ReleaseMergeFolders,
        ExtraIgnores = s.ExtraIgnores,
        CommitAuthorName = s.CommitAuthorName,
        CommitAuthorEmail = s.CommitAuthorEmail,
        AgreementAccepted = s.AgreementAccepted,
        AgreementAcceptedVersion = s.AgreementAcceptedVersion,
        Language = s.Language,
    };
}

public sealed class HistoryItem
{
    public UploadMode Mode { get; set; }
    public string Owner { get; set; } = string.Empty;
    public string Repo { get; set; } = string.Empty;
    public string Branch { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class HistoryService
{
    public const int MaxItems = 20;
    private readonly string _path;
    private readonly object _sync = new();
    private readonly List<HistoryItem> _items;

    public HistoryService(string? path = null)
    {
        _path = path ?? AppPaths.HistoryFile;
        _items = JsonStore.Load(_path, () => new List<HistoryItem>());
    }

    public IReadOnlyList<HistoryItem> Items
    {
        get
        {
            lock (_sync)
            {
                return _items.ToList();
            }
        }
    }

    public void Record(HistoryItem item)
    {
        item.UpdatedAt = DateTimeOffset.Now;
        lock (_sync)
        {
            _items.RemoveAll(i => i.Mode == item.Mode
                                  && string.Equals(i.Owner, item.Owner, StringComparison.OrdinalIgnoreCase)
                                  && string.Equals(i.Repo, item.Repo, StringComparison.OrdinalIgnoreCase)
                                  && string.Equals(i.Branch, item.Branch, StringComparison.Ordinal)
                                  && string.Equals(i.Tag, item.Tag, StringComparison.Ordinal));
            _items.Insert(0, item);
            if (_items.Count > MaxItems)
            {
                _items.RemoveRange(MaxItems, _items.Count - MaxItems);
            }

            JsonStore.Save(_path, _items);
        }
    }
}
