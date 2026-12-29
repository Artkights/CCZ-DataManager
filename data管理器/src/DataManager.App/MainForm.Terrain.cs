using System.Drawing;
using System.Windows.Forms;
using Ccz.ManagerUi;
using TerrainMapManager.App;

namespace DataManager.App;

/// <summary>「地形设定」模块：把战场地形编辑器整页嵌入，左栏复用 _entityList 列出全部编号。</summary>
public sealed partial class MainForm
{
    private const string TerrainTabKey = "__terrain";

    private readonly Panel _terrainHost = new() { Dock = DockStyle.Fill, Visible = false };
    private TerrainEditorPanel? _terrainEditor;
    private bool _refreshingTerrainList;

    private bool IsTerrainTab => _moduleTabs.SelectedTab?.Tag as string == TerrainTabKey;

    private void InitializeTerrainEditor()
    {
        _entityList.DrawItem += DrawTerrainItem;
    }

    private void EnsureTerrainEditor()
    {
        if (_terrainEditor != null) return;
        _terrainEditor = new TerrainEditorPanel { Dock = DockStyle.Fill };
        _terrainHost.Controls.Add(_terrainEditor);
        _terrainEditor.Host = new WinFormsTerrainEditorHost(() => this);
        _terrainEditor.SlotsChanged += (_, _) =>
        {
            if (!IsHandleCreated || IsDisposed) return;
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                if (IsTerrainTab) RefreshTerrainList();
                RefreshDirtyState();
            }));
        };
        _terrainEditor.PendingChanged += (_, _) => RefreshDirtyState();
        _terrainEditor.StatusChanged += (_, text) => SetStatus(text);
        LoadTerrainWorkspace();
    }

    private void LoadTerrainWorkspace()
    {
        if (_terrainEditor == null || string.IsNullOrWhiteSpace(_workspace.RootPath)) return;
        _terrainEditor.BindProject(_workspace.RootPath, Path.Combine(_workspace.RootPath, "notes"),
            _workspace.ActiveProfile.ProfileId);
    }

    private void ReleaseTerrainWorkspace() => _terrainEditor?.ReleaseProject();

    /// <summary>进入地形设定：不折叠左栏，左栏改为自绘列出全部槽位与孤儿底图。</summary>
    private void ShowTerrainView()
    {
        EnsureTerrainEditor();
        _businessKind = null;
        _resourceModule = false;
        _currentModule = null;
        _currentDocument = null;
        _businessEditor.Visible = false;
        _imageEditor.Visible = false;
        _grid.Visible = false;
        _gridBudget.Visible = false;
        _historyFilter.Visible = false;
        _quickLookup.Visible = false;
        _emptyQueryLabel.Visible = false;
        _tableSelector.BeginUpdate();
        try { _tableSelector.Items.Clear(); }
        finally { _tableSelector.EndUpdate(); }
        _tableSelector.Enabled = false;
        if (_navigationSplit != null) _navigationSplit.Panel1Collapsed = false;

        _terrainHost.Visible = true;
        _terrainHost.BringToFront();
        _entityList.DrawMode = DrawMode.OwnerDrawFixed;
        _entityList.ItemHeight = TerrainListStyle.ComputeRowHeight(_entityList.Font, _entityList.DeviceDpi);
        RefreshTerrainList();

        SetStatus(_terrainEditor!.HasProject
            ? "地形设定：左栏列出全部 Hexzmap 槽位与孤儿底图；保存只改地形格，替换底图/修复地形槽各自先备份。"
            : "尚未打开工程：地形设定需要 hexzmap.e5 与 map 目录。");
        RefreshDirtyState();
    }

    private void RefreshTerrainList()
    {
        if (!IsTerrainTab) return;

        if (_terrainEditor == null) return;
        var target = _terrainEditor.SelectedSlot;
        var previousKey = target?.SortKey ?? (_entityList.SelectedItem as TerrainChoice)?.Slot.SortKey;
        var previousOrphan = target?.IsOrphan ?? (_entityList.SelectedItem as TerrainChoice)?.Slot.IsOrphan ?? false;

        _refreshingTerrainList = true;
        _entityList.BeginUpdate();
        try
        {
            _entityList.Items.Clear();
            foreach (var slot in _terrainEditor.Slots)
                _entityList.Items.Add(new TerrainChoice(slot));

            if (_entityList.Items.Count > 0)
            {
                var index = 0;
                if (previousKey is { } key)
                {
                    for (var i = 0; i < _entityList.Items.Count; i++)
                    {
                        if (_entityList.Items[i] is not TerrainChoice choice) continue;
                        if (choice.Slot.SortKey == key && choice.Slot.IsOrphan == previousOrphan) { index = i; break; }
                    }
                }
                _entityList.SelectedIndex = index;
            }
        }
        finally
        {
            _entityList.EndUpdate();
            _refreshingTerrainList = false;
        }

        _entityList.Invalidate();
    }

    private void DrawTerrainItem(object? sender, DrawItemEventArgs e)
    {
        if (!IsTerrainTab || e.Index < 0 || e.Index >= _entityList.Items.Count) return;
        if (_entityList.Items[e.Index] is not TerrainChoice choice)
        {
            using (var plain = new SolidBrush(SystemColors.Window))
                e.Graphics.FillRectangle(plain, e.Bounds);
            TextRenderer.DrawText(e.Graphics, _entityList.Items[e.Index]?.ToString() ?? string.Empty,
                _entityList.Font, e.Bounds, SystemColors.ControlText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            return;
        }

        var selected = (e.State & DrawItemState.Selected) != 0;
        using (var background = new SolidBrush(selected ? SystemColors.Highlight : ManagerUiPalette.Surface))
            e.Graphics.FillRectangle(background, e.Bounds);

        var text = TerrainListStyle.BuildLabel(choice.Slot);
        var color = TerrainListStyle.GetColor(choice.Slot, selected);
        var bounds = new Rectangle(e.Bounds.Left + 6, e.Bounds.Top,
            Math.Max(0, e.Bounds.Width - 12), e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, text, _entityList.Font, bounds, color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        e.DrawFocusRectangle();
    }

    /// <summary>左栏地形条目提示：状态说明 + 段信息 + 可执行动作。</summary>
    private string? TerrainTooltip(TerrainChoice choice) => TerrainListStyle.BuildTooltip(choice.Slot);

    private sealed record TerrainChoice(TerrainSlotView Slot)
    {
        public override string ToString() => TerrainListStyle.BuildLabel(Slot);
    }
}
