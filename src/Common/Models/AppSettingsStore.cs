using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace ZwcadBatchPlot;

/// <summary>加长图图名格式配置。共预留6种，当前实现配置1（分数）、配置2（小数）和配置3（倍数）。</summary>
public enum LongPaperNameFormat
{
    /// <summary>配置1（分数）：A3+1/8、A2+3/4，分母为8的约分分数。</summary>
    Fraction = 0,
    /// <summary>配置2（小数）：A3+0.125、A2+0.75，精确到3位小数。</summary>
    Decimal = 1,
    /// <summary>配置3（倍数）：A1x1.25、A2x1.5，图幅x放大倍数形式。</summary>
    Multiplier = 2,
    Reserved3 = 3,
    Reserved4 = 4,
    Reserved5 = 5,
}

/// <summary>合并 PDF 的分组方式（合并为单个 PDF 的范围）。</summary>
public enum PlotMergeMode
{
    /// <summary>全部合并：本批所有图纸合并为一个 PDF（与历史行为一致）。</summary>
    All = 0,

    /// <summary>按文件合并：同一个源 DWG 的图纸合并为一个 PDF。</summary>
    BySourceFile = 1,

    /// <summary>按文件夹合并：输出到同一文件夹的图纸合并为一个 PDF。</summary>
    ByOutputFolder = 2
}

/// <summary>图框块批量打印的主排序依据。</summary>
public enum TitleBlockSortMode
{
    /// <summary>先按图号、图名排序；两者相同时再按图纸位置排序。</summary>
    DrawingNumber = 0,
    /// <summary>完全忽略图号和图名，只按图纸在当前图形中的位置排序。</summary>
    Spatial = 1
}

public sealed class DirectoryColumnSetting
{
    public string Key { get; set; } = "";
    public string Header { get; set; } = "";
    public bool Enabled { get; set; }
    public bool Centered { get; set; } = true;
    public double Width { get; set; }

    public DirectoryColumnSetting Clone()
    {
        return new DirectoryColumnSetting
        {
            Key = Key,
            Header = Header,
            Enabled = Enabled,
            Centered = Centered,
            Width = Width
        };
    }
}

