using System;

namespace ZwcadBatchPlot;

/// <summary>
/// 模型拆图的纯数值约定：XClip 前后裁剪深度，以及打开后居中所需的视口尺寸。
/// 不引用 CAD 类型，便于在无宿主环境下自检。
/// </summary>
internal static class DwgModelSplitLayout
{
    /// <summary>
    /// 关闭前后裁剪面时使用的有限深度。ZWCAD/ODA 对 Infinity 不稳定，因此不用 IEEE 无穷大。
    /// ObjectARX 以 ±ACDB_INFINITE_XCLIP_DEPTH 表示“不裁 Z”；backClip 必须取负值。
    /// 前后裁剪写成同一个正数时，部分宿主会把可见体压成薄片，打开后整图空白，炸开块后才看见几何。
    /// </summary>
    internal const double InfiniteClipDepth = 1.0e+20;

    /// <summary>前裁剪距离，沿法向正方向。</summary>
    internal static double FrontClip => InfiniteClipDepth;

    /// <summary>后裁剪距离，沿法向负方向，必须为负。</summary>
    internal static double BackClip => -InfiniteClipDepth;

    /// <summary>
    /// 由裁剪多边形 XY 计算轴对齐包围盒。
    /// </summary>
    /// <param name="xs">角点 X。</param>
    /// <param name="ys">角点 Y。</param>
    /// <param name="minX">最小 X。</param>
    /// <param name="minY">最小 Y。</param>
    /// <param name="maxX">最大 X。</param>
    /// <param name="maxY">最大 Y。</param>
    /// <returns>点数足够且范围有效时为 true。</returns>
    internal static bool TryGetClipBounds(
        double[] xs,
        double[] ys,
        out double minX,
        out double minY,
        out double maxX,
        out double maxY)
    {
        minX = minY = maxX = maxY = 0;
        if (xs == null || ys == null || xs.Length < 2 || xs.Length != ys.Length)
        {
            return false;
        }

        minX = maxX = xs[0];
        minY = maxY = ys[0];
        for (var i = 1; i < xs.Length; i++)
        {
            minX = Math.Min(minX, xs[i]);
            minY = Math.Min(minY, ys[i]);
            maxX = Math.Max(maxX, xs[i]);
            maxY = Math.Max(maxY, ys[i]);
        }

        return maxX > minX && maxY > minY;
    }

    /// <summary>
    /// 按图框范围计算模型视口中心与宽高，四周留约 5% 边距，并按 16:9 扩展较短边。
    /// </summary>
    /// <param name="minX">图框最小 X。</param>
    /// <param name="minY">图框最小 Y。</param>
    /// <param name="maxX">图框最大 X。</param>
    /// <param name="maxY">图框最大 Y。</param>
    /// <returns>打开图纸时使用的视口参数。</returns>
    internal static ModelViewFit ComputeModelViewFit(double minX, double minY, double maxX, double maxY)
    {
        var width = Math.Max(maxX - minX, 1);
        var height = Math.Max(maxY - minY, 1);
        const double screenAspect = 16.0 / 9.0;
        return new ModelViewFit(
            (minX + maxX) / 2.0,
            (minY + maxY) / 2.0,
            Math.Max(width, height * screenAspect) * 1.05,
            Math.Max(height, width / screenAspect) * 1.05);
    }

    /// <summary>模型空间打开视图：中心与视口宽高。</summary>
    internal readonly struct ModelViewFit
    {
        /// <summary>
        /// 构造视口参数。
        /// </summary>
        /// <param name="centerX">视口中心 X。</param>
        /// <param name="centerY">视口中心 Y。</param>
        /// <param name="width">视口宽度。</param>
        /// <param name="height">视口高度。</param>
        public ModelViewFit(double centerX, double centerY, double width, double height)
        {
            CenterX = centerX;
            CenterY = centerY;
            Width = width;
            Height = height;
        }

        /// <summary>视口中心 X。</summary>
        public double CenterX { get; }

        /// <summary>视口中心 Y。</summary>
        public double CenterY { get; }

        /// <summary>视口宽度。</summary>
        public double Width { get; }

        /// <summary>视口高度。</summary>
        public double Height { get; }
    }
}
