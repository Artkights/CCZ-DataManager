using System.Drawing;

namespace UiManager.Core.Scenes;

/// <summary>命中测试：粗筛用 AABB，细判用仿射逆变换；Alt 穿透取下一层。</summary>
public static class SceneHitTester
{
    public static LaidOutNode? Hit(IReadOnlyList<LaidOutNode> nodes, Point point, bool penetrate = false,
        string? skipKey = null)
    {
        var ordered = nodes
            .Where(n => n.Layer.Visible && n.Node.Visible)
            .OrderByDescending(n => n.Z)
            .ThenByDescending(n => n.Order)
            .ToArray();

        LaidOutNode? first = null;
        foreach (var node in ordered)
        {
            if (skipKey != null && string.Equals(node.Key, skipKey, StringComparison.OrdinalIgnoreCase)) continue;
            var box = node.Aabb;
            if (point.X < box.Left || point.X > box.Right || point.Y < box.Top || point.Y > box.Bottom) continue;

            var local = node.Matrix.Invert().Apply(new PointF(point.X, point.Y));
            if (node.Bounds.X <= local.X && local.X <= node.Bounds.Right
                && node.Bounds.Y <= local.Y && local.Y <= node.Bounds.Bottom)
            {
                first ??= node;
                if (penetrate) return node;
            }
        }
        return first;
    }

    public static IReadOnlyList<LaidOutNode> HitRect(IReadOnlyList<LaidOutNode> nodes, Rectangle area)
    {
        return nodes
            .Where(n => n.Layer.Visible && n.Node.Visible && n.Aabb.IntersectsWith(area))
            .OrderBy(n => n.Z)
            .ThenBy(n => n.Order)
            .ToArray();
    }

    /// <summary>8 个缩放手柄 + 1 个旋转手柄（屏幕像素）。</summary>
    public static IReadOnlyList<(HandleKind Kind, Rectangle Bounds)> Handles(Rectangle bounds, int size = 10)
    {
        int half = size / 2;
        var list = new List<(HandleKind, Rectangle)>
        {
            (HandleKind.TopLeft, new Rectangle(bounds.Left - half, bounds.Top - half, size, size)),
            (HandleKind.Top, new Rectangle(bounds.Left + bounds.Width / 2 - half, bounds.Top - half, size, size)),
            (HandleKind.TopRight, new Rectangle(bounds.Right - half, bounds.Top - half, size, size)),
            (HandleKind.Right, new Rectangle(bounds.Right - half, bounds.Top + bounds.Height / 2 - half, size, size)),
            (HandleKind.BottomRight, new Rectangle(bounds.Right - half, bounds.Bottom - half, size, size)),
            (HandleKind.Bottom, new Rectangle(bounds.Left + bounds.Width / 2 - half, bounds.Bottom - half, size, size)),
            (HandleKind.BottomLeft, new Rectangle(bounds.Left - half, bounds.Bottom - half, size, size)),
            (HandleKind.Left, new Rectangle(bounds.Left - half, bounds.Top + bounds.Height / 2 - half, size, size)),
            (HandleKind.Rotate, new Rectangle(bounds.Left + bounds.Width / 2 - half, bounds.Top - 20 - half, size, size))
        };
        return list;
    }
}

public enum HandleKind
{
    None, Move, TopLeft, Top, TopRight, Right, BottomRight, Bottom, BottomLeft, Left, Rotate
}