public sealed class AppSettings
{
    public string LastPlotDevice { get; set; } = "";
    public string LastStyleSheet { get; set; } = "";
    public double PaperMatchToleranceMm { get; set; } = 1.0;
    /// <summary>命令快捷键：键为原始命令名（ZBP_*），值为用户设置的简化命令。</summary>
    public Dictionary<string, string> CommandAliases { get; set; } = new();
    /// <summary>
    /// 矩形框批打是否识别由 4 个独立直线实体或直线型开放 PL 首尾相连组成的矩形。
    /// 默认开启；旧配置若未写入该字段，加载后也会按默认勾选。
    /// </summary>
    public bool RecognizeFourLineRectangleFrames { get; set; } = true;
    /// <summary>
    /// 通用型批打是否按图框库中出现最多的右下角模式识别图名、图号。
    /// 默认关闭；勾选后从下一次扫描生效，不改已经扫进清单的结果。
    /// </summary>
    public bool RecognizeTitleByDominantFrameMode { get; set; }
    /// <summary>
    /// 正式打印时是否把打印内容四边各裁 1mm 纸面，使图框外边框不再输出。
    /// 首次使用默认关闭；裁切不改纸张、比例和留白，也不修改 DWG。
    /// </summary>
    public bool HideFrameBoundaryWhenPlotting { get; set; } = false;
    public bool AddSequenceWhenPdfExists { get; set; } = false;
    /// <summary>记录批打印窗口上一次“合并 PDF”的勾选状态；首次使用默认为不勾选。</summary>
    public bool MergePdf { get; set; }
    /// <summary>合并 PDF 时，是否用每张图纸原始输出文件名创建一级书签。</summary>
    public bool UseFileNameAsPdfBookmark { get; set; }
    /// <summary>合并 PDF 时，是否按纸张物理尺寸分组；一批多种尺寸会输出多个 PDF。</summary>
    public bool MergePdfByPaperSize { get; set; }
    /// <summary>
    /// 合并 PDF 的分组方式：全部合并（默认，与历史行为一致）/ 按文件合并（同一源 DWG 一个）/
    /// 按文件夹合并（同一输出文件夹一个）。与「按信息1分组合并」同时启用时，以信息1分组为准。
    /// </summary>
    public PlotMergeMode MergePdfMode { get; set; } = PlotMergeMode.All;
    /// <summary>
    /// 「打印到文件」输出 DWG 时的保存版本（拆图归档 DWG 共用）。
    /// 取值是 <see cref="OutputSaveVersion.UiOptions"/> 里的显示名，默认
    /// <see cref="OutputSaveVersion.FollowCurrent"/>（跟随当前 CAD，不降级，与历史行为一致）。
    /// 存字符串而不是枚举整数：AcDb 的 DwgVersion 随宿主 SDK 变，存整数换宿主后会指向别的版本。
    /// </summary>
    public string DwgOutputSaveVersion { get; set; } = OutputSaveVersion.FollowCurrent;
    /// <summary>
    /// 「PDF+DXF」复合输出里 DXF 的保存版本。与 <see cref="DwgOutputSaveVersion"/> 各自独立——
    /// DXF 常要给老软件读，DWG 常要归档，两者诉求经常不是同一档。
    /// </summary>
    public string DxfOutputSaveVersion { get; set; } = OutputSaveVersion.FollowCurrent;
    /// <summary>批量输出单张文件完成后，是否打开输出文件夹。</summary>
    public bool OpenOutputDirectoryAfterBatchPrint { get; set; } = true;
    /// <summary>PDF 合并成功后，是否用系统默认阅读器打开生成的合并文件。</summary>
    public bool OpenMergedPdfAfterMerge { get; set; } = true;
    /// <summary>合并 PDF 时，是否在输出目录同时保留每张单独的 PDF。默认关闭。</summary>
    public bool KeepIndividualPdfsWhenMerging { get; set; }
    // ===== [二开-B] 新增开始：信息1分组输出/合并 =====
    /// <summary>
    /// [二开-B] 是否按图框"信息1"自动分文件夹存放单张 PDF。默认关闭。
    /// 说明：输出目录中的 $(信息1) 占位符解析为独立能力，不受本开关影响；
    /// 本开关仅在输出目录未写占位符时，自动在路径末尾追加"信息1"子文件夹。
    /// </summary>
    public bool GroupPdfByInfo1Folder { get; set; }
    /// <summary>[二开-B] 合并 PDF 时是否按图框"信息1"分组：相同信息1的图纸合并为一个 PDF。默认关闭。</summary>
    public bool MergePdfByInfo1 { get; set; }
    // ===== [二开-B] 新增结束 =====
    // ===== [二开-保存路径] 新增开始：记住用户设置的保存路径 =====
    /// <summary>
    /// [二开-保存路径] 保存路径模式是否为"指定文件夹"（按用户设置的路径）。
    /// true 表示下次打开批打窗口时默认选中「指定文件夹」，并沿用上次填写的路径。
    /// 默认 false，保持原版"源文件路径"行为。
    /// 说明：自第五轮起该字段由 SavePathMode 派生（SavePathMode==2 时置 true），
    /// 保留仅用于兼容早期 r3/r4 版本的 Settings.json。
    /// </summary>
    public bool UseCustomOutputDirectory { get; set; }
    /// <summary>[二开-保存路径] 用户上次填写的自定义输出目录（可为含 $(信息1) 的参数化路径）。</summary>
    public string CustomOutputDirectoryPath { get; set; } = "";
    /// <summary>
    /// [二开-保存路径] 保存路径模式（下拉框索引），作为参数持久化保存：
    /// 0 = 源文件路径（与原版默认一致，现有用户升级后保持此项）；
    /// 1 = 源文件路径/输出格式（如 PDF）；
    /// 2 = 指定文件夹（按用户设置的路径，配合 CustomOutputDirectoryPath）。
    /// 默认 0，避免升级后把原「源文件路径」改成「指定文件夹」。
    /// </summary>
    public int SavePathMode { get; set; } = 0;
    // ===== [二开-保存路径] 新增结束 =====

    /// <summary>
    /// 打印面板「打印签名」复选框：本次出图是否盖手写签名类槽位。默认勾选。
    /// </summary>
    public bool PlotSignatureEnabled { get; set; } = true;

    /// <summary>
    /// 打印面板「打印印章」复选框：本次出图是否盖印章类槽位。默认勾选。
    /// </summary>
    public bool PlotStampEnabled { get; set; } = true;

    /// <summary>
    /// 打印面板「打印二维码」复选框：本次出图是否按图框配置的二维码位置贴码。默认关闭。
    /// </summary>
    public bool PlotQrCodeEnabled { get; set; }

