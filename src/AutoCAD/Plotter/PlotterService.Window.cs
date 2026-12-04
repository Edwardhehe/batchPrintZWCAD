using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.PlottingServices;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
#if ACAD_CORE
using CadApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;
#else
using CadApp = Autodesk.AutoCAD.ApplicationServices.Application;
#endif

/**
 * @file PlotterService.Window.cs（AutoCAD）
 * @description 打印窗口、视图准备与纸张旋转判定。
 *
 * 主要功能：
 * - GetPlotWindow：任务窗口 → 打印用 Extents2d（含 UCS/DCS）
 * - PrepareEditorViewForPlot：平面图固定俯视，扭转只用 ViewTwist
 * - ResolvePlotRotation / ResolveWindowRotation：纸向与窗口横竖对齐
 *
 * 核心代码：
 * - GetWorldToDisplayMatrix：WCS→显示坐标；旋转 UCS 须用真实四角而非包围盒二次放大
 * - PrepareEditorViewForPlot：ViewDirection 固定俯视，避免三维/轴测误打
 * - ResolvePlotRotation：PNG/JPG 只用选纸 PreferredRotation，不再二次翻面（对齐 ZWCAD）
 *
 * 注意：窗口坐标 PDF/PNG 共用；栅格旋转策略与 PDF 不同，见 ResolvePlotRotation。
 */

namespace ZwcadBatchPlot;

public static partial class PlotterService
{
    /** ResolvePlotRotation：解析最终打印旋转；栅格只用选纸方向，PDF 再按窗口横竖兜底。 */
    private static PlotRotation ResolvePlotRotation(
        string deviceName,
        PlotRotation paperRotation,
        PlotJob job,
        Extents2d window)
    {
        if (IsRasterPlotDevice(deviceName))
        {
            // 栅格目标方向已在 ChooseMedia 按 DCS 窗口定好；禁止再 Toggle，否则竖纸+90° 叠成斜切。
            return paperRotation;
        }

        return ResolveWindowRotation(paperRotation, job, window);
    }

    /** ResolveWindowRotation：纸向与窗口横竖不一致时切换 90°。 */
    private static PlotRotation ResolveWindowRotation(
        PlotRotation paperRotation,
        PlotJob job,
        Extents2d window)
    {
        var paperWidth = job.PaperWidthMm;
        var paperHeight = job.PaperHeightMm;
        var windowWidth = Math.Abs(window.MaxPoint.X - window.MinPoint.X);
        var windowHeight = Math.Abs(window.MaxPoint.Y - window.MinPoint.Y);
        if (paperWidth <= 1e-9 || paperHeight <= 1e-9
            || windowWidth <= 1e-9 || windowHeight <= 1e-9)
        {
            return paperRotation;
        }

        var paperIsLandscape = paperWidth >= paperHeight;
        var windowIsLandscape = windowWidth >= windowHeight;
        if (paperIsLandscape == windowIsLandscape)
        {
            return paperRotation;
        }

        return ToggleQuarterTurn(paperRotation);
    }

    /// <summary>
    /// 图纸空间无法扭转视图：若图框局部 X 在纸面坐标中是 90°/270°（横插图框），且按横竖比已决定出图旋转 90°，
    /// 则在 90° 与 270° 之间选能让「图框角 + 出图旋转 = 0」的那个（两者都互换纸面横竖，不影响适配）。
    /// 图框 0°/180°、未旋转 90° 的情况保持原结果不变。
    /// </summary>
    private static PlotRotation AdjustPaperSpaceRotationForFrame(PlotRotation rotation, PlotJob job)
    {
        if (!job.IsPaperSpace || rotation != PlotRotation.Degrees090)
        {
            return rotation;
        }

        var frameQuarter = CadSelectionWindow.GetFrameQuarterTurnCcw(job);
        return frameQuarter == 90 ? PlotRotation.Degrees270 : rotation;
    }
    /** ToggleQuarterTurn：在 0↔90、180↔270 间切换四分之一转。 */
    /** ToCcwDegrees：PlotRotation → 逆时针角度（DXF 73：1=90° 逆时针，3=90° 顺时针）。仅记录，不改出图。 */
    private static int ToCcwDegrees(PlotRotation rotation)
    {
        return rotation switch
        {
            PlotRotation.Degrees090 => 90,
            PlotRotation.Degrees180 => 180,
            PlotRotation.Degrees270 => 270,
            _ => 0,
        };
    }
    private static PlotRotation ToggleQuarterTurn(PlotRotation paperRotation)
    {
        return paperRotation switch
        {
            PlotRotation.Degrees000 => PlotRotation.Degrees090,
            PlotRotation.Degrees090 => PlotRotation.Degrees000,
            PlotRotation.Degrees180 => PlotRotation.Degrees270,
            PlotRotation.Degrees270 => PlotRotation.Degrees180,
            _ => paperRotation
        };
    }

