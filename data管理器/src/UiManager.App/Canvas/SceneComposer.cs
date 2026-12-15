using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using UiManager.Core.Dialogs;
using UiManager.Core.Hints;
using UiManager.Core.Scenes;

namespace UiManager.App.Canvas;

public sealed class SceneRenderOptions
{
    public bool ShowHints { get; set; } = true;
    public bool ShowScreenFrame { get; set; } = true;
    public bool ShowChrome { get; set; }
    public SceneNodeState State { get; set; } = SceneNodeState.Default;
    public UiHintDocument? Hints { get; set; }
}

public sealed record SceneRenderResult(Bitmap Bitmap, Rectangle ScreenFrame, Rectangle ContentBounds);

/// <summary>把场景合成为 960×720 的设备像素位图（无窗口，可命令行调用）。</summary>
public static class SceneComposer
{
    private static readonly Color CanvasBack = Color.FromArgb(28, 28, 30);

    public static SceneRenderResult Render(UiScene scene, DialogCatalog catalog, CanvasMetrics metrics,
        SceneImageCache cache, DialogBitmapCache? dialogCache = null, SceneRenderOptions? options = null)
    {
        options ??= new SceneRenderOptions();
        var nodes = SceneLayoutResolver.Resolve(scene, metrics, catalog, options.State);

        // 画布 = 页框尺寸：合成位图与画布严格同尺寸，越界内容一律裁切，避免 OnPaint 拉伸失真。
        var bitmap = new Bitmap(metrics.Width, metrics.Height);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        var frame = new Rectangle(0, 0, metrics.Width, metrics.Height);
        g.Clear(CanvasBack);
        Compose(g, scene, nodes, frame, metrics, catalog, cache, dialogCache, options);
        return new SceneRenderResult(bitmap, frame, new Rectangle(0, 0, metrics.Width, metrics.Height));
    }

    public static void Compose(Graphics g, UiScene scene, IReadOnlyList<LaidOutNode> nodes, Rectangle frame,
        CanvasMetrics metrics, DialogCatalog catalog, SceneImageCache cache, DialogBitmapCache? dialogCache,
        SceneRenderOptions options)
    {
        var state = g.Save();
        g.SetClip(frame);
        try
        {
            ComposeCore(g, scene, nodes, frame, metrics, catalog, cache, dialogCache, options);
        }
        finally
        {
            g.Restore(state);
        }
    }

    private static void ComposeCore(Graphics g, UiScene scene, IReadOnlyList<LaidOutNode> nodes, Rectangle frame,
        CanvasMetrics metrics, DialogCatalog catalog, SceneImageCache cache, DialogBitmapCache? dialogCache,
        SceneRenderOptions options)
    {
        // 页框场景用真实对话框客户区底色；无页框场景保留深色画布底。
        var background = string.IsNullOrEmpty(metrics.FrameNodeKey)
            ? CanvasBack
            : Color.FromArgb(212, 208, 200);
        using var frameBrush = new SolidBrush(background);
        g.FillRectangle(frameBrush, frame);
        var ordered = nodes.Where(n => n.Layer.Visible && n.Node.Visible).ToArray();

        if (options.ShowChrome) DrawChrome(g, frame, metrics);

        var renderedDialogs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (dialogCache != null)
        {
            foreach (var node in ordered.Where(n => n.Node.Kind is NodeKind.Dialog or NodeKind.ChildDialog))
            {
                if (node.Node.Source.DialogKey is not { } key) continue;
                var resource = catalog.Find(key);
                if (resource?.Template == null) continue;
                var image = dialogCache.GetClientImage(resource, node.Bounds.Size);
                if (image == null) continue;

                var state = g.Save();
                g.Transform = ToGdiMatrix(node.Matrix);
                DrawTitleBar(g, node, resource, metrics);
                g.DrawImage(image, node.Bounds);
                g.Restore(state);
                renderedDialogs.Add(node.Key);
            }
        }

        foreach (var node in ordered)
        {
            if (node.Node.Kind is NodeKind.Dialog or NodeKind.ChildDialog && renderedDialogs.Contains(node.Key)) continue;
            if (node.Node.ParentKey != null && renderedDialogs.Contains(node.Node.ParentKey)) continue;
            if (node.Node.Kind == NodeKind.Control) continue;   // 真实客户区图已包含控件
            DrawNode(g, node, metrics, cache, scene);
        }

        if (options.ShowHints && options.Hints != null) DrawHints(g, options.Hints, scene, metrics);

        if (options.ShowScreenFrame)
        {
            using var pen = new Pen(Color.FromArgb(120, 255, 255, 255)) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(pen, frame);
        }
    }

