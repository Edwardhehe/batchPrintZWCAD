# 合并清单：main-GM（v1.0.0.72） ↔ batchPrintLA（v1.15.14）

> 本文档只做分析，不涉及任何代码改动。数据来自 `src/Common` 逐文件比对（`.cs` + `.xaml`，排除 `obj/`、`bin/`）。
> 
> - GM：`D:\00YPL内部环境V1.0\08-插件整理\打印\LA批量打印-平替代MSteel批打印\GM LA批打印-源码-v1.15.7.6-20260924`（远程 `gitee.com/one78/main-GM`，master，v1.0.0.72）
> - LA：`E:\编程\2026-12-08-11-12-25`（远程 `gitee.com/one78_admin/batchPrintLA`，main，v1.15.14）
> - 相似度 = 去掉 `using`/预处理指令/注释/空行后的行序列相似度，用来排除「只差写法」的噪声。

## 0. 总账

| 类别 | 数量 | 说明 |
|---|---|---|
| 同名同内容 | 19 | 无需处理 |
| 同名不同内容 | 126 | 需要合并决策，见第 2–5 节 |
| 仅 GM 有 | 144 | 搬入候选，见第 6 节 |
| 仅 LA 有 | 14 | 反向移植候选，见第 7 节 |

## 1. 执行顺序（不要打乱）

| 阶段 | 做什么 | 前置条件 |
|---|---|---|
| ① 地基 | `CadUsings.cs`、`Infrastructure/*`、`Utilities/*`、`Geometry/*` | 无 |
| ② 子系统 | 拆图骨架换 GM 版、扫描/打印管道对齐、字体替换、计时、过滤 | ① 完成 |
| ③ 功能块 | 三点图签、字段识别、多进程、自动更新、主题 | ② 完成 |
| ④ 汇聚点 | `AppSettingsStore`、`Models`、两个批打窗体、`SettingsForm`、`PdfDocumentService` | ③ 完成 |
| ⑤ 反向移植 | 合并方式、信息1 分组命名、拆图覆盖防护、签章补丁 | ④ 完成 |

## 2. 阶段 ①：≥90% 直接对齐（42 个，成本最低）

| 文件 | 相似度 | GM 行 / LA 行 | 动作 | 备注 |
|---|---|---|---|---|
| `Services/Plotting/PlotTextGeometryFileUpdater.cs` | 100.0% | 79 / 79 | 用 GM 版覆盖 | — |
| `Services/Plotting/PlotWindowInset.cs` | 100.0% | 145 / 150 | 用 GM 版覆盖 | — |
| `Geometry/RectangleGeometry.cs` | 99.8% | 353 / 357 | 用 GM 版覆盖 | — |
| `Services/Scanning/TianzhengTextReader.cs` | 99.8% | 376 / 380 | 用 GM 版覆盖 | — |
| `Views/CustomScaleForm.cs` | 99.8% | 339 / 332 | 用 GM 版覆盖 | — |
| `Models/SignatureModels.cs` | 99.7% | 361 / 352 | 用 GM 版覆盖 | — |
| `Services/Plotting/ObjectLineweightPlotStyle.cs` | 99.7% | 426 / 428 | 用 GM 版覆盖 | — |
| `Services/Scanning/ObjectSelectionPrompt.cs` | 99.7% | 244 / 244 | 用 GM 版覆盖 | — |
| `Views/ImageProcessDialog.xaml.cs` | 99.7% | 946 / 946 | 用 GM 版覆盖 | — |
| `Views/StampEditDialog.xaml.cs` | 99.7% | 437 / 437 | 用 GM 版覆盖 | — |
| `Views/SignatureLibraryManagerForm.xaml` | 99.5% | 321 / 320 | 用 GM 版覆盖 | — |
| `Views/StampLibraryForm.xaml` | 99.5% | 321 / 320 | 用 GM 版覆盖 | — |
| `Views/ImageProcessDialog.xaml` | 99.4% | 250 / 249 | 用 GM 版覆盖 | — |
| `Views/SignatureEditDialog.xaml.cs` | 99.2% | 355 / 355 | 用 GM 版覆盖 | — |
| `Views/StampEditDialog.xaml` | 99.1% | 189 / 188 | 用 GM 版覆盖 | — |
| `Views/SignatureEditDialog.xaml` | 98.9% | 154 / 153 | 用 GM 版覆盖 | — |
| `Commands/RectangleBatchVerifyCommands.cs` | 98.8% | 397 / 411 | 用 GM 版覆盖 | — |
| `Commands/PendingPlotPreview.cs` | 98.6% | 97 / 108 | 用 GM 版覆盖 | — |
| `Views/SignatureLibraryManagerForm.xaml.cs` | 98.3% | 964 / 964 | 用 GM 版覆盖 | — |
| `Views/StampLibraryForm.xaml.cs` | 98.1% | 1007 / 1009 | 用 GM 版覆盖 | — |
| `Services/Paper/ArbitraryPaperPicker.cs` | 97.9% | 108 / 121 | 用 GM 版覆盖 | — |
| `Services/Paper/ScaleSettingsPicker.cs` | 97.8% | 243 / 267 | 用 GM 版覆盖 | — |
| `Services/Plotting/PdfRasterExport.cs` | 97.6% | 453 / 442 | 用 GM 版覆盖 | 可整体覆盖，但覆盖后要确认 LA 侧 DualFormatOutput 的两处调用点仍能编译（参数签名一致） |
| `Models/SignatureLibraryStore.cs` | 97.3% | 916 / 913 | 用 GM 版覆盖 | — |
| `Services/Plotting/DwgSplit/DwgDatabaseCleanup.cs` | 97.3% | 316 / 347 | 用 GM 版覆盖 | — |
| `Commands/RectangleScanProfileCommands.cs` | 96.2% | 104 / 112 | 用 GM 版覆盖 | — |
| `Views/BatchPrintProgressWindow.xaml.cs` | 95.9% | 141 / 145 | 用 GM 版覆盖 | — |
| `Infrastructure/CadRibbonInstaller.cs` | 95.4% | 1686 / 1637 | 用 GM 版覆盖 | 以 GM 为准（Ribbon 页签更多），合完核对 LA 的按钮是否都在 |
| `Commands/SignatureCommands.cs` | 95.3% | 466 / 480 | 用 GM 版覆盖 | — |
| `Geometry/ThreePointAffine.cs` | 94.8% | 494 / 445 | 核对差异后覆盖 | — |
| `Views/BatchPrintProgressWindow.xaml` | 94.6% | 80 / 78 | 核对差异后覆盖 | — |
| `Services/Plotting/DwgSplit/DwgPaperSplitter.cs` | 94.2% | 180 / 175 | 核对差异后覆盖 | — |
| `Views/DrawingNumberReorderControl.xaml.cs` | 93.6% | 108 / 106 | 核对差异后覆盖 | — |
| `Views/ShortcutSettingsControl.xaml` | 93.2% | 47 / 47 | 核对差异后覆盖 | — |
| `Infrastructure/CommandAliasManager.cs` | 91.7% | 494 / 459 | 核对差异后覆盖 | — |
| `Views/DrawingNumberReorderDialog.xaml.cs` | 91.5% | 47 / 45 | 核对差异后覆盖 | — |
| `Services/Plotting/PdfStampService.cs` | 91.4% | 650 / 723 | 核对差异后覆盖 | — |
| `Services/Plotting/DwgSplit/DwgSplitGeometry.cs` | 90.9% | 1144 / 1331 | 核对差异后覆盖 | — |
| `Views/SinglePlotPaperSelectionForm.xaml` | 90.7% | 48 / 46 | 核对差异后覆盖 | — |
| `Commands/EditTitleBlockCommands.cs` | 90.3% | 596 / 549 | 核对差异后覆盖 | 以 GM 为准 |
| `Services/Paper/PaperSizeDetector.cs` | 90.3% | 1555 / 1389 | 核对差异后覆盖 | — |
| `Views/DrawingNumberReorderDialog.xaml` | 90.3% | 16 / 15 | 核对差异后覆盖 | — |

