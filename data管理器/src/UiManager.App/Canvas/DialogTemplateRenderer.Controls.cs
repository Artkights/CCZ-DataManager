using System.Drawing;
using System.Drawing.Drawing2D;
using UiManager.Core.Dialogs;

namespace UiManager.App.Canvas;

public static partial class DialogTemplateRenderer
{
    private static void PaintButton(Graphics g, Rectangle rect, DialogItem item, uint style, Font font,
        Color textColor, DialogPaintAssets assets, bool disabled)
    {
        uint type = style & DialogControlClassifier.BsTypeMask;

        if (type == DialogControlClassifier.BsGroupBox)
        {
            using var frame = new Pen(FaceShadow);
            var body = new Rectangle(rect.X, rect.Y + font.Height / 2, rect.Width, Math.Max(1, rect.Height - font.Height / 2));
            g.DrawRectangle(frame, body);
            using var light = new Pen(FaceLight);
            g.DrawLine(light, body.X + 1, body.Y + 1, body.Right - 2, body.Y + 1);
            string title = item.TitleText;
            if (title.Length > 0)
            {
                var label = TextRenderer.MeasureText(title, font);
                var box = new Rectangle(rect.X + 6, rect.Y, Math.Max(1, label.Width + 4), font.Height + 2);
                g.FillRectangle(new SolidBrush(Face), box);
                TextRenderer.DrawText(g, title, font, box, textColor, TextFormatFlags.NoPrefix);
            }
            return;
        }

        if (type is DialogControlClassifier.BsCheckBox or DialogControlClassifier.BsAutoCheckBox
            or DialogControlClassifier.Bs3State or DialogControlClassifier.BsAuto3State
            or DialogControlClassifier.BsState3)
        {
            int size = Math.Min(Math.Max(10, (int)(font.Height * 0.95)), rect.Height);
            var box = new Rectangle(rect.X + 1, rect.Y + (rect.Height - size) / 2, size, size);
            g.FillRectangle(Brushes.White, box);
            DrawSunken(g, box, assets.Unit);
            var text = new Rectangle(box.Right + 4, rect.Y, Math.Max(1, rect.Right - box.Right - 4), rect.Height);
            TextRenderer.DrawText(g, item.TitleText, font, text, textColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            return;
        }

        if (type is DialogControlClassifier.BsRadioButton or DialogControlClassifier.BsAutoRadioButton
            or DialogControlClassifier.BsUserButton)
        {
            int size = Math.Min(Math.Max(10, (int)(font.Height * 0.95)), rect.Height);
            var box = new Rectangle(rect.X + 1, rect.Y + (rect.Height - size) / 2, size, size);
            g.FillEllipse(Brushes.White, box);
            g.DrawEllipse(Pens.Gray, box);
            var text = new Rectangle(box.Right + 4, rect.Y, Math.Max(1, rect.Right - box.Right - 4), rect.Height);
            TextRenderer.DrawText(g, item.TitleText, font, text, textColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            return;
        }

        if (type == DialogControlClassifier.BsOwnerDraw)
        {
            g.FillRectangle(new SolidBrush(Face), rect);
            DrawSunken(g, rect, assets.Unit);
            TextRenderer.DrawText(g, item.TitleText, font, Inflate(rect, -3), textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            DrawOwnerDrawBadge(g, rect, font);
            return;
        }

        bool flat = (style & 0x00008000) != 0;
        if (!flat) DrawRaised(g, rect, assets.Unit);
        else
        {
            g.FillRectangle(new SolidBrush(Face), rect);
            g.DrawRectangle(Pens.Gray, rect);
        }
        if (type == DialogControlClassifier.BsDefPushButton)
            g.DrawRectangle(Pens.Black, new Rectangle(rect.X + 1, rect.Y + 1, rect.Width - 3, rect.Height - 3));

        // BS_BITMAP(0x80) / BS_ICON(0x40)
        int? resource = ResourceId(item.Title);
        if ((style & 0x80) != 0)
        {
            var bitmap = resource is int id ? assets.ResolveBitmap(id) : null;
            DrawCentered(g, rect, bitmap, $"BMP #{resource}");
            return;
        }
        if ((style & 0x40) != 0)
        {
            var icon = resource is int id ? assets.ResolveIcon(id) : null;
            DrawCentered(g, rect, icon, $"ICO #{resource}");
            return;
        }

        var flags = TextFormatFlags.NoPrefix;
        flags |= (style & 0x00000200) != 0 ? TextFormatFlags.Right : TextFormatFlags.Left;
        flags |= (style & 0x00002000) != 0
            ? TextFormatFlags.WordBreak
            : TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        TextRenderer.DrawText(g, item.TitleText, font, Inflate(rect, -3), textColor, flags);
    }

    private static void PaintStatic(Graphics g, Rectangle rect, DialogItem item, uint style, Font font,
        Color textColor, DialogPaintAssets assets, bool disabled)
    {
        uint type = style & DialogControlClassifier.SsTypeMask;
        int? resource = ResourceId(item.Title);

        // 引擎大量用「无文本的大 STATIC」作为运行时自绘列表/面板的宿主
        // （选择武将 236 的 1087/1089、道具一览的列表区等）。模板里没有子控件，
        // 直接留白会让人误以为渲染漏了，这里画浅底+说明，明确“运行时填充”。
        if (string.IsNullOrEmpty(item.TitleText) && (type == DialogControlClassifier.SsLeft || type == 0x0F) &&
            (long)rect.Width * rect.Height >= 20000)
        {
            g.FillRectangle(new SolidBrush(Color.FromArgb(246, 244, 238)), rect);
            using var dotted = new Pen(Color.FromArgb(170, 150, 150)) { DashStyle = DashStyle.Dot };
            g.DrawRectangle(dotted, rect);
            TextRenderer.DrawText(g, "自绘区域（运行时填充）", font, rect,
                Color.FromArgb(150, 145, 135),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            return;
        }

        switch (type)
        {
            case DialogControlClassifier.SsIcon:
            {
                var icon = resource is int id ? assets.ResolveIcon(id) : null;
                DrawCentered(g, rect, icon, $"ICO #{resource}");
                return;
            }
            case DialogControlClassifier.SsBitmap:
            {
                var bitmap = resource is int id ? assets.ResolveBitmap(id) : null;
                if (bitmap == null)
                {
                    DrawCentered(g, rect, null, $"BMP #{resource}");
                    return;
                }
                bool realSize = (style & 0x00000800) != 0;
                if (realSize)
                {
                    var state = g.Save();
                    g.SetClip(rect);
                    g.DrawImage(bitmap, new Point(rect.X, rect.Y));
                    g.Restore(state);
                }
                else
                {
                    DrawCentered(g, rect, bitmap, null);
                }
                if ((item.ExStyle & 0x00000200) != 0 || (item.ExStyle & 0x00020000) != 0)
                    DrawSunken(g, rect, assets.Unit);
                return;
            }
            case DialogControlClassifier.SsBlackRect:
                g.FillRectangle(Brushes.Black, rect);
                return;
            case DialogControlClassifier.SsGrayRect:
                g.FillRectangle(Brushes.Gray, rect);
                return;
            case DialogControlClassifier.SsWhiteRect:
                g.FillRectangle(Brushes.White, rect);
                return;
            case DialogControlClassifier.SsBlackFrame:
                g.DrawRectangle(Pens.Black, rect);
                return;
            case DialogControlClassifier.SsGrayFrame:
                g.DrawRectangle(Pens.Gray, rect);
                return;
            case DialogControlClassifier.SsWhiteFrame:
                g.DrawRectangle(Pens.White, rect);
                return;
            case DialogControlClassifier.SsEtchedFrame:
                DrawEtched(g, rect, assets.Unit);
                return;
            case DialogControlClassifier.SsEtchedHorz:
                g.DrawLine(Pens.Gray, rect.Left, rect.Y + rect.Height / 2, rect.Right, rect.Y + rect.Height / 2);
                g.DrawLine(Pens.White, rect.Left, rect.Y + rect.Height / 2 + 1, rect.Right, rect.Y + rect.Height / 2 + 1);
                return;
            case DialogControlClassifier.SsEtchedVert:
                g.DrawLine(Pens.Gray, rect.X + rect.Width / 2, rect.Top, rect.X + rect.Width / 2, rect.Bottom);
                g.DrawLine(Pens.White, rect.X + rect.Width / 2 + 1, rect.Top, rect.X + rect.Width / 2 + 1, rect.Bottom);
                return;
            case DialogControlClassifier.SsOwnerDraw:
                g.FillRectangle(new SolidBrush(Face), rect);
                DrawSunken(g, rect, assets.Unit);
                if (item.TitleText.Length > 0)
                    TextRenderer.DrawText(g, item.TitleText, font, Inflate(rect, -2), textColor,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                DrawOwnerDrawBadge(g, rect, font);
                return;
        }

        var flags = TextFormatFlags.NoPrefix;
        int align = (int)(style & 0x3);
        flags |= align switch
        {
            1 => TextFormatFlags.HorizontalCenter,
            2 => TextFormatFlags.Right,
            _ => TextFormatFlags.Left
        };
        bool singleLine = type is DialogControlClassifier.SsSimple or DialogControlClassifier.SsLeftNoWordWrap;
        flags |= singleLine
            ? TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter
            : TextFormatFlags.WordBreak | TextFormatFlags.Top;
        if ((style & DialogControlClassifier.SsCenterImage) != 0)
            flags |= TextFormatFlags.VerticalCenter;

        var bounds = Inflate(rect, -1);
        if (disabled) textColor = DisabledText;
        TextRenderer.DrawText(g, item.TitleText, font, bounds, textColor, flags);
    }

    private static void PaintEdit(Graphics g, Rectangle rect, DialogItem item, uint style, Font font,
        Color textColor, DialogPaintAssets assets, bool disabled)
    {
        bool multiline = (style & 0x0004) != 0;
        bool password = (style & 0x0020) != 0;
        bool readOnly = (style & 0x0800) != 0;
        bool number = (style & 0x2000) != 0;

        g.FillRectangle(new SolidBrush(disabled ? Face : Window), rect);
        DrawSunken(g, rect, assets.Unit);

        string text = item.TitleText;
        if (password) text = new string('●', Math.Max(0, text.Length));
        if (number && text.Length == 0) text = "0";

        var flags = TextFormatFlags.NoPrefix;
        if (multiline)
            flags |= TextFormatFlags.WordBreak | TextFormatFlags.Top;
        else
            flags |= TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
        if ((style & 0x0001) != 0) flags |= TextFormatFlags.HorizontalCenter;
        if ((style & 0x0002) != 0) flags |= TextFormatFlags.Right;

        int inset = Math.Max(2, assets.Unit.ToPxX(1));
        TextRenderer.DrawText(g, text, font, Inflate(rect, -inset), textColor, flags);

        if (readOnly && text.Length == 0)
        {
            using var hatch = new Pen(Color.FromArgb(220, 220, 220));
            for (int x = rect.X + 2; x < rect.Right - 2; x += 6)
                g.DrawLine(hatch, x, rect.Y + 2, x, rect.Bottom - 3);
        }
    }

    private static void PaintListBox(Graphics g, Rectangle rect, DialogItem item, uint style, Font font,
        Color textColor, DialogPaintAssets assets)
    {
        g.FillRectangle(Brushes.White, rect);
        DrawSunken(g, rect, assets.Unit);

        bool ownerDraw = (style & (DialogControlClassifier.LbsOwnerDrawFixed
                                    | DialogControlClassifier.LbsOwnerDrawVariable)) != 0;
        bool vscroll = (style & 0x00200000) != 0;
        var inner = vscroll
            ? new Rectangle(rect.X + 1, rect.Y + 1, Math.Max(1, rect.Width - ScrollWidth(assets) - 2),
                rect.Height - 2)
            : Inflate(rect, -1);

        if (ownerDraw)
        {
            int rowHeight = Math.Max(12, font.Height + 2);
            for (int y = inner.Y, i = 0; y < inner.Bottom; y += rowHeight, i++)
            {
                if ((i & 1) == 1)
                    g.FillRectangle(new SolidBrush(Color.FromArgb(247, 247, 247)),
                        new Rectangle(inner.X, y, inner.Width, Math.Min(rowHeight, inner.Bottom - y)));
                TextRenderer.DrawText(g, $"自绘列表项 {i + 1}（运行时填充）", font,
                    new Rectangle(inner.X + 3, y, Math.Max(1, inner.Width - 3), rowHeight),
                    Color.FromArgb(100, 100, 100),
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis);
            }
            DrawOwnerDrawBadge(g, rect, font);
        }
        else if (!string.IsNullOrEmpty(item.TitleText))
        {
            TextRenderer.DrawText(g, item.TitleText, font, inner, textColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
        }

        if (vscroll)
            DrawScrollBar(g, new Rectangle(rect.Right - ScrollWidth(assets) - 1, rect.Y + 1,
                ScrollWidth(assets), rect.Height - 2), assets);
    }

    private static void PaintComboBox(Graphics g, Rectangle rect, DialogItem item, uint style, Font font,
        Color textColor, DialogPaintAssets assets)
    {
        bool simple = (style & 0x3) == 0x1;
        g.FillRectangle(Brushes.White, rect);
        DrawSunken(g, rect, assets.Unit);

        var textArea = rect;
        if (!simple)
        {
            int button = Math.Max(14, (int)(rect.Height * 0.95));
            var area = new Rectangle(rect.Right - button, rect.Y, button, rect.Height);
            DrawRaised(g, area, assets.Unit);
            // 下拉三角
            int size = Math.Max(4, button / 4);
            int cx = area.X + area.Width / 2;
            int cy = area.Y + area.Height / 2;
            var points = new[]
            {
                new Point(cx - size, cy - size / 2), new Point(cx + size, cy - size / 2),
                new Point(cx, cy + size / 2)
            };
            g.FillPolygon(Brushes.Black, points);
            textArea = new Rectangle(rect.X + 1, rect.Y + 1, Math.Max(1, rect.Width - button - 1),
                rect.Height - 2);
        }
        else
        {
            textArea = new Rectangle(rect.X + 1, rect.Y + 1, rect.Width - 2, rect.Height - 2);
        }

        TextRenderer.DrawText(g, item.TitleText, font, Inflate(textArea, -2), textColor,
            TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);

        if ((style & (DialogControlClassifier.CbsOwnerDrawFixed
                      | DialogControlClassifier.CbsOwnerDrawVariable)) != 0)
            DrawOwnerDrawBadge(g, rect, font);
    }

    private static void PaintListView(Graphics g, Rectangle rect, DialogItem item, uint style, Font font,
        Color textColor, DialogPaintAssets assets)
    {
        g.FillRectangle(Brushes.White, rect);
        DrawSunken(g, rect, assets.Unit);
        bool report = (style & 0x1) != 0;
        bool noHeader = (style & 0x4000) != 0;
        int header = report && !noHeader ? Math.Max(14, font.Height + 4) : 0;

        if (header > 0)
        {
            g.FillRectangle(new SolidBrush(Face), new Rectangle(rect.X + 1, rect.Y + 1,
                rect.Width - 2, header));
            using var shadow = new Pen(FaceShadow);
            int part = Math.Max(50, rect.Width / 3);
            for (int x = rect.X + part; x < rect.Right - 1; x += part)
                g.DrawLine(shadow, x, rect.Y + 1, x, rect.Y + header);
            g.DrawLine(shadow, rect.X + 1, rect.Y + header, rect.Right - 2, rect.Y + header);
            TextRenderer.DrawText(g, item.TitleText.Length > 0 ? item.TitleText : "列表（运行时填充）",
                font, new Rectangle(rect.X + 3, rect.Y + 1, rect.Width - 6, header - 1), textColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis);
        }

        int row = Math.Max(12, font.Height + 2);
        int y = rect.Y + 1 + header;
        for (int i = 0; y < rect.Bottom - 1; i++, y += row)
        {
            g.DrawLine(Pens.WhiteSmoke, rect.X + 1, y + row - 1, rect.Right - 2, y + row - 1);
            TextRenderer.DrawText(g, $"第 {i + 1} 行", font, new Rectangle(rect.X + 3, y, 80, row),
                Color.FromArgb(170, 170, 170),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
        }

        bool ownerDraw = (style & DialogControlClassifier.LvsOwnerDraw) != 0;
        bool virtualData = (style & 0x1000) != 0;
        if (ownerDraw) DrawOwnerDrawBadge(g, rect, font);
        if (virtualData)
            TextRenderer.DrawText(g, "虚表", font, new Point(rect.Right - 42, rect.Bottom - 18),
                Color.FromArgb(160, 120, 20));
    }

    private static void PaintTreeView(Graphics g, Rectangle rect, DialogItem item, uint style, Font font,
        Color textColor, DialogPaintAssets assets)
    {
        g.FillRectangle(Brushes.White, rect);
        DrawSunken(g, rect, assets.Unit);
        int row = Math.Max(12, font.Height + 2);
        int indent = Math.Max(10, font.Height);
        int y = rect.Y + 2;
        for (int i = 0; i < 8 && y < rect.Bottom - row; i++)
        {
            int depth = i == 0 ? 0 : i % 2;
            var marker = new Rectangle(rect.X + 4 + depth * indent, y + (row - 9) / 2, 9, 9);
            g.DrawRectangle(Pens.Gray, marker);
            g.DrawLine(Pens.Gray, marker.X + 3, marker.Y + 5, marker.X + 6, marker.Y + 5);
            TextRenderer.DrawText(g, depth == 0 ? "根节点" : $"子节点 {i}", font,
                new Rectangle(marker.Right + 2, y, Math.Max(1, rect.Right - marker.Right - 6), row),
                textColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis);
            y += row;
        }
    }

    private static void PaintTab(Graphics g, Rectangle rect, DialogItem item, uint style, Font font,
        Color textColor, DialogPaintAssets assets)
    {
        g.FillRectangle(new SolidBrush(Face), rect);
        int tabHeight = Math.Max(16, font.Height + 6);
        using var shadow = new Pen(FaceShadow);
        using var light = new Pen(FaceLight);

        var labels = item.TitleText.Split('\t', StringSplitOptions.RemoveEmptyEntries);
        if (labels.Length == 0) labels = new[] { "标签 1", "标签 2", "标签 3" };

        int x = rect.X + 2;
        int width = Math.Max(40, (rect.Width - 4) / Math.Min(3, labels.Length));
        for (int i = 0; i < labels.Length && i < 4; i++)
        {
            var tab = new Rectangle(x, rect.Y + 1, width, tabHeight);
            g.FillRectangle(new SolidBrush(i == 0 ? Face : Color.FromArgb(228, 225, 216)), tab);
            g.DrawLine(light, tab.Left, tab.Top, tab.Right - 1, tab.Top);
            g.DrawLine(light, tab.Left, tab.Top, tab.Left, tab.Bottom - 1);
            g.DrawLine(shadow, tab.Left, tab.Bottom - 1, tab.Right - 1, tab.Bottom - 1);
            g.DrawLine(shadow, tab.Right - 1, tab.Top, tab.Right - 1, tab.Bottom - 1);
            TextRenderer.DrawText(g, labels[i], font, Inflate(tab, -3), textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            x += width;
        }

        var body = new Rectangle(rect.X, rect.Y + tabHeight, rect.Width, Math.Max(1, rect.Height - tabHeight));
        g.DrawRectangle(shadow, body);
        _ = assets;
    }

    private static void DrawCentered(Graphics g, Rectangle rect, Bitmap? image, string? placeholder)
    {
        if (image != null)
        {
            // 资源图标可能远大于控件（340 的 SS_ICON 引用 128×128 应用图标，控件只有 18×20 DLU）。
            // 必须等比缩到控件内并裁剪，否则会覆盖相邻按钮（曾导致“是”按钮被图标遮住）。
            float scale = Math.Min(1f, Math.Min((rect.Width - 2) / (float)image.Width,
                (rect.Height - 2) / (float)image.Height));
            int dw = Math.Max(1, (int)Math.Round(image.Width * scale));
            int dh = Math.Max(1, (int)Math.Round(image.Height * scale));
            var target = new Rectangle(rect.X + (rect.Width - dw) / 2,
                rect.Y + (rect.Height - dh) / 2, dw, dh);
            var state = g.Save();
            g.SetClip(rect);
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(image, target);
            g.Restore(state);
            return;
        }

        using var dashed = new Pen(Color.SlateGray) { DashStyle = DashStyle.Dot };
        g.DrawRectangle(dashed, rect);
        if (!string.IsNullOrEmpty(placeholder))
            TextRenderer.DrawText(g, placeholder, new Font("Microsoft YaHei UI", 8f, GraphicsUnit.Pixel),
                rect, Color.SlateGray,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    private static void DrawOwnerDrawBadge(Graphics g, Rectangle rect, Font font)
    {
        var size = TextRenderer.MeasureText("OD", font);
        var box = new Rectangle(rect.Right - size.Width - 3, rect.Top + 2, size.Width + 2, size.Height);
        using var brush = new SolidBrush(Color.FromArgb(220, 235, 220));
        g.FillRectangle(brush, box);
        TextRenderer.DrawText(g, "OD", font, box, Color.FromArgb(0, 100, 0),
            TextFormatFlags.NoPrefix);
    }

    private static void DrawScrollBar(Graphics g, Rectangle rect, DialogPaintAssets assets)
    {
        g.FillRectangle(new SolidBrush(Face), rect);
        DrawRaised(g, rect, assets.Unit);
        int arrow = Math.Max(9, assets.Unit.ToPxY(5));
        var top = new Rectangle(rect.X + 1, rect.Y + 1, rect.Width - 2, arrow);
        var bottom = new Rectangle(rect.X + 1, rect.Bottom - arrow - 1, rect.Width - 2, arrow);
        TextRenderer.DrawText(g, "▲", new Font("Arial", Math.Max(5, arrow * 0.6f), GraphicsUnit.Pixel), top,
            Color.Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, "▼", new Font("Arial", Math.Max(5, arrow * 0.6f), GraphicsUnit.Pixel), bottom,
            Color.Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        var thumb = new Rectangle(rect.X + 1, rect.Y + arrow + 3, rect.Width - 2,
            Math.Max(8, rect.Height / 3));
        DrawRaised(g, thumb, assets.Unit);
    }

    private static int ScrollWidth(DialogPaintAssets assets) =>
        Math.Max(12, assets.Unit.ToPxX(9));
}