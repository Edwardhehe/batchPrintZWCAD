using System;
using System.Text.RegularExpressions;

namespace ZwcadBatchPlot;

/// <summary>
/// 外部参照「绑定（Bind）」后，依赖符号会被改名为「参照名$0$原名」（重名时为 $1$、$2$ …）。
/// 图框库里存的是原名，匹配前去掉最后一个 $n$ 及其前面的参照名前缀。
/// 只用于图框库匹配；不改变 BlockNameRules 中「含 $0$ 的块名不作为文字候选」的语义。
/// </summary>
internal static class BindBlockName
{
    private static readonly Regex BindPrefix = new(@"\$\d+\$", RegexOptions.CultureInvariant);

    /// <summary>名称中是否含绑定前缀分隔符 $n$。</summary>
    public static bool HasBindPrefix(string? name)
    {
        return !string.IsNullOrEmpty(name) && BindPrefix.IsMatch(name);
    }

    /// <summary>去掉绑定前缀，返回原名；没有前缀或去掉后为空时原样返回。</summary>
    public static string StripBindPrefix(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return name ?? "";
        }

        var matches = BindPrefix.Matches(name);
        if (matches.Count == 0)
        {
            return name!;
        }

        var last = matches[matches.Count - 1];
        var stripped = name!.Substring(last.Index + last.Length).Trim();
        return stripped.Length == 0 ? name : stripped;
    }
}