## 3. 阶段 ②–③：75–90% 逐点合并（26 个）

| 文件 | 相似度 | GM 行 / LA 行 | 动作 | 备注 |
|---|---|---|---|---|
| `Models/Models.cs` | 89.8% | 407 / 244 | 三方合并（GM 为骨架） | 字段取并集；PlotJob 以 GM 版为准（含序号/字段识别来源） |
| `Views/ShortcutSettingsDialog.xaml` | 89.7% | 15 / 14 | 三方合并（GM 为骨架） | 取 GM 版（快捷键项更多） |
| `Infrastructure/LoadedAssemblyResolver.cs` | 89.4% | 70 / 55 | 三方合并（GM 为骨架） | 取 GM 版（含多进程程序集加载路径） |
| `Services/Plotting/PdfAutoRotateService.cs` | 89.1% | 710 / 579 | 三方合并（GM 为骨架） | 以 GM 为准（自动转正策略更多） |
| `Infrastructure/BatchPrintProgressSession.cs` | 88.2% | 93 / 85 | 三方合并（GM 为骨架） | 以 GM 为准 |
| `Views/SignatureSlotSetupDialog.cs` | 88.2% | 1046 / 1166 | 三方合并（GM 为骨架） | 以 GM 为准 |
| `Services/Paper/PmpCustomPaper.cs` | 88.1% | 623 / 676 | 三方合并（GM 为骨架） | 以 GM 为准（PMP 编辑更全） |
| `Commands/AddTitleBlockCommands.cs` | 87.4% | 752 / 632 | 三方合并（GM 为骨架） | 以 GM 为准，补 LA 的角点模式入口 |
| `Views/ScanSpacePickerDialog.xaml` | 86.4% | 23 / 21 | 三方合并（GM 为骨架） | 取 GM 版 |
| `Views/TitleBlockLibraryManagerForm.xaml` | 86.2% | 81 / 85 | 三方合并（GM 为骨架） | 随 .xaml.cs，取 GM 版（字段模板列更多） |
| `Infrastructure/CadWindowFocus.cs` | 85.9% | 145 / 108 | 三方合并（GM 为骨架） | 以 GM 为准 |
| `Views/AboutDialog.xaml` | 85.7% | 18 / 17 | 三方合并（GM 为骨架） | 以 GM 为准 |
| `Views/DrawingNumberReorderControl.xaml` | 85.7% | 107 / 103 | 三方合并（GM 为骨架） | 取 GM 版 |
| `Infrastructure/CadDialog.cs` | 84.0% | 77 / 103 | 三方合并（GM 为骨架） | GM 版含非模态等待，取 GM |
| `Views/QrCodeSetupDialog.cs` | 84.0% | 938 / 824 | 三方合并（GM 为骨架） | 以 GM 为准（二维码字段更多） |
| `Views/ScanSpacePickerDialog.xaml.cs` | 83.4% | 399 / 385 | 三方合并（GM 为骨架） | 以 GM 为准（扫描空间选择逻辑更全） |
| `Services/Paper/CustomPaperBatchPreparer.cs` | 83.2% | 258 / 209 | 三方合并（GM 为骨架） | 以 GM 为准，核对 LA 的双格式第二遍调用 |
| `Views/TitleBlockLibraryManagerForm.xaml.cs` | 82.4% | 1038 / 1036 | 三方合并（GM 为骨架） | 以 GM 为准，补 LA 的角点模式分组入口 |
| `Infrastructure/RectangleScanProgressSession.cs` | 81.8% | 146 / 102 | 三方合并（GM 为骨架） | 以 GM 为准 |
| `Geometry/FourLineRectangleFinder.cs` | 81.5% | 707 / 588 | 三方合并（GM 为骨架） | 以 GM 为准（识别策略更多） |
| `Commands/RangeCornerJig.cs` | 80.4% | 184 / 146 | 三方合并（GM 为骨架） | 取 GM 版，核对 LA 框选步进参数 |
| `Views/FieldBoxSelectDialog.cs` | 80.1% | 1605 / 1174 | 三方合并（GM 为骨架） | 以 GM 为准，LA 侧是精简交互 |
| `Models/TitleBlockLibraryStore.cs` | 79.8% | 248 / 184 | 三方合并（GM 为骨架） | 字段取并集（GM 有字段模板扩展） |
| `Services/Scanning/CadTextExtractor.cs` | 77.8% | 1742 / 1356 | 三方合并（GM 为骨架） | 以 GM 为准，保留 LA 的天正文字读取分支 |
| `Utilities/DwgBatchFilePicker.cs` | 76.6% | 1350 / 1084 | 三方合并（GM 为骨架） | 以 GM 为准（含重复框/自动保存副本过滤） |
| `Services/Plotting/DwgSplit/DwgSplitService.cs` | 76.2% | 440 / 317 | 三方合并（GM 为骨架） | 以 GM 版为骨架（已拆成 7 个协作类），把 LA 的 PathGuard 与双格式调用点补进去 |

