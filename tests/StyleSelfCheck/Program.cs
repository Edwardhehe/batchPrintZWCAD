using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace StyleSelfCheck;

/// <summary>
/// “每张图单独设置打印样式”功能自检（不依赖 CAD 宿主，可在 CI 或本机直接运行）。
///
/// 构建并运行（仓库根目录，需先 Release 编译出 4 个 DLL）：
///   dotnet build tests/StyleSelfCheck -c Release
///   bin-test\StyleSelfCheck.exe
///
/// 覆盖两类验证：
/// 1. 功能逻辑（在 .NET Framework 4.8 运行时内反射执行 bin\BatchPlotter.dll）：
///    - PlotStyleManager.DefaultStyleOption / RefreshStyleChoices / StyleChoices / ResolveJobStyle
///    - PlotJob.StyleOptions 默认指向共享候选列表
///    - StyleChoiceConverter 空值 ↔ “（跟随全局）”双向映射与往返一致性
///    - 两个批打窗体均含行级“打印样式”列（_rowStyleColumn），Row 含 StyleChoice/StyleOptions
/// 2. 结构冒烟（字节级扫描四个编译目标）：
///    - 确认新成员与默认项字符串确实编译进了每个平台的 DLL
/// </summary>
internal static class Program
{
    private static int _passed;
    private static int _failed;
    private static string _current = "";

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

        // ── 第一部分：反射执行 bin\BatchPlotter.dll 的功能逻辑 ──
        var mainDll = Path.Combine(repoRoot, "bin", "BatchPlotter.dll");
        RunFunctionalChecks(mainDll);

