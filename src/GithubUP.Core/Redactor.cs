using System.Text.RegularExpressions;

namespace GithubUP.Core;

/// <summary>日志与诊断脱敏：令牌、Authorization 头、URL 内嵌凭据、配对口令都打成 ***。</summary>
public sealed class Redactor
{
    private readonly object _sync = new();
    private readonly List<string> _secrets = new();

    private static readonly Regex[] Patterns =
    {
        // GitHub 各类令牌字面量
        new(@"\b(?:gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})\b", RegexOptions.Compiled),
        // Authorization / Proxy-Authorization 头或赋值
        new(@"(?i)\b((?:proxy-)?authorization\s*[:=]\s*)(?:(?:bearer|token|basic)\s+)?[^\s""',;]+", RegexOptions.Compiled),
        // 本机配对口令请求头
        new(@"(?i)\b(x-githubup-secret\s*[:=]\s*)[^\s""',;]+", RegexOptions.Compiled),
        // URL 里的用户名与口令
        new(@"(?i)\b(https?://)[^/\s:@]+(?::[^/\s@]*)?@", RegexOptions.Compiled),
        // 查询串里的令牌
        new(@"(?i)([?&](?:access_token|token|secret|password)=)[^&\s]+", RegexOptions.Compiled),
        // JSON 凭据字段
        new(@"(?i)(""(?:token|secret|access_token|password|authorization)""\s*:\s*"")[^""]*("")", RegexOptions.Compiled),
        // 本程序传给一次性 askpass 的环境变量
        new(@"(?i)\b(GITHUBUP_GIT_TOKEN|GITHUBUP_GIT_USERNAME|GITHUBUP_ASKPASS_TOKEN)\s*=\s*[^\s""']+", RegexOptions.Compiled),
    };

    public void AddSecret(string? secret)
    {
        if (string.IsNullOrEmpty(secret) || secret.Length < 6)
        {
            return;
        }

        lock (_sync)
        {
            if (!_secrets.Contains(secret, StringComparer.Ordinal))
            {
                // 长的先替换，避免短串是长串前缀时留下残片。
                _secrets.Add(secret);
                _secrets.Sort((a, b) => b.Length.CompareTo(a.Length));
            }
        }
    }

    public string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        var result = text;
        foreach (var rx in Patterns)
        {
            result = rx.Replace(result, m =>
            {
                // 带捕获前缀的规则保留前缀；纯令牌字面量整段替换。
                if (m.Groups.Count > 1 && m.Groups[1].Success)
                {
                    var prefix = m.Groups[1].Value;
                    var suffix = m.Groups.Count > 2 && m.Groups[2].Success ? m.Groups[2].Value : string.Empty;
                    return prefix + "***" + suffix;
                }

                return "***";
            });
        }

        string[] snapshot;
        lock (_sync)
        {
            snapshot = _secrets.ToArray();
        }

        foreach (var secret in snapshot)
        {
            result = result.Replace(secret, "***", StringComparison.Ordinal);
        }

        return result;
    }
}