    /** PrepareEditorViewForPlot：出图前校正视图：平面图俯视，扭转只用 ViewTwist。 */
    private static void PrepareEditorViewForPlot(Document doc, PlotJob job)
    {
        job.PlotViewAlignedToJobUcs = false;
        // 与 PDF 相同：图纸空间跳过；前端已生成 DCS 窗口时保留当前视图，不再二次改视线。
        if (job.IsPaperSpace || job.IsDcsWindow)
        {
            return;
        }

        // 多文件侧载扫描常无 UCS 上下文；用图框四角反推朝向后再扭转视图，避免内容相对纸张倾斜。
        CadSelectionWindow.EnsureModelFrameOrientation(job);
        // 图框四角若已与世界轴平行，仍可能整图在命名 UCS 下绘制：打开文档后读当前 UCS。
        TryApplyDocumentUcsOrientation(doc, job);

        try
        {
            var corners = CadSelectionWindow.GetJobWorldCorners(job);
            var center = new Point3d(
                corners.Average(point => point.X),
                corners.Average(point => point.Y),
                corners.Average(point => point.Z));
            var width = job.UsesUserCoordinateSystem
                ? Math.Max(Math.Abs(job.UcsMaxX - job.UcsMinX), 1)
                : Math.Max(Math.Abs(job.MaxX - job.MinX), 1);
            var height = job.UsesUserCoordinateSystem
                ? Math.Max(Math.Abs(job.UcsMaxY - job.UcsMinY), 1)
                : Math.Max(Math.Abs(job.MaxY - job.MinY), 1);

            using var view = doc.Editor.GetCurrentView();
            // 平面图始终俯视；UCS 只反映为 ViewTwist，不把视线拧成轴测。
            view.ViewDirection = Vector3d.ZAxis;
            view.ViewTwist = job.UsesUserCoordinateSystem
                ? -Math.Atan2(job.UcsXAxisY, job.UcsXAxisX)
                : 0;
            view.Target = center;
            view.CenterPoint = Point2d.Origin;
            view.Width = width * 1.05;
            view.Height = height * 1.05;
            job.PlotViewAlignedToJobUcs = job.UsesUserCoordinateSystem;
            doc.Editor.SetCurrentView(view);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("无法规范打印视图，已停止打印以避免输出空白或偏移页面。", ex);
        }
    }

    /**
     * TryApplyDocumentUcsOrientation：打开后的文档若仍处于非世界 UCS，且任务尚无朝向信息，
     * 则把当前 UCS 写入任务（多文件侧载扫描拿不到编辑器 UCS 时的兜底）。
     */
    private static void TryApplyDocumentUcsOrientation(Document doc, PlotJob job)
    {
        if (job.IsPaperSpace || job.IsDcsWindow || job.UsesUserCoordinateSystem)
        {
            return;
        }

        try
        {
            var ucsToWorld = doc.Editor.CurrentUserCoordinateSystem;
            if (ucsToWorld.IsEqualTo(Matrix3d.Identity))
            {
                return;
            }

            var context = new CadSelectionWindow
            {
                UcsToWorld = ucsToWorld,
                WorldToUcs = ucsToWorld.Inverse()
            };
            var bounds = context.TransformWorldPointsToBounds(CadSelectionWindow.GetJobWorldCorners(job));
            context.ApplyToJob(job, bounds);
        }
        catch
        {
            // 个别文档状态读不到 UCS 时保持原朝向，由后续 ViewTwist=0 路径处理。
        }
    }

    /** GetPlotWindow：任务窗口转为打印 Extents2d；旋转 UCS 用真实四角变换。 */
    private static Extents2d GetPlotWindow(PlotJob job, Document? plotDocument)
    {
        // 单张打印已在 BatchPlotCommands.SinglePlotCore 完成 UCS→DCS 全链路变换，直接使用
        if (job.IsDcsWindow)
        {
            return new Extents2d(
                Math.Min(job.MinX, job.MaxX),
                Math.Min(job.MinY, job.MaxY),
                Math.Max(job.MinX, job.MaxX),
                Math.Max(job.MinY, job.MaxY));
        }

        if (job.IsPaperSpace)
        {
            return new Extents2d(
                Math.Min(job.MinX, job.MaxX),
                Math.Min(job.MinY, job.MaxY),
                Math.Max(job.MinX, job.MaxX),
                Math.Max(job.MinY, job.MaxY));
        }

        if (plotDocument != null)
        {
            try
            {
                var view = plotDocument.Editor.GetCurrentView();
                var worldToDisplay = GetWorldToDisplayMatrix(view);
                // 使用真实四角；旋转 UCS 下的 WCS 包围盒四角会把窗口再次放大。
                var points = CadSelectionWindow.GetJobWorldCorners(job)
                    .Select(point => point.TransformBy(worldToDisplay))
                    .ToArray();

                return new Extents2d(
                    points.Min(p => p.X),
                    points.Min(p => p.Y),
                    points.Max(p => p.X),
                    points.Max(p => p.Y));
            }
            catch
            {
            }
        }

        return new Extents2d(
            Math.Min(job.MinX, job.MaxX),
            Math.Min(job.MinY, job.MaxY),
            Math.Max(job.MinX, job.MaxX),
            Math.Max(job.MinY, job.MaxY));
    }

    /** GetWorldToDisplayMatrix：由当前视图构造 WCS→显示坐标变换矩阵。 */
    private static Matrix3d GetWorldToDisplayMatrix(ViewTableRecord view)
    {
        var matrix = Matrix3d.PlaneToWorld(view.ViewDirection);
        matrix = Matrix3d.Displacement(view.Target - Point3d.Origin) * matrix;
        matrix = Matrix3d.Rotation(-view.ViewTwist, view.ViewDirection, view.Target) * matrix;
        return matrix.Inverse();
    }
}
