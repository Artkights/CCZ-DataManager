using System.Globalization;

namespace DataManager.App;

internal sealed class EngineItemSelectorDialog : Form
{
    internal int SelectedId { get; private set; }

    internal EngineItemSelectorDialog(string owner, int current, Func<int, string> name)
    {
        Text = "更换宝物特效号";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(14), ColumnCount = 1
        };
        var selector = new ComboBox
        {
            Width = 440, DropDownStyle = ComboBoxStyle.DropDown, MaxDropDownItems = 14,
            AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems
        };
        var choices = Enumerable.Range(0, 255).Select(i =>
            new EngineEffectChoiceItem(i, name(i)) { ShowHex = true }).ToArray();
        selector.Items.AddRange(choices);
        var hint = new Label { AutoSize = true, ForeColor = Color.DimGray };
        var ok = new Button { Text = "加入草稿", AutoSize = true, DialogResult = DialogResult.OK, Enabled = false };
        var cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
        void ValidateChoice()
        {
            var input = selector.Text.Trim();
            var match = choices.FirstOrDefault(c => c.ToString() == input);
            var hex = input.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
            var id = match?.Id ?? (int.TryParse(hex ? input[2..] : input,
                hex ? NumberStyles.HexNumber : NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1);
            var valid = id is >= 0 and < 255;
            SelectedId = id;
            ok.Enabled = valid && id != current;
            hint.Text = valid ? $"目标 0x{id:X2} · {name(id)}" : "请选择列表项，或输入 0–254 或 0x00–0xFE";
        }
        selector.TextChanged += (_, _) => ValidateChoice();
        selector.SelectedIndex = current is >= 0 and < 255 ? current : -1;
        ValidateChoice();
        var buttons = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right };
        buttons.Controls.AddRange([ok, cancel]);
        content.Controls.Add(new Label { Text = $"{owner}    当前 0x{current:X2} · {name(current)}", AutoSize = true });
        content.Controls.Add(selector);
        content.Controls.Add(hint);
        content.Controls.Add(buttons);
        Controls.Add(content);
        AcceptButton = ok;
        CancelButton = cancel;
    }
}
