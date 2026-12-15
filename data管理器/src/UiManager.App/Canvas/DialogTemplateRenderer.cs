using System.Drawing;
using System.Drawing.Drawing2D;
using UiManager.Core.Assets;
using UiManager.Core.Dialogs;

namespace UiManager.App.Canvas;

/// <summary>模板渲染所需的上下文：DLU 换算、资源目录（STATIC 位图/图标资源 ID）。</summary>
public sealed class DialogPaintAssets : IDisposable
{
    public required DialogBaseUnit Unit { get; init; }
    public EmbeddedAssetCatalog? Catalog { get; init; }

    private readonly Dictionary<int, Bitmap?> _bitmaps = new();
    private readonly Dictionary<int, Bitmap?> _icons = new();

    public Bitmap? ResolveBitmap(int id)
    {
        if (_bitmaps.TryGetValue(id, out var cached)) return cached;
        Bitmap? bitmap = null;
        if (Catalog != null)
        {
            foreach (var file in Catalog.Files)
            {
                var slot = Catalog.Find(file, 2, id);
                if (slot == null) continue;
                bitmap = PeBitmapDecoder.Decode(Catalog.ReadRaw(slot), slot.TypeId);
                if (bitmap != null) break;
            }
        }
        _bitmaps[id] = bitmap;
        return bitmap;
    }

    public Bitmap? ResolveIcon(int id)
    {
        if (_icons.TryGetValue(id, out var cached)) return cached;
        Bitmap? bitmap = null;
        if (Catalog != null)
        {
            foreach (var file in Catalog.Files)
            {
                var group = Catalog.Find(file, 14, id);
                if (group != null)
                {
                    int imageId = Catalog.ResolveImageId(group);
                    var child = Catalog.Find(file, 3, imageId);
                    if (child != null)
                        bitmap = PeBitmapDecoder.Decode(Catalog.ReadRaw(child), child.TypeId);
                }
                if (bitmap != null) break;
                var icon = Catalog.Find(file, 3, id);
                if (icon != null)
                    bitmap = PeBitmapDecoder.Decode(Catalog.ReadRaw(icon), icon.TypeId);
                if (bitmap != null) break;
            }
        }
        _icons[id] = bitmap;
        return bitmap;
    }

    public void Dispose()
    {
        foreach (var bitmap in _bitmaps.Values) bitmap?.Dispose();
        foreach (var bitmap in _icons.Values) bitmap?.Dispose();
        _bitmaps.Clear();
        _icons.Clear();
    }
}

/// <summary>
/// 纯软件对话框渲染器：按 DLL 模板的类名/样式/字体/文本逐控件绘制，
/// 不依赖 CreateDialog，因此能画出：
/// - owner-draw 控件（标注 OD，不再空白）；
/// - STATIC SS_BITMAP/SS_ICON 引用的 EXE 资源（341..344、RT_ICON 1 等）；
/// - 自定义窗口类（占位 + 类名）；
/// - 与模板字体（宋体 9pt/字重/斜体）一致的文本。
/// 这是「全量解析 + 正确预览」的默认路径，真实 CreateDialog 截图仅作对照。
/// </summary>
public static partial class DialogTemplateRenderer
{
    private static readonly Color Face = Color.FromArgb(212, 208, 200);
    private static readonly Color FaceLight = Color.FromArgb(255, 255, 255);
    private static readonly Color FaceShadow = Color.FromArgb(128, 128, 128);
    private static readonly Color DarkShadow = Color.FromArgb(64, 64, 64);
    private static readonly Color Window = Color.White;
    private static readonly Color TextColor = Color.Black;
    private static readonly Color DisabledText = Color.FromArgb(128, 128, 128);

