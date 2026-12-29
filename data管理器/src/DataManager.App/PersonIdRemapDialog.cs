using DataManager.Core.Domain;
using DataManager.Core.Editing;

namespace DataManager.App;

internal sealed class PersonIdRemapDialog : Form
{
    private readonly ProjectWorkspace _workspace;
    private readonly PersonIdRemapPlanner _planner;
    private readonly ComboBox _mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly NumericUpDown _source = new() { Maximum = 1023, Dock = DockStyle.Fill };
    private readonly NumericUpDown _target = new() { Maximum = 1023, Dock = DockStyle.Fill };
    private readonly NumericUpDown _rangeStart = new() { Maximum = 1023, Dock = DockStyle.Fill };
    private readonly NumericUpDown _rangeEnd = new() { Maximum = 1023, Dock = DockStyle.Fill };
    private readonly NumericUpDown _targetStart = new() { Maximum = 1023, Dock = DockStyle.Fill };
    private readonly TextBox _mapping = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Height = 110, PlaceholderText = "每行：旧编号,新编号（也支持 = 或制表符）" };
    private readonly TextBox _preview = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, WordWrap = false };
    private readonly Label _status = new() { AutoSize = true, MaximumSize = new Size(760, 0), ForeColor = Color.DimGray };
    private readonly TableLayoutPanel _swapPanel = new() { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4 };
    private readonly TableLayoutPanel _mappingPanel = new() { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
    private readonly TableLayoutPanel _movePanel = new() { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4 };
    private PersonIdRemapPlan? _plan;

    public PersonIdRemapDialog(ProjectWorkspace workspace, int initialPersonId)
    {
        _workspace = workspace;
        _planner = new PersonIdRemapPlanner(workspace);
        Text = "人物编号管理";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        Width = 820;
        Height = 620;
        MinimumSize = new Size(680, 480);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 2, RowCount = 5 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = "操作方式", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        layout.Controls.Add(_mode, 1, 0);

        _swapPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        _swapPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _swapPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        _swapPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        _swapPanel.Controls.Add(new Label { Text = "源编号", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        _swapPanel.Controls.Add(_source, 1, 0);
        _swapPanel.Controls.Add(new Label { Text = "目标编号", AutoSize = true, Anchor = AnchorStyles.Left }, 2, 0);
        _swapPanel.Controls.Add(_target, 3, 0);

        _movePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        _movePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
        _movePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 72));
        _movePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 67));
        _movePanel.Controls.Add(new Label { Text = "源范围", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        var range = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Dock = DockStyle.Fill };
        range.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        range.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 24));
        range.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        range.Controls.Add(_rangeStart, 0, 0);
        range.Controls.Add(new Label { Text = "至", AutoSize = true, Anchor = AnchorStyles.Left }, 1, 0);
        range.Controls.Add(_rangeEnd, 2, 0);
        _movePanel.Controls.Add(range, 1, 0);
        _movePanel.Controls.Add(new Label { Text = "目标起始", AutoSize = true, Anchor = AnchorStyles.Left }, 2, 0);
        _movePanel.Controls.Add(_targetStart, 3, 0);

        _mappingPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));
        _mappingPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _mappingPanel.Height = 130;
        _mappingPanel.Controls.Add(new Label { Text = "编号映射", AutoSize = true, Anchor = AnchorStyles.Top }, 0, 0);
        _mappingPanel.Controls.Add(_mapping, 1, 0);

        var inputHost = new Panel { Dock = DockStyle.Fill, AutoSize = false, Height = 150 };
        inputHost.Controls.Add(_mappingPanel);
        inputHost.Controls.Add(_movePanel);
        inputHost.Controls.Add(_swapPanel);
        _swapPanel.Dock = DockStyle.Top;
        _movePanel.Dock = DockStyle.Top;
        _mappingPanel.Dock = DockStyle.Top;
        layout.Controls.Add(inputHost, 1, 1);
        layout.Controls.Add(new Label { Text = "预览", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2);
        layout.Controls.Add(_preview, 1, 2);
        layout.Controls.Add(new Label { Text = "提示", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 3);
        var statusHost = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        statusHost.Controls.Add(_status);
        layout.Controls.Add(statusHost, 1, 3);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true };
        var apply = new Button { Text = "应用编号调整", AutoSize = true };
        var previewButton = new Button { Text = "预览", AutoSize = true };
        var cancel = new Button { Text = "关闭", DialogResult = DialogResult.Cancel, AutoSize = true };
        apply.Click += (_, _) => ApplyPlan();
        previewButton.Click += (_, _) => RefreshPreview();
        buttons.Controls.Add(apply);
        buttons.Controls.Add(previewButton);
        buttons.Controls.Add(cancel);
        layout.Controls.Add(buttons, 1, 4);
        Controls.Add(layout);
        CancelButton = cancel;

        _mode.Items.AddRange(["交换两个编号", "批量编号映射", "移动并顺延"]);
        _mode.SelectedIndex = 0;
        _source.Value = Math.Clamp(initialPersonId, 0, 1023);
        _target.Value = Math.Min(1023, _source.Value + 1);
        _rangeStart.Value = _source.Value;
        _rangeEnd.Value = Math.Min(1023, _source.Value);
        _targetStart.Value = Math.Min(1023, _source.Value + 1);
        _mode.SelectedIndexChanged += (_, _) => { UpdateMode(); RefreshPreview(); };
        foreach (var control in new[] { _source, _target, _rangeStart, _rangeEnd, _targetStart }) control.ValueChanged += (_, _) => RefreshPreview();
        _mapping.TextChanged += (_, _) => RefreshPreview();
        UpdateMode();
        RefreshPreview();
    }

    private void UpdateMode()
    {
        var mode = _mode.SelectedIndex;
        _swapPanel.Visible = mode == 0;
        _mappingPanel.Visible = mode == 1;
        _movePanel.Visible = mode == 2;
    }

    private PersonIdRemapRequest BuildRequest()
    {
        var mode = _mode.SelectedIndex switch
        {
            1 => PersonIdRemapMode.Mapping,
            2 => PersonIdRemapMode.MoveRange,
            _ => PersonIdRemapMode.Swap
        };
        return new PersonIdRemapRequest(mode,
            SourceId: (int)_source.Value,
            TargetId: (int)_target.Value,
            Pairs: ParsePairs(_mapping.Text),
            RangeStart: (int)_rangeStart.Value,
            RangeEnd: (int)_rangeEnd.Value,
            TargetStart: (int)_targetStart.Value);
    }

    private static IReadOnlyList<PersonIdRemapPair> ParsePairs(string text)
    {
        var result = new List<PersonIdRemapPair>();
        foreach (var rawLine in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (rawLine.StartsWith('#')) continue;
            var parts = rawLine.Split([',', '，', '\t', '=', '→'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || !int.TryParse(parts[0], out var oldId) || !int.TryParse(parts[1], out var newId))
                throw new InvalidDataException($"无法识别映射行“{rawLine}”；每行应为“旧编号,新编号”。");
            result.Add(new PersonIdRemapPair(oldId, newId));
        }
        return result;
    }

    private void RefreshPreview()
    {
        try
        {
            _plan = _planner.Build(BuildRequest());
            var lines = new List<string>();
            if (_plan.Rows.Count > 0)
            {
                lines.Add("编号映射：");
                foreach (var row in _plan.Rows.Take(200))
                    lines.Add($"  {row.OldId,4} {row.SourceName}  →  {row.NewId,4} {row.TargetNameBefore}");
                if (_plan.Rows.Count > 200) lines.Add("  …");
            }
            if (_plan.Impacts.Count > 0)
            {
                lines.Add("影响范围：");
                foreach (var impact in _plan.Impacts)
                    lines.Add($"  {impact.DisplayName}：{impact.Action}，{impact.RowCount} 行 / {impact.ByteCount} 字节");
            }
            if (_plan.Warnings.Count > 0)
            {
                lines.Add("提示：");
                lines.AddRange(_plan.Warnings.Select(warning => "  " + warning));
            }
            _preview.Text = string.Join(Environment.NewLine, lines);
            if (_plan.Errors.Count > 0)
            {
                _status.ForeColor = Color.Firebrick;
                _status.Text = string.Join(Environment.NewLine, _plan.Errors.Select(error => "错误：" + error));
            }
            else
            {
                _status.ForeColor = Color.DarkGreen;
                _status.Text = $"可应用：{_plan.Rows.Count} 个编号映射，{_plan.Impacts.Sum(impact => impact.RowCount)} 个受影响行。";
            }
        }
        catch (Exception ex)
        {
            _plan = null;
            _preview.Text = string.Empty;
            _status.ForeColor = Color.Firebrick;
            _status.Text = ex.Message;
        }
    }

    private void ApplyPlan()
    {
        if (_plan == null || !_plan.CanApply) return;
        if (MessageBox.Show(this,
                $"将执行 {_plan.Rows.Count} 个编号映射，并写入 {_plan.Impacts.Sum(impact => impact.RowCount)} 个受影响行。\n建议先确认预览中的影响表和外部引用提示。\n继续？",
                "确认人物编号调整", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        var result = new PersonIdRemapService(_workspace).Apply(_plan);
        if (!result.Saved)
        {
            MessageBox.Show(this, result.Summary, "人物编号调整失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            RefreshPreview();
            return;
        }
        MessageBox.Show(this, result.Summary, "人物编号调整完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
        DialogResult = DialogResult.OK;
    }
}
