using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Colors;

/// <summary>
/// 用 AutoCAD Database API 生成覆盖扫描全部分支的综合 DWG。
/// 每个场景带文字标注，便于在 CAD 里打开核对。
/// </summary>
internal static class AllScanCasesGenerator
{
    public const string TitleBlockName = "TK_A3";
    public const string NestedOuterName = "SHEET_WRAP";
    public const string BindBlockName = "XrefA$0$TK_A3";
    public const string EmptyBlockName = "TK_EMPTY";
    public const string Layout1Name = "FS_LAY1";
    public const string Layout2Name = "FS_LAY2";
    public const double UcsAngleDegrees = 30;

    /// <summary>A 系列横向图幅（宽 x 高，毫米，1:1）。</summary>
    public static readonly (string Name, double Width, double Height)[] Papers =
    {
        ("A4", 297, 210),
        ("A3", 420, 297),
        ("A2", 594, 420),
        ("A1", 841, 594),
        ("A0", 1189, 841)
    };

    /// <summary>
    /// 在当前数据库中重建全部场景。调用方负责保存 DWG。
    /// </summary>
    public static ScanCaseCatalog Build(Database db)
    {
        var catalog = new ScanCaseCatalog();
        using var tr = db.TransactionManager.StartTransaction();
        EnsureLayer(tr, db, "FS_FRAME", 7, plottable: true);
        EnsureLayer(tr, db, "FS_LABEL", 3, plottable: true);
        EnsureLayer(tr, db, "FS_CONTENT", 1, plottable: true);
        EnsureLayer(tr, db, "FS_OFF", 8, plottable: true, off: true);
        EnsureLayer(tr, db, "FS_FROZEN", 8, plottable: true, frozen: true);
        EnsureLayer(tr, db, "Defpoints", 8, plottable: false);

        var model = OpenModel(tr, db);
        CreateTitleBlocks(tr, db);

        BuildStandardPapers(tr, db, model, catalog);
        BuildFourLineFrames(tr, db, model, catalog);
        BuildRotatedAndMirrored(tr, db, model, catalog);
        BuildNestedAdjacentNoise(tr, db, model, catalog);
        BuildLayerVisibility(tr, db, model, catalog);
        BuildCornerTextAndAttributes(tr, db, model, catalog);
        BuildTitleBlockInserts(tr, db, model, catalog);
        BuildUcsFrames(tr, db, model, catalog);
        BuildThreePointFrames(tr, db, model, catalog);
        BuildSortGrid(tr, db, model, catalog);
        BuildPaperLayouts(tr, db, catalog);

        tr.Commit();
        return catalog;
    }

    /// <summary>构造绕 Z 旋转的 UCS 矩阵。</summary>
    public static Matrix3d CreateRotatedUcs(double degrees)
    {
        var rad = degrees * Math.PI / 180.0;
        return Matrix3d.AlignCoordinateSystem(
            Point3d.Origin, Vector3d.XAxis, Vector3d.YAxis, Vector3d.ZAxis,
            Point3d.Origin,
            new Vector3d(Math.Cos(rad), Math.Sin(rad), 0),
            new Vector3d(-Math.Sin(rad), Math.Cos(rad), 0),
            Vector3d.ZAxis);
    }

    private static void BuildStandardPapers(Transaction tr, Database db, BlockTableRecord model, ScanCaseCatalog catalog)
    {
        var x = 0.0;
        foreach (var paper in Papers)
        {
            AddClosedFrame(tr, db, model, x, 0, paper.Width, paper.Height, 0, "FS_FRAME");
            AddContent(tr, db, model, x + paper.Width * 0.5, paper.Height * 0.5);
            AddLabel(tr, db, model, x, paper.Height + 8, paper.Name + " 1:1 期望识别");
            catalog.Add(Hit("P-" + paper.Name, "标准闭合 PL " + paper.Name, "通用矩形",
                x + paper.Width * 0.5, paper.Height * 0.5, paper.Name, "1:1"));
            x += paper.Width + 80;
        }

        AddClosedFrame(tr, db, model, 0, 1200, 841 * 1.25, 594, 0, "FS_FRAME");
        AddContent(tr, db, model, 841 * 1.25 * 0.5, 1200 + 297);
        AddLabel(tr, db, model, 0, 1200 + 594 + 8, "A1+1/4 加长 期望识别");
        catalog.Add(Hit("P-A1L", "加长图幅 A1+1/4", "通用矩形", 841 * 1.25 * 0.5, 1200 + 297, "A1", ""));

        AddClosedFrame(tr, db, model, 1300, 1200, 297 * 50, 210 * 50, 0, "FS_FRAME");
        AddContent(tr, db, model, 1300 + 297 * 25, 1200 + 210 * 25);
        AddLabel(tr, db, model, 1300, 1200 + 210 * 50 + 20, "A4 1:50 期望识别");
        catalog.Add(Hit("P-A4-50", "A4 比例 1:50", "通用矩形", 1300 + 297 * 25, 1200 + 210 * 25, "A4", "1:50"));

        AddClosedFrame(tr, db, model, 17000, 1200, 420 * 100, 297 * 100, 0, "FS_FRAME");
        AddContent(tr, db, model, 17000 + 21000, 1200 + 14850);
        AddLabel(tr, db, model, 17000, 1200 + 29700 + 40, "A3 1:100 期望识别");
        catalog.Add(Hit("P-A3-100", "A3 比例 1:100", "通用矩形", 17000 + 21000, 1200 + 14850, "A3", "1:100"));
    }

