using System;
using System.Collections.Generic;
using System.Linq;
#if AUTOCAD
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
#else
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.EditorInput;
using ZwSoft.ZwCAD.Geometry;
#endif

namespace ZwcadBatchPlot;

/// <summary>
/// 统一管理框选、扫描和打印之间的 UCS/WCS 坐标上下文。
/// 旋转 UCS 下必须保留“UCS 矩形 + UCS 基轴”，不能只留下它的 WCS 包围盒，
/// 否则后续再转换到 DCS 时会发生二次包围，打印范围被放大。
/// </summary>
public static class CadCoordinateSystem
{
    public static CadSelectionWindow CreateSelectionWindow(
        Editor editor,
        Point3d firstUcs,
        Point3d secondUcs,
        bool useUserCoordinateSystem)
    {
        var ucsToWorld = useUserCoordinateSystem ? GetUcsToWorld(editor) : Matrix3d.Identity;
        return new CadSelectionWindow
        {
            Bounds = LocalRectangle.FromPoints(firstUcs.X, firstUcs.Y, secondUcs.X, secondUcs.Y),
            UcsToWorld = ucsToWorld,
            WorldToUcs = ucsToWorld.Inverse()
        };
    }

    /// <summary>模型空间沿用当前 UCS；布局空间始终按 WCS/纸空间坐标处理。</summary>
    public static CadSelectionWindow CreateModelContext(Editor editor, bool isModelSpace)
    {
        var ucsToWorld = isModelSpace ? GetUcsToWorld(editor) : Matrix3d.Identity;
        return new CadSelectionWindow
        {
            UcsToWorld = ucsToWorld,
            WorldToUcs = ucsToWorld.Inverse()
        };
    }

    // 侧载 DWG 没有 Editor。只读取源库的模型 UCS，不借用当前活动图纸。
    internal static CadSelectionWindow? ReadModelContext(Database db)
    {
        try
        {
            var x = db.Ucsxdir.GetNormal();
            var y = db.Ucsydir.GetNormal();
            var z = x.CrossProduct(y).GetNormal();
            if ((z - Vector3d.ZAxis).Length > 1e-8)
                return null;

            var matrix = Matrix3d.AlignCoordinateSystem(
                Point3d.Origin, Vector3d.XAxis, Vector3d.YAxis, Vector3d.ZAxis,
                db.Ucsorg, x, y, z);
            return new CadSelectionWindow { UcsToWorld = matrix, WorldToUcs = matrix.Inverse() };
        }
        catch (Exception)
        {
            // 部分侧库没有有效的模型视口，改用实际四角推算方向。
            return null;
        }
    }

    private static Matrix3d GetUcsToWorld(Editor editor)
    {
        try
        {
            return editor.CurrentUserCoordinateSystem;
        }
        catch
        {
            return Matrix3d.Identity;
        }
    }
}

/// <summary>一次扫描使用的坐标上下文；Bounds 位于当前 UCS，实体仍以 WCS 写入数据库。</summary>
public sealed class CadSelectionWindow
{
    public LocalRectangle Bounds { get; set; } = new();
    public Matrix3d UcsToWorld { get; set; } = Matrix3d.Identity;
    public Matrix3d WorldToUcs { get; set; } = Matrix3d.Identity;

    public bool IsWorldCoordinateSystem
    {
        get
        {
            var coordinateSystem = UcsToWorld.CoordinateSystem3d;
            return coordinateSystem.Origin.DistanceTo(Point3d.Origin) <= 1e-8
                && (coordinateSystem.Xaxis - Vector3d.XAxis).Length <= 1e-8
                && (coordinateSystem.Yaxis - Vector3d.YAxis).Length <= 1e-8;
        }
    }

    public LocalRectangle TransformWorldPointsToBounds(IEnumerable<Point3d> worldPoints)
    {
        var points = worldPoints.Select(point => point.TransformBy(WorldToUcs)).ToArray();
        return LocalRectangle.FromPoints(
            points.Min(point => point.X),
            points.Min(point => point.Y),
            points.Max(point => point.X),
            points.Max(point => point.Y));
    }

    public LocalRectangle TransformWorldPointsToBounds(double[] worldPoints)
    {
        if (worldPoints.Length < 8)
        {
            throw new ArgumentException("矩形角点数组至少需要 8 个坐标值。", nameof(worldPoints));
        }

        return TransformWorldPointsToBounds(new[]
        {
            new Point3d(worldPoints[0], worldPoints[1], 0),
            new Point3d(worldPoints[2], worldPoints[3], 0),
            new Point3d(worldPoints[4], worldPoints[5], 0),
            new Point3d(worldPoints[6], worldPoints[7], 0)
        });
    }

