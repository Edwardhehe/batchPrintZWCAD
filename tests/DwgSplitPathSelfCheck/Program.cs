using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace DwgSplitPathSelfCheck;

/// <summary>
/// DWG 批量拆图整批源路径防覆盖自检（不依赖 CAD 宿主，可在 CI 或本机直接运行）。
///
/// 构建并运行（仓库根目录，需先 Release 编译出 4 个 DLL）：
///   dotnet build LA.BatchPlot.sln -c Release
///   dotnet run --project tests\DwgSplitPathSelfCheck\DwgSplitPathSelfCheck.csproj -c Release
/// </summary>
internal static class Program
{
    private static int _passed;
    private static int _failed;

    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var repoRoot = FindRepoRoot();
        if (repoRoot == null)
        {
            Console.WriteLine("未定位到仓库根目录（向上查找 bin\\BatchPlotter.dll 失败）。请先编译主项目。");
            return 2;
        }

        Console.WriteLine($"仓库根目录: {repoRoot}\n");

        var mainDll = Path.Combine(repoRoot, "bin", "BatchPlotter.dll");
        RunFunctionalChecks(mainDll);
        RunMergePlannerChecks(mainDll);

        RunStructureChecks(new[]
        {
            Path.Combine(repoRoot, "bin", "BatchPlotter.dll"),
            Path.Combine(repoRoot, "bin-zwcad2024", "BatchPlotter2024.dll"),
            Path.Combine(repoRoot, "bin-acad", "AcadBatchPlot.dll"),
            Path.Combine(repoRoot, "bin-acad2025-2027", "AcadBatchPlot.Core.dll")
        });

