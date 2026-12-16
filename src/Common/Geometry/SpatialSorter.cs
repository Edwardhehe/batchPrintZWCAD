using System;
using System.Collections.Generic;
using System.Linq;

namespace ZwcadBatchPlot;

/// <summary>主轴决定先排各行还是各列，两个方向分别控制 X 和 Y。</summary>
public readonly struct SpatialOrder
{
    public SpatialOrder(bool horizontalFirst, bool rightToLeft = false, bool bottomToTop = false)
    {
        HorizontalFirst = horizontalFirst;
        RightToLeft = rightToLeft;
        BottomToTop = bottomToTop;
    }

    public bool HorizontalFirst { get; }
    public bool RightToLeft { get; }
    public bool BottomToTop { get; }
    public string Horizontal => RightToLeft ? "右→左" : "左→右";
    public string Vertical => BottomToTop ? "下→上" : "上→下";
    public override string ToString() => HorizontalFirst
        ? $"{Horizontal}、{Vertical}" : $"{Vertical}、{Horizontal}";
}

/// <summary>图框块和通用型批打共用的行列排序。</summary>
public static class SpatialSorter
{
    /// <summary>点选清单优先保留原顺序。追加其他来源的图纸后，整批恢复自动排序。</summary>
    public static List<T>? SortPicked<T>(IReadOnlyList<T> items, Func<T, PlotJob> jobOf)
    {
        if (!items.Any(item => jobOf(item).PickSequence > 0)) return null;
        if (items.All(item => jobOf(item).PickSequence > 0))
            return items.OrderBy(item => jobOf(item).PickSequence).ToList();

        foreach (var item in items) jobOf(item).PickSequence = 0;
        return null;
    }

    public static List<PlotJob> SortByLayout(IReadOnlyList<PlotJob> jobs, bool horizontalFirst)
        => SortByLayout(jobs, new SpatialOrder(horizontalFirst));

    /// <summary>
    /// 按 CAD 布局 TabOrder 分组后做纯位置排序。布局之间不比较坐标，布局内部调用统一的
    /// <see cref="Sort"/> 行列算法；图框块与矩形框批打共同使用，保证多布局顺序也一致。
    /// </summary>
    public static List<PlotJob> SortByLayout(IReadOnlyList<PlotJob> jobs, SpatialOrder order)
    {
        var result = new List<PlotJob>(jobs.Count);
        var layoutGroups = jobs
            .Select((job, index) => new { Job = job, Index = index })
            // CAD 布局名不区分大小写；防止外部 DWG/旧任务中的名称大小写差异把同一布局拆开。
            .GroupBy(item => item.Job.SpaceName ?? "", StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Min(item => item.Job.LayoutTabOrder))
            // 兼容旧任务：没有 TabOrder 时，保持扫描/传入列表中的布局先后。
            .ThenBy(group => group.Min(item => item.Index))
            .ThenBy(group => group.Key, StringComparer.Ordinal);

        foreach (var layoutGroup in layoutGroups)
        {
            result.AddRange(Sort(
                layoutGroup.Select(item => item.Job).ToList(),
                order));
        }

        return result;
    }

    // 图号重排仍使用原有的两种方向。
    public static List<PlotJob> Sort(IReadOnlyList<PlotJob> jobs, bool horizontalFirst)
        => Sort(jobs, new SpatialOrder(horizontalFirst));

    public static List<PlotJob> Sort(IReadOnlyList<PlotJob> jobs, SpatialOrder order)
    {
        if (jobs.Count <= 1)
        {
            return jobs.ToList();
        }

        var remaining = jobs
            .Select((job, index) => new SortItem(job, index))
            .ToList();
        var result = new List<PlotJob>(jobs.Count);

        // 每次从阅读方向最前端选一个锚点，只把与“锚点本身”重叠的图框收入当前行/列。
        // 禁止使用并查集的传递闭包：较高的大图框可能同时碰到上下两行，A~B、B~C 的
        // 传递关系会把本来分开的 A、C 错并为一行，正是混合 A1/A3 图框顺序跳动的根因。
        double LeadingX(PlotJob job) => order.RightToLeft ? -MaxX(job) : MinX(job);
        double LeadingY(PlotJob job) => order.BottomToTop ? MinY(job) : -MaxY(job);
        double X(PlotJob job) => order.RightToLeft ? -CenterX(job) : CenterX(job);
        double Y(PlotJob job) => order.BottomToTop ? CenterY(job) : -CenterY(job);
        var columns = order.HorizontalFirst;
        while (remaining.Count > 0)
        {
            var anchor = remaining
                .OrderBy(i => columns ? LeadingX(i.Job) : LeadingY(i.Job))
                .ThenBy(i => columns ? LeadingY(i.Job) : LeadingX(i.Job))
                .ThenBy(i => i.OriginalIndex)
                .First();
            var band = remaining
                .Where(i => SharesBandWithAnchor(anchor.Job, i.Job, columns))
                .OrderBy(i => columns ? Y(i.Job) : X(i.Job))
                .ThenBy(i => columns ? X(i.Job) : Y(i.Job))
                .ThenBy(i => i.OriginalIndex)
                .ToList();

            result.AddRange(band.Select(item => item.Job));
            var selectedIndices = new HashSet<int>(band.Select(item => item.OriginalIndex));
            remaining.RemoveAll(item => selectedIndices.Contains(item.OriginalIndex));
        }

        return result;
    }

    private static bool SharesBandWithAnchor(PlotJob anchor, PlotJob candidate, bool horizontalFirst)
    {
        if (ReferenceEquals(anchor, candidate))
        {
            return true;
        }

        if (horizontalFirst)
        {
            var overlap = Math.Min(MaxX(anchor), MaxX(candidate)) - Math.Max(MinX(anchor), MinX(candidate));
            var smallerWidth = Math.Min(MaxX(anchor) - MinX(anchor), MaxX(candidate) - MinX(candidate));
            return smallerWidth > 1e-6 && overlap >= smallerWidth * 0.3d;
        }

        var verticalOverlap = Math.Min(MaxY(anchor), MaxY(candidate)) - Math.Max(MinY(anchor), MinY(candidate));
        var smallerHeight = Math.Min(MaxY(anchor) - MinY(anchor), MaxY(candidate) - MinY(candidate));
        return smallerHeight > 1e-6 && verticalOverlap >= smallerHeight * 0.3d;
    }

    private sealed class SortItem
    {
        public SortItem(PlotJob job, int originalIndex)
        {
            Job = job;
            OriginalIndex = originalIndex;
        }

        public PlotJob Job { get; }
        public int OriginalIndex { get; }
    }

    // UCS 任务必须在 UCS 坐标内排序；若退回 WCS 包围盒，旋转后行列会因包围盒重叠而错组。
    private static double MinX(PlotJob job) => job.UsesUserCoordinateSystem ? job.UcsMinX : job.MinX;
    private static double MinY(PlotJob job) => job.UsesUserCoordinateSystem ? job.UcsMinY : job.MinY;
    private static double MaxX(PlotJob job) => job.UsesUserCoordinateSystem ? job.UcsMaxX : job.MaxX;
    private static double MaxY(PlotJob job) => job.UsesUserCoordinateSystem ? job.UcsMaxY : job.MaxY;
    private static double CenterX(PlotJob job) => (MinX(job) + MaxX(job)) / 2d;
    private static double CenterY(PlotJob job) => (MinY(job) + MaxY(job)) / 2d;
}
