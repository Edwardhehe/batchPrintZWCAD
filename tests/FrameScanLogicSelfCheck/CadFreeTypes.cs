using System;
using System.Collections.Generic;

namespace ZwcadBatchPlot;

/// <summary>
/// 无 CAD 宿主自检用的最小类型桩。字段与生产 Models.cs 中扫描逻辑实际读取的成员对齐，
/// 避免把 PlotStyleManager 等 CAD 依赖一并拉进 Linux 编译。
/// </summary>
public sealed class LocalRectangle
{
    public double MinX { get; set; }
    public double MinY { get; set; }
    public double MaxX { get; set; }
    public double MaxY { get; set; }
    public double ActualWidth { get; set; }
    public double ActualHeight { get; set; }
    public double[]? CornerPoints { get; set; }

    /// <summary>由任意两点构造轴对齐矩形。</summary>
    public static LocalRectangle FromPoints(double x1, double y1, double x2, double y2)
    {
        return new LocalRectangle
        {
            MinX = Math.Min(x1, x2),
            MinY = Math.Min(y1, y2),
            MaxX = Math.Max(x1, x2),
            MaxY = Math.Max(y1, y2)
        };
    }

    /// <summary>点是否落在矩形内（含容差）。</summary>
    public bool Contains(double x, double y, double tolerance = 1e-6)
    {
        return x >= MinX - tolerance
            && x <= MaxX + tolerance
            && y >= MinY - tolerance
            && y <= MaxY + tolerance;
    }

    /// <summary>区域是否有实际面积。</summary>
    public bool HasArea(double tolerance = 1e-6)
    {
        return Math.Abs(MaxX - MinX) > tolerance
            && Math.Abs(MaxY - MinY) > tolerance;
    }
}

/// <summary>纸张识别结果桩，供 PaperSizeDetector 编译。</summary>
public sealed class PaperDetection
{
    public string PaperName { get; set; } = "未知";
    public string ScaleText { get; set; } = "未知";
    public double ScaleValue { get; set; }
    public bool IsLong { get; set; }
    public double PaperWidthMm { get; set; }
    public double PaperHeightMm { get; set; }
    public string Note { get; set; } = "";
    public bool RequiresCustomPaper { get; set; }
}

/// <summary>图框库定义桩，供右下角模式聚类编译。</summary>
public sealed class TitleBlockDefinition
{
    public const string DynamicRightBottomCoordinateMode = "FrameRightBottomDynamic";
    public string BlockName { get; set; } = "";
    public string CoordinateMode { get; set; } = "Local";
    public LocalRectangle PrintRegion { get; set; } = new();
    public string PaperName { get; set; } = "";
    public double PaperWidthMm { get; set; }
    public double PaperHeightMm { get; set; }
    public LocalRectangle TitleRegion { get; set; } = new();
    public LocalRectangle DrawingNumberRegion { get; set; } = new();
}

/// <summary>空间排序用的最小作业桩。</summary>
public sealed class PlotJob
{
    public string Title { get; set; } = "";
    public string SpaceName { get; set; } = "";
    public int LayoutTabOrder { get; set; } = int.MaxValue;
    public int PickSequence { get; set; }
    public double MinX { get; set; }
    public double MinY { get; set; }
    public double MaxX { get; set; }
    public double MaxY { get; set; }
    public bool UsesUserCoordinateSystem { get; set; }
    public double UcsMinX { get; set; }
    public double UcsMinY { get; set; }
    public double UcsMaxX { get; set; }
    public double UcsMaxY { get; set; }
}