## 4. 阶段 ③：50–75% 按功能点拆（34 个）

| 文件 | 相似度 | GM 行 / LA 行 | 动作 | 备注 |
|---|---|---|---|---|
| `Views/SinglePlotForm.xaml` | 74.5% | 129 / 102 | 按功能点拆开合并 | 随 .xaml.cs 一起 |
| `Services/Scanning/ScanCandidateFilter.cs` | 73.9% | 183 / 173 | 按功能点拆开合并 | 以 GM 为准 |
| `Views/SortOrderDialog.xaml.cs` | 72.7% | 56 / 43 | 按功能点拆开合并 | 取 GM 版 |
| `Views/ThreePointCaptureForm.xaml.cs` | 72.1% | 460 / 358 | 按功能点拆开合并 | 随三点子系统取 GM 版 |
| `Services/Scanning/ThreePointTextPoolSource.cs` | 71.8% | 417 / 246 | 按功能点拆开合并 | 随三点子系统取 GM 版 |
| `Views/ThreePointCaptureForm.xaml` | 71.6% | 94 / 64 | 按功能点拆开合并 | 随三点子系统取 GM 版 |
| `Utilities/AtomicFileWriter.cs` | 70.7% | 209 / 195 | 按功能点拆开合并 | 核对后取 GM 版 |
| `Services/Scanning/TitleBlockScanner.cs` | 68.8% | 3045 / 1730 | 按功能点拆开合并 | 差异 68%，功能拆开合：GM 多了字段识别规则/序号/双语拼接，需逐特性核对 |
| `Utilities/TitleBlockRegionConverter.cs` | 66.7% | 156 / 87 | 按功能点拆开合并 | 以 GM 为准 |
| `Infrastructure/CadMenuInstaller.cs` | 66.2% | 503 / 400 | 按功能点拆开合并 | 以 GM 为准（菜单项更多） |
| `Views/ThreePointLibraryManagerForm.xaml` | 65.1% | 102 / 73 | 按功能点拆开合并 | 随三点子系统取 GM 版 |
| `Commands/SinglePlotCommands.cs` | 64.5% | 474 / 318 | 按功能点拆开合并 | 以 GM 为准（单张出图功能更全） |
| `Commands/CoordinateUtils.cs` | 63.4% | 161 / 82 | 按功能点拆开合并 | — |
| `Infrastructure/TemporarySequenceOverlay.cs` | 62.9% | 899 / 643 | 按功能点拆开合并 | 以 GM 为准（序号标注能力更全） |
| `Views/BatchPlotForm.xaml` | 62.0% | 341 / 265 | 按功能点拆开合并 | 随 BatchPlotForm.xaml.cs 一起处理；格式下拉项、合并勾选框提示按 GM 版为准 |
| `Models/TitleBlockQrCode.cs` | 61.8% | 136 / 63 | 按功能点拆开合并 | 以 GM 为准（字段更多） |
| `Views/AboutControl.xaml.cs` | 61.8% | 42 / 53 | 按功能点拆开合并 | 以 GM 为准 |
| `Views/SortOrderDialog.xaml` | 61.5% | 24 / 15 | 按功能点拆开合并 | 取 GM 版 |
| `Utilities/BatchPlotLogger.cs` | 61.4% | 153 / 81 | 按功能点拆开合并 | 以 GM 为准，LA 的两套日志（PluginLog/BatchPlotLogger）建议统一 |
| `Views/WpfUi.xaml` | 60.6% | 133 / 76 | 按功能点拆开合并 | 以 GM 为准（样式更多） |
| `Views/AboutControl.xaml` | 60.3% | 70 / 57 | 按功能点拆开合并 | 以 GM 为准 |
| `Services/Scanning/ThreePointTitleScanner.cs` | 60.0% | 2604 / 1449 | 按功能点拆开合并 | 随三点子系统取 GM 版 |
| `Views/BatchPlotForm.xaml.cs` | 58.9% | 5001 / 3208 | 按功能点拆开合并 | 第 4 阶段处理：以 GM 为骨架，只反向移植「合并方式」；双格式改调 GM 的 PdfDwfComposite/PdfDxfComposite |
| `Services/Plotting/PlotStyleManager.cs` | 58.1% | 708 / 593 | 按功能点拆开合并 | 以 GM 为准，核对 LA 的 CTB 选择体验改动是否保留 |
| `Services/Scanning/CadTextUpdater.cs` | 58.1% | 1318 / 585 | 按功能点拆开合并 | 回写逻辑两版不同（GM 1067 行/LA 503 行），以 GM 为准，确认 LA 的写回诊断不丢 |
| `Services/Scanning/ThreePointScanLog.cs` | 58.0% | 112 / 69 | 按功能点拆开合并 | 随三点子系统取 GM 版 |
| `Models/ThreePointLibrary.cs` | 55.8% | 575 / 306 | 按功能点拆开合并 | — |
| `Views/RectangleBatchPlotForm.xaml` | 55.2% | 384 / 291 | 按功能点拆开合并 | 随 .xaml.cs 一起处理 |
| `Services/Scanning/RectangleFrameScanner.cs` | 53.8% | 3773 / 2469 | 按功能点拆开合并 | 同上，GM 侧多三点与过滤能力 |
| `Services/Plotting/SignatureStampService.cs` | 52.6% | 690 / 368 | 按功能点拆开合并 | 三方合并：GM 的印章能力 + LA 的 StampContentOrientation/StampSkipNotices（旋转与跳过提示） |
| `Geometry/BlockFrameGeometry.cs` | 52.1% | 807 / 319 | 按功能点拆开合并 | — |
| `Services/Scanning/DwgSpaceCatalog.cs` | 51.6% | 321 / 171 | 按功能点拆开合并 | — |
| `Services/Scanning/FrameBlockNamePicker.cs` | 51.5% | 96 / 100 | 按功能点拆开合并 | 以 GM 为准，保留 LA 的 BlockNameRules 判定 |
| `Utilities/MultiFileJobMerge.cs` | 50.6% | 273 / 93 | 按功能点拆开合并 | LA 版被大幅精简（69 行），以 GM 为准 |

