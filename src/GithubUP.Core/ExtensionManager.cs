using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GithubUP.Core;

public sealed class DshLocation
{
    public string HomeDir { get; init; } = string.Empty;
    public string ProfileName { get; init; } = string.Empty;
    public string ProfileDir { get; init; } = string.Empty;
    public string ProfileManifest { get; init; } = string.Empty;
    public string? ExePath { get; init; }
    public string? CliPath { get; init; }
    public bool ExeFound { get; init; }
    public bool ManifestExists => File.Exists(ProfileManifest);
    public bool Found => ExeFound && ManifestExists;

    public string? Problem
    {
        get
        {
            if (!ExeFound)
            {
                return "没有找到 DeepSeek Harness 桌面程序（需要 0.4.0-rc.1 或兼容的桌面版）。请先安装并启动过一次 DeepSeek Harness。";
            }

            if (!ManifestExists)
            {
                return $"没有找到当前 DSH 配置（{ProfileManifest}）。请先启动一次 DeepSeek Harness 再试。";
            }

            return null;
        }
    }
}

/// <summary>只寻找当前用户的 DeepSeek Harness 配置，不扫描其他用户，也不修改 DSH 安装目录。</summary>
public static class DshLocator
{
    public static DshLocation Locate()
    {
        var homeEnv = Environment.GetEnvironmentVariable("GITHUBUP_DSH_HOME");
        if (string.IsNullOrWhiteSpace(homeEnv))
        {
            homeEnv = Environment.GetEnvironmentVariable("DSH_HOME");
        }

        var home = !string.IsNullOrWhiteSpace(homeEnv) ? Path.GetFullPath(homeEnv) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh");
        var profileEnv = Environment.GetEnvironmentVariable("GITHUBUP_DSH_PROFILE");
        if (string.IsNullOrWhiteSpace(profileEnv))
        {
            profileEnv = Environment.GetEnvironmentVariable("DSH_PROFILE");
        }

        var profile = !string.IsNullOrWhiteSpace(profileEnv) ? profileEnv.Trim() : "desktop";
        var profileDir = Path.Combine(home, "profiles", profile);
        var manifest = Path.Combine(profileDir, "package.json");

        var exe = Environment.GetEnvironmentVariable("GITHUBUP_DSH_EXE");
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
        {
            exe = Environment.GetEnvironmentVariable("DSH_NODE_EXECUTABLE");
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            {
                exe = DiscoverExe();
            }
        }

        string? cli = null;
        var exeFound = false;
        if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
        {
            var dir = Path.GetDirectoryName(exe)!;
            var asar = Path.Combine(dir, "resources", "app.asar");
            if (File.Exists(asar))
            {
                exeFound = true;
                // cli.js 位于 app.asar 内，Electron 的 Node 模式可以直接执行；普通 .NET IO 看不到 asar 内部文件。
                cli = Path.Combine(asar, "dsh", "node_modules", "@deepseek-ai", "dsh-desktop-host", "lib", "cli.js");
            }
        }

        return new DshLocation
        {
            HomeDir = home,
            ProfileName = profile,
            ProfileDir = profileDir,
            ProfileManifest = manifest,
            ExePath = string.IsNullOrWhiteSpace(exe) ? null : exe,
            CliPath = cli,
            ExeFound = exeFound,
        };
    }

