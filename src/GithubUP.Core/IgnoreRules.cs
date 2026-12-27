using System.Text;
using System.Text.RegularExpressions;

namespace GithubUP.Core;

/// <summary>简化版 gitignore 规则：目录规则（以 / 结尾）、通配 * 与 ?、含 / 的规则锚定到上传根。不支持 ! 取反。</summary>
public sealed class IgnoreMatcher
{
    public static readonly string[] BuiltInRules =
    {
        "bin/",
        "obj/",
        "node_modules/",
        ".vs/",
        "*.user",
        ".githubup-cache/",
        "*.githubup-tmp",
    };

    private sealed record Rule(Regex Regex, bool Anchored, bool DirectoryOnly);
    private readonly List<Rule> _rules = new();

    public IgnoreMatcher(string? extraRules)
    {
        foreach (var line in BuiltInRules.Concat((extraRules ?? string.Empty).Split('\n')))
        {
            Add(line);
        }
    }

    public int RuleCount => _rules.Count;

    private void Add(string rawLine)
    {
        var line = rawLine.Trim().TrimEnd('\r');
        if (line.Length == 0 || line.StartsWith('#') || line.StartsWith('!'))
        {
            return;
        }

        line = line.Replace('\\', '/');
        var dirOnly = line.EndsWith('/');
        if (dirOnly)
        {
            line = line.TrimEnd('/');
        }

        if (line.Length == 0)
        {
            return;
        }

        var anchored = line.StartsWith('/') || line.Contains('/');
        line = line.TrimStart('/');
        var regex = GlobToRegex(line);
        _rules.Add(new Rule(regex, anchored, dirOnly));
    }

    private static Regex GlobToRegex(string glob)
    {
        var sb = new StringBuilder("^");
        for (var i = 0; i < glob.Length; i++)
        {
            var c = glob[i];
            if (c == '*')
            {
                if (i + 1 < glob.Length && glob[i + 1] == '*')
                {
                    i++;
                    if (i + 1 < glob.Length && glob[i + 1] == '/')
                    {
                        i++;
                        sb.Append("(?:.*/)?");
                    }
                    else
                    {
                        sb.Append(".*");
                    }
                }
                else
                {
                    sb.Append("[^/]*");
                }
            }
            else if (c == '?')
            {
                sb.Append("[^/]");
            }
            else
            {
                sb.Append(Regex.Escape(c.ToString()));
            }
        }

        sb.Append('$');
        return new Regex(sb.ToString(), RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public bool IsIgnored(string relativePath, bool isDirectory)
    {
        var path = relativePath.Replace('\\', '/').Trim('/');
        if (path.Length == 0)
        {
            return false;
        }

        var baseName = path.Contains('/') ? path[(path.LastIndexOf('/') + 1)..] : path;
        if (string.Equals(baseName, ".git", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var rule in _rules)
        {
            if (rule.DirectoryOnly && !isDirectory)
            {
                continue;
            }

            var target = rule.Anchored ? path : baseName;
            if (rule.Regex.IsMatch(target))
            {
                return true;
            }
        }

        return false;
    }
}

public static class SensitiveFileDetector
{
    private static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "id_rsa", "id_dsa", "id_ecdsa", "id_ed25519", ".env",
    };

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pem", ".key", ".p12", ".pfx", ".ppk", ".jks", ".keystore",
    };

    /// <summary>返回命中原因；未命中为 null。只看文件名，不读取文件内容。</summary>
    public static string? Detect(string relativePath)
    {
        var name = Path.GetFileName(relativePath.Replace('\\', '/'));
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        if (Names.Contains(name))
        {
            return "疑似私钥或环境密钥文件";
        }

        var ext = Path.GetExtension(name);
        if (!string.IsNullOrEmpty(ext) && Extensions.Contains(ext))
        {
            return "疑似证书或私钥文件（" + ext + "）";
        }

        return null;
    }
}