## 5. 阶段 ④：<50% 二选一（24 个，不要逐行合）

| 文件 | 相似度 | GM 行 / LA 行 | 动作 | 备注 |
|---|---|---|---|---|
| `Views/SortOrderControl.xaml.cs` | 15.2% | 364 / 41 | 二选一（建议 GM 版） | LA 是空壳（29 行），直接取 GM 版 |
| `Infrastructure/TransientFrameMarkers.cs` | 15.8% | 336 / 456 | 二选一（建议 GM 版） | 取 GM 版（临时框标记，LA 侧是精简实现） |
| `Views/RectangleBatchPlotForm.ThreePoint.cs` | 20.1% | 551 / 106 | 二选一（建议 GM 版） | LA 侧是残缺版，直接取 GM 版（三点图签分部类） |
| `Views/SortOrderControl.xaml` | 21.5% | 104 / 132 | 二选一（建议 GM 版） | 直接取 GM 版 |
| `Utilities/QuarterRotation.cs` | 24.6% | 136 / 49 | 二选一（建议 GM 版） | 取 GM 版 |
| `Geometry/SpatialSorter.cs` | 25.6% | 556 / 138 | 二选一（建议 GM 版） | 以 GM 为准（排序策略更全） |
| `Services/Scanning/ThreePointTextCollector.cs` | 30.6% | 1492 / 483 | 二选一（建议 GM 版） | 随三点图签子系统取 GM 版，不做逐行合并 |
| `Views/SettingsForm.xaml` | 34.8% | 1141 / 583 | 二选一（建议 GM 版） | 随 .xaml.cs 一起处理；GM 设置页分组更多（字体替换/出图质量/更新时间等） |
| `Geometry/CadCoordinateSystem.cs` | 37.5% | 679 / 299 | 二选一（建议 GM 版） | 以 GM 为准（坐标转换更全），LA 侧仅依赖其公开方法 |
| `Views/TextInputDialog.xaml.cs` | 38.5% | 98 / 89 | 二选一（建议 GM 版） | 取 GM 版 |
| `Utilities/CrossProcessMutex.cs` | 41.5% | 171 / 94 | 二选一（建议 GM 版） | 取 GM 版（多进程依赖它，必须先合） |
| `Views/SettingsForm.xaml.cs` | 41.5% | 4117 / 1413 | 二选一（建议 GM 版） | 第 4 阶段处理：设置项取并集，LA 独有只有「合并方式」三选一 |
| `Services/Plotting/DwgSplit/DwgModelSplitter.cs` | 42.5% | 115 / 237 | 二选一（建议 GM 版） | 用 GM 版（含外部参照/裁剪）；把 LA 的 DwgSplitBatchPathGuard 覆盖防护移植进来 |
| `Services/Plotting/QrCodeRenderer.cs` | 42.9% | 641 / 214 | 二选一（建议 GM 版） | 以 GM 为准（含二维码内容模板） |
| `Utilities/FileNameSanitizer.cs` | 43.1% | 763 / 453 | 二选一（建议 GM 版） | GM 版含字段模板/占位符清洗，LA 版有二开命名；以 GM 为基线补 LA 分支 |
| `Commands/ThreePointCommands.cs` | 44.4% | 1358 / 751 | 二选一（建议 GM 版） | 随三点子系统整体取 GM 版 |
| `Commands/BatchPlotCommands.cs` | 44.9% | 1466 / 1295 | 二选一（建议 GM 版） | 命令注册取并集：GM 有探测/诊断命令，LA 有双格式入口；以 GM 为准再补 LA 命令 |
| `Models/AppSettingsStore.cs` | 44.9% | 1970 / 733 | 二选一（建议 GM 版） | 第 4 阶段处理：字段取并集（GM 全量 + LA 的 MergePdfMode/Info1 系列），旧配置兜底逻辑两版都要保留 |
| `Services/Plotting/PdfDocumentService.cs` | 48.0% | 1055 / 350 | 二选一（建议 GM 版） | 保留 GM 的 PlanMerges，把 LA 的 PdfMergePlanner 粒度（全部/按文件/按文件夹）接进去，不整体替换 |
| `Views/RectangleBatchPlotForm.xaml.cs` | 48.2% | 6147 / 3605 | 二选一（建议 GM 版） | 第 4 阶段处理，同上；注意 GM 有 .ThreePoint.cs 分部类，LA 侧无 |
| `Views/SinglePlotForm.xaml.cs` | 48.3% | 583 / 186 | 二选一（建议 GM 版） | 以 GM 为准（单张出图功能更全） |
| `Infrastructure/DirectoryTableGenerator.cs` | 48.4% | 1242 / 682 | 二选一（建议 GM 版） | 以 GM 为准（含信息1/目录模板） |
| `Views/ThreePointLibraryManagerForm.xaml.cs` | 49.2% | 563 / 242 | 二选一（建议 GM 版） | 取 GM 版（随三点子系统） |
| `Views/TextInputDialog.xaml` | 49.3% | 41 / 38 | 二选一（建议 GM 版） | 取 GM 版 |

## 6. 仅 GM 有的 144 个（搬入候选）