    /// <summary>补系统标题栏：用户截图是整窗，预览默认只画客户区，这里补一条参考带对齐。</summary>
    private static void DrawTitleBar(Graphics g, LaidOutNode node, DialogResource resource, CanvasMetrics metrics)
    {
        // 只有带 WS_CAPTION 的窗口才有系统标题栏；无边框对话框不能凭空补一条。
        if (resource.Template == null || !resource.Template.HasStyleFlag(0x00C00000)) return;
        int height = metrics.Device(24);   // 24 逻辑 px ≈ 36 设备 px（150% DPI）
        var bar = new Rectangle(node.Bounds.X, node.Bounds.Y - height, node.Bounds.Width, height);
        using var face = new SolidBrush(Color.FromArgb(240, 240, 240));
        using var pen = new Pen(Color.FromArgb(150, 150, 150));
        g.FillRectangle(face, bar);
        g.DrawRectangle(pen, bar);
        g.DrawLine(pen, bar.X, bar.Bottom - 1, bar.Right, bar.Bottom - 1);

        using var font = new Font("Microsoft YaHei UI", metrics.Device(11), GraphicsUnit.Pixel);
        string title = resource.Template?.TitleText ?? node.Key;
        TextRenderer.DrawText(g, title, font, new Rectangle(bar.X + 6, bar.Y, bar.Width - 40, bar.Height),
            Color.Black, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, "✕", font, new Rectangle(bar.Right - 28, bar.Y, 22, bar.Height),
            Color.Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    private static Matrix ToGdiMatrix(Affine affine) =>
        new((float)affine.M11, (float)affine.M12, (float)affine.M21, (float)affine.M22,
            (float)affine.DX, (float)affine.DY);

    private static void DrawNode(Graphics g, LaidOutNode laid, CanvasMetrics metrics, SceneImageCache cache, UiScene scene)
    {
        var node = laid.Node;
        var state = g.Save();
        g.Transform = ToGdiMatrix(laid.Matrix);

        switch (node.Kind)
        {
            case NodeKind.BackgroundImage:
            case NodeKind.Icon:
            case NodeKind.Placeholder:
                DrawImage(g, node, laid.Bounds, cache, laid.EffectiveSourceRect);
                break;

            case NodeKind.Dialog:
            case NodeKind.ChildDialog:
                drawDialogFallback(g, laid, node);
                break;

            case NodeKind.Region:
            case NodeKind.Anchor:
                DrawRegion(g, laid.Bounds, node);
                break;
        }

        g.Restore(state);

        if (node.Grid != null) DrawGrid(g, node, laid.Bounds, metrics, cache);

        if (node.Edit == Editability.ReferenceOnly && node.Kind is not (NodeKind.Region or NodeKind.Anchor))
        {
            using var dashed = new Pen(Color.FromArgb(150, 255, 90, 90)) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(dashed, laid.Aabb);
        }
    }

    private static void drawDialogFallback(Graphics g, LaidOutNode laid, UiNode node)
    {
        using var face = new SolidBrush(Color.FromArgb(212, 208, 200));
        using var border = new Pen(Color.FromArgb(70, 70, 70));
        g.FillRectangle(face, laid.Bounds);
        g.DrawRectangle(border, laid.Bounds);
        if (node.Coverage != RuntimeCoverage.None)
        {
            using var badge = new Font("Microsoft YaHei UI", 9f, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, "运行时重排", badge, new Point(laid.Bounds.X + 3, laid.Bounds.Y + 3),
                Color.FromArgb(160, 90, 0));
        }
    }

    private static void DrawImage(Graphics g, UiNode node, Rectangle bounds, SceneImageCache cache, SceneRect? effectiveSource)
    {
        if (node.Grid != null) return;

        Bitmap? image = null;
        if (node.Source.File != null && node.Source.Index != null)
            image = cache.Get(node.Source.File, node.Source.Index.Value);

        if (image == null)
        {
            using var pen = new Pen(Color.DimGray) { DashStyle = DashStyle.Dot };
            g.DrawRectangle(pen, bounds);
            TextRenderer.DrawText(g, $"{node.Source.File}#{node.Source.Index}",
                new Font("Microsoft YaHei UI", 9f, GraphicsUnit.Pixel), bounds,
                Color.SlateGray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        var crop = effectiveSource ?? node.SourceRect;
        var source = crop == null
            ? new Rectangle(0, 0, image.Width, image.Height)
            : new Rectangle(
                Math.Clamp(crop.Value.X, 0, Math.Max(0, image.Width - 1)),
                Math.Clamp(crop.Value.Y, 0, Math.Max(0, image.Height - 1)),
                Math.Max(1, Math.Min(crop.Value.Cx, image.Width)),
                Math.Max(1, Math.Min(crop.Value.Cy, image.Height)));

        var destination = node.Fit switch
        {
            FitMode.Native => new Rectangle(bounds.X, bounds.Y,
                Math.Min(bounds.Width, source.Width), Math.Min(bounds.Height, source.Height)),
            FitMode.Contain => FitInside(bounds, source.Size, false),
            FitMode.Cover => FitInside(bounds, source.Size, true),
            _ => bounds
        };

        bool sprite = node.Kind is NodeKind.Icon or NodeKind.Placeholder;
        g.InterpolationMode = destination.Size == source.Size || sprite
            ? InterpolationMode.NearestNeighbor
            : InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        double opacity = Math.Clamp(node.Opacity, 0, 1);
        if (opacity >= 0.999)
        {
            g.DrawImage(image, destination, source, GraphicsUnit.Pixel);
        }
        else
        {
            using var attributes = new ImageAttributes();
            attributes.SetColorMatrix(new ColorMatrix { Matrix33 = (float)opacity });
            var state = g.Save();
            g.DrawImage(image, destination, source.X, source.Y, source.Width, source.Height,
                GraphicsUnit.Pixel, attributes);
            g.Restore(state);
        }
    }

    private static Rectangle FitInside(Rectangle bounds, Size source, bool fill)
    {
        if (source.Width <= 0 || source.Height <= 0) return bounds;
        double ratio = Math.Min(bounds.Width / (double)source.Width, bounds.Height / (double)source.Height);
        if (fill) ratio = Math.Max(bounds.Width / (double)source.Width, bounds.Height / (double)source.Height);
        int w = Math.Max(1, (int)Math.Round(source.Width * ratio));
        int h = Math.Max(1, (int)Math.Round(source.Height * ratio));
        return new Rectangle(bounds.X + (bounds.Width - w) / 2, bounds.Y + (bounds.Height - h) / 2, w, h);
    }

    private static void DrawGrid(Graphics g, UiNode node, Rectangle bounds, CanvasMetrics metrics,
        SceneImageCache cache)
    {
        var grid = node.Grid!;
        var unit = metrics.Unit;
        bool device = string.Equals(grid.Space, "scene-device", StringComparison.OrdinalIgnoreCase);
        int cellW = device ? grid.CellW : unit.ToPxX(grid.CellW);
        int cellH = device ? grid.CellH : unit.ToPxY(grid.CellH);
        int gapX = device ? grid.GapX : unit.ToPxX(grid.GapX);
        int gapY = device ? grid.GapY : unit.ToPxY(grid.GapY);
        int ox = bounds.X + (device ? grid.OriginX : unit.ToPxX(grid.OriginX));
        int oy = bounds.Y + (device ? grid.OriginY : unit.ToPxY(grid.OriginY));

        using var pen = new Pen(Color.FromArgb(130, 90, 90, 100));
        using var cardPen = new Pen(Color.FromArgb(138, 138, 128));
        using var cardBrush = new SolidBrush(Color.FromArgb(210, 203, 182));
        using var font = new Font("Microsoft YaHei UI", 9f, GraphicsUnit.Pixel);

        bool peIcons = grid.IconFile.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                       || grid.IconFile.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        int baseId = peIcons ? 100 : 0;
        int iconSize = grid.IconSize > 0 ? grid.IconSize : 60;
        iconSize = Math.Max(16, Math.Min(iconSize, Math.Min(cellW, cellH) - 8));

        for (int row = 0; row < grid.Rows; row++)
        {
            for (int col = 0; col < grid.Cols; col++)
            {
                var cell = new Rectangle(ox + col * (cellW + gapX), oy + row * (cellH + gapY), cellW, cellH);
                int cellIndex = grid.IndexOf(col, row);
                g.FillRectangle(cardBrush, cell);
                g.DrawRectangle(cardPen, cell);

                Bitmap? icon = null;
                if (!string.IsNullOrWhiteSpace(grid.IconFile))
                {
                    if (peIcons)
                        icon = cache.Get(grid.IconFile, baseId + cellIndex * 2 + 1)
                               ?? cache.Get(grid.IconFile, baseId + cellIndex * 2);
                    else
                        icon = cache.Get(grid.IconFile, cellIndex * 2 + 2)
                               ?? cache.Get(grid.IconFile, cellIndex * 2 + 1);
                }

                var iconRect = new Rectangle(cell.X + 8, cell.Y + (cellH - iconSize) / 2, iconSize, iconSize);
                if (icon != null)
                {
                    var previous = g.InterpolationMode;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(icon, iconRect);
                    g.InterpolationMode = previous;
                }
                else
                {
                    g.DrawRectangle(pen, iconRect);
                }
                TextRenderer.DrawText(g, "No." + (cellIndex + 1).ToString(), font,
                    new Rectangle(cell.X + iconSize + 14, cell.Y + 8, cellW - iconSize - 20, 18),
                    Color.Black, TextFormatFlags.Left);
            }
        }
    }

    private static void DrawRegion(Graphics g, Rectangle bounds, UiNode node)
    {
        using var pen = new Pen(Color.FromArgb(230, 70, 70)) { DashStyle = DashStyle.Dash };
        g.DrawRectangle(pen, bounds);
    }

    private static void DrawChrome(Graphics g, Rectangle frame, CanvasMetrics metrics)
    {
        int menuH = metrics.Device(20);
        int toolbarH = metrics.Device(26);
        using var menu = new SolidBrush(Color.FromArgb(245, 245, 245));
        using var pen = new Pen(Color.Gray);
        g.FillRectangle(menu, new Rectangle(frame.X, frame.Y, frame.Width, menuH));
        g.DrawLine(pen, frame.X, frame.Y + menuH, frame.Right, frame.Y + menuH);

        using var font = new Font("Microsoft YaHei UI", metrics.Device(11), GraphicsUnit.Pixel);
        string[] labels = { "文件", "功能", "情报", "加速补丁", "简易攻略", "战斗统计" };
        int x = frame.X + metrics.Device(6);
        foreach (var label in labels)
        {
            TextRenderer.DrawText(g, label, font, new Point(x, frame.Y + metrics.Device(2)), Color.Black);
            x += TextRenderer.MeasureText(label, font).Width + metrics.Device(12);
        }

        g.FillRectangle(menu, new Rectangle(frame.X, frame.Y + menuH, frame.Width, toolbarH));
        g.DrawLine(pen, frame.X, frame.Y + menuH + toolbarH, frame.Right, frame.Y + menuH + toolbarH);
        TextRenderer.DrawText(g, "工具栏（RT_BITMAP 302 · 22×24×13，仅预览）", font,
            new Point(frame.X + metrics.Device(6), frame.Y + menuH + metrics.Device(4)), Color.DimGray);
    }

    private static void DrawHints(Graphics g, UiHintDocument hints, UiScene scene, CanvasMetrics metrics)
    {
        using var hitPen = new Pen(Color.FromArgb(230, 60, 60), 1.5f) { DashStyle = DashStyle.Dash };
        using var textPen = new Pen(Color.FromArgb(60, 120, 230), 1.5f) { DashStyle = DashStyle.Dot };
        using var font = new Font("Microsoft YaHei UI", metrics.Device(9), GraphicsUnit.Pixel);

        foreach (var hint in hints.Hints.Where(h => h.Scene == scene.Id))
        {
            var rect = hint.Rect.ToRectangle();
            if (rect.Width <= 0 || rect.Height <= 0) continue;
            var device = hint.Rect.Space.Equals("scene", StringComparison.OrdinalIgnoreCase)
                ? new Rectangle(metrics.Device(rect.X), metrics.Device(rect.Y),
                    metrics.Device(rect.Width), metrics.Device(rect.Height))
                : rect;
            g.DrawRectangle(hint.Kind == HintKind.Hit ? hitPen : textPen, device);
            TextRenderer.DrawText(g, hint.Label, font, new Point(device.X + 1, device.Y - font.Height - 1),
                hint.Kind == HintKind.Hit ? Color.FromArgb(255, 170, 170) : Color.FromArgb(170, 205, 255));
        }
    }

    public static Rectangle ComputeContentBounds(UiScene scene, IReadOnlyList<LaidOutNode> nodes, CanvasMetrics metrics)
    {
        int right = metrics.Width, bottom = metrics.Height;
        foreach (var node in nodes)
        {
            right = Math.Max(right, node.Aabb.Right);
            bottom = Math.Max(bottom, node.Aabb.Bottom);
        }
        return new Rectangle(0, 0, right, bottom);
    }
}
