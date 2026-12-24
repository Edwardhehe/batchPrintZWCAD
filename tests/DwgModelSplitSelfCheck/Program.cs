using System;
using System.IO;
using ZwcadBatchPlot;

namespace DwgModelSplitSelfCheck;

/// <summary>
/// 模型拆图 XClip 深度、视口居中和图框包围盒自检。不依赖 CAD 宿主。
/// 构建并运行（仓库根目录）：
///   dotnet run --project tests/DwgModelSplitSelfCheck/DwgModelSplitSelfCheck.csproj -c Release
/// </summary>
internal static class Program
{
    private static int _passed;
    private static int _failed;

    /// <summary>运行全部自检。</summary>
    /// <returns>全部通过为 0，否则为 1。</returns>
    public static int Main()
    {
        Console.WriteLine("== 模型拆图 XClip / 视口自检 ==");

        Check("前裁剪为正、后裁剪为负，且绝对值相同", () =>
            DwgModelSplitLayout.FrontClip > 0
            && DwgModelSplitLayout.BackClip < 0
            && Math.Abs(DwgModelSplitLayout.FrontClip + DwgModelSplitLayout.BackClip) < 1e-9
            && DwgModelSplitLayout.FrontClip >= 1.0e+20);

        Check("禁止前后裁剪取同一个正数（会把 Z=0 几何裁掉）", () =>
            DwgModelSplitLayout.FrontClip != DwgModelSplitLayout.BackClip
            && DwgModelSplitLayout.BackClip != 1.0e+20);

        Check("Z=0 落在前后裁剪面之间", () =>
            0.0 <= DwgModelSplitLayout.FrontClip
            && 0.0 >= DwgModelSplitLayout.BackClip);

        Check("轴对齐图框能算出包围盒", () =>
        {
            var ok = DwgModelSplitLayout.TryGetClipBounds(
                new[] { 100.0, 500.0, 500.0, 100.0 },
                new[] { 200.0, 200.0, 800.0, 800.0 },
                out var minX,
                out var minY,
                out var maxX,
                out var maxY);
            return ok && minX == 100 && minY == 200 && maxX == 500 && maxY == 800;
        });

        Check("斜矩形（UCS 旋转后的 WCS 四角）包围盒覆盖全部角点", () =>
        {
            var ok = DwgModelSplitLayout.TryGetClipBounds(
                new[] { 10.0, 40.0, 30.0, 0.0 },
                new[] { 0.0, 10.0, 40.0, 30.0 },
                out var minX,
                out var minY,
                out var maxX,
                out var maxY);
            return ok && minX == 0 && minY == 0 && maxX == 40 && maxY == 40;
        });

        Check("退化或点数不足时拒绝包围盒", () =>
            !DwgModelSplitLayout.TryGetClipBounds(new[] { 1.0 }, new[] { 1.0 }, out _, out _, out _, out _)
            && !DwgModelSplitLayout.TryGetClipBounds(
                new[] { 5.0, 5.0, 5.0 },
                new[] { 1.0, 2.0, 3.0 },
                out _,
                out _,
                out _,
                out _));

        Check("远离原点的图框视口中心落在图框中心", () =>
        {
            var fit = DwgModelSplitLayout.ComputeModelViewFit(10000, 20000, 10420, 20297);
            return Math.Abs(fit.CenterX - 10210) < 1e-9
                   && Math.Abs(fit.CenterY - 20148.5) < 1e-9
                   && fit.Width > 420
                   && fit.Height > 297;
        });

        Check("视口宽高按 16:9 扩展较短边并留 5% 边距", () =>
        {
            var fit = DwgModelSplitLayout.ComputeModelViewFit(0, 0, 160, 90);
            var expectedWidth = 160 * 1.05;
            var expectedHeight = 90 * 1.05;
            return Math.Abs(fit.Width - expectedWidth) < 1e-9
                   && Math.Abs(fit.Height - expectedHeight) < 1e-9;
        });

        Check("竖向图框会加宽视口以保持 16:9", () =>
        {
            var fit = DwgModelSplitLayout.ComputeModelViewFit(0, 0, 90, 160);
            return fit.Width > fit.Height
                   && Math.Abs(fit.Height - 160 * 1.05) < 1e-9;
        });

        Check("偏移 UCS 远离世界原点，容许角点舍入误差", () =>
            FrameAlignment.Matches(new[] { 1e8, 1e8 + 420, 1e8 + 420, 1e8 + 1e-7 },
                new[] { -1e7, -1e7, -1e7 + 297, -1e7 + 297 }, 1e8, -1e7, 1e8 + 420, -1e7 + 297));
        Check("镜像图框逆序仍能匹配四角", () =>
            FrameAlignment.Matches(new[] { 0d, 0, 420, 420 }, new[] { 0d, 297, 297, 0 }, 0, 0, 420, 297));
        Check("源图 UCS 与图框相差 45 度时拒绝外接框", () =>
            !FrameAlignment.Matches(new[] { 0d, 2, 3, 1 }, new[] { 1d, 3, 2, 0 }, 0, 0, 3, 3));
        Check("重复角点不能构成图框", () =>
            !FrameAlignment.Matches(new[] { 0d, 1, 1, 0 }, new[] { 0d, 0, 1, 0 }, 0, 0, 1, 1));

        var repoRoot = FindRepoRoot();
        Check("能定位仓库根目录", () => repoRoot != null);
        if (repoRoot != null)
        {
            var splitter = File.ReadAllText(
                Path.Combine(repoRoot, "src", "Common", "Services", "Plotting", "DwgSplit", "DwgModelSplitter.cs"));

            Check("建块、裁剪和保存共享工作库恢复保护", () =>
            {
                var switchAt = splitter.IndexOf("WorkingDatabase = newDb;", StringComparison.Ordinal);
                var buildAt = splitter.IndexOf("BuildClippedBlockDatabase(", StringComparison.Ordinal);
                var saveAt = splitter.IndexOf("newDb.SaveAs(", StringComparison.Ordinal);
                var restoreAt = splitter.IndexOf("WorkingDatabase = oldWorkingDatabase;", StringComparison.Ordinal);
                return switchAt > 0 && buildAt > switchAt && saveAt > buildAt && restoreAt > saveAt
                    && splitter.LastIndexOf("try", saveAt, StringComparison.Ordinal) < switchAt
                    && splitter.IndexOf("finally", saveAt, StringComparison.Ordinal) < restoreAt;
            });

            Check("拆图把裁剪点变到块坐标系", () =>
                splitter.Contains("BlockTransform.Inverse()")
                && splitter.Contains("TransformBy(worldToBlock)"));

            Check("块原点与插入点使用世界原点", () =>
                splitter.Contains("Origin = Point3d.Origin")
                && splitter.Contains("new BlockReference(Point3d.Origin, blockId)"));

            Check("保存前恢复模型视口居中", () =>
                splitter.Contains("FitModelViewToTitleBlock")
                && splitter.Contains("db.UpdateExt(true)")
                && splitter.Contains("db.TileMode = true"));

            Check("SpatialFilter 先入库再写 Definition", () =>
            {
                var addIndex = splitter.IndexOf("AddNewlyCreatedDBObject(filter, true)", StringComparison.Ordinal);
                var defIndex = splitter.IndexOf("filter.Definition = definition", StringComparison.Ordinal);
                return addIndex >= 0 && defIndex > addIndex;
            });

            Check("不再把 backClip 写成与 frontClip 相同的正数", () =>
                !splitter.Contains("backClip: 1.0e+20")
                && splitter.Contains("DwgModelSplitLayout.BackClip"));
        }

        Console.WriteLine($"\n结果: 通过 {_passed}, 失败 {_failed}");
        return _failed == 0 ? 0 : 1;
    }

    /// <summary>从输出目录向上查找含解决方案的仓库根。</summary>
    /// <returns>仓库根路径；找不到则为 null。</returns>
    private static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "LA.BatchPlot.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "LA.BatchPlot.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }

    /// <summary>记录一条断言结果。</summary>
    /// <param name="name">用例名。</param>
    /// <param name="test">断言。</param>
    private static void Check(string name, Func<bool> test)
    {
        try
        {
            if (test())
            {
                _passed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            else
            {
                _failed++;
                Console.WriteLine($"  [FAIL] {name}");
            }
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"  [FAIL] {name}: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