    private static void BuildFourLineFrames(Transaction tr, Database db, BlockTableRecord model, ScanCaseCatalog catalog)
    {
        const double y = 42000;
        AddFourLines(tr, db, model, 0, y, 297, 210, 0);
        AddContent(tr, db, model, 148.5, y + 105);
        AddLabel(tr, db, model, 0, y + 218, "四线拼合 A4 期望识别");
        catalog.Add(Hit("F-A4", "四条独立 Line 拼合 A4", "四线拼合", 148.5, y + 105, "A4", "1:1"));

        // 端点留 0.05 间隙，小于 A4 边长 0.1%（约 0.3）。
        AddFourLines(tr, db, model, 400, y, 297, 210, 0.05);
        AddContent(tr, db, model, 400 + 148.5, y + 105);
        AddLabel(tr, db, model, 400, y + 218, "四线端点间隙 0.05 期望识别");
        catalog.Add(Hit("F-GAP", "四线端点微小容差", "四线拼合", 400 + 148.5, y + 105, "A4", "1:1"));

        AddFourLines(tr, db, model, 800, y, 297, 210, 0);
        AddLine(tr, db, model, 820, y + 20, 900, y + 20, "FS_FRAME");
        AddLine(tr, db, model, 780, y - 10, 780, y + 40, "FS_FRAME");
        AddContent(tr, db, model, 800 + 148.5, y + 105);
        AddLabel(tr, db, model, 800, y + 218, "四线+冗余干扰线 期望仍识别");
        catalog.Add(Hit("F-NOISE", "四线矩形加冗余线段", "四线拼合", 800 + 148.5, y + 105, "A4", "1:1"));
    }

    private static void BuildRotatedAndMirrored(Transaction tr, Database db, BlockTableRecord model, ScanCaseCatalog catalog)
    {
        const double y = 43000;
        AddClosedFrame(tr, db, model, 0, y, 297, 210, 90, "FS_FRAME");
        AddContent(tr, db, model, -105, y + 148.5);
        AddLabel(tr, db, model, -220, y + 310, "旋转 90 度 A4 期望识别");
        catalog.Add(Hit("R-90", "旋转 90 度图框", "旋转镜像", -105, y + 148.5, "A4", "1:1"));

        AddClosedFrame(tr, db, model, 200, y, 297, 210, 30, "FS_FRAME");
        var c30 = RotatePoint(200 + 148.5, y + 105, 200, y, 30);
        AddContent(tr, db, model, c30.X, c30.Y);
        AddLabel(tr, db, model, 200, y + 280, "旋转 30 度 A4 期望识别");
        catalog.Add(Hit("R-30", "旋转 30 度图框", "旋转镜像", c30.X, c30.Y, "A4", "1:1"));

        AddClosedFrameMirrored(tr, db, model, 700, y, 297, 210, mirrorX: true);
        AddContent(tr, db, model, 700 - 148.5, y + 105);
        AddLabel(tr, db, model, 400, y + 230, "X 镜像 A4 期望识别");
        catalog.Add(Hit("R-MX", "X 负比例镜像图框", "旋转镜像", 700 - 148.5, y + 105, "A4", "1:1"));

        AddClosedFrameMirrored(tr, db, model, 900, y, 297, 210, mirrorX: false);
        AddContent(tr, db, model, 900 + 148.5, y - 105);
        AddLabel(tr, db, model, 900, y + 20, "Y 镜像 A4 期望识别");
        catalog.Add(Hit("R-MY", "Y 负比例镜像图框", "旋转镜像", 900 + 148.5, y - 105, "A4", "1:1"));
    }

    private static void BuildNestedAdjacentNoise(Transaction tr, Database db, BlockTableRecord model, ScanCaseCatalog catalog)
    {
        const double y = 43600;
        AddClosedFrame(tr, db, model, 0, y, 420, 297, 0, "FS_FRAME");
        AddClosedFrame(tr, db, model, 40, y + 30, 297, 210, 0, "FS_FRAME");
        AddContent(tr, db, model, 80, y + 50);
        AddLabel(tr, db, model, 0, y + 310, "外 A3 套内 A4 期望只保留外框");
        catalog.Add(Hit("N-OUT", "嵌套外框应保留", "嵌套相邻干扰", 210, y + 148.5, "A3", "1:1"));
        catalog.Add(Miss("N-IN", "嵌套内框应被去掉", "嵌套相邻干扰", 40 + 148.5, y + 30 + 105));

        AddClosedFrame(tr, db, model, 500, y, 297, 210, 0, "FS_FRAME");
        AddClosedFrame(tr, db, model, 797, y, 297, 210, 0, "FS_FRAME");
        AddContent(tr, db, model, 500 + 148.5, y + 105);
        AddContent(tr, db, model, 797 + 148.5, y + 105);
        AddLabel(tr, db, model, 500, y + 230, "相邻紧贴两张 A4 期望都识别");
        catalog.Add(Hit("N-ADJ1", "相邻紧贴左框", "嵌套相邻干扰", 500 + 148.5, y + 105, "A4", "1:1"));
        catalog.Add(Hit("N-ADJ2", "相邻紧贴右框", "嵌套相邻干扰", 797 + 148.5, y + 105, "A4", "1:1"));

        AddClosedFrame(tr, db, model, 1200, y, 20, 14, 0, "FS_FRAME");
        AddContent(tr, db, model, 1210, y + 7);
        AddLabel(tr, db, model, 1200, y + 24, "过小矩形 期望排除");
        catalog.Add(Miss("N-SMALL", "过小图形应排除", "嵌套相邻干扰", 1210, y + 7));

        AddClosedFrame(tr, db, model, 1260, y, 8, 297, 0, "FS_FRAME");
        AddContent(tr, db, model, 1264, y + 148);
        AddLabel(tr, db, model, 1260, y + 310, "细长矩形 期望排除");
        catalog.Add(Miss("N-THIN", "细长矩形应排除", "嵌套相邻干扰", 1264, y + 148));

        AddOpenPolyline(tr, db, model, 1320, y, 297, 210);
        AddContent(tr, db, model, 1320 + 148.5, y + 105);
        AddLabel(tr, db, model, 1320, y + 230, "非闭合 PL 期望排除");
        catalog.Add(Miss("N-OPEN", "非闭合多段线应排除", "嵌套相邻干扰", 1320 + 148.5, y + 105));
    }

