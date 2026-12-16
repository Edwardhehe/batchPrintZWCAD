using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Autodesk.AutoCAD.Runtime;
using Newtonsoft.Json;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using ZwcadBatchPlot;

public static class PrintOrderSelfCheck
{
    private static List<PlotJob> Grid() => Enumerable.Range(0, 6).Select(i => new PlotJob
    {
        Title = ((char)('A' + i)).ToString(), DrawingNumber = (6 - i).ToString(),
        MinX = 100 * (i % 3), MaxX = 100 * (i % 3) + 90,
        MinY = 100 * (1 - i / 3), MaxY = 100 * (1 - i / 3) + 80
    }).ToList();

    private static string Names(IEnumerable<PlotJob> jobs) => string.Concat(jobs.Select(j => j.Title));

    private static void Check(bool ok, string test)
    {
        if (!ok) throw new InvalidOperationException(test);
    }

    [CommandMethod("LA_TEST_PRINT_ORDER")]
    public static void TestOrder()
    {
        var ed = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument.Editor;
        try
        {
            RunChecks();
            ed.WriteMessage("\nWPF_SORT_PDF_PASS\n");
        }
        catch (System.Exception ex) { ed.WriteMessage("\nWPF_SORT_PDF_FAIL " + ex + "\n"); }
    }

    // 在 STA 线程运行，可单独检查 WPF、排序、配置迁移和 PDF。
    public static void RunChecks()
    {
        var jobs = Grid();
        var expected = new[] { "ABCDEF", "CBAFED", "DEFABC", "FEDCBA",
                               "ADBECF", "CFBEAD", "DAEBFC", "FCEBDA" };
        var control = new SortOrderControl(default, TitleBlockSortMode.Spatial, false);
        RadioButton Radio(string name) => (RadioButton)control.FindName(name);
        for (int i = 0; i < 8; i++)
        {
            var columns = i >= 4;
            var rtl = (i & 1) != 0;
            var up = (i & 2) != 0;
            var order = new SpatialOrder(columns, rtl, up);
            var sorted = SpatialSorter.SortByLayout(jobs.AsEnumerable().Reverse().ToList(), order);
            Check(Names(sorted) == expected[i], "sort " + order);
            Radio(columns ? (rtl ? "Left" : "Right") : (up ? "Up" : "Down")).IsChecked = true;
            Radio((columns ? up : rtl) ? "Backward" : "Forward").IsChecked = true;
            Check(control.Order.Equals(order), "directions " + order);
            var preview = (UniformGrid)control.FindName("PreviewGrid");
            var labels = preview.Children.Cast<Border>().Select(b => ((TextBlock)b.Child).Text);
            Check(labels.SequenceEqual(jobs.Select(j => (sorted.IndexOf(j) + 1).ToString())), "preview " + order);
            var json = JsonConvert.SerializeObject(new AppSettings { PrintOrder = order });
            Check(JsonConvert.DeserializeObject<AppSettings>(json)!.PrintOrder.Equals(order), "saved order");
        }
        Radio("ByPick").IsChecked = true;
        Check(control.PickRequested && ((FrameworkElement)control.FindName("PickPanel")).Visibility == Visibility.Visible,
            "selection mode");
        Radio("ByNumber").IsChecked = true;
        Check(!control.PickRequested && control.SortMode == TitleBlockSortMode.DrawingNumber, "number mode");
        var old = JsonConvert.DeserializeObject<AppSettings>("{\"SortOrderHorizontalFirst\":true}")!;
        Check(Names(SpatialSorter.Sort(jobs, old.PrintOrder)) == "ADBECF" && old.RectangleBatchSortMode == null,
            "legacy settings");
        jobs[0].MinY = 75;
        jobs[0].MaxX = 98;
        Check(Names(SpatialSorter.Sort(jobs, new SpatialOrder(false, true, true))) == "FEDCBA", "mixed sizes");
        jobs[0].SpaceName = "Layout1";
        jobs[0].LayoutTabOrder = 1;
        Check(Names(SpatialSorter.SortByLayout(jobs, new SpatialOrder(false, true, true))) == "AFEDCB", "layout priority");
        foreach (var job in jobs)
        {
            job.UsesUserCoordinateSystem = true;
            job.UcsMinX = -job.MaxX;
            job.UcsMaxX = -job.MinX;
            job.UcsMinY = job.MinY;
            job.UcsMaxY = job.MaxY;
        }
        Check(Names(SpatialSorter.Sort(jobs, default(SpatialOrder))) == "CBAFED", "UCS");
        const string manual = "EAFCDB";
        foreach (var job in jobs)
        {
            job.PickSequence = manual.IndexOf(job.Title[0]) + 1;
            job.DrawingNumber = job.Title;
        }
        var picked = SpatialSorter.SortPicked(jobs, j => j)!;
        Check(Names(picked) == manual, "manual order after title recognition");
        CheckPdf(picked);
        jobs.RemoveAt(0);
        Check(Names(SpatialSorter.SortPicked(jobs, j => j)!) == "EFCDB", "manual order after delete");
        jobs.Add(new PlotJob());
        Check(SpatialSorter.SortPicked(jobs, j => j) == null && jobs.All(j => j.PickSequence == 0),
            "new scan restores automatic order");
    }

    private static void CheckPdf(List<PlotJob> jobs)
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        try
        {
            var inputs = new List<PdfMergeInput>();
            foreach (var job in jobs)
            {
                var path = Path.Combine(dir.FullName, job.Title + ".pdf");
                using var pdf = new PdfDocument();
                pdf.AddPage().Width = 300 + job.Title[0];
                pdf.Save(path);
                inputs.Add(new PdfMergeInput(path, job.Title));
            }
            var plan = PdfMergePlanner.Plan(jobs, inputs, PlotMergeMode.All, _ => dir.FullName, _ => "",
                Path.Combine(dir.FullName, "merged.pdf"), false).Single();
            PdfDocumentService.Merge(plan.Inputs, plan.OutputPath, true);
            using var merged = PdfReader.Open(plan.OutputPath, PdfDocumentOpenMode.Import);
            var widths = Enumerable.Range(0, merged.PageCount).Select(i => merged.Pages[i].Width.Point);
            Check(widths.SequenceEqual(jobs.Select(j => 300d + j.Title[0])), "PDF page order");
        }
        finally { dir.Delete(true); }
    }

    // 空白模型空间 NETLOAD 本测试 DLL，运行 LA_TEST_PICK_ORDER，依次输入下列点和关键字。
    // 150,40  150,40  400,40  150,140  U  50,140  250,40  250,140  50,40  150,140  回车
    [CommandMethod("LA_TEST_PICK_ORDER")]
    public static void TestPicking()
    {
        var editor = Autodesk.AutoCAD.ApplicationServices.Core.Application.DocumentManager.MdiActiveDocument.Editor;
        var picker = typeof(SpatialSorter).Assembly.GetType("ZwcadBatchPlot.FrameOrderPicker", true)!;
        var prompt = picker.GetMethod("Prompt")!.MakeGenericMethod(typeof(PlotJob));
        var jobs = Grid();
        var picked = (List<PlotJob>?)prompt.Invoke(null, new object[] { editor, jobs, new Func<PlotJob, PlotJob>(j => j) });
        var ok = picked != null && Names(picked) == "EAFCDB"
            && picked.Select(j => j.PickSequence).SequenceEqual(Enumerable.Range(1, 6));
        editor.WriteMessage(ok ? "\nPICK_ORDER_PASS\n" : "\nPICK_ORDER_FAIL\n");
    }
}
