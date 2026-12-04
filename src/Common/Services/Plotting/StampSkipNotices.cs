using System;
using System.Collections.Generic;
using System.Linq;

namespace ZwcadBatchPlot;

/// <summary>
/// 汇总盖章阶段「未盖章」的原因，供出图完成提示框显示。
/// 原先这些原因只写 PluginLog（受「生成打印日志」开关控制），用户默认看不到。
/// 只做记录，不改变盖章判定逻辑。
/// </summary>
internal static class StampSkipNotices
{
    private const int MaxShown = 8;
    private static readonly object Sync = new();
    private static readonly List<string> Items = new();

    /// <summary>开始一批出图前清空上一次的记录。</summary>
    public static void Reset()
    {
        lock (Sync)
        {
            Items.Clear();
        }
    }

    /// <summary>记录一张图未盖章的原因（同一张图同一原因只记一次）。</summary>
    public static void Add(PlotJob? job, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return;
        }

        var label = job == null
            ? ""
            : string.Join("_", new[] { job.DrawingNumber, job.Title }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var line = string.IsNullOrWhiteSpace(label) ? reason : $"{label}：{reason}";
        lock (Sync)
        {
            if (!Items.Contains(line))
            {
                Items.Add(line);
            }
        }
    }

    /// <summary>生成完成提示框附加文本；没有记录时返回空串。</summary>
    public static string BuildSummaryText()
    {
        List<string> copy;
        lock (Sync)
        {
            copy = new List<string>(Items);
        }

        if (copy.Count == 0)
        {
            return "";
        }

        var shown = copy.Take(MaxShown).Select(x => "· " + x).ToList();
        if (copy.Count > MaxShown)
        {
            shown.Add($"· …共 {copy.Count} 条");
        }

        return "\n\n签章/二维码未盖上的原因：\n" + string.Join("\n", shown);
    }
}