    public static Bitmap Render(DialogTemplate template, DialogPaintAssets assets, bool includeOutOfBounds = true)
    {
        var unit = assets.Unit;
        int width = Math.Max(1, unit.ToPxX(template.Cx));
        int height = Math.Max(1, unit.ToPxY(template.Cy));
        var client = new Rectangle(0, 0, width, height);

        // 有些模板把运行时才移入的按钮放在客户区外（279 的“必杀”y=-26、“围攻”x=223）。
        // 全量预览用扩展画布把它们画出来，客户区用红虚线标出；场景合成仍只画客户区。
        var canvas = client;
        if (includeOutOfBounds && template.Items.Count > 0)
        {
            int minX = 0, minY = 0, maxX = client.Right, maxY = client.Bottom;
            foreach (var item in template.Items)
            {
                var rect = ItemRect(item, unit, Point.Empty);
                minX = Math.Min(minX, rect.Left);
                minY = Math.Min(minY, rect.Top);
                maxX = Math.Max(maxX, rect.Right);
                maxY = Math.Max(maxY, rect.Bottom);
            }
            if (minX < 0 || minY < 0 || maxX > client.Right || maxY > client.Bottom)
            {
                minX = Math.Max(-width * 4, minX - 8);
                minY = Math.Max(-height * 4, minY - 8);
                maxX = Math.Min(width * 8, maxX + 8);
                maxY = Math.Min(height * 4, maxY + 8);
                canvas = Rectangle.FromLTRB(minX, minY, maxX, maxY);
            }
        }

        var bitmap = new Bitmap(Math.Max(1, canvas.Width), Math.Max(1, canvas.Height));
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.None;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(Color.FromArgb(34, 34, 38));
        // 不能用 g.TranslateTransform：TextRenderer 是 GDI，不应用世界变换，
        // 会导致按钮底格偏移而文字留在原点（279 的“攻击/策略”跑到画布顶部）。
        // 统一在绘制前把 canvas 原点换算成偏移量。
        var offset = new Point(-canvas.X, -canvas.Y);
        Paint(g, template, assets, new Rectangle(0, 0, bitmap.Width, bitmap.Height), offset);
        if (canvas != client)
        {
            var clientInCanvas = new Rectangle(client.X + offset.X, client.Y + offset.Y,
                client.Width, client.Height);
            using var pen = new Pen(Color.FromArgb(220, 80, 80)) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(pen, clientInCanvas);
            using var font = new Font("Microsoft YaHei UI", 9f, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, $"{template.Items.Count} 控件 · 虚线=客户区 · 外侧为运行时移入控件", font,
                new Point(clientInCanvas.X + 4, 4), Color.FromArgb(255, 190, 190));
        }
        return bitmap;
    }

    public static void Paint(Graphics g, DialogTemplate template, DialogPaintAssets assets,
        Rectangle? clip = null, Point offset = default)
    {
        var unit = assets.Unit;
        int width = Math.Max(1, unit.ToPxX(template.Cx));
        int height = Math.Max(1, unit.ToPxY(template.Cy));
        var client = new Rectangle(offset.X, offset.Y, width, height);

        g.FillRectangle(new SolidBrush(Face), client);
        DrawDialogFrame(g, template, client, unit);

        float scale = (float)Math.Max(0.5, unit.Y / 2.0);
        float point = template.HasFontBlock ? Math.Max(6, (int)template.PointSize) : 9;
        float pixelSize = Math.Max(6, point * 96f / 72f * scale);
        var style = FontStyle.Regular;
        if (template.HasFontBlock && template.Weight >= 700) style |= FontStyle.Bold;
        if (template.HasFontBlock && template.Italic != 0) style |= FontStyle.Italic;
        string faceName = template.HasFontBlock ? template.TypeFace.Text : string.Empty;
        if (string.IsNullOrWhiteSpace(faceName)) faceName = "宋体";

        using var font = new Font(faceName, pixelSize, style, GraphicsUnit.Pixel);
        using var small = new Font(faceName, Math.Max(6, pixelSize * 0.85f), FontStyle.Regular, GraphicsUnit.Pixel);

        var state = g.Save();
        g.SetClip(clip ?? client);
        foreach (var item in template.Items)
        {
            var rect = ItemRect(item, unit, offset);
            bool disabled = (item.Style & 0x08000000) != 0;
            PaintItem(g, rect, item, assets, font, small, disabled);
        }
        g.Restore(state);
    }

    private static Rectangle ItemRect(DialogItem item, DialogBaseUnit unit, Point offset) =>
        new(offset.X + unit.ToPxX(item.X), offset.Y + unit.ToPxY(item.Y),
            Math.Max(1, unit.ToPxX(item.Cx)), Math.Max(1, unit.ToPxY(item.Cy)));

    private static void DrawDialogFrame(Graphics g, DialogTemplate template, Rectangle client,
        DialogBaseUnit unit)
    {
        // DS_MODALFRAME / WS_DLGFRAME / WS_BORDER：客户区外的边框不画，客户区边缘给 1 逻辑像素凹线。
        bool frame = (template.Style & 0x00C00000) != 0 || (template.Style & 0x00800000) != 0 ||
                     (template.Style & 0x00000080) != 0;
        if (!frame) return;
        int t = Math.Max(1, unit.ToPxX(1));
        using var raised = new Pen(FaceLight);
        using var sunken = new Pen(DarkShadow);
        g.DrawLine(raised, client.Left, client.Top, client.Right - 1, client.Top);
        g.DrawLine(raised, client.Left, client.Top, client.Left, client.Bottom - 1);
        g.DrawLine(sunken, client.Left, client.Bottom - 1, client.Right - 1, client.Bottom - 1);
        g.DrawLine(sunken, client.Right - 1, client.Top, client.Right - 1, client.Bottom - 1);
        _ = t;
    }

