using System.Diagnostics;
using System.Text;

namespace GithubUP.Core;

public sealed class GitLocation
{
    public string GitExe { get; init; } = string.Empty;
    /// <summary>PortableGit / Git for Windows 根目录（含 mingw64 与 cmd）；用于设置 GIT_EXEC_PATH 与 PATH。</summary>
    public string? RootDir { get; init; }
    public bool IsBundled { get; init; }
}

public sealed class GitResult
{
    public int ExitCode { get; init; }
    public string StdOut { get; init; } = string.Empty;
    public string StdErr { get; init; } = string.Empty;
    public string Combined => string.IsNullOrEmpty(StdOut) ? StdErr : string.IsNullOrEmpty(StdErr) ? StdOut : StdOut + "\n" + StdErr;
}

/// <summary>唯一允许启动 git.exe 的地方。不执行 git config --global，不改系统 PATH。</summary>
public sealed class GitRunner
{
    public GitLocation? Resolve(AppSettings settings, string? baseDir, out string? error)
    {
        error = null;
        baseDir ??= AppPaths.BaseDir;
        var configured = settings.GitPath?.Trim();
        if (!string.IsNullOrEmpty(configured))
        {
            try
            {
                var full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(configured));
                if (Directory.Exists(full))
                {
                    full = Path.Combine(full, "cmd", "git.exe");
                }

                if (File.Exists(full))
                {
                    return new GitLocation { GitExe = full, RootDir = GuessRoot(full), IsBundled = false };
                }

                error = $"设置里指定的 git.exe 不存在：{configured}。请修改路径，或清空以使用程序自带的 Git。";
                return null;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                error = "设置里的 git.exe 路径无效：" + configured;
                return null;
            }
        }

        var bundled = Path.Combine(baseDir, "git", "cmd", "git.exe");
        if (File.Exists(bundled))
        {
            return new GitLocation { GitExe = bundled, RootDir = Path.Combine(baseDir, "git"), IsBundled = true };
        }

        // 开发机 / 测试环境：显式允许时才从 PATH 查找；正式安装包永远优先使用自带 Git。
        var allowPath = string.Equals(Environment.GetEnvironmentVariable("GITHUBUP_ALLOW_PATH_GIT"), "1", StringComparison.Ordinal);
        var envGit = Environment.GetEnvironmentVariable("GITHUBUP_GIT_PATH");
        if (!string.IsNullOrEmpty(envGit) && File.Exists(envGit))
        {
            return new GitLocation { GitExe = Path.GetFullPath(envGit), RootDir = GuessRoot(envGit), IsBundled = false };
        }

