using System;

namespace ZwcadBatchPlot;

/// <summary>
/// 计算「图框局部坐标系」相对 PDF 视觉页面的四分之一转角，供盖章锚点跟随图框局部右下角。
/// <para>
/// 角度均为逆时针为正：
/// ① 图框局部 X（c0 左下 → c1 右下）在 WCS 中的角 θ；
/// ② 出图前若视图已按任务 UCS 扭转（UCS X 在显示坐标中水平向右），显示坐标中的图框角 = θ − UCS 角；
///    未扭转时（图纸空间、已生成 DCS 窗口）显示坐标≈WCS，显示坐标中的图框角 = θ；
/// ③ 出图旋转 ρ（PlotRotation，逆时针）把内容在纸面上再转 ρ；
/// ④ PDF /Rotate 是顺时针，视觉页面 = 用户空间再顺时针 /Rotate。
/// 内容在视觉页面中的角 = θ − 视图对齐角 + ρ − /Rotate。
/// </para>
/// 只读计算，不改出图与盖章判定。
/// </summary>
internal static class StampContentOrientation
{
    public static int ResolveContentQuarterTurnCcw(PlotJob job, int pdfRotateClockwise)
    {
        if (job == null)
        {
            return 0;
        }

        var frameAngle = CadSelectionWindow.GetFrameQuarterTurnCcw(job);
        var viewAngle = 0;
        if (job.PlotViewAlignedToJobUcs && job.UsesUserCoordinateSystem)
        {
            var degrees = Math.Atan2(job.UcsXAxisY, job.UcsXAxisX) * 180.0 / Math.PI;
            viewAngle = QuarterRotation.Normalize(degrees);
        }

        var plotAngle = QuarterRotation.Normalize(job.AppliedPlotRotationCcwDegrees);
        var pdfAngle = QuarterRotation.Normalize(pdfRotateClockwise);
        return QuarterRotation.Normalize(frameAngle - viewAngle + plotAngle - pdfAngle);
    }
}