| 文件 | GM 行 | 动作 | 依赖 / 备注 |
|---|---|---|---|
| `CadUsings.cs` | 60 | **必须先合** | GM 集中式平台引用；合了它，后面 100+ 个文件的写法差异会自动消失 |
| `Commands/AnchorPickJig.cs` | 448 | 搬入 | 命令入口，需在 CommandAliasManager 注册 |
| `Commands/FieldSyncProbeCommands.cs` | 519 | 搬入（调试命令，可整块） | 需 CommandAliasManager/菜单注册；不影响正常功能 |
| `Commands/OverScanProbeCommands.cs` | 282 | 搬入（调试命令，可整块） | 需 CommandAliasManager/菜单注册；不影响正常功能 |
| `Commands/PaperLockProbeCommands.cs` | 168 | 搬入（调试命令，可整块） | 需 CommandAliasManager/菜单注册；不影响正常功能 |
| `Commands/PlotSpeedProbeCommands.cs` | 193 | 搬入（调试命令，可整块） | 需 CommandAliasManager/菜单注册；不影响正常功能 |
| `Commands/RectBatchProbeCommands.cs` | 175 | 搬入（调试命令，可整块） | 需 CommandAliasManager/菜单注册；不影响正常功能 |
| `Commands/RectSwitchProbeCommands.cs` | 229 | 搬入（调试命令，可整块） | 需 CommandAliasManager/菜单注册；不影响正常功能 |
| `Commands/ScanProbeCommands.cs` | 393 | 搬入（调试命令，可整块） | 需 CommandAliasManager/菜单注册；不影响正常功能 |
| `Commands/SideScanProbeCommands.cs` | 251 | 搬入（调试命令，可整块） | 需 CommandAliasManager/菜单注册；不影响正常功能 |
| `Commands/SplitProbeCommands.cs` | 771 | 搬入（调试命令，可整块） | 需 CommandAliasManager/菜单注册；不影响正常功能 |
| `Commands/ThreePointVerifyCommands.cs` | 369 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Commands/WritebackDiagProbeCommands.cs` | 409 | 搬入（调试命令，可整块） | 需 CommandAliasManager/菜单注册；不影响正常功能 |
| `Commands/XrefProbeCommands.cs` | 186 | 搬入（调试命令，可整块） | 需 CommandAliasManager/菜单注册；不影响正常功能 |
| `Diagnostics/GmLog.cs` | 349 | 搬入 | LA 的 PluginLog 建议并入 GmLog，避免两套日志 |
| `Geometry/CornerMarkTrim.cs` | 150 | 搬入 | 纯几何计算，无外部依赖，先合 |
| `Geometry/FrameInnerRim.cs` | 305 | 搬入 | 纯几何计算，无外部依赖，先合 |
| `Geometry/FrameMarkRing.cs` | 186 | 搬入 | 纯几何计算，无外部依赖，先合 |
| `Geometry/PaperMarginShift.cs` | 181 | 搬入 | 纯几何计算，无外部依赖，先合 |
| `Geometry/ThreePointPaperMapping.cs` | 133 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Infrastructure/CadInfoCenterHider.cs` | 245 | 搬入 | 宿主适配层，先合 |
| `Infrastructure/CadModelessWait.cs` | 99 | 搬入 | 宿主适配层，先合 |
| `Infrastructure/HostAdapter.cs` | 161 | 搬入 | 宿主适配层，先合 |
| `Infrastructure/HostWindowZOrderFollow.cs` | 240 | 搬入 | 宿主适配层，先合 |
| `Infrastructure/PluginCrashLog.cs` | 267 | 搬入 | 宿主适配层，先合 |
| `Infrastructure/PluginLogPaths.cs` | 226 | 搬入 | 宿主适配层，先合 |
| `Infrastructure/PreviewImageLoader.cs` | 220 | 搬入 | 宿主适配层，先合 |
| `Infrastructure/PrintFocusGuard.cs` | 172 | 搬入 | 宿主适配层，先合 |
| `Infrastructure/SinglePlotTiming.cs` | 52 | 搬入（出图计时子系统） | 依赖 SettingsForm 新增计时页 + PdfDocumentService 埋点 |
| `Infrastructure/SplitThumbnailRenderer.cs` | 199 | 搬入（拆图骨架换 GM 版） | 与 LA 的 DwgSplitService 单体结构冲突，需一并替换 |
| `Models/AnchorPickShapeKind.cs` | 22 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Models/DirectoryGenerationRecordStore.cs` | 429 | 搬入（随对应子系统） | 注意 AppSettingsStore 同步加字段 |
| `Models/DwgSplitOptions.cs` | 252 | 搬入（拆图骨架换 GM 版） | 与 LA 的 DwgSplitService 单体结构冲突，需一并替换 |
| `Models/FieldRecognitionRules.cs` | 181 | 随字段识别子系统整体搬 | 依赖 TitleBlockScanner 与字段对话框 |
| `Models/FieldRecognitionSource.cs` | 151 | 随字段识别子系统整体搬 | 依赖 TitleBlockScanner 与字段对话框 |
| `Models/FileNameFieldSpec.cs` | 189 | 搬入（随对应子系统） | 注意 AppSettingsStore 同步加字段 |
| `Models/FontChoiceCatalog.cs` | 304 | 搬入（字体替换子系统） | 依赖 AppSettings 字体映射字段 + 打印管道注入点 |
| `Models/FontSubstitutionRules.cs` | 99 | 搬入（字体替换子系统） | 依赖 AppSettings 字体映射字段 + 打印管道注入点 |
| `Models/MultiProcessTriggerRules.cs` | 259 | 搬入（随对应子系统） | 注意 AppSettingsStore 同步加字段 |
| `Models/NamingTemplateRules.cs` | 92 | 搬入（随对应子系统） | 注意 AppSettingsStore 同步加字段 |
| `Models/OutputSaveVersion.cs` | 167 | 搬入（随对应子系统） | 注意 AppSettingsStore 同步加字段 |
| `Models/SequenceFontCatalog.cs` | 95 | 搬入（字体替换子系统） | 依赖 AppSettings 字体映射字段 + 打印管道注入点 |
| `Models/SequenceMarkStyle.cs` | 182 | 搬入（字体替换子系统） | 依赖 AppSettings 字体映射字段 + 打印管道注入点 |
| `Models/SequenceMarkStyleSettings.cs` | 39 | 搬入（字体替换子系统） | 依赖 AppSettings 字体映射字段 + 打印管道注入点 |
| `Models/ShxFontClassifier.cs` | 218 | 搬入（字体替换子系统） | 依赖 AppSettings 字体映射字段 + 打印管道注入点 |
| `Models/SinglePlotRecognitionRules.cs` | 221 | 搬入（随对应子系统） | 注意 AppSettingsStore 同步加字段 |
| `Models/ThreePointAnchorPool.cs` | 144 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Models/ThreePointFamilyMatch.cs` | 124 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Models/ThreePointFileNameRules.cs` | 23 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Models/ThreePointPickRules.cs` | 145 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Models/ThreePointShapeSample.cs` | 292 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Models/ThreePointTextSample.cs` | 116 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Models/ThumbnailScene.cs` | 120 | 搬入（随对应子系统） | 注意 AppSettingsStore 同步加字段 |
| `Models/TitleBlockFieldCatalog.cs` | 567 | 随字段识别子系统整体搬 | 依赖 TitleBlockScanner 与字段对话框 |
| `Models/TitleBlockFieldSanitizer.cs` | 218 | 随字段识别子系统整体搬 | 依赖 TitleBlockScanner 与字段对话框 |
| `MultiProcess/MultiProcessAvailability.cs` | 23 | 搬入（先合 CrossProcessMutex） | 依赖 AppSettings 多进程开关 + 两个批打窗体的调用点 |
| `MultiProcess/MultiProcessCoordinator.cs` | 841 | 搬入（先合 CrossProcessMutex） | 依赖 AppSettings 多进程开关 + 两个批打窗体的调用点 |
| `MultiProcess/MultiProcessProtocol.cs` | 229 | 搬入（先合 CrossProcessMutex） | 依赖 AppSettings 多进程开关 + 两个批打窗体的调用点 |
| `MultiProcess/MultiProcessWorkerHost.cs` | 411 | 搬入（先合 CrossProcessMutex） | 依赖 AppSettings 多进程开关 + 两个批打窗体的调用点 |
| `Services/Paper/ZwcadPmpEditor.cs` | 328 | 搬入 | 纸张/PMP 编辑，独立度较高 |
| `Services/Plotting/DwgSplit/DwgSplitModelSpaceCleaner.cs` | 442 | 搬入（拆图骨架换 GM 版） | 与 LA 的 DwgSplitService 单体结构冲突，需一并替换 |
| `Services/Plotting/DwgSplit/DwgSplitOutputSave.cs` | 41 | 搬入（拆图骨架换 GM 版） | 与 LA 的 DwgSplitService 单体结构冲突，需一并替换 |
| `Services/Plotting/DwgSplit/DwgSplitViewReset.cs` | 121 | 搬入（拆图骨架换 GM 版） | 与 LA 的 DwgSplitService 单体结构冲突，需一并替换 |
| `Services/Plotting/DwgSplit/DwgSplitXrefHandler.cs` | 372 | 搬入（拆图骨架换 GM 版） | 与 LA 的 DwgSplitService 单体结构冲突，需一并替换 |
| `Services/Plotting/DwgSplit/RectClip.cs` | 170 | 搬入（拆图骨架换 GM 版） | 与 LA 的 DwgSplitService 单体结构冲突，需一并替换 |
| `Services/Plotting/DwgSplit/SplitThumbnailCollector.cs` | 405 | 搬入（拆图骨架换 GM 版） | 与 LA 的 DwgSplitService 单体结构冲突，需一并替换 |
| `Services/Plotting/DwgSplit/SplitThumbnailWriter.cs` | 130 | 搬入（拆图骨架换 GM 版） | 与 LA 的 DwgSplitService 单体结构冲突，需一并替换 |
| `Services/Plotting/FontSubstitutionService.cs` | 363 | 搬入（字体替换子系统） | 依赖 AppSettings 字体映射字段 + 打印管道注入点 |
| `Services/Plotting/OutputPathTokenRules.cs` | 300 | 搬入（打印管道） | 依赖 PdfDocumentService/PlotterService 的钩子 |
| `Services/Plotting/PdfDwfComposite.cs` | 60 | **保留 GM 版，作为唯一实现** | LA 侧 DualFormatOutput/DxfExportService 归档不启用 |
| `Services/Plotting/PdfDxfComposite.cs` | 250 | **保留 GM 版，作为唯一实现** | LA 侧 DualFormatOutput/DxfExportService 归档不启用 |
| `Services/Plotting/PlotOptionLoader.cs` | 62 | 搬入（打印管道） | 依赖 PdfDocumentService/PlotterService 的钩子 |
| `Services/Plotting/PlotQualityFileUpdater.cs` | 180 | 搬入（打印管道） | 依赖 PdfDocumentService/PlotterService 的钩子 |
| `Services/Plotting/PlotQualityResult.cs` | 15 | 搬入（打印管道） | 依赖 PdfDocumentService/PlotterService 的钩子 |
| `Services/Plotting/PlotTimingSession.cs` | 325 | 搬入（出图计时子系统） | 依赖 SettingsForm 新增计时页 + PdfDocumentService 埋点 |
| `Services/Plotting/PlotTwistPolicy.cs` | 88 | 搬入（打印管道） | 依赖 PdfDocumentService/PlotterService 的钩子 |
| `Services/Plotting/PlotterService.ViewRestore.cs` | 189 | 搬入（打印管道） | 依赖 PdfDocumentService/PlotterService 的钩子 |
| `Services/Plotting/StyleChoiceRules.cs` | 84 | 搬入（打印管道） | 依赖 PdfDocumentService/PlotterService 的钩子 |
| `Services/Scanning/AttributeNameFieldPicker.cs` | 716 | 搬入（扫描子系统） | 依赖 TitleBlockScanner/RectangleFrameScanner 的扩展点 |
| `Services/Scanning/CadEntGet.cs` | 196 | 搬入（扫描子系统） | 依赖 TitleBlockScanner/RectangleFrameScanner 的扩展点 |
| `Services/Scanning/FieldSegmentJoiner.cs` | 246 | 搬入（扫描子系统） | 依赖 TitleBlockScanner/RectangleFrameScanner 的扩展点 |
| `Services/Scanning/FrameBlockNameFilterRules.cs` | 201 | 搬入（扫描子系统） | 依赖 TitleBlockScanner/RectangleFrameScanner 的扩展点 |
| `Services/Scanning/PaperSizeLockParser.cs` | 262 | 搬入（扫描子系统） | 依赖 TitleBlockScanner/RectangleFrameScanner 的扩展点 |
| `Services/Scanning/PaperSizeLockResolver.cs` | 181 | 搬入（扫描子系统） | 依赖 TitleBlockScanner/RectangleFrameScanner 的扩展点 |
| `Services/Scanning/ScanMemoryBudget.cs` | 120 | 搬入（扫描子系统） | 依赖 TitleBlockScanner/RectangleFrameScanner 的扩展点 |
| `Services/Scanning/ScanSession.cs` | 163 | 搬入（扫描子系统） | 依赖 TitleBlockScanner/RectangleFrameScanner 的扩展点 |
| `Services/Scanning/SinglePlotFrameTextCollector.cs` | 1077 | 搬入（扫描子系统） | 依赖 TitleBlockScanner/RectangleFrameScanner 的扩展点 |
| `Services/Scanning/SinglePlotRecognitionService.cs` | 522 | 搬入（扫描子系统） | 依赖 TitleBlockScanner/RectangleFrameScanner 的扩展点 |
| `Services/Scanning/TarchComTextWriter.cs` | 164 | 搬入（扫描子系统） | 依赖 TitleBlockScanner/RectangleFrameScanner 的扩展点 |
| `Services/Scanning/ThreePointShapeCollector.cs` | 652 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Services/Scanning/ThreePointSpaceScope.cs` | 85 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Services/Scanning/TitleBlockFieldSync.cs` | 179 | 随字段识别子系统整体搬 | 依赖 TitleBlockScanner 与字段对话框 |
| `Services/Scanning/TitleBlockNameHeuristics.cs` | 55 | 搬入（扫描子系统） | 依赖 TitleBlockScanner/RectangleFrameScanner 的扩展点 |
| `Update/UpdateApplier.cs` | 386 | 搬入 | 需在 AppSettings 增加更新源/通道字段；安装器需带 UpdateManifest.json |
| `Update/UpdateChecker.cs` | 547 | 搬入 | 需在 AppSettings 增加更新源/通道字段；安装器需带 UpdateManifest.json |
| `Update/UpdateDownloader.cs` | 357 | 搬入 | 需在 AppSettings 增加更新源/通道字段；安装器需带 UpdateManifest.json |
| `Update/UpdateManifest.cs` | 151 | 搬入 | 需在 AppSettings 增加更新源/通道字段；安装器需带 UpdateManifest.json |
| `Update/UpdateSignature.cs` | 121 | 搬入 | 需在 AppSettings 增加更新源/通道字段；安装器需带 UpdateManifest.json |
| `Update/UpdateSource.cs` | 171 | 搬入 | 需在 AppSettings 增加更新源/通道字段；安装器需带 UpdateManifest.json |
| `Utilities/FileNamePatternWhitespace.cs` | 53 | 搬入 | 工具类，独立度高 |
| `Utilities/FileNameTemplateJoiner.cs` | 231 | 搬入 | 工具类，独立度高 |
| `Utilities/GenericFileNameDialog.cs` | 203 | 搬入 | 工具类，独立度高 |
| `Utilities/GenericFileNameFieldSet.cs` | 859 | 搬入 | 工具类，独立度高 |
| `Utilities/JobFilter.cs` | 141 | 搬入（作业过滤子系统） | 依赖 ListView 过滤接入点：两个批打窗体清单 |
| `Utilities/JobFilterValueCache.cs` | 75 | 搬入（作业过滤子系统） | 依赖 ListView 过滤接入点：两个批打窗体清单 |
| `Utilities/MediaCatalogDiskCache.cs` | 316 | 搬入 | 工具类，独立度高 |
| `Utilities/NameFieldComposer.cs` | 120 | 搬入 | 工具类，独立度高 |
| `Utilities/NameFieldRowDisplay.cs` | 89 | 搬入 | 工具类，独立度高 |
| `Utilities/PlotNameDisambiguator.cs` | 306 | 搬入 | 工具类，独立度高 |
| `Utilities/PlotTimingLog.cs` | 48 | 搬入（出图计时子系统） | 依赖 SettingsForm 新增计时页 + PdfDocumentService 埋点 |
| `Utilities/PluginVersion.cs` | 84 | 搬入 | 工具类，独立度高 |
| `Utilities/PmpTextFile.cs` | 185 | 搬入 | 工具类，独立度高 |
| `Utilities/PrintElapsedSummary.cs` | 23 | 搬入（出图计时子系统） | 依赖 SettingsForm 新增计时页 + PdfDocumentService 埋点 |
| `Utilities/SinglePlotFileNameResolver.cs` | 175 | 搬入 | 工具类，独立度高 |
| `Utilities/SourceFileProbe.cs` | 86 | 搬入 | 工具类，独立度高 |
| `Utilities/StyleComboSearch.cs` | 181 | 搬入 | 工具类，独立度高 |
| `Utilities/ThreePointLibraryRows.cs` | 94 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Utilities/TitleBlockSeriesMatcher.cs` | 218 | 搬入 | 工具类，独立度高 |
| `Utilities/TopmostMessageBox.cs` | 97 | 搬入 | 工具类，独立度高 |
| `Views/BatchGridMenu.cs` | 211 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |
| `Views/ClassicControls.xaml` | 64 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |
| `Views/DarkTheme.xaml` | 540 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |
| `Views/DirectoryTemplateManageDialog.cs` | 345 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |
| `Views/ExtendFieldBoxDialog.cs` | 487 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |
| `Views/FileNameFieldEditor.xaml` | 142 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |
| `Views/FileNameFieldEditor.xaml.cs` | 882 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |
| `Views/FileNameFieldForm.xaml` | 96 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |
| `Views/FileNameFieldForm.xaml.cs` | 252 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |
| `Views/JobFilterEditor.xaml` | 52 | 搬入（作业过滤子系统） | 依赖 ListView 过滤接入点：两个批打窗体清单 |
| `Views/JobFilterEditor.xaml.cs` | 299 | 搬入（作业过滤子系统） | 依赖 ListView 过滤接入点：两个批打窗体清单 |
| `Views/JobFilterForm.xaml` | 55 | 搬入（作业过滤子系统） | 依赖 ListView 过滤接入点：两个批打窗体清单 |
| `Views/JobFilterForm.xaml.cs` | 44 | 搬入（作业过滤子系统） | 依赖 ListView 过滤接入点：两个批打窗体清单 |
| `Views/PlotTimingDialog.xaml` | 154 | 搬入（出图计时子系统） | 依赖 SettingsForm 新增计时页 + PdfDocumentService 埋点 |
| `Views/PlotTimingDialog.xaml.cs` | 382 | 搬入（出图计时子系统） | 依赖 SettingsForm 新增计时页 + PdfDocumentService 埋点 |
| `Views/StyleOptionConverter.cs` | 22 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |
| `Views/ThreePointExtrasEditor.cs` | 135 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Views/ThreePointLibraryConfigManagerForm.xaml` | 85 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Views/ThreePointLibraryConfigManagerForm.xaml.cs` | 706 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Views/ThreePointSettingsEntry.cs` | 153 | 随三点图签子系统整体搬 | 强耦合扫描器/清单/设置，禁止切碎搬 |
| `Views/TitleBlockConfigManagerForm.xaml` | 85 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |
| `Views/TitleBlockConfigManagerForm.xaml.cs` | 760 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |
| `Views/UiThemeExtras.cs` | 128 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |
| `Views/UiThemeManager.cs` | 573 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |
| `Views/WinFormsUiTheme.cs` | 153 | 搬入（独立窗体/主题） | 需拉入对应 XAML 资源引用；DarkTheme 类需改 Xaml 合并字典 |

## 7. 仅 LA 有的 14 个（反向移植候选）

| 文件 | LA 行 | 动作 | 说明 |
|---|---|---|---|
| `Models/PlotOutputFormats.cs` | 77 | **归档（不启用）** | GM 的双格式用 PdfDwfComposite/PdfDxfComposite 自行判断格式名；若要统一格式常量可留着 |
| `Services/Plotting/DualFormatOutput.cs` | 129 | 归档 | GM 已有两遍式实现（含进度 2N、多进程互斥），不要并存 |
| `Services/Plotting/DwgSplit/DwgSplitBatchPathGuard.cs` | 282 | **移植到 GM（核心）** | 拆图覆盖防护，GM 拆图骨架里没有等价物 |
| `Services/Plotting/DxfExportService.cs` | 303 | 有条件移植 | 仅当需要「每图框一份 DXF」时保留；GM 默认是「每源图纸一份整图 DXF」 |
| `Services/Plotting/PdfMergePlanner.cs` | 138 | **移植到 GM（核心）** | 这是 LA 唯一没有的合并粒度能力；需适配 GM 的 PdfDocumentService.PlanMerges |
| `Services/Plotting/StampContentOrientation.cs` | 39 | 移植 | 签章内容旋转判定，GM 侧签章未覆盖该场景 |
| `Services/Plotting/StampSkipNotices.cs` | 70 | 移植 | 签章跳过原因汇总，体验补齐 |
| `Services/Scanning/TitleBlockCornerModeGrouper.cs` | 247 | 核对后决定 | GM 侧角点模式分组逻辑在扫描器内 |
| `Utilities/BlockNameRules.cs` | 45 | 核对后决定 | GM 有 FrameBlockNameFilterRules 等价实现，二者取一 |
| `Utilities/Info1PathHelper.cs` | 246 | **移植到 GM（核心）** | 信息1 分组/命名占位符，GM 只有 Info1 字段没有分组命名 |
| `Utilities/PluginLog.cs` | 23 | 丢弃，改用 GM 的 GmLog | 避免两套日志文件 |
| `Utilities/PreviewImageLoader.cs` | 49 | 丢弃，改用 GM 的 Infrastructure/PreviewImageLoader.cs | GM 已统一到 Infrastructure |
| `Views/TitleBlockModeDialog.xaml` | 43 | 核对后决定 | GM 有 TitleBlockConfigManagerForm，可能覆盖同一需求 |
| `Views/TitleBlockModeDialog.xaml.cs` | 64 | 核对后决定 | 同上 |

## 8. 三处必须先定方向的冲突

1. **双格式输出两套实现**：GM 的 `PdfDwfComposite` / `PdfDxfComposite`（两遍结构、进度按 2N、多进程互斥）vs LA 的 `DualFormatOutput` / `DxfExportService`。建议以 GM 为唯一实现。
2. **DXF 语义**：GM = 一份源图纸一份整图 DXF；LA = 每个图框拆一份 DXF。这是产品决策，不是代码问题。
3. **拆图模块结构**：GM 拆成 7 个协作类，LA 是单体 + `DwgSplitBatchPathGuard`。建议 GM 骨架 + 移植 PathGuard。

## 9. 工程层（纯加法，不冲突）

| 项 | GM | LA |
|---|---|---|
| 解决方案 | `GM.BatchPlot.sln` | `LA.BatchPlot.sln` |
| 平台工程 | 多 `AcadBatchPlot2012` | 多 `BatchPlotter2024` |
| 安装器 | 多 `installer_acad2012` | 多 `bin-zwcad2024` |
| 编译组织 | `Compile Include="..\Common\**\*.cs"` 内联单 DLL | 同 |
| 平台引用 | 集中 `Common/CadUsings.cs` | 每文件 `#if` 内联 |

