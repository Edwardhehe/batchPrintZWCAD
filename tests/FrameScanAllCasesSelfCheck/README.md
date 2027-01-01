# 综合图框扫描自检

本目录用 AutoCAD .NET Database API 生成一张覆盖扫描全部分支的原生 DWG，并在同一次 `accoreconsole` 运行中调用真实插件扫描器做断言。

云端 Linux 环境没有 AutoCAD，因此 DWG 必须在用户的 Windows 电脑上生成。电脑上线后，在仓库根目录执行：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\run-frame-scan-all-cases.ps1
```

脚本会：

1. 编译 `AcadBatchPlot.dll` 与本测试 DLL
2. 启动 AutoCAD 2024（或本机已安装的其他 2015~2024）`accoreconsole.exe`
3. `NETLOAD` 插件和测试 DLL
4. 执行 `LA_TEST_FRAME_SCAN_ALL`：生成样图、保存 DWG、扫描并写 PASS/FAIL
5. 把综合 DWG 留在 `tests/FrameScanAllCasesSelfCheck/out/`，可直接用 CAD 打开核对

只生成、不扫描时，可在已打开的空白图中 `NETLOAD` 测试 DLL 后执行 `LA_GENERATE_ALL_SCAN_CASES`。

输出文件：

- `out/all_scan_cases.dwg`：综合样图（世界坐标系）
- `out/all_scan_cases_ucs.dwg`：同一几何，模型空间 UCS 旋转 30°，供侧载扫描
- `out/frame_scan_all_cases.log`：逐场景 PASS/FAIL 与汇总

无 CAD 的纯逻辑自检（Linux / Windows 均可）：

```bash
dotnet run --project tests/FrameScanLogicSelfCheck/FrameScanLogicSelfCheck.csproj -c Release
dotnet run --project tests/DwgModelSplitSelfCheck/DwgModelSplitSelfCheck.csproj -c Release
```

## 综合 DWG 场景清单

图面上每组场景旁都有 `FS_LABEL` 文字，写明期望识别或排除。

### 通用型矩形框 `RectangleFrameScanner`

- 标准闭合 Polyline：A4、A3、A2、A1、A0，比例 1:1
- 加长图幅 A1+1/4
- 比例 1:50 的 A4、1:100 的 A3
- 四条独立 Line 拼合 A4；端点间隙 0.05；附近冗余线段
- 旋转 90°、旋转 30°；X 镜像、Y 镜像
- 外 A3 套内 A4（只保留外框）；两张 A4 相邻紧贴
- 过小矩形、细长矩形、非闭合多段线（应排除）
- 关闭图层、冻结图层、实体不可见（应排除）
- Defpoints 空框（应排除）；Defpoints 边界加可打印内容（应识别）
- 右下角格子取字：标准、旋转 90°、X 镜像、文字压边线、文字大部分落入格子
- 顶层块属性取图号、图名、信息1、信息2

### 图框块 `TitleBlockScanner`

- 标准图框块：块内属性 + 块内文字 + 空间文字
- 绑定名 `XrefA$0$TK_A3`
- 嵌套图框块 `SHEET_WRAP` → `TK_A3`
- 缩放 2 倍、旋转 90°、X 镜像
- 空块定义容错，不得中断其余图框
- Layout1 / Layout2 图纸空间图框，以及 Layout1 上的图框块

真正的动态块可见性状态、以及磁盘上的外部参照附着，需要在 CAD 里手工做动态参数或附着 DWG，本生成器分别用缩放/旋转/镜像参照和绑定名格式覆盖扫描匹配路径。

### UCS 与多文件侧载

- 模型空间 UCS 旋转 30°
- 与 UCS 平行的 A3、与 UCS 不平行的轴对齐 A3、镜像 A3
- 当前文档 `ScanScope` 与侧载 `new Database(false, true)` + `ReadDwgFile` + `ScanDatabase` 两条路径
- 核对平行图框的 UCS 范围标记、斜图框不套 UCS 外接框、两条路径角点一致

### 三点图签 `ThreePointTitleScanner`

- 标准、旋转 90°、镜像图签
- 框内大量“干扰”文字
- 远处重复锚点标签（间距故意不对）
- 用扫描留下的 WCS 范围做匹配

### 排序

- 2 行 3 列网格 A–F
- 八种自动位置排序（`SpatialSorter` / 批打位置排序）

交互式 `FrameOrderPicker` 点选依赖 CAD 输入，不在 accoreconsole 里自动跑。

## 测试时写入的临时配置

自检会临时改写 `%AppData%\AcadBatchPlot\TitleBlockLibrary.json` 与 `Settings.json`，结束后从 `.framescan.bak` 恢复。请先关掉正在使用这些文件的 CAD 插件窗口。
