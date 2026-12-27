using System.Text.Json.Serialization;

namespace GithubUP.Core;

public enum UploadMode
{
    Quick,
    Sync,
    Release,
}

public enum RepoVisibility
{
    Public,
    Private,
}

public enum TaskStatus
{
    Running,
    Succeeded,
    Failed,
    Cancelled,
}

public enum AssetConflictPolicy
{
    Ask,
    Overwrite,
    Rename,
}

public static class ModeNames
{
    public static string ToApi(UploadMode mode) => mode switch
    {
        UploadMode.Quick => "quick",
        UploadMode.Sync => "sync",
        UploadMode.Release => "release",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

    public static bool TryParse(string? text, out UploadMode mode)
    {
        switch ((text ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "quick":
                mode = UploadMode.Quick;
                return true;
            case "sync":
                mode = UploadMode.Sync;
                return true;
            case "release":
                mode = UploadMode.Release;
                return true;
            default:
                mode = UploadMode.Quick;
                return false;
        }
    }
}

/// <summary>一次上传任务的输入。GUI 与回环服务都会收敂成这个类型。</summary>
public sealed class TaskRequest
{
    public UploadMode Mode { get; set; } = UploadMode.Quick;
    public List<string> Paths { get; set; } = new();
    public string Owner { get; set; } = string.Empty;
    public string Repo { get; set; } = string.Empty;
    /// <summary>快速上传与仓库同步的目标分支。同步时留空表示当前分支。</summary>
    public string Branch { get; set; } = string.Empty;
    /// <summary>Release 模式的 tag。</summary>
    public string Tag { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    /// <summary>省略或 public 都是公开；只有显式 private 才是私人。</summary>
    public RepoVisibility Visibility { get; set; } = RepoVisibility.Public;
    /// <summary>Release 模式：true=文件夹合并为单个 zip（默认）；false=非合并传输，文件夹里的每个文件作为独立附件上传。</summary>
    public bool MergeReleaseFolders { get; set; } = true;
    public AssetConflictPolicy AssetConflict { get; set; } = AssetConflictPolicy.Ask;
    /// <summary>使用者已在界面上确认过疑似密钥文件仍要上传。</summary>
    public bool AllowSensitive { get; set; }
    /// <summary>指定账号；为空用默认账号。</summary>
    public string? AccountId { get; set; }
}

public sealed class TaskProgress
{
    public string Stage { get; set; } = string.Empty;
    public double Percent { get; set; }
    public string CurrentItem { get; set; } = string.Empty;
    public long TransferredBytes { get; set; }
    public long TotalBytes { get; set; }
    public double BytesPerSecond { get; set; }
    public double? EtaSeconds { get; set; }
}

public sealed class TaskResultInfo
{
    public string Mode { get; set; } = string.Empty;
    public string RepoUrl { get; set; } = string.Empty;
    public string? CommitUrl { get; set; }
    public string? CommitSha { get; set; }
    public string? ReleaseUrl { get; set; }
    public string? Branch { get; set; }
    public string? Tag { get; set; }
    public string Visibility { get; set; } = "public";
    public int UploadedPaths { get; set; }
    public int IgnoredCount { get; set; }
    public long TotalBytes { get; set; }
    public bool NothingToCommit { get; set; }
    public bool RepoCreated { get; set; }
    public List<string> Assets { get; set; } = new();
    public string Message { get; set; } = string.Empty;
}

public sealed class TaskErrorInfo
{
    public string Code { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? Detail { get; set; }
}

public sealed class TaskSnapshot
{
    public string Id { get; set; } = string.Empty;
    public TaskStatus Status { get; set; }
    public TaskProgress Progress { get; set; } = new();
    public TaskResultInfo? Result { get; set; }
    public TaskErrorInfo? Error { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public UploadMode Mode { get; set; }
    public string Owner { get; set; } = string.Empty;
    public string Repo { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
}

/// <summary>可预期的失败：带稳定的错误码、给人看的原因和可展开的原始输出。</summary>
public class UploadException : Exception
{
    public UploadException(string code, string message, string? detail = null, Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
        Detail = detail;
    }

    public string Code { get; }
    public string? Detail { get; }
}

public sealed class AssetConflictRequest
{
    public string AssetName { get; set; } = string.Empty;
    public long ExistingSize { get; set; }
}
