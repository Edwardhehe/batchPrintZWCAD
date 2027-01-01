using System.Collections.Generic;

/// <summary>综合样图中的一个可断言场景。</summary>
internal sealed class ScanCase
{
    /// <summary>场景编号，同时写入图面标注。</summary>
    public string Id { get; set; } = "";

    /// <summary>给人看的场景说明。</summary>
    public string Title { get; set; } = "";

    /// <summary>场景分组，用于汇总输出。</summary>
    public string Group { get; set; } = "";

    /// <summary>期望：hit 必须扫到，miss 必须扫不到。</summary>
    public string Expect { get; set; } = "hit";

    /// <summary>用于定位图框的世界坐标探测点。</summary>
    public double ProbeX { get; set; }

    /// <summary>用于定位图框的世界坐标探测点。</summary>
    public double ProbeY { get; set; }

    /// <summary>期望纸张名包含的片段，空表示不检查。</summary>
    public string PaperHint { get; set; } = "";

    /// <summary>期望比例文字，空表示不检查。</summary>
    public string ScaleHint { get; set; } = "";

    /// <summary>期望图号，空表示不检查。</summary>
    public string DrawingNumber { get; set; } = "";

    /// <summary>期望图名，空表示不检查。</summary>
    public string CadTitle { get; set; } = "";

    /// <summary>期望信息1，空表示不检查。</summary>
    public string Info1 { get; set; } = "";

    /// <summary>期望信息2，空表示不检查。</summary>
    public string Info2 { get; set; } = "";

    /// <summary>空间名，默认模型空间。</summary>
    public string SpaceName { get; set; } = "Model";

    /// <summary>额外说明，失败时一并打印。</summary>
    public string Note { get; set; } = "";
}

/// <summary>一次综合样图生成后留下的探测目录。</summary>
internal sealed class ScanCaseCatalog
{
    public List<ScanCase> Cases { get; } = new List<ScanCase>();

    /// <summary>登记一个场景。</summary>
    public ScanCase Add(ScanCase item)
    {
        Cases.Add(item);
        return item;
    }
}
