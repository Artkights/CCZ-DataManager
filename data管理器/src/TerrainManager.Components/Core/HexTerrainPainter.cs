using System.Drawing;
using System.Drawing.Drawing2D;

namespace TerrainMapManager.Core;

/// <summary>地形层绘制入口：整幅生成委托 TerrainLayerSurface；网格叠加在此实现。</summary>
public static class HexTerrainPainter
{
    public const int CellPixels = 48;

    /// <summary>生成整幅地形色块图（Format32bppArgb，最近邻）。</summary>
    public static Bitmap RenderCells(byte[] cells, int width, int height)
        => TerrainLayerSurface.Create(cells, width, height);

    /// <summary>在画布上叠加 48px 网格线（半透明近黑 + 淡白）。</summary>
    public static void DrawGrid(Graphics g, int width, int height, float zoom, PointF origin)
    {
        var cell = CellPixels * zoom;
        using var darkPen = new Pen(Color.FromArgb(130, Color.Black), 1f / zoom);
        using var lightPen = new Pen(Color.FromArgb(55, Color.White), 1f / zoom);
        for (var x = 0; x <= width; x++)
        {
            var px = origin.X + x * cell;
            g.DrawLine(darkPen, px, origin.Y, px, origin.Y + height * cell);
            g.DrawLine(lightPen, px + 1f / zoom, origin.Y, px + 1f / zoom, origin.Y + height * cell);
        }
        for (var y = 0; y <= height; y++)
        {
            var py = origin.Y + y * cell;
            g.DrawLine(darkPen, origin.X, py, origin.X + width * cell, py);
            g.DrawLine(lightPen, origin.X, py + 1f / zoom, origin.X + width * cell, py + 1f / zoom);
        }
    }
}