    // UCS 与图框不平行时，取 UCS 包围盒会把邻框内容也带进打印窗口。
    internal LocalRectangle? GetAlignedFrameBounds(Point3d[] corners)
    {
        if (IsWorldCoordinateSystem || corners.Length != 4)
            return null;

        var points = corners.Select(p => p.TransformBy(WorldToUcs)).ToArray();
        var bounds = LocalRectangle.FromPoints(points.Min(p => p.X), points.Min(p => p.Y),
            points.Max(p => p.X), points.Max(p => p.Y));
        return FrameAlignment.Matches(points.Select(p => p.X).ToArray(), points.Select(p => p.Y).ToArray(),
            bounds.MinX, bounds.MinY, bounds.MaxX, bounds.MaxY) ? bounds : null;
    }

    internal static void ResolveModelFrame(PlotJob job, Database db)
    {
        EnsureModelFrameOrientation(job);
        if (job.IsPaperSpace || job.IsDcsWindow || job.UsesUserCoordinateSystem)
            return;

        var context = CadCoordinateSystem.ReadModelContext(db);
        if (context == null) return;
        var bounds = context.GetAlignedFrameBounds(GetJobWorldCorners(job));
        if (bounds != null) context.ApplyToJob(job, bounds);
    }

    public bool IntersectsWorldPoints(IEnumerable<Point3d> worldPoints)
    {
        var entityBounds = TransformWorldPointsToBounds(worldPoints);
        return entityBounds.MaxX >= Bounds.MinX
            && entityBounds.MinX <= Bounds.MaxX
            && entityBounds.MaxY >= Bounds.MinY
            && entityBounds.MinY <= Bounds.MaxY;
    }

    /// <summary>
    /// 把当前 UCS 边界和基轴写入任务。Min/Max 继续保留 WCS 包围盒，供数据库相交、拆图等流程使用。
    /// </summary>
    public void ApplyToJob(PlotJob job, LocalRectangle ucsBounds)
    {
        if (job.IsPaperSpace || IsWorldCoordinateSystem)
        {
            return;
        }

        var coordinateSystem = UcsToWorld.CoordinateSystem3d;
        job.UsesUserCoordinateSystem = true;
        job.UcsMinX = ucsBounds.MinX;
        job.UcsMinY = ucsBounds.MinY;
        job.UcsMaxX = ucsBounds.MaxX;
        job.UcsMaxY = ucsBounds.MaxY;
        job.UcsOriginX = coordinateSystem.Origin.X;
        job.UcsOriginY = coordinateSystem.Origin.Y;
        job.UcsOriginZ = coordinateSystem.Origin.Z;
        job.UcsXAxisX = coordinateSystem.Xaxis.X;
        job.UcsXAxisY = coordinateSystem.Xaxis.Y;
        job.UcsXAxisZ = coordinateSystem.Xaxis.Z;
        job.UcsYAxisX = coordinateSystem.Yaxis.X;
        job.UcsYAxisY = coordinateSystem.Yaxis.Y;
        job.UcsYAxisZ = coordinateSystem.Yaxis.Z;
    }

    /// <summary>
    /// 多文件/侧载扫描往往拿不到当时的 UCS。若模型图框 CornerPoints 相对 WCS 已旋转，
    /// 则从图框底边/左边反推局部坐标系，供出图前 ViewTwist 对齐（与单张 UCS→DCS 同效）。
    /// 已是 UCS 任务、图纸空间、DCS 窗口或局部 X 近似平行于世界 X 轴（0°/180°）时跳过。
    /// 图纸空间的图框朝向不写入 UCS 元数据（避免影响排序/窗口），由 <see cref="GetFrameQuarterTurnCcw"/> 单独读取。
    /// </summary>
    public static void EnsureModelFrameOrientation(PlotJob job)
    {
        if (job.IsPaperSpace || job.IsDcsWindow || job.UsesUserCoordinateSystem)
        {
            return;
        }

        if (job.CornerPoints is not { Length: >= 8 } corners)
        {
            return;
        }

        // CornerPoints 约定与图框/矩形扫描一致：c0 左下 → c1 右下 → c2 右上 → c3 左上（局部框坐标经变换后的 WCS）。
        var c0 = new Point3d(corners[0], corners[1], 0);
        var c1 = new Point3d(corners[2], corners[3], 0);
        var c3 = new Point3d(corners[6], corners[7], 0);
        var xVec = c1 - c0;
        var yVec = c3 - c0;
        if (xVec.Length <= 1e-9 || yVec.Length <= 1e-9)
        {
            return;
        }

        var xAxis = xVec.GetNormal();
        var yAxis = yVec.GetNormal();
        // 图框局部 X 与世界 X 轴近似平行（0°/180°）时无需扭转视图，避免无意义地改写任务坐标系。
        // 注意不能用 Min(|x|,|y|)：局部 X 指向世界 ±Y（恰好 90°/270°）时 |x| 也为 0，会被误判为已对齐。
        if (Math.Abs(xAxis.Y) < 1e-10)
        {
            return;
        }

        // 保证右手系：若叉积指向 -Z，翻转 Y。
        if (xAxis.CrossProduct(yAxis).Z < 0)
        {
            yAxis = -yAxis;
            c0 = c3; // 镜像后从另一端起算，避免向框外平移一个框高。
        }

        job.UsesUserCoordinateSystem = true;
        job.UcsOriginX = c0.X;
        job.UcsOriginY = c0.Y;
        job.UcsOriginZ = c0.Z;
        job.UcsXAxisX = xAxis.X;
        job.UcsXAxisY = xAxis.Y;
        job.UcsXAxisZ = xAxis.Z;
        job.UcsYAxisX = yAxis.X;
        job.UcsYAxisY = yAxis.Y;
        job.UcsYAxisZ = yAxis.Z;
        job.UcsMinX = 0;
        job.UcsMinY = 0;
        job.UcsMaxX = xVec.Length;
        job.UcsMaxY = Math.Abs(yVec.Length);
    }

