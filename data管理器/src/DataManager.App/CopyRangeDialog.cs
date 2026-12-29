using DataManager.Core.Domain;
using DataManager.Core.Editing;

namespace DataManager.App;

internal sealed class CopyRangeDialog : Form
{
    private readonly BusinessPageKind _kind;
    private readonly int _sourceId;
    private readonly PageDataCopyService _service;
    private readonly int _fieldCount;
    private readonly TextBox _targets = new() { Dock = DockStyle.Fill, PlaceholderText = "例如 1-10,15,20-25" };
    private readonly Label _preview = new() { AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = Color.DimGray };

    public int TargetCount { get; private set; }
    public int ChangedCells { get; private set; }

    public CopyRangeDialog(BusinessPageKind kind, int sourceId, string sourceName, ProjectWorkspace workspace)
    {
        _kind = kind;
        _sourceId = sourceId;
        _service = new PageDataCopyService(workspace);
        Text = "复制业务数据";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        Width = 580;
        Height = 330;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 2, RowCount = 5 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var fieldCount = _service.GetCopyFieldCount(kind, sourceId);
        _fieldCount = fieldCount;
        layout.Controls.Add(new Label { Text = "源条目", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        layout.Controls.Add(new Label { Text = $"{sourceId}：{sourceName}", AutoSize = true, Anchor = AnchorStyles.Left }, 1, 0);
        layout.Controls.Add(new Label { Text = "复制字段", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        layout.Controls.Add(new Label { Text = $"{fieldCount} 个可编辑字段（不含名称和全局共享池）", AutoSize = true, Anchor = AnchorStyles.Left }, 1, 1);
        layout.Controls.Add(new Label { Text = "目标编号", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2);
        layout.Controls.Add(_targets, 1, 2);
        layout.Controls.Add(new Label { Text = "预览", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 3);
        layout.Controls.Add(_preview, 1, 3);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true };
        var ok = new Button { Text = "开始复制", AutoSize = true };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true };
        ok.Click += (_, _) => Confirm();
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons, 1, 4);
        Controls.Add(layout);
        AcceptButton = ok;
        CancelButton = cancel;
        _targets.TextChanged += (_, _) => UpdatePreview();
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        try
        {
            var ids = _service.ParseTargetIds(_kind, _targets.Text, _sourceId);
            _preview.ForeColor = Color.DimGray;
            _preview.Text = $"将把 {_fieldCount} 个字段写入 {ids.Count} 个目标条目：{string.Join("、", ids.Take(20))}"
                + (ids.Count > 20 ? "…" : string.Empty);
        }
        catch (Exception ex)
        {
            _preview.ForeColor = Color.Firebrick;
            _preview.Text = ex.Message;
        }
    }

    private void Confirm()
    {
        try
        {
            var ids = _service.ParseTargetIds(_kind, _targets.Text, _sourceId);
            if (MessageBox.Show(this,
                    $"将把源条目 {_sourceId} 的 {_fieldCount} 个可编辑字段写入 {ids.Count} 个目标条目。\n目标条目现有数据会被覆盖，操作进入草稿后可撤回。\n继续？",
                    "确认复制", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            var result = _service.Copy(_kind, _sourceId, ids);
            TargetCount = result.TargetCount;
            ChangedCells = result.ChangedCells;
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "复制失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
