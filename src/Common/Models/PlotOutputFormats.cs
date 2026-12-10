using System;

namespace ZwcadBatchPlot;

/// <summary>
/// 批打印输出格式的标识与分类。
/// 字符串本身就是下拉框显示文本，同时用于「源文件路径/输出格式」子目录名、清单列标题和日志，
/// 因此集中在本类里，避免图框批打与通用型批打各自写死后不一致。
/// </summary>
public static class PlotOutputFormats
{
    public const string Pdf = "PDF";
    public const string Png = "PNG";
    public const string Jpg = "JPG";
    public const string Dwf = "DWF";
    public const string Dwg = "DWG";

    /// <summary>PDF + DWF：PDF 为主输出，同一张图再出一份同名 DWF。</summary>
    public const string PdfDwf = "PDF+DWF";

    /// <summary>PDF + DXF：PDF 为主输出，同时按图框拆出一份同名 DXF。</summary>
    public const string PdfDxf = "PDF+DXF";

    /// <summary>下拉框顺序：先单选格式，再双格式，最后 DWG 拆图。</summary>
    public static readonly string[] All = { Pdf, Png, Jpg, Dwf, PdfDwf, PdfDxf, Dwg };

    /// <summary>是否以 PDF 为主输出（PDF、PDF+DWF、PDF+DXF）。</summary>
    public static bool IsPdfPrimary(string? format)
    {
        return Same(format, Pdf) || Same(format, PdfDwf) || Same(format, PdfDxf);
    }

    /// <summary>是否额外输出 DWF 附件（同 PDF 基名，扩展名改为 .dwf）。</summary>
    public static bool IncludesDwfCompanion(string? format) => Same(format, PdfDwf);

    /// <summary>是否额外按图框输出 DXF 附件（同 PDF 基名，扩展名改为 .dxf）。</summary>
    public static bool IncludesDxfCompanion(string? format) => Same(format, PdfDxf);

    /// <summary>是否为 DWG 拆图（不走打印管道）。</summary>
    public static bool IsDwg(string? format) => Same(format, Dwg);

    /// <summary>是否只出 DWF（单格式 DWF，双格式之外）。</summary>
    public static bool IsDwfOnly(string? format) => Same(format, Dwf);

    /// <summary>
    /// 该格式下「合并 PDF」是否可用。
    /// 双格式固定按单页出：附件按单页 PDF 的基名生成，合并后没有可对应的单页名，
    /// 会出现「一个合并 PDF + 一批以单页命名的附件」，因此这两个格式下禁用合并。
    /// </summary>
    public static bool SupportsMergePdf(string? format)
    {
        return IsPdfPrimary(format) && !IncludesDwfCompanion(format) && !IncludesDxfCompanion(format);
    }

    /// <summary>主输出的扩展名（含点）。双格式以 PDF 为准。</summary>
    public static string PrimaryExtension(string? format)
    {
        return IsPdfPrimary(format) ? ".pdf" : "." + (format ?? "").Trim().ToLowerInvariant();
    }

    /// <summary>主输出在「源文件路径/输出格式」子目录下的文件夹名，双格式按主格式命名。</summary>
    public static string FolderName(string? format)
    {
        return IsPdfPrimary(format) ? Pdf : (format ?? "").Trim();
    }

    /// <summary>清单「×文件名」列标题使用的主格式名。</summary>
    public static string PrimaryFormatName(string? format) => FolderName(format);

    /// <summary>完成提示里补充的双格式说明；单格式返回空串。</summary>
    public static string CompanionNote(string? format)
    {
        if (IncludesDwfCompanion(format))
        {
            return "\n已同时输出同名 DWF（与 PDF 同目录、同基名）。";
        }

        return IncludesDxfCompanion(format)
            ? "\n已同时按图框输出同名 DXF（与 PDF 同目录、同基名）。"
            : "";
    }

    private static bool Same(string? left, string right)
    {
        return string.Equals((left ?? "").Trim(), right, StringComparison.OrdinalIgnoreCase);
    }
}