    /// <summary>
    /// 插件是否允许生成日志文件。默认关闭；统一控制打印、拆图、扫描警告和图框录入诊断日志。
    /// </summary>
    public bool GeneratePrintLog { get; set; }
    /// <summary>
    /// 使用插件自有 PDF/DWF 绘图仪时，是否把 TrueType 文字按图形轮廓输出。默认关闭，且不修改 DWG 文字实体。
    /// </summary>
    public bool ConvertTextToGeometryWhenPlotting { get; set; }
    /// <summary>
    /// 正式打印时是否输出对象透明度。默认开启，对应 CAD 打印对话框中的“打印透明度”。
    /// </summary>
    public bool PlotTransparency { get; set; } = true;
    /// <summary>
    /// 正式打印时是否按对象线宽输出。默认关闭，对应 CAD 打印对话框中的“打印对象线宽”。
    /// </summary>
    public bool PlotObjectLineweights { get; set; }
    /// <summary>
    /// PNG/JPG 由临时 PDF 转图时使用的分辨率（DPI）。默认 150。
    /// 在批量打印设置「常规」中编辑；非法值在加载时回落到默认。
    /// </summary>
    public int RasterExportDpi { get; set; } = RasterExportSettings.DefaultDpi;
    /// <summary>
    /// JPG 转图质量（1–100）。默认 90。界面尚未提供设置项，后续可直接绑定本字段。
    /// </summary>
    public int RasterExportJpegQuality { get; set; } = RasterExportSettings.DefaultJpegQuality;
    public bool AddFileNameSequence { get; set; }
    public bool LeavePaperMargin { get; set; }
    public double PaperMarginMm { get; set; } = 1;
    /// <summary>图框块批量打印的主排序依据；通用型批量打印不读取此设置。</summary>
    public TitleBlockSortMode TitleBlockBatchSortMode { get; set; } = TitleBlockSortMode.DrawingNumber;
    // 保留旧版主轴配置。旧设置没有反向标志，仍按左→右、上→下排列。
    public bool SortOrderHorizontalFirst { get; set; }
    public bool SortRightToLeft { get; set; }
    public bool SortBottomToTop { get; set; }
    // 旧版通用型在识别到图号后优先按图号。仅用户明确选择位置排序后覆盖此行为。
    public TitleBlockSortMode? RectangleBatchSortMode { get; set; }

    [JsonIgnore]
    public SpatialOrder PrintOrder
    {
        get => new(SortOrderHorizontalFirst, SortRightToLeft, SortBottomToTop);
        set
        {
            SortOrderHorizontalFirst = value.HorizontalFirst;
            SortRightToLeft = value.RightToLeft;
            SortBottomToTop = value.BottomToTop;
        }
    }

    /// <summary>加长图图名命名格式：分数（配置1）或小数（配置2）等。</summary>
    public LongPaperNameFormat LongPaperNameFormat { get; set; } = LongPaperNameFormat.Fraction;
    /// <summary>
    /// 加长图长边吸附到最近 1/8 模数标准加长图的容差（毫米）。
    /// 同时影响实际打印纸张尺寸（PMP 注册）和文件名、图纸目录等输出显示名称。
    /// </summary>
    public double LongPaperSnapToleranceMm { get; set; } = 3.0;
    public string PdfFileNameSeparator { get; set; } = "_";
    public List<string> PdfFileNameFields { get; set; } = new() { "DrawingNumber", "Title" };
    /// <summary>
    /// 文件名规则：A=图号，B=版次，C=图名，D=日期，E=信息1，F=信息2，G=设计阶段，T=图幅，N=序号。
    /// 在占位字母前加反斜杠可输出字母本身，例如 \A 输出 A。
    /// </summary>
    public string PdfFileNamePattern { get; set; } = "";
    /// <summary>文件名中序号的补零位数；0 表示不补零。</summary>
    public int FileNameSequenceDigits { get; set; } = 2;
    /// <summary>是否根据本次清单最后一个序号自动推断补零位数。</summary>
    public bool AutoFileNameSequenceDigits { get; set; }
    /// <summary>文件名序号的起始值。</summary>
    public int FileNameSequenceStartNumber { get; set; } = 1;
    public bool OpenExternalDwgForPlot { get; set; } = true;
    public double DirectoryIndexWidth { get; set; } = 900;
    public double DirectoryNumberWidth { get; set; } = 3200;
    public double DirectoryTitleWidth { get; set; } = 5200;
    public double DirectoryPaperWidth { get; set; } = 1200;
    public double DirectoryRemarkWidth { get; set; } = 1400;
    public double DirectoryRowHeight { get; set; } = 650;
    public double DirectoryTextHeightRatio { get; set; } = 0.42;
    public string DirectoryTextStyleName { get; set; } = "宋体";
    public int DirectoryColorIndex { get; set; } = 7;
    public int DirectorySettingsVersion { get; set; }
    public double DirectoryTextHeight { get; set; } = 450;
    public double DirectoryTextWidthFactor { get; set; } = 0.7;
    public string DirectoryLayerName { get; set; } = "0";
    public bool DirectoryDrawHeader { get; set; } = true;
    public bool DirectoryDrawGridLines { get; set; } = true;
    /// <summary>生成目录时询问单栏最大高度并启用向右分栏（右栏重复表头）。默认关闭。</summary>
    public bool DirectoryAskTableBreak { get; set; }
    // ===== [二开-功能1] 新增开始：目录图号统一前缀 =====
    /// <summary>[二开-功能1] 生成图纸目录时，是否为图号统一加上前缀文本。默认关闭，保持原版行为。</summary>
    public bool DirectoryDrawingNumberPrefixEnabled { get; set; }
    /// <summary>[二开-功能1] 图号统一前缀文本，例如 "暖施-"。仅当 DirectoryDrawingNumberPrefixEnabled 开启时生效。</summary>
    public string DirectoryDrawingNumberPrefix { get; set; } = "";
    // ===== [二开-功能1] 新增结束 =====
    public List<DirectoryColumnSetting> DirectoryColumns { get; set; } = new();
    /// <summary>
    /// 用户自定义打印比例，语义与内置比例一致：图面尺寸 / 比例 = 纸张毫米尺寸。
    /// &gt;1 表示 1:N（如 143 表示 1:143）；&lt;1 表示放大比例（如 0.25 表示 4:1）。
    /// </summary>
    public List<double> CustomScales { get; set; } = new();
    /// <summary>
    /// 用户在「比例设置」中删除的内置比例。内置比例本身只读，
    /// 删除动作记录在此列表中，识别时从内置比例集合里剔除对应项。
    /// </summary>
    public List<double> RemovedBuiltInScales { get; set; } = new();

