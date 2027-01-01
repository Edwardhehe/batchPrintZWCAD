using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using ZwcadBatchPlot;

/// <summary>对综合样图调用真实扫描器并逐场景断言。</summary>
internal static class AllScanCasesAssertions
{
    /// <summary>执行全部扫描断言，返回失败条数。</summary>
    public static int Run(Document doc, ScanCaseCatalog catalog, string outputDir, Action<string> write)
    {
        var failures = 0;
        void Check(bool ok, string name, string detail = "")
        {
            if (!ok)
            {
                failures++;
            }

            write((ok ? "PASS " : "FAIL ") + name + (string.IsNullOrWhiteSpace(detail) ? "" : " | " + detail));
        }

        var library = CreateLibrary();
        var settingsBackup = BackupSettings();
        try
        {
            WriteTestSettings();
            TitleBlockLibraryStore.Save(library);

            var rect = RectangleFrameScanner.ScanScope(
                doc,
                TitleBlockScanScope.AllSpaces,
                paperMatchToleranceMm: 1.0,
                recognizeFourLineRectangles: true,
                recognizeTitleByDominantFrameMode: true);
            write("RECT_COUNT=" + rect.Count);

            foreach (var item in catalog.Cases.Where(c => c.Group != "图框块" && c.Group != "三点图签"))
            {
                AssertRectangleCase(rect, item, Check);
            }

            var titleJobs = TitleBlockScanner.Scan(doc, library, TitleBlockScanScope.AllSpaces);
            write("TITLE_COUNT=" + titleJobs.Count);
            foreach (var item in catalog.Cases.Where(c => c.Group == "图框块" || c.Id.StartsWith("L1-TB", StringComparison.Ordinal)))
            {
                AssertTitleCase(titleJobs, item, Check);
            }

            Check(titleJobs.Count >= 6, "损坏/空块未拖垮其余图框块", "titleJobs=" + titleJobs.Count);

            var threeDef = CreateThreePointDefinition();
            var threeFrames = rect.Where(r => catalog.Cases.Any(c =>
                    c.Group == "三点图签" && Contains(r, c.ProbeX, c.ProbeY)))
                .ToList();
            var matches = ThreePointTitleScanner.MatchFrames(
                doc, threeFrames, new ThreePointLibrary { Items = { threeDef } }, out var skipped, out var diagnostics);
            write("THREE_MATCH=" + matches.Count + " SKIP=" + skipped + " " + diagnostics.Summary());
            foreach (var item in catalog.Cases.Where(c => c.Group == "三点图签"))
            {
                var match = matches.FirstOrDefault(m => m.Frame != null && Contains(m.Frame, item.ProbeX, item.ProbeY));
                var number = "";
                var title = "";
                if (match != null)
                {
                    match.Values.TryGetValue(ThreePointFieldKeys.DrawingNumber, out number!);
                    match.Values.TryGetValue(ThreePointFieldKeys.Title, out title!);
                }

                Check(match != null
                    && string.Equals(number, item.DrawingNumber, StringComparison.Ordinal)
                    && string.Equals(title, item.CadTitle, StringComparison.Ordinal),
                    item.Id + " " + item.Title,
                    match == null ? "未匹配三点图签" : ("图号=" + number + " 图名=" + title));
            }

            AssertSort(rect, catalog, Check);
            AssertUcsAndSidecar(doc, outputDir, Check);
        }
        finally
        {
            RestoreSettings(settingsBackup);
        }

        return failures;
    }

