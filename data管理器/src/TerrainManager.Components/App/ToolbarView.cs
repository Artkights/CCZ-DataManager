using System.Windows.Forms;
using TerrainMapManager.Core;
using TerrainMapManager.Models;

namespace TerrainMapManager.App;

/// <summary>顶部工具栏：底图不透明度(0–100)/网格/地形画笔 三控件组 + 操作按钮。</summary>
internal sealed class ToolbarView : FlowLayoutPanel
{
    private readonly Button _openButton;
    private readonly Button _saveButton;
    private readonly Button _repairButton;
    private readonly Button _undoButton;
    private readonly Button _redoButton;
    private readonly Button _exportButton;
    private readonly ToolTip _buttonTips = new() { ShowAlways = true };
    private bool _suppressOpacityEvent;

    public TrackBar BaseMapOpacityBar { get; }
    public Label BaseMapOpacityLabel { get; }
    public CheckBox GridCheck { get; }
    public CheckBox BrushCheck { get; }
    public ComboBox TerrainCombo { get; }
    public ComboBox BrushSizeCombo { get; }

    public event EventHandler? OpenRequested;
    public event EventHandler? SaveRequested;
    public event EventHandler? RepairRequested;
    public event EventHandler? UndoRequested;
    public event EventHandler? RedoRequested;
    public event EventHandler? ExportRequested;
    public event EventHandler? TerrainSelectionChanged;
    public event EventHandler? BrushSizeChanged;
    public event EventHandler? BaseMapOpacityChanged;

    public byte SelectedTerrainId => (byte)(TerrainCombo.SelectedIndex >= 0 ? TerrainCombo.SelectedIndex : 0);
    public int BrushSize => BrushSizeCombo.SelectedIndex switch { 1 => 3, 2 => 5, _ => 1 };

    public ToolbarView()
    {
        Dock = DockStyle.Top;
        Height = 38;
        Padding = new Padding(8, 4, 8, 3);
        WrapContents = false;
        AutoScroll = true;
        BackColor = ManagerUiStyle.ToolbarColor;
        Font = ManagerUiStyle.UiFont;

        _openButton = ManagerUiStyle.CreateButton("打开项目", (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty));
        _openButton.Margin = new Padding(0, 0, 8, 0);
        _saveButton = ManagerUiStyle.CreateButton("保存地形图", (_, _) => SaveRequested?.Invoke(this, EventArgs.Empty));
        _repairButton = ManagerUiStyle.CreateButton("修复旧版", (_, _) => RepairRequested?.Invoke(this, EventArgs.Empty));
        _undoButton = ManagerUiStyle.CreateButton("撤销", (_, _) => UndoRequested?.Invoke(this, EventArgs.Empty));
        _redoButton = ManagerUiStyle.CreateButton("重做", (_, _) => RedoRequested?.Invoke(this, EventArgs.Empty));
        _exportButton = ManagerUiStyle.CreateButton("导出PNG", (_, _) => ExportRequested?.Invoke(this, EventArgs.Empty));

        Controls.Add(_openButton);
        Controls.Add(_saveButton);
        Controls.Add(_repairButton);
        Controls.Add(_undoButton);
        Controls.Add(_redoButton);
        Controls.Add(_exportButton);

        Controls.Add(new Label { Text = "│", AutoSize = true, Padding = new Padding(4, 0, 4, 0), ForeColor = Color.Gray });

        // 底图不透明度：100=纯底图，0=纯地形图
        Controls.Add(new Label { Text = "底图", AutoSize = true, Margin = new Padding(2, 6, 2, 0) });

        BaseMapOpacityLabel = new Label
        {
            Text = "100%",
            AutoSize = false,
            Width = 46,
            Height = 24,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 4, 6, 0),
        };