    private static void BuildLayerVisibility(Transaction tr, Database db, BlockTableRecord model, ScanCaseCatalog catalog)
    {
        const double y = 44100;
        AddClosedFrame(tr, db, model, 0, y, 297, 210, 0, "FS_OFF");
        AddContent(tr, db, model, 148.5, y + 105);
        AddLabel(tr, db, model, 0, y + 230, "关闭图层图框 期望排除");
        catalog.Add(Miss("L-OFF", "关闭图层上的图框应排除", "图层可见性", 148.5, y + 105));

        AddClosedFrame(tr, db, model, 400, y, 297, 210, 0, "FS_FROZEN");
        AddContent(tr, db, model, 400 + 148.5, y + 105);
        AddLabel(tr, db, model, 400, y + 230, "冻结图层图框 期望排除");
        catalog.Add(Miss("L-FRZ", "冻结图层上的图框应排除", "图层可见性", 400 + 148.5, y + 105));

        var hidden = AddClosedFrame(tr, db, model, 800, y, 297, 210, 0, "FS_FRAME");
        hidden.Visible = false;
        AddContent(tr, db, model, 800 + 148.5, y + 105);
        AddLabel(tr, db, model, 800, y + 230, "不可见图框 期望排除");
        catalog.Add(Miss("L-HID", "不可见实体图框应排除", "图层可见性", 800 + 148.5, y + 105));

        AddClosedFrame(tr, db, model, 1200, y, 297, 210, 0, "Defpoints");
        AddLabel(tr, db, model, 1200, y + 230, "Defpoints 空框无内容 期望排除");
        catalog.Add(Miss("L-EMPTY", "不打印层空框应被空框过滤", "图层可见性", 1200 + 148.5, y + 105,
            "若失败，见静态审查：空框过滤把图框自身算作内容"));

        AddClosedFrame(tr, db, model, 1600, y, 297, 210, 0, "Defpoints");
        AddContent(tr, db, model, 1600 + 148.5, y + 105);
        AddLabel(tr, db, model, 1600, y + 230, "Defpoints 图框+可打印内容 期望识别");
        catalog.Add(Hit("L-DEF", "Defpoints 边界加可打印内容", "图层可见性", 1600 + 148.5, y + 105, "A4", "1:1"));
    }

