using System;
using System.Collections.Generic;
using System.Reflection;
#if AUTOCAD
using Autodesk.AutoCAD.DatabaseServices;
#else
using ZwSoft.ZwCAD.DatabaseServices;
#endif

namespace ZwcadBatchPlot;

/**
 * @file OutputSaveVersion.cs
 * @description 「打印到文件」输出 DWG / DXF 时的保存文件版本（设置窗两个下拉共用的解析与兜底）。
 * 移植自 GM 批打（main-GM）的同名实现，去掉对 GM 侧 DwgSplitOptions 的依赖，改为设置窗直接读写。
 *
 * 为什么存字符串而不是枚举：
 * 1) AcDb 的 DwgVersion 是 ObjectARX 的内部版本号，随宿主 SDK 变化（老宿主的 AcDbMgd 里连
 *    AC1027/AC1032 都没有），存整数换宿主后会指向另一个版本；存人话则永远可读、可迁移。
 * 2) 版本解析走反射按名字取，而不是直接写 DwgVersion.AC1032。写成枚举常量，老宿主上会编译不过；
 *    反射则在老宿主上自然落到「本机不支持 → 退回当前版本」，正好是界面承诺的语义。
 * 3) 四个目标（AutoCAD 2015-2024 / AutoCAD 2025-2027 / 中望 2025 / 中望 2024）共用同一份源码，
 *    任何一处写死枚举都等于给另外三个目标埋一个编译期炸弹。
 */
public static class OutputSaveVersion
{
    /// <summary>下拉里的「跟随当前 CAD」，也是两个下拉的默认值。</summary>
    public const string FollowCurrent = "当前 CAD 版本";

    /// <summary>
    /// 下拉档位（顺序即界面顺序）。落盘的字符串就是这里的原文，不要随意改字面量——
    /// 改了等于让老配置读不到（读到不认识的档位会收敛到 <see cref="FollowCurrent"/>，
    /// 不会崩，但用户的设置会悄悄回到默认）。
    /// <para>
    /// 刻意没有 AutoCAD 2004 档：2004/2005/2006 的格式是 AC1018，而 .NET API 的
    /// DwgVersion 枚举从 AutoCAD 2010 到 2025 都没有 AC1018 成员
    /// （只有 AC1009/1015/1021/1024/1027/1032 这一串），硬写数值是猜，写错会产出
    /// 一份打不开或版本不符的图。2004 附近的需求用 2000（AC1015）或 2007（AC1021）顶。
    /// </para>
    /// </summary>
    public static readonly string[] UiOptions =
    {
        FollowCurrent,
        "AutoCAD 2018",
        "AutoCAD 2013",
        "AutoCAD 2010",
        "AutoCAD 2007",
        "AutoCAD 2000",
        "R12"
    };

    /// <summary>
    /// 界面档位 → AcDb DwgVersion 的枚举成员名。
    /// 用成员名而不是数值：数值是 ObjectARX 内部码，跨版本不保证稳定；成员名在各版本 SDK 里一致。
    /// </summary>
    private static readonly KeyValuePair<string, string>[] MemberNames =
    {
        new KeyValuePair<string, string>(FollowCurrent, "Current"),
        new KeyValuePair<string, string>("AutoCAD 2018", "AC1032"),
        new KeyValuePair<string, string>("AutoCAD 2013", "AC1027"),
        new KeyValuePair<string, string>("AutoCAD 2010", "AC1024"),
        new KeyValuePair<string, string>("AutoCAD 2007", "AC1021"),
        new KeyValuePair<string, string>("AutoCAD 2000", "AC1015"),
        new KeyValuePair<string, string>("R12", "AC1009")
    };

    /// <summary>档位收敛：空串 / 不认识的写法一律回默认「当前 CAD 版本」。</summary>
    public static string Normalize(string? label)
    {
        var text = (label ?? "").Trim();
        if (text.Length == 0)
        {
            return FollowCurrent;
        }

        foreach (var option in UiOptions)
        {
            if (string.Equals(option, text, StringComparison.OrdinalIgnoreCase))
            {
                return option;
            }
        }

        return FollowCurrent;
    }

    /// <summary>是否「跟随当前 CAD」（不降级）。</summary>
    public static bool IsFollowCurrent(string? label)
        => string.Equals(Normalize(label), FollowCurrent, StringComparison.Ordinal);

    /// <summary>
    /// 是否为 2007 之前的 DXF（R12 / 2000）。这两档是 ASCII DXF，没有 Unicode 段，
    /// 中文会按 GBK/ANSI 落盘，转给别人或换语言环境后容易变问号。
    /// </summary>
    public static bool IsLegacyNonUnicodeDxf(string? label)
    {
        var normalized = Normalize(label);
        return string.Equals(normalized, "R12", StringComparison.Ordinal)
            || string.Equals(normalized, "AutoCAD 2000", StringComparison.Ordinal);
    }

    /// <summary>
    /// 档位 → DwgVersion。
    /// <para>
    /// 本机宿主（当前加载的 AcDbMgd / ZwCAD 的 DatabaseServices）没有这个版本的枚举成员时
    /// 退回 DwgVersion.Current：枚举里没有就等于这个 CAD 根本存不出那个格式，硬转数值只会得到
    /// 一个未定义版本，SaveAs / DxfOut 会抛「eInvalidDwgVersion」。
    /// 这正是界面上写的「将自动退回当前 CAD 版本」。
    /// </para>
    /// </summary>
    public static DwgVersion Resolve(string? label)
    {
        var member = MemberNameOf(Normalize(label));
        if (string.Equals(member, "Current", StringComparison.Ordinal))
        {
            return DwgVersion.Current;
        }

        var field = typeof(DwgVersion).GetField(member, BindingFlags.Public | BindingFlags.Static);
        if (field == null)
        {
            return DwgVersion.Current;
        }

        try
        {
            return field.GetValue(null) is DwgVersion value ? value : DwgVersion.Current;
        }
        catch
        {
            // 字段是 const 枚举值，正常情况下取不到只会是宿主程序集异常；退回当前版本更安全。
            return DwgVersion.Current;
        }
    }

    /// <summary>所选档位在本机 CAD 上能不能真的写出来（枚举里有这个成员就认为能）。</summary>
    public static bool IsSupportedByHost(string? label)
    {
        var member = MemberNameOf(Normalize(label));
        return string.Equals(member, "Current", StringComparison.Ordinal)
            || typeof(DwgVersion).GetField(member, BindingFlags.Public | BindingFlags.Static) != null;
    }

    /// <summary>
    /// 日志 / 提示用的一句话：所选档位，以及被退回时明确写出退到了哪里
    /// （现场看到「选了 2018 却是 2013 文件」时必须能查到原因，不能只有一句「已自动处理」）。
    /// </summary>
    public static string DescribeActual(string? label)
    {
        var normalized = Normalize(label);
        if (IsSupportedByHost(normalized))
        {
            return normalized;
        }

        return normalized + "（本机 CAD 不支持该版本，已退回" + FollowCurrent + "）";
    }

    private static string MemberNameOf(string normalized)
    {
        foreach (var pair in MemberNames)
        {
            if (string.Equals(pair.Key, normalized, StringComparison.Ordinal))
            {
                return pair.Value;
            }
        }

        return "Current";
    }
}
