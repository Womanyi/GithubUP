using System.Diagnostics;
using System.Text;

namespace GithubUP.Tests;

internal static class Program
{
    public static string TempRoot { get; private set; } = string.Empty;
    public static string TestGit { get; private set; } = string.Empty;

    public static async Task<int> Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        TempRoot = Path.Combine(AppContext.BaseDirectory, "test-root");
        DeleteDirHard(TempRoot);

        Directory.CreateDirectory(TempRoot);
        Environment.SetEnvironmentVariable("GITHUBUP_DATA_DIR", Path.Combine(TempRoot, "default-data"));

        // 优先使用工作区工具链里的独立 Git（带 git-lfs），不回退到已安装的 GithubUP 应用目录。
        TestGit = @"D:\我的资料\deepseekWork\运行库和sdk\Git\cmd\git.exe";
        if (!File.Exists(TestGit))
        {
            TestGit = Environment.GetEnvironmentVariable("GITHUBUP_GIT_PATH") ?? "git";
        }

        if (!File.Exists(TestGit))
        {
            TestGit = "git";
        }

        Environment.SetEnvironmentVariable("GITHUBUP_GIT_PATH", TestGit);
        var testSevenZip = @"D:\我的资料\deepseekWork\运行库和sdk\7zip-full\7z.exe";
        if (File.Exists(testSevenZip))
        {
            Environment.SetEnvironmentVariable("GITHUBUP_7Z_PATH", testSevenZip);
        }

        Console.WriteLine($"临时测试目录：{TempRoot}");
        Console.WriteLine($"测试用 git：{TestGit}");
        var tests = new List<(string Name, Func<Task> Run)>();
        UnitTests.Register((name, run) => tests.Add((name, run)));
        IntegrationTests.Register((name, run) => tests.Add((name, run)));
        RepositoryTests.Register((name, run) => tests.Add((name, run)));
        WorkbenchTests.Register((name, run) => tests.Add((name, run)));

        var passed = 0;
        var failed = 0;
        foreach (var (name, run) in tests)
        {
            try
            {
                await run();
                passed++;
                Console.WriteLine($"  PASS  {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"  FAIL  {name}\n        {ex.Message}\n{Indent(ex.StackTrace)}");
            }
        }

        Console.WriteLine($"\n共 {tests.Count} 项：通过 {passed}，失败 {failed}");
        try
        {
            Environment.SetEnvironmentVariable("GITHUBUP_DATA_DIR", null);
            Environment.SetEnvironmentVariable("GITHUBUP_GIT_PATH", null);
            Environment.SetEnvironmentVariable("GITHUBUP_7Z_PATH", null);
            DeleteDirHard(TempRoot);
            Console.WriteLine("测试临时目录已清理。");
        }
        catch (Exception ex)
        {
            Console.WriteLine("清理测试目录时出现问题：" + ex.Message);
        }

        return failed == 0 ? 0 : 1;
    }

    private static string Indent(string? text) => string.IsNullOrEmpty(text) ? string.Empty : string.Join("\n", text.Split('\n').Take(6).Select(l => "        " + l.Trim()));

    public static async Task<(int ExitCode, string StdOut, string StdErr)> RunGitAsync(string cwd, params string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = TestGit,
            WorkingDirectory = cwd,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        return (p.ExitCode, await stdout, await stderr);
    }

    public static Task<(int ExitCode, string StdOut, string StdErr)> RunSevenZipAsync(string cwd, params string[] args)
    {
        return RunToolAsync(Environment.GetEnvironmentVariable("GITHUBUP_7Z_PATH") ?? @"D:\我的资料\deepseekWork\运行库和sdk\7zip-full\7z.exe", cwd, args);
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunToolAsync(string fileName, string cwd, string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = cwd,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        return (p.ExitCode, await stdout, await stderr);
    }

    public static void WriteUtf8(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false));
    }

    /// <summary>删除测试目录：先清掉 git 对象文件可能带的只读属性与隐藏属性。</summary>
    public static void DeleteDirHard(string dir)
    {
        if (!Directory.Exists(dir))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            try
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
            catch
            {
            }
        }

        Directory.Delete(dir, true);
    }
}
