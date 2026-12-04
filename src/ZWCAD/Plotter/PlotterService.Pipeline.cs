using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using ZwSoft.ZwCAD.ApplicationServices;
using ZwSoft.ZwCAD.DatabaseServices;
using ZwSoft.ZwCAD.Geometry;
using ZwSoft.ZwCAD.PlottingServices;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using CadApp = ZwSoft.ZwCAD.ApplicationServices.Application;

/**
 * @file PlotterService.Pipeline.cs（ZWCAD）
 * @description 出图主流程：配置 PlotSettings、校验、执行 Plot/Preview。
 *
 * 主要功能：
 * - PlotDatabase：单任务完整出图（设备、介质、窗口、比例、旋转）
 * - FindLayoutForJob：在事务中定位布局
 * - RunPlot / PreviewDatabase / RunPreview：PlotEngine 执行与预览
 *
 * 核心代码：
 * - plotSettings.CopyFrom(layout)：以布局页面设置为底再改设备
 * - SelectMedia + ConfigurePlotScale + GetPlotWindow：串起介质/比例/窗口
 *
 * 注意：与 AutoCAD Pipeline 职责对齐；平台 API 差异留在本文件内处理。
 */

namespace ZwcadBatchPlot;

public static partial class PlotterService
{
    /** PlotDatabase：单任务完整出图：CopyFrom 布局后配置设备/介质/窗口/比例并 RunPlot。 */
    private static void PlotDatabase(Database db, string documentName, PlotJob job, string deviceName, string styleSheet, AppSettings settings, Document? plotDocument = null)
    {
        WaitForPlotIdle();

        styleSheet = PlotStyleManager.ResolveJobStyle(job, styleSheet);
        // 勾选“打印对象线宽”时改用线宽全为“使用对象线宽”的样式表副本，其余样式设置不变。
        var styleChoice = ObjectLineweightPlotStyle.Resolve(styleSheet, settings.PlotObjectLineweights);

        var oldWorkingDatabase = HostApplicationServices.WorkingDatabase;
        HostApplicationServices.WorkingDatabase = db;
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var layout = FindLayoutForJob(tr, db, job);
            using var plotSettings = new PlotSettings(layout.ModelType);
            plotSettings.CopyFrom(layout);
            var plotWindow = GetPlotWindow(job, plotDocument);

            var validator = PlotSettingsValidator.Current;
            var media = job.RequireExactPaperSize
                ? TrySelectExactSingleMediaWithoutRefresh(
                    validator, plotSettings, job, settings, deviceName, layout.ModelType)
                : null;
            if (media == null && HasCachedMediaNames(deviceName, layout.ModelType))
            {
                // 已有同一 PC5/PMP 的纸张目录时，只绑定设备，不再卸载设备和刷新全部列表。
                validator.SetPlotConfigurationName(plotSettings, deviceName, null);
            }
            else if (media == null)
            {
                // 首次使用或配置文件变化后强制重新读取 PMP，随后缓存纸张目录。
                validator.SetPlotConfigurationName(plotSettings, "None", null);
                validator.SetPlotConfigurationName(plotSettings, deviceName, null);
                validator.RefreshLists(plotSettings);
            }
            TrySetPlotPaperUnits(validator, plotSettings, PlotPaperUnit.Millimeters);

            media ??= SelectMedia(validator, plotSettings, job, settings, deviceName, layout.ModelType, plotWindow);
            if (media == null)
            {
                var allMedia = validator.GetCanonicalMediaNameList(plotSettings).Cast<string>().ToList();
                var debugInfo = string.Join("|", allMedia.Where(x => x.IndexOf("Custom", StringComparison.OrdinalIgnoreCase) >= 0 || x.IndexOf("UserDefined", StringComparison.OrdinalIgnoreCase) >= 0));
                throw new InvalidOperationException(
                    $"未找到匹配 {job.PaperSizeText} 的输出纸张（{job.PaperWidthMm:0.##}x{job.PaperHeightMm:0.##}mm, name={job.PaperName}）。自定义纸张列表: {debugInfo}");
            }

            validator.SetCanonicalMediaName(plotSettings, media.Name);
            EnsureExactMediaSize(plotSettings, job);
            // 写入样式表（勾选“打印对象线宽”时为 __objlw 副本），并显式设置 PlotPlotStyles / PrintLineweights。
            ObjectLineweightPlotStyle.Apply(validator, plotSettings, styleChoice);

            validator.SetPlotWindowArea(plotSettings, plotWindow);
            validator.SetPlotType(plotSettings, ZwSoft.ZwCAD.DatabaseServices.PlotType.Window);
            ConfigurePlotScale(validator, plotSettings, plotWindow, job, settings.HideFrameBoundaryWhenPlotting);
            validator.SetPlotCentered(plotSettings, true);
            var plotRotation = AdjustPaperSpaceRotationForFrame(DetectRotation(media, job, plotWindow, deviceName), job);
            validator.SetPlotRotation(plotSettings, plotRotation);
            job.AppliedPlotRotationCcwDegrees = ToCcwDegrees(plotRotation);
            if (settings.HideFrameBoundaryWhenPlotting)
            {
                TryApplyHiddenFrameWindow(validator, plotSettings, plotWindow, job);
            }

#if ZWCAD2024
            // ZWCAD 2024 的 API 还没有 PlotTransparency；反射写入，缺失时保持默认值。
            plotSettings.GetType().GetProperty("PlotTransparency")?.SetValue(plotSettings, settings.PlotTransparency);
#else
            plotSettings.PlotTransparency = settings.PlotTransparency;
#endif
            // CopyFrom(layout) 会带入布局原开关；按常规设置强制覆盖 PlotPlotStyles / PrintLineweights。
            ObjectLineweightPlotStyle.ApplyFlags(plotSettings, styleChoice);

            var plotInfo = new PlotInfo
            {
                Layout = layout.ObjectId,
                OverrideSettings = plotSettings
            };
            var plotInfoValidator = new PlotInfoValidator
            {
                MediaMatchingPolicy = MatchingPolicy.MatchEnabled
            };
            plotInfoValidator.Validate(plotInfo);
            ObjectLineweightPlotStyle.LogEffective(plotSettings, styleChoice, job, "");

            PrepareOutputFile(job.OutputPath);
            RunPlot(plotInfo, documentName, job.OutputPath, job.DrawingNumber);
            tr.Commit();
            WaitForPlotIdle();
            ValidatePlotOutput(job.OutputPath);
            SignatureStampService.Apply(job, settings);
        }
        finally
        {
            HostApplicationServices.WorkingDatabase = oldWorkingDatabase;
        }
    }

    /** FindLayoutForJob：在事务中定位任务对应 Layout。 */
    private static Layout FindLayoutForJob(Transaction tr, Database db, PlotJob job)
    {
        var blockTable = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var availableLayouts = new List<string>();
        foreach (ObjectId recordId in blockTable)
        {
            var owner = (BlockTableRecord)tr.GetObject(recordId, OpenMode.ForRead);
            if (!owner.IsLayout)
            {
                continue;
            }

            var layout = (Layout)tr.GetObject(owner.LayoutId, OpenMode.ForRead);
            availableLayouts.Add(layout.LayoutName);
            if (string.Equals(owner.Name, job.SpaceName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(layout.LayoutName, job.SpaceName, StringComparison.OrdinalIgnoreCase))
            {
                return layout;
            }
        }

        throw new InvalidOperationException(
            $"未找到目标布局“{job.SpaceName}”。可用布局: {string.Join(", ", availableLayouts)}。请重新扫描图纸。");
    }

    /** RunPlot：PlotEngine 输出到文件并等待空闲。 */
    private static void RunPlot(PlotInfo plotInfo, string documentName, string outputPath, string sheetName)
    {
        using var engine = PlotFactory.CreatePublishEngine();
        // 批打窗自己显示进度与「停止」时，不再弹出引擎进度框，避免把宿主窗盖住/挤到后面。
        PlotProgressDialog? progress = BatchPlotHostProgress.SuppressEnginePlotDialog
            ? null
            : new PlotProgressDialog(false, 1, true);
        var plotStarted = false;
        var documentStarted = false;
        var sheetStarted = false;
        var pageStarted = false;
        var graphicsStarted = false;

        try
        {
            if (progress != null)
            {
                progress.set_PlotMsgString(PlotMessageIndex.DialogTitle, "批量打印");
                progress.set_PlotMsgString(PlotMessageIndex.CancelJobButtonMessage, "取消");
                progress.set_PlotMsgString(PlotMessageIndex.CancelSheetButtonMessage, "取消当前图纸");
                progress.set_PlotMsgString(PlotMessageIndex.SheetSetProgressCaption, "批量打印进度");
                progress.set_PlotMsgString(PlotMessageIndex.SheetProgressCaption, sheetName);
                progress.LowerPlotProgressRange = 0;
                progress.UpperPlotProgressRange = 100;
                progress.PlotProgressPos = 0;
                progress.OnBeginPlot();
                progress.IsVisible = true;
            }

            engine.BeginPlot(progress, null);
            plotStarted = true;
            engine.BeginDocument(plotInfo, documentName, null, 1, true, outputPath);
            documentStarted = true;
            progress?.OnBeginSheet();
            sheetStarted = progress != null;

            using var pageInfo = new PlotPageInfo();
            engine.BeginPage(pageInfo, plotInfo, true, null);
            pageStarted = true;
            engine.BeginGenerateGraphics(null);
            graphicsStarted = true;
            engine.EndGenerateGraphics(null);
            graphicsStarted = false;
            engine.EndPage(null);
            pageStarted = false;

            if (progress != null)
            {
                progress.OnEndSheet();
                sheetStarted = false;
            }

            engine.EndDocument(null);
            documentStarted = false;
            if (progress != null)
            {
                progress.PlotProgressPos = 100;
                progress.OnEndPlot();
            }

            engine.EndPlot(null);
            plotStarted = false;
        }
        finally
        {
            if (graphicsStarted) TryPlotCleanup(() => engine.EndGenerateGraphics(null));
            if (pageStarted) TryPlotCleanup(() => engine.EndPage(null));
            if (sheetStarted && progress != null) TryPlotCleanup(progress.OnEndSheet);
            if (documentStarted) TryPlotCleanup(() => engine.EndDocument(null));
            if (plotStarted)
            {
                if (progress != null) TryPlotCleanup(progress.OnEndPlot);
                TryPlotCleanup(() => engine.EndPlot(null));
            }

            progress?.Dispose();
        }
    }

    /** PreviewDatabase：组装预览用 PlotSettings 后 RunPreview。 */
    private static void PreviewDatabase(Database db, string documentName, PlotJob job, string deviceName, string styleSheet, Document plotDocument)
    {
        WaitForPlotIdle();

        styleSheet = PlotStyleManager.ResolveJobStyle(job, styleSheet);

        var oldWorkingDatabase = HostApplicationServices.WorkingDatabase;
        HostApplicationServices.WorkingDatabase = db;
        try
        {
            using var tr = db.TransactionManager.StartTransaction();
            var singleSettings = AppSettingsStore.Load();
            var styleChoice = ObjectLineweightPlotStyle.Resolve(styleSheet, singleSettings.PlotObjectLineweights);
            var layout = FindLayoutForJob(tr, db, job);
            using var plotSettings = new PlotSettings(layout.ModelType);
            plotSettings.CopyFrom(layout);
            var plotWindow = GetPlotWindow(job, plotDocument);

            var validator = PlotSettingsValidator.Current;
            var media = job.RequireExactPaperSize
                ? TrySelectExactSingleMediaWithoutRefresh(
                    validator, plotSettings, job, singleSettings, deviceName, layout.ModelType)
                : null;
            if (media == null && HasCachedMediaNames(deviceName, layout.ModelType))
            {
                // 已有同一 PC5/PMP 的纸张目录时，只绑定设备，不再卸载设备和刷新全部列表。
                validator.SetPlotConfigurationName(plotSettings, deviceName, null);
            }
            else if (media == null)
            {
                // 首次使用或配置文件变化后强制重新读取 PMP，随后缓存纸张目录。
                validator.SetPlotConfigurationName(plotSettings, "None", null);
                validator.SetPlotConfigurationName(plotSettings, deviceName, null);
                validator.RefreshLists(plotSettings);
            }
            TrySetPlotPaperUnits(validator, plotSettings, PlotPaperUnit.Millimeters);

            media ??= SelectMedia(validator, plotSettings, job, singleSettings, deviceName, layout.ModelType, plotWindow);
            if (media == null)
            {
                throw new InvalidOperationException($"未找到匹配 {job.PaperSizeText} 的打印纸张。");
            }

            validator.SetCanonicalMediaName(plotSettings, media.Name);
            EnsureExactMediaSize(plotSettings, job);
            // 预览与正式打印同一规则：勾选“打印对象线宽”时用 __objlw 副本。
            ObjectLineweightPlotStyle.Apply(validator, plotSettings, styleChoice);

            validator.SetPlotWindowArea(plotSettings, plotWindow);
            validator.SetPlotType(plotSettings, ZwSoft.ZwCAD.DatabaseServices.PlotType.Window);
            ConfigurePlotScale(validator, plotSettings, plotWindow, job, singleSettings.HideFrameBoundaryWhenPlotting);
            validator.SetPlotCentered(plotSettings, true);
            var plotRotation = AdjustPaperSpaceRotationForFrame(DetectRotation(media, job, plotWindow, deviceName), job);
            validator.SetPlotRotation(plotSettings, plotRotation);
            job.AppliedPlotRotationCcwDegrees = ToCcwDegrees(plotRotation);
            if (singleSettings.HideFrameBoundaryWhenPlotting)
            {
                TryApplyHiddenFrameWindow(validator, plotSettings, plotWindow, job);
            }

#if ZWCAD2024
            // 同上：单张打印路径也按能力写入，兼容没有该属性的 ZWCAD 2024。
            plotSettings.GetType().GetProperty("PlotTransparency")?.SetValue(plotSettings, singleSettings.PlotTransparency);
#else
            plotSettings.PlotTransparency = singleSettings.PlotTransparency;
#endif
            // CopyFrom(layout) 会带入布局原开关；按常规设置强制覆盖 PlotPlotStyles / PrintLineweights。
            ObjectLineweightPlotStyle.ApplyFlags(plotSettings, styleChoice);

            var plotInfo = new PlotInfo
            {
                Layout = layout.ObjectId,
                OverrideSettings = plotSettings
            };
            new PlotInfoValidator
            {
                MediaMatchingPolicy = MatchingPolicy.MatchEnabled
            }.Validate(plotInfo);
            ObjectLineweightPlotStyle.LogEffective(plotSettings, styleChoice, job, "预览");

            RunPreview(plotInfo, documentName);
            tr.Commit();
            WaitForPlotIdle();
        }
        finally
        {
            HostApplicationServices.WorkingDatabase = oldWorkingDatabase;
        }
    }

    /** RunPreview：创建预览引擎显示打印预览。
     *  ESC 取消（eUserBreak）视为正常退出，不弹错误；
     *  ESC 中断后引擎可能残留失效状态，导致下一次预览报空引用——失败自动重建引擎重试一次。 */
    private static void RunPreview(PlotInfo plotInfo, string documentName)
    {
        const int maxAttempts = 2;
        for (var attempt = 1; ; attempt++)
        {
            var engine = PlotFactory.CreatePreviewEngine((int)PreviewEngineFlags.Plot);
            if (engine == null)
            {
                if (attempt >= maxAttempts)
                {
                    throw new InvalidOperationException("无法创建打印预览引擎（引擎创建返回空）。");
                }

                Thread.Sleep(400);
                continue;
            }

            var plotStarted = false;
            var documentStarted = false;
            var pageStarted = false;
            var graphicsStarted = false;
            try
            {
                engine.BeginPlot(null, null);
                plotStarted = true;
                engine.BeginDocument(plotInfo, documentName, null, 1, false, null);
                documentStarted = true;
                using var pageInfo = new PlotPageInfo();
                engine.BeginPage(pageInfo, plotInfo, true, null);
                pageStarted = true;
                engine.BeginGenerateGraphics(null);
                graphicsStarted = true;
                engine.EndGenerateGraphics(null);
                graphicsStarted = false;
                engine.EndPage(null);
                pageStarted = false;
                engine.EndDocument(null);
                documentStarted = false;
                engine.EndPlot(null);
                plotStarted = false;
                return;
            }
            catch (Exception ex)
            {
                if (IsPlotCancelledByUser(ex))
                {
                    // 用户在预览窗按 ESC / 取消：正常退出，不当作失败。
                    return;
                }

                if (attempt >= maxAttempts)
                {
                    throw;
                }

                // 非 ESC 导致的失败：等待引擎空闲后重建引擎整体重试一次。
                try
                {
                    WaitForPlotIdle();
                }
                catch
                {
                    // 等待超时也照常重试一次。
                }

                Thread.Sleep(300);
            }
            finally
            {
                if (graphicsStarted) TryPlotCleanup(() => engine.EndGenerateGraphics(null));
                if (pageStarted) TryPlotCleanup(() => engine.EndPage(null));
                if (documentStarted) TryPlotCleanup(() => engine.EndDocument(null));
                if (plotStarted) TryPlotCleanup(() => engine.EndPlot(null));
                // 引擎 Dispose 在 ESC 中断后可能抛空引用；吞掉，避免掩盖原始异常。
                TryPlotCleanup(engine.Dispose);
            }
        }
    }
}
