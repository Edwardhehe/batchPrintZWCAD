using System;
using System.IO;
using System.Text;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;

/// <summary>
/// 在空白图中 NETLOAD 本测试 DLL，执行 LA_TEST_FRAME_SCAN_ALL。
/// 生成 all_scan_cases.dwg 后立刻调用真实扫描器做全面断言。
/// </summary>
public static class FrameScanAllCasesSelfCheck
{
    /// <summary>生成综合样图并扫描断言。</summary>
    [CommandMethod("LA_TEST_FRAME_SCAN_ALL")]
    public static void Run()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        var outputDir = ResolveOutputDirectory();
        Directory.CreateDirectory(outputDir);
        var logPath = Path.Combine(outputDir, "frame_scan_all_cases.log");
        var dwgPath = Path.Combine(outputDir, "all_scan_cases.dwg");
        var ucsPath = Path.Combine(outputDir, "all_scan_cases_ucs.dwg");
        var log = new StringBuilder();

        void Write(string line)
        {
            log.AppendLine(line);
            doc.Editor.WriteMessage("\n" + line);
        }

        try
        {
            Write("OUTPUT_DIR=" + outputDir);
            var catalog = AllScanCasesGenerator.Build(doc.Database);
            doc.Database.SaveAs(dwgPath, DwgVersion.Current);
            Write("DWG=" + dwgPath);

            var previousUcs = doc.Editor.CurrentUserCoordinateSystem;
            try
            {
                doc.Editor.CurrentUserCoordinateSystem =
                    AllScanCasesGenerator.CreateRotatedUcs(AllScanCasesGenerator.UcsAngleDegrees);
                doc.Database.SaveAs(ucsPath, DwgVersion.Current);
                Write("UCS_DWG=" + ucsPath);
            }
            finally
            {
                doc.Editor.CurrentUserCoordinateSystem = previousUcs;
            }

            Write("CASE_COUNT=" + catalog.Cases.Count);
            var failures = AllScanCasesAssertions.Run(doc, catalog, outputDir, Write);
            Write("FRAME_SCAN_FAILURES=" + failures);
            Write(failures == 0 ? "FRAME_SCAN_ALL_PASS" : "FRAME_SCAN_ALL_FAIL");
        }
        catch (System.Exception ex)
        {
            Write("FRAME_SCAN_ALL_FAIL " + ex);
            Write("FRAME_SCAN_FAILURES=999");
        }

        File.WriteAllText(logPath, log.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Write("LOG=" + logPath);
    }

    /// <summary>只生成综合 DWG，不跑断言，便于在 CAD 里打开核对。</summary>
    [CommandMethod("LA_GENERATE_ALL_SCAN_CASES")]
    public static void GenerateOnly()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        var outputDir = ResolveOutputDirectory();
        Directory.CreateDirectory(outputDir);
        AllScanCasesGenerator.Build(doc.Database);
        var dwgPath = Path.Combine(outputDir, "all_scan_cases.dwg");
        doc.Database.SaveAs(dwgPath, DwgVersion.Current);
        doc.Editor.WriteMessage("\nDWG=" + dwgPath + "\n");
    }

    /// <summary>优先使用环境变量 FRAME_SCAN_OUT，否则写到测试目录 out。</summary>
    private static string ResolveOutputDirectory()
    {
        var fromEnv = Environment.GetEnvironmentVariable("FRAME_SCAN_OUT");
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return Path.GetFullPath(fromEnv);
        }

        var repo = FindRepoRoot();
        if (repo != null)
        {
            return Path.Combine(repo, "tests", "FrameScanAllCasesSelfCheck", "out");
        }

        return Path.Combine(Path.GetTempPath(), "FrameScanAllCases");
    }

    /// <summary>从当前目录向上查找解决方案。</summary>
    private static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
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
}
