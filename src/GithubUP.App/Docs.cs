using System.Diagnostics;
using GithubUP.Core;

namespace GithubUP.App;

/// <summary>随程序发布的协议、许可证、更新日志与第三方声明；开发时也能从源码目录找到。</summary>
public static class Docs
{
    public static string? Dir
    {
        get
        {
            var candidates = new List<string>();
            var baseDocs = Path.Combine(AppPaths.BaseDir, "docs");
            candidates.Add(baseDocs);
            var dir = new DirectoryInfo(AppPaths.BaseDir);
            for (var i = 0; i < 7 && dir is not null; i++, dir = dir.Parent)
            {
                candidates.Add(Path.Combine(dir.FullName, "docs"));
            }

            return candidates.FirstOrDefault(d => File.Exists(Path.Combine(d, "用户协议.txt")));
        }
    }

    public static string ReadUserAgreement() => ReadFile("用户协议.txt", "用户协议");
    public static string ReadDisclaimer() => ReadFile("免责声明.txt", "免责声明");
    public static string ReadLicense() => ReadFile("LICENSE.txt", "GPL-3.0 许可证");
    public static string ReadThirdParty() => ReadFile("第三方声明.txt", "第三方声明");
    public static string ReadChangelog() => ReadFile("CHANGELOG.md", "更新日志");
    public static string ReadReadme() => ReadFile("README.txt", "使用说明");

    private static string ReadFile(string name, string title)
    {
        var dir = Dir;
        if (dir is not null)
        {
            var path = Path.Combine(dir, name);
            if (File.Exists(path))
            {
                return File.ReadAllText(path);
            }
        }

        return $"{title} 文件 ({name}) 没有找到。请重新安装 GithubUP，或查看安装目录下的 docs 文件夹。";
    }

    public static void OpenText(string title)
    {
        var dir = Dir;
        if (dir is null)
        {
            return;
        }

        var path = Path.Combine(dir, title);
        if (File.Exists(path))
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
    }
}
