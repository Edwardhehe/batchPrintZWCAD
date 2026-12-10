using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
#if AUTOCAD
using Autodesk.AutoCAD.ApplicationServices;
#else
using ZwSoft.ZwCAD.ApplicationServices;
#endif

namespace ZwcadBatchPlot;

/// <summary>
/// 双格式输出的附件部分：PDF+DWF 再出一份同名 DWF，PDF+DXF 按图框导出同名 DXF。
/// 附件一律按「最终 PDF 路径换扩展名」定位，因此与合并 PDF 的临时目录、信息1 分文件夹等路径策略互不干扰；
/// 失败只作为提示汇总，不影响已经出好的 PDF。
/// </summary>
public static class DualFormatOutput
{
    /// <summary>PDF+DWF：同一批图纸按 DWF 绘图仪再出一次，文件名同 PDF、扩展名改 .dwf。</summary>
    public static List<string> ExportDwf(
        IReadOnlyList<PlotJob> jobs,
        IReadOnlyDictionary<PlotJob, string> primaryPaths,
        string dwfDevice,
        string styleSheet,
        Document document,
        AppSettings settings,
        Action<PlotJob>? beforeJob,
        CancellationToken cancellationToken)
    {
        var failures = new List<string>();
        if (jobs == null || jobs.Count == 0)
        {
            return failures;
        }

        if (string.IsNullOrWhiteSpace(dwfDevice))
        {
            failures.Add("PDF+DWF 需要 DWF 绘图仪，但当前 CAD 未找到可用设备，未输出 DWF。");
            return failures;
        }

        var previousPaths = jobs.ToDictionary(job => job, job => job.OutputPath);
        // PDF 那一遍已经盖过章。DWF 不是 PDF，再走盖章只会给每张图追加「未盖章」。
        var plotSignature = settings.PlotSignatureEnabled;
        var plotStamp = settings.PlotStampEnabled;
        var plotQrCode = settings.PlotQrCodeEnabled;
        settings.PlotSignatureEnabled = false;
        settings.PlotStampEnabled = false;
        settings.PlotQrCodeEnabled = false;
        try
        {
            foreach (var job in jobs)
            {
                job.OutputPath = ResolveCompanionPath(primaryPaths, job, ".dwf");
            }

            var results = PdfRasterExport.PlotMany(
                jobs,
                dwfDevice,
                styleSheet,
                document,
                settings,
                beforeJob,
                cancellationToken);
            foreach (var result in results.Where(result => !result.Succeeded))
            {
                failures.Add($"{Describe(result.Job, primaryPaths)}: DWF 输出失败：{result.Error?.Message}");
            }
        }
        finally
        {
            settings.PlotSignatureEnabled = plotSignature;
            settings.PlotStampEnabled = plotStamp;
            settings.PlotQrCodeEnabled = plotQrCode;
            foreach (var pair in previousPaths)
            {
                pair.Key.OutputPath = pair.Value;
            }
        }

        return failures;
    }

    /// <summary>PDF+DXF：按图框把每张图拆成独立 DXF，文件名同 PDF、扩展名改 .dxf。</summary>
    public static List<string> ExportDxf(
        IReadOnlyList<PlotJob> jobs,
        IReadOnlyDictionary<PlotJob, string> primaryPaths,
        Document document,
        AppSettings settings,
        Action<PlotJob>? beforeJob,
        CancellationToken cancellationToken)
    {
        var failures = new List<string>();
        if (jobs == null || jobs.Count == 0)
        {
            return failures;
        }

        var results = DxfExportService.ExportMany(
            jobs,
            document,
            settings,
            job => ResolveCompanionPath(primaryPaths, job, ".dxf"),
            beforeJob,
            cancellationToken);
        foreach (var result in results.Where(result => result.Error != null))
        {
            failures.Add($"{Describe(result.Job, primaryPaths)}: DXF 输出失败：{result.Error!.Message}");
        }

        return failures;
    }

    private static string ResolveCompanionPath(
        IReadOnlyDictionary<PlotJob, string> primaryPaths,
        PlotJob job,
        string extension)
    {
        var primary = primaryPaths != null && primaryPaths.TryGetValue(job, out var path) && !string.IsNullOrWhiteSpace(path)
            ? path
            : job.OutputPath;
        if (string.IsNullOrWhiteSpace(primary))
        {
            throw new InvalidOperationException(
                $"图纸“{job.DrawingNumber}_{job.Title}”没有可用的主输出路径，无法生成 {extension} 附件。");
        }

        return Path.ChangeExtension(primary, extension);
    }

    private static string Describe(PlotJob job, IReadOnlyDictionary<PlotJob, string> primaryPaths)
    {
        var primary = primaryPaths != null && primaryPaths.TryGetValue(job, out var path) ? path : job.OutputPath;
        var name = string.IsNullOrWhiteSpace(primary) ? $"{job.DrawingNumber}_{job.Title}" : Path.GetFileName(primary);
        return string.IsNullOrWhiteSpace(name) ? "未命名图纸" : name;
    }
}
