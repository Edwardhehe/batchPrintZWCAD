using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
#if AUTOCAD
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
#else
using ZwSoft.ZwCAD.ApplicationServices;
using ZwSoft.ZwCAD.DatabaseServices;
#endif

namespace ZwcadBatchPlot;

/// <summary>
/// 按图框输出 DXF（PDF+DXF 的附件）：
/// 先复用 DWG 拆图内核在临时目录拆出单张 DWG，再把它另存为 DXF。
/// 这样模型空间/布局空间的去留规则、XCLIP、UCS 判定与「输出格式=DWG」完全一致，只有最终格式不同。
/// </summary>
public static class DxfExportService
{
    public sealed class DxfResult
    {
        public PlotJob Job { get; set; } = new();
        public string OutputPath { get; set; } = "";
        public Exception? Error { get; set; }
    }

    /// <summary>
    /// 批量导出 DXF。临时 DWG 一律写在系统临时目录，成功转换后即删除，不污染用户输出目录。
    /// </summary>
    public static List<DxfResult> ExportMany(
        IReadOnlyList<PlotJob> jobs,
        Document currentDocument,
        AppSettings settings,
        Func<PlotJob, string> resolveOutputPath,
        Action<PlotJob>? beforeJob = null,
        CancellationToken cancellationToken = default)
    {
        var results = new List<DxfResult>();
        if (jobs == null || jobs.Count == 0)
        {
            return results;
        }

        // DXF 保存版本整批只解析一次：R12/2000 是 ASCII DXF、不支持 Unicode，不能逐张换档。
        // 临时 DWG 固定当前版本，避免用户把 DWG 档选低之后，DXF 在转存前就丢了对象。
        var dxfVersion = OutputSaveVersion.Resolve(settings?.DxfOutputSaveVersion);
        BatchPlotLogger.AddPending(
            "INFO",
            "DXF 保存版本：" + OutputSaveVersion.DescribeActual(settings?.DxfOutputSaveVersion));
        if (OutputSaveVersion.IsLegacyNonUnicodeDxf(settings?.DxfOutputSaveVersion))
        {
            BatchPlotLogger.AddPending(
                "WARN",
                "DXF 保存版本为 R12 或 AutoCAD 2000，不支持 Unicode，中文可能乱码。");
        }
        var temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            "ZwcadBatchPlot",
            "Dxf_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporaryDirectory);

        var temporaryPaths = new Dictionary<PlotJob, string>();
        for (var index = 0; index < jobs.Count; index++)
        {
            temporaryPaths[jobs[index]] = Path.Combine(temporaryDirectory, (index + 1).ToString("D5") + ".dwg");
        }

        try
        {
            // 取消靠打印前回调检查：拆图内核本身没有取消参数，逐张拆图仍是可中断的粒度。
            Action<PlotJob>? wrappedBeforeJob = job =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                beforeJob?.Invoke(job);
            };

            var splitResults = DwgSplitService.SplitMany(
                jobs,
                currentDocument,
                settings,
                wrappedBeforeJob,
                customOutputDirectory: temporaryDirectory,
                explicitOutputPaths: temporaryPaths,
                saveVersion: DwgVersion.Current);

            foreach (var split in splitResults)
            {
                var target = "";
                try
                {
                    target = resolveOutputPath(split.Job);
                    if (split.Error != null)
                    {
                        // 拆图本身的失败原因（空图、UCS 异常等）原样带出，比在转换阶段报「文件不存在」更好排查。
                        throw split.Error;
                    }

                    WriteDxfFile(temporaryPaths[split.Job], target, dxfVersion);
                    results.Add(new DxfResult { Job = split.Job, OutputPath = target });
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    results.Add(new DxfResult { Job = split.Job, OutputPath = target, Error = ex });
                }
            }
        }
        finally
        {
            try
            {
                if (Directory.Exists(temporaryDirectory))
                {
                    Directory.Delete(temporaryDirectory, true);
                }
            }
            catch
            {
                // 临时目录清理失败不影响已导出的 DXF。
            }
        }

