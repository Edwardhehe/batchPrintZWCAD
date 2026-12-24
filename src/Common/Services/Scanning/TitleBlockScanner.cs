using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
#if AUTOCAD
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
#else
using ZwSoft.ZwCAD.ApplicationServices;
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.Geometry;
#endif

namespace ZwcadBatchPlot;

public static class TitleBlockScanner
{
    public static List<PlotJob> Scan(Document doc, TitleBlockLibrary library)
    {
        var sourceName = string.IsNullOrWhiteSpace(doc.Database.Filename)
            ? doc.Name
            : doc.Database.Filename;
        return Scan(
            doc.Database,
            library,
            sourceName,
            null,
            TitleBlockScanScope.AllSpaces,
            GetCurrentSpaceName(doc.Database),
            null,
            CadCoordinateSystem.CreateModelContext(doc.Editor, doc.Database.TileMode));
    }

    /// <summary>
    /// 扫描当前图：先按公共类型过滤收集候选块参照，再识别（与框选扫描同一套过滤规则）。
    /// </summary>
    public static List<PlotJob> Scan(
        Document doc,
        TitleBlockLibrary library,
        TitleBlockScanScope scope,
        double? paperMatchToleranceMm = null,
        ISet<string>? allowedLayoutNames = null)
    {
        var currentSpaceName = GetCurrentSpaceName(doc.Database);
        var candidateIds = ScanCandidateFilter.CollectInLayouts(
            doc.Database,
            (layout, owner) => ShouldScanLayout(layout, owner, scope, currentSpaceName, allowedLayoutNames),
            ScanCandidateFilter.IsTitleBlockCandidate);
        return Scan(doc, library, candidateIds, paperMatchToleranceMm);
    }

    public static List<PlotJob> Scan(Document doc, TitleBlockLibrary library, Extents3d? scanWindow, double? paperMatchToleranceMm = null)
    {
        var sourceName = string.IsNullOrWhiteSpace(doc.Database.Filename)
            ? doc.Name
            : doc.Database.Filename;
        return Scan(
            doc.Database,
            library,
            sourceName,
            scanWindow,
            TitleBlockScanScope.CurrentSpace,
            GetCurrentSpaceName(doc.Database),
            paperMatchToleranceMm,
            CadCoordinateSystem.CreateModelContext(doc.Editor, doc.Database.TileMode));
    }

    /// <summary>
    /// 按用户框选的 UCS 矩形扫描当前空间。筛选和任务坐标使用同一个上下文，
    /// 禁止把旋转矩形提前压成 WCS 包围盒。
    /// </summary>
    public static List<PlotJob> Scan(
        Document doc,
        TitleBlockLibrary library,
        CadSelectionWindow scanWindow,
        double? paperMatchToleranceMm = null)
    {
        var sourceName = string.IsNullOrWhiteSpace(doc.Database.Filename)
            ? doc.Name
            : doc.Database.Filename;
        return Scan(
                doc.Database,
                library,
                sourceName,
                null,
                TitleBlockScanScope.CurrentSpace,
                GetCurrentSpaceName(doc.Database),
                paperMatchToleranceMm,
                scanWindow)
            .Where(job => scanWindow.IntersectsWorldPoints(CadSelectionWindow.GetJobWorldCorners(job)))
            .ToList();
    }

    /// <summary>
    /// 只扫描给定的块参照 ObjectId（选择阶段通常已过滤为 INSERT）。
    /// 空或 null 返回空列表；无法打开、非块参照或非布局内对象会被忽略。
    /// </summary>
    public static List<PlotJob> Scan(
        Document doc,
        TitleBlockLibrary library,
        IEnumerable<ObjectId>? selectedIds,
        double? paperMatchToleranceMm = null)
    {
        var sourceName = string.IsNullOrWhiteSpace(doc.Database.Filename)
            ? doc.Name
            : doc.Database.Filename;
        return ScanSelected(
            doc.Database,
            library,
            sourceName,
            selectedIds,
            paperMatchToleranceMm,
            CadCoordinateSystem.CreateModelContext(doc.Editor, doc.Database.TileMode));
    }

    public static List<PlotJob> Scan(Database db, TitleBlockLibrary library, string sourceName)
    {
        return Scan(db, library, sourceName, null);
    }

    public static List<PlotJob> Scan(Database db, TitleBlockLibrary library, string sourceName, Extents3d? scanWindow)
    {
        return Scan(db, library, sourceName, scanWindow, TitleBlockScanScope.AllSpaces, null);
    }

    public static List<PlotJob> Scan(
        Database db,
        TitleBlockLibrary library,
        string sourceName,
        Extents3d? scanWindow,
        TitleBlockScanScope scope,
        string? currentSpaceName = null,
        double? paperMatchToleranceMm = null,
        CadSelectionWindow? modelCoordinateContext = null,
        ISet<string>? allowedLayoutNames = null)
    {
        var storedSettings = AppSettingsStore.Load();
        var effectivePaperToleranceMm = paperMatchToleranceMm ?? storedSettings.PaperMatchToleranceMm;
        if (string.IsNullOrWhiteSpace(sourceName))
        {
            sourceName = db.Filename;
        }

        TitleBlockScanCaches.Begin();
        try
        {
            return ScanCore(
                db,
                library,
                sourceName,
                scanWindow,
                scope,
                currentSpaceName,
                effectivePaperToleranceMm,
                modelCoordinateContext ?? CadCoordinateSystem.ReadModelContext(db),
                allowedLayoutNames);
        }
        finally
        {
            TitleBlockScanCaches.End();
        }
    }

    private static List<PlotJob> ScanCore(
        Database db,
        TitleBlockLibrary library,
        string sourceName,
        Extents3d? scanWindow,
        TitleBlockScanScope scope,
        string? currentSpaceName,
        double effectivePaperToleranceMm,
        CadSelectionWindow? modelCoordinateContext,
        ISet<string>? allowedLayoutNames)
    {
        // 无几何窗口时：先公共类型过滤收集候选 ObjectId，再走与框选扫描相同的识别路径。
        if (scanWindow == null)
        {
            var candidateIds = ScanCandidateFilter.CollectInLayouts(
                db,
                (layout, owner) => ShouldScanLayout(layout, owner, scope, currentSpaceName, allowedLayoutNames),
                ScanCandidateFilter.IsTitleBlockCandidate);
            var storedForSelected = AppSettingsStore.Load();
            return ScanSelectedCore(
                db,
                library,
                sourceName,
                candidateIds,
                effectivePaperToleranceMm,
                modelCoordinateContext,
                storedForSelected);
        }

        var jobs = new List<PlotJob>();
        var warnings = new List<string>();
        var storedSettings = AppSettingsStore.Load();

        using var tr = db.TransactionManager.StartTransaction();
        var blockTable = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);

        var libraryIndex = new TitleBlockLibraryIndex(library);

        var matchIndex = 0;
        foreach (ObjectId recordId in blockTable)
        {
            var owner = (BlockTableRecord)tr.GetObject(recordId, OpenMode.ForRead);
            if (!owner.IsLayout)
            {
                continue;
            }

            var layout = (Layout)tr.GetObject(owner.LayoutId, OpenMode.ForRead);
            var spaceName = layout.LayoutName;
            if (!ShouldScanLayout(layout, owner, scope, currentSpaceName, allowedLayoutNames))
            {
                continue;
            }

            var ownerTextCache = BuildOwnerTextCacheOnce(tr, owner, libraryIndex.NameParts, spaceName, warnings);

            foreach (ObjectId id in owner)
            {
                var obj = tr.GetObject(id, OpenMode.ForRead, false);
                if (!ScanCandidateFilter.IsTitleBlockCandidate(obj))
                {
                    continue;
                }

                var blockRef = (BlockReference)obj;

                var job = TryCreateJobFromBlockReference(
                    tr,
                    blockRef,
                    layout,
                    owner,
                    libraryIndex,
                    ownerTextCache,
                    scanWindow,
                    modelCoordinateContext,
                    effectivePaperToleranceMm,
                    storedSettings,
                    sourceName,
                    matchIndex,
                    warnings);
                if (job != null)
                {
                    jobs.Add(job);
                    matchIndex++;
                }
            }
        }