    private static string? DiscoverExe()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("DeepSeek Harness"))
            {
                try
                {
                    var path = p.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(path) && File.Exists(path) && path.Contains("DeepSeek Harness", StringComparison.OrdinalIgnoreCase))
                    {
                        return path;
                    }
                }
                catch
                {
                }
                finally
                {
                    p.Dispose();
                }
            }
        }
        catch
        {
        }

        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            foreach (var sub in new[] { @"Software\Microsoft\Windows\CurrentVersion\Uninstall", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
            {
                try
                {
                    using var root = hive.OpenSubKey(sub);
                    if (root is null)
                    {
                        continue;
                    }

                    foreach (var name in root.GetSubKeyNames())
                    {
                        try
                        {
                            using var key = root.OpenSubKey(name);
                            var display = key?.GetValue("DisplayName") as string;
                            if (string.IsNullOrEmpty(display) || !display.Contains("DeepSeek Harness", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            var icon = key?.GetValue("DisplayIcon") as string;
                            var candidate = CleanIconPath(icon);
                            if (candidate is not null && File.Exists(candidate) && candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            {
                                return candidate;
                            }

                            var location = key?.GetValue("InstallLocation") as string;
                            if (!string.IsNullOrWhiteSpace(location))
                            {
                                var inDir = Path.Combine(location.Trim().Trim('"'), "DeepSeek Harness.exe");
                                if (File.Exists(inDir))
                                {
                                    return inDir;
                                }
                            }
                        }
                        catch
                        {
                        }
                    }
                }
                catch
                {
                }
            }
        }

        var common = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "DeepSeek", "DeepSeek Harness.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeepSeek", "DeepSeek Harness.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "DeepSeek", "DeepSeek Harness.exe"),
        };
        return common.FirstOrDefault(File.Exists);
    }

    private static string? CleanIconPath(string? icon)
    {
        if (string.IsNullOrWhiteSpace(icon))
        {
            return null;
        }

        var s = icon.Trim();
        if (s.StartsWith('"'))
        {
            var end = s.IndexOf('"', 1);
            if (end > 1)
            {
                return s[1..end];
            }
        }

        var comma = s.LastIndexOf(',');
        if (comma > 0 && int.TryParse(s[(comma + 1)..].Trim(), out _))
        {
            s = s[..comma];
        }

        return s.Trim().Trim('"');
    }
}

public sealed class ExtensionConfig
{
    public string ExePath { get; set; } = string.Empty;
    public int Port { get; set; }
    public string Secret { get; set; } = string.Empty;
    public string ExtensionVersion { get; set; } = string.Empty;
    public string EnabledAt { get; set; } = string.Empty;
}

public sealed class ExtensionStatus
{
    public bool DshFound { get; set; }
    public bool Enabled { get; set; }
    public bool Paired { get; set; }
    public int? Port { get; set; }
    public string? DshExe { get; set; }
    public string? ProfileDir { get; set; }
    public string? EnabledVersion { get; set; }
    public string PackagedVersion { get; set; } = AppPaths.Version;
    public string? Notice { get; set; }
    public string Detail { get; set; } = string.Empty;
}

/// <summary>
/// 「连接」页背后的扩展登记：调用 DSH 桌面版自带的 CLI 安装本地插件目录，再按 DSH 组合包规则写入启用列表。
/// 扩展自己的配置（exe、端口、口令）写在 %AppData%\GithubUP\extension.json，不改写 DSH 的 cordis.patch.yml。
/// </summary>
public sealed class ExtensionManager
{
    private static readonly Regex Ansi = new(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.Compiled);
    private readonly LogService _log;

    public ExtensionManager(LogService log)
    {
        _log = log;
    }

    public int? CurrentPort { get; set; }
    public string? CurrentSecret { get; set; }

    public string ExtensionSourceDir
    {
        get
        {
            var overridden = Environment.GetEnvironmentVariable("GITHUBUP_EXTENSION_DIR");
            return string.IsNullOrWhiteSpace(overridden) ? AppPaths.BundledExtensionDir : Path.GetFullPath(overridden);
        }
    }

    public string EnsureSecret()
    {
        AppPaths.EnsureDataDirs();
        try
        {
            if (File.Exists(AppPaths.SecretFile))
            {
                var existing = File.ReadAllText(AppPaths.SecretFile).Trim();
                if (existing.Length >= 32)
                {
                    return existing;
                }
            }
        }
        catch (IOException)
        {
        }

        return RegenerateSecret();
    }

    public string RegenerateSecret()
    {
        AppPaths.EnsureDataDirs();
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        JsonStore.AtomicWriteAllText(AppPaths.SecretFile, secret);
        return secret;
    }

    public ExtensionConfig? ReadConfig()
    {
        try
        {
            if (!File.Exists(AppPaths.ExtensionConfigFile))
            {
                return null;
            }

            return JsonSerializer.Deserialize<ExtensionConfig>(File.ReadAllText(AppPaths.ExtensionConfigFile, Encoding.UTF8), JsonStore.Options);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return null;
        }
    }

    public string PackagedVersion()
    {
        try
        {
            var pkg = Path.Combine(ExtensionSourceDir, "package.json");
            if (File.Exists(pkg))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(pkg, Encoding.UTF8));
                if (doc.RootElement.TryGetProperty("version", out var v) && v.GetString() is { Length: > 0 } version)
                {
                    return version;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
        }

        return AppPaths.Version;
    }

    public ExtensionStatus GetStatus()
    {
        var loc = DshLocator.Locate();
        var status = new ExtensionStatus
        {
            DshFound = loc.Found,
            DshExe = loc.ExePath,
            ProfileDir = loc.ProfileDir,
            PackagedVersion = PackagedVersion(),
        };
        var manifest = ReadManifest(loc.ProfileManifest);
        if (manifest is not null)
        {
            var inBundles = manifest.Value.Bundles.Contains(AppPaths.ExtensionPackageName, StringComparer.Ordinal);
            var filesExist = File.Exists(Path.Combine(loc.ProfileDir, "node_modules", "@local", "dsh-github-up", "package.json"));
            status.Enabled = inBundles && filesExist;
            var config = ReadConfig();
            if (config is not null)
            {
                status.EnabledVersion = config.ExtensionVersion;
                var secret = CurrentSecret ?? TryReadSecret();
                status.Port = config.Port;
                status.Paired = !string.IsNullOrEmpty(config.Secret)
                                && !string.IsNullOrEmpty(secret)
                                && string.Equals(config.Secret, secret, StringComparison.Ordinal)
                                && (CurrentPort is null || config.Port == CurrentPort.Value);
            }

            if (inBundles && !filesExist)
            {
                status.Notice = "扩展登记存在但文件缺失，请在连接页重新启用。";
            }
            else if (status.Enabled && config is null)
            {
                status.Notice = "扩展已登记但尚未配对，请在连接页重新启用。";
            }
            else if (status.Enabled && !status.Paired)
            {
                status.Notice = "配对口令、端口或程序路径已变更，请重新启用扩展。";
            }
            else if (status.Enabled && !string.Equals(status.EnabledVersion, status.PackagedVersion, StringComparison.Ordinal))
            {
                status.Notice = "扩展文件已更新，需要的话可重新启用。";
            }
        }

        status.Detail = status.Enabled
            ? (status.Paired ? $"已启用并配对（{AppPaths.ExtensionPackageName} v{status.EnabledVersion}）" : "扩展已登记，但配对无效")
            : "扩展未启用";
        return status;
    }

    public async Task<ExtensionStatus> EnableAsync(CancellationToken ct = default)
    {
        var source = ExtensionSourceDir;
        if (!File.Exists(Path.Combine(source, "package.json")))
        {
            throw new UploadException("extension_missing", "找不到扩展文件目录：" + source + "。请重新安装 GithubUP 以恢复扩展文件夹。");
        }

        if (CurrentPort is null || string.IsNullOrEmpty(CurrentSecret))
        {
            throw new UploadException("server_not_ready", "本机回环服务尚未启动，稍后再试。");
        }

        var loc = DshLocator.Locate();
        if (!loc.Found || loc.ExePath is null || loc.CliPath is null)
        {
            throw new UploadException("dsh_missing", loc.Problem ?? "没有找到 DeepSeek Harness。");
        }

        var hadConfig = File.Exists(AppPaths.ExtensionConfigFile);
        var oldConfig = hadConfig ? File.ReadAllText(AppPaths.ExtensionConfigFile, Encoding.UTF8) : null;
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            exePath = Path.Combine(AppPaths.BaseDir, "GithubUP.exe");
        }

        var config = new ExtensionConfig
        {
            ExePath = exePath,
            Port = CurrentPort.Value,
            Secret = CurrentSecret,
            ExtensionVersion = PackagedVersion(),
            EnabledAt = DateTimeOffset.Now.ToString("O"),
        };
        JsonStore.Save(AppPaths.ExtensionConfigFile, config);
        _log.Info($"正在把扩展 {source} 登记到 DSH 配置 {loc.ProfileDir} …");

        try
        {
            var (code, output) = await RunDesktopCliAsync(loc, new[] { "add", source }, ct).ConfigureAwait(false);
            if (code != 0)
            {
                throw new UploadException("dsh_register_failed", $"DeepSeek Harness 插件管理器没有成功安装扩展（退出码 {code}）。", Tail(output));
            }

            var manifest = ReadManifest(loc.ProfileManifest);
            if (manifest is null || !manifest.Value.Dependencies.Contains(AppPaths.ExtensionPackageName, StringComparer.Ordinal))
            {
                throw new UploadException("dsh_register_failed", "DSH 插件管理器没有把扩展写入当前配置的依赖列表，登记未完成。", Tail(output));
            }

            if (!EditBundles(loc.ProfileManifest, add: true))
            {
                throw new UploadException("dsh_register_failed", "无法把扩展写入 DSH 的启用列表：" + loc.ProfileManifest);
            }

            _log.Info("扩展 Dsh-GitHub-UP 已登记并启用。请新开一个 DSH 会话后使用工具 github_up。");
            return GetStatus();
        }
        catch
        {
            try
            {
                if (oldConfig is not null)
                {
                    JsonStore.AtomicWriteAllText(AppPaths.ExtensionConfigFile, oldConfig);
                }
                else if (File.Exists(AppPaths.ExtensionConfigFile))
                {
                    File.Delete(AppPaths.ExtensionConfigFile);
                }
            }
            catch
            {
            }

            throw;
        }
    }

    public async Task<ExtensionStatus> DisableAsync(CancellationToken ct = default)
    {
        var loc = DshLocator.Locate();
        if (loc.ManifestExists)
        {
            var before = ReadManifest(loc.ProfileManifest);
            var hadDependency = before is not null && before.Value.Dependencies.Contains(AppPaths.ExtensionPackageName, StringComparer.Ordinal);
            EditBundles(loc.ProfileManifest, add: false);
            if (loc.Found && hadDependency)
            {
                var (code, output) = await RunDesktopCliAsync(loc, new[] { "remove", AppPaths.ExtensionPackageName }, ct).ConfigureAwait(false);
                if (code != 0)
                {
                    _log.Warn($"DSH 插件管理器移除扩展包时返回退出码 {code}；登记已从启用列表移除。输出：{Tail(output)}");
                }
            }

            RemoveResidualLink(loc);
        }

        DeleteConfig();
        _log.Info("已停用扩展 Dsh-GitHub-UP（只去掉这一项登记，不删除扩展文件夹与 GithubUP）。");
        return GetStatus();
    }

    /// <summary>卸载时调用：去掉这一条登记，不动其他插件；即使 pnpm 清理失败，启用列表中的登记也会被去掉。</summary>
    public async Task<bool> CleanupForUninstallAsync(CancellationToken ct = default)
    {
        var loc = DshLocator.Locate();
        try
        {
            if (loc.ManifestExists)
            {
                var manifest = ReadManifest(loc.ProfileManifest);
                var hadBundle = manifest is not null && manifest.Value.Bundles.Contains(AppPaths.ExtensionPackageName, StringComparer.Ordinal);
                var hadDependency = manifest is not null && manifest.Value.Dependencies.Contains(AppPaths.ExtensionPackageName, StringComparer.Ordinal);
                if (hadBundle || hadDependency)
                {
                    EditBundles(loc.ProfileManifest, add: false);
                    if (loc.Found)
                    {
                        var (code, output) = await RunDesktopCliAsync(loc, new[] { "remove", AppPaths.ExtensionPackageName }, ct).ConfigureAwait(false);
                        if (code != 0)
                        {
                            _log.Warn($"卸载清理：DSH 插件管理器返回退出码 {code}。输出：{Tail(output)}");
                        }
                    }

                    RemoveResidualLink(loc);
                    _log.Info("卸载清理：已去掉 Dsh-GitHub-UP 的登记。");
                }
            }

            DeleteConfig();
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("卸载清理扩展登记失败：" + ex.Message);
            return false;
        }
    }

    private void DeleteConfig()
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
    }

    /// <summary>
    /// pnpm 移除 link: 依赖后有时会在 profile 的 node_modules 里留下符号链接；只清理指向本扩展的这一条，
    /// 并且只删除链接本身（或确认包名属于我们的普通目录），绝不动其他插件与链接目标。
    /// </summary>
    private void RemoveResidualLink(DshLocation loc)
    {
        try
        {
            var link = Path.Combine(loc.ProfileDir, "node_modules", "@local", "dsh-github-up");
            var info = new DirectoryInfo(link);
            if (info.Exists)
            {
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    Directory.Delete(link, recursive: false);
                }
                else
                {
                    var pkg = Path.Combine(link, "package.json");
                    if (File.Exists(pkg) && File.ReadAllText(pkg, Encoding.UTF8).Contains("\"@local/dsh-github-up\"", StringComparison.Ordinal))
                    {
                        Directory.Delete(link, recursive: true);
                    }
                }
            }

            var localDir = Path.Combine(loc.ProfileDir, "node_modules", "@local");
            if (Directory.Exists(localDir) && !Directory.EnumerateFileSystemEntries(localDir).Any())
            {
                Directory.Delete(localDir, recursive: false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn("清理扩展在 node_modules 中的残留链接失败：" + ex.Message);
        }
    }

    private static string? TryReadSecret()
    {
        try
        {
            return File.Exists(AppPaths.SecretFile) ? File.ReadAllText(AppPaths.SecretFile).Trim() : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static (List<string> Dependencies, List<string> Bundles)? ReadManifest(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            var deps = new List<string>();
            var bundles = new List<string>();
            if (doc.RootElement.TryGetProperty("dependencies", out var d) && d.ValueKind == JsonValueKind.Object)
            {
                deps.AddRange(d.EnumerateObject().Select(p => p.Name));
            }

            if (doc.RootElement.TryGetProperty("dsh", out var dsh) && dsh.ValueKind == JsonValueKind.Object
                && dsh.TryGetProperty("profile", out var profile) && profile.ValueKind == JsonValueKind.Object
                && profile.TryGetProperty("bundles", out var b) && b.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in b.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { } s)
                    {
                        bundles.Add(s);
                    }
                }
            }

            return (deps, bundles);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return null;
        }
    }

    private bool EditBundles(string manifestPath, bool add)
    {
        lock (typeof(ExtensionManager))
        {
            try
            {
                if (!File.Exists(manifestPath))
                {
                    return false;
                }

                var text = File.ReadAllText(manifestPath, Encoding.UTF8);
                var root = JsonNode.Parse(text, null, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject;
                if (root is null)
                {
                    return false;
                }

                if (root["dsh"] is not JsonObject dsh)
                {
                    if (!add)
                    {
                        return true;
                    }

                    dsh = new JsonObject();
                    root["dsh"] = dsh;
                }

                if (dsh["profile"] is not JsonObject profile)
                {
                    if (!add)
                    {
                        return true;
                    }

                    profile = new JsonObject();
                    dsh["profile"] = profile;
                }

                if (profile["bundles"] is not JsonArray bundles)
                {
                    if (!add)
                    {
                        return true;
                    }

                    bundles = new JsonArray();
                    profile["bundles"] = bundles;
                }

                var changed = false;
                if (add)
                {
                    if (!bundles.Any(n => n is JsonValue v && v.TryGetValue<string>(out var s) && s == AppPaths.ExtensionPackageName))
                    {
                        bundles.Add(JsonValue.Create(AppPaths.ExtensionPackageName));
                        changed = true;
                    }
                }
                else
                {
                    for (var i = bundles.Count - 1; i >= 0; i--)
                    {
                        if (bundles[i] is JsonValue v && v.TryGetValue<string>(out var s) && s == AppPaths.ExtensionPackageName)
                        {
                            bundles.RemoveAt(i);
                            changed = true;
                        }
                    }
                }

                if (!changed)
                {
                    return true;
                }

                var json = root.ToJsonString(new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                });
                JsonStore.AtomicWriteAllText(manifestPath, json + Environment.NewLine);
                return true;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                _log.Error("修改 DSH 配置失败：" + ex.Message);
                return false;
            }
        }
    }

    private async Task<(int ExitCode, string Output)> RunDesktopCliAsync(DshLocation loc, IReadOnlyList<string> argAfterProfile, CancellationToken ct)
    {
        if (loc.ExePath is null || loc.CliPath is null)
        {
            return (127, "找不到 DeepSeek Harness 桌面程序或插件管理入口。");
        }

        var psi = new ProcessStartInfo
        {
            FileName = loc.ExePath,
            WorkingDirectory = Directory.Exists(loc.ProfileDir) ? loc.ProfileDir : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        psi.ArgumentList.Add(loc.CliPath);
        psi.ArgumentList.Add("plugin");
        psi.ArgumentList.Add("--profile");
        psi.ArgumentList.Add(loc.ProfileName);
        foreach (var a in argAfterProfile)
        {
            psi.ArgumentList.Add(a);
        }

        psi.Environment["ELECTRON_RUN_AS_NODE"] = "1";
        using var process = new Process { StartInfo = psi };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(240));
        try
        {
            if (!process.Start())
            {
                return (127, "无法启动 DeepSeek Harness 的插件管理命令。");
            }

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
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
                }

                if (ct.IsCancellationRequested)
                {
                    throw;
                }

                return (-1, "DSH 插件管理器命令执行超时（240 秒），输出：" + Tail(Ansi.Replace(await stdout.ConfigureAwait(false) + "\n" + await stderr.ConfigureAwait(false), string.Empty)));
            }

            var output = Ansi.Replace(await stdout.ConfigureAwait(false) + "\n" + await stderr.ConfigureAwait(false), string.Empty);
            _log.Info("DSH 插件管理器输出（尾部）：" + Tail(output));
            return (process.ExitCode, output);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return (127, "无法启动 DeepSeek Harness：" + ex.Message);
        }
    }

    private string Tail(string output)
    {
        var safe = _log.Redactor.Redact(output).Trim();
        return safe.Length <= 1800 ? safe : safe[^1800..];
    }
}
