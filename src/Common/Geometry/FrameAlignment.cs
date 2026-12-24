using System;

namespace ZwcadBatchPlot;

internal static class FrameAlignment
{
    // 四个点必须分别落在四个不同的包围盒角上，允许远离原点时的浮点误差。
    internal static bool Matches(double[] xs, double[] ys, double minX, double minY, double maxX, double maxY)
    {
        var tolerance = Math.Max(1e-8, Math.Min(maxX - minX, maxY - minY) * 1e-8);
        if (xs.Length != 4 || ys.Length != 4 || maxX - minX <= tolerance || maxY - minY <= tolerance)
            return false;

        var mask = 0;
        for (var i = 0; i < 4; i++)
        {
            var x = Math.Abs(xs[i] - minX) <= tolerance ? 0 : Math.Abs(xs[i] - maxX) <= tolerance ? 1 : -1;
            var y = Math.Abs(ys[i] - minY) <= tolerance ? 0 : Math.Abs(ys[i] - maxY) <= tolerance ? 2 : -1;
            if (x < 0 || y < 0) return false;
            mask |= 1 << (x + y);
        }
        return mask == 15;
    }
}