        tr.Commit();
        LogScanWarnings(sourceName, warnings);
        return DeduplicateOverlappingJobs(jobs)
            .OrderBy(x => x.DrawingNumber, NaturalStringComparer.Instance)
            .ThenBy(x => Path.GetFileName(x.SourceFile), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// 将单个块参照匹配图框库并生成打印任务；无法匹配时返回 null。
    /// </summary>
    /// <summary>为真时只需要图框几何（角点），跳过文字缓存与字段文字提取。仅供通用型主导模式定位图框。</summary>
    [ThreadStatic]
    private static bool _cornersOnly;

    /// <summary>
    /// 只识别图框块位置（角点），不提取图名/图号等文字。供通用型“主导图框模式”定位图框用，
    /// 避免为了几何再跑一遍完整的文字提取。返回的作业文字字段为占位值，不可用于展示。
    /// </summary>
    internal static List<PlotJob> ScanFrameCornersOnly(
        Database db,
        TitleBlockLibrary library,
        string sourceName,
        ISet<string>? allowedLayoutNames)
    {
        var previous = _cornersOnly;
        _cornersOnly = true;
        try
        {
            return Scan(db, library, sourceName, null, TitleBlockScanScope.AllSpaces, null, null, null, allowedLayoutNames);
        }
        finally
        {
            _cornersOnly = previous;
        }
    }

    /// <summary>
    /// 每个空间只建立一次文字缓存，所有图框复用。按库名过滤建立失败时退回不过滤；
    /// 仍失败则用空缓存，绝不返回 null（null 会让每个字段区域重新遍历整张图，损坏图纸上会慢数十倍）。
    /// </summary>
    private static CadTextExtractor.OwnerTextCache BuildOwnerTextCacheOnce(
        Transaction tr,
        BlockTableRecord owner,
        HashSet<string>? libraryNameParts,
        string spaceName,
        List<string> warnings)
    {
        if (_cornersOnly)
        {
            return CadTextExtractor.EmptyOwnerTextCache();
        }

        try
        {
            return CadTextExtractor.BuildOwnerTextCache(tr, owner, libraryNameParts);
        }
        catch (Exception ex)
        {
            warnings.Add($"布局={spaceName} 文字缓存建立失败，改用不过滤块名重建: {ex.Message}");
        }

        try
        {
            return CadTextExtractor.BuildOwnerTextCache(tr, owner);
        }
        catch (Exception ex)
        {
            warnings.Add($"布局={spaceName} 文字缓存重建失败，所有者空间文字将不参与识别: {ex.Message}");
            return CadTextExtractor.EmptyOwnerTextCache();
        }
    }

    private static PlotJob? TryCreateJobFromBlockReference(
        Transaction tr,
        BlockReference blockRef,
        Layout layout,
        BlockTableRecord owner,
        TitleBlockLibraryIndex libraryIndex,
        CadTextExtractor.OwnerTextCache? ownerTextCache,
        Extents3d? scanWindow,
        CadSelectionWindow? modelCoordinateContext,
        double effectivePaperToleranceMm,
        AppSettings storedSettings,
        string sourceName,
        int matchIndex,
        List<string> warnings)
    {
        var spaceName = layout.LayoutName;
        string blockName;
        try
        {
            blockName = CadTextExtractor.GetBlockName(blockRef, tr);
        }
        catch (Exception ex)
        {
            warnings.Add($"布局={spaceName} 句柄={blockRef.Handle} 块名读取失败: {ex.Message}");
            return null;
        }

        // 图框库记录可能是“块名+可见性名”，图纸上块参照名通常只是外层块名；
        // 先用库名分段过滤无关块，再读取完整身份名，避免对全图块做嵌套递归。
        // 外部参照（含覆盖）本身的名字通常不在库里，图框块在参照内部：不能在这里早退，
        // 否则参照里的图框永远扫不到；改为放行到下面的嵌套匹配。
        var isExternalReference = IsExternalReferenceDefinition(tr, blockRef);
        if (!libraryIndex.IsPotentialTitleBlock(blockName) && !isExternalReference && !BindBlockName.HasBindPrefix(blockName))
        {
            return null;
        }

        string identityName;
        try
        {
            identityName = CadTextExtractor.GetLibraryIdentityName(blockRef, tr);
        }
        catch (Exception ex)
        {
            warnings.Add($"布局={spaceName} 句柄={blockRef.Handle} 身份名读取失败: {ex.Message}");
            return null;
        }

        var definition = libraryIndex.TryGet(identityName);

        // 可见性身份未入库时，再按旧规则找：当前可见内层块，或仅外层块名。
        Matrix3d effectiveBlockTransform = blockRef.BlockTransform;
        string effectiveBlockName = identityName;
        ObjectId frameDefinitionId = blockRef.BlockTableRecord;
        // 嵌套匹配时需记录从内层块定义到外层块定义空间的累积变换，用于后续 region 坐标对齐。
        Matrix3d nestedToOuter = Matrix3d.Identity;
        bool isNestedMatch = false;
        // 嵌套匹配：旧版「外层+内层」复合名，以及外部参照 / 绑定块（内层块名可能带 $n$ 前缀）。
        if (definition == null
            && (libraryIndex.ShouldAttemptNestedMatch(blockName)
                || isExternalReference
                || BindBlockName.HasBindPrefix(blockName)))
        {
            definition = ResolveNestedLibraryMatch(
                tr,
                blockRef,
                blockName,
                libraryIndex,
                out var nestedTransform,
                out var nestedDefinitionId);
            if (definition != null)
            {
                effectiveBlockTransform = nestedTransform * blockRef.BlockTransform;
                effectiveBlockName = definition.BlockName;
                nestedToOuter = nestedTransform;
                frameDefinitionId = nestedDefinitionId;
                isNestedMatch = true;
            }
        }

        if (definition == null && !string.Equals(identityName, blockName, StringComparison.OrdinalIgnoreCase))
        {
            definition = libraryIndex.TryGet(blockName);
            if (definition != null)
            {
                effectiveBlockName = definition.BlockName;
            }
        }
        else if (definition != null)
        {
            effectiveBlockName = definition.BlockName;
        }

        if (definition == null)
        {
            if (isExternalReference || BindBlockName.HasBindPrefix(blockName))
            {
                RecordUnmatchedReference(sourceName, spaceName, blockName);
            }

            return null;
        }

        Extents3d extents;
        LocalRectangle titleRegion;
        LocalRectangle numberRegion;
        LocalRectangle dateRegion = new();
        LocalRectangle revisionRegion = new();
        LocalRectangle phaseRegion = new();
        LocalRectangle info1Region = new();
        LocalRectangle info2Region = new();
        RegionCoordinateMode coordinateMode;
        LocalRectangle referenceFrame;
        try
        {
            coordinateMode = GetCoordinateMode(definition);
            referenceFrame = ResolveReferenceFrame(
                tr,
                definition,
                blockRef,
                frameDefinitionId,
                effectiveBlockTransform,
                coordinateMode);
            extents = ResolveWorldExtents(definition, blockRef, effectiveBlockTransform, coordinateMode, referenceFrame);
            titleRegion = ResolveLocalRegion(definition.TitleRegion, effectiveBlockTransform, coordinateMode, referenceFrame);
            numberRegion = ResolveLocalRegion(definition.DrawingNumberRegion, effectiveBlockTransform, coordinateMode, referenceFrame);
            dateRegion = definition.DateRegion.HasArea()
                ? ResolveLocalRegion(definition.DateRegion, effectiveBlockTransform, coordinateMode, referenceFrame)
                : new LocalRectangle();
            revisionRegion = definition.RevisionRegion.HasArea()
                ? ResolveLocalRegion(definition.RevisionRegion, effectiveBlockTransform, coordinateMode, referenceFrame)
                : new LocalRectangle();
            phaseRegion = definition.PhaseRegion.HasArea()
                ? ResolveLocalRegion(definition.PhaseRegion, effectiveBlockTransform, coordinateMode, referenceFrame)
                : new LocalRectangle();
            info1Region = definition.Info1Region.HasArea()
                ? ResolveLocalRegion(definition.Info1Region, effectiveBlockTransform, coordinateMode, referenceFrame)
                : new LocalRectangle();
            info2Region = definition.Info2Region.HasArea()
                ? ResolveLocalRegion(definition.Info2Region, effectiveBlockTransform, coordinateMode, referenceFrame)
                : new LocalRectangle();

            // 嵌套匹配时 ResolveLocalRegion 返回的 region 处于内层块定义空间，
            // 而 ExtractRegionText 从外层 blockRef 定义空间起算，三种坐标模式都需统一坐标系。
            if (isNestedMatch)
            {
                titleRegion = TransformLocalRegion(titleRegion, nestedToOuter);
                numberRegion = TransformLocalRegion(numberRegion, nestedToOuter);
                if (dateRegion.HasArea())
                    dateRegion = TransformLocalRegion(dateRegion, nestedToOuter);
                if (revisionRegion.HasArea())
                    revisionRegion = TransformLocalRegion(revisionRegion, nestedToOuter);
                if (phaseRegion.HasArea())
                    phaseRegion = TransformLocalRegion(phaseRegion, nestedToOuter);
                if (info1Region.HasArea())
                    info1Region = TransformLocalRegion(info1Region, nestedToOuter);
                if (info2Region.HasArea())
                    info2Region = TransformLocalRegion(info2Region, nestedToOuter);
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"布局={spaceName} 块={blockName} 句柄={blockRef.Handle} 坐标解析失败: {ex.Message}");
            return null;
        }

        if (scanWindow.HasValue && !Intersects(extents, scanWindow.Value))
        {
            return null;
        }

        // 识别与显示不能用 extents 包围盒宽高——块参照带旋转角时包围盒比实际边长大（45° 约放大 √2 倍），
        // 会误判比例和图幅。与矩形框扫描同理，识别和显示改用 wcsCorners 相邻角点的实际边长。

        // 计算打印区域的 4 个实际 WCS 角点（含 BlockTransform 的缩放和旋转）
        // 不取包围盒，和矩形框扫描的 CornerPoints 同理：4 角 × WCS→DCS 只取一次包围盒
        var wcsCorners = ComputeWcsCorners(coordinateMode, referenceFrame, effectiveBlockTransform);
        var coordinateBounds = layout.ModelType && modelCoordinateContext != null
            ? modelCoordinateContext.GetAlignedFrameBounds(Enumerable.Range(0, 4)
                .Select(i => new Point3d(wcsCorners[2 * i], wcsCorners[2 * i + 1], 0)).ToArray())
            : null;
        var width = coordinateBounds != null && !modelCoordinateContext!.IsWorldCoordinateSystem
            ? coordinateBounds.MaxX - coordinateBounds.MinX
            : CornerDistance(wcsCorners, 0, 1);
        var height = coordinateBounds != null && !modelCoordinateContext!.IsWorldCoordinateSystem
            ? coordinateBounds.MaxY - coordinateBounds.MinY
            : CornerDistance(wcsCorners, 1, 2);

        var detectionOptions = PaperSizeDetector.CreateTitleBlockBatchOptions(effectivePaperToleranceMm, !layout.ModelType, storedSettings.LongPaperSnapToleranceMm, storedSettings.CustomScales, storedSettings.RemovedBuiltInScales);
        if (IsGenericDynamicPaperName(definition.PaperName))
        {
            // A2+ 中的 A2 是录入时已经确认的基础图幅，扫描只允许重新计算长边。
            // 比例由“录入打印范围 CAD 尺寸 / 录入纸张毫米尺寸”反推，不能再套模型空间默认 1:100。
            detectionOptions.PreferredPaperBaseName = GetGenericDynamicPaperBaseName(definition.PaperName);
            var recordedScale = InferRecordedPaperScale(definition);
            if (recordedScale > 0)
            {
                detectionOptions.PreferredScaleValue = recordedScale;
            }
        }

        // 固定图幅可用入库尺寸消除图框零头误差；A1+/A2+ 是可自由拉伸模板，
        // 入库宽高只代表录入时那一个实例，绝不能参与扫描候选排序。
        if (!IsGenericDynamicPaperName(definition.PaperName)
            && definition.PaperWidthMm > 0
            && definition.PaperHeightMm > 0)
        {
            detectionOptions.PreferredPaperWidthMm = definition.PaperWidthMm;
            detectionOptions.PreferredPaperHeightMm = definition.PaperHeightMm;
        }
        // 图框块的比例由当前外框短边与图框库录入纸张短边直接反推，不再受比例列表限制。
        // 比例列表仍只服务矩形框批打及旧库缺失纸张尺寸时的兼容回退。
        var hasArbitraryScalePaper = PaperSizeDetector.TryDetectTitleBlockAtArbitraryScale(
            width,
            height,
            definition.PaperName,
            definition.PaperWidthMm,
            definition.PaperHeightMm,
            effectivePaperToleranceMm,
            storedSettings.LongPaperSnapToleranceMm,
            out var arbitraryScalePaper);
        var detectedPaper = hasArbitraryScalePaper
            ? arbitraryScalePaper
            : PaperSizeDetector.Detect(width, height, detectionOptions);
        var paper = ApplyFixedPaper(definition, detectedPaper, width, height);
        string title;
        string number;
        string date = "";
        string revision = "";
        string phase = "";
        string info1 = "";
        string info2 = "";
        if (_cornersOnly)
        {
            title = "";
            number = "";
        }
        else
        try
        {
            var blockTextCache = CadTextExtractor.BuildBlockReferenceTextCache(tr, blockRef);
            title = CadTextExtractor.ExtractRegionText(tr, blockRef, owner, titleRegion, ownerTextCache, blockTextCache);
            number = CadTextExtractor.ExtractRegionText(tr, blockRef, owner, numberRegion, ownerTextCache, blockTextCache);
            if (dateRegion.HasArea())
                date = CadTextExtractor.ExtractRegionText(tr, blockRef, owner, dateRegion, ownerTextCache, blockTextCache);
            if (revisionRegion.HasArea())
                revision = CadTextExtractor.ExtractRegionText(tr, blockRef, owner, revisionRegion, ownerTextCache, blockTextCache);
            if (phaseRegion.HasArea())
                phase = CadTextExtractor.ExtractRegionText(tr, blockRef, owner, phaseRegion, ownerTextCache, blockTextCache);
            if (info1Region.HasArea())
                info1 = CadTextExtractor.ExtractRegionText(tr, blockRef, owner, info1Region, ownerTextCache, blockTextCache);
            if (info2Region.HasArea())
                info2 = CadTextExtractor.ExtractRegionText(tr, blockRef, owner, info2Region, ownerTextCache, blockTextCache);
        }
        catch (Exception ex)
        {
            warnings.Add($"布局={spaceName} 块={blockName} 句柄={blockRef.Handle} 文字提取失败: {ex.Message}");
            title = "";
            number = "";
        }

        // 嵌套匹配时输出诊断信息，方便排查深度嵌套场景下的字段提取问题。
        if (isNestedMatch)
        {
            if (dateRegion.HasArea() && string.IsNullOrWhiteSpace(date))
                warnings.Add($"布局={spaceName} 块={effectiveBlockName}(嵌套) 日期字段区域有定义但未提取到文字");
            if (revisionRegion.HasArea() && string.IsNullOrWhiteSpace(revision))
                warnings.Add($"布局={spaceName} 块={effectiveBlockName}(嵌套) 版次字段区域有定义但未提取到文字");
            if (phaseRegion.HasArea() && string.IsNullOrWhiteSpace(phase))
                warnings.Add($"布局={spaceName} 块={effectiveBlockName}(嵌套) 设计阶段字段区域有定义但未提取到文字");
            if (info1Region.HasArea() && string.IsNullOrWhiteSpace(info1))
                warnings.Add($"布局={spaceName} 块={effectiveBlockName}(嵌套) 信息1字段区域有定义但未提取到文字");
            if (info2Region.HasArea() && string.IsNullOrWhiteSpace(info2))
                warnings.Add($"布局={spaceName} 块={effectiveBlockName}(嵌套) 信息2字段区域有定义但未提取到文字");
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            title = "未识别图名";
        }

        if (string.IsNullOrWhiteSpace(number))
        {
            number = "未识别图号";
        }

        var boundaryNote = definition.HasPrintRegion ? "打印边界: 图框库框选边界" : "打印边界: 块外包框";
        if (coordinateMode == RegionCoordinateMode.World)
        {
            boundaryNote += "；图框库坐标模式: 图纸坐标";
        }
        else
        {
            boundaryNote += "；图框库坐标模式: 块内坐标";
        }

        // 与图框录入共用同一套最大闭合矩形/线包围盒规则，保证打印范围一致。
        var job = new PlotJob
        {
            SourceFile = sourceName,
            SpaceName = spaceName,
            IsPaperSpace = !layout.ModelType,
            LayoutTabOrder = layout.TabOrder,
            BlockName = effectiveBlockName,
            BlockHandle = blockRef.Handle.ToString(),
            MatchIndex = matchIndex,
            DrawingNumber = number,
            Title = title,
            Date = date,
            Revision = revision,
            Phase = phase,
            Info1 = info1,
            Info2 = info2,
            CadDrawingNumber = number,
            CadTitle = title,
            CadDate = date,
            CadRevision = revision,
            CadPhase = phase,
            CadInfo1 = info1,
            CadInfo2 = info2,
            PaperName = paper.PaperName,
            ScaleText = paper.ScaleText,
            SizeText = $"{Math.Abs(width):0.##} x {Math.Abs(height):0.##}",
            PaperSizeText = $"{paper.PaperWidthMm:0.##} x {paper.PaperHeightMm:0.##} mm",
            DetectionNote = $"{boundaryNote}; {paper.Note}",
            PaperWidthMm = paper.PaperWidthMm,
            PaperHeightMm = paper.PaperHeightMm,
            DetectedRequiresCustomPaperRegistration = paper.RequiresCustomPaper,
            RequiresCustomPaperRegistration = paper.RequiresCustomPaper,
            MinX = extents.MinPoint.X,
            MinY = extents.MinPoint.Y,
            MaxX = extents.MaxPoint.X,
            MaxY = extents.MaxPoint.Y,
            CornerPoints = wcsCorners
        };
        if (layout.ModelType && modelCoordinateContext != null && coordinateBounds != null)
        {
            modelCoordinateContext.ApplyToJob(job, coordinateBounds);
        }


        return job;
    }

    /// <summary>
    /// 仅处理给定 ObjectId 集合中的块参照，复用与全图扫描相同的匹配与任务构建逻辑。
    /// </summary>
    private static List<PlotJob> ScanSelected(
        Database db,
        TitleBlockLibrary library,
        string sourceName,
        IEnumerable<ObjectId>? selectedIds,
        double? paperMatchToleranceMm,
        CadSelectionWindow? modelCoordinateContext)
    {
        if (selectedIds == null)
        {
            return new List<PlotJob>();
        }

        var idList = new List<ObjectId>();
        foreach (var id in selectedIds)
        {
            if (!id.IsNull)
            {
                idList.Add(id);
            }
        }

        if (idList.Count == 0)
        {
            return new List<PlotJob>();
        }

        var storedSettings = AppSettingsStore.Load();
        var effectivePaperToleranceMm = paperMatchToleranceMm ?? storedSettings.PaperMatchToleranceMm;
        if (string.IsNullOrWhiteSpace(sourceName))
        {
            sourceName = db.Filename;
        }

        TitleBlockScanCaches.Begin();
        try
        {
            return ScanSelectedCore(
                db,
                library,
                sourceName,
                idList,
                effectivePaperToleranceMm,
                modelCoordinateContext,
                storedSettings);
        }
        finally
        {
            TitleBlockScanCaches.End();
        }
    }

    private static List<PlotJob> ScanSelectedCore(
        Database db,
        TitleBlockLibrary library,
        string sourceName,
        IReadOnlyList<ObjectId> selectedIds,
        double effectivePaperToleranceMm,
        CadSelectionWindow? modelCoordinateContext,
        AppSettings storedSettings)
    {
        var jobs = new List<PlotJob>();
        var warnings = new List<string>();
        var libraryIndex = new TitleBlockLibraryIndex(library);
        var groups = new Dictionary<ObjectId, List<BlockReference>>();
        var owners = new Dictionary<ObjectId, (BlockTableRecord Owner, Layout Layout)>();

        using var tr = db.TransactionManager.StartTransaction();
        foreach (var id in selectedIds)
        {
            var blockRef = TryOpenBlockReference(tr, id);
            if (blockRef == null)
            {
                continue;
            }

            var ownerId = blockRef.OwnerId;
            if (ownerId.IsNull)
            {
                continue;
            }

            if (!owners.TryGetValue(ownerId, out var ownerInfo))
            {
                BlockTableRecord? owner;
                Layout? layout;
                try
                {
                    owner = tr.GetObject(ownerId, OpenMode.ForRead, false) as BlockTableRecord;
                    if (owner == null || !owner.IsLayout || owner.LayoutId.IsNull)
                    {
                        continue;
                    }

                    layout = tr.GetObject(owner.LayoutId, OpenMode.ForRead, false) as Layout;
                    if (layout == null)
                    {
                        continue;
                    }
                }
                catch
                {
                    continue;
                }

                ownerInfo = (owner, layout);
                owners[ownerId] = ownerInfo;
                groups[ownerId] = new List<BlockReference>();
            }

            groups[ownerId].Add(blockRef);
        }

        var matchIndex = 0;
        foreach (var pair in groups)
        {
            var (owner, layout) = owners[pair.Key];
            var spaceName = layout.LayoutName;
            var ownerTextCache = BuildOwnerTextCacheOnce(tr, owner, libraryIndex.NameParts, spaceName, warnings);

            foreach (var blockRef in pair.Value)
            {
                var job = TryCreateJobFromBlockReference(
                    tr,
                    blockRef,
                    layout,
                    owner,
                    libraryIndex,
                    ownerTextCache,
                    scanWindow: null,
                    modelCoordinateContext,
                    effectivePaperToleranceMm,
                    storedSettings,
                    sourceName,
                    matchIndex,
                    warnings);
                if (job != null)
                {
                    jobs.Add(job);
                    matchIndex++;
                }
            }
        }

        tr.Commit();
        LogScanWarnings(sourceName, warnings);
        return DeduplicateOverlappingJobs(jobs)
            .OrderBy(x => x.DrawingNumber, NaturalStringComparer.Instance)
            .ThenBy(x => Path.GetFileName(x.SourceFile), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// 安全打开块参照；空、已删除或非块参照的 id 返回 null。
    /// </summary>
    private static BlockReference? TryOpenBlockReference(Transaction tr, ObjectId id)
    {
        try
        {
            if (id.IsNull)
            {
                return null;
            }

            return tr.GetObject(id, OpenMode.ForRead, false) as BlockReference;
        }
        catch
        {
            return null;
        }
    }

    private static List<PlotJob> DeduplicateOverlappingJobs(List<PlotJob> jobs)
    {
        var result = new List<PlotJob>();
        foreach (var job in jobs.OrderByDescending(ScoreJob))
        {
            var duplicateIndex = result.FindIndex(existing => IsSameScanSpace(existing, job) && GetOverlapRatio(existing, job) >= 0.9);
            if (duplicateIndex < 0)
            {
                result.Add(job);
                continue;
            }

            if (ScoreJob(job) > ScoreJob(result[duplicateIndex]))
            {
                result[duplicateIndex] = job;
            }
        }

        return result;
    }

    private static bool IsSameScanSpace(PlotJob a, PlotJob b)
    {
        return string.Equals(a.SourceFile, b.SourceFile, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.SpaceName, b.SpaceName, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ShouldScanLayout(
        Layout layout,
        BlockTableRecord owner,
        TitleBlockScanScope scope,
        string? currentSpaceName,
        ISet<string>? allowedLayoutNames = null)
    {
        if (allowedLayoutNames != null && allowedLayoutNames.Count > 0)
        {
            var name = layout.LayoutName ?? "";
            if (!allowedLayoutNames.Contains(name))
            {
                return false;
            }
        }

        switch (scope)
        {
            case TitleBlockScanScope.PaperLayouts:
                return !layout.ModelType;
            case TitleBlockScanScope.ModelSpace:
                return layout.ModelType;
            case TitleBlockScanScope.CurrentSpace:
                return IsCurrentSpace(layout, owner, currentSpaceName);
            case TitleBlockScanScope.AllSpaces:
                return true;
            default:
                return false;
        }
    }

    private static bool IsCurrentSpace(Layout layout, BlockTableRecord owner, string? currentSpaceName)
    {
        if (string.IsNullOrWhiteSpace(currentSpaceName))
        {
            return true;
        }

        return string.Equals(layout.LayoutName, currentSpaceName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(owner.Name, currentSpaceName, StringComparison.OrdinalIgnoreCase);
    }

    private static string? GetCurrentSpaceName(Database db)
    {
        try
        {
            var layoutName = LayoutManager.Current.CurrentLayout;
            if (!string.IsNullOrWhiteSpace(layoutName))
            {
                return layoutName;
            }
        }
        catch
        {
        }

        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var current = (BlockTableRecord)tr.GetObject(db.CurrentSpaceId, OpenMode.ForRead);
            if (current.IsLayout)
            {
                var layout = (Layout)tr.GetObject(current.LayoutId, OpenMode.ForRead);
                tr.Commit();
                return layout.LayoutName;
            }

            tr.Commit();
        }
        catch
        {
        }

        return null;
    }

    private static int ScoreJob(PlotJob job)
    {
        var score = 0;
        if (!string.IsNullOrWhiteSpace(job.Title) && !job.Title.Contains("未识别"))
        {
            score += 10;
        }

        if (!string.IsNullOrWhiteSpace(job.DrawingNumber) && !job.DrawingNumber.Contains("未识别"))
        {
            score += 10;
        }

        if (Regex.IsMatch(job.DrawingNumber ?? "", @"[A-Za-z].*\d"))
        {
            score += 10;
        }

        var combined = (job.Title ?? "") + " " + (job.DrawingNumber ?? "");
        if (Regex.IsMatch(combined, "审\\s*定|审\\s*核|校\\s*对|设\\s*计|项目负责人|专业负责人"))
        {
            score -= 20;
        }

        return score;
    }

    private static double GetOverlapRatio(PlotJob a, PlotJob b)
    {
        var overlapWidth = Math.Max(0, Math.Min(a.MaxX, b.MaxX) - Math.Max(a.MinX, b.MinX));
        var overlapHeight = Math.Max(0, Math.Min(a.MaxY, b.MaxY) - Math.Max(a.MinY, b.MinY));
        var overlapArea = overlapWidth * overlapHeight;
        if (overlapArea <= 0)
        {
            return 0;
        }

        var smallerArea = Math.Min(JobArea(a), JobArea(b));
        return smallerArea <= 0 ? 0 : overlapArea / smallerArea;
    }

    private static double JobArea(PlotJob job)
    {
        return Math.Max(0, job.MaxX - job.MinX) * Math.Max(0, job.MaxY - job.MinY);
    }

    private static RegionCoordinateMode GetCoordinateMode(TitleBlockDefinition definition)
    {
        if (string.Equals(definition.CoordinateMode, "Frame", StringComparison.OrdinalIgnoreCase))
        {
            return RegionCoordinateMode.Frame;
        }

        if (string.Equals(
                definition.CoordinateMode,
                TitleBlockDefinition.DynamicRightBottomCoordinateMode,
                StringComparison.OrdinalIgnoreCase))
        {
            return RegionCoordinateMode.FrameRightBottomDynamic;
        }

        return string.Equals(definition.CoordinateMode, "World", StringComparison.OrdinalIgnoreCase)
            ? RegionCoordinateMode.World
            : RegionCoordinateMode.Local;
    }

    private static Extents3d ResolveWorldExtents(TitleBlockDefinition definition, BlockReference blockRef, Matrix3d effectiveBlockTransform, RegionCoordinateMode mode, LocalRectangle referenceFrame)
    {
        if (mode == RegionCoordinateMode.World && definition.HasPrintRegion)
        {
            return ToExtents(definition.PrintRegion);
        }

        if (mode == RegionCoordinateMode.Frame || mode == RegionCoordinateMode.FrameRightBottomDynamic)
        {
            return TransformRegion(referenceFrame, effectiveBlockTransform);
        }

        return definition.HasPrintRegion
            ? TransformRegion(definition.PrintRegion, effectiveBlockTransform)
            : blockRef.GeometricExtents;
    }

    private static LocalRectangle ResolveLocalRegion(LocalRectangle region, Matrix3d blockTransform, RegionCoordinateMode mode, LocalRectangle referenceFrame)
    {
        if (mode == RegionCoordinateMode.Frame)
        {
            return OffsetRegion(region, referenceFrame.MinX, referenceFrame.MinY);
        }


        if (mode == RegionCoordinateMode.FrameRightBottomDynamic)
        {
            return OffsetRegion(region, referenceFrame.MaxX, referenceFrame.MinY);
        }

        if (mode == RegionCoordinateMode.Local)
        {
            return region;
        }

        var inverse = blockTransform.Inverse();
        var points = new[]
        {
            new Point3d(region.MinX, region.MinY, 0).TransformBy(inverse),
            new Point3d(region.MinX, region.MaxY, 0).TransformBy(inverse),
            new Point3d(region.MaxX, region.MinY, 0).TransformBy(inverse),
            new Point3d(region.MaxX, region.MaxY, 0).TransformBy(inverse)
        };

        return LocalRectangle.FromPoints(
            points.Min(p => p.X),
            points.Min(p => p.Y),
            points.Max(p => p.X),
            points.Max(p => p.Y));
    }

    private static LocalRectangle ResolveReferenceFrame(
        Transaction tr,
        TitleBlockDefinition definition,
        BlockReference blockRef,
        ObjectId frameDefinitionId,
        Matrix3d effectiveBlockTransform,
        RegionCoordinateMode mode)
    {
        var hasSavedFrame = HasArea(definition.PrintRegion);
        if (mode == RegionCoordinateMode.FrameRightBottomDynamic)
        {
            // 可拉伸模板的录入 PrintRegion 只是回退值。每个块参照都必须从当前求值定义重新取外框。
            // 带可见性属性的块按“块名+可见性名”命中后，外框就在当前可见性对应的求值定义里。
            if (BlockFrameGeometry.TryGetFrame(
                    tr,
                    frameDefinitionId,
                    out var liveFrame,
                    out _))
            {
                return liveFrame;
            }

            if (hasSavedFrame)
            {
                return definition.PrintRegion;
            }
        }

        LocalRectangle blockFrame;
        try
        {
            // blockFrame 必须换算到与 PrintRegion 相同的坐标系（入库时的复合变换基准），
            // 否则嵌套动态块下两者不在同一坐标系，重叠比较没有意义。
            blockFrame = TransformExtents(blockRef.GeometricExtents, effectiveBlockTransform.Inverse());
        }
        catch
        {
            // AutoCAD can throw eInvalidExtents for valid block references whose
            // graphics extents have not been generated. A manually selected print
            // boundary is already stored in block-local coordinates and is the
            // authoritative frame in this case.
            if (hasSavedFrame)
            {
                return definition.PrintRegion;
            }

            throw;
        }

        if (hasSavedFrame)
        {
            return HasMeaningfulOverlap(definition.PrintRegion, blockFrame)
                ? definition.PrintRegion
                : blockFrame;
        }

        return blockFrame;
    }

    private static bool HasMeaningfulOverlap(LocalRectangle a, LocalRectangle b)
    {
        var overlapWidth = Math.Max(0, Math.Min(a.MaxX, b.MaxX) - Math.Max(a.MinX, b.MinX));
        var overlapHeight = Math.Max(0, Math.Min(a.MaxY, b.MaxY) - Math.Max(a.MinY, b.MinY));
        var overlapArea = overlapWidth * overlapHeight;
        if (overlapArea <= 0)
        {
            return false;
        }

        var smallerArea = Math.Min(RectangleArea(a), RectangleArea(b));
        return smallerArea > 0 && overlapArea / smallerArea >= 0.25;
    }

    private static double RectangleArea(LocalRectangle rectangle)
    {
        return Math.Max(0, rectangle.MaxX - rectangle.MinX)
            * Math.Max(0, rectangle.MaxY - rectangle.MinY);
    }

    private static bool Intersects(Extents3d a, Extents3d b)
    {
        return a.MinPoint.X <= b.MaxPoint.X
            && a.MaxPoint.X >= b.MinPoint.X
            && a.MinPoint.Y <= b.MaxPoint.Y
            && a.MaxPoint.Y >= b.MinPoint.Y;
    }

    private static Extents3d ToExtents(LocalRectangle region)
    {
        return new Extents3d(new Point3d(region.MinX, region.MinY, 0), new Point3d(region.MaxX, region.MaxY, 0));
    }

    private static Extents3d TransformRegion(LocalRectangle region, Matrix3d transform)
    {
        var points = new[]
        {
            new Point3d(region.MinX, region.MinY, 0).TransformBy(transform),
            new Point3d(region.MinX, region.MaxY, 0).TransformBy(transform),
            new Point3d(region.MaxX, region.MinY, 0).TransformBy(transform),
            new Point3d(region.MaxX, region.MaxY, 0).TransformBy(transform)
        };

        var minX = points.Min(p => p.X);
        var minY = points.Min(p => p.Y);
        var maxX = points.Max(p => p.X);
        var maxY = points.Max(p => p.Y);
        return new Extents3d(new Point3d(minX, minY, 0), new Point3d(maxX, maxY, 0));
    }

    private static LocalRectangle TransformExtents(Extents3d extents, Matrix3d transform)
    {
        var points = new[]
        {
            new Point3d(extents.MinPoint.X, extents.MinPoint.Y, 0).TransformBy(transform),
            new Point3d(extents.MinPoint.X, extents.MaxPoint.Y, 0).TransformBy(transform),
            new Point3d(extents.MaxPoint.X, extents.MinPoint.Y, 0).TransformBy(transform),
            new Point3d(extents.MaxPoint.X, extents.MaxPoint.Y, 0).TransformBy(transform)
        };

        return LocalRectangle.FromPoints(
            points.Min(p => p.X),
            points.Min(p => p.Y),
            points.Max(p => p.X),
            points.Max(p => p.Y));
    }

    private static LocalRectangle TransformLocalRegion(LocalRectangle region, Matrix3d transform)
    {
        var points = new[]
        {
            new Point3d(region.MinX, region.MinY, 0).TransformBy(transform),
            new Point3d(region.MinX, region.MaxY, 0).TransformBy(transform),
            new Point3d(region.MaxX, region.MinY, 0).TransformBy(transform),
            new Point3d(region.MaxX, region.MaxY, 0).TransformBy(transform)
        };
        return LocalRectangle.FromPoints(
            points.Min(p => p.X),
            points.Min(p => p.Y),
            points.Max(p => p.X),
            points.Max(p => p.Y));
    }

    private static LocalRectangle OffsetRegion(LocalRectangle region, double offsetX, double offsetY)
    {
        return LocalRectangle.FromPoints(
            region.MinX + offsetX,
            region.MinY + offsetY,
            region.MaxX + offsetX,
            region.MaxY + offsetY);
    }

    private static bool HasArea(LocalRectangle region)
    {
        return Math.Abs(region.MaxX - region.MinX) > 1e-6
            && Math.Abs(region.MaxY - region.MinY) > 1e-6;
    }

    private static PaperDetection ApplyFixedPaper(TitleBlockDefinition definition, PaperDetection detected, double frameWidth, double frameHeight)
    {
        if (definition.PaperWidthMm <= 0 || definition.PaperHeightMm <= 0)
        {
            return detected;
        }

        var name = string.IsNullOrWhiteSpace(definition.PaperName)
            ? detected.PaperName
            : definition.PaperName;

        // A1+ 类不带具体分数的名称是“可变长度模板”，不是固定纸张。
        // 库中的宽高只用于录入回显，批打时必须完整使用当前外框的检测结果。
        if (IsGenericDynamicPaperName(name))
        {
            return detected;
        }

        // 任意纸张（识别不到标准纸张时按用户比例录入）：始终固定使用库中纸张尺寸，
        // 不允许自动识别的加长图/动态纸覆盖，打印往录入纸张尺寸靠并按当前外框重算比例。
        if (!IsCustomPaperName(name) && ShouldPreferDetectedLongPaper(name, definition, detected))
        {
            return new PaperDetection
            {
                PaperName = detected.PaperName,
                ScaleText = detected.ScaleText,
                ScaleValue = detected.ScaleValue,
                IsLong = detected.IsLong,
                PaperWidthMm = detected.PaperWidthMm,
                PaperHeightMm = detected.PaperHeightMm,
                RequiresCustomPaper = detected.RequiresCustomPaper,
                Note = $"图框边界识别为加长图，已优先使用自动图幅；图框库默认纸张 {name} 仅作为新增图框默认值。{detected.Note}"
            };
        }

        // 任意纸张：比例按当前外框实际边长与库纸张重算（同向/宽高互换取误差小者），
        // 块参照被缩放时比例仍正确；RequiresCustomPaper 触发 PMP 注册与精确等比打印链路。
        if (IsCustomPaperName(name))
        {
            var frameScale = InferFrameScale(frameWidth, frameHeight, definition.PaperWidthMm, definition.PaperHeightMm);
            if (frameScale > 0)
            {
                return new PaperDetection
                {
                    PaperName = name,
                    ScaleText = PaperSizeDetector.ToScaleText(frameScale),
                    ScaleValue = frameScale,
                    IsLong = false,
                    PaperWidthMm = definition.PaperWidthMm,
                    PaperHeightMm = definition.PaperHeightMm,
                    RequiresCustomPaper = true,
                    Note = $"任意纸张来自图框库，输出纸张 {definition.PaperWidthMm:0.##} x {definition.PaperHeightMm:0.##} mm；比例按当前图框边界重新计算为 {PaperSizeDetector.ToScaleText(frameScale)}"
                };
            }
        }

        return new PaperDetection
        {
            PaperName = name,
            ScaleText = detected.ScaleText,
            ScaleValue = detected.ScaleValue,
            IsLong = IsLongPaperName(name),
            PaperWidthMm = definition.PaperWidthMm,
            PaperHeightMm = definition.PaperHeightMm,
            Note = $"固定纸张来自图框库，输出纸张 {definition.PaperWidthMm:0.##} x {definition.PaperHeightMm:0.##} mm；比例按图框边界自动识别为 {detected.ScaleText}"
        };
    }

    private static bool IsCustomPaperName(string paperName)
    {
        return string.Equals(paperName, PaperSizeDetector.CustomPaperName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 按当前图框外框短边与库纸张短边反推任意比例。短边决定图幅和比例，长边只负责标准/加长判断；
    /// 不能再平均两个方向，否则加长图会把长边变化错误混入比例。
    /// </summary>
    private static double InferFrameScale(double frameWidth, double frameHeight, double paperWidthMm, double paperHeightMm)
    {
        if (frameWidth <= 0 || frameHeight <= 0 || paperWidthMm <= 0 || paperHeightMm <= 0)
        {
            return 0;
        }

        var scale = Math.Min(Math.Abs(frameWidth), Math.Abs(frameHeight))
                    / Math.Min(Math.Abs(paperWidthMm), Math.Abs(paperHeightMm));
        return double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0 ? 0 : scale;
    }

    private static bool ShouldPreferDetectedLongPaper(string libraryPaperName, TitleBlockDefinition definition, PaperDetection detected)
    {
        if (!detected.IsLong || detected.PaperWidthMm <= 0 || detected.PaperHeightMm <= 0)
        {
            return false;
        }

        // 任意加长图必须保留实测物理尺寸；图框库中的固定模数纸张不能覆盖动态纸张。
        if (detected.RequiresCustomPaper)
        {
            return true;
        }

        if (!IsLongPaperName(libraryPaperName))
        {
            return true;
        }

        var directError = Math.Max(
            Math.Abs(definition.PaperWidthMm - detected.PaperWidthMm),
            Math.Abs(definition.PaperHeightMm - detected.PaperHeightMm));
        var rotatedError = Math.Max(
            Math.Abs(definition.PaperWidthMm - detected.PaperHeightMm),
            Math.Abs(definition.PaperHeightMm - detected.PaperWidthMm));
        return Math.Min(directError, rotatedError) > 10d;
    }

    private static bool IsLongPaperName(string paperName)
    {
        return paperName.IndexOf('+') > 0;
    }

    private static bool IsGenericDynamicPaperName(string paperName)
    {
        return !string.IsNullOrWhiteSpace(paperName)
               && paperName.EndsWith("+", StringComparison.Ordinal);
    }

    private static string GetGenericDynamicPaperBaseName(string paperName)
    {
        return IsGenericDynamicPaperName(paperName)
            ? paperName.Substring(0, paperName.Length - 1)
            : "";
    }

    /// <summary>
    /// 图框库没有单独保存比例字段；可拉伸模板只按录入外框短边和纸张短边反推比例，
    /// 长边变化属于加长图，不允许参与比例平均。
    /// </summary>
    private static double InferRecordedPaperScale(TitleBlockDefinition definition)
    {
        if (!definition.PrintRegion.HasArea()
            || definition.PaperWidthMm <= 0
            || definition.PaperHeightMm <= 0)
        {
            return 0;
        }

        var frameWidth = Math.Abs(definition.PrintRegion.MaxX - definition.PrintRegion.MinX);
        var frameHeight = Math.Abs(definition.PrintRegion.MaxY - definition.PrintRegion.MinY);
        var scale = Math.Min(frameWidth, frameHeight)
                    / Math.Min(Math.Abs(definition.PaperWidthMm), Math.Abs(definition.PaperHeightMm));
        return double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0 ? 0 : scale;
    }

    private enum RegionCoordinateMode
    {
        Local,
        World,
        Frame,
        FrameRightBottomDynamic
    }

    private static void LogScanWarnings(string sourceName, IReadOnlyCollection<string> warnings)
    {
        if (warnings.Count == 0 || !BatchPlotLogger.IsEnabled)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(TitleBlockLibraryStore.DefaultDirectory);
            var path = Path.Combine(TitleBlockLibraryStore.DefaultDirectory, "scan_debug.log");
            var lines = new List<string>
            {
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [SCAN_WARN] 文件={sourceName} 跳过对象={warnings.Count}"
            };
            lines.AddRange(warnings.Select(x => "  " + x));
            File.AppendAllLines(path, lines);
        }
        catch
        {
        }
    }

    /// <summary>
    /// 图框库块名可能是“块名+可见性名”或旧的“外层+内层”复合名：文字缓存按外层参照名过滤，
    /// 需要完整名和各分段都能命中，因此把复合名拆开后一起返回。
    /// </summary>
    private static IEnumerable<string> ExpandLibraryNameParts(string? blockName)
    {
        var fullName = blockName ?? "";
        if (string.IsNullOrWhiteSpace(fullName))
        {
            yield break;
        }

        yield return fullName;
        foreach (var part in fullName.Split('+'))
        {
            var trimmed = part.Trim();
            if (trimmed.Length > 0)
            {
                yield return trimmed;
            }
        }
    }

    /// <summary>
    /// 图框库名称索引：支持“块名+可见性名”身份匹配，并过滤与库无关的块参照。
    /// </summary>
    /// <summary>块参照所在定义是否为外部参照或覆盖参照。</summary>
    private static bool IsExternalReferenceDefinition(Transaction tr, BlockReference blockRef)
    {
        try
        {
            var definitionId = blockRef.BlockTableRecord;
            if (definitionId.IsNull)
            {
                return false;
            }

            var definition = (BlockTableRecord)tr.GetObject(definitionId, OpenMode.ForRead);
            return definition.IsFromExternalReference || definition.IsFromOverlayReference;
        }
        catch
        {
            return false;
        }
    }

    private static readonly object UnmatchedReferenceSync = new();
    private static readonly List<string> UnmatchedReferences = new();

    /// <summary>
    /// 外部参照 / 绑定块在库中找不到对应图框时记录一条说明，供扫描结束后在状态栏提示，
    /// 避免清单变少却看不出原因（不依赖「生成打印日志」开关）。
    /// </summary>
    private static void RecordUnmatchedReference(string sourceName, string spaceName, string blockName)
    {
        var note = $"{Path.GetFileName(sourceName)} / {spaceName}：参照或绑定块「{blockName}」内未找到图框库中的图框";
        lock (UnmatchedReferenceSync)
        {
            if (!UnmatchedReferences.Contains(note))
            {
                UnmatchedReferences.Add(note);
            }
        }
    }

    /// <summary>取出并清空最近一次（批）扫描记录的「参照/绑定块未命中」说明。</summary>
    internal static List<string> DrainUnmatchedReferenceNotes()
    {
        lock (UnmatchedReferenceSync)
        {
            var copy = new List<string>(UnmatchedReferences);
            UnmatchedReferences.Clear();
            return copy;
        }
    }
    private sealed class TitleBlockLibraryIndex
    {
        private readonly Dictionary<string, TitleBlockDefinition> _byName;
        /// <summary>早退与文字缓存过滤：完整库名 + 复合名外层块名，不含“+”后的可见性后缀。</summary>
        private readonly HashSet<string> _blockNameFilter;
        private readonly HashSet<string> _compositeOuterNames;

        public TitleBlockLibraryIndex(TitleBlockLibrary library)
        {
            _byName = new Dictionary<string, TitleBlockDefinition>(StringComparer.OrdinalIgnoreCase);
            _blockNameFilter = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _compositeOuterNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var block in library.Blocks)
            {
                if (string.IsNullOrWhiteSpace(block.BlockName))
                {
                    continue;
                }

                _byName[block.BlockName] = block;
                _blockNameFilter.Add(block.BlockName);

                var plusIndex = block.BlockName.IndexOf('+');
                if (plusIndex > 0)
                {
                    var outerName = block.BlockName.Substring(0, plusIndex).Trim();
                    if (outerName.Length > 0)
                    {
                        _compositeOuterNames.Add(outerName);
                        _blockNameFilter.Add(outerName);
                    }
                }
            }
        }

        public HashSet<string> NameParts => _blockNameFilter;

        /// <summary>
        /// 块参照块名是否可能与图框库有关。库记录为“块名+可见性名”时，
        /// 图纸块名通常只是外层“块名”；不把“+”后的可见性后缀（A0/A1/A2…）单独当作命中，
        /// 避免用户块名碰巧与可见性状态同名时被误扫。
        /// </summary>
        public bool IsPotentialTitleBlock(string blockName)
        {
            if (string.IsNullOrWhiteSpace(blockName))
            {
                return false;
            }

            if (_blockNameFilter.Contains(blockName))
            {
                return true;
            }

            // 绑定后的依赖块名「参照名$n$原名」：按去掉前缀的原名再判一次。
            var stripped = BindBlockName.StripBindPrefix(blockName);
            return !string.Equals(stripped, blockName, StringComparison.Ordinal)
                && _blockNameFilter.Contains(stripped);
        }

        /// <summary>仅对库中存在“外层+…”复合名的外层块尝试嵌套匹配。</summary>
        public bool ShouldAttemptNestedMatch(string blockName)
        {
            return !string.IsNullOrWhiteSpace(blockName) && _compositeOuterNames.Contains(blockName);
        }

        public TitleBlockDefinition? TryGet(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            if (_byName.TryGetValue(name, out var definition))
            {
                return definition;
            }

            // 精确名未命中时，再按去掉绑定前缀「参照名$n$」后的原名查库。
            var stripped = BindBlockName.StripBindPrefix(name);
            if (!string.Equals(stripped, name, StringComparison.Ordinal)
                && _byName.TryGetValue(stripped, out definition))
            {
                return definition;
            }

            return null;
        }
    }

    /// <summary>
    /// 顶层块名未直接命中图框库时，向可见内层嵌套块递归查找（兼容旧库“外层+内层块名”）。
    /// </summary>
    private static TitleBlockDefinition? ResolveNestedLibraryMatch(
        Transaction tr,
        BlockReference outerRef,
        string outerBlockName,
        TitleBlockLibraryIndex libraryIndex,
        out Matrix3d nestedTransform,
        out ObjectId matchedDefinitionId)
    {
        nestedTransform = Matrix3d.Identity;
        matchedDefinitionId = ObjectId.Null;

        var definitionId = outerRef.BlockTableRecord;
        if (definitionId.IsNull)
        {
            return null;
        }

        var definition = (BlockTableRecord)tr.GetObject(definitionId, OpenMode.ForRead);
        return ResolveNestedLibraryMatchRecursive(
            tr,
            definition,
            Matrix3d.Identity,
            outerBlockName,
            libraryIndex,
            out nestedTransform,
            out matchedDefinitionId,
            new HashSet<ObjectId>(),
            0);
    }

    private static TitleBlockDefinition? ResolveNestedLibraryMatchRecursive(
        Transaction tr,
        BlockTableRecord definition,
        Matrix3d accumulatedTransform,
        string outerBlockName,
        TitleBlockLibraryIndex libraryIndex,
        out Matrix3d nestedTransform,
        out ObjectId matchedDefinitionId,
        ISet<ObjectId> visited,
        int depth)
    {
        nestedTransform = Matrix3d.Identity;
        matchedDefinitionId = ObjectId.Null;
        if (depth > 6 || !visited.Add(definition.ObjectId))
        {
            return null;
        }

        foreach (ObjectId id in definition)
        {
            if (tr.GetObject(id, OpenMode.ForRead, false) is not BlockReference nested)
            {
                continue;
            }

            if (!IsEntityVisible(nested))
            {
                continue;
            }

            string nestedName;
            try
            {
                nestedName = CadTextExtractor.GetBlockName(nested, tr);
            }
            catch
            {
                continue;
            }

            // 旧版“外层+内层”复合名只在第一层嵌套匹配，优先于更旧的纯内层名记录。
            // 新版“块名+可见性名”已在扫描入口按身份名直接命中，不会走到这里。
            var match = depth == 0 && !string.IsNullOrWhiteSpace(outerBlockName)
                ? libraryIndex.TryGet(outerBlockName + "+" + nestedName)
                : null;
            match ??= libraryIndex.TryGet(nestedName);
            if (match != null)
            {
                nestedTransform = nested.BlockTransform * accumulatedTransform;
                matchedDefinitionId = nested.BlockTableRecord;
                return match;
            }

            // 继续向更深层搜索
            try
            {
                var nestedDef = (BlockTableRecord)tr.GetObject(nested.BlockTableRecord, OpenMode.ForRead);
                var innerTransform = nested.BlockTransform * accumulatedTransform;
                var deeper = ResolveNestedLibraryMatchRecursive(
                    tr,
                    nestedDef,
                    innerTransform,
                    outerBlockName,
                    libraryIndex,
                    out var deeperTransform,
                    out var deeperDefinitionId,
                    visited,
                    depth + 1);
                if (deeper != null)
                {
                    nestedTransform = deeperTransform;
                    matchedDefinitionId = deeperDefinitionId;
                    return deeper;
                }
            }
            catch
            {
            }
        }

        visited.Remove(definition.ObjectId);
        return null;
    }

    /// <summary>
    /// 计算打印区域的 4 个实际 WCS 角点（不取包围盒），用于 DCS 四点法变换。
    /// 和矩形框扫描的 CornerPoints 同理：4 角 × WCS→DCS 只取一次包围盒，
    /// 避免在 ResolveWorldExtents 中已经被取过一次包围盒的值再次被取包围盒。
    /// </summary>
    /// <summary>角点数组（x0,y0,…,x3,y3）中两个角点的平面距离。</summary>
    private static double CornerDistance(double[] corners, int fromIndex, int toIndex)
    {
        var dx = corners[toIndex * 2] - corners[fromIndex * 2];
        var dy = corners[toIndex * 2 + 1] - corners[fromIndex * 2 + 1];
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static double[] ComputeWcsCorners(
        RegionCoordinateMode mode, LocalRectangle frame, Matrix3d blockTransform)
    {
        // World 模式：PrintRegion 本身是 WCS 坐标，无需再乘 BlockTransform
        var xform = mode == RegionCoordinateMode.World ? Matrix3d.Identity : blockTransform;

        var c = new[]
        {
            new Point3d(frame.MinX, frame.MinY, 0).TransformBy(xform),
            new Point3d(frame.MaxX, frame.MinY, 0).TransformBy(xform),
            new Point3d(frame.MaxX, frame.MaxY, 0).TransformBy(xform),
            new Point3d(frame.MinX, frame.MaxY, 0).TransformBy(xform)
        };
        return new[] { c[0].X, c[0].Y, c[1].X, c[1].Y, c[2].X, c[2].Y, c[3].X, c[3].Y };
    }

    private static bool IsEntityVisible(Entity entity)
    {
        try
        {
            return entity.Visible;
        }
        catch
        {
            return true;
        }
    }
}
