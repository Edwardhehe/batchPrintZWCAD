using System;
using System.Collections.Generic;
using System.Linq;
using ZwcadBatchPlot;

namespace FrameScanLogicSelfCheck;

/// <summary>
/// 扫描相关纯逻辑自检：UCS 对齐、右下角取字重叠、绑定块名、纸张匹配、八种位置排序。
/// 不依赖 CAD 宿主。仓库根目录运行：
///   dotnet run --project tests/FrameScanLogicSelfCheck/FrameScanLogicSelfCheck.csproj -c Release
/// </summary>
internal static class Program
{
    private static int _passed;
    private static int _failed;

    /// <summary>运行全部纯逻辑自检。</summary>
    /// <returns>全部通过为 0，否则为 1。</returns>
    public static int Main()
    {
        Console.WriteLine("== 图框扫描纯逻辑自检 ==");

        Check("轴对齐四角落在包围盒四角", () =>
            FrameAlignment.Matches(new[] { 0d, 420, 420, 0 }, new[] { 0d, 0, 297, 297 }, 0, 0, 420, 297));
        Check("镜像逆序四角仍匹配", () =>
            FrameAlignment.Matches(new[] { 0d, 0, 420, 420 }, new[] { 0d, 297, 297, 0 }, 0, 0, 420, 297));
        Check("与 UCS 相差 45 度时拒绝外接框", () =>
            !FrameAlignment.Matches(new[] { 0d, 2, 3, 1 }, new[] { 1d, 3, 2, 0 }, 0, 0, 3, 3));
        Check("重复角点不能构成图框", () =>
            !FrameAlignment.Matches(new[] { 0d, 1, 1, 0 }, new[] { 0d, 0, 1, 0 }, 0, 0, 1, 1));

        Check("文字中心在格子内即命中", () =>
            RegionTextHitTest.HasMeaningfulOverlap(
                LocalRectangle.FromPoints(0, 0, 40, 10),
                LocalRectangle.FromPoints(10, 2, 20, 8)));
        Check("文字压边线且重叠面积为 0 不算命中", () =>
            !RegionTextHitTest.HasMeaningfulOverlap(
                LocalRectangle.FromPoints(0, 0, 40, 10),
                LocalRectangle.FromPoints(40, 2, 50, 8)));
        Check("中心在格内且部分越界仍命中，中心出格且重叠不足一半不命中", () =>
        {
            var miss = RegionTextHitTest.HasMeaningfulOverlap(
                LocalRectangle.FromPoints(0, 0, 10, 10),
                LocalRectangle.FromPoints(6, 0, 16, 10));
            var below = RegionTextHitTest.HasMeaningfulOverlap(
                LocalRectangle.FromPoints(0, 0, 10, 10),
                LocalRectangle.FromPoints(5.5, 0, 15.5, 10));
            var centerInside = RegionTextHitTest.HasMeaningfulOverlap(
                LocalRectangle.FromPoints(0, 0, 10, 10),
                LocalRectangle.FromPoints(4.4, 0, 14.4, 10));
            return !miss && !below && centerInside;
        });
        Check("旋转图框局部坐标下压线文字不算命中", () =>
        {
            var axes = new RegionTextHitTest.RegionAxes(0, 0, 1, 0, 0, 1);
            var cell = LocalRectangle.FromPoints(0, 0, 10, 10);
            var onEdge = LocalRectangle.FromPoints(10, 2, 16, 8);
            return !RegionTextHitTest.IsTextHit(axes, cell, onEdge, 10, 5);
        });
        Check("无包围盒时插入点落在格内命中", () =>
        {
            var axes = new RegionTextHitTest.RegionAxes(100, 50, 1, 0, 0, 1);
            var cell = LocalRectangle.FromPoints(0, 0, 20, 10);
            return RegionTextHitTest.IsTextHit(axes, cell, null, 105, 54);
        });

        Check("绑定块名去掉最后一段 $n$ 前缀", () =>
            BindBlockName.HasBindPrefix("XrefA$0$TK_A1")
            && BindBlockName.StripBindPrefix("XrefA$0$TK_A1") == "TK_A1"
            && BindBlockName.StripBindPrefix("Nest$0$XrefA$1$TK_A1") == "TK_A1");
        Check("无绑定前缀时原样返回", () =>
            !BindBlockName.HasBindPrefix("TK_A1")
            && BindBlockName.StripBindPrefix("TK_A1") == "TK_A1");

        var rectOptions = PaperSizeDetector.CreateRectangleBatchOptions(1.0, isPaperSpace: false);
        Check("A4 图面 297x210 识别为 A4 且比例 1:1", () =>
        {
            var hits = PaperSizeDetector.DetectRectangleBatchCandidates(297, 210, rectOptions);
            return hits.Count > 0
                && hits[0].PaperName.StartsWith("A4", StringComparison.OrdinalIgnoreCase)
                && hits[0].ScaleText == "1:1";
        });
        Check("A1 图面 841x594 识别为 A1", () =>
        {
            var hits = PaperSizeDetector.DetectRectangleBatchCandidates(841, 594, rectOptions);
            return hits.Count > 0 && hits[0].PaperName.StartsWith("A1", StringComparison.OrdinalIgnoreCase);
        });
        Check("A1+1/4 加长图面可识别", () =>
        {
            var hits = PaperSizeDetector.DetectRectangleBatchCandidates(841 * 1.25, 594, rectOptions);
            return hits.Count > 0 && hits[0].PaperName.IndexOf("A1", StringComparison.OrdinalIgnoreCase) >= 0;
        });
        Check("1:100 的 A3 图面识别比例", () =>
        {
            var hits = PaperSizeDetector.DetectRectangleBatchCandidates(42000, 29700, rectOptions);
            return hits.Count > 0
                && hits[0].PaperName.StartsWith("A3", StringComparison.OrdinalIgnoreCase)
                && hits[0].ScaleText == "1:100";
        });
        Check("1:50 的 A4 图面识别比例", () =>
        {
            var hits = PaperSizeDetector.DetectRectangleBatchCandidates(297 * 50, 210 * 50, rectOptions);
            return hits.Count > 0 && hits[0].ScaleText == "1:50";
        });
        Check("过小矩形给不出可用纸张候选", () =>
            PaperSizeDetector.DetectRectangleBatchCandidates(8, 6, rectOptions).Count == 0
            || PaperSizeDetector.DetectRectangleBatchCandidates(8, 6, rectOptions)
                .All(x => x.PaperName == PaperSizeDetector.CustomPaperName || x.RequiresCustomPaper));

        var libraryBlock = new TitleBlockDefinition
        {
            BlockName = "TK_A3",
            CoordinateMode = "Local",
            PaperName = "A3",
            PaperWidthMm = 420,
            PaperHeightMm = 297,
            PrintRegion = LocalRectangle.FromPoints(0, 0, 420, 297),
            TitleRegion = LocalRectangle.FromPoints(250, 10, 400, 28),
            DrawingNumberRegion = LocalRectangle.FromPoints(330, 30, 410, 46)
        };
        Check("图框库右下角模式能量出图名图号纸面盒", () =>
            TitleBlockCornerModeGrouper.TryMeasure(libraryBlock, out var title, out var number)
            && title.LeftMm > title.RightMm
            && number.TopMm > number.BottomMm);

        var grid = Grid();
        var expected = new[] { "ABCDEF", "CBAFED", "DEFABC", "FEDCBA", "ADBECF", "CFBEAD", "DAEBFC", "FCEBDA" };
        for (var i = 0; i < 8; i++)
        {
            var columns = i >= 4;
            var rtl = (i & 1) != 0;
            var up = (i & 2) != 0;
            var order = new SpatialOrder(columns, rtl, up);
            var index = i;
            Check("八种位置排序 " + order, () =>
                Names(SpatialSorter.SortByLayout(grid.AsEnumerable().Reverse().ToList(), order)) == expected[index]);
        }

        Console.WriteLine($"\n结果: 通过 {_passed}, 失败 {_failed}");
        return _failed == 0 ? 0 : 1;
    }

    /// <summary>构造 2 行 3 列、名称 A–F 的排序样例。</summary>
    private static List<PlotJob> Grid() => Enumerable.Range(0, 6).Select(i => new PlotJob
    {
        Title = ((char)('A' + i)).ToString(),
        MinX = 100 * (i % 3),
        MaxX = 100 * (i % 3) + 90,
        MinY = 100 * (1 - i / 3),
        MaxY = 100 * (1 - i / 3) + 80
    }).ToList();

    /// <summary>把排序结果拼成名称串。</summary>
    private static string Names(IEnumerable<PlotJob> jobs) => string.Concat(jobs.Select(j => j.Title));

    /// <summary>记录一条断言结果。</summary>
    private static void Check(string name, Func<bool> test)
    {
        try
        {
            if (test())
            {
                _passed++;
                Console.WriteLine("  [PASS] " + name);
            }
            else
            {
                _failed++;
                Console.WriteLine("  [FAIL] " + name);
            }
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"  [FAIL] {name}: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