    private static void BuildCornerTextAndAttributes(Transaction tr, Database db, BlockTableRecord model, ScanCaseCatalog catalog)
    {
        const double y = 44500;
        // 右下角格子：图名距右 20~90、距下 12~28；图号距右 20~70、距下 32~48。
        AddClosedFrame(tr, db, model, 0, y, 297, 210, 0, "FS_FRAME");
        AddContent(tr, db, model, 40, y + 40);
        AddText(tr, db, model, 150, y + 16, "标准图名", 3.5);
        AddText(tr, db, model, 240, y + 36, "TN-STD", 3.5);
        AddLabel(tr, db, model, 0, y + 230, "右下角标准取字 期望图名图号");
        catalog.Add(new ScanCase
        {
            Id = "C-STD",
            Title = "右下角标准格子取字",
            Group = "右下角取字",
            Expect = "hit",
            ProbeX = 80,
            ProbeY = y + 80,
            PaperHint = "A4",
            CadTitle = "标准图名",
            DrawingNumber = "TN-STD"
        });

        AddClosedFrame(tr, db, model, 400, y, 297, 210, 90, "FS_FRAME");
        AddContent(tr, db, model, 400 - 40, y + 40);
        // 旋转 90 度后，原右下角 (697, y) 变到 (400-0, y+297)=(400, y+297)? 
        // 我们绕左下角 (400,y) 旋转：点 (x,y) -> (400 - (py-y wait)
        // 使用与 AddClosedFrame 相同的旋转：绕矩形左下角。
        var title90 = RotatePoint(400 + 150, y + 16, 400, y, 90);
        var number90 = RotatePoint(400 + 240, y + 36, 400, y, 90);
        AddText(tr, db, model, title90.X, title90.Y, "旋转图名", 3.5, 90);
        AddText(tr, db, model, number90.X, number90.Y, "TN-R90", 3.5, 90);
        AddLabel(tr, db, model, 180, y + 320, "右下角旋转取字");
        catalog.Add(new ScanCase
        {
            Id = "C-R90",
            Title = "右下角旋转图框取字",
            Group = "右下角取字",
            Expect = "hit",
            ProbeX = 400 - 105,
            ProbeY = y + 148.5,
            PaperHint = "A4",
            CadTitle = "旋转图名",
            DrawingNumber = "TN-R90"
        });

        AddClosedFrameMirrored(tr, db, model, 900, y, 297, 210, mirrorX: true);
        AddContent(tr, db, model, 900 - 40, y + 40);
        AddText(tr, db, model, 900 - 297 + 150, y + 16, "镜像图名", 3.5);
        AddText(tr, db, model, 900 - 297 + 240, y + 36, "TN-MIR", 3.5);
        AddLabel(tr, db, model, 600, y + 230, "右下角镜像取字");
        catalog.Add(new ScanCase
        {
            Id = "C-MIR",
            Title = "右下角镜像图框取字",
            Group = "右下角取字",
            Expect = "hit",
            ProbeX = 900 - 148.5,
            ProbeY = y + 105,
            PaperHint = "A4",
            CadTitle = "镜像图名",
            DrawingNumber = "TN-MIR"
        });

        AddClosedFrame(tr, db, model, 1100, y, 297, 210, 0, "FS_FRAME");
        AddContent(tr, db, model, 1140, y + 40);
        // 压在格子上边线外侧，中心明显在格外。
        AddText(tr, db, model, 1100 + 150, y + 28 + 10, "压线图名", 3.5);
        AddLabel(tr, db, model, 1100, y + 230, "文字压边线 期望取不到图名");
        catalog.Add(new ScanCase
        {
            Id = "C-EDGE",
            Title = "文字压边线不应取到",
            Group = "右下角取字",
            Expect = "hit",
            ProbeX = 1140,
            ProbeY = y + 80,
            PaperHint = "A4",
            Note = "图名应为空"
        });

        AddClosedFrame(tr, db, model, 1500, y, 297, 210, 0, "FS_FRAME");
        AddContent(tr, db, model, 1540, y + 40);
        AddText(tr, db, model, 1500 + 150, y + 16, "重叠图名", 3.5);
        AddText(tr, db, model, 1500 + 240, y + 36, "TN-OVL", 3.5);
        AddLabel(tr, db, model, 1500, y + 230, "文字大部分落入格子 期望取到");
        catalog.Add(new ScanCase
        {
            Id = "C-OVL",
            Title = "文字重叠超过一半应取到",
            Group = "右下角取字",
            Expect = "hit",
            ProbeX = 1540,
            ProbeY = y + 80,
            PaperHint = "A4",
            CadTitle = "重叠图名",
            DrawingNumber = "TN-OVL"
        });

        var attrOriginX = 1900.0;
        AddClosedFrame(tr, db, model, attrOriginX, y, 420, 297, 0, "FS_FRAME");
        AddContent(tr, db, model, attrOriginX + 40, y + 40);
        InsertTitleBlock(tr, db, model, TitleBlockName, attrOriginX, y, 0, 1, 1,
            "属性图名", "TN-ATT", "信息甲", "信息乙");
        AddLabel(tr, db, model, attrOriginX, y + 310, "顶层块属性取图号图名信息");
        catalog.Add(new ScanCase
        {
            Id = "C-ATT",
            Title = "顶层块属性取图号图名信息1/2",
            Group = "右下角取字",
            Expect = "hit",
            ProbeX = attrOriginX + 80,
            ProbeY = y + 80,
            PaperHint = "A3",
            CadTitle = "属性图名",
            DrawingNumber = "TN-ATT",
            Info1 = "信息甲",
            Info2 = "信息乙"
        });
    }

    private static void BuildTitleBlockInserts(Transaction tr, Database db, BlockTableRecord model, ScanCaseCatalog catalog)
    {
        const double y = 45000;
        InsertTitleBlock(tr, db, model, TitleBlockName, 0, y, 0, 1, 1, "块内图名", "TB-STD", "I1", "I2",
            spaceTitle: "空间图名不应抢");
        AddLabel(tr, db, model, 0, y + 310, "标准图框块 期望识别");
        catalog.Add(Hit("T-STD", "标准图框块参照", "图框块", 210, y + 148.5, "A3", "", "TB-STD", "块内图名"));

        InsertTitleBlock(tr, db, model, BindBlockName, 500, y, 0, 1, 1, "绑定图名", "TB-BIND", "", "");
        AddLabel(tr, db, model, 500, y + 310, "绑定名 XrefA$0$TK_A3 期望识别");
        catalog.Add(Hit("T-BIND", "外部参照绑定名格式", "图框块", 500 + 210, y + 148.5, "A3", "", "TB-BIND", "绑定图名"));

        InsertNestedTitleBlock(tr, db, model, 1000, y);
        AddLabel(tr, db, model, 1000, y + 310, "嵌套图框块 期望识别");
        catalog.Add(Hit("T-NEST", "嵌套图框块", "图框块", 1000 + 210, y + 148.5, "A3", ""));

        InsertTitleBlock(tr, db, model, TitleBlockName, 1500, y, 0, 2, 2, "放大图名", "TB-SCL", "", "");
        AddLabel(tr, db, model, 1500, y + 610, "缩放 2 倍图框块 期望识别");
        catalog.Add(Hit("T-SCL", "缩放图框块", "图框块", 1500 + 420, y + 297, "", "", "TB-SCL", "放大图名"));

        InsertTitleBlock(tr, db, model, TitleBlockName, 2500, y, 90, 1, 1, "旋转块图名", "TB-ROT", "", "");
        AddLabel(tr, db, model, 2200, y + 440, "旋转 90 度图框块 期望识别");
        catalog.Add(Hit("T-ROT", "旋转图框块", "图框块", 2500 - 148.5, y + 210, "A3", "", "TB-ROT", "旋转块图名"));

        InsertTitleBlock(tr, db, model, TitleBlockName, 2800, y, 0, -1, 1, "镜像块图名", "TB-MIR", "", "");
        AddLabel(tr, db, model, 2360, y + 310, "镜像图框块 期望识别");
        catalog.Add(Hit("T-MIR", "镜像图框块", "图框块", 2800 - 210, y + 148.5, "A3", "", "TB-MIR", "镜像块图名"));

        InsertEmptyBlock(tr, db, model, 3200, y);
        AddLabel(tr, db, model, 3200, y + 40, "空块定义 期望跳过且不中断");
        catalog.Add(Miss("T-EMPTY", "空块定义应跳过", "图框块", 3210, y + 10));
    }

