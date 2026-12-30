using DataManager.Core.Models;
using ImageManager.App;

namespace DataManager.App;

/// <summary>
/// Selector-centred view for the 宝物特效 subpage. The selector (装备特效号)
/// is the primary key; owners, effects and actions are shown on equal-width
/// full-page tables. Details are exposed through row tooltips so that no large
/// explanatory text box occupies the bottom of the page.
/// </summary>
public sealed class EngineSelectorPanel : UserControl
{
    private readonly Label _title = new() { AutoSize = false, Dock = DockStyle.Top, Height = 30, Font = new Font(SystemFonts.MessageBoxFont!, FontStyle.Bold) };
    private readonly Label _shared = new() { Dock = DockStyle.Top, Height = 24, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    internal TabControl Views { get; } = new() { Dock = DockStyle.Fill };
    private readonly Button _bind = new() { Text = "分配所选效果", AutoSize = true };
    private readonly Button _unbind = new() { Text = "解除绑定", AutoSize = true };
    private readonly Button _value = new() { Text = "修改特效值", AutoSize = true };
    private readonly Button _ownerSelector = new() { Text = "更换宝物特效号", AutoSize = true };
    private readonly Button _name = new() { Text = "特效号改名", AutoSize = true };
    private readonly Button _suffix = new() { Text = "修改后缀", AutoSize = true };
    private readonly Button _write = new() { Text = "预览并写入", AutoSize = true };
    private readonly Button _discard = new() { Text = "放弃分配草稿", AutoSize = true };
    private readonly DataGridView _owners = CreateGrid([("宝物ID", 12f, 58), ("宝物名", 34f, 120), ("类型", 22f, 90), ("特效值", 32f, 90)]);
    private readonly DataGridView _assigned = CreateGrid([("特效行号", 10f, 86), ("特效名", 19f, 120), ("绑定类型", 12f, 91), ("宝物特效号", 12f, 100), ("特效值", 14f, 90), ("特效说明", 33f, 150)]);
    private readonly DataGridView _pool = CreateGrid([("特效行号", 10f, 86), ("特效名", 19f, 120), ("绑定类型", 12f, 91), ("宝物特效号", 12f, 100), ("特效值", 14f, 90), ("特效说明", 33f, 150)]);
    private readonly TextBox _poolSearch = new() { Width = 235, PlaceholderText = "筛选特效行号、名称或宝物" };
    private readonly ComboBox _poolKind = new() { Width = 130, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label _poolSummary = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(8, 6, 0, 0) };
    private IReadOnlyList<EngineAssignmentDisplayRow> _poolRows = [];
    private IReadOnlyDictionary<int, string> _selectorNames = new Dictionary<int, string>();
    private bool _binding;
    private bool _canBind;
    private bool _hasPending;

    public EngineSelectorPanel()
    {
        Dock = DockStyle.Fill;
        Padding = new Padding(2, 4, 2, 0);

        var bindings = new TabPage("效果绑定");
        var gear = new TabPage("关联宝物");
        Views.TabPages.AddRange([bindings, gear]);
        var ownersBox = EngineLayout.Section(_owners, EngineLayout.Bar(
            new Label { Text = "特效值按宝物单独设置" }, _value, _ownerSelector));
        gear.Controls.Add(ownersBox);
        var assignedBox = EngineLayout.Section(_assigned, EngineLayout.Bar(
            new Label { Text = "已绑定特效" }, _name, _suffix, _unbind));
        _poolKind.Items.AddRange(["全部", "调用点型", "静态数值型", "只读/未定位", "原生能力"]);
        _poolKind.SelectedIndex = 0;
        var poolBox = EngineLayout.Section(_pool, EngineLayout.Bar(_poolSearch, _poolKind, _poolSummary, _bind));
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
        body.Controls.Add(assignedBox, 0, 0);
        body.Controls.Add(poolBox, 0, 1);
        bindings.Controls.Add(body);
        Controls.Add(Views);
        Controls.Add(EngineLayout.Bar(_title, _shared, _write, _discard));
        _poolSummary.AutoEllipsis = true;
        _poolSummary.MaximumSize = new Size(210, 0);
        _shared.AutoSize = true;
        _shared.ForeColor = Color.DimGray;

        _bind.Click += (_, _) => { if (Selected(_pool) is { Selectable: true } row) BindRequested?.Invoke(this, new(row)); };
        _unbind.Click += (_, _) => { if (Selected(_assigned) is { Selectable: true } row) UnbindRequested?.Invoke(this, new(row)); };
        _value.Click += (_, _) => { if (Selected(_owners) is { CanEditValue: true } row) ValueRequested?.Invoke(this, new(row)); };
        _ownerSelector.Click += (_, _) => { if (Selected(_owners) is { Selectable: true } row) OwnerSelectorRequested?.Invoke(this, new(row)); };
        _name.Click += (_, _) => NameEditRequested?.Invoke(this, EventArgs.Empty);
        _suffix.Click += (_, _) => SuffixEditRequested?.Invoke(this, EventArgs.Empty);
        _write.Click += (_, _) => CommitRequested?.Invoke(this, EventArgs.Empty);
        _discard.Click += (_, _) => DiscardRequested?.Invoke(this, EventArgs.Empty);

        _assigned.SelectionChanged += (_, _) => RefreshCommands();
        _pool.SelectionChanged += (_, _) => RefreshCommands();
        _poolSearch.TextChanged += (_, _) => ApplyPoolFilter();
        _poolKind.SelectedIndexChanged += (_, _) => ApplyPoolFilter();
        _owners.SelectionChanged += (_, _) =>
        {
            RefreshCommands();
            if (!_binding && Selected(_owners) is { } row) OwnerSelected?.Invoke(this, new(row));
        };
        _pool.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _pool.Rows[e.RowIndex].Tag is EngineAssignmentDisplayRow { Selectable: true } row)
                BindRequested?.Invoke(this, new(row));
        };
        _owners.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && _owners.Rows[e.RowIndex].Tag is EngineAssignmentDisplayRow { CanEditValue: true } row)
                ValueRequested?.Invoke(this, new(row));
        };
        RefreshCommands();
    }

    public event EventHandler<EngineAssignmentRowEventArgs>? BindRequested;
    public event EventHandler<EngineAssignmentRowEventArgs>? UnbindRequested;
    public event EventHandler<EngineAssignmentRowEventArgs>? ValueRequested;
    public event EventHandler<EngineAssignmentRowEventArgs>? OwnerSelectorRequested;
    public event EventHandler? NameEditRequested;
    public event EventHandler? SuffixEditRequested;
    public event EventHandler? CommitRequested;
    public event EventHandler? DiscardRequested;
    public event EventHandler<EngineAssignmentRowEventArgs>? OwnerSelected;

    public string SharedForSmokeTest => _shared.Text;
    internal DataGridView OwnersGridForSmokeTest => _owners;
    internal DataGridView AssignedGridForSmokeTest => _assigned;
    internal DataGridView PoolGridForSmokeTest => _pool;
    internal TextBox PoolSearchForSmokeTest => _poolSearch;
    internal ComboBox PoolKindForSmokeTest => _poolKind;
    internal Label PoolSummaryForSmokeTest => _poolSummary;

    public void BindEntity(string title, string shared,
        IReadOnlyList<EngineAssignmentDisplayRow> owners,
        IReadOnlyList<EngineAssignmentDisplayRow> assigned,
        IReadOnlyList<EngineAssignmentDisplayRow> pool,
        bool canBind, bool canEditName, bool hasPending,
        IReadOnlyDictionary<int, string>? selectorNames = null, bool canEditSuffix = false)
    {
        _binding = true;
        try
        {
            _title.Text = title;
            _shared.Text = shared;
            Views.TabPages[1].Text = $"关联宝物（{owners.Count}）";
            var selectedOwner = Selected(_owners)?.SelectionKey;
            _canBind = canBind;
            _hasPending = hasPending;
            _selectorNames = selectorNames ?? new Dictionary<int, string>();
            FillRows(_owners, owners);
            FillRows(_assigned, assigned);
            _poolRows = pool;
            ApplyPoolFilter();
            SelectFirst(_owners);
            if (selectedOwner != null)
                foreach (DataGridViewRow candidate in _owners.Rows)
                    if (candidate.Tag is EngineAssignmentDisplayRow entry && entry.SelectionKey == selectedOwner)
                    {
                        _owners.CurrentCell = candidate.Cells[0];
                        candidate.Selected = true;
                        break;
                    }
            SelectFirst(_assigned);
            _name.Enabled = canEditName;
            _suffix.Enabled = canEditSuffix && canBind;
        }
        finally { _binding = false; }
        RefreshCommands();
    }

    public void ShowEmpty(string message)
    {
        _binding = true;
        try
        {
            _shared.Text = string.Empty;
            _title.Text = message;
            Views.TabPages[1].Text = "关联宝物";
            _owners.Rows.Clear();
            _assigned.Rows.Clear();
            _pool.Rows.Clear();
            _poolRows = [];
            _poolSummary.Text = "匹配 0/0";
            _canBind = false;
            _hasPending = false;
            foreach (var button in new[] { _bind, _unbind, _value, _ownerSelector, _name, _suffix, _write, _discard }) button.Enabled = false;
        }
        finally { _binding = false; }
    }

    private void RefreshCommands()
    {
        var owner = Selected(_owners);
        var assigned = Selected(_assigned);
        var pool = Selected(_pool);
        _unbind.Enabled = assigned is { Selectable: true } && assigned.BindingType != "静态数值型";
        _value.Enabled = owner is { CanEditValue: true };
        _ownerSelector.Enabled = owner is { Selectable: true };
        _bind.Enabled = _canBind && pool is { Selectable: true };
        _write.Enabled = _hasPending;
        _discard.Enabled = _hasPending;
    }

    private void ApplyPoolFilter()
    {
        if (_poolRows.Count == 0 && _pool.Rows.Count == 0)
        {
            _poolSummary.Text = "匹配 0/0";
            return;
        }
        var query = _poolSearch.Text.Trim();
        var kind = _poolKind.SelectedItem?.ToString() ?? "全部";
        var rows = _poolRows.Where(row => MatchesKind(row, kind) &&
            (query.Length == 0 || (row.SearchText + " " + row.Name + " " + row.Number + " " + row.SelectorText)
                .Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
        FillRows(_pool, rows);
        _poolSummary.Text = rows.Length == 0 && query.Length > 0
            ? (_selectorNames.FirstOrDefault(pair => pair.Value.Contains(query, StringComparison.OrdinalIgnoreCase)) is var nameSlot && nameSlot.Value != null
                ? $"匹配 0/{_poolRows.Count}；名称属于名称槽 0x{nameSlot.Key:X2}：{nameSlot.Value}"
                : $"匹配 0/{_poolRows.Count}（仅名称槽匹配时请查看左栏）")
            : $"匹配 {rows.Length}/{_poolRows.Count}";
        SelectFirst(_pool, preferSelectable: true);
        RefreshCommands();
    }

    private static bool MatchesKind(EngineAssignmentDisplayRow row, string kind) => kind switch
    {
        "调用点型" => row.BindingType == "调用点型" && row.Selectable,
        "静态数值型" => row.BindingType == "静态数值型",
        "只读/未定位" => !row.Selectable && row.BindingType is not ("原生HP" or "原生MP"),
        "原生能力" => row.BindingType is "原生HP" or "原生MP",
        _ => true
    };

    private static EngineAssignmentDisplayRow? Selected(DataGridView grid)
        => grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].Tag as EngineAssignmentDisplayRow : null;

    private static void SelectFirst(DataGridView grid, bool preferSelectable = false)
    {
        grid.ClearSelection();
        if (grid.Rows.Count == 0) { grid.CurrentCell = null; return; }
        var rows = grid.Rows.Cast<DataGridViewRow>().ToArray();
        var target = preferSelectable
            ? rows.FirstOrDefault(row => row.Tag is EngineAssignmentDisplayRow { Selectable: true }) ?? rows[0]
            : rows[0];
        target.Selected = true;
        grid.CurrentCell = target.Cells[0];
    }

    private static void FillRows(DataGridView grid, IReadOnlyList<EngineAssignmentDisplayRow> rows)
    {
        grid.SuspendLayout();
        try
        {
            grid.Rows.Clear();
            foreach (var item in rows)
            {
                var index = grid.Columns.Count == 4
                    ? grid.Rows.Add(item.Number, item.Name, item.Description, item.Value)
                    : grid.Rows.Add(item.Number, item.Name, item.BindingType, item.SelectorText, item.Value, item.Description);
                var row = grid.Rows[index];
                row.Tag = item;
                if (!item.Selectable) row.DefaultCellStyle.ForeColor = Color.Gray;
                foreach (DataGridViewCell cell in row.Cells) cell.ToolTipText = item.Details;
            }
        }
        finally { grid.ResumeLayout(); }
    }

    private static DataGridView CreateGrid((string Header, float Weight, int Minimum)[] columns)
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        };
        foreach (var column in columns)
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = column.Header,
                Name = column.Header,
                FillWeight = column.Weight,
                MinimumWidth = column.Minimum,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
        grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders;
        SelectionAppearance.Configure(grid);
        return grid;
    }
}