    private static void PaintItem(Graphics g, Rectangle rect, DialogItem item, DialogPaintAssets assets,
        Font font, Font small, bool disabled)
    {
        var kind = DialogControlClassifier.Classify(item.ClassName, out string display);
        uint style = item.Style;
        Color textColor = disabled ? DisabledText : TextColor;

        // WS_EX_CLIENTEDGE / WS_EX_STATICEDGE：外层凹陷（下拉框、列表、编辑框常见）。
        if ((item.ExStyle & 0x00000200) != 0 || (item.ExStyle & 0x00020000) != 0)
            DrawSunken(g, rect, assets.Unit);

        switch (kind)
        {
            case DialogControlKind.Button:
                PaintButton(g, rect, item, style, font, textColor, assets, disabled);
                break;
            case DialogControlKind.Edit:
            case DialogControlKind.RichEdit:
                PaintEdit(g, rect, item, style, font, textColor, assets, disabled);
                break;
            case DialogControlKind.Static:
            case DialogControlKind.Default:
                PaintStatic(g, rect, item, style, font, textColor, assets, disabled);
                break;
            case DialogControlKind.ListBox:
                PaintListBox(g, rect, item, style, font, textColor, assets);
                break;
            case DialogControlKind.ComboBox:
                PaintComboBox(g, rect, item, style, font, textColor, assets);
                break;
            case DialogControlKind.ListView:
                PaintListView(g, rect, item, style, font, textColor, assets);
                break;
            case DialogControlKind.TreeView:
                PaintTreeView(g, rect, item, style, font, textColor, assets);
                break;
            case DialogControlKind.Tab:
                PaintTab(g, rect, item, style, font, textColor, assets);
                break;
            case DialogControlKind.Trackbar:
                PaintTrackbar(g, rect, style, assets);
                break;
            case DialogControlKind.UpDown:
                PaintUpDown(g, rect, style, assets);
                break;
            case DialogControlKind.ScrollBar:
                PaintScrollBar(g, rect, style, assets);
                break;
            case DialogControlKind.Progress:
                PaintProgress(g, rect, assets);
                break;
            case DialogControlKind.Status:
                PaintStatus(g, rect, assets);
                break;
            case DialogControlKind.Header:
                PaintHeader(g, rect, assets);
                break;
            case DialogControlKind.Toolbar:
                PaintToolbar(g, rect, assets);
                break;
            case DialogControlKind.Animation:
                PaintAnimation(g, rect, font);
                break;
            default:
                PaintCustom(g, rect, item, display, small, assets);
                break;
        }
    }

