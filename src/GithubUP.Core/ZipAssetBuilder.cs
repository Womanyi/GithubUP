using System.IO.Compression;

namespace GithubUP.Core;

/// <summary>把 Release 模式选择的一个文件夹打成单个 .zip：zip 内保留文件夹名作为顶层目录。</summary>
public static class ZipAssetBuilder
{
    public static async Task<long> BuildAsync(PlanAsset asset, string outputPath, Action<long>? onBytesRead, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        long written = 0;
        try
        {
            await using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: System.Text.Encoding.UTF8);
            foreach (var emptyDir in asset.EmptyDirs)
            {
                ct.ThrowIfCancellationRequested();
                var name = emptyDir.Replace('\\', '/').TrimEnd('/') + "/";
                zip.CreateEntry(name);
            }

            var buffer = new byte[81920];
            foreach (var file in asset.Files)
            {
                ct.ThrowIfCancellationRequested();
                var entryName = file.RelativePath.Replace('\\', '/');
                var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                await using var es = entry.Open();
                await using var source = new FileStream(file.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                int read;
                while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
                {
                    await es.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    written += read;
                    onBytesRead?.Invoke(written);
                }
            }
        }
        catch
        {
            try
            {
                if (File.Exists(outputPath))
                {
                    File.Delete(outputPath);
                }
            }
            catch
            {
            }

            throw;
        }

        return new FileInfo(outputPath).Length;
    }
}
