namespace GithubUP.Core;

public sealed class GitLfsConfigurationResult
{
    public List<string> Tracked { get; } = new();
    public List<string> AlreadyTracked { get; } = new();
}

/// <summary>
/// 使用 git 自带的 git lfs 子命令，把超过 100 MiB 的待提交文件加入 Git LFS：
/// 只写本次仓库的 local 配置与 .gitattributes，不修改全局 git 配置；不支持的 Git 会明确报错。
/// </summary>
public static class GitLfsConfigurator
{
    public static async Task<GitLfsConfigurationResult> ConfigureAsync(GitRunner git, GitLocation location, string workDir, IEnumerable<string> relativePaths, LogService log, CancellationToken ct)
    {
        var paths = relativePaths.Distinct(StringComparer.Ordinal).ToList();
        var result = new GitLfsConfigurationResult();
        if (paths.Count == 0)
        {
            return result;
        }

        var version = await git.RunAsync(location, workDir, new[] { "lfs", "version" }, null, ct).ConfigureAwait(false);
        if (version.ExitCode != 0)
        {
            throw new UploadException("lfs_missing", "检测到超过 100 MiB 的文件，需要 Git LFS，但当前 git 不支持 git lfs（找不到 git-lfs）。请使用内置 PortableGit，或在「设置」中关闭大文件 Git LFS 后改用 Release 附件（单附件最大 2GB）。", version.Combined);
        }

        var firstLine = version.StdOut.Trim().Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
        log.Info("Git LFS：" + (string.IsNullOrEmpty(firstLine) ? "可用" : firstLine));

        var cleanConfig = await git.RunAsync(location, workDir, new[] { "config", "--local", "--get", "filter.lfs.clean" }, null, ct).ConfigureAwait(false);
        if (cleanConfig.ExitCode != 0 || string.IsNullOrWhiteSpace(cleanConfig.StdOut))
        {
            var install = await git.RunAsync(location, workDir, new[] { "lfs", "install", "--local" }, null, ct).ConfigureAwait(false);
            if (install.ExitCode != 0)
            {
                throw new UploadException("lfs_failed", "初始化 Git LFS 过滤器失败：" + install.Combined.Trim());
            }

            log.Info("已为本次仓库启用 Git LFS 过滤器（--local，不影响全局 git 配置）。");
        }

        foreach (var path in paths)
        {
            ct.ThrowIfCancellationRequested();
            var attr = await git.RunAsync(location, workDir, new[] { "check-attr", "filter", "--", path }, null, ct).ConfigureAwait(false);
            if (attr.ExitCode == 0 && attr.StdOut.TrimEnd().EndsWith(": lfs", StringComparison.OrdinalIgnoreCase))
            {
                result.AlreadyTracked.Add(path);
                continue;
            }

            var track = await git.RunAsync(location, workDir, new[] { "lfs", "track", "--", path }, null, ct).ConfigureAwait(false);
            if (track.ExitCode != 0)
            {
                throw new UploadException("lfs_failed", $"git lfs track 失败（{path}）：" + track.Combined.Trim());
            }

            result.Tracked.Add(path);
            log.Info("已把大文件加入 Git LFS 跟踪：" + path);
        }

        return result;
    }
}