## 10. 风险点

- **usings 组织方式**是最大噪声源：不先合 `CadUsings.cs`，126 个差异文件里有 40 多个看起来「完全不一样」其实逻辑一致。
- **`AppSettingsStore` 是单点瓶颈**：两边字段都改过，且都带旧配置兜底；合并时要做字段并集 + 双份兜底，不能覆盖。
- **两个批打窗体是差异汇聚点**（`BatchPlotForm.xaml.cs` GM 5001 行 / LA 3208 行；`RectangleBatchPlotForm.xaml.cs` 6147 / 3605），任何功能迁移都会在这里落一次，必须最后动。
- **双格式并存会双出图**：若两套实现都留在编译里，`PDF+DXF` 会被两个入口命中，务必在阶段 ⑤ 之前删掉 LA 那套的调用点。

## 11. 验收建议

| 阶段 | 验收方式 |
|---|---|
| ① | 四平台 Release 编译 0 错误（本次已验证过 LA 侧；GM 侧同样四工程） |
| ② | 拆图/扫描/打印各跑一张真实图纸，输出与合并前后逐字节对比 |
| ③ | 三点图签、字段识别各跑一遍已有用例（GM 的 `docs/` 里有实测记录） |
| ④ | 设置页所有开关保存/重开一次，配置文件 diff 无丢失 |
| ⑤ | PDF+DWF、PDF+DXF、三种合并粒度各出一批，命名与目录结构与预期一致 |
