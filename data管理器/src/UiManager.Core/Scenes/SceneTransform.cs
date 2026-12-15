using System.Drawing;

namespace UiManager.Core.Scenes;

/// <summary>二维仿射（旋转/翻转/平移），只依赖数学，不依赖 GDI。</summary>
public readonly record struct Affine(double M11, double M12, double M21, double M22, double DX, double DY)
{
    public static readonly Affine Identity = new(1, 0, 0, 1, 0, 0);

    public static Affine Translate(double dx, double dy) => new(1, 0, 0, 1, dx, dy);

    public static Affine RotationAbout(PointF center, double degrees)
    {
        double rad = degrees * Math.PI / 180.0;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);
        // 平移到中心 → 旋转 → 平移回去
        return new Affine(cos, sin, -sin, cos,
            center.X - cos * center.X + sin * center.Y,
            center.Y - sin * center.X - cos * center.Y);
    }

    public static Affine FlipAbout(PointF center, bool flipX, bool flipY)
    {
        double sx = flipX ? -1 : 1;
        double sy = flipY ? -1 : 1;
        if (sx == 1 && sy == 1) return Identity;
        return new Affine(sx, 0, 0, sy,
            center.X - sx * center.X,
            center.Y - sy * center.Y);
    }

    /// <summary>先应用自身，再应用 outer。</summary>
    public Affine Then(Affine outer) => new(
        M11 * outer.M11 + M12 * outer.M21,
        M11 * outer.M12 + M12 * outer.M22,
        M21 * outer.M11 + M22 * outer.M21,
        M21 * outer.M12 + M22 * outer.M22,
        DX * outer.M11 + DY * outer.M21 + outer.DX,
        DX * outer.M12 + DY * outer.M22 + outer.DY);

    public PointF Apply(PointF p) => new(
        (float)(M11 * p.X + M21 * p.Y + DX),
        (float)(M12 * p.X + M22 * p.Y + DY));

    public Affine Invert()
    {
        double det = M11 * M22 - M12 * M21;
        if (Math.Abs(det) < 1e-9) return Identity;
        double i11 = M22 / det, i12 = -M12 / det, i21 = -M21 / det, i22 = M11 / det;
        return new Affine(i11, i12, i21, i22,
            -(i11 * DX + i21 * DY),
            -(i12 * DX + i22 * DY));
    }

    public double RotationDegrees => Math.Atan2(M21, M11) * 180.0 / Math.PI;
}

public static class SceneGeometry
{
    public static Affine NodeMatrix(Rectangle bounds, UiNode node)
    {
        var center = new PointF(bounds.X + bounds.Width / 2f, bounds.Y + bounds.Height / 2f);
        var matrix = Affine.Identity;
        if (node.FlipX || node.FlipY) matrix = Affine.FlipAbout(center, node.FlipX, node.FlipY);
        if (Math.Abs(node.RotationDeg) > 0.001) matrix = matrix.Then(Affine.RotationAbout(center, node.RotationDeg));
        return matrix;
    }

    public static Rectangle Aabb(Rectangle bounds, Affine matrix)
    {
        var points = new[]
        {
            matrix.Apply(new PointF(bounds.Left, bounds.Top)),
            matrix.Apply(new PointF(bounds.Right, bounds.Top)),
            matrix.Apply(new PointF(bounds.Right, bounds.Bottom)),
            matrix.Apply(new PointF(bounds.Left, bounds.Bottom))
        };
        float minX = points.Min(p => p.X), minY = points.Min(p => p.Y);
        float maxX = points.Max(p => p.X), maxY = points.Max(p => p.Y);
        return Rectangle.FromLTRB(
            (int)Math.Floor(minX), (int)Math.Floor(minY),
            (int)Math.Ceiling(maxX), (int)Math.Ceiling(maxY));
    }

    public static Size AabbSize(Size size, double degrees)
    {
        double rad = degrees * Math.PI / 180.0;
        double c = Math.Abs(Math.Cos(rad)), s = Math.Abs(Math.Sin(rad));
        return new Size(
            (int)Math.Round(size.Width * c + size.Height * s),
            (int)Math.Round(size.Width * s + size.Height * c));
    }

    /// <summary>旋转/翻转后以"局部矩形"拖拽手柄：把屏幕位移逆变换回局部空间。</summary>
    public static Rectangle ResizeLocal(Rectangle bounds, Affine matrix, PointF screenDelta)
    {
        var inverse = matrix.Invert();
        var a = inverse.Apply(new PointF(0, 0));
        var b = inverse.Apply(screenDelta);
        return new Rectangle(bounds.X, bounds.Y,
            Math.Max(2, bounds.Width + (int)Math.Round(b.X - a.X)),
            Math.Max(2, bounds.Height + (int)Math.Round(b.Y - a.Y)));
    }
}