    /// <summary>
    /// 图框局部 X 轴（c0 左下 → c1 右下）相对 WCS X 轴的旋转角，量化为 0/90/180/270（逆时针为正）。
    /// 无四角或退化时返回 0。只读，不改任务。
    /// </summary>
    public static int GetFrameQuarterTurnCcw(PlotJob job)
    {
        if (job?.CornerPoints is not { Length: >= 8 } corners)
        {
            return 0;
        }

        var dx = corners[2] - corners[0];
        var dy = corners[3] - corners[1];
        if (Math.Sqrt(dx * dx + dy * dy) <= 1e-9)
        {
            return 0;
        }

        var degrees = Math.Atan2(dy, dx) * 180.0 / Math.PI;
        return QuarterRotation.Normalize(degrees);
    }

    public static Matrix3d GetJobUcsToWorld(PlotJob job)
    {
        var xAxis = new Vector3d(job.UcsXAxisX, job.UcsXAxisY, job.UcsXAxisZ);
        var yAxis = new Vector3d(job.UcsYAxisX, job.UcsYAxisY, job.UcsYAxisZ);
        // 退化数据（零向量/NaN）无法构成坐标系：个别 CAD 内核对非法矩阵会直接崩溃，
        // 退回单位矩阵按 WCS 处理，红框方向可能不准但不会中断。
        if (!IsFiniteVector(xAxis) || !IsFiniteVector(yAxis)
            || xAxis.Length < 1e-12 || yAxis.Length < 1e-12)
        {
            return Matrix3d.Identity;
        }

        var origin = new Point3d(job.UcsOriginX, job.UcsOriginY, job.UcsOriginZ);
        var xUnit = xAxis.GetNormal();
        var yUnit = yAxis.GetNormal();
        var zUnit = xUnit.CrossProduct(yUnit);
        if (zUnit.Length < 1e-12)
        {
            return Matrix3d.Identity;
        }

        return Matrix3d.AlignCoordinateSystem(
            Point3d.Origin,
            Vector3d.XAxis,
            Vector3d.YAxis,
            Vector3d.ZAxis,
            origin,
            xUnit,
            yUnit,
            zUnit.GetNormal());
    }

    private static bool IsFiniteVector(Vector3d vector)
    {
        return IsFiniteNumber(vector.X) && IsFiniteNumber(vector.Y) && IsFiniteNumber(vector.Z);
    }

    private static bool IsFiniteNumber(double value)
    {
        return !(double.IsNaN(value) || double.IsInfinity(value));
    }

    /// <summary>按边界绕序返回四角，打印投影和 XClip 共用，不能按列交叉连接。</summary>
    public static Point3d[] GetJobWorldCorners(PlotJob job)
    {
        if (job.IsPaperSpace || !job.UsesUserCoordinateSystem)
        {
            if (job.CornerPoints is { Length: >= 8 } points)
            {
                return new[]
                {
                    new Point3d(points[0], points[1], 0),
                    new Point3d(points[2], points[3], 0),
                    new Point3d(points[4], points[5], 0),
                    new Point3d(points[6], points[7], 0)
                };
            }

            return GetCorners(LocalRectangle.FromPoints(job.MinX, job.MinY, job.MaxX, job.MaxY));
        }

        var transform = GetJobUcsToWorld(job);
        return GetCorners(LocalRectangle.FromPoints(job.UcsMinX, job.UcsMinY, job.UcsMaxX, job.UcsMaxY))
            .Select(point => point.TransformBy(transform))
            .ToArray();
    }

    public static Point3d[] GetCorners(LocalRectangle rectangle)
    {
        return new[]
        {
            new Point3d(rectangle.MinX, rectangle.MinY, 0),
            new Point3d(rectangle.MaxX, rectangle.MinY, 0),
            new Point3d(rectangle.MaxX, rectangle.MaxY, 0),
            new Point3d(rectangle.MinX, rectangle.MaxY, 0)
        };
    }
}