    /// <summary>
    /// 「属性框配置 → 图框块名限定设置」：限定可作为图框识别的图块块名。
    /// 多个块名用英文逗号分隔，支持 CAD 通配符（* ? #）；空字符串表示不限定，
    /// 按原有逻辑识别所有图块与散线图元。
    /// </summary>
    public string FrameBlockNameFilter { get; set; } = "";

    /// <summary>
    /// 「属性框配置 → 图框块名限定设置 → 仅识别块图框」：勾选后，通用型批量打印
    /// 只把命中图框块名限定、通过图签 TAG 验证且尺寸符合 GB/T 14689 标准图幅
    /// （A0~A4 基础幅面及其规定的加长图幅）的图块识别为打印区域；其余图块、
    /// 矩形、首尾相连四线构成的类矩形图元一律不参与打印区域识别。
    /// 不勾选时按原有规则扫描图块与矩形。
    /// </summary>
    public bool FrameBlockOnlyMode { get; set; }

    /// <summary>「属性框配置」图签属性标记（TAG）映射：图号。留空表示不参与识别。</summary>
    public string TitleBlockTagDrawingNumber { get; set; } = "图号";
    /// <summary>图签属性标记映射：版次。留空表示不参与识别。</summary>
    public string TitleBlockTagRevision { get; set; } = "";
    /// <summary>图签属性标记映射：图名。留空表示不参与识别。</summary>
    public string TitleBlockTagTitle { get; set; } = "图名";
    /// <summary>图签属性标记映射：日期。留空表示不参与识别。</summary>
    public string TitleBlockTagDate { get; set; } = "";
    /// <summary>图签属性标记映射：信息1。留空表示不参与识别。</summary>
    public string TitleBlockTagInfo1 { get; set; } = "";
    /// <summary>图签属性标记映射：信息2。留空表示不参与识别。</summary>
    public string TitleBlockTagInfo2 { get; set; } = "";
}

public static class AppSettingsStore
{
    // 仅允许 Windows 文件名可安全使用的连接符；明确排除 \\ / : * ? " < > | 等非法字符。
    private static readonly HashSet<string> AllowedFileNameSeparators = new(StringComparer.Ordinal)
    {
        "_", " ", "+", "-", ".", "~", "=", ""
    };