    private static void PaintCustom(Graphics g, Rectangle rect, DialogItem item, string display,
        Font small, DialogPaintAssets assets)
    {
        using var face = new SolidBrush(Color.FromArgb(236, 233, 216));
        g.FillRectangle(face, rect);
        using var dashed = new Pen(Color.FromArgb(160, 100, 100, 120)) { DashStyle = DashStyle.Dash };
        g.DrawRectangle(dashed, rect);
        string label = display.Length > 0 && display != "（空）" ? display : $"类#{item.Id}";
        TextRenderer.DrawText(g, label, small, Inflate(rect, -2), Color.FromArgb(90, 90, 110),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        if (item.TitleText.Length > 0)
            TextRenderer.DrawText(g, item.TitleText, small, Inflate(rect, -2),
                Color.FromArgb(60, 60, 60),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        _ = assets;
    }

    private static void PaintAnimation(Graphics g, Rectangle rect, Font font)
    {
        g.FillRectangle(Brushes.Black, rect);
        TextRenderer.DrawText(g, "AVI", font, rect, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    private static void PaintProgress(Graphics g, Rectangle rect, DialogPaintAssets assets)
    {
        DrawSunken(g, rect, assets.Unit);
        int inset = Math.Max(2, assets.Unit.ToPxX(1));
        var inner = Inflate(rect, -inset);
        int fill = Math.Max(1, inner.Width / 3);
        using var brush = new SolidBrush(Color.FromArgb(16, 132, 208));
        g.FillRectangle(brush, new Rectangle(inner.X, inner.Y, fill, inner.Height));
    }

    private static void PaintStatus(Graphics g, Rectangle rect, DialogPaintAssets assets)
    {
        g.FillRectangle(new SolidBrush(Face), rect);
        int part = Math.Max(40, rect.Width / 3);
        using var shadow = new Pen(FaceShadow);
        using var light = new Pen(FaceLight);
        for (int x = rect.X + part; x < rect.Right - 2; x += part)
        {
            g.DrawLine(light, x, rect.Y + 1, x, rect.Bottom - 2);
            g.DrawLine(shadow, x + 1, rect.Y + 1, x + 1, rect.Bottom - 1);
        }
    }

    private static void PaintHeader(Graphics g, Rectangle rect, DialogPaintAssets assets)
    {
        g.FillRectangle(new SolidBrush(Face), rect);
        using var shadow = new Pen(FaceShadow);
        int part = Math.Max(50, rect.Width / 3);
        for (int x = rect.X + part; x < rect.Right - 1; x += part)
            g.DrawLine(shadow, x, rect.Y + 1, x, rect.Bottom - 2);
        g.DrawLine(shadow, rect.Left, rect.Bottom - 1, rect.Right - 1, rect.Bottom - 1);
        _ = assets;
    }

    private static void PaintToolbar(Graphics g, Rectangle rect, DialogPaintAssets assets)
    {
        g.FillRectangle(new SolidBrush(Face), rect);
        int height = Math.Max(18, Math.Min(rect.Height - 2, assets.Unit.ToPxY(11)));
        int x = rect.X + 2;
        for (int i = 0; i < 3; i++)
        {
            var button = new Rectangle(x, rect.Y + 2, height + 4, height);
            DrawRaised(g, button, assets.Unit);
            x += button.Width + 2;
        }
    }

    private static void PaintScrollBar(Graphics g, Rectangle rect, uint style, DialogPaintAssets assets)
    {
        bool vertical = (style & 0x1) != 0;
        g.FillRectangle(new SolidBrush(Face), rect);
        int arrow = Math.Max(10, assets.Unit.ToPxY(6));
        if (vertical)
        {
            g.FillRectangle(Brushes.LightGray, rect);
            var top = new Rectangle(rect.X, rect.Y, rect.Width, arrow);
            var bottom = new Rectangle(rect.X, rect.Bottom - arrow, rect.Width, arrow);
            DrawRaised(g, top, assets.Unit);
            DrawRaised(g, bottom, assets.Unit);
            var thumb = new Rectangle(rect.X + 1, rect.Y + arrow + rect.Height / 6,
                rect.Width - 2, Math.Max(10, rect.Height / 4));
            DrawRaised(g, thumb, assets.Unit);
            TextRenderer.DrawText(g, "▲", new Font("Arial", Math.Max(6, arrow * 0.6f), GraphicsUnit.Pixel),
                top, Color.Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, "▼", new Font("Arial", Math.Max(6, arrow * 0.6f), GraphicsUnit.Pixel),
                bottom, Color.Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        else
        {
            var left = new Rectangle(rect.X, rect.Y, arrow, rect.Height);
            var right = new Rectangle(rect.Right - arrow, rect.Y, arrow, rect.Height);
            DrawRaised(g, left, assets.Unit);
            DrawRaised(g, right, assets.Unit);
            var thumb = new Rectangle(rect.X + arrow + rect.Width / 6, rect.Y + 1,
                Math.Max(10, rect.Width / 4), rect.Height - 2);
            DrawRaised(g, thumb, assets.Unit);
        }
    }

    private static void PaintUpDown(Graphics g, Rectangle rect, uint style, DialogPaintAssets assets)
    {
        var box = rect;
        if ((style & 0x4) != 0) box = new Rectangle(rect.Right - Math.Max(12, rect.Width / 2), rect.Y,
            Math.Max(12, rect.Width / 2), rect.Height);
        DrawRaised(g, box, assets.Unit);
        int half = Math.Max(1, box.Height / 2);
        g.DrawLine(Pens.Gray, box.X, box.Y + half, box.Right - 1, box.Y + half);
        TextRenderer.DrawText(g, "▲", new Font("Arial", Math.Max(5, half * 0.55f), GraphicsUnit.Pixel),
            new Rectangle(box.X, box.Y, box.Width, half), Color.Black,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, "▼", new Font("Arial", Math.Max(5, half * 0.55f), GraphicsUnit.Pixel),
            new Rectangle(box.X, box.Y + half, box.Width, half), Color.Black,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    private static void PaintTrackbar(Graphics g, Rectangle rect, uint style, DialogPaintAssets assets)
    {
        bool vertical = (style & 0x2) != 0;
        int thickness = Math.Max(4, assets.Unit.ToPxY(2));
        var owner = g.Save();
        try
        {
            using var shadow = new Pen(FaceShadow);
            if (vertical)
            {
                int cx = rect.X + rect.Width / 2;
                g.DrawLine(shadow, cx, rect.Y + 4, cx, rect.Bottom - 4);
                var thumb = new Rectangle(cx - Math.Max(6, rect.Width / 3), rect.Y + rect.Height / 3,
                    Math.Max(12, rect.Width * 2 / 3), Math.Max(10, assets.Unit.ToPxY(8)));
                DrawRaised(g, thumb, assets.Unit);
            }
            else
            {
                int cy = rect.Y + rect.Height / 2;
                g.DrawLine(shadow, rect.X + 4, cy, rect.Right - 4, cy);
                var thumb = new Rectangle(rect.X + rect.Width / 3, cy - thickness,
                    Math.Max(10, assets.Unit.ToPxX(6)), thickness * 2);
                DrawRaised(g, thumb, assets.Unit);
            }
        }
        finally
        {
            g.Restore(owner);
        }
    }

    private static void DrawRaised(Graphics g, Rectangle rect, DialogBaseUnit unit)
    {
        int t = Math.Max(1, unit.ToPxX(1));
        using var light = new Pen(FaceLight);
        using var shadow = new Pen(FaceShadow);
        using var dark = new Pen(DarkShadow);
        g.DrawLine(light, rect.Left, rect.Top, rect.Right - 1, rect.Top);
        g.DrawLine(light, rect.Left, rect.Top, rect.Left, rect.Bottom - 1);
        g.DrawLine(dark, rect.Left, rect.Bottom - 1, rect.Right - 1, rect.Bottom - 1);
        g.DrawLine(dark, rect.Right - 1, rect.Top, rect.Right - 1, rect.Bottom - 1);
        if (t > 1)
        {
            g.DrawLine(light, rect.Left + 1, rect.Top + 1, rect.Right - 2, rect.Top + 1);
            g.DrawLine(shadow, rect.Right - 2, rect.Top + 1, rect.Right - 2, rect.Bottom - 2);
        }
    }

    private static void DrawSunken(Graphics g, Rectangle rect, DialogBaseUnit unit)
    {
        using var dark = new Pen(DarkShadow);
        using var light = new Pen(FaceLight);
        using var shadow = new Pen(FaceShadow);
        g.DrawLine(dark, rect.Left, rect.Top, rect.Right - 1, rect.Top);
        g.DrawLine(dark, rect.Left, rect.Top, rect.Left, rect.Bottom - 1);
        g.DrawLine(light, rect.Left, rect.Bottom - 1, rect.Right - 1, rect.Bottom - 1);
        g.DrawLine(light, rect.Right - 1, rect.Top, rect.Right - 1, rect.Bottom - 1);
        if (unit.ToPxX(1) >= 2)
        {
            g.DrawLine(shadow, rect.Left + 1, rect.Top + 1, rect.Right - 2, rect.Top + 1);
            g.DrawLine(shadow, rect.Left + 1, rect.Top + 1, rect.Left + 1, rect.Bottom - 2);
        }
    }

    private static void DrawEtched(Graphics g, Rectangle rect, DialogBaseUnit unit)
    {
        using var shadow = new Pen(FaceShadow);
        using var light = new Pen(FaceLight);
        g.DrawRectangle(shadow, rect);
        g.DrawRectangle(light, new Rectangle(rect.X + 1, rect.Y + 1, rect.Width - 2, rect.Height - 2));
    }

    private static Rectangle Inflate(Rectangle rect, int delta)
    {
        // 约定：delta 为负数表示向内收缩（调用方统一传 -1/-2/-3）。
        int inset = -delta;
        return new Rectangle(rect.X + inset, rect.Y + inset,
            Math.Max(1, rect.Width - inset * 2), Math.Max(1, rect.Height - inset * 2));
    }

    private static int? ResourceId(DialogString title)
    {
        if (title.IsOrdinal) return title.Ordinal;
        if (title.IsEmpty) return null;
        return int.TryParse(title.Text, out int id) ? id : null;
    }
}