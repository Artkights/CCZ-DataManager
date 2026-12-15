using System.Drawing;
using System.Windows.Forms;
using TerrainMapManager.Core;
using TerrainMapManager.Models;

namespace TerrainMapManager.App;

/// <summary>右侧 30 类地形图例：色块 + ID + 名称。
/// 单击任意行即选为画笔；行高随面板高度自适应，30 项均匀铺满。</summary>
internal sealed class LegendPane : Panel
{
    private readonly ListBox _list;

    public event EventHandler? TerrainPicked;

    public LegendPane()
    {
        Dock = DockStyle.Right;
        Width = 228;
        Padding = new Padding(6);
        BackColor = Color.White;

        var title = new Label
        {
            Text = "地形图例（单击选用）",
            Dock = DockStyle.Top,
            Height = 26,
            Font = new Font(ManagerUiStyle.UiFont, FontStyle.Bold),
            Padding = new Padding(4, 4, 0, 0),
        };

        _list = new ListBox
        {
            Dock = DockStyle.Fill,
            Font = ManagerUiStyle.UiFont,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 22, // 初始占位，ClientSizeChanged 后按可用高度重算
            IntegralHeight = false,
            HorizontalScrollbar = false,
            ScrollAlwaysVisible = false,
        };
        foreach (var c in TerrainPalette.All)
            _list.Items.Add(c);
        _list.DrawItem += (_, e) => DrawItem(e);

        // 单击即选用：用 IndexFromPoint 排除空白区/滚动条误触
        _list.MouseClick += (_, e) =>
        {
            var index = _list.IndexFromPoint(e.Location);
            if (index == ListBox.NoMatches) return;
            if (_list.SelectedIndex != index) _list.SelectedIndex = index;
            TerrainPicked?.Invoke(this, EventArgs.Empty);
        };

        _list.ClientSizeChanged += (_, _) => UpdateItemHeight();

        Controls.Add(_list);
        Controls.Add(title);
    }

    public int SelectedIndex => _list.SelectedIndex;

    public void Select(byte id)
    {
        var index = Math.Clamp(id, 0, TerrainPalette.All.Count - 1);
        if (_list.SelectedIndex != index) _list.SelectedIndex = index;
    }

    /// <summary>30 项等高铺满：行高 = 可用高度 / 30，下限按字体高自适应 DPI。</summary>
    private void UpdateItemHeight()
    {
        var available = _list.ClientSize.Height;
        if (available <= 0) return;
        var floor = _list.Font.Height + 4;
        var h = Math.Max(floor, available / TerrainPalette.All.Count);
        if (h < 1 || _list.ItemHeight == h) return;

        _list.BeginUpdate();
        try
        {
            _list.ItemHeight = h;
        }
        finally
        {
            _list.EndUpdate();
        }
        _list.Invalidate();
    }

    private void DrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= TerrainPalette.All.Count) return;
        var c = TerrainPalette.All[e.Index];
        var selected = (e.State & DrawItemState.Selected) != 0;

        using var bg = new SolidBrush(selected ? SystemColors.Highlight : Color.White);
        e.Graphics.FillRectangle(bg, e.Bounds);

        // 色块垂直居中，行高较小时自动收缩
        var sw = Math.Max(8, Math.Min(14, e.Bounds.Height - 6));
        var swatch = new Rectangle(e.Bounds.Left + 4, e.Bounds.Top + (e.Bounds.Height - sw) / 2, sw, sw);
        using (var brush = new SolidBrush(c.Color))
            e.Graphics.FillRectangle(brush, swatch);
        e.Graphics.DrawRectangle(Pens.Gray, swatch);

        var label = $"{c.Id:00} {c.Name}";
        var color = selected ? SystemColors.HighlightText : Color.Black;
        var textSize = TextRenderer.MeasureText(label, _list.Font);
        var ty = e.Bounds.Top + (e.Bounds.Height - textSize.Height) / 2;
        TextRenderer.DrawText(e.Graphics, label, _list.Font,
            new Point(e.Bounds.Left + 24, ty), color, TextFormatFlags.NoPrefix);

        e.DrawFocusRectangle();
    }
}