    public static string Path =>
        System.IO.Path.Combine(TitleBlockLibraryStore.DefaultDirectory, "Settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(Path))
            {
                return LoadFrom(Path);
            }

            var backupPath = Path + ".bak";
            return File.Exists(backupPath) ? LoadFrom(backupPath) : Normalize(new AppSettings());
        }
        catch
        {
            var backupPath = Path + ".bak";
            if (File.Exists(backupPath))
            {
                try
                {
                    return LoadFrom(backupPath);
                }
                catch
                {
                }
            }

            return Normalize(new AppSettings());
        }
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(TitleBlockLibraryStore.DefaultDirectory);
        var json = JsonConvert.SerializeObject(Normalize(settings), Formatting.Indented);
        WriteAtomically(Path, json);
    }

    /// <summary>
    /// 非关键的“记住上次选择”保存：失败时只记日志、不抛异常，避免设置文件被杀毒软件或
    /// 另一个 CAD 实例短暂占用时打断窗口初始化或打印流程。
    /// </summary>
    public static bool TrySave(AppSettings settings, out Exception? error)
    {
        try
        {
            Save(settings);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex;
            try
            {
                System.Diagnostics.Debug.WriteLine("保存设置失败: " + ex);
                BatchPlotLogger.AddPending("WARN", $"保存设置失败（已忽略）: {Path}: {ex.Message}");
            }
            catch
            {
            }

            return false;
        }
    }

    /// <summary>显式保存失败时给用户看的提示文本。</summary>
    public static string FormatSaveError(Exception error)
        => $"设置保存失败：{error?.Message}\n设置文件可能被杀毒软件或另一个 CAD 占用，请稍后重试。";

    /// <summary>非关键保存的简写，失败时忽略（已记日志）。</summary>
    public static bool TrySave(AppSettings settings) => TrySave(settings, out _);

    public static AppSettings Default()
    {
        return Normalize(new AppSettings());
    }

    private static AppSettings Normalize(AppSettings settings)
    {
        // 旧版 Settings.json 不包含该字段时会得到枚举默认值 DrawingNumber；
        // 对异常整数再做一次兜底，避免损坏配置让排序行为不可预测。
        if (settings.RectangleBatchSortMode.HasValue &&
            !Enum.IsDefined(typeof(TitleBlockSortMode), settings.RectangleBatchSortMode.Value))
        {
            settings.RectangleBatchSortMode = null;
        }
        if (!Enum.IsDefined(typeof(TitleBlockSortMode), settings.TitleBlockBatchSortMode))
        {
            settings.TitleBlockBatchSortMode = TitleBlockSortMode.DrawingNumber;
        }

        // 旧版 Settings.json 没有 MergePdfMode，反序列化后为默认值 All（保持原有「全部合并」行为）；
        // 只有异常整数才需要兜底，避免损坏配置让合并粒度不可预测。
        if (!Enum.IsDefined(typeof(PlotMergeMode), settings.MergePdfMode))
        {
            settings.MergePdfMode = PlotMergeMode.All;
        }

        // 输出 DWG/DXF 的保存版本：认不出的写法收敛到「当前 CAD 版本」。
        // 手改 Settings.json 写进不存在的版本名时，宁可静默回到默认，也不要让它一路传到
        // SaveAs / DxfOut 变成「未定义 DwgVersion」的运行期异常。
        settings.DwgOutputSaveVersion = OutputSaveVersion.Normalize(settings.DwgOutputSaveVersion);
        settings.DxfOutputSaveVersion = OutputSaveVersion.Normalize(settings.DxfOutputSaveVersion);

        if (settings.PaperMatchToleranceMm <= 0)
        {
            settings.PaperMatchToleranceMm = 1.0;
        }

        if (settings.LongPaperSnapToleranceMm <= 0)
        {
            settings.LongPaperSnapToleranceMm = 3.0;
        }

        // 命令快捷键：去掉未知命令、非法别名和被多个命令重复占用的别名。
        settings.CommandAliases = CommandAliasManager.NormalizeAliases(settings.CommandAliases);

        if (settings.DirectoryIndexWidth <= 0)
        {
            settings.DirectoryIndexWidth = 900;
        }

        if (settings.DirectoryNumberWidth <= 0)
        {
            settings.DirectoryNumberWidth = 3200;
        }

        if (settings.DirectoryTitleWidth <= 0)
        {
            settings.DirectoryTitleWidth = 5200;
        }

        if (settings.DirectoryPaperWidth <= 0)
        {
            settings.DirectoryPaperWidth = 1200;
        }

        if (settings.DirectoryRemarkWidth <= 0)
        {
            settings.DirectoryRemarkWidth = 1400;
        }

        if (settings.DirectoryRowHeight <= 0)
        {
            settings.DirectoryRowHeight = 650;
        }

        if (settings.DirectoryTextHeightRatio <= 0 || settings.DirectoryTextHeightRatio > 0.9)
        {
            settings.DirectoryTextHeightRatio = 0.42;
        }

        settings.DirectoryTextStyleName ??= "";
        if (settings.DirectoryColorIndex < 0 || settings.DirectoryColorIndex > 256)
        {
            settings.DirectoryColorIndex = 7;
        }

        // 目录设置第 2 版把早期默认字高 300 调整为 450；只迁移旧版默认值，用户后续主动输入 300 仍会保留。
        if (settings.DirectorySettingsVersion < 2)
        {
            if (settings.DirectoryTextHeight <= 0 || Math.Abs(settings.DirectoryTextHeight - 300) < 1e-6)
            {
                settings.DirectoryTextHeight = 450;
            }
            settings.DirectorySettingsVersion = 2;
        }
        else if (settings.DirectoryTextHeight <= 0)
        {
            settings.DirectoryTextHeight = Math.Max(1, settings.DirectoryRowHeight * settings.DirectoryTextHeightRatio);
        }

        if (settings.DirectoryTextWidthFactor <= 0 || settings.DirectoryTextWidthFactor > 10)
        {
            settings.DirectoryTextWidthFactor = 0.7;
        }

        settings.DirectoryLayerName = string.IsNullOrWhiteSpace(settings.DirectoryLayerName)
            ? "0"
            : settings.DirectoryLayerName.Trim();

        settings.DirectoryColumns = NormalizeDirectoryColumns(settings);
        if (settings.DirectorySettingsVersion < 3)
        {
            ApplyDirectoryVersion3Defaults(settings);
            settings.DirectorySettingsVersion = 3;
        }
        SyncLegacyDirectoryWidths(settings);
        if (settings.PaperMarginMm == 0)
        {
            settings.PaperMarginMm = 1; // 0 无意义，默认1mm缩比例模式
        }

        settings.PdfFileNameSeparator = NormalizeFileNameSeparator(settings.PdfFileNameSeparator);
        if (settings.PdfFileNameFields == null || settings.PdfFileNameFields.Count == 0)
        {
            settings.PdfFileNameFields = new List<string> { "DrawingNumber", "Title" };
        }
        else
        {
            // 显式保序去重，不依赖 Enumerable.Distinct 的内部实现顺序
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var deduped = new List<string>();
            foreach (var item in settings.PdfFileNameFields)
            {
                if (seen.Add(item))
                    deduped.Add(item);
            }
            settings.PdfFileNameFields = deduped;
        }

        // 图号为文件名必选字段
        if (!settings.PdfFileNameFields.Any(f => string.Equals(f, "DrawingNumber", StringComparison.OrdinalIgnoreCase)))
        {
            settings.PdfFileNameFields.Add("DrawingNumber");
        }

        // 旧版使用“字段列表 + 连接符”。第一次读取旧配置时转换为等价的规则字符串，
        // 保留用户原有的字段顺序和连接符；之后仅以规则字符串生成文件名。
        if (string.IsNullOrWhiteSpace(settings.PdfFileNamePattern))
        {
            settings.PdfFileNamePattern = BuildLegacyFileNamePattern(
                settings.PdfFileNameFields,
                settings.PdfFileNameSeparator);
        }

        if (settings.FileNameSequenceDigits < 0 || settings.FileNameSequenceDigits > 10)
        {
            settings.FileNameSequenceDigits = 2;
        }
        if (settings.FileNameSequenceStartNumber < 0)
        {
            settings.FileNameSequenceStartNumber = 1;
        }

        settings.RemovedBuiltInScales = NormalizeRemovedBuiltInScales(settings.RemovedBuiltInScales);
        settings.CustomScales = NormalizeCustomScales(settings.CustomScales, settings.RemovedBuiltInScales);
        settings.FrameBlockNameFilter = (settings.FrameBlockNameFilter ?? "").Trim();
        settings.TitleBlockTagDrawingNumber = (settings.TitleBlockTagDrawingNumber ?? "").Trim();
        settings.TitleBlockTagRevision = (settings.TitleBlockTagRevision ?? "").Trim();
        settings.TitleBlockTagTitle = (settings.TitleBlockTagTitle ?? "").Trim();
        settings.TitleBlockTagDate = (settings.TitleBlockTagDate ?? "").Trim();
        settings.TitleBlockTagInfo1 = (settings.TitleBlockTagInfo1 ?? "").Trim();
        settings.TitleBlockTagInfo2 = (settings.TitleBlockTagInfo2 ?? "").Trim();
        settings.RasterExportDpi = RasterExportSettings.NormalizeDpi(settings.RasterExportDpi);
        settings.RasterExportJpegQuality = RasterExportSettings.NormalizeJpegQuality(settings.RasterExportJpegQuality);

        // [二开-保存路径] 保存路径模式校验：0/1/2 都合法并保持记忆，不再强制改回 2。
        // 非法索引回落到 0（源文件路径，与原版默认一致）。
        // 现有主线 Settings.json 没有 SavePathMode 时，属性默认 0，升级后仍为「源文件路径」。
        // 兼容早期二开 r3/r4：只有 UseCustomOutputDirectory=true、SavePathMode 仍为 0 时，视为「指定文件夹」。
        if (settings.SavePathMode < 0 || settings.SavePathMode > 2)
        {
            settings.SavePathMode = 0;
        }
        if (settings.UseCustomOutputDirectory && settings.SavePathMode == 0)
        {
            settings.SavePathMode = 2;
        }
        // 与 SavePathMode 保持一致：指定文件夹模式才置 UseCustomOutputDirectory 为 true。
        settings.UseCustomOutputDirectory = settings.SavePathMode == 2;
        if (settings.CustomOutputDirectoryPath == null)
        {
            settings.CustomOutputDirectoryPath = "";
        }

        return settings;
    }

    /// <summary>
    /// 自定义比例兜底校验：剔除非法值、按 1e-6 容差去重、剔除与内置比例重复的项并升序排列。
    /// </summary>
    private static List<double> NormalizeRemovedBuiltInScales(List<double>? scales)
    {
        var normalized = new List<double>();
        if (scales != null)
        {
            foreach (var scale in scales)
            {
                if (scale <= 0
                    || normalized.Any(x => Math.Abs(x - scale) < 1e-6)
                    || !PaperSizeDetector.BuiltInScales.Any(x => Math.Abs(x - scale) < 1e-6))
                {
                    continue;
                }

                normalized.Add(scale);
            }
        }

        normalized.Sort();
        return normalized;
    }