    private static void BuildUcsFrames(Transaction tr, Database db, BlockTableRecord model, ScanCaseCatalog catalog)
    {
        const double y = 46000;
        const double x0 = 0;
        // 与 30° UCS 平行的图框。
        AddClosedFrame(tr, db, model, x0, y, 420, 297, UcsAngleDegrees, "FS_FRAME");
        var aligned = RotatePoint(x0 + 210, y + 148.5, x0, y, UcsAngleDegrees);
        AddContent(tr, db, model, aligned.X, aligned.Y);
        AddLabel(tr, db, model, x0, y + 360, "UCS 平行 A3 期望识别");
        catalog.Add(Hit("U-ALN", "与旋转 UCS 平行的图框", "UCS侧载", aligned.X, aligned.Y, "A3", "1:1"));

        // 与 UCS 不平行：保持世界坐标轴对齐。
        AddClosedFrame(tr, db, model, 700, y, 420, 297, 0, "FS_FRAME");
        AddContent(tr, db, model, 700 + 210, y + 148.5);
        AddLabel(tr, db, model, 700, y + 310, "与 UCS 不平行的斜图框(相对 UCS) 期望仍识别");
        catalog.Add(Hit("U-SKW", "与 UCS 不平行的图框", "UCS侧载", 700 + 210, y + 148.5, "A3", "1:1"));

        AddClosedFrameMirrored(tr, db, model, 1300, y, 420, 297, mirrorX: true);
        AddContent(tr, db, model, 1300 - 210, y + 148.5);
        AddLabel(tr, db, model, 860, y + 310, "UCS 区镜像图框 期望识别");
        catalog.Add(Hit("U-MIR", "UCS 场景中的镜像图框", "UCS侧载", 1300 - 210, y + 148.5, "A3", "1:1"));
    }

    private static void BuildThreePointFrames(Transaction tr, Database db, BlockTableRecord model, ScanCaseCatalog catalog)
    {
        const double y = 46600;
        AddThreePointSheet(tr, db, model, 0, y, 0, false, "TP-STD", "三点标准图名");
        catalog.Add(Hit("3-STD", "标准三点图签", "三点图签", 210, y + 148.5, "A3", "", "TP-STD", "三点标准图名"));

        AddThreePointSheet(tr, db, model, 600, y, 90, false, "TP-ROT", "三点旋转图名");
        var crot = RotatePoint(600 + 210, y + 148.5, 600, y, 90);
        catalog.Add(Hit("3-ROT", "旋转三点图签", "三点图签", crot.X, crot.Y, "A3", "", "TP-ROT", "三点旋转图名"));

        AddThreePointSheet(tr, db, model, 1200, y, 0, true, "TP-MIR", "三点镜像图名");
        catalog.Add(Hit("3-MIR", "镜像三点图签", "三点图签", 1200 - 210, y + 148.5, "A3", "", "TP-MIR", "三点镜像图名"));

        // 重复标签干扰：远处再放一套相同锚点文字，间距故意不对。
        AddText(tr, db, model, 1800, y + 10, "规格", 2.5);
        AddText(tr, db, model, 1810, y + 20, "设计阶段", 2.5);
        AddText(tr, db, model, 1820, y + 30, "出图专用章", 2.5);
        AddLabel(tr, db, model, 1800, y + 50, "重复标签干扰 不应单独成图");
    }

    private static void BuildSortGrid(Transaction tr, Database db, BlockTableRecord model, ScanCaseCatalog catalog)
    {
        const double y = 47200;
        for (var i = 0; i < 6; i++)
        {
            var col = i % 3;
            var row = i / 3;
            var x = 2000 + col * 340;
            var yy = y + (1 - row) * 250;
            AddClosedFrame(tr, db, model, x, yy, 297, 210, 0, "FS_FRAME");
            AddContent(tr, db, model, x + 148.5, yy + 105);
            AddText(tr, db, model, x + 20, yy + 20, "SORT-" + (char)('A' + i), 8);
            catalog.Add(Hit("S-" + (char)('A' + i), "排序网格 " + (char)('A' + i), "排序",
                x + 148.5, yy + 105, "A4", "1:1"));
        }

        AddLabel(tr, db, model, 2000, y + 250 + 230, "排序网格 A B C / D E F");
    }

    private static void BuildPaperLayouts(Transaction tr, Database db, ScanCaseCatalog catalog)
    {
        EnsureLayout(db, Layout1Name);
        EnsureLayout(db, Layout2Name);
        AddLayoutFrame(tr, db, Layout1Name, 10, 10, catalog, "LAY1-A4", "L1-A4");
        AddLayoutFrame(tr, db, Layout2Name, 10, 10, catalog, "LAY2-A4", "L2-A4");
        InsertTitleBlockOnLayout(tr, db, Layout1Name, 320, 10);
        catalog.Add(new ScanCase
        {
            Id = "L1-TB",
            Title = "Layout1 图框块",
            Group = "图纸空间",
            Expect = "hit",
            ProbeX = 320 + 210,
            ProbeY = 10 + 148.5,
            PaperHint = "A3",
            DrawingNumber = "TB-LAY1",
            CadTitle = "布局图名",
            SpaceName = Layout1Name
        });
    }

    private static void AddLayoutFrame(
        Transaction tr, Database db, string layoutName, double x, double y, ScanCaseCatalog catalog, string label, string id)
    {
        var owner = OpenLayoutSpace(tr, db, layoutName);
        AddClosedFrame(tr, db, owner, x, y, 297, 210, 0, "FS_FRAME");
        AddContent(tr, db, owner, x + 148.5, y + 105);
        AddLabel(tr, db, owner, x, y + 220, layoutName + " " + label);
        catalog.Add(new ScanCase
        {
            Id = id,
            Title = layoutName + " 闭合图框",
            Group = "图纸空间",
            Expect = "hit",
            ProbeX = x + 148.5,
            ProbeY = y + 105,
            PaperHint = "A4",
            SpaceName = layoutName
        });
    }

    private static void CreateTitleBlocks(Transaction tr, Database db)
    {
        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForWrite);
        CreateTitleBlockDefinition(tr, table, TitleBlockName);
        CreateTitleBlockDefinition(tr, table, BindBlockName);
        CreateEmptyDefinition(tr, table, EmptyBlockName);
        CreateNestedWrapper(tr, table);
    }

    private static void CreateTitleBlockDefinition(Transaction tr, BlockTable table, string name)
    {
        if (table.Has(name))
        {
            return;
        }

        var block = new BlockTableRecord { Name = name, Origin = Point3d.Origin };
        table.Add(block);
        tr.AddNewlyCreatedDBObject(block, true);
        AppendClosedFrame(tr, block, 0, 0, 420, 297);
        AppendText(tr, block, 40, 40, "块内说明", 2.5);
        AppendAttribute(tr, block, "图名", 250, 16, "图名");
        AppendAttribute(tr, block, "图号", 330, 36, "图号");
        AppendAttribute(tr, block, "信息1", 250, 56, "信息1");
        AppendAttribute(tr, block, "信息2", 330, 56, "信息2");
    }

    private static void CreateEmptyDefinition(Transaction tr, BlockTable table, string name)
    {
        if (table.Has(name))
        {
            return;
        }

        var block = new BlockTableRecord { Name = name };
        table.Add(block);
        tr.AddNewlyCreatedDBObject(block, true);
    }

    private static void CreateNestedWrapper(Transaction tr, BlockTable table)
    {
        if (table.Has(NestedOuterName))
        {
            return;
        }

        var block = new BlockTableRecord { Name = NestedOuterName };
        table.Add(block);
        tr.AddNewlyCreatedDBObject(block, true);
        var inner = new BlockReference(Point3d.Origin, table[TitleBlockName]);
        block.AppendEntity(inner);
        tr.AddNewlyCreatedDBObject(inner, true);
    }

    private static void InsertTitleBlock(
        Transaction tr,
        Database db,
        BlockTableRecord owner,
        string blockName,
        double x,
        double y,
        double rotationDegrees,
        double scaleX,
        double scaleY,
        string title,
        string number,
        string info1,
        string info2,
        string? spaceTitle = null)
    {
        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var br = new BlockReference(new Point3d(x, y, 0), table[blockName])
        {
            Rotation = rotationDegrees * Math.PI / 180.0,
            ScaleFactors = new Scale3d(scaleX, scaleY, 1)
        };
        owner.AppendEntity(br);
        tr.AddNewlyCreatedDBObject(br, true);
        AttachAttributes(tr, db, br, title, number, info1, info2);
        if (!string.IsNullOrWhiteSpace(spaceTitle))
        {
            AddText(tr, db, owner, x + 40, y + 80, spaceTitle!, 2.5);
        }
    }

    private static void InsertNestedTitleBlock(Transaction tr, Database db, BlockTableRecord owner, double x, double y)
    {
        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var br = new BlockReference(new Point3d(x, y, 0), table[NestedOuterName]);
        owner.AppendEntity(br);
        tr.AddNewlyCreatedDBObject(br, true);
    }

    private static void InsertTitleBlockOnLayout(Transaction tr, Database db, string layoutName, double x, double y)
    {
        var owner = OpenLayoutSpace(tr, db, layoutName);
        InsertTitleBlock(tr, db, owner, TitleBlockName, x, y, 0, 1, 1, "布局图名", "TB-LAY1", "", "");
    }

    private static void InsertEmptyBlock(Transaction tr, Database db, BlockTableRecord owner, double x, double y)
    {
        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        var br = new BlockReference(new Point3d(x, y, 0), table[EmptyBlockName]);
        owner.AppendEntity(br);
        tr.AddNewlyCreatedDBObject(br, true);
    }

    private static void AttachAttributes(
        Transaction tr, Database db, BlockReference br, string title, string number, string info1, string info2)
    {
        var definition = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
        foreach (ObjectId id in definition)
        {
            if (tr.GetObject(id, OpenMode.ForRead) is not AttributeDefinition attDef || attDef.Constant)
            {
                continue;
            }

            var attRef = new AttributeReference();
            attRef.SetAttributeFromBlock(attDef, br.BlockTransform);
            attRef.TextString = attDef.Tag switch
            {
                "图名" => title,
                "图号" => number,
                "信息1" => info1,
                "信息2" => info2,
                _ => attDef.TextString
            };
            br.AttributeCollection.AppendAttribute(attRef);
            tr.AddNewlyCreatedDBObject(attRef, true);
        }
    }

    private static void AddThreePointSheet(
        Transaction tr,
        Database db,
        BlockTableRecord model,
        double x,
        double y,
        double rotationDegrees,
        bool mirror,
        string number,
        string title)
    {
        if (mirror)
        {
            AddClosedFrameMirrored(tr, db, model, x, y, 420, 297, mirrorX: true);
        }
        else
        {
            AddClosedFrame(tr, db, model, x, y, 420, 297, rotationDegrees, "FS_FRAME");
        }

        Point3d Map(double lx, double ly)
        {
            if (mirror)
            {
                return new Point3d(x - lx, y + ly, 0);
            }

            return RotatePoint(x + lx, y + ly, x, y, rotationDegrees);
        }

        void Put(double lx, double ly, string text)
        {
            var p = Map(lx, ly);
            AddText(tr, db, model, p.X, p.Y, text, 2.5, mirror ? 0 : rotationDegrees);
        }

        AddContent(tr, db, model, Map(40, 40).X, Map(40, 40).Y);
        Put(30, 20, "规格");
        Put(80, 40, "设计阶段");
        Put(30, 250, "出图专用章");
        Put(300, 24, number);
        Put(250, 80, title);
        Put(200, 24, "1:1");
        for (var i = 0; i < 40; i++)
        {
            Put(20 + i % 8 * 12, 120 + i / 8 * 8, "干扰");
        }

        AddLabel(tr, db, model, x, y + 310, "三点图签 " + number);
    }

    private static Polyline AddClosedFrame(
        Transaction tr,
        Database db,
        BlockTableRecord owner,
        double x,
        double y,
        double width,
        double height,
        double rotationDegrees,
        string layer)
    {
        var pl = new Polyline();
        var pts = new[]
        {
            new Point2d(x, y),
            new Point2d(x + width, y),
            new Point2d(x + width, y + height),
            new Point2d(x, y + height)
        };
        for (var i = 0; i < pts.Length; i++)
        {
            var p = rotationDegrees == 0 ? pts[i] : RotatePoint2d(pts[i], x, y, rotationDegrees);
            pl.AddVertexAt(i, p, 0, 0, 0);
        }

        pl.Closed = true;
        pl.Layer = layer;
        owner.AppendEntity(pl);
        tr.AddNewlyCreatedDBObject(pl, true);
        return pl;
    }

    private static void AddClosedFrameMirrored(
        Transaction tr, Database db, BlockTableRecord owner, double x, double y, double width, double height, bool mirrorX)
    {
        var pl = new Polyline();
        Point2d Map(double lx, double ly) => mirrorX ? new Point2d(x - lx, y + ly) : new Point2d(x + lx, y - ly);
        var pts = new[] { Map(0, 0), Map(width, 0), Map(width, height), Map(0, height) };
        for (var i = 0; i < pts.Length; i++)
        {
            pl.AddVertexAt(i, pts[i], 0, 0, 0);
        }

        pl.Closed = true;
        pl.Layer = "FS_FRAME";
        owner.AppendEntity(pl);
        tr.AddNewlyCreatedDBObject(pl, true);
    }

    private static void AddOpenPolyline(
        Transaction tr, Database db, BlockTableRecord owner, double x, double y, double width, double height)
    {
        var pl = new Polyline();
        pl.AddVertexAt(0, new Point2d(x, y), 0, 0, 0);
        pl.AddVertexAt(1, new Point2d(x + width, y), 0, 0, 0);
        pl.AddVertexAt(2, new Point2d(x + width, y + height), 0, 0, 0);
        pl.AddVertexAt(3, new Point2d(x, y + height), 0, 0, 0);
        pl.Closed = false;
        pl.Layer = "FS_FRAME";
        owner.AppendEntity(pl);
        tr.AddNewlyCreatedDBObject(pl, true);
    }

    private static void AddFourLines(
        Transaction tr, Database db, BlockTableRecord owner, double x, double y, double width, double height, double gap)
    {
        AddLine(tr, db, owner, x + gap, y, x + width - gap, y, "FS_FRAME");
        AddLine(tr, db, owner, x + width, y + gap, x + width, y + height - gap, "FS_FRAME");
        AddLine(tr, db, owner, x + width - gap, y + height, x + gap, y + height, "FS_FRAME");
        AddLine(tr, db, owner, x, y + height - gap, x, y + gap, "FS_FRAME");
    }

    private static void AddLine(
        Transaction tr, Database db, BlockTableRecord owner, double x1, double y1, double x2, double y2, string layer)
    {
        var line = new Line(new Point3d(x1, y1, 0), new Point3d(x2, y2, 0)) { Layer = layer };
        owner.AppendEntity(line);
        tr.AddNewlyCreatedDBObject(line, true);
    }

    private static void AddContent(Transaction tr, Database db, BlockTableRecord owner, double x, double y)
    {
        var circle = new Circle(new Point3d(x, y, 0), Vector3d.ZAxis, 6) { Layer = "FS_CONTENT" };
        owner.AppendEntity(circle);
        tr.AddNewlyCreatedDBObject(circle, true);
    }

    private static void AddLabel(Transaction tr, Database db, BlockTableRecord owner, double x, double y, string text)
    {
        AddText(tr, db, owner, x, y, text, 6, 0, "FS_LABEL");
    }

    private static void AddText(
        Transaction tr,
        Database db,
        BlockTableRecord owner,
        double x,
        double y,
        string text,
        double height,
        double rotationDegrees = 0,
        string layer = "FS_CONTENT")
    {
        var dbText = new DBText
        {
            TextString = text,
            Height = height,
            Position = new Point3d(x, y, 0),
            Rotation = rotationDegrees * Math.PI / 180.0,
            Layer = layer
        };
        owner.AppendEntity(dbText);
        tr.AddNewlyCreatedDBObject(dbText, true);
    }

    private static void AppendClosedFrame(Transaction tr, BlockTableRecord owner, double x, double y, double w, double h)
    {
        var pl = new Polyline();
        pl.AddVertexAt(0, new Point2d(x, y), 0, 0, 0);
        pl.AddVertexAt(1, new Point2d(x + w, y), 0, 0, 0);
        pl.AddVertexAt(2, new Point2d(x + w, y + h), 0, 0, 0);
        pl.AddVertexAt(3, new Point2d(x, y + h), 0, 0, 0);
        pl.Closed = true;
        owner.AppendEntity(pl);
        tr.AddNewlyCreatedDBObject(pl, true);
    }

    private static void AppendText(Transaction tr, BlockTableRecord owner, double x, double y, string text, double height)
    {
        var dbText = new DBText { TextString = text, Height = height, Position = new Point3d(x, y, 0) };
        owner.AppendEntity(dbText);
        tr.AddNewlyCreatedDBObject(dbText, true);
    }

    private static void AppendAttribute(Transaction tr, BlockTableRecord owner, string tag, double x, double y, string prompt)
    {
        var att = new AttributeDefinition
        {
            Tag = tag,
            Prompt = prompt,
            TextString = tag,
            Height = 2.5,
            Position = new Point3d(x, y, 0)
        };
        owner.AppendEntity(att);
        tr.AddNewlyCreatedDBObject(att, true);
    }

    private static void EnsureLayer(
        Transaction tr, Database db, string name, short color, bool plottable, bool off = false, bool frozen = false)
    {
        var table = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForWrite);
        LayerTableRecord layer;
        if (table.Has(name))
        {
            layer = (LayerTableRecord)tr.GetObject(table[name], OpenMode.ForWrite);
        }
        else
        {
            layer = new LayerTableRecord { Name = name };
            table.Add(layer);
            tr.AddNewlyCreatedDBObject(layer, true);
        }

        layer.Color = Color.FromColorIndex(ColorMethod.ByAci, color);
        layer.IsPlottable = plottable;
        layer.IsOff = off;
        if (frozen && !string.Equals(name, "0", StringComparison.OrdinalIgnoreCase))
        {
            layer.IsFrozen = true;
        }
    }

    private static void EnsureLayout(Database db, string name)
    {
        var exists = false;
        using (var tr = db.TransactionManager.StartTransaction())
        {
            var layouts = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
            exists = layouts.Contains(name);
            tr.Commit();
        }

        if (!exists)
        {
            LayoutManager.Current.CreateLayout(name);
        }
    }

    private static BlockTableRecord OpenModel(Transaction tr, Database db)
    {
        var table = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
        return (BlockTableRecord)tr.GetObject(table[BlockTableRecord.ModelSpace], OpenMode.ForWrite);
    }

    private static BlockTableRecord OpenLayoutSpace(Transaction tr, Database db, string layoutName)
    {
        var layouts = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
        var layout = (Layout)tr.GetObject(layouts.GetAt(layoutName), OpenMode.ForRead);
        return (BlockTableRecord)tr.GetObject(layout.BlockTableRecordId, OpenMode.ForWrite);
    }

    private static Point3d RotatePoint(double x, double y, double ox, double oy, double degrees)
    {
        var rad = degrees * Math.PI / 180.0;
        var dx = x - ox;
        var dy = y - oy;
        return new Point3d(
            ox + dx * Math.Cos(rad) - dy * Math.Sin(rad),
            oy + dx * Math.Sin(rad) + dy * Math.Cos(rad),
            0);
    }

    private static Point2d RotatePoint2d(Point2d p, double ox, double oy, double degrees)
    {
        var r = RotatePoint(p.X, p.Y, ox, oy, degrees);
        return new Point2d(r.X, r.Y);
    }

    private static ScanCase Hit(
        string id, string title, string group, double x, double y, string paper, string scale = "",
        string number = "", string cadTitle = "")
    {
        return new ScanCase
        {
            Id = id,
            Title = title,
            Group = group,
            Expect = "hit",
            ProbeX = x,
            ProbeY = y,
            PaperHint = paper,
            ScaleHint = scale,
            DrawingNumber = number,
            CadTitle = cadTitle
        };
    }

    private static ScanCase Miss(string id, string title, string group, double x, double y, string note = "")
    {
        return new ScanCase
        {
            Id = id,
            Title = title,
            Group = group,
            Expect = "miss",
            ProbeX = x,
            ProbeY = y,
            Note = note
        };
    }
}
