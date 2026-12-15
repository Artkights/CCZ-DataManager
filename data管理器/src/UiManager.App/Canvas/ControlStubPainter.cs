using System.Drawing;
using System.Drawing.Drawing2D;
using UiManager.Core.Dialogs;
using UiManager.Core.Scenes;

namespace UiManager.App.Canvas;

/// <summary>按窗口类/序数近似绘制单个控件（用于画布合成，不替代真实渲染）。</summary>
public static class ControlStubPainter
{
    private static readonly Color Face = Color.FromArgb(212, 208, 200);
    private static readonly Color FaceLight = Color.FromArgb(255, 255, 255);
    private static readonly Color FaceShadow = Color.FromArgb(128, 128, 128);
    private static readonly Color Window = Color.White;
    private static readonly Color TextColor = Color.Black;

    public static void Paint(Graphics g, Rectangle bounds, DialogItem item, DialogBaseUnit unit)
    {
        var kind = Classify(item.ClassName);
        var style = item.Style;
        float fontSize = (float)Math.Max(5.5, 6.0 * unit.Y);

        using var font = new Font("宋体", fontSize, FontStyle.Regular, GraphicsUnit.Point);
        using var brush = new SolidBrush(TextColor);
        using var faceBrush = new SolidBrush(Face);
        using var windowBrush = new SolidBrush(Window);

        switch (kind)
        {
            case ControlKind.Button:
                PaintButton(g, bounds, item, style, font, brush, faceBrush);
                break;
            case ControlKind.Edit:
                g.FillRectangle(windowBrush, bounds);
                g.DrawRectangle(Pens.Gray, bounds);
                DrawText(g, item.TitleText, bounds, font, TextColor, 3);
                break;
            case ControlKind.ListBox:
            case ControlKind.ListView:
                g.FillRectangle(windowBrush, bounds);
                g.DrawRectangle(Pens.Gray, bounds);
                if (kind == ControlKind.ListView && bounds.Height > 20)
                    g.FillRectangle(faceBrush, new Rectangle(bounds.X + 1, bounds.Y + 1, bounds.Width - 2, 18));
                DrawBadge(g, bounds, (item.Style & 0x0400) != 0 ? "OD" : string.Empty, font);
                break;
            case ControlKind.Tab:
                PaintTabs(g, bounds, item, font, brush);
                break;
            case ControlKind.ComboBox:
                g.FillRectangle(windowBrush, bounds);
                g.DrawRectangle(Pens.Gray, bounds);
                g.FillRectangle(faceBrush, new Rectangle(bounds.Right - 17, bounds.Y + 1, 16, bounds.Height - 2));
                g.DrawRectangle(Pens.Gray, new Rectangle(bounds.Right - 9, bounds.Y + bounds.Height / 2 - 2, 7, 5));
                break;
            case ControlKind.Trackbar:
                g.DrawLine(Pens.Gray, bounds.Left + 6, bounds.Top + bounds.Height / 2,
                    bounds.Right - 6, bounds.Top + bounds.Height / 2);
                g.FillRectangle(faceBrush, new Rectangle(bounds.Left + bounds.Width / 2 - 6, bounds.Y + 2, 12, bounds.Height - 4));
                break;
            case ControlKind.UpDown:
                g.FillRectangle(faceBrush, bounds);
                g.DrawRectangle(Pens.Gray, bounds);
                break;
            case ControlKind.Static:
                PaintStatic(g, bounds, item, style, font, brush, faceBrush, windowBrush);
                break;
            default:
            {
                using var dashed = new Pen(Color.SlateGray) { DashStyle = DashStyle.Dash };
                g.DrawRectangle(dashed, bounds);
                DrawText(g, item.ClassText, bounds, font, Color.SlateGray, 2);
                break;
            }
        }
    }

    private static void PaintButton(Graphics g, Rectangle bounds, DialogItem item, uint style,
        Font font, Brush brush, Brush faceBrush)
    {
        const uint BsGroupBox = 0x00000007;
        const uint BsCheckBox = 0x00000003;
        const uint BsRadio = 0x00000009;

        if ((style & 0xF) == BsGroupBox)
        {
            using var groupPen = new Pen(Color.Gray);
            g.DrawRectangle(groupPen, bounds);
            DrawText(g, item.TitleText, new Rectangle(bounds.X + 6, bounds.Y - 1, bounds.Width - 8, font.Height + 2),
                font, TextColor, 0);
            return;
        }

        int markSize = Math.Max(9, (int)(font.Height * 0.8));
        if ((style & 0xF) == BsCheckBox)
        {
            var box = new Rectangle(bounds.X + 1, bounds.Y + (bounds.Height - markSize) / 2, markSize, markSize);
            g.FillRectangle(Brushes.White, box);
            g.DrawRectangle(Pens.Gray, box);
            DrawText(g, item.TitleText, new Rectangle(bounds.X + markSize + 4, bounds.Y, bounds.Width - markSize - 4, bounds.Height), font, TextColor, 0);
            return;
        }

        if ((style & 0xF) == BsRadio)
        {
            var box = new Rectangle(bounds.X + 1, bounds.Y + (bounds.Height - markSize) / 2, markSize, markSize);
            g.FillEllipse(Brushes.White, box);
            g.DrawEllipse(Pens.Gray, box);
            DrawText(g, item.TitleText, new Rectangle(bounds.X + markSize + 4, bounds.Y, bounds.Width - markSize - 4, bounds.Height), font, TextColor, 0);
            return;
        }

        g.FillRectangle(faceBrush, bounds);
        g.DrawLine(Pens.White, bounds.Left, bounds.Top, bounds.Right - 1, bounds.Top);
        g.DrawLine(Pens.White, bounds.Left, bounds.Top, bounds.Left, bounds.Bottom - 1);
        g.DrawLine(Pens.DimGray, bounds.Left, bounds.Bottom - 1, bounds.Right - 1, bounds.Bottom - 1);
        g.DrawLine(Pens.DimGray, bounds.Right - 1, bounds.Top, bounds.Right - 1, bounds.Bottom - 1);
        DrawText(g, item.TitleText, bounds, font, TextColor, 0);
    }