private static List<double> NormalizeCustomScales(List<double>? scales, List<double>? removedBuiltInScales = null)
    {
        var removed = removedBuiltInScales ?? new List<double>();
        bool IsRemovedBuiltIn(double scale) => removed.Any(x => Math.Abs(x - scale) < 1e-6);
        var normalized = new List<double>();
        if (scales != null)
        {
            foreach (var scale in scales)
            {
                if (scale <= 0
                    || normalized.Any(x => Math.Abs(x - scale) < 1e-6)
                    || (PaperSizeDetector.BuiltInScales.Any(x => Math.Abs(x - scale) < 1e-6) && !IsRemovedBuiltIn(scale)))
                {
                    continue;
                }

                normalized.Add(scale);
            }
        }

        normalized.Sort();
        return normalized;
    }

    /// <summary>
    /// 已删除内置比例校验：只保留确实是内置比例的值，按 1e-6 容差去重并升序排列。
    /// </summary>

    private static List<DirectoryColumnSetting> NormalizeDirectoryColumns(AppSettings settings)
    {
        // 列定义必须与 PlotJob 中真实保存的图框识别字段一一对应，避免界面出现无法生成内容的“展示列”。
        var defaults = CreateDefaultDirectoryColumns(settings);
        if (settings.DirectoryColumns == null || settings.DirectoryColumns.Count == 0)
        {
            return defaults;
        }

        var defaultByKey = defaults.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
        var normalized = new List<DirectoryColumnSetting>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var column in settings.DirectoryColumns)
        {
            if (column == null || !defaultByKey.TryGetValue(column.Key ?? "", out var fallback) || !seen.Add(fallback.Key))
            {
                continue;
            }

            normalized.Add(new DirectoryColumnSetting
            {
                Key = fallback.Key,
                Header = string.IsNullOrWhiteSpace(column.Header) ? fallback.Header : column.Header.Trim(),
                Enabled = column.Enabled,
                Centered = column.Centered,
                Width = column.Width > 0 ? column.Width : fallback.Width
            });
        }

        // 新版本新增识别字段时只补到列表末尾且默认停用，不改变用户已经保存的目录版式。
        foreach (var fallback in defaults.Where(x => !seen.Contains(x.Key)))
        {
            var added = fallback.Clone();
            added.Enabled = false;
            normalized.Add(added);
        }

        return normalized;
    }

    private static List<DirectoryColumnSetting> CreateDefaultDirectoryColumns(AppSettings settings)
    {
        return new List<DirectoryColumnSetting>
        {
            new() { Key = "Sequence", Header = "序号", Enabled = true, Centered = true, Width = settings.DirectoryIndexWidth },
            new() { Key = "DrawingNumber", Header = "图号", Enabled = true, Centered = true, Width = settings.DirectoryNumberWidth },
            new() { Key = "Title", Header = "图名", Enabled = true, Centered = true, Width = settings.DirectoryTitleWidth },
            new() { Key = "PaperName", Header = "图幅", Enabled = true, Centered = true, Width = settings.DirectoryPaperWidth },
            new() { Key = "Revision", Header = "版次", Enabled = false, Centered = true, Width = 2800 },
            new() { Key = "Date", Header = "日期", Enabled = false, Centered = true, Width = 2000 },
            new() { Key = "Phase", Header = "设计阶段", Enabled = false, Centered = true, Width = 2400 },
            new() { Key = "Info1", Header = "信息1", Enabled = false, Centered = true, Width = 2000 },
            new() { Key = "Info2", Header = "信息2", Enabled = false, Centered = true, Width = 2000 },
            new() { Key = "ProjectName", Header = "工程名称", Enabled = false, Centered = true, Width = 4000 },
            new() { Key = "DrawingScale", Header = "比例", Enabled = false, Centered = true, Width = 2000 }
        };
    }

    private static void ApplyDirectoryVersion3Defaults(AppSettings settings)
    {
        // 第 3 版统一初始顺序和勾选状态；完成一次迁移后，后续由用户保存的个性化顺序不再被覆盖。
        var order = new[] { "Sequence", "DrawingNumber", "Title", "PaperName", "Revision", "Date", "Phase", "Info1", "Info2" };
        var enabled = new HashSet<string>(
            new[] { "Sequence", "DrawingNumber", "Title", "PaperName" },
            StringComparer.OrdinalIgnoreCase);
        var byKey = settings.DirectoryColumns.ToDictionary(x => x.Key, StringComparer.OrdinalIgnoreCase);
        settings.DirectoryColumns = order
            .Where(byKey.ContainsKey)
            .Select(key =>
            {
                var column = byKey[key];
                column.Enabled = enabled.Contains(key);
                column.Centered = true;
                return column;
            })
            .ToList();
        settings.DirectoryDrawHeader = true;
        settings.DirectoryDrawGridLines = true;
        settings.DirectoryLayerName = "0";
        settings.DirectoryTextStyleName = "宋体";
    }

    private static void SyncLegacyDirectoryWidths(AppSettings settings)
    {
        // 同步旧字段，确保旧版调用路径或用户降级加载配置时仍能得到前五列的有效尺寸。
        settings.DirectoryIndexWidth = FindDirectoryWidth(settings, "Sequence", settings.DirectoryIndexWidth);
        settings.DirectoryNumberWidth = FindDirectoryWidth(settings, "DrawingNumber", settings.DirectoryNumberWidth);
        settings.DirectoryTitleWidth = FindDirectoryWidth(settings, "Title", settings.DirectoryTitleWidth);
        settings.DirectoryPaperWidth = FindDirectoryWidth(settings, "PaperName", settings.DirectoryPaperWidth);
        settings.DirectoryRemarkWidth = Math.Max(1, settings.DirectoryRemarkWidth);
    }

    private static double FindDirectoryWidth(AppSettings settings, string key, double fallback)
    {
        return settings.DirectoryColumns.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase))?.Width
            ?? Math.Max(1, fallback);
    }

    public static string NormalizeFileNameSeparator(string? separator)
    {
        return AllowedFileNameSeparators.Contains(separator ?? "_") ? separator ?? "_" : "_";
    }

    private static string BuildLegacyFileNamePattern(IEnumerable<string> fieldKeys, string separator)
    {
        var tokens = new List<string>();
        foreach (var key in fieldKeys)
        {
            var token = key switch
            {
                "DrawingNumber" => "A",
                "Revision" => "B",
                "Title" => "C",
                "Date" => "D",
                "Info1" => "E",
                "Info2" => "F",
                "Phase" => "G",
                "PaperName" => "T",
                "Sequence" => "N",
                _ => ""
            };
            if (token.Length > 0)
            {
                tokens.Add(token);
            }
        }

        return tokens.Count > 0 ? string.Join(separator, tokens) : "A_C";
    }

    private static void WriteAtomically(string path, string contents)
    {
        // 唯一临时文件 + 占用重试 + 覆盖复制兜底，见 AtomicFileWriter。
        AtomicFileWriter.Write(path, contents);
    }

    private static AppSettings LoadFrom(string path)
    {
        var json = File.ReadAllText(path);
        return Normalize(JsonConvert.DeserializeObject<AppSettings>(json) ?? new AppSettings());
    }
}
