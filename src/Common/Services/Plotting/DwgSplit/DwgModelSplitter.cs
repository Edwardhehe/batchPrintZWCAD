using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
#if AUTOCAD
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.DatabaseServices.Filters;
using Autodesk.AutoCAD.Geometry;
#else
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.DatabaseServices.Filters;
using ZwSoft.ZwCAD.Geometry;
#endif

namespace ZwcadBatchPlot;

/// <summary>
/// 模型拆图（含 UCS）：收集与图框相交/落入的模型实体，克隆进新库匿名块，
/// 块参照上挂 SpatialFilter（XClip）后 SaveAs。布局拆图仍由 <see cref="DwgPaperSplitter"/> 负责。
/// 跨框实体会整段克隆，XClip 只裁显示，框外几何仍在块定义里。
/// </summary>
internal static class DwgModelSplitter
{
    private const string BlockNamePrefix = "SplitBlock_";

    /// <summary>
    /// 从源库模型空间按图框窗口克隆实体到新 DWG（带 XClip）。
    /// 源库可为当前未保存文档或侧载库；不改写源文件。
    /// </summary>
    /// <param name="sourceDatabase">源数据库。</param>
    /// <param name="sourcePath">源文件身份路径，仅用于报错。</param>
    /// <param name="outputPath">拆出 DWG 路径。</param>
    /// <param name="job">拆图任务。</param>
    /// <param name="result">去留统计。</param>
    /// <param name="saveVersion">保存版本。</param>
    internal static void Split(
        Database sourceDatabase,
        string sourcePath,
        string outputPath,
        PlotJob job,
        DwgSplitService.SplitResult result,
        DwgVersion saveVersion)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        // 多文件侧载常无 UCS 元数据；与出图路径一致，先按四角反推朝向再算保留区。
        CadSelectionWindow.EnsureModelFrameOrientation(job);

