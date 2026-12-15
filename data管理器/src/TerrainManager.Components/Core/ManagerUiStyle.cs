using System.Drawing;
using System.Windows.Forms;

namespace TerrainMapManager.Core;

/// <summary>共享视觉外壳，与 Data 管理器 ManagerUiStyle.cs 保持一致。工具栏 #FDF2F5，雅黑 9F。</summary>
internal static class ManagerUiStyle
{
    public static readonly Font UiFont = new("Microsoft YaHei UI", 9F);
    public static Color ToolbarColor => Color.FromArgb(253, 242, 245);
    public static Color CanvasBackColor => Color.FromArgb(55, 57, 60); // #37393C
    public static Color HighlightColor => Color.FromArgb(255, 210, 45); // #FFD22D
    public static Color SavedColor => Color.DarkGreen;
    public static Color DirtyColor => Color.DarkOrange;
    public static Color WarningColor => Color.FromArgb(178, 106, 0);
    public static Color ReadOnlyColor => Color.Firebrick;

    public static FlowLayoutPanel CreateToolbar() => new()
    {
        Dock = DockStyle.Top,
        Height = 38,
        Padding = new Padding(8, 4, 8, 3),
        WrapContents = false,
        AutoScroll = true,
        BackColor = ToolbarColor,
    };

    public static Button CreateButton(string text, EventHandler? clicked = null)
    {
        var button = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 0, 6, 0), Font = UiFont };
        if (clicked != null) button.Click += clicked;
        return button;
    }

    public static CheckBox CreateCheckBox(string text, bool @checked)
        => new() { Text = text, AutoSize = true, Checked = @checked, Margin = new Padding(6, 0, 6, 0), Font = UiFont };

    public static int Scale(Control owner, int px) => px * owner.DeviceDpi / 96;
}
