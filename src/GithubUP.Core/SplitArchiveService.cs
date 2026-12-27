using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace GithubUP.Core;

public sealed class SplitVolumeFile
{
    public string FilePath { get; set; } = string.Empty;
    public string AssetName { get; set; } = string.Empty;
    public long Size { get; set; }
}

public sealed class SplitArchiveResult
{
    public string ArchiveBasePath { get; set; } = string.Empty;
    public string VolumeSizeSpec { get; set; } = string.Empty;
    public long SourceSize { get; set; }
    public List<SplitVolumeFile> Volumes { get; } = new();
}

/// <summary>
/// 使用内置 7-Zip 把超过 2GB 的 Release 附件打成「仅存储」7z 分卷（-t7z -mx=0 -v2000m），
/// 输出标准 .7z.001 / .7z.002 … 卷。只压缩打包，不做有损或有损压缩之外的改写，解压卷即可还原原文件。
/// </summary>
public static class SplitArchiveService
{
    public const string DefaultVolumeSize = "2000m";

    public static string ResolveSevenZip(string? explicitPath = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            candidates.Add(explicitPath.Trim());
        }

        var env = Environment.GetEnvironmentVariable("GITHUBUP_7Z_PATH");
        if (!string.IsNullOrWhiteSpace(env))
        {
            candidates.Add(env.Trim());
        }

        candidates.Add(AppPaths.BundledSevenZip);
        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        throw new UploadException("7z_missing", "找不到 7-Zip（tools\\7z\\7z.exe），无法把超过 2GB 的 Release 附件自动分卷。请重新安装完整版本的 GithubUP，或手动拆分文件后再发布。");
    }

    public static long ParseVolumeBytes(string volumeSize)
    {
        var text = (volumeSize ?? string.Empty).Trim();
        if (text.Length < 2)
        {
            throw new UploadException("split_failed", "分卷大小格式无效：" + volumeSize);
        }

        var unit = char.ToLowerInvariant(text[^1]);
        var multiplier = unit switch
        {
            'k' => 1024L,
            'm' => 1024L * 1024L,
            'g' => 1024L * 1024L * 1024L,
            _ => 1L,
        };
        var digits = unit is 'k' or 'm' or 'g' ? text[..^1] : text;
        if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value <= 0)
        {
            throw new UploadException("split_failed", "分卷大小格式无效：" + volumeSize);
        }

        return checked(value * multiplier);
    }

    public static async Task<SplitArchiveResult> SplitAsync(
        string sourcePath,
        string outputDir,
        string archiveBaseName,
        string volumeSize = DefaultVolumeSize,
        string? sevenZipPath = null,
        LogService? log = null,
        Action<long>? onProgress = null,
        CancellationToken ct = default)
    {
        var fullSource = Path.GetFullPath(sourcePath);
        if (!File.Exists(fullSource))
        {
            throw new UploadException("io", "找不到要分卷的附件源文件：" + fullSource);
        }

        var sourceName = Path.GetFileName(fullSource);
        var sourceDir = Path.GetDirectoryName(fullSource)!;
        if (archiveBaseName.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0 || archiveBaseName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new UploadException("invalid_args", "分卷附件名称包含不允许的字符：" + archiveBaseName);
        }

        var maxVolumeBytes = ParseVolumeBytes(volumeSize);
        var sevenZip = ResolveSevenZip(sevenZipPath);
        Directory.CreateDirectory(outputDir);
        foreach (var old in Directory.GetFiles(outputDir, archiveBaseName + ".7z*"))
        {
            File.Delete(old);
        }

        var archiveBasePath = Path.Combine(outputDir, archiveBaseName + ".7z");
        var sourceSize = new FileInfo(fullSource).Length;
        var psi = new ProcessStartInfo
        {
            FileName = sevenZip,
            WorkingDirectory = sourceDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in new[]
                 {
                     "a", "-t7z", "-mx=0", "-mmt=on", "-y", "-v" + volumeSize, "-bso0", "-bsp0", archiveBasePath, sourceName,
                 })
        {
            psi.ArgumentList.Add(arg);
        }

        log?.Info($"正在为超大附件 {archiveBaseName}（{TaskManager.FormatBytes(sourceSize)}）创建仅存储 7z 分卷，每卷 {volumeSize}…");
        using var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start())
            {
                throw new UploadException("split_failed", "无法启动 7-Zip 进程。");
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            throw new UploadException("split_failed", "无法启动 7-Zip：" + ex.Message);
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        using var registration = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // 进程可能刚好退出
            }
        });

        // 7-Zip 控制台不输出稳定的字节进度；轮询输出目录里各分卷的当前大小得到实际已写字节。
        var pollTask = Task.Run(async () =>
        {
            while (!process.HasExited)
            {
                try
                {
                    onProgress?.Invoke(Math.Min(sourceSize, SumVolumeBytes(outputDir, archiveBaseName + ".7z.")));
                }
                catch
                {
                    // 进度回调失败不影响分卷本身
                }

                await Task.Delay(400).ConfigureAwait(false);
            }
        });
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        await pollTask.ConfigureAwait(false);
        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
            throw new UploadException("split_failed", $"7-Zip 创建仅存储分卷失败（退出码 {process.ExitCode}）。可能是临时目录空间不足、文件被占用或路径过长。", Tail(detail.Trim(), 1200));
        }

        var prefix = archiveBaseName + ".7z.";
        var volumes = Directory.GetFiles(outputDir, prefix + "*")
            .Where(p => IsVolumeSuffix(Path.GetFileName(p)[prefix.Length..]))
            .OrderBy(p => int.Parse(Path.GetFileName(p)[prefix.Length..], CultureInfo.InvariantCulture))
            .ToList();
        if (volumes.Count == 0)
        {
            throw new UploadException("split_failed", "7-Zip 没有生成任何分卷文件，无法上传。");
        }

        var result = new SplitArchiveResult { ArchiveBasePath = archiveBasePath, VolumeSizeSpec = volumeSize, SourceSize = sourceSize };
        for (var i = 0; i < volumes.Count; i++)
        {
            var expectedIndex = i + 1;
            var name = Path.GetFileName(volumes[i]);
            var suffix = name[prefix.Length..];
            if (!int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index != expectedIndex)
            {
                throw new UploadException("split_failed", $"7-Zip 生成的分卷序号不连续（期望 {expectedIndex:D3}，实际 {suffix}），无法安全上传。");
            }

            var size = new FileInfo(volumes[i]).Length;
            if (size <= 0 || size > maxVolumeBytes)
            {
                throw new UploadException("split_failed", $"分卷 {name} 大小为 {size} 字节，超出设定的每卷上限 {maxVolumeBytes} 字节。");
            }

            result.Volumes.Add(new SplitVolumeFile { FilePath = volumes[i], AssetName = name, Size = size });
        }

        onProgress?.Invoke(sourceSize);
        log?.Info($"已生成 {result.Volumes.Count} 个仅存储 7z 分卷（{string.Join("、", result.Volumes.Select(v => v.AssetName))}），合计 {TaskManager.FormatBytes(result.Volumes.Sum(v => v.Size))}。");
        return result;
    }

    public static bool IsVolumeSuffix(string suffix)
    {
        return suffix.Length >= 3 && suffix.All(char.IsAsciiDigit);
    }

    private static long SumVolumeBytes(string dir, string prefix)
    {
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, prefix + "*"))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (IOException)
                {
                }
            }
        }
        catch (IOException)
        {
        }

        return total;
    }

    private static string Tail(string text, int max)
    {
        return text.Length <= max ? text : text[^max..];
    }
}
