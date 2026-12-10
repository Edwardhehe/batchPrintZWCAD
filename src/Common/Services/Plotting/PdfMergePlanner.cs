using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ZwcadBatchPlot;

/// <summary>
/// 按「合并方式」把本批 PDF 拆成若干合并计划：
/// 全部合并 = 1 个 PDF；按文件合并 = 每个源 DWG 一个；按文件夹合并 = 每个输出文件夹一个。
/// 每组内部仍可再按纸张大小细分（交给 <see cref="PdfDocumentService.PlanMerges"/>），
/// 输出名统一为「分组名_合并.pdf」，并与已有文件和本批其它组避让。
/// </summary>
public static class PdfMergePlanner
{
    private sealed class MergeGroup
    {
        public string Directory { get; set; } = "";
        public string Stem { get; set; } = "";
        public List<PdfMergeInput> Inputs { get; } = new();
    }

    /// <summary>
    /// jobs 与 inputs 必须一一对应（调用方按同一清单顺序构造）。
    /// </summary>
    /// <param name="mode">合并方式；<see cref="PlotMergeMode.All"/> 时完全走原有单文件合并计划。</param>
    /// <param name="getOutputDirectory">
    /// 取某张图的正式输出目录（已含保存路径模式与信息1路由）。
    /// 合并且不保留单页时，job.OutputPath 会被改到临时目录，分组和落盘都不能用它。
    /// </param>
    /// <param name="getSourcePath">取某张图所属源 DWG 路径，用于「按文件合并」分组。</param>
    /// <param name="allOutputPath">「全部合并」时的目标文件路径。</param>
    public static IReadOnlyList<PdfMergePlan> Plan(
        IReadOnlyList<PlotJob> jobs,
        IReadOnlyList<PdfMergeInput> inputs,
        PlotMergeMode mode,
        Func<PlotJob, string> getOutputDirectory,
        Func<PlotJob, string> getSourcePath,
        string allOutputPath,
        bool groupByPaperSize)
    {
        if (jobs == null || inputs == null || jobs.Count == 0)
        {
            throw new InvalidOperationException("没有可合并的 PDF 文件。");
        }

        if (jobs.Count != inputs.Count)
        {
            throw new InvalidOperationException("合并计划的任务数与 PDF 数不一致。");
        }

        if (mode == PlotMergeMode.All)
        {
            // 合并 PDF 始终避开已有文件（已存在则加 _1、_2…），不再覆盖上一次的合并结果。
            return PdfDocumentService.PlanMerges(inputs, allOutputPath, groupByPaperSize, avoidExistingFiles: true);
        }

        var groups = new List<MergeGroup>();
        var lookup = new Dictionary<string, MergeGroup>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < jobs.Count; index++)
        {
            var job = jobs[index];
            var directory = ResolveDirectory(job, getOutputDirectory);
            var key = mode == PlotMergeMode.BySourceFile
                ? ResolveSourceKey(job, getSourcePath)
                : directory;
            if (!lookup.TryGetValue(key, out var group))
            {
                // 「按文件合并」用源图名，「按文件夹合并」用末级文件夹名，最后统一加「_合并」。
                var stem = mode == PlotMergeMode.BySourceFile
                    ? (string.IsNullOrWhiteSpace(key)
                        ? "合并图纸"
                        : FileNameSanitizer.Clean(Path.GetFileNameWithoutExtension(key)))
                    : FileNameSanitizer.Clean(Path.GetFileName(
                        directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
                group = new MergeGroup { Directory = directory, Stem = stem };
                lookup[key] = group;
                groups.Add(group);
            }

            group.Inputs.Add(inputs[index]);
        }

        var plans = new List<PdfMergePlan>();
        // 指定文件夹模式下不同源图可能落到同一目录，必须用整批共享的预占集合避免两个组合并成同一个名字。
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            var basePath = FileNameSanitizer.MakeUnique(
                group.Directory,
                group.Stem + "_合并",
                reserved,
                avoidExistingFile: true,
                extension: ".pdf",
                createDirectory: false);
            foreach (var plan in PdfDocumentService.PlanMerges(group.Inputs, basePath, groupByPaperSize, avoidExistingFiles: true))
            {
                reserved.Add(plan.OutputPath);
                plans.Add(plan);
            }
        }

        return plans;
    }

    /// <summary>
    /// 正式输出目录。合并且不保留单页时 job.OutputPath 指向临时目录，
    /// 用它做分组键或合并落盘，合并 PDF 会在打印结束时被删掉。
    /// </summary>
    private static string ResolveDirectory(PlotJob job, Func<PlotJob, string> getOutputDirectory)
    {
        var directory = getOutputDirectory(job);
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Path.GetDirectoryName(job.OutputPath ?? "");
        }

        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException(
                $"图纸“{job.DrawingNumber}_{job.Title}”没有可用的输出目录，无法按文件夹合并。");
        }

        return Path.GetFullPath(directory);
    }

    private static string ResolveSourceKey(PlotJob job, Func<PlotJob, string> getSourcePath)
    {
        var source = (getSourcePath(job) ?? "").Trim();
        if (string.IsNullOrWhiteSpace(source))
        {
            // 当前图未保存：仍归为同一组，名字回落到默认「合并图纸_合并.pdf」。
            return "";
        }

        try
        {
            return Path.GetFullPath(source);
        }
        catch
        {
            return source;
        }
    }
}
