using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ZwcadBatchPlot;

/// <summary>
/// 批量 DWG 拆图路径规划与冲突守卫（不依赖 CAD 宿主类型，便于离线自检）。
/// 在写出第一份文件前，用整批所有源 DWG 路径校验并保护全部目标路径。
/// </summary>
internal static class DwgSplitBatchPathGuard
{
    internal static HashSet<string> CollectBatchSourcePaths(
        IReadOnlyList<PlotJob> jobs,
        string? currentDocumentPath)
    {
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalizedCurrent = NormalizePathKeyOrEmpty(currentDocumentPath);
        foreach (var job in jobs)
        {
            if (job == null)
            {
                continue;
            }

            var requested = NormalizePathKeyOrEmpty(job.SourceFile);
            var resolved = !string.IsNullOrWhiteSpace(requested)
                ? requested
                : normalizedCurrent;
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                sources.Add(resolved);
            }
        }

        return sources;
    }

    internal static Dictionary<PlotJob, string> PlanBatchOutputPaths(
        IReadOnlyList<PlotJob> jobs,
        string? currentDocumentPath,
        Func<PlotJob, string> resolveSourcePath,
        AppSettings settings,
        bool createDirectories,
        string? customOutputDirectory,
        string? sourceSubfolder,
        IReadOnlyDictionary<PlotJob, string>? explicitOutputPaths,
        ISet<string>? batchSourcePaths = null)
    {
        var sources = new HashSet<string>(
            batchSourcePaths ?? CollectBatchSourcePaths(jobs, currentDocumentPath),
            StringComparer.OrdinalIgnoreCase);
        var outputPaths = explicitOutputPaths == null
            ? BuildOutputPaths(
                jobs,
                currentDocumentPath,
                resolveSourcePath,
                settings,
                createDirectories,
                customOutputDirectory,
                sourceSubfolder,
                sources)
            : ResolveExplicitOutputPaths(jobs, explicitOutputPaths, sources);

        ValidateBatchOutputPaths(jobs, outputPaths, sources);
        return outputPaths;
    }

    internal static Dictionary<PlotJob, string> BuildOutputPaths(
        IReadOnlyList<PlotJob> jobs,
        string? currentDocumentPath,
        Func<PlotJob, string> resolveSourcePath,
        AppSettings settings,
        bool createDirectories = false,
        string? customOutputDirectory = null,
        string? sourceSubfolder = null,
        ISet<string>? extraSourcePaths = null)
    {
        var outputPaths = new Dictionary<PlotJob, string>();
        var batchSourcePaths = CollectBatchSourcePaths(jobs, currentDocumentPath);
        if (extraSourcePaths != null)
        {
            foreach (var source in extraSourcePaths)
            {
                var normalized = NormalizePathKeyOrEmpty(source);
                if (!string.IsNullOrWhiteSpace(normalized))
                {
                    batchSourcePaths.Add(normalized);
                }
            }
        }

        var sequenceDigits = FileNameSanitizer.ResolveSequenceDigits(
            settings.AutoFileNameSequenceDigits,
            settings.FileNameSequenceDigits,
            settings.FileNameSequenceStartNumber,
            jobs.Count);
        var sequenceNumbers = jobs
            .Select((job, index) => new { Job = job, Number = settings.FileNameSequenceStartNumber + index })
            .ToDictionary(x => x.Job, x => x.Number);
        var requests = new List<BatchFileNameRequest>(jobs.Count);
        foreach (var job in jobs)
        {
            var sourceFile = resolveSourcePath(job);
            var normalizedSource = NormalizePathKeyOrEmpty(sourceFile);
            if (!string.IsNullOrWhiteSpace(normalizedSource))
            {
                batchSourcePaths.Add(normalizedSource);
            }

            requests.Add(BuildOutputRequest(
                job,
                sourceFile,
                settings,
                sequenceNumbers[job],
                sequenceDigits,
                customOutputDirectory,
                sourceSubfolder));
        }

        // 整批一次性命名：预占整批所有源 DWG 路径，避免自动命名在覆盖模式下撞上本批任何源图；
        // 本批重名的输出全部从 _1 起编号，唯一名称不加后缀。
        var reservedPaths = new HashSet<string>(batchSourcePaths, StringComparer.OrdinalIgnoreCase);
        var paths = FileNameSanitizer.MakeUniqueBatch(
            requests,
            reservedPaths: reservedPaths,
            settings.AddSequenceWhenPdfExists,
            ".dwg",
            createDirectories);
        for (var index = 0; index < jobs.Count; index++)
        {
            outputPaths[jobs[index]] = NormalizeRequiredOutputPath(paths[index]);
        }

        ValidateBatchOutputPaths(jobs, outputPaths, batchSourcePaths);
        return outputPaths;
    }

    internal static Dictionary<PlotJob, string> ResolveExplicitOutputPaths(
        IReadOnlyList<PlotJob> jobs,
        IReadOnlyDictionary<PlotJob, string> explicitOutputPaths,
        ISet<string> batchSourcePaths)
    {
        var result = new Dictionary<PlotJob, string>();
        var reservedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var job in jobs)
        {
            if (!explicitOutputPaths.TryGetValue(job, out var outputPath)
                || string.IsNullOrWhiteSpace(outputPath))
            {
                throw new InvalidOperationException(
                    $"拆图任务“{job.DrawingNumber}_{job.Title}”没有有效输出路径。");
            }

            var normalizedPath = NormalizeRequiredOutputPath(outputPath);
            EnsureNotBatchSourcePath(batchSourcePaths, normalizedPath);
            if (!reservedPaths.Add(normalizedPath))
            {
                throw new InvalidOperationException("多个拆图任务不能使用同一输出路径: " + normalizedPath);
            }

            result[job] = normalizedPath;
        }

        return result;
    }

    internal static void ValidateBatchOutputPaths(
        IReadOnlyList<PlotJob> jobs,
        IReadOnlyDictionary<PlotJob, string> outputPaths,
        ISet<string> batchSourcePaths)
    {
        var seenOutputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var job in jobs)
        {
            if (!outputPaths.TryGetValue(job, out var outputPath)
                || string.IsNullOrWhiteSpace(outputPath))
            {
                throw new InvalidOperationException(
                    $"拆图任务“{job.DrawingNumber}_{job.Title}”没有有效输出路径。");
            }

            var normalizedPath = NormalizeRequiredOutputPath(outputPath);
            EnsureNotBatchSourcePath(batchSourcePaths, normalizedPath);
            if (!seenOutputs.Add(normalizedPath))
            {
                throw new InvalidOperationException("多个拆图任务不能使用同一输出路径: " + normalizedPath);
            }
        }
    }

    internal static void EnsureNotBatchSourcePath(ISet<string> batchSourcePaths, string outputPath)
    {
        if (batchSourcePaths.Count == 0)
        {
            return;
        }

        var normalizedOutput = NormalizePathKey(outputPath);
        if (batchSourcePaths.Contains(normalizedOutput))
        {
            throw new InvalidOperationException("拆图输出路径不能与本批源 DWG 相同: " + normalizedOutput);
        }
    }

    internal static string NormalizeRequiredOutputPath(string outputPath)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new InvalidOperationException("拆图输出路径不能为空。");
        }

        var fullPath = NormalizePathKey(outputPath);
        if (!string.Equals(Path.GetExtension(fullPath), ".dwg", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("拆图输出文件必须使用 .dwg 扩展名: " + fullPath);
        }

        return fullPath;
    }

    internal static string NormalizePathKey(string path)
    {
        return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    internal static string NormalizePathKeyOrEmpty(string? path)
    {
        return string.IsNullOrWhiteSpace(path) ? "" : NormalizePathKey(path!);
    }

    internal static bool PathsEqual(string left, string right)
    {
        return string.Equals(
            NormalizePathKey(left),
            NormalizePathKey(right),
            StringComparison.OrdinalIgnoreCase);
    }

    private static BatchFileNameRequest BuildOutputRequest(
        PlotJob job,
        string sourceFile,
        AppSettings settings,
        int sequenceNumber,
        int sequenceDigits,
        string? customOutputDirectory,
        string? sourceSubfolder)
    {
        var sourceDirectory = string.IsNullOrWhiteSpace(sourceFile)
            ? ""
            : Path.GetDirectoryName(sourceFile) ?? "";
        if (string.IsNullOrWhiteSpace(customOutputDirectory)
            && string.IsNullOrWhiteSpace(sourceDirectory))
        {
            throw new InvalidOperationException("当前图纸尚未保存，请指定拆图输出目录。");
        }

        string directory;
        if (!string.IsNullOrWhiteSpace(customOutputDirectory))
        {
            directory = Path.GetFullPath(customOutputDirectory!);
        }
        else if (string.IsNullOrWhiteSpace(sourceSubfolder))
        {
            directory = Path.GetFullPath(sourceDirectory);
        }
        else
        {
            directory = Path.GetFullPath(Path.Combine(sourceDirectory, FileNameSanitizer.Clean(sourceSubfolder!)));
        }

        var baseName = FileNameSanitizer.FormatFileNamePattern(
            settings.PdfFileNamePattern,
            job,
            sequenceNumber,
            sequenceDigits,
            settings.LongPaperNameFormat,
            settings.LongPaperSnapToleranceMm);
        return new BatchFileNameRequest(directory, baseName);
    }
}
