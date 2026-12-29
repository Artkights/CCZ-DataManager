using DataManager.Core.Domain;

namespace DataManager.App;

/// <summary>宝物特效后缀类型选择框；与个人/兵种名称槽 +0x0F 完全独立。</summary>
internal sealed class ItemEffectSuffixDialog : Form
{
    private readonly ComboBox _type = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        Dock = DockStyle.Top,
        Height = 28
    };
    private readonly Label _hint = new()
    {
        Dock = DockStyle.Top,
        AutoSize = false,
        Height = 92,
        ForeColor = Color.DimGray,
        Padding = new Padding(0, 6, 0, 0)
    };

    public ItemEffectSuffixDialog(string version, int currentTypeCode)
    {
        Text = "修改宝物后缀";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(460, 230);
        Font = new Font("Microsoft YaHei UI", 9F);

        var title = new Label
        {
            Text = $"selector 宝物后缀类型（{version}）",
            Dock = DockStyle.Top,
            Height = 28,
            Font = new Font(Font, FontStyle.Bold)
        };
        _type.Items.Clear();
        foreach (var value in ItemEffectSuffixService.Choices(version))
            _type.Items.Add(new TypeChoice(value, $"0x{value:X2} {ItemEffectSuffixService.Name(value, version)}"));
        var selected = _type.Items.Cast<TypeChoice>().FirstOrDefault(choice => choice.Value == currentTypeCode);
        if (selected != null) _type.SelectedItem = selected;
        _type.SelectedIndexChanged += (_, _) => UpdateHint(version);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            Height = 40,
            Padding = new Padding(0, 4, 0, 0)
        };
        var ok = new Button { Text = "确定", DialogResult = DialogResult.OK, Width = 84 };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Width = 84 };
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);

        Controls.Add(buttons);
        Controls.Add(_hint);
        Controls.Add(_type);
        Controls.Add(title);
        AcceptButton = ok;
        CancelButton = cancel;
        UpdateHint(version);
    }

    public int SelectedTypeCode => _type.SelectedItem is TypeChoice choice ? choice.Value : -1;

    private void UpdateHint(string version)
    {
        var selected = _type.SelectedItem as TypeChoice;
        _hint.Text = selected == null
            ? "请选择后缀类型。"
            : $"类型：0x{selected.Value:X2} {ItemEffectSuffixService.Name(selected.Value, version)}\r\n" +
              "说明：宝物后缀使用独立类型表，不是个人/兵种名称槽 +0x0F 的后缀。\r\n" +
              "0x00 表示无后缀；类型值会写入当前基底已验证的宝物后缀表。";
    }

    private sealed record TypeChoice(int Value, string Text)
    {
        public override string ToString() => Text;
    }
}
