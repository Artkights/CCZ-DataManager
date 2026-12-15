using System.Drawing;

namespace TerrainMapManager.App;

/// <summary>滚轮以鼠标为锚点的缩放/平移坐标变换。
/// screen = world*zoom + pan；world = (screen-pan)/zoom。</summary>
public sealed class ZoomPanController
{
    public const float MinZoom = 0.10f;
    public const float MaxZoom = 16f;

    public float Zoom { get; private set; } = 1f;
    public float PanX { get; private set; }
    public float PanY { get; private set; }

    public PointF Origin => new(PanX, PanY);

    public PointF ScreenToWorld(PointF screen)
        => new((screen.X - PanX) / Zoom, (screen.Y - PanY) / Zoom);

    public PointF WorldToScreen(PointF world)
        => new(world.X * Zoom + PanX, world.Y * Zoom + PanY);

    /// <summary>屏幕点 → 地形格坐标（越界返回 null）。</summary>
    public Point? ScreenToCell(PointF screen, int gridWidth, int gridHeight, int cellPixels)
    {
        var world = ScreenToWorld(screen);
        var x = (int)Math.Floor(world.X / cellPixels);
        var y = (int)Math.Floor(world.Y / cellPixels);
        if (x < 0 || y < 0 || x >= gridWidth || y >= gridHeight) return null;
        return new Point(x, y);
    }

    public void ZoomAt(PointF mouse, float factor)
    {
        var world = ScreenToWorld(mouse);
        var next = Math.Clamp(Zoom * factor, MinZoom, MaxZoom);
        if (Math.Abs(next - Zoom) < 0.0001f) return;
        Zoom = next;
        PanX = mouse.X - world.X * Zoom;
        PanY = mouse.Y - world.Y * Zoom;
    }

    public void PanBy(float dx, float dy)
    {
        PanX += dx;
        PanY += dy;
    }

    /// <summary>按视口与地形像素尺寸适配（居中）。</summary>
    public void Fit(Size viewport, int worldWidth, int worldHeight)
    {
        if (worldWidth <= 0 || worldHeight <= 0 || viewport.Width <= 0 || viewport.Height <= 0) return;
        var z = Math.Min((viewport.Width - 24f) / worldWidth, (viewport.Height - 24f) / worldHeight);
        Zoom = Math.Clamp(z, MinZoom, MaxZoom);
        PanX = (viewport.Width - worldWidth * Zoom) / 2f;
        PanY = (viewport.Height - worldHeight * Zoom) / 2f;
    }
}
