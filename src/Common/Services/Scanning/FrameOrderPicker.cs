using System;
using System.Collections.Generic;
using System.Linq;
#if AUTOCAD
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
#else
using ZwSoft.ZwCAD.EditorInput;
using ZwSoft.ZwCAD.Geometry;
#endif

namespace ZwcadBatchPlot;

/// <summary>在当前空间的扫描结果上逐点命中。始终使用未转换为打印坐标的 WCS 四角。</summary>
internal static class FrameOrderPicker
{
    private static Point3d[] Corners(PlotJob job)
    {
        if (job.CornerPoints is { Length: >= 8 } p)
        {
            return new[] { new Point3d(p[0], p[1], 0), new Point3d(p[2], p[3], 0),
                           new Point3d(p[4], p[5], 0), new Point3d(p[6], p[7], 0) };
        }
        return new[] { new Point3d(job.MinX, job.MinY, 0), new Point3d(job.MaxX, job.MinY, 0),
                       new Point3d(job.MaxX, job.MaxY, 0), new Point3d(job.MinX, job.MaxY, 0) };
    }

    // 框内优先于边线容差。嵌套时取较小框，共边时提示用户点框内，避免误选相邻图纸。
    private static int Hit(Point3d[][] boxes, Point3d point)
    {
        var best = -1;
        var smallest = double.MaxValue;
        var inside = false;
        for (var i = 0; i < boxes.Length; i++)
        {
            var box = boxes[i];
            var width = box[0].DistanceTo(box[1]);
            var height = box[0].DistanceTo(box[3]);
            var area = width * height;
            if (area <= 0) continue;
            var contains = ThreePointAffine.PolygonContains(box, point, 1e-7);
            if (!contains && (inside || !ThreePointAffine.PolygonContains(box, point, Math.Min(width, height) * 0.005)))
                continue;
            if (contains && !inside)
            {
                inside = true;
                smallest = double.MaxValue;
            }
            if (Math.Abs(area - smallest) <= area * 1e-8)
                best = -2;
            else if (area < smallest)
            {
                best = i;
                smallest = area;
            }
        }
        return best;
    }

    public static List<T>? Prompt<T>(Editor editor, IReadOnlyList<T> frames, Func<T, PlotJob> jobOf)
    {
        var boxes = frames.Select(frame => Corners(jobOf(frame))).ToArray();
        var picks = new List<int>();
        using var markers = new TransientFrameMarkers(editor);
        while (true)
        {
            var options = new PromptPointOptions($"\n点选第 {picks.Count + 1} 个图框内部或边线，回车/右键完成，Esc 取消")
            {
                AllowNone = true
            };
            options.Keywords.Add("Undo", "U", "撤销(U)");
            var result = ObjectSelectionPrompt.GetPointWithRightClick(editor, options);
            if (result.Status == PromptStatus.Keyword)
            {
                if (picks.Count == 0) editor.WriteMessage("\n还没有点选图框。");
                else
                {
                    markers.Remove(picks.Count.ToString());
                    picks.RemoveAt(picks.Count - 1);
                }
                continue;
            }
            if (result.Status == PromptStatus.None) break;
            if (result.Status != PromptStatus.OK) return null;

            var point = result.Value.TransformBy(editor.CurrentUserCoordinateSystem);
            var index = Hit(boxes, point);
            if (index < 0)
            {
                editor.WriteMessage(index == -2 ? "\n此处有多个图框，请点在目标图框内部。" : "\n没有找到图框，请重新点选。");
                continue;
            }
            var existing = picks.IndexOf(index);
            if (existing >= 0)
            {
                editor.WriteMessage($"\n已选过该图框，序号 {existing + 1}。");
                continue;
            }
            picks.Add(index);
            var label = picks.Count.ToString();
            markers.SetBox(label, boxes[index], label);
            editor.WriteMessage($"\n已选 {label} 张。");
        }

        if (picks.Count == 0) return null;
        var selected = picks.Select(i => frames[i]).ToList();
        for (var i = 0; i < selected.Count; i++)
        {
            var job = jobOf(selected[i]);
            job.PickSequence = i + 1;
            job.Selected = true;
        }
        return selected;
    }
}