        if (allowPath)
        {
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim(), "git.exe");
                    if (File.Exists(candidate))
                    {
                        return new GitLocation { GitExe = candidate, RootDir = GuessRoot(candidate), IsBundled = false };
                    }
                }
                catch (ArgumentException)
                {
                }
            }
        }

        error = "找不到 git.exe。请确认程序目录下的 git\\cmd\\git.exe 存在，或在「设置」页指定自己的 Git 路径。";
        return null;
    }

    public string AutoDetect(AppSettings settings, string? baseDir = null)
    {
        var loc = Resolve(settings, baseDir, out var error);
        if (loc is null)
        {
            return error ?? "未找到 Git。";
        }

        var which = loc.IsBundled ? "内置 PortableGit" : !string.IsNullOrEmpty(settings.GitPath) ? "设置指定的 Git" : "PATH 中的 Git";
        return $"{which}：{loc.GitExe}";
    }

    private static string? GuessRoot(string gitExe)
    {
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(gitExe));
            if (dir is null)
            {
                return null;
            }

            var name = Path.GetFileName(dir);
            var root = string.Equals(name, "cmd", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "bin", StringComparison.OrdinalIgnoreCase)
                ? Path.GetDirectoryName(dir)
                : null;
            if (root is not null && Directory.Exists(Path.Combine(root, "mingw64")))
            {
                return root;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
        }

        return null;
    }

    public async Task<GitResult> RunAsync(
        GitLocation location,
        string workingDirectory,
        IReadOnlyList<string> args,
        IReadOnlyDictionary<string, string?>? extraEnv,
        CancellationToken ct,
        Action<string>? onStdOut = null,
        Action<string>? onStdErr = null)
    {
        ct.ThrowIfCancellationRequested();
        if (!Directory.Exists(workingDirectory))
        {
            throw new UploadException("git_failed", "git 的工作目录不存在：" + workingDirectory);
        }

        var psi = new ProcessStartInfo
        {
            FileName = location.GitExe,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        // 避免进程继承到调用方可能设置的 GIT_DIR 等变量，也避免 git 弹出交互提示。
        foreach (var remove in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_OBJECT_DIRECTORY", "GIT_ALTERNATE_OBJECT_DIRECTORIES", "GIT_COMMON_DIR", "GIT_PREFIX", "GIT_NAMESPACE", "GIT_ASKPASS", "SSH_ASKPASS", "GITHUBUP_GIT_USERNAME", "GITHUBUP_GIT_TOKEN" })
        {
            psi.Environment.Remove(remove);
        }

        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GCM_INTERACTIVE"] = "never";
        psi.Environment["GIT_PAGER"] = "cat";
        psi.Environment["PAGER"] = "cat";
        if (location.RootDir is not null)
        {
            // Git for Windows 有两种常见运行时目录：经典 PortableGit 用 mingw64，较新的 UCRT 构建用 ucrt64。
            var runtimeDir = Path.Combine(location.RootDir, "mingw64");
            if (!Directory.Exists(Path.Combine(runtimeDir, "libexec", "git-core")) && Directory.Exists(Path.Combine(location.RootDir, "ucrt64", "libexec", "git-core")))
            {
                runtimeDir = Path.Combine(location.RootDir, "ucrt64");
            }

            var execPath = Path.Combine(runtimeDir, "libexec", "git-core");
            if (Directory.Exists(execPath))
            {
                psi.Environment["GIT_EXEC_PATH"] = execPath;
            }

            var prepend = string.Join(';', new[]
            {
                Path.Combine(runtimeDir, "bin"),
                Path.Combine(location.RootDir, "cmd"),
                Path.Combine(location.RootDir, "mingw64", "bin"),
                Path.Combine(location.RootDir, "ucrt64", "bin"),
                Path.Combine(location.RootDir, "bin"),
                Path.Combine(location.RootDir, "usr", "bin"),
            }.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase));
            if (prepend.Length > 0)
            {
                psi.Environment["PATH"] = prepend + ";" + (psi.Environment.TryGetValue("PATH", out var oldPath) ? oldPath : Environment.GetEnvironmentVariable("PATH") ?? string.Empty);
            }
        }

        if (extraEnv is not null)
        {
            foreach (var pair in extraEnv)
            {
                if (pair.Value is null)
                {
                    psi.Environment.Remove(pair.Key);
                }
                else
                {
                    psi.Environment[pair.Key] = pair.Value;
                }
            }
        }

        using var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start())
            {
                throw new UploadException("git_missing", "无法启动 git：" + location.GitExe);
            }
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new UploadException("git_missing", "无法启动 git：" + location.GitExe + "（" + ex.Message + "）");
        }

        try
        {
            process.StandardInput.Close();
        }
        catch (IOException)
        {
        }

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var outPump = PumpAsync(process.StandardOutput, stdout, onStdOut);
        var errPump = PumpAsync(process.StandardError, stderr, onStdErr);

        var cancelled = false;
        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }

            try
            {
                process.WaitForExit(10000);
            }
            catch (InvalidOperationException)
            {
            }
        }

        await Task.WhenAll(outPump, errPump).ConfigureAwait(false);
        if (cancelled || ct.IsCancellationRequested)
        {
            throw new OperationCanceledException("git 已取消", ct);
        }

        return new GitResult { ExitCode = process.ExitCode, StdOut = stdout.ToString(), StdErr = stderr.ToString() };
    }

    private static async Task PumpAsync(StreamReader reader, StringBuilder sink, Action<string>? onLine)
    {
        var buffer = new char[4096];
        var line = new StringBuilder();
        while (true)
        {
            int n;
            try
            {
                n = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length)).ConfigureAwait(false);
            }
            catch (IOException)
            {
                break;
            }

            if (n == 0)
            {
                break;
            }

            for (var i = 0; i < n; i++)
            {
                var c = buffer[i];
                if (c == '\r' || c == '\n')
                {
                    if (line.Length > 0)
                    {
                        var text = line.ToString();
                        line.Clear();
                        sink.AppendLine(text);
                        onLine?.Invoke(text);
                    }
                }
                else
                {
                    line.Append(c);
                }
            }
        }

        if (line.Length > 0)
        {
            var text = line.ToString();
            sink.AppendLine(text);
            onLine?.Invoke(text);
        }
    }

    /// <summary>把 git 的常见失败翻译成人话，并给出稳定的错误码。</summary>
    public static UploadException Classify(string action, GitResult result)
    {
        var text = result.Combined;
        var lower = text.ToLowerInvariant();
        var detail = text.Trim();
        if (detail.Length > 8000)
        {
            detail = detail[^8000..];
        }

        if (lower.Contains("non-fast-forward") || lower.Contains("fetch first") || lower.Contains("failed to push some refs") && lower.Contains("rejected") || lower.Contains("not possible to fast-forward"))
        {
            return new UploadException("diverged", $"{action}被 GitHub 拒绝：远程分支有本地没有的提交（分支已分歧）。本工具不会强推；请先拉取并合并，或改用其他分支。", detail);
        }

        if (lower.Contains("git lfs") || lower.Contains("lfs object") || lower.Contains("lfs/objects") || lower.Contains("batch response") || lower.Contains("data quota") || lower.Contains("lfs: ") || lower.Contains("smudge filter lfs failed") || lower.Contains("filter-process"))
        {
            return new UploadException("lfs_failed", $"{action}失败：Git LFS 对象上传失败。可能是 GitHub LFS 存储/带宽额度不足、令牌缺少 LFS 权限或网络中断。可到 GitHub 设置查看 LFS 用量，或在「设置」中关闭大文件 Git LFS 后改用 Release 附件（单附件最大 2GB）。", detail);
        }

        if (lower.Contains("authentication failed") || lower.Contains("invalid username or password") || lower.Contains("invalid username or token") || lower.Contains("could not read username") || lower.Contains("could not read password") || lower.Contains("terminal prompts disabled") || lower.Contains("the requested url returned error: 401") || lower.Contains("the requested url returned error: 403") || lower.Contains("permission denied") || lower.Contains("access denied") || lower.Contains("repository not found"))
        {
            return new UploadException("auth", $"{action}失败：GitHub 认证或权限不足。请确认令牌有效、包含 Contents 写权限（以及创建仓库所需的权限），并且目标仓库存在。", detail);
        }

        if (lower.Contains("could not resolve host") || lower.Contains("failed to connect") || lower.Contains("unable to access") || lower.Contains("connection timed out") || lower.Contains("operation timed out") || lower.Contains("rpc failed") || lower.Contains("the remote end hung up") || lower.Contains("connection reset") || lower.Contains("empty reply from server") || lower.Contains("ssl") && lower.Contains("error") || lower.Contains("gnutls") || lower.Contains("schannel"))
        {
            return new UploadException("network", $"{action}失败：网络连接中断或无法连接 GitHub。请检查网络或代理设置后重试。", detail);
        }

        if (lower.Contains("file is larger than") || lower.Contains("exceeds") && lower.Contains("limit") || lower.Contains("large files") || lower.Contains("gh001") || lower.Contains("gh013"))
        {
            return new UploadException("too_large", $"{action}失败：文件超过 GitHub 的大小限制。GitHub 普通 Git 仓库的硬上限是单文件 100 MiB（104,857,600 字节）；超过它不能用普通 Git 提交，需要 Git LFS 或改为 Release 附件。", detail);
        }

        if (lower.Contains("not a git repository"))
        {
            return new UploadException("not_a_repo", "这个目录不是 Git 仓库。请改走「快速上传」，或先在目录里初始化 Git 仓库。", detail);
        }

        return new UploadException("git_failed", $"{action}失败（git 退出码 {result.ExitCode}）。可展开原始输出查看细节。", detail);
    }
}
