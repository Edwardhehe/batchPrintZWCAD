using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ZwcadBatchPlot;

/// <summary>
/// [二开-B] 图框「信息1」分组辅助类（本次二次开发新增，独立于原版核心逻辑）。
/// 提供三项能力：
///   1. 保存目录的 $(信息1) 等参数化占位符解析；
///   2. 按「信息1」自动分文件夹存放单张 PDF；
///   3. 按「信息1」分组生成 PDF 合并计划（相同信息1合并为一个 PDF）。
/// 所有方法在开关关闭 / 无占位符时保持原有行为，不改动原版扫描、打印管道。
/// </summary>
public static class Info1PathHelper
{
    // ===== [二开-B] 字段取值：优先取图框识别结果 CadInfo1，其次取清单字段 Info1 =====
    /// <summary>[二开-B] 取图纸的「信息1」值，优先图框/三点图签识别结果。</summary>
    public static string ResolveInfo1(PlotJob? job)
    {
        if (job == null)
        {
            return "";
        }

        var value = !string.IsNullOrWhiteSpace(job.CadInfo1) ? job.CadInfo1 : job.Info1;
        return value?.Trim() ?? "";
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value ?? "";
            }
        }

        return "";
    }

    /// <summary>[二开-B] 解析单个 $(...) 占位符；返回 null 表示未知占位符（由调用方原样保留）。</summary>
    public static string? ResolveToken(string token, PlotJob job)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var key = token.Trim();
        return key switch
        {
            // 信息1：图框上识别出的「信息1」，对应原版文件名占位符 E
            "信息1" or "Info1" or "E" => ResolveInfo1(job),
            // 信息2：对应原版文件名占位符 F
            "信息2" or "Info2" or "F" => FirstNonEmpty(job.CadInfo2, job.Info2),
            // 常用字段：命名与原版文件名占位符保持一致
            "图号" or "DrawingNumber" or "A" => FirstNonEmpty(job.CadDrawingNumber, job.DrawingNumber),
            "图名" or "Title" or "C" => FirstNonEmpty(job.CadTitle, job.Title),
            "版次" or "Revision" or "B" => FirstNonEmpty(job.CadRevision, job.Revision),
            "日期" or "Date" or "D" => FirstNonEmpty(job.CadDate, job.Date),
            "设计阶段" or "Phase" or "G" => FirstNonEmpty(job.CadPhase, job.Phase),
            "项目名称" or "ProjectName" => job.ProjectName ?? "",
            "图幅" or "PaperName" or "T" => OutputPaperNameResolver.Resolve(job, 3.0),
            "源文件路径" or "SourcePath" => string.IsNullOrWhiteSpace(job.SourceFile)
                ? ""
                : Path.GetDirectoryName(job.SourceFile) ?? "",
            _ => null
        };
    }

    /// <summary>
    /// [二开-B] 把文本中的 $(信息1) 等占位符替换为实际值。
    /// cleanForPath=true 时对每个替换值做非法文件名字符清洗，用于目录/文件夹名。
    /// 未知占位符原样保留；空值替换为空串（避免出现"未命名"文件夹）。
    /// </summary>
    public static string ExpandTokens(string text, PlotJob job, bool cleanForPath = false)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOf("$(", StringComparison.Ordinal) < 0)
        {
            return text ?? "";
        }

        var result = new StringBuilder(text.Length + 64);
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '$' && index + 1 < text.Length && text[index + 1] == '(')
            {
                var close = text.IndexOf(')', index + 2);
                if (close > index + 2)
                {
                    var token = text.Substring(index + 2, close - index - 2).Trim();
                    var value = ResolveToken(token, job);
                    if (value == null)
                    {
                        // 未知占位符：原样保留，便于用户发现拼写问题
                        result.Append(text, index, close - index + 1);
                    }
                    else if (!string.IsNullOrWhiteSpace(value))
                    {
                        result.Append(cleanForPath ? FileNameSanitizer.Clean(value) : value.Trim());
                    }
                    // 空值：替换为空串
                    index = close;
                    continue;
                }
            }

            result.Append(text[index]);
        }

        return result.ToString();
    }

    /// <summary>
    /// [二开-B] 对输出目录应用信息1路由：
    /// 第一步无条件解析 $(...) 参数化（原路径无占位符时完全不变）；
    /// 第二步在开关开启且路径未以该信息1文件夹结尾时，自动追加"信息1"子文件夹。
    /// </summary>
    public static string ApplyInfo1Routing(string directory, PlotJob job, bool appendInfo1Folder)
    {
        var result = (directory ?? "").Trim();
        if (result.Length == 0)
        {
            return result;
        }

        // 1) 参数化目录：D:\temp\$(信息1) => D:\temp\辅助楼
        result = ExpandTokens(result, job, cleanForPath: true);

        // 2) 开关开启时自动追加信息1子文件夹（已写占位符的路径不会重复追加）
        if (appendInfo1Folder)
        {
            var info1 = ResolveInfo1(job);
            if (!string.IsNullOrWhiteSpace(info1))
            {
                var folder = FileNameSanitizer.Clean(info1);
                var trimmed = result.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var lastSegment = Path.GetFileName(trimmed);
                if (!string.Equals(lastSegment, folder, StringComparison.OrdinalIgnoreCase))
                {
                    result = Path.Combine(result, folder);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// [二开-调整] 计算"按信息1分组合并"的合并 PDF 输出目录：
    /// 返回信息1文件夹的"上一级"目录（若末级文件夹名恰为该图纸的信息1名，则取父目录；
    /// 否则说明没有信息1子文件夹，直接返回原目录）。
    /// 这样单张 PDF 仍按信息1子文件夹存放，合并结果放回上一级统一查看。
    /// </summary>
    public static string GetMergeOutputDirectory(string groupDirectory, PlotJob job)
    {
        var directory = (groupDirectory ?? "").Trim();
        if (directory.Length == 0)
        {
            return directory;
        }

        var info1 = FileNameSanitizer.Clean(ResolveInfo1(job));
        if (string.IsNullOrWhiteSpace(info1))
        {
            return directory;
        }

        var trimmed = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var lastSegment = Path.GetFileName(trimmed);
        if (string.Equals(lastSegment, info1, StringComparison.OrdinalIgnoreCase))
        {
            // 末级正是信息1文件夹，取上一级
            var parent = Path.GetDirectoryName(trimmed);
            return string.IsNullOrWhiteSpace(parent) ? directory : parent;
        }

        return directory;
    }

    /// <summary>
    /// [二开-B] 按「信息1」分组生成 PDF 合并计划。
    /// jobs 与 inputs 必须一一对应（调用方按同一清单顺序构造）。
    /// 每组输出一个"信息1_合并.pdf"，放在该信息1对应的文件夹内。
    /// "按纸张大小合并"与本分组互斥时，本方法优先按信息1分组。
    /// </summary>
    public static IReadOnlyList<PdfMergePlan> BuildInfo1MergePlans(
        IReadOnlyList<PlotJob> jobs,
        IReadOnlyList<PdfMergeInput> inputs,
        Func<PlotJob, string> getBaseOutputDirectory,
        AppSettings settings)
    {
        if (jobs == null || inputs == null || jobs.Count == 0)
        {
            throw new InvalidOperationException("没有可合并的 PDF 文件。");
        }

        // 按信息1分组；信息1为空的图纸归入"未分组"，仍可正常合并。
        var groups = new Dictionary<string, List<PdfMergeInput>>(StringComparer.OrdinalIgnoreCase);
        var groupFirstJob = new Dictionary<string, PlotJob>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < jobs.Count && index < inputs.Count; index++)
        {
            var info1 = FileNameSanitizer.Clean(ResolveInfo1(jobs[index]));
            if (string.Equals(info1, "未命名", StringComparison.Ordinal))
            {
                info1 = "未分组";
            }

            if (!groups.TryGetValue(info1, out var list))
            {
                list = new List<PdfMergeInput>();
                groups[info1] = list;
                groupFirstJob[info1] = jobs[index];
            }

            list.Add(inputs[index]);
        }

        var plans = new List<PdfMergePlan>();
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            var firstJob = groupFirstJob[group.Key];
            // getBaseOutputDirectory 已经应用过信息1路由；这里再调用一次用于防重复判断，
            // ApplyInfo1Routing 内部会检测末级文件夹是否已为信息1，不会重复追加。
            var baseDirectory = getBaseOutputDirectory(firstJob);
            var groupDirectory = ApplyInfo1Routing(baseDirectory, firstJob, settings.GroupPdfByInfo1Folder);
            // [二开-调整] 合并 PDF 放在信息1文件夹的"上一级"目录，而不是信息1文件夹内：
            // 单张 PDF 仍按信息1子文件夹存放，合并结果统一放回上一级，便于汇总查看。
            var mergeDirectory = GetMergeOutputDirectory(groupDirectory, firstJob);
            Directory.CreateDirectory(mergeDirectory);

            var stem = group.Key + "_合并";
            var outputPath = FileNameSanitizer.MakeUnique(
                mergeDirectory, stem, reserved, avoidExistingFile: true, extension: ".pdf", createDirectory: false);
            plans.Add(new PdfMergePlan(outputPath, group.Value.ToList()));
        }

        return plans;
    }
}
