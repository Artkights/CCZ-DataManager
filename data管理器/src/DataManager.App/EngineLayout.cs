namespace DataManager.App;

internal static class EngineLayout
{
    internal static TableLayoutPanel Bar(Control caption, params Control[] buttons)
    {
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = buttons.Length + 1, RowCount = 1, Padding = new Padding(6, 2, 4, 2),
            Margin = Padding.Empty, BackColor = Color.FromArgb(245, 247, 250)
        };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        caption.Dock = DockStyle.Fill;
        if (caption is Label label)
        {
            label.AutoSize = false;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.AutoEllipsis = true;
            label.MinimumSize = new Size(0, label.Font.Height + 6);
        }
        bar.Controls.Add(caption, 0, 0);
        for (int i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];
            button.Margin = new Padding(4, 1, 0, 1);
            button.Anchor = AnchorStyles.Right;
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.Controls.Add(button, i + 1, 0);
        }
        return bar;
    }

    internal static Panel Section(Control content, Control header)
    {
        var panel = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 0) };
        panel.Controls.Add(content);
        panel.Controls.Add(header);
        return panel;
    }
}