        Console.WriteLine($"\n结果: 通过 {_passed}, 失败 {_failed}");
        return _failed == 0 ? 0 : 1;
    }

    private static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "bin", "BatchPlotter.dll")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }

    private static void RunFunctionalChecks(string dllPath)
    {
        Console.WriteLine("== 功能逻辑（bin\\BatchPlotter.dll）==");
        var asm = Assembly.LoadFrom(dllPath);
        var guardT = asm.GetType("ZwcadBatchPlot.DwgSplitBatchPathGuard")
                     ?? throw new InvalidOperationException("找不到 DwgSplitBatchPathGuard");
        var jobT = asm.GetType("ZwcadBatchPlot.PlotJob")
                   ?? throw new InvalidOperationException("找不到 PlotJob");
        var settingsT = asm.GetType("ZwcadBatchPlot.AppSettings")
                        ?? throw new InvalidOperationException("找不到 AppSettings");

        var flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
        var planMethod = guardT.GetMethod("PlanBatchOutputPaths", flags)
                         ?? throw new InvalidOperationException("找不到 PlanBatchOutputPaths");

        var tempDir = Path.Combine(Path.GetTempPath(), "la-dwgsplit-selfcheck-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var pathA = Path.Combine(tempDir, "A.dwg");
            var pathB = Path.Combine(tempDir, "B.dwg");
            var pathB1 = Path.Combine(tempDir, "B_1.dwg");
            var pathC = Path.Combine(tempDir, "C.dwg");
            var pathD = Path.Combine(tempDir, "D.dwg");
            var pathOther = Path.Combine(tempDir, "Other.dwg");
            File.WriteAllText(pathA, "SRC-A");
            File.WriteAllText(pathB, "SRC-B");
            File.WriteAllText(pathB1, "SRC-B1");

            var subDir = Path.Combine(tempDir, "sub");
            Directory.CreateDirectory(subDir);
            var pathSubA = Path.Combine(subDir, "A.dwg");
            File.WriteAllText(pathSubA, "SRC-SUB-A");

            object NewJob(string sourceFile, string drawingNumber, string title = "")
            {
                var job = Activator.CreateInstance(jobT)!;
                jobT.GetProperty("SourceFile")!.SetValue(job, sourceFile);
                jobT.GetProperty("DrawingNumber")!.SetValue(job, drawingNumber);
                jobT.GetProperty("Title")!.SetValue(job, title);
                return job;
            }

            object NewSettings(bool addSequenceWhenExists = false, string pattern = "A")
            {
                var settings = Activator.CreateInstance(settingsT)!;
                settingsT.GetProperty("AddSequenceWhenPdfExists")!.SetValue(settings, addSequenceWhenExists);
                settingsT.GetProperty("PdfFileNamePattern")!.SetValue(settings, pattern);
                return settings;
            }

            object CreateJobList(params object[] items)
            {
                var listT = typeof(List<>).MakeGenericType(jobT);
                var list = Activator.CreateInstance(listT)!;
                var add = listT.GetMethod("Add")!;
                foreach (var item in items)
                {
                    add.Invoke(list, new[] { item });
                }

                return list;
            }

            object CreateExplicitMap(params (object Job, string Path)[] entries)
            {
                var dictT = typeof(Dictionary<,>).MakeGenericType(jobT, typeof(string));
                var dict = Activator.CreateInstance(dictT)!;
                var add = dictT.GetMethod("Add")!;
                foreach (var entry in entries)
                {
                    add.Invoke(dict, new object[] { entry.Job, entry.Path });
                }

                return dict;
            }

            Delegate CreateSourceResolver(string currentDocPath)
            {
                var funcT = typeof(Func<,>).MakeGenericType(jobT, typeof(string));
                var sourceProp = jobT.GetProperty("SourceFile")!;
                Func<object, string> inner = job =>
                {
                    var sf = (string?)sourceProp.GetValue(job);
                    return string.IsNullOrWhiteSpace(sf) ? currentDocPath : Path.GetFullPath(sf!);
                };
                var box = new ResolverBox(inner);
                return Delegate.CreateDelegate(
                    funcT,
                    box,
                    typeof(ResolverBox).GetMethod(nameof(ResolverBox.Invoke))!.MakeGenericMethod(jobT));
            }

            IDictionary<object, string> InvokePlan(
                object jobsList,
                string currentDocPath,
                object settings,
                string? customOutputDir,
                string? sourceSubfolder,
                object? explicitMap)
            {
                var raw = planMethod.Invoke(null, new object?[]
                {
                    jobsList,
                    currentDocPath,
                    CreateSourceResolver(currentDocPath),
                    settings,
                    false,
                    customOutputDir,
                    sourceSubfolder,
                    explicitMap,
                    null
                })!;

                var result = new Dictionary<object, string>();
                foreach (var entry in (System.Collections.IEnumerable)raw)
                {
                    var et = entry.GetType();
                    var key = et.GetProperty("Key")!.GetValue(entry)!;
                    var val = (string)et.GetProperty("Value")!.GetValue(entry)!;
                    result[key] = val;
                }

                return result;
            }

            // 1. P0 核心反例（显式路径）：源 A.dwg、B.dwg，输出 B.dwg、C.dwg（B 未打开）
            Check("显式路径反例：A->B.dwg、B->C.dwg 在写盘前被整批拦截，A/B 未被改动", () =>
            {
                var jobA = NewJob(pathA, "B");
                var jobB = NewJob(pathB, "C");
                var jobs = CreateJobList(jobA, jobB);
                var explicitMap = CreateExplicitMap((jobA, pathB), (jobB, pathC));
                var threw = ExpectInvalidOperation(() =>
                    InvokePlan(jobs, pathOther, NewSettings(), null, null, explicitMap));
                return threw
                       && File.ReadAllText(pathA) == "SRC-A"
                       && File.ReadAllText(pathB) == "SRC-B"
                       && !File.Exists(pathC);
            });

            // 2. 逆序冲突（显式路径）：第一项安全 A->D.dwg，第二项冲突 B->A.dwg
            Check("显式路径逆序冲突：第二项指向第一项源 A.dwg 时整批中止，D.dwg 未生成", () =>
            {
                var jobA = NewJob(pathA, "D");
                var jobB = NewJob(pathB, "A");
                var jobs = CreateJobList(jobA, jobB);
                var explicitMap = CreateExplicitMap((jobA, pathD), (jobB, pathA));
                var threw = ExpectInvalidOperation(() =>
                    InvokePlan(jobs, pathOther, NewSettings(), null, null, explicitMap));
                return threw && !File.Exists(pathD);
            });

            // 3. 路径大小写与相对段归一化冲突
            Check("显式路径归一化：混合大小写与 sub/../b.DWG 仍能识别为源 B.dwg", () =>
            {
                var jobA = NewJob(pathA, "B");
                var jobB = NewJob(pathB, "C");
                var jobs = CreateJobList(jobA, jobB);
                var unnormalizedB = Path.Combine(tempDir, "sub", "..", "b.DWG").Replace('\\', '/');
                var explicitMap = CreateExplicitMap((jobA, unnormalizedB), (jobB, pathC));
                return ExpectInvalidOperation(() =>
                    InvokePlan(jobs, pathOther, NewSettings(), null, null, explicitMap));
            });

            // 4. 当前打开文档作为源（jobB.SourceFile 为空）
            Check("显式路径当前文档源：jobB.SourceFile 为空且当前文档为 B.dwg 时拦截 A->B.dwg", () =>
            {
                var jobA = NewJob(pathA, "B");
                var jobB = NewJob("", "C");
                var jobs = CreateJobList(jobA, jobB);
                var explicitMap = CreateExplicitMap((jobA, pathB), (jobB, pathC));
                return ExpectInvalidOperation(() =>
                    InvokePlan(jobs, pathB, NewSettings(), null, null, explicitMap));
            });

            // 5. P0 核心反例（自动命名 + 覆盖模式）：A->B、B->C 自动避让 B.dwg 为 B_1.dwg
            Check("自动命名反例（覆盖模式）：源 A/B 输出名为 B/C 时，A 自动避让为 B_1.dwg 且 B 输出 C.dwg", () =>
            {
                var jobA = NewJob(pathA, "B");
                var jobB = NewJob(pathB, "C");
                var jobs = CreateJobList(jobA, jobB);
                var map = InvokePlan(jobs, pathOther, NewSettings(addSequenceWhenExists: false), tempDir, null, null);
                return string.Equals(map[jobA], pathB1, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(map[jobB], pathC, StringComparison.OrdinalIgnoreCase);
            });

            // 6. 自动命名链式避让：源含 A/B/B_1，jobA 名为 B 时跳过 B 与 B_1 取 B_2.dwg
            Check("自动命名链式避让：源含 B.dwg 与 B_1.dwg 时跳过两者分配 B_2.dwg", () =>
            {
                var jobA = NewJob(pathA, "B");
                var jobB = NewJob(pathB, "C");
                var jobB1 = NewJob(pathB1, "D");
                var jobs = CreateJobList(jobA, jobB, jobB1);
                var map = InvokePlan(jobs, pathOther, NewSettings(addSequenceWhenExists: false), tempDir, null, null);
                var expectedB2 = Path.Combine(tempDir, "B_2.dwg");
                return string.Equals(map[jobA], expectedB2, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(map[jobB], pathC, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(map[jobB1], pathD, StringComparison.OrdinalIgnoreCase);
            });

            // 7. 自动命名 sourceSubfolder=".." 回到含其他源图的父目录
            Check("自动命名子目录归一化：sourceSubfolder=.. 回到含源 B.dwg 的父目录时自动避让", () =>
            {
                var jobA = NewJob(pathSubA, "B");
                var jobB = NewJob(pathB, "C");
                var jobs = CreateJobList(jobA, jobB);
                var map = InvokePlan(jobs, pathOther, NewSettings(addSequenceWhenExists: false), null, "..", null);
                return string.Equals(map[jobA], pathB1, StringComparison.OrdinalIgnoreCase)
                       && !string.Equals(map[jobA], pathB, StringComparison.OrdinalIgnoreCase);
            });

            // 8. 自动命名单图覆盖自身避让
            Check("自动命名自身避让：覆盖模式下源 A.dwg 命名仍为 A 时分配 A_1.dwg", () =>
            {
                var jobA = NewJob(pathA, "A");
                var jobs = CreateJobList(jobA);
                var map = InvokePlan(jobs, pathA, NewSettings(addSequenceWhenExists: false), tempDir, null, null);
                var expectedA1 = Path.Combine(tempDir, "A_1.dwg");
                return string.Equals(map[jobA], expectedA1, StringComparison.OrdinalIgnoreCase);
            });

            // 9. 正常无冲突批次
            Check("正常批次：无冲突显式路径与自动命名均按预期放行", () =>
            {
                var jobA = NewJob(pathA, "Out1");
                var jobB = NewJob(pathB, "Out2");
                var jobs = CreateJobList(jobA, jobB);
                var out1 = Path.Combine(tempDir, "Out1.dwg");
                var out2 = Path.Combine(tempDir, "Out2.dwg");
                var explicitMap = CreateExplicitMap((jobA, out1), (jobB, out2));
                var r1 = InvokePlan(jobs, pathOther, NewSettings(), null, null, explicitMap);
                var r2 = InvokePlan(jobs, pathOther, NewSettings(), tempDir, null, null);
                return string.Equals(r1[jobA], out1, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(r1[jobB], out2, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(r2[jobA], out1, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(r2[jobB], out2, StringComparison.OrdinalIgnoreCase);
            });
        }
        finally
        {
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch
            {
                // 忽略临时目录清理异常。
            }
        }
    }

    private sealed class ResolverBox
    {
        private readonly Func<object, string> _inner;

        public ResolverBox(Func<object, string> inner)
        {
            _inner = inner;
        }

        public string Invoke<TJob>(TJob job) where TJob : class
        {
            return _inner(job);
        }
    }

    /// <summary>
    /// 合并计划不打开 PDF、也不需要 CAD。用临时目录冒充「合并且不保留单页」时被改写的 OutputPath，
    /// 断言按文件/按文件夹落在 getOutputDirectory，全部合并仍用预先算好的正式路径。
    /// </summary>
    private static void RunMergePlannerChecks(string dllPath)
    {
        Console.WriteLine("\n== PDF 合并计划（bin\\BatchPlotter.dll）==");
        var asm = Assembly.LoadFrom(dllPath);
        var plannerT = asm.GetType("ZwcadBatchPlot.PdfMergePlanner")
                       ?? throw new InvalidOperationException("找不到 PdfMergePlanner");
        var jobT = asm.GetType("ZwcadBatchPlot.PlotJob")
                   ?? throw new InvalidOperationException("找不到 PlotJob");
        var inputT = asm.GetType("ZwcadBatchPlot.PdfMergeInput")
                     ?? throw new InvalidOperationException("找不到 PdfMergeInput");
        var modeT = asm.GetType("ZwcadBatchPlot.PlotMergeMode")
                    ?? throw new InvalidOperationException("找不到 PlotMergeMode");
        var versionT = asm.GetType("ZwcadBatchPlot.OutputSaveVersion")
                       ?? throw new InvalidOperationException("找不到 OutputSaveVersion");
        var formatsT = asm.GetType("ZwcadBatchPlot.PlotOutputFormats")
                       ?? throw new InvalidOperationException("找不到 PlotOutputFormats");
        var plan = plannerT.GetMethod("Plan", BindingFlags.Public | BindingFlags.Static)
                   ?? throw new InvalidOperationException("找不到 PdfMergePlanner.Plan");
        var normalize = versionT.GetMethod("Normalize", BindingFlags.Public | BindingFlags.Static)
                        ?? throw new InvalidOperationException("找不到 OutputSaveVersion.Normalize");
        var supportsMerge = formatsT.GetMethod("SupportsMergePdf", BindingFlags.Public | BindingFlags.Static)
                            ?? throw new InvalidOperationException("找不到 PlotOutputFormats.SupportsMergePdf");

        var root = Path.Combine(Path.GetTempPath(), "la-merge-planner-" + Guid.NewGuid().ToString("N"));
        var tempDir = Path.Combine(root, "temp");
        var dirA = Path.Combine(root, "FolderA");
        var dirB = Path.Combine(root, "FolderB");
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        var sourceA = Path.Combine(root, "Alpha.dwg");
        var sourceB = Path.Combine(root, "Beta.dwg");
        File.WriteAllText(sourceA, "A");
        File.WriteAllText(sourceB, "B");

        object NewJob(string source, string outputPath)
        {
            var job = Activator.CreateInstance(jobT)!;
            jobT.GetProperty("SourceFile")!.SetValue(job, source);
            jobT.GetProperty("OutputPath")!.SetValue(job, outputPath);
            jobT.GetProperty("DrawingNumber")!.SetValue(job, "D");
            jobT.GetProperty("Title")!.SetValue(job, "T");
            return job;
        }

        object NewInput(string path) => Activator.CreateInstance(inputT, path, "bookmark", "", 0d, 0d)!;

        object MakeList(Type element, params object[] items)
        {
            var listT = typeof(List<>).MakeGenericType(element);
            var list = Activator.CreateInstance(listT)!;
            var add = listT.GetMethod("Add")!;
            foreach (var item in items)
            {
                add.Invoke(list, new[] { item });
            }

            return list;
        }

        Delegate JobFunc(Func<object, string> inner)
        {
            var funcT = typeof(Func<,>).MakeGenericType(jobT, typeof(string));
            var box = new ResolverBox(inner);
            return Delegate.CreateDelegate(
                funcT,
                box,
                typeof(ResolverBox).GetMethod(nameof(ResolverBox.Invoke))!.MakeGenericMethod(jobT));
        }

        var directories = new Dictionary<object, string>();
        string DirectoryOf(object job) => directories[job];
        string SourceOf(object job) => (string)jobT.GetProperty("SourceFile")!.GetValue(job)!;

        List<string> InvokePlan(object jobs, object inputs, int mode, string allOutput, bool byPaper)
        {
            var raw = plan.Invoke(null, new object?[]
            {
                jobs,
                inputs,
                Enum.ToObject(modeT, mode),
                JobFunc(DirectoryOf),
                JobFunc(SourceOf),
                allOutput,
                byPaper
            })!;
            var paths = new List<string>();
            foreach (var item in (System.Collections.IEnumerable)raw)
            {
                paths.Add((string)item.GetType().GetProperty("OutputPath")!.GetValue(item)!);
            }

            return paths;
        }

        try
        {
            Check("全部合并忽略临时 OutputPath，仍写到预先算好的正式路径", () =>
            {
                var job1 = NewJob(sourceA, Path.Combine(tempDir, "00001.pdf"));
                var job2 = NewJob(sourceB, Path.Combine(tempDir, "00002.pdf"));
                directories[job1] = dirA;
                directories[job2] = dirB;
                var allOutput = Path.Combine(dirA, "Alpha_合并.pdf");
                var paths = InvokePlan(
                    MakeList(jobT, job1, job2),
                    MakeList(inputT, NewInput("a.pdf"), NewInput("b.pdf")),
                    0,
                    allOutput,
                    false);
                return paths.Count == 1
                       && string.Equals(Path.GetFullPath(paths[0]), Path.GetFullPath(allOutput), StringComparison.OrdinalIgnoreCase)
                       && paths[0].IndexOf(tempDir, StringComparison.OrdinalIgnoreCase) < 0;
            });

            Check("按文件合并：临时目录里的两张图分别落到各自正式目录", () =>
            {
                var job1 = NewJob(sourceA, Path.Combine(tempDir, "00001.pdf"));
                var job2 = NewJob(sourceB, Path.Combine(tempDir, "00002.pdf"));
                directories[job1] = dirA;
                directories[job2] = dirB;
                var paths = InvokePlan(
                    MakeList(jobT, job1, job2),
                    MakeList(inputT, NewInput("a.pdf"), NewInput("b.pdf")),
                    1,
                    Path.Combine(dirA, "ignored.pdf"),
                    false);
                var expectedA = Path.GetFullPath(Path.Combine(dirA, "Alpha_合并.pdf"));
                var expectedB = Path.GetFullPath(Path.Combine(dirB, "Beta_合并.pdf"));
                var actual = new HashSet<string>(paths.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
                return actual.Count == 2 && actual.Contains(expectedA) && actual.Contains(expectedB);
            });

            Check("按文件夹合并：OutputPath 同在临时目录时仍按正式目录分成两份", () =>
            {
                var job1 = NewJob(sourceA, Path.Combine(tempDir, "00001.pdf"));
                var job2 = NewJob(sourceB, Path.Combine(tempDir, "00002.pdf"));
                directories[job1] = dirA;
                directories[job2] = dirB;
                var paths = InvokePlan(
                    MakeList(jobT, job1, job2),
                    MakeList(inputT, NewInput("a.pdf"), NewInput("b.pdf")),
                    2,
                    Path.Combine(dirA, "ignored.pdf"),
                    false);
                var expectedA = Path.GetFullPath(Path.Combine(dirA, "FolderA_合并.pdf"));
                var expectedB = Path.GetFullPath(Path.Combine(dirB, "FolderB_合并.pdf"));
                var actual = new HashSet<string>(paths.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
                return actual.Count == 2 && actual.Contains(expectedA) && actual.Contains(expectedB);
            });

            Check("正式目录已有同名合并 PDF 时顺延 _1，不覆盖", () =>
            {
                var existing = Path.Combine(dirA, "Alpha_合并.pdf");
                File.WriteAllText(existing, "old");
                var job1 = NewJob(sourceA, Path.Combine(tempDir, "00001.pdf"));
                directories[job1] = dirA;
                var paths = InvokePlan(
                    MakeList(jobT, job1),
                    MakeList(inputT, NewInput("a.pdf")),
                    1,
                    Path.Combine(dirA, "ignored.pdf"),
                    false);
                return paths.Count == 1
                       && string.Equals(
                           Path.GetFullPath(paths[0]),
                           Path.GetFullPath(Path.Combine(dirA, "Alpha_合并_1.pdf")),
                           StringComparison.OrdinalIgnoreCase)
                       && File.Exists(existing)
                       && File.ReadAllText(existing) == "old";
            });

            Check("任务数与 PDF 数不一致时拒绝合并", () =>
            {
                var job1 = NewJob(sourceA, Path.Combine(tempDir, "00001.pdf"));
                directories[job1] = dirA;
                return ExpectInvalidOperation(() => InvokePlan(
                    MakeList(jobT, job1),
                    MakeList(inputT, NewInput("a.pdf"), NewInput("b.pdf")),
                    0,
                    Path.Combine(dirA, "Alpha_合并.pdf"),
                    false));
            });

            Check("保存版本空串和乱写都回到当前 CAD 版本", () =>
            {
                var follow = (string)normalize.Invoke(null, new object?[] { "" })!;
                var garbage = (string)normalize.Invoke(null, new object?[] { "不存在的版本" })!;
                var kept = (string)normalize.Invoke(null, new object?[] { "AutoCAD 2013" })!;
                return follow == "当前 CAD 版本"
                       && garbage == "当前 CAD 版本"
                       && kept == "AutoCAD 2013";
            });

            // 双格式固定单页输出：合并控件置灰，合并计划也不参与。
            Check("仅 PDF 允许合并；双格式、DWF、DWG 都不允许", () =>
            {
                bool Merge(string? format) => (bool)supportsMerge.Invoke(null, new object?[] { format })!;
                return Merge("PDF")
                       && Merge("pdf")
                       && !Merge("PDF+DWF")
                       && !Merge("PDF+DXF")
                       && !Merge("DWF")
                       && !Merge("DWG")
                       && !Merge("PNG")
                       && !Merge("JPG")
                       && !Merge("")
                       && !Merge(null);
            });
        }
        finally
        {
            try
            {
                Directory.Delete(root, true);
            }
            catch
            {
                // 自检目录清不掉不影响判定。
            }
        }
    }

    private static void RunStructureChecks(string[] dllPaths)
    {
        Console.WriteLine("\n== 结构冒烟（字节级扫描四个编译目标）==");
        var asciiMarkers = new[]
        {
            "DwgSplitBatchPathGuard",
            "PlanBatchOutputPaths",
            "CollectBatchSourcePaths",
            "ValidateBatchOutputPaths",
            "PdfMergePlanner"
        };
        var utf16Marker = Encoding.Unicode.GetBytes("拆图输出路径不能与本批源 DWG 相同: ");

        foreach (var path in dllPaths)
        {
            var name = Path.GetFileName(path);
            Check($"{name} 包含 DwgSplitBatchPathGuard 与跨源校验成员", () =>
            {
                if (!File.Exists(path))
                {
                    Console.WriteLine($"    缺失编译产物: {path}");
                    return false;
                }

                var bytes = File.ReadAllBytes(path);
                foreach (var marker in asciiMarkers)
                {
                    if (!ContainsBytes(bytes, Encoding.ASCII.GetBytes(marker)))
                    {
                        Console.WriteLine($"    未找到符号: {marker}");
                        return false;
                    }
                }

                if (!ContainsBytes(bytes, utf16Marker))
                {
                    Console.WriteLine("    未找到冲突提示字符串");
                    return false;
                }

                return true;
            });
        }
    }

    private static bool ExpectInvalidOperation(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException)
        {
            return true;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }

    private static bool ContainsBytes(byte[] haystack, byte[] needle)
    {
        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return true;
            }
        }

        return false;
    }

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