    private static void PaintStatic(Graphics g, Rectangle bounds, DialogItem item, uint style,
        Font font, Brush brush, Brush faceBrush, Brush windowBrush)
    {
        const uint SsIcon = 0x00000003;
        const uint TypeMask = 0x0000001F;

        uint type = style & TypeMask;
        switch (type)
        {
            case SsIcon:
                g.FillRectangle(windowBrush, bounds);
                g.DrawRectangle(Pens.Gray, bounds);
                DrawBadge(g, bounds, "ICO", font);
                return;
            case 0x04: // SS_BLACKRECT
                g.FillRectangle(Brushes.Black, bounds);
                return;
            case 0x05: // SS_GRAYRECT
                g.FillRectangle(Brushes.Gray, bounds);
                return;
            case 0x06: // SS_WHITERECT
                g.FillRectangle(Brushes.White, bounds);
                return;
            case 0x07:
            case 0x08:
            case 0x09:
                g.DrawRectangle(Pens.Gray, bounds);
                return;
        }

        int align = (int)(style & 0x3);
        DrawText(g, item.TitleText, bounds, font, TextColor, 2, align);
    }

    private static void PaintTabs(Graphics g, Rectangle bounds, DialogItem item, Font font, Brush brush)
    {
        g.FillRectangle(SystemBrushes.Control, bounds);
        int tabHeight = Math.Max(font.Height + 4, 16);
        using var pen = new Pen(Color.Gray);
        g.DrawRectangle(pen, bounds);
        var labels = item.TitleText.Split('\t', StringSplitOptions.RemoveEmptyEntries);
        if (labels.Length == 0) labels = new[] { "Tab1", "Tab2", "Tab3" };
        int x = bounds.X + 2;
        foreach (var label in labels.Take(4))
        {
            int width = Math.Max(36, TextRenderer.MeasureText(label, font).Width + 10);
            var tab = new Rectangle(x, bounds.Y + 1, width, tabHeight);
            g.FillRectangle(SystemBrushes.ControlLight, tab);
            g.DrawRectangle(pen, tab);
            g.DrawString(label, font, brush, tab.X + 4, tab.Y + 2);
            x += width - 1;
        }
    }

    private static void DrawText(Graphics g, string text, Rectangle bounds, Font font, Color color,
        int padding, int align = 0)
    {
        if (string.IsNullOrEmpty(text)) return;

        // 逐字绘制：避免在窄矩形里自动换行，并允许按真实字宽横向溢出
        var widths = new int[text.Length];
        int total = 0;
        for (int i = 0; i < text.Length; i++)
        {
            widths[i] = TextRenderer.MeasureText(text[i].ToString(), font).Width;
            total += widths[i];
        }

        int startX = align switch
        {
            1 => bounds.X + (bounds.Width - total) / 2,
            2 => bounds.Right - padding - total,
            _ => bounds.X + padding
        };
        int y = bounds.Y + Math.Max(0, (bounds.Height - font.Height) / 2);

        int x = startX;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != ' ')
                TextRenderer.DrawText(g, text[i].ToString(), font, new Point(x, y), color,
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            x += widths[i];
        }
    }

    private static void DrawBadge(Graphics g, Rectangle bounds, string text, Font font)
    {
        if (string.IsNullOrEmpty(text)) return;
        TextRenderer.DrawText(g, text, font, bounds, Color.DimGray,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    public static ControlKind Classify(DialogString className)
    {
        if (className.IsOrdinal)
        {
            return className.Ordinal switch
            {
                0x80 => ControlKind.Button,
                0x81 => ControlKind.Edit,
                0x82 => ControlKind.Static,
                0x83 => ControlKind.ListBox,
                0x85 => ControlKind.ComboBox,
                _ => ControlKind.Unknown
            };
        }

        var text = className.Text;
        if (text.Contains("SysListView", StringComparison.OrdinalIgnoreCase)) return ControlKind.ListView;
        if (text.Contains("SysTab", StringComparison.OrdinalIgnoreCase)) return ControlKind.Tab;
        if (text.Contains("trackbar", StringComparison.OrdinalIgnoreCase)) return ControlKind.Trackbar;
        if (text.Contains("updown", StringComparison.OrdinalIgnoreCase)) return ControlKind.UpDown;
        if (text.Contains("Button", StringComparison.OrdinalIgnoreCase)) return ControlKind.Button;
        if (text.Contains("Static", StringComparison.OrdinalIgnoreCase)) return ControlKind.Static;
        if (text.Contains("Edit", StringComparison.OrdinalIgnoreCase)) return ControlKind.Edit;
        if (text.Contains("ListBox", StringComparison.OrdinalIgnoreCase)) return ControlKind.ListBox;
        if (text.Contains("ComboBox", StringComparison.OrdinalIgnoreCase)) return ControlKind.ComboBox;
        return ControlKind.Unknown;
    }
}

public enum ControlKind { Unknown, Button, Static, Edit, ListBox, ListView, ComboBox, Tab, Trackbar, UpDown }
