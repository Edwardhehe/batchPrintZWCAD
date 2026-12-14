using System.Linq;
using Autodesk.AutoCAD.ApplicationServices.Core;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using Autodesk.AutoCAD.Runtime;
using ZwcadBatchPlot;

// 在空白模型空间 NETLOAD 本测试 DLL，执行 LA_TEST_THREE_POINT。所有临时实体随事务回滚。
public static class ThreePointSelfCheck
{
    [CommandMethod("LA_TEST_THREE_POINT")]
    public static void Run()
    {
        var doc = Application.DocumentManager.MdiActiveDocument;
        var db = doc.Database;
        var failures = 0;
        void Check(bool ok, string name)
        {
            if (!ok) failures++;
            doc.Editor.WriteMessage("\n" + (ok ? "PASS " : "FAIL ") + name);
        }

        using var tx = db.TransactionManager.StartTransaction();
        var space = (BlockTableRecord)tx.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);
        void Add(Entity entity)
        {
            space.AppendEntity(entity);
            tx.AddNewlyCreatedDBObject(entity, true);
        }
        void Text(string value, double x, double y) =>
            Add(new DBText { TextString = value, Height = 2.5, Position = new Point3d(x, y, 0) });

        var definition = new ThreePointDefinition
        {
            Name = "Test",
            Anchors =
            {
                new ThreePointAnchor { Text = "规格", X = 510, Y = 10, Height = 2.5 },
                new ThreePointAnchor { Text = "设计阶段", X = 550, Y = 30, Height = 2.5 },
                new ThreePointAnchor { Text = "出图专用章", X = 510, Y = 320, Height = 2.5 }
            },
            Fields =
            {
                [ThreePointFieldKeys.DrawingNumber] = LocalRectangle.FromPoints(565, 12, 588, 20),
                [ThreePointFieldKeys.Title] = LocalRectangle.FromPoints(510, 85, 588, 105),
                [ThreePointFieldKeys.Scale] = LocalRectangle.FromPoints(530, 20, 549, 28)
            }
        };
        var frame = new Polyline();
        foreach (var p in new[] { new Point2d(0, 0), new Point2d(594, 0), new Point2d(594, 420), new Point2d(0, 420) })
            frame.AddVertexAt(frame.NumberOfVertices, p, 0, 0, 0);
        frame.Closed = true;
        Add(frame);
        for (int i = 0; i < 3942; i++) Text("note", 10 + i % 40 * 10, 5 + i / 40 * 4);
        Text("规格", 510, 10);
        Text("设计阶段", 550, 30);
        Text("出图专用章", 510, 320);
        Text("JG01", 570, 15);
        Text("结构设计总说明一", 530, 95);
        Text("1:100", 533, 23);

        var hits = ThreePointTitleScanner.Probe(doc, definition);
        Check(hits.Count == 1, "anchor after 3942 unrelated texts");
        Check(hits.Count == 1
            && hits[0].Values.TryGetValue(ThreePointFieldKeys.DrawingNumber, out var number) && number == "JG01"
            && hits[0].Values.TryGetValue(ThreePointFieldKeys.Title, out var title) && title == "结构设计总说明一"
            && hits[0].Values.TryGetValue(ThreePointFieldKeys.Scale, out var scale) && scale == "1:100",
            "field extraction");

        var frames = RectangleFrameScanner.ScanSelection(doc, new[] { frame.ObjectId });
        Check(frames.Count == 1 && frames[0].Job.ScanExtentsCaptured, "WCS captured by scanner");
        foreach (var result in frames)
        {
            var job = result.Job;
            job.MinX += 5000;
            job.MaxX += 5000;
            job.IsDcsWindow = true;
        }
        var matches = ThreePointTitleScanner.MatchFrames(doc, frames,
            new ThreePointLibrary { Items = { definition } }, out var skipped, out var diagnostics);
        Check(matches.Count == 1 && skipped == 0 && diagnostics.FallbackMatched == 0,
            "match using WCS despite shifted DCS");
        Check(frames.Count == 1 && frames[0].Job.MinX == 5000, "print window unchanged");
        if (frames.Count == 1)
        {
            var job = frames[0].Job;
            job.ScanExtentsCaptured = false;
            job.CornerPoints = new double[] { 0, 0, 594, 0, 594, 420, 0, 420 };
            var library = new ThreePointLibrary { Items = { definition } };
            Check(ThreePointTitleScanner.MatchFrames(doc, frames, library, out _).Count == 1,
                "legacy WCS corners");
            job.CornerPoints = null;
            var invalid = ThreePointTitleScanner.MatchFrames(doc, frames, library, out skipped, out diagnostics);
            Check(invalid.Count == 0 && skipped == 1 && diagnostics.MissingWorldBounds == 1,
                "missing WCS bounds reported");
        }

        // 在同一空间追加 16 张带块内文字的图签，图号按各框独立取值。
        using (var batch = db.TransactionManager.StartTransaction())
        {
            var table = (BlockTable)batch.GetObject(db.BlockTableId, OpenMode.ForWrite);
            var block = new BlockTableRecord { Name = "LA_TEST_" + System.Guid.NewGuid().ToString("N") };
            table.Add(block);
            batch.AddNewlyCreatedDBObject(block, true);
            void Append(BlockTableRecord owner, Entity entity)
            {
                owner.AppendEntity(entity);
                batch.AddNewlyCreatedDBObject(entity, true);
            }
            foreach (var anchor in definition.Anchors)
            {
                Append(block, new MText
                {
                    Location = new Point3d(anchor.X, anchor.Y, 0),
                    TextHeight = anchor.Height,
                    Contents = anchor.Text
                });
            }
            var model = (BlockTableRecord)batch.GetObject(db.CurrentSpaceId, OpenMode.ForWrite);
            var ids = new ObjectId[17];
            ids[0] = frame.ObjectId;
            for (int i = 1; i < ids.Length; i++)
            {
                var offset = new Vector3d(i * 700, 0, 0);
                var copy = (Polyline)frame.Clone();
                copy.TransformBy(Matrix3d.Displacement(offset));
                Append(model, copy);
                ids[i] = copy.ObjectId;
                Append(model, new BlockReference(Point3d.Origin + offset, block.ObjectId));
                Append(model, new DBText
                {
                    TextString = $"JG{i + 1:00}", Height = 2.5, Position = new Point3d(570, 15, 0) + offset
                });
            }
            Check(ThreePointTitleScanner.Probe(doc, definition).Count == 17, "17 titles with nested MText");
            var sheets = RectangleFrameScanner.ScanSelection(doc, ids);
            var jobs = ThreePointTitleScanner.MatchFrames(doc, sheets,
                new ThreePointLibrary { Items = { definition } }, out skipped);
            foreach (var match in jobs) ThreePointTitleScanner.Apply(match);
            Check(jobs.Count == 17 && skipped == 0 && sheets.OrderBy(s => s.Job.ScanMinX)
                .Select(s => s.Job.CadDrawingNumber).SequenceEqual(Enumerable.Range(1, 17).Select(i => $"JG{i:00}")),
                "17 distinct drawing numbers assigned to correct frames");
            batch.Abort();
        }

        definition.Anchors[2].Text = "missing";
        Check(ThreePointTitleScanner.Probe(doc, definition).Count == 0, "missing label rejected");
        definition.Anchors[2].Text = "出图专用章";
        definition.Anchors[2].Y = 40;
        Check(ThreePointTitleScanner.Probe(doc, definition).Count == 0, "wrong geometry rejected");
        definition.Anchors[2].Y = 320;

        // 让正确组合落在原有遍历上限之后，第二套图签旋转 90 度并放大两倍。
        for (int i = 0; i < 32; i++)
        {
            Text("设计阶段", 100000 + i * 10, 10);
            Text("出图专用章", 100000 + i * 10, 20);
        }
        Text("规格", -1000, -2000);
        Text("设计阶段", -1040, -1920);
        Text("出图专用章", -1620, -2000);
        Text("JG02", -1010, -1880);
        var repeated = ThreePointTitleScanner.Probe(doc, definition);
        Check(repeated.Count == 2 && repeated.Any(m =>
            m.Values.TryGetValue(ThreePointFieldKeys.DrawingNumber, out var n) && n == "JG02"),
            "repeated labels, rotated and scaled title");

        definition.Anchors[2].Text = "Mirror";
        Text("Mirror", 758, -176);
        Check(ThreePointTitleScanner.Probe(doc, definition).Count == 0, "mirror disabled");
        definition.AllowMirror = true;
        Check(ThreePointTitleScanner.Probe(doc, definition).Count == 1, "mirror enabled");

        definition.Anchors[2].Text = "Collinear";
        definition.Anchors[2].X = 590;
        definition.Anchors[2].Y = 50;
        Text("Collinear", 590, 50);
        Check(ThreePointTitleScanner.Probe(doc, definition).Count == 1, "collinear anchors");
        tx.Abort();
        doc.Editor.WriteMessage($"\nTHREE_POINT_FAILURES={failures}\n");
    }
}
