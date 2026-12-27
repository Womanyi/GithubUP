using System.Text;

namespace GithubUP.Core;

/// <summary>脱敏日志：按天写入 %AppData%\GithubUP\logs\uploader-日期.log，并广播给界面。</summary>
public sealed class LogService
{
    private readonly object _sync = new();
    private readonly string _dir;

    public LogService(Redactor? redactor = null, string? logsDir = null)
    {
        Redactor = redactor ?? new Redactor();
        _dir = logsDir ?? AppPaths.LogsDir;
    }

    public Redactor Redactor { get; }

    public event Action<string>? LineWritten;

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message) => Write("ERROR", message);

    public void Write(string level, string? message)
    {
        if (message is null)
        {
            return;
        }

        var now = DateTimeOffset.Now;
        var safe = Redactor.Redact(message);
        var lines = safe.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (var raw in lines)
        {
            var line = $"{now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {raw}";
            try
            {
                lock (_sync)
                {
                    Directory.CreateDirectory(_dir);
                    var file = Path.Combine(_dir, $"uploader-{now:yyyy-MM-dd}.log");
                    using var fs = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    using var writer = new StreamWriter(fs, new UTF8Encoding(false));
                    writer.WriteLine(line);
                }
            }
            catch (IOException)
            {
                // 写日志失败不能影响上传本身。
            }
            catch (UnauthorizedAccessException)
            {
            }

            LineWritten?.Invoke(line);
        }
    }
}