    private static void AssertRectangleCase(
        List<RectangleFrameScanner.Result> rect,
        ScanCase item,
        Action<bool, string, string> check)
    {
        var hits = rect.Where(r =>
                string.Equals(r.Job.SpaceName, item.SpaceName, StringComparison.OrdinalIgnoreCase)
                && Contains(r, item.ProbeX, item.ProbeY))
            .ToList();
        if (item.Expect == "miss")
        {
            check(hits.Count == 0, item.Id + " " + item.Title, hits.Count == 0 ? item.Note : "不应识别却扫到 " + hits.Count);
            return;
        }

        if (hits.Count == 0)
        {
            check(false, item.Id + " " + item.Title, "未扫到图框 " + item.Note);
            return;
        }

        var job = hits[0].Job;
        var ok = true;
        var detail = "paper=" + job.PaperName + " scale=" + job.ScaleText
            + " no=" + job.CadDrawingNumber + " title=" + job.CadTitle;
        if (!string.IsNullOrWhiteSpace(item.PaperHint)
            && (job.PaperName ?? "").IndexOf(item.PaperHint, StringComparison.OrdinalIgnoreCase) < 0)
        {
            ok = false;
        }

        if (!string.IsNullOrWhiteSpace(item.ScaleHint)
            && !string.Equals(job.ScaleText, item.ScaleHint, StringComparison.OrdinalIgnoreCase))
        {
            ok = false;
        }

        if (!string.IsNullOrWhiteSpace(item.DrawingNumber)
            && (job.CadDrawingNumber ?? "").IndexOf(item.DrawingNumber, StringComparison.Ordinal) < 0
            && (job.DrawingNumber ?? "").IndexOf(item.DrawingNumber, StringComparison.Ordinal) < 0)
        {
            ok = false;
        }

        if (!string.IsNullOrWhiteSpace(item.CadTitle)
            && (job.CadTitle ?? "").IndexOf(item.CadTitle, StringComparison.Ordinal) < 0
            && (job.Title ?? "").IndexOf(item.CadTitle, StringComparison.Ordinal) < 0)
        {
            ok = false;
        }

        if (!string.IsNullOrWhiteSpace(item.Info1)
            && (job.CadInfo1 ?? "").IndexOf(item.Info1, StringComparison.Ordinal) < 0
            && (job.Info1 ?? "").IndexOf(item.Info1, StringComparison.Ordinal) < 0)
        {
            ok = false;
        }

        if (!string.IsNullOrWhiteSpace(item.Info2)
            && (job.CadInfo2 ?? "").IndexOf(item.Info2, StringComparison.Ordinal) < 0
            && (job.Info2 ?? "").IndexOf(item.Info2, StringComparison.Ordinal) < 0)
        {
            ok = false;
        }

        if (item.Id == "C-EDGE")
        {
            var title = (job.CadTitle ?? "") + (job.Title ?? "");
            ok = title.IndexOf("压线图名", StringComparison.Ordinal) < 0;
            detail += " 压线文字不应进入图名";
        }

        if (item.Id == "N-OUT")
        {
            ok = hits.Count == 1 && (job.PaperName ?? "").IndexOf("A3", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        check(ok, item.Id + " " + item.Title, detail);
    }

    private static void AssertTitleCase(List<PlotJob> jobs, ScanCase item, Action<bool, string, string> check)
    {
        var hits = jobs.Where(j =>
                string.Equals(j.SpaceName, item.SpaceName, StringComparison.OrdinalIgnoreCase)
                && Contains(j, item.ProbeX, item.ProbeY))
            .ToList();
        if (item.Expect == "miss")
        {
            check(hits.Count == 0, item.Id + " " + item.Title, hits.Count == 0 ? "" : "空块被识别");
            return;
        }

        if (hits.Count == 0)
        {
            check(false, item.Id + " " + item.Title, "未扫到图框块");
            return;
        }

        var job = hits[0];
        var ok = true;
        if (!string.IsNullOrWhiteSpace(item.PaperHint)
            && (job.PaperName ?? "").IndexOf(item.PaperHint, StringComparison.OrdinalIgnoreCase) < 0)
        {
            ok = false;
        }

        if (!string.IsNullOrWhiteSpace(item.DrawingNumber)
            && (job.DrawingNumber ?? "").IndexOf(item.DrawingNumber, StringComparison.Ordinal) < 0)
        {
            ok = false;
        }

        if (!string.IsNullOrWhiteSpace(item.CadTitle)
            && (job.Title ?? "").IndexOf(item.CadTitle, StringComparison.Ordinal) < 0)
        {
            ok = false;
        }

        check(ok, item.Id + " " + item.Title,
            "paper=" + job.PaperName + " no=" + job.DrawingNumber + " title=" + job.Title + " block=" + job.BlockName);
    }

    private static void AssertSort(
        List<RectangleFrameScanner.Result> rect, ScanCaseCatalog catalog, Action<bool, string, string> check)
    {
        var jobs = new List<PlotJob>();
        foreach (var id in new[] { "S-A", "S-B", "S-C", "S-D", "S-E", "S-F" })
        {
            var item = catalog.Cases.First(c => c.Id == id);
            var hit = rect.FirstOrDefault(r => Contains(r, item.ProbeX, item.ProbeY));
            if (hit == null)
            {
                check(false, "排序网格缺失 " + id, "");
                return;
            }

            hit.Job.Title = id.Substring(2);
            jobs.Add(hit.Job);
        }

        var expected = new[] { "ABCDEF", "CBAFED", "DEFABC", "FEDCBA", "ADBECF", "CFBEAD", "DAEBFC", "FCEBDA" };
        for (var i = 0; i < 8; i++)
        {
            var order = new SpatialOrder(i >= 4, (i & 1) != 0, (i & 2) != 0);
            var names = string.Concat(SpatialSorter.SortByLayout(jobs.AsEnumerable().Reverse().ToList(), order).Select(j => j.Title));
            check(names == expected[i], "八种位置排序 " + order, names);
        }
    }

    private static void AssertUcsAndSidecar(Document doc, string outputDir, Action<bool, string, string> check)
    {
        var previous = doc.Editor.CurrentUserCoordinateSystem;
        try
        {
            doc.Editor.CurrentUserCoordinateSystem = AllScanCasesGenerator.CreateRotatedUcs(AllScanCasesGenerator.UcsAngleDegrees);
            var current = RectangleFrameScanner.ScanScope(
                doc, TitleBlockScanScope.ModelSpace, 1.0, true);
            AssertUcsJobs(current, "当前文档", check);

            var dwgPath = Path.Combine(outputDir, "all_scan_cases_ucs.dwg");
            using var side = new Database(false, true);
            side.ReadDwgFile(dwgPath, FileOpenMode.OpenForReadAndAllShare, true, "");
            var sidecar = RectangleFrameScanner.ScanDatabase(
                side, dwgPath, TitleBlockScanScope.ModelSpace, null, 1.0, true);
            AssertUcsJobs(sidecar, "侧载", check);

            var currentAligned = FindNear(current, catalogProbeAligned());
            var sideAligned = FindNear(sidecar, catalogProbeAligned());
            if (currentAligned != null && sideAligned != null
                && currentAligned.CornerPoints is { Length: >= 8 } a
                && sideAligned.CornerPoints is { Length: >= 8 } b)
            {
                var same = true;
                for (var i = 0; i < 8; i++)
                {
                    if (Math.Abs(a[i] - b[i]) > 1.0)
                    {
                        same = false;
                    }
                }

                check(same, "当前文档与侧载 UCS 平行图框角点一致", "");
            }
            else
            {
                check(false, "当前文档与侧载 UCS 平行图框角点一致", "缺少角点");
            }
        }
        finally
        {
            doc.Editor.CurrentUserCoordinateSystem = previous;
        }
    }

    private static (double X, double Y) catalogProbeAligned()
    {
        const double y = 46000;
        var p = Rotate(210, 148.5, 0, y, AllScanCasesGenerator.UcsAngleDegrees);
        return p;
    }

    private static void AssertUcsJobs(List<RectangleFrameScanner.Result> results, string path, Action<bool, string, string> check)
    {
        const double y = 46000;
        var alignedProbe = Rotate(210, 148.5, 0, y, AllScanCasesGenerator.UcsAngleDegrees);
        var aligned = FindNear(results, alignedProbe);
        var skewed = FindNear(results, (700 + 210, y + 148.5));
        var mirrored = FindNear(results, (1300 - 210, y + 148.5));
        check(aligned != null, path + " 扫到 UCS 平行图框", "");
        check(skewed != null, path + " 扫到与 UCS 不平行图框", "");
        check(mirrored != null, path + " 扫到镜像图框", "");
        if (aligned != null)
        {
            check(aligned.Job.UsesUserCoordinateSystem, path + " UCS 平行图框写入 UCS 范围",
                "UsesUcs=" + aligned.Job.UsesUserCoordinateSystem);
            check(aligned.CornerPoints is { Length: >= 8 }, path + " UCS 平行图框保留四角", "");
        }

        if (skewed != null)
        {
            check(!skewed.Job.UsesUserCoordinateSystem, path + " 斜图框不套 UCS 外接框",
                "UsesUcs=" + skewed.Job.UsesUserCoordinateSystem);
        }
    }

    private static RectangleFrameScanner.Result? FindNear(List<RectangleFrameScanner.Result> results, (double X, double Y) probe)
    {
        return results.FirstOrDefault(r => Contains(r, probe.X, probe.Y));
    }

    private static bool Contains(RectangleFrameScanner.Result result, double x, double y) => Contains(result.Job, x, y);

    private static bool Contains(PlotJob job, double x, double y)
    {
        const double pad = 2;
        return x >= job.MinX - pad && x <= job.MaxX + pad && y >= job.MinY - pad && y <= job.MaxY + pad;
    }

    private static TitleBlockLibrary CreateLibrary()
    {
        return new TitleBlockLibrary
        {
            Blocks =
            {
                new TitleBlockDefinition
                {
                    BlockName = AllScanCasesGenerator.TitleBlockName,
                    CoordinateMode = "Local",
                    HasPrintRegion = true,
                    PaperName = "A3",
                    PaperWidthMm = 420,
                    PaperHeightMm = 297,
                    PrintRegion = LocalRectangle.FromPoints(0, 0, 420, 297),
                    TitleRegion = LocalRectangle.FromPoints(240, 8, 310, 28),
                    DrawingNumberRegion = LocalRectangle.FromPoints(320, 28, 410, 48),
                    Info1Region = LocalRectangle.FromPoints(240, 48, 310, 68),
                    Info2Region = LocalRectangle.FromPoints(320, 48, 410, 68)
                }
            }
        };
    }

    private static ThreePointDefinition CreateThreePointDefinition()
    {
        return new ThreePointDefinition
        {
            Name = "综合三点",
            AllowMirror = true,
            Anchors =
            {
                new ThreePointAnchor { Text = "规格", X = 30, Y = 20, Height = 2.5 },
                new ThreePointAnchor { Text = "设计阶段", X = 80, Y = 40, Height = 2.5 },
                new ThreePointAnchor { Text = "出图专用章", X = 30, Y = 250, Height = 2.5 }
            },
            Fields =
            {
                [ThreePointFieldKeys.DrawingNumber] = LocalRectangle.FromPoints(290, 18, 340, 34),
                [ThreePointFieldKeys.Title] = LocalRectangle.FromPoints(230, 72, 340, 96),
                [ThreePointFieldKeys.Scale] = LocalRectangle.FromPoints(190, 18, 230, 34)
            }
        };
    }

    private static void WriteTestSettings()
    {
        var settings = AppSettingsStore.Load();
        settings.RecognizeFourLineRectangleFrames = true;
        settings.RecognizeTitleByDominantFrameMode = true;
        settings.TitleBlockTagDrawingNumber = "图号";
        settings.TitleBlockTagTitle = "图名";
        settings.TitleBlockTagInfo1 = "信息1";
        settings.TitleBlockTagInfo2 = "信息2";
        AppSettingsStore.Save(settings);
    }

    private static SettingsBackup BackupSettings()
    {
        var backup = new SettingsBackup();
        backup.LibraryPath = TitleBlockLibraryStore.DefaultPath;
        backup.SettingsPath = AppSettingsStore.Path;
        if (File.Exists(backup.LibraryPath))
        {
            backup.LibraryCopy = backup.LibraryPath + ".framescan.bak";
            File.Copy(backup.LibraryPath, backup.LibraryCopy, true);
        }

        if (File.Exists(backup.SettingsPath))
        {
            backup.SettingsCopy = backup.SettingsPath + ".framescan.bak";
            File.Copy(backup.SettingsPath, backup.SettingsCopy, true);
        }

        return backup;
    }

    private static void RestoreSettings(SettingsBackup backup)
    {
        try
        {
            if (backup.LibraryCopy != null && File.Exists(backup.LibraryCopy))
            {
                File.Copy(backup.LibraryCopy, backup.LibraryPath, true);
                File.Delete(backup.LibraryCopy);
            }
            else if (File.Exists(backup.LibraryPath) && backup.LibraryCopy == null)
            {
                File.Delete(backup.LibraryPath);
            }

            if (backup.SettingsCopy != null && File.Exists(backup.SettingsCopy))
            {
                File.Copy(backup.SettingsCopy, backup.SettingsPath, true);
                File.Delete(backup.SettingsCopy);
            }
        }
        catch
        {
        }
    }

    private static (double X, double Y) Rotate(double x, double y, double ox, double oy, double degrees)
    {
        var rad = degrees * Math.PI / 180.0;
        var dx = x;
        var dy = y;
        return (ox + dx * Math.Cos(rad) - dy * Math.Sin(rad), oy + dx * Math.Sin(rad) + dy * Math.Cos(rad));
    }

    private sealed class SettingsBackup
    {
        public string LibraryPath { get; set; } = "";
        public string SettingsPath { get; set; } = "";
        public string? LibraryCopy { get; set; }
        public string? SettingsCopy { get; set; }
    }
}
