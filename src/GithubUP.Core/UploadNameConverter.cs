using System.Text;
using TinyPinyin;

namespace GithubUP.Core;

/// <summary>
/// 上传到 GitHub/Release 的远端文件名转换：保留非中文字符原样，仅把汉字替换为小写无声调的全拼。
/// 例如「发布说明.txt」→「fabushuoming.txt」、「发布包/文档/说明.md」→「fabubao/wendang/shuoming.md」。
/// 只转换远端名称；本地源文件、源文件夹与仓库同步的既有路径不会被修改。
/// </summary>
public static class UploadNameConverter
{
    public static bool ContainsChinese(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        foreach (var ch in text)
        {
            if (PinyinHelper.IsChinese(ch))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>把单段文件名/文件夹名中的汉字转为小写全拼；ASCII 字母大小写、数字、空格、标点与扩展名保持原样。</summary>
    public static string ToPinyinFileName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return name ?? string.Empty;
        }

        if (!ContainsChinese(name))
        {
            return name;
        }

        var builder = new StringBuilder(name.Length * 2);
        foreach (var ch in name)
        {
            if (PinyinHelper.IsChinese(ch))
            {
                var pinyin = PinyinHelper.GetPinyin(ch);
                if (!string.IsNullOrEmpty(pinyin))
                {
                    builder.Append(pinyin.ToLowerInvariant());
                    continue;
                }
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }

    /// <summary>对以 / 分隔的相对路径逐段转换。</summary>
    public static string ToPinyinPath(string? relativePath)
    {
        if (string.IsNullOrEmpty(relativePath))
        {
            return relativePath ?? string.Empty;
        }

        return string.Join("/", relativePath.Replace('\\', '/').Split('/').Select(ToPinyinFileName));
    }
}
