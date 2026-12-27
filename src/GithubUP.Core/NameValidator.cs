using System.Text.RegularExpressions;

namespace GithubUP.Core;

/// <summary>仓库名、所有者、分支名与 tag 的本地校验，规则对齐 GitHub 与 git check-ref-format。</summary>
public static class NameValidator
{
    private static readonly Regex RepoRegex = new(@"^[A-Za-z0-9._-]{1,100}$", RegexOptions.Compiled);
    private static readonly Regex OwnerRegex = new(@"^[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9])){0,38}$", RegexOptions.Compiled);
    private static readonly Regex EmailRegex = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

    public static string? ValidateRepoName(string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return "请填写仓库名。";
        }

        if (name is "." or "..")
        {
            return "仓库名不能是 . 或 ..。";
        }

        if (name.Length > 100)
        {
            return "仓库名不能超过 100 个字符。";
        }

        return RepoRegex.IsMatch(name) ? null : "仓库名只能包含英文字母、数字、点、下划线和连字符，且不能含空格或中文。";
    }

    public static string? ValidateOwner(string? owner)
    {
        owner = owner?.Trim();
        if (string.IsNullOrEmpty(owner))
        {
            return "请填写仓库所有者（你的 GitHub 登录名或组织名）。";
        }

        if (!OwnerRegex.IsMatch(owner))
        {
            return "所有者只能是字母、数字和连字符，以字母或数字开头结尾，最长 39 个字符。";
        }

        return null;
    }

    public static string? ValidateBranchName(string? branch) => ValidateRef(branch, "分支名");

    public static string? ValidateTagName(string? tag) => ValidateRef(tag, "tag 名");

    public static string? ValidateEmail(string? email)
    {
        email = email?.Trim();
        if (string.IsNullOrEmpty(email))
        {
            return "请填写提交作者邮箱。";
        }

        return EmailRegex.IsMatch(email) ? null : "提交作者邮箱格式不正确。";
    }

    private static string? ValidateRef(string? value, string label)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return $"请填写{label}。";
        }

        if (value.Length > 250)
        {
            return $"{label}过长。";
        }

        if (value == "@" || value.StartsWith('-') || value.StartsWith('/') || value.EndsWith('/') || value.EndsWith('.') || value.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
        {
            return $"{label}格式不正确：不能以 - 开头，也不能以 / 或 . 结尾。";
        }

        if (value.Contains("..") || value.Contains("@{") || value.Contains("//") || value.Contains("\\"))
        {
            return $"{label}格式不正确：不能包含 ..、@{{、// 或反斜杠。";
        }

        foreach (var ch in value)
        {
            if (ch <= 0x20 || ch == 0x7f || "~^:?*[".IndexOf(ch) >= 0)
            {
                return $"{label}格式不正确：不能包含空格、控制字符或 ~ ^ : ? * [。";
            }
        }

        foreach (var part in value.Split('/'))
        {
            if (part.Length == 0 || part.StartsWith('.') || part.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
            {
                return $"{label}格式不正确：每一段都不能为空、不能以 . 开头或以 .lock 结尾。";
            }
        }

        return null;
    }
}