        return results;
    }

    /// <summary>
    /// 把拆好的临时 DWG 写成 DXF：先写旁路临时文件并校验文件头，确认是真 DXF 后才替换目标，
    /// 避免用户拿到「扩展名是 .dxf、内容其实是 DWG」的半成品。
    /// </summary>
    private static void WriteDxfFile(string dwgPath, string dxfPath, DwgVersion dxfVersion)
    {
        if (string.IsNullOrWhiteSpace(dxfPath))
        {
            throw new InvalidOperationException("DXF 输出路径为空。");
        }

        if (!File.Exists(dwgPath) || new FileInfo(dwgPath).Length == 0)
        {
            throw new InvalidOperationException("拆图未生成有效 DWG，无法转换为 DXF: " + dwgPath);
        }

        var directory = Path.GetDirectoryName(dxfPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // 临时文件仍用 .dxf 结尾：CAD 按扩展名决定 SaveAs 写出的格式。
        var stagingPath = dxfPath + "." + Guid.NewGuid().ToString("N") + ".tmp.dxf";
        try
        {
            var written = TrySaveAsDxf(dwgPath, stagingPath, dxfVersion) && LooksLikeDxf(stagingPath);
            if (!written)
            {
                TryDeleteFile(stagingPath);
                // 个别宿主忽略扩展名仍按 DWG 写出，退回到显式的 DXF 导出接口再试一次。
                written = TryDxfOut(dwgPath, stagingPath, dxfVersion) && LooksLikeDxf(stagingPath);
            }

            if (!written)
            {
                throw new InvalidOperationException(
                    "当前 CAD 未能写出有效的 DXF 文件，请改用「DWG」输出格式后手工转换。目标文件: "
                    + Path.GetFileName(dxfPath));
            }

            if (File.Exists(dxfPath))
            {
                File.Delete(dxfPath);
            }

            File.Move(stagingPath, dxfPath);
        }
        finally
        {
            TryDeleteFile(stagingPath);
        }
    }

    private static bool TrySaveAsDxf(string dwgPath, string outputPath, DwgVersion dxfVersion)
    {
        try
        {
            using var database = new Database(false, true);
            database.ReadDwgFile(dwgPath, FileOpenMode.OpenForReadAndAllShare, true, "");
            database.CloseInput(true);
            database.SaveAs(outputPath, dxfVersion);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 反射调用宿主是否提供 DxfOut（ObjectARX 的显式 DXF 导出）。两个平台 SDK 版本不完全一致，
    /// 因此用反射探测，编译期不依赖该成员存在。
    /// </summary>
    private static bool TryDxfOut(string dwgPath, string outputPath, DwgVersion dxfVersion)
    {
        try
        {
            using var database = new Database(false, true);
            database.ReadDwgFile(dwgPath, FileOpenMode.OpenForReadAndAllShare, true, "");
            database.CloseInput(true);

            foreach (var method in database.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
                         .Where(method => method.Name == "DxfOut"))
            {
                var parameters = method.GetParameters();
                if (parameters.Length == 0 || parameters[0].ParameterType != typeof(string))
                {
                    continue;
                }

                // 填不出的参数就换下一个重载，不要塞 new object() 或默认 0（精度 0 会写出没有小数的 DXF）。
                var arguments = new object[parameters.Length];
                arguments[0] = outputPath;
                var usable = true;
                for (var index = 1; index < parameters.Length; index++)
                {
                    if (!TryBuildDxfOutArgument(parameters[index].ParameterType, dxfVersion, out var argument))
                    {
                        usable = false;
                        break;
                    }

                    arguments[index] = argument!;
                }

                if (!usable)
                {
                    continue;
                }

                try
                {
                    method.Invoke(database, arguments);
                    return true;
                }
                catch
                {
                    // 换下一个重载再试。
                }
            }
        }
        catch
        {
            // 宿主没有 DxfOut 或调用失败：交由上层报告 DXF 生成失败。
        }

        return false;
    }

    /// <summary>
    /// 为 DxfOut 的一个参数取值。int/short 按小数精度 16 填写，这是宿主常用的完整精度。
    /// 认不出的类型返回 false，调用方跳过该重载。
    /// </summary>
    private static bool TryBuildDxfOutArgument(Type parameterType, DwgVersion dxfVersion, out object? argument)
    {
        if (parameterType == typeof(string))
        {
            argument = "";
            return true;
        }

        if (parameterType == typeof(bool))
        {
            argument = true;
            return true;
        }

        if (parameterType == typeof(DwgVersion))
        {
            argument = dxfVersion;
            return true;
        }

        if (parameterType == typeof(int))
        {
            argument = 16;
            return true;
        }

        if (parameterType == typeof(short))
        {
            argument = (short)16;
            return true;
        }

        argument = null;
        return false;
    }

    /// <summary>
    /// ASCII DXF 以「0 SECTION」开头，二进制 DXF 以「AutoCAD Binary DXF」开头；
    /// DWG 以「AC10xx」开头。文件头不对就说明宿主把 DXF 写成了 DWG。
    /// </summary>
    private static bool LooksLikeDxf(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
            {
                return false;
            }

            var head = new byte[256];
            int read;
            using (var stream = File.OpenRead(path))
            {
                read = stream.Read(head, 0, head.Length);
            }

            var text = Encoding.ASCII.GetString(head, 0, read);
            return text.IndexOf("SECTION", StringComparison.Ordinal) >= 0
                   || text.StartsWith("AutoCAD Binary DXF", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 临时文件清理失败不应掩盖真实的导出结果。
        }
    }
}