        // ── 第二部分：四个平台 DLL 的结构冒烟 ──
        RunStructureChecks(repoRoot, new[]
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

    // ── 功能逻辑 ──

    private static void RunFunctionalChecks(string dllPath)
    {
        Console.WriteLine("== 功能逻辑（bin\\BatchPlotter.dll）==");
        var asm = Assembly.LoadFrom(dllPath);
        var psm = asm.GetType("ZwcadBatchPlot.PlotStyleManager")
                  ?? throw new InvalidOperationException("找不到 PlotStyleManager");
        var jobT = asm.GetType("ZwcadBatchPlot.PlotJob")
                   ?? throw new InvalidOperationException("找不到 PlotJob");
        var job = Activator.CreateInstance(jobT)!;

        var flags = BindingFlags.Public | BindingFlags.Static;

        // 1. 默认项常量
        Check("DefaultStyleOption == （跟随全局）", () =>
        {
            var value = (string)psm.GetField("DefaultStyleOption", flags)!.GetValue(null)!;
            return value == "（跟随全局）";
        });
        var defaultOption = "（跟随全局）";

        // 2. 候选列表刷新：默认项第一、按出现顺序去重（忽略大小写）
        Check("RefreshStyleChoices：默认项第一并按出现顺序去重", () =>
        {
            psm.GetMethod("RefreshStyleChoices", flags, null, new[] { typeof(IEnumerable<string>) }, null)!
                .Invoke(null, new object[] { new[] { "a.ctb", "b.CTB", "a.ctb" } });
            var choices = (IReadOnlyList<string>)psm.GetProperty("StyleChoices", flags)!.GetValue(null)!;
            return choices.Count == 3
                   && choices[0] == defaultOption
                   && choices[1] == "a.ctb"
                   && choices[2] == "b.CTB";
        });

        // 3. 作业样式解析：作业自带优先，否则回退；空作业回退
        Check("ResolveJobStyle：作业自带样式优先", () =>
        {
            jobT.GetProperty("StyleSheet")!.SetValue(job, "monochrome.ctb");
            return InvokeResolveJobStyle(psm, job, "fallback.ctb") == "monochrome.ctb";
        });
        Check("ResolveJobStyle：空样式回退到全局样式", () =>
        {
            jobT.GetProperty("StyleSheet")!.SetValue(job, "");
            return InvokeResolveJobStyle(psm, job, "fallback.ctb") == "fallback.ctb";
        });
        Check("ResolveJobStyle：null 作业回退到全局样式", () =>
            InvokeResolveJobStyle(psm, null!, "fallback.ctb") == "fallback.ctb");
        Check("ResolveJobStyle：路径与大小写归一化", () =>
        {
            jobT.GetProperty("StyleSheet")!.SetValue(job, @"C:\Styles\Mono.CTB");
            var resolved = InvokeResolveJobStyle(psm, job, "x.ctb");
            jobT.GetProperty("StyleSheet")!.SetValue(job, "");
            return resolved == "Mono.CTB";
        });

        // 4. PlotJob.StyleOptions：默认取共享候选列表。
        // 注意：必须用“刷新候选之后”新建的作业验证——生产时序是窗体构造先 RefreshStyleChoices，
        // 再扫描产生作业；更早创建的作业保留旧列表引用属于预期行为。
        Check("PlotJob.StyleOptions 默认指向共享候选列表", () =>
        {
            var freshJob = Activator.CreateInstance(jobT)!;
            var options = (IReadOnlyList<string>)jobT.GetProperty("StyleOptions")!.GetValue(freshJob)!;
            var choices = (IReadOnlyList<string>)psm.GetProperty("StyleChoices", flags)!.GetValue(null)!;
            return options.Count == choices.Count && options.SequenceEqual(choices);
        });

        // 5. StyleChoiceConverter：空值映射、往返一致性
        Check("StyleChoiceConverter：空 StyleSheet 显示为默认项", () =>
        {
            var conv = CreateConverter(asm);
            return InvokeConvert(conv!, "Convert", null)!.Equals(defaultOption)
                   && InvokeConvert(conv, "Convert", "").Equals(defaultOption);
        });
        Check("StyleChoiceConverter：具体样式原样透传", () =>
            InvokeConvert(CreateConverter(asm), "Convert", "monochrome.ctb")!.Equals("monochrome.ctb"));
        Check("StyleChoiceConverter：选默认项写回空串", () =>
            InvokeConvert(CreateConverter(asm), "ConvertBack", defaultOption)!.Equals(""));
        Check("StyleChoiceConverter：选具体样式写回原值", () =>
            InvokeConvert(CreateConverter(asm), "ConvertBack", "a.ctb")!.Equals("a.ctb"));
        Check("StyleChoiceConverter：Convert→ConvertBack 往返一致", () =>
        {
            var conv = CreateConverter(asm);
            foreach (var value in new[] { "", "monochrome.ctb", "A1.ctb" })
            {
                var shown = InvokeConvert(conv, "Convert", value)!;
                if (!InvokeConvert(conv, "ConvertBack", shown)!.Equals(value))
                {
                    return false;
                }
            }

            return true;
        });

        // 6. 窗体结构：两个批打窗体都有行级样式列，Row 有双向属性
        Check("BatchPlotForm 含 _rowStyleColumn 列", () =>
            asm.GetType("ZwcadBatchPlot.BatchPlotForm")!
                .GetField("_rowStyleColumn", BindingFlags.NonPublic | BindingFlags.Instance) != null);
        Check("RectangleBatchPlotForm 含 _rowStyleColumn 列", () =>
            asm.GetType("ZwcadBatchPlot.RectangleBatchPlotForm")!
                .GetField("_rowStyleColumn", BindingFlags.NonPublic | BindingFlags.Instance) != null);
        Check("Row 含 StyleChoice / StyleOptions 属性", () =>
        {
            var rowT = asm.GetType("ZwcadBatchPlot.RectangleBatchPlotForm")!
                .GetNestedType("Row", BindingFlags.NonPublic);
            return rowT != null
                   && rowT.GetProperty("StyleChoice", BindingFlags.Public | BindingFlags.Instance) != null
                   && rowT.GetProperty("StyleOptions", BindingFlags.Public | BindingFlags.Instance) != null;
        });
        Check("BatchPlotForm 含 批量修改打印样式 菜单字段", () =>
            asm.GetType("ZwcadBatchPlot.BatchPlotForm")!
                .GetField("_changeStyleItem", BindingFlags.NonPublic | BindingFlags.Instance) != null);
        Check("RectangleBatchPlotForm 含 批量修改打印样式 菜单字段", () =>
            asm.GetType("ZwcadBatchPlot.RectangleBatchPlotForm")!
                .GetField("_changeStyleItem", BindingFlags.NonPublic | BindingFlags.Instance) != null);

        GC.KeepAlive(job);
    }

    private static string InvokeResolveJobStyle(Type psm, object? job, string fallback)
    {
        var method = psm.GetMethod("ResolveJobStyle", BindingFlags.Public | BindingFlags.Static)
                     ?? throw new MissingMethodException(psm.FullName, "ResolveJobStyle");
        return (string)method.Invoke(null, new[] { job, fallback })!;
    }

    private static object CreateConverter(Assembly asm)
    {
        var type = asm.GetType("ZwcadBatchPlot.StyleChoiceConverter")
                   ?? throw new InvalidOperationException("找不到 StyleChoiceConverter");
        return Activator.CreateInstance(type)!;
    }

    private static object? InvokeConvert(object converter, string method, object? value)
    {
        // WPF IValueConverter 的 Convert/ConvertBack 带四个参数。
        var flags = BindingFlags.Public | BindingFlags.Instance;
        var methods = converter.GetType().GetMethods(flags).Where(m => m.Name == method).ToList();
        foreach (var candidate in methods)
        {
            var parameters = candidate.GetParameters();
            if (parameters.Length != 4)
            {
                continue;
            }

            try
            {
                return candidate.Invoke(converter, new object?[]
                {
                    value, typeof(object), null, System.Globalization.CultureInfo.InvariantCulture
                });
            }
            catch (ArgumentException)
            {
                // 参数类型不匹配时尝试下一个重载。
            }
        }

        throw new MissingMethodException(converter.GetType().FullName, method);
    }

    // ── 结构冒烟 ──

    private static void RunStructureChecks(string repoRoot, IReadOnlyList<string> dllPaths)
    {
        Console.WriteLine("\n== 结构冒烟（字节级扫描四个编译目标）==");
        var needlesUtf8 = new[]
        {
            "_rowStyleColumn", "StyleChoiceConverter", "get_StyleChoices",
            "get_StyleOptions", "PromptStyle", "RefreshStyleChoices", "DefaultStyleOption"
        };
        var needleUtf16 = "（跟随全局）";

        foreach (var path in dllPaths)
        {
            Check($"{Path.GetFileName(path)} 包含新增成员与默认项字符串", () =>
            {
                if (!File.Exists(path))
                {
                    Console.Write(" [文件不存在: " + path + "]");
                    return false;
                }

                var bytes = File.ReadAllBytes(path);
                return needlesUtf8.All(needle => ContainsUtf8(bytes, needle))
                       && ContainsUtf16Le(bytes, needleUtf16);
            });
        }

        GC.KeepAlive(repoRoot);
    }

    private static bool ContainsUtf8(byte[] haystack, string needle)
    {
        var pattern = Encoding.UTF8.GetBytes(needle);
        return IndexOf(haystack, pattern) >= 0;
    }

    private static bool ContainsUtf16Le(byte[] haystack, string needle)
    {
        var pattern = Encoding.Unicode.GetBytes(needle);
        return IndexOf(haystack, pattern) >= 0;
    }

    private static int IndexOf(byte[] haystack, byte[] pattern)
    {
        for (var i = 0; i <= haystack.Length - pattern.Length; i++)
        {
            var match = true;
            for (var j = 0; j < pattern.Length; j++)
            {
                if (haystack[i + j] != pattern[j])
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                return i;
            }
        }

        return -1;
    }

    // ── 断言输出 ──

    private static void Check(string name, Func<bool> assert)
    {
        _current = name;
        try
        {
            var ok = assert();
            if (ok)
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
            Console.WriteLine($"  [FAIL] {name} -> {ex.GetType().Name}: {ex.Message}");
        }
    }
}