        var oldWorkingDatabase = HostApplicationServices.WorkingDatabase;
        try
        {
            HostApplicationServices.WorkingDatabase = sourceDatabase;

            List<ObjectId> keepIds;
            using (var sourceTr = sourceDatabase.TransactionManager.StartTransaction())
            {
                keepIds = CollectKeepEntityIds(sourceTr, sourceDatabase, job, result);
                sourceTr.Commit();
            }

            if (keepIds.Count == 0)
            {
                throw new InvalidOperationException(
                    "拆图范围内未找到可保留对象，已停止生成空 DWG。请检查图框的 UCS/WCS 坐标。"
                    + (string.IsNullOrWhiteSpace(sourcePath) ? "" : " 源=" + sourcePath));
            }

            var clipCorners = DwgSplitGeometry.BuildKeepPolygon(job);
            if (clipCorners.Length < 3)
            {
                throw new InvalidOperationException("拆图窗口角点无效，无法建立 XClip 边界。");
            }

            using (var newDb = new Database(true, true))
            {
                // 建块、写过滤器和视口都针对新库；WorkingDatabase 必须指向目标库。
                HostApplicationServices.WorkingDatabase = newDb;
                BuildClippedBlockDatabase(sourceDatabase, newDb, keepIds, clipCorners);
                FitModelViewToTitleBlock(newDb, clipCorners);

                // SaveAs 期间可临时切到 newDb；但必须在 using 释放 newDb 之前恢复 WorkingDatabase，
                // 否则会出现 WorkingDatabase 指向已 Dispose 对象的窗口。
                try
                {
                    // 保存版本按设置；所选档位本机不支持时 Resolve 已退回 Current。
                    newDb.SaveAs(outputPath, saveVersion);
                }
                finally
                {
                    HostApplicationServices.WorkingDatabase = oldWorkingDatabase;
                }
            }
        }
        finally
        {
            HostApplicationServices.WorkingDatabase = oldWorkingDatabase;
        }
    }

    /// <summary>遍历模型空间，收集应保留的实体 Id（跳过临时红框/序号）。</summary>
    private static List<ObjectId> CollectKeepEntityIds(
        Transaction tr,
        Database sourceDatabase,
        PlotJob job,
        DwgSplitService.SplitResult result)
    {
        var blockTable = (BlockTable)tr.GetObject(sourceDatabase.BlockTableId, OpenMode.ForRead);
        var model = (BlockTableRecord)tr.GetObject(
            blockTable[BlockTableRecord.ModelSpace],
            OpenMode.ForRead);

        var keepIds = new List<ObjectId>();
        foreach (ObjectId id in model)
        {
            if (id.IsErased)
            {
                continue;
            }

            if (tr.GetObject(id, OpenMode.ForRead, false) is not Entity entity)
            {
                continue;
            }

            if (DwgDatabaseCleanup.IsTemporaryOverlayEntity(entity))
            {
                result.RemovedEntities++;
                continue;
            }

            if (DwgSplitGeometry.ShouldKeepEntity(tr, entity, job, result))
            {
                keepIds.Add(id);
                result.KeptEntities++;
            }
            else
            {
                result.RemovedEntities++;
            }
        }

        return keepIds;
    }

    /// <summary>
    /// 在空库中建块、WblockCloneObjects、插入块参照并写入 SpatialFilter（等价 XClip）。
    /// 克隆实体保持源图 WCS；块原点与插入点都放在世界原点，避免 Origin/Position 互相抵消时
    /// 个别宿主仍按插入点平移几何，导致裁剪框与图元错位、打开后空白。
    /// </summary>
    private static void BuildClippedBlockDatabase(
        Database sourceDatabase,
        Database newDatabase,
        IReadOnlyList<ObjectId> keepIds,
        Point3d[] clipCornersWcs)
    {
        using var tr = newDatabase.TransactionManager.StartTransaction();
        var blockTable = (BlockTable)tr.GetObject(newDatabase.BlockTableId, OpenMode.ForWrite);

        var blockName = BlockNamePrefix + Guid.NewGuid().ToString("N");
        var blockDefinition = new BlockTableRecord
        {
            Name = blockName,
            Origin = Point3d.Origin
        };
        var blockId = blockTable.Add(blockDefinition);
        tr.AddNewlyCreatedDBObject(blockDefinition, true);

        using (var idCollection = new ObjectIdCollection(keepIds.ToArray()))
        using (var mapping = new IdMapping())
        {
            sourceDatabase.WblockCloneObjects(
                idCollection,
                blockId,
                mapping,
                DuplicateRecordCloning.Replace,
                false);
        }

        var modelSpace = (BlockTableRecord)tr.GetObject(
            blockTable[BlockTableRecord.ModelSpace],
            OpenMode.ForWrite);
        var blockRef = new BlockReference(Point3d.Origin, blockId);
        modelSpace.AppendEntity(blockRef);
        tr.AddNewlyCreatedDBObject(blockRef, true);

        ApplySpatialClip(tr, blockRef, clipCornersWcs);
        tr.Commit();
    }

    /// <summary>
    /// 给块参照写入 ACAD_FILTER / SPATIAL，效果等同 XClip 矩形/多边形裁剪。
    /// 裁剪点必须变到块坐标系；过滤器先入库再写 Definition，避免侧库保存后在编辑器中裁掉全部几何。
    /// </summary>
    private static void ApplySpatialClip(
        Transaction tr,
        BlockReference blockRef,
        Point3d[] clipCornersWcs)
    {
        var worldToBlock = blockRef.BlockTransform.Inverse();
        var points = new Point2dCollection();
        foreach (var corner in clipCornersWcs)
        {
            var local = corner.TransformBy(worldToBlock);
            points.Add(new Point2d(local.X, local.Y));
        }

        var definition = new SpatialFilterDefinition(
            points,
            Vector3d.ZAxis,
            elevation: 0.0,
            frontClip: DwgModelSplitLayout.FrontClip,
            backClip: DwgModelSplitLayout.BackClip,
            enabled: true);

        if (blockRef.ExtensionDictionary.IsNull)
        {
            blockRef.CreateExtensionDictionary();
        }

        var extensionDictionary = (DBDictionary)tr.GetObject(
            blockRef.ExtensionDictionary,
            OpenMode.ForWrite);

        DBDictionary filterDictionary;
        if (extensionDictionary.Contains("ACAD_FILTER"))
        {
            filterDictionary = (DBDictionary)tr.GetObject(
                extensionDictionary.GetAt("ACAD_FILTER"),
                OpenMode.ForWrite);
            if (filterDictionary.Contains("SPATIAL"))
            {
                filterDictionary.Remove("SPATIAL");
            }
        }
        else
        {
            filterDictionary = new DBDictionary();
            extensionDictionary.SetAt("ACAD_FILTER", filterDictionary);
            tr.AddNewlyCreatedDBObject(filterDictionary, true);
        }

        // 先把空过滤器加入数据库，再写 Definition。侧库若在入库前写边界，
        // 打开到编辑器后可能生成错误的裁剪体类型，表现为整图空白、炸开后才显示。
        var filter = new SpatialFilter();
        filterDictionary.SetAt("SPATIAL", filter);
        tr.AddNewlyCreatedDBObject(filter, true);
        filter.Definition = definition;
    }

    /// <summary>
    /// 把新库模型视口对准图框，打开后即可居中看到拆出内容。
    /// 视图写入失败不影响已经完成的拆图几何。
    /// </summary>
    /// <param name="db">拆出目标库。</param>
    /// <param name="clipCornersWcs">图框 WCS 角点。</param>
    private static void FitModelViewToTitleBlock(Database db, Point3d[] clipCornersWcs)
    {
        try
        {
            var xs = clipCornersWcs.Select(point => point.X).ToArray();
            var ys = clipCornersWcs.Select(point => point.Y).ToArray();
            if (!DwgModelSplitLayout.TryGetClipBounds(xs, ys, out var minX, out var minY, out var maxX, out var maxY))
            {
                return;
            }

            var fit = DwgModelSplitLayout.ComputeModelViewFit(minX, minY, maxX, maxY);
            db.UpdateExt(true);
            db.TileMode = true;
            using var tr = db.TransactionManager.StartTransaction();
            var viewportTable = (ViewportTable)tr.GetObject(db.ViewportTableId, OpenMode.ForWrite);
            var fitted = false;
            foreach (ObjectId viewportId in viewportTable)
            {
                var viewport = (ViewportTableRecord)tr.GetObject(viewportId, OpenMode.ForWrite);
                if (!string.Equals(viewport.Name, "*Active", StringComparison.OrdinalIgnoreCase)
                    && viewport.Number != 1)
                {
                    continue;
                }

                ApplyModelViewFit(viewport, fit);
                fitted = true;
            }

            if (!fitted)
            {
                var viewport = new ViewportTableRecord { Name = "*Active" };
                viewportTable.Add(viewport);
                tr.AddNewlyCreatedDBObject(viewport, true);
                ApplyModelViewFit(viewport, fit);
            }

            tr.Commit();
        }
        catch
        {
            // 视图只影响打开时的观察位置，拆图内容已经写好。
        }
    }

    /// <summary>把计算出的居中视口写到模型视口记录。</summary>
    /// <param name="viewport">模型视口。</param>
    /// <param name="fit">中心与宽高。</param>
    private static void ApplyModelViewFit(ViewportTableRecord viewport, DwgModelSplitLayout.ModelViewFit fit)
    {
        viewport.CenterPoint = new Point2d(fit.CenterX, fit.CenterY);
        viewport.Height = fit.Height;
        viewport.Width = fit.Width;
        viewport.ViewDirection = Vector3d.ZAxis;
        viewport.Target = Point3d.Origin;
        viewport.ViewTwist = 0;
    }
}
