using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using TerrainMapManager.Models;

namespace TerrainMapManager.Core;

/// <summary>地形层位图的唯一坐标来源：格索引 → 位图像素矩形 = (x*48, y*48, 48, 48)。
/// Create 用于整幅生成，FillCells 用于画笔/撤销的增量重绘。</summary>
public static class TerrainLayerSurface
{
    public const int CellPixels = HexTerrainPainter.CellPixels; // 48

    /// <summary>整幅生成地形色块层（30 色画笔预建，避免逐格分配）。</summary>
    public static Bitmap Create(byte[] cells, int gridWidth, int gridHeight)
    {
        if (gridWidth <= 0 || gridHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(gridWidth), "地形尺寸必须大于零。");
        if (cells.Length < checked(gridWidth * gridHeight))
            throw new ArgumentException("地形格数据不足。", nameof(cells));

        var bitmap = new Bitmap(gridWidth * CellPixels, gridHeight * CellPixels, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Color.Black);
        g.SmoothingMode = SmoothingMode.None;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        var brushes = BuildBrushTable();
        try
        {
            for (var y = 0; y < gridHeight; y++)
            {
                for (var x = 0; x < gridWidth; x++)
                {
                    var id = cells[y * gridWidth + x];
                    g.FillRectangle(BrushFor(brushes, id), x * CellPixels, y * CellPixels, CellPixels, CellPixels);
                }
            }
        }
        finally
        {
            foreach (var b in brushes) b.Dispose();
        }

        return bitmap;
    }

    /// <summary>按格索引增量重绘；颜色取自 cells 当前值。越界索引静默跳过。</summary>
    public static void FillCells(Bitmap layer, int gridWidth, IReadOnlyList<int> indexes, byte[] cells)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (gridWidth <= 0 || indexes.Count == 0) return;
        if (layer.Width % CellPixels != 0 || layer.Height % CellPixels != 0) return;
        var gridHeight = layer.Height / CellPixels;
        var total = gridWidth * gridHeight;

        using var g = Graphics.FromImage(layer);
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        var brushes = BuildBrushTable();
        try
        {
            foreach (var index in indexes)
            {
                if ((uint)index >= (uint)cells.Length || (uint)index >= (uint)total) continue;
                var x = index % gridWidth;
                var y = index / gridWidth;
                g.FillRectangle(BrushFor(brushes, cells[index]),
                    x * CellPixels, y * CellPixels, CellPixels, CellPixels);
            }
        }
        finally
        {
            foreach (var b in brushes) b.Dispose();
        }
    }

    private static SolidBrush[] BuildBrushTable()
    {
        var brushes = new SolidBrush[TerrainPalette.All.Count];
        for (var i = 0; i < brushes.Length; i++)
            brushes[i] = new SolidBrush(TerrainPalette.All[i].Color);
        return brushes;
    }

    private static SolidBrush BrushFor(SolidBrush[] brushes, byte id)
        => id < brushes.Length ? brushes[id] : brushes[0];
}