        BaseMapOpacityBar = new TrackBar
        {
            Minimum = 0,
            Maximum = 100,
            Value = 100,
            TickStyle = TickStyle.None,
            AutoSize = false,
            Width = 150,
            Height = 28,
            SmallChange = 5,
            LargeChange = 25,
            Margin = new Padding(2, 0, 2, 0),
            Font = ManagerUiStyle.UiFont,
        };
        BaseMapOpacityBar.ValueChanged += (_, _) =>
        {
            BaseMapOpacityLabel.Text = BaseMapOpacityBar.Value + "%";
            if (!_suppressOpacityEvent) BaseMapOpacityChanged?.Invoke(this, EventArgs.Empty);
        };
        Controls.Add(BaseMapOpacityBar);
        Controls.Add(BaseMapOpacityLabel);

        GridCheck = ManagerUiStyle.CreateCheckBox("网格", false);      // 默认不勾选
        BrushCheck = ManagerUiStyle.CreateCheckBox("地形画笔", false); // 默认关闭
        BrushCheck.CheckedChanged += (_, _) => SyncTerrainControls();
        Controls.Add(GridCheck);
        Controls.Add(BrushCheck);

        TerrainCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 110,
            Font = ManagerUiStyle.UiFont,
            Margin = new Padding(2, 0, 6, 0),
        };
        foreach (var c in TerrainPalette.All)
            TerrainCombo.Items.Add($"{c.Id:00} {c.Name}");
        TerrainCombo.SelectedIndex = 0;
        TerrainCombo.SelectedIndexChanged += (_, _) => TerrainSelectionChanged?.Invoke(this, EventArgs.Empty);
        Controls.Add(TerrainCombo);

        Controls.Add(new Label { Text = "笔刷", AutoSize = true, Padding = new Padding(2, 0, 2, 0) });
        BrushSizeCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 48,
            Font = ManagerUiStyle.UiFont,
            Margin = new Padding(0, 0, 4, 0),
        };
        BrushSizeCombo.Items.AddRange(new object[] { "1", "3", "5" });
        BrushSizeCombo.SelectedIndex = 0;
        BrushSizeCombo.SelectedIndexChanged += (_, _) => BrushSizeChanged?.Invoke(this, EventArgs.Empty);
        Controls.Add(BrushSizeCombo);

        SyncTerrainControls();
        SetActionState(projectOpen: false, canUndo: false, canRedo: false, editable: false);
        SetRepairState(false, 0);
    }

    /// <summary>修复按钮状态：仅当当前基底存在旧版缺 2 字节段时启用，并显示数量。</summary>
    public void SetRepairState(bool enabled, int count)
    {
        _repairButton.Enabled = enabled;
        _repairButton.Text = count > 0 ? $"修复旧版({count})" : "修复旧版";
        _buttonTips.SetToolTip(_repairButton, enabled
            ? $"存在 {count} 张旧版缺 2 字节地图段，点击补齐并重建段偏移（写前备份）。"
            : "当前工程没有旧版缺 2 字节段，无需修复；打开含旧版段的基底时自动可用。");
    }

    internal Button RepairButton => _repairButton;

    /// <summary>嵌入宿主时把「打开项目」改称「重新载入」，并允许宿主改写文案。</summary>
    public Button OpenButton => _openButton;

    public void SyncTerrainControls()
    {
        TerrainCombo.Enabled = BrushCheck.Checked;
        BrushSizeCombo.Enabled = BrushCheck.Checked;
    }

    public void SetActionState(bool projectOpen, bool canUndo, bool canRedo, bool editable)
    {
        _saveButton.Enabled = projectOpen && editable;
        _undoButton.Enabled = canUndo;
        _redoButton.Enabled = canRedo;
        _exportButton.Enabled = true;
    }

    /// <summary>把不透明度滑条设为指定值（不触发联动事件）。</summary>
    public void SetBaseMapOpacitySilently(int percent)
    {
        var clamped = Math.Clamp(percent, 0, 100);
        if (BaseMapOpacityBar.Value == clamped) return;
        _suppressOpacityEvent = true;
        try
        {
            BaseMapOpacityBar.Value = clamped;
            BaseMapOpacityLabel.Text = clamped + "%";
        }
        finally
        {
            _suppressOpacityEvent = false;
        }
    }
}
