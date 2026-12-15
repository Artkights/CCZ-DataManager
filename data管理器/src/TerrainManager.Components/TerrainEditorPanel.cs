using System.Drawing;
using System.Windows.Forms;
using TerrainMapManager.Core;
using TerrainMapManager.Models;

namespace TerrainMapManager.App;

/// <summary>
/// 战场地形编辑面板：左侧列表由宿主提供（data管理器 复用 _entityList），
/// 本面板负责工具栏 / 画布 / 图例 / 状态栏，以及底图替换与地形槽修复。
/// 原有地形编辑行为（画笔、撤销、草稿、写回、旧版修复、导出 PNG）保持不变。
/// </summary>
public sealed class TerrainEditorPanel : Panel
{
    private const string OfflineHint = "尚未打开工程：地形设定需要 hexzmap.e5 与 map 目录。";

    private readonly ToolbarView _toolbar = new();
    private readonly TerrainCanvas _canvas = new();
    private readonly LegendPane _legend = new();
    private readonly StatusStrip _status = new();
    private readonly ToolStripStatusLabel _stateLabel = new();
    private readonly ToolStripStatusLabel _coordLabel = new();
    private readonly ToolStripStatusLabel _terrainLabel = new();
    private readonly ToolStripStatusLabel _zoomLabel = new();
    private readonly FlowLayoutPanel _actionBar = new();
    private readonly Button _replaceBaseMapButton;
    private readonly Button _repairSlotButton;
    private readonly Button _reloadButton;
    private readonly Label _actionHint;
    private readonly UndoRedoStack _undo = new();

    private readonly Dictionary<string, (byte[] Cells, byte[] Baseline)> _openDrafts = new(StringComparer.OrdinalIgnoreCase);
    private readonly TerrainDraftStore _draftStore = new();
    private readonly ReadOnlyBaseMapSource _baseMaps = new();
    private readonly TerrainSlotCatalog _slotCatalog = new();
    private readonly MapBaseImageService _baseMapService = new();
    private readonly TerrainSlotRepairService _repairService = new();
    private readonly HexWriteTransaction _writer;
    private readonly System.Windows.Forms.Timer _draftTimer = new() { Interval = 800 };

    private string? _gameRoot;
    private string? _boundRoot;
    private string? _boundNotesRoot;
    private string? _boundProfileId;
    private string? _mapDir;
    private string? _notesRoot;
    private string? _profileName;
    private string? _hexPath;
    private byte[]? _hexBytes;
    private IReadOnlyList<HexDirectoryEntry> _entries = Array.Empty<HexDirectoryEntry>();
    private IReadOnlyList<TerrainSlotView> _slots = Array.Empty<TerrainSlotView>();
    private TerrainSlotView? _selectedView;
    private string _draftTimerMapId = string.Empty;
    private bool _draftErrorShown;
    private bool _lastPending;

    public TerrainEditorPanel()
    {
        _writer = new HexWriteTransaction(_baseMaps);
        Font = ManagerUiStyle.UiFont;
        Dock = DockStyle.Fill;

        _replaceBaseMapButton = ManagerUiStyle.CreateButton("替换底图", (_, _) => ReplaceBaseMap());
        _replaceBaseMapButton.Margin = new Padding(8, 4, 6, 0);
        _repairSlotButton = ManagerUiStyle.CreateButton("修复地形槽", (_, _) => RepairSlot());
        _repairSlotButton.Margin = new Padding(0, 4, 6, 0);
        _reloadButton = ManagerUiStyle.CreateButton("重新载入", (_, _) => ReloadCatalog());
        _reloadButton.Margin = new Padding(0, 4, 8, 0);
        _actionHint = new Label
        {
            AutoSize = true,
            Margin = new Padding(8, 9, 0, 0),
            ForeColor = Color.DimGray,
            Text = "选择左侧地图后，可替换/新增底图；孤儿底图可修复地形槽。",
        };
        _actionBar.Dock = DockStyle.Top;
        _actionBar.Height = 32;
        _actionBar.WrapContents = false;
        _actionBar.AutoScroll = true;
        _actionBar.BackColor = ManagerUiStyle.ToolbarColor;
        _actionBar.Controls.AddRange([_replaceBaseMapButton, _repairSlotButton, _reloadButton, _actionHint]);

        BuildLayout();
        WireEvents();
        _canvas.SetBaseMapOpacity(_toolbar.BaseMapOpacityBar.Value);
        UpdateState();
    }

    public ITerrainEditorHost Host { get; set; } = new WinFormsTerrainEditorHost(() => null);

    public bool HasProject => _gameRoot is not null;
    public string? RootPath => _gameRoot;
    public string? HexPath => _hexPath;
    public int HexLength => _hexBytes?.Length ?? 0;
    public IReadOnlyList<TerrainSlotView> Slots => _slots;
    public TerrainSlotView? SelectedSlot => _selectedView;

    public bool HasPendingChanges => _canvas.IsDirty || _openDrafts.Values
        .Any(value => !value.Cells.AsSpan().SequenceEqual(value.Baseline));

    public event EventHandler? SlotsChanged;
    public event EventHandler? PendingChanged;
    public event EventHandler<string>? StatusChanged;

    // ---- 布局与事件 ----

    private void BuildLayout()
    {
        _stateLabel.Spring = true;
        _stateLabel.TextAlign = ContentAlignment.MiddleLeft;
        _status.Items.AddRange(new ToolStripItem[]
        {
            _stateLabel,
            new ToolStripSeparator(),
            _coordLabel,
            new ToolStripSeparator(),
            _terrainLabel,
            new ToolStripSeparator(),
            _zoomLabel,
        });

        Controls.Add(_status);
        Controls.Add(_canvas);
        Controls.Add(_legend);
        Controls.Add(_toolbar);
        Controls.Add(_actionBar);

        _canvas.BindUndoStack(_undo);
        _toolbar.OpenButton.Text = "重新载入";
    }

    private void WireEvents()
    {
        _toolbar.OpenRequested += (_, _) => ReloadCatalog();
        _toolbar.SaveRequested += (_, _) => SaveCurrent();
        _toolbar.UndoRequested += (_, _) => { _canvas.UndoLast(); UpdateState(); };
        _toolbar.RedoRequested += (_, _) => { _canvas.RedoLast(); UpdateState(); };
        _toolbar.ExportRequested += (_, _) => ExportPng();

        _toolbar.BaseMapOpacityChanged += (_, _) => _canvas.SetBaseMapOpacity(_toolbar.BaseMapOpacityBar.Value);
        _toolbar.GridCheck.CheckedChanged += (_, _) => _canvas.SetGridVisible(_toolbar.GridCheck.Checked);
        _toolbar.BrushCheck.CheckedChanged += (_, _) =>
        {
            _canvas.SetBrushMode(_toolbar.BrushCheck.Checked);
            UpdateTerrainReadiness();
            if (_toolbar.BrushCheck.Checked && _toolbar.BaseMapOpacityBar.Value == 100)
            {
                _toolbar.SetBaseMapOpacitySilently(0);
                _canvas.SetBaseMapOpacity(0);
                _stateLabel.Text = "画笔模式已切为纯地形视图（不透明度 0%）";
                _stateLabel.ForeColor = ManagerUiStyle.SavedColor;
            }
        };
        _toolbar.TerrainSelectionChanged += (_, _) => ApplyBrushSelection();
        _toolbar.BrushSizeChanged += (_, _) => _canvas.SetBrushSize(_toolbar.BrushSize);
        _toolbar.RepairRequested += (_, _) => RepairLegacySegments();

        _legend.TerrainPicked += (_, _) =>
        {
            if (_legend.SelectedIndex < 0) return;
            _toolbar.BrushCheck.Checked = true;
            _toolbar.TerrainCombo.SelectedIndex = _legend.SelectedIndex;
        };
        _canvas.DocumentChanged += (_, _) =>
        {
            UpdateState();
            ScheduleAutosave();
        };
        _canvas.HoverCellChanged += (_, cell) =>
        {
            _coordLabel.Text = cell is { } c ? $"X: {c.X}  Y: {c.Y}" : "X:—  Y:—";
            if (cell is { } cc && _canvas.Slot is { } slot && cc.Y * slot.GridWidth + cc.X < _canvas.Cells.Length)
                _terrainLabel.Text = $"地形 {TerrainPalette.NameOf(_canvas.Cells[cc.Y * slot.GridWidth + cc.X])}";
        };
        _canvas.ViewChanged += (_, _) => _zoomLabel.Text = $"缩放 {_canvas.ZoomPercentText}";

        _draftTimer.Tick += (_, _) => FlushAutosave();
    }

    // ---- 工程绑定 ----

    /// <summary>绑定工程。interactive=false 用于随工程自动挂载，缺少地形文件时只更新状态不弹窗。</summary>
    public void BindProject(string root, string? notesRoot, string? profileId, bool interactive = false)
    {
        void Report(string message, bool error = false)
        {
            if (interactive)
            {
                if (error) Host.Error("地形设定", message);
                else Host.Warn("地形设定", message);
            }
            else
            {
                _stateLabel.Text = message;
                _stateLabel.ForeColor = error ? ManagerUiStyle.ReadOnlyColor : ManagerUiStyle.WarningColor;
                StatusChanged?.Invoke(this, message);
            }
        }

        if (string.IsNullOrWhiteSpace(root))
        {
            Report("未提供工程目录，无法载入地形图。");
            return;
        }

        var fullRoot = Path.GetFullPath(root);
        _boundRoot = fullRoot;
        _boundNotesRoot = notesRoot;
        _boundProfileId = profileId;
        var hexPath = FindHexzmap(fullRoot);
        if (hexPath is null)
        {
            Report("该工程未找到 hexzmap.e5（根目录或 E5 子目录），地形设定不可用。");
            return;
        }

        var mapDir = FindMapDirectory(fullRoot);
        if (mapDir is null)
        {
            Report("该工程未找到 map 目录（Mxxx.JPG 战场底图所在目录），地形设定不可用。");
            return;
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(hexPath);
        }
        catch (Exception ex)
        {
            Report("载入地形图失败：" + ex.Message, error: true);
            return;
        }

        if (!HexContainerReader.IsLsMagic(bytes))
        {
            Report("hexzmap.e5 魔数不是 Ls12/Ls11/Ls10，格式不受支持。");
            return;
        }

        FlushCurrentDraft();

        _gameRoot = fullRoot;
        _hexPath = Path.GetFullPath(hexPath);
        _mapDir = mapDir;
        _notesRoot = string.IsNullOrWhiteSpace(notesRoot) ? Path.Combine(fullRoot, "notes") : notesRoot;
        _profileName = string.IsNullOrWhiteSpace(profileId)
            ? new DirectoryInfo(fullRoot).Name
            : profileId;
        _hexBytes = bytes;
        _entries = HexContainerReader.ParseDirectory(bytes);
        _openDrafts.Clear();
        _undo.Clear();
        _draftErrorShown = false;
        _selectedView = null;

        _baseMaps.RegisterDirectory(_mapDir);
        _slots = _slotCatalog.Build(_baseMaps, _mapDir, _entries, bytes);

        UpdateRepairState();
        UpdateState();
        UpdateTerrainReadiness();
        RaiseSlotsChanged();

        if (_slots.Count > 0) SelectSlot(_slots[0]);
        else
        {
            _canvas.ClearSlot();
            UpdateState();
        }
    }

    public void ReleaseProject()
    {
        _draftTimer.Stop();
        FlushCurrentDraft();
        _gameRoot = null;
        _boundRoot = null;
        _boundNotesRoot = null;
        _boundProfileId = null;
        _mapDir = null;
        _hexPath = null;
        _hexBytes = null;
        _entries = Array.Empty<HexDirectoryEntry>();
        _slots = Array.Empty<TerrainSlotView>();
        _selectedView = null;
        _openDrafts.Clear();
        _undo.Clear();
        _canvas.ClearSlot();
        UpdateState();
        RaiseSlotsChanged();
    }

    public void ReloadCatalog() => ReloadCatalog(_selectedView?.SortKey);

    public void ReloadCatalog(int? preserveSortKey)
    {
        if (_hexPath is null || _mapDir is null)
        {
            // 首次挂载时未找到地形文件，允许用户补齐后点“重新载入”再试一次（此时才弹窗）。
            if (_boundRoot is not null) BindProject(_boundRoot, _boundNotesRoot, _boundProfileId, interactive: true);
            else UpdateState();
            return;
        }

        FlushCurrentDraft();

        try
        {
            var bytes = File.ReadAllBytes(_hexPath);
            _hexBytes = bytes;
            _entries = HexContainerReader.ParseDirectory(bytes);
            _baseMaps.RegisterDirectory(_mapDir);
            _slots = _slotCatalog.Build(_baseMaps, _mapDir, _entries, bytes);
        }
        catch (Exception ex)
        {
            Host.Error("重新载入失败", ex.Message);
            return;
        }

        _openDrafts.Clear();
        _undo.Clear();
        _selectedView = null;

        var key = preserveSortKey ?? 0;
        var next = _slots.FirstOrDefault(view => view.SortKey == key)
                   ?? _slots.FirstOrDefault(view => view.SortKey == 0)
                   ?? _slots.FirstOrDefault();

        UpdateRepairState();
        RaiseSlotsChanged();

        if (next is not null) SelectSlot(next);
        else
        {
            _canvas.ClearSlot();
            UpdateState();
        }
    }

    public void RefreshListStates()
    {
        UpdateRepairState();
        UpdateState();
    }

    // ---- 选号与加载 ----

    public bool SelectSlot(int directoryIndex)
    {
        var view = _slots.FirstOrDefault(item => !item.IsOrphan && item.DirectoryIndex == directoryIndex);
        return view is not null && SelectSlot(view);
    }

    public bool SelectSlot(TerrainSlotView view)
    {
        if (view is null || _hexBytes is null) return false;
        if (_selectedView is not null &&
            _selectedView.SortKey == view.SortKey && _selectedView.IsOrphan == view.IsOrphan)
            return true;

        _selectedView = view;
        LoadSlot(view);
        return true;
    }

    private void LoadSlot(TerrainSlotView view)
    {
        if (_hexBytes is null) return;

        StashCurrentToDrafts();
        var previous = _canvas.Slot;
        if (previous is not null && previous.CanEdit && _canvas.IsDirty &&
            !previous.MapId.Equals(view.MapId, StringComparison.OrdinalIgnoreCase))
            PersistDraft(previous.MapId, _canvas.Cells, _canvas.Baseline);

        _draftTimer.Stop();
        _undo.Clear();

        if (!view.HasGeometry)
        {
            _canvas.ClearSlot();
            UpdateState();
            UpdateTerrainReadiness();
            return;
        }

        if (!_openDrafts.TryGetValue(view.MapId, out var data))
        {
            byte[] committed;
            if (view.IsOrphan)
            {
                committed = new byte[view.CellCount];
            }
            else if (view.Slot.CanPreview && view.DirectoryIndex >= 0 && view.DirectoryIndex < _entries.Count)
            {
                committed = HexSegmentCodec.ReadCells(_hexBytes, _entries[view.DirectoryIndex],
                    view.GridWidth, view.GridHeight).Cells;
            }
            else
            {
                committed = new byte[view.CellCount];
            }

            if (committed.Length != view.CellCount)
                committed = new byte[view.CellCount];

            var cells = (byte[])committed.Clone();
            var draft = _draftStore.LoadDraft(_notesRoot!, _profileName!, view.MapId);
            if (draft is not null && draft.Cells.Length == view.CellCount)
                cells = (byte[])draft.Cells.Clone();

            data = (cells, (byte[])committed.Clone());
            _openDrafts[view.MapId] = data;
        }

        _canvas.LoadMap(view.Slot, data.Cells, data.Baseline, view.BaseMapPath, fit: true);
        ApplyBrushSelection();
        UpdateState();
        UpdateTerrainReadiness();
    }

    private void ApplyBrushSelection()
    {
        var id = _toolbar.SelectedTerrainId;
        _canvas.SetBrushTerrain(id);
        _canvas.SetBrushSize(_toolbar.BrushSize);
        _legend.Select(id);
        _terrainLabel.Text = $"画笔：{TerrainPalette.NameOf(id)}";
    }

    // ---- 保存写回 ----

    public bool SaveCurrent()
    {
        var view = _selectedView;
        var slot = _canvas.Slot;
        if (slot is null || view is null || _hexPath is null || _gameRoot is null)
        {
            Host.Info("地形设定", OfflineHint);
            return false;
        }

        if (view.IsOrphan || !slot.CanEdit)
        {
            Host.Warn("地形设定", view.IsOrphan
                ? $"{view.MapId} 只有底图、没有地形槽，不能写回地形格。请先「修复地形槽」。"
                : $"地形图 {slot.MapId} 当前只读，不能写回。");
            return false;
        }

        _draftTimer.Stop();

        var draft = new TerrainDraft
        {
            MapId = slot.MapId,
            GridWidth = slot.GridWidth,
            GridHeight = slot.GridHeight,
            PrefixW = slot.PrefixW,
            PrefixH = slot.PrefixH,
            OriginalCells = (byte[])_canvas.Baseline.Clone(),
            Cells = (byte[])_canvas.Cells.Clone(),
            Binding = BuildBinding(slot),
        };

        try
        {
            _draftStore.SaveDraft(_notesRoot!, _profileName!, draft);
        }
        catch (Exception ex)
        {
            ShowDraftErrorOnce(ex);
        }

        try
        {
            var report = _writer.Commit(new HexWriteTransaction.SaveRequest
            {
                HexFilePath = _hexPath,
                Slot = slot,
                NewCells = _canvas.Cells,
                Binding = draft.Binding,
                NotesRoot = _notesRoot!,
                ProfileName = _profileName!,
            });

            _canvas.MarkSaved();
            _undo.Clear();
            _hexBytes = File.ReadAllBytes(_hexPath);
            _openDrafts[slot.MapId] = ((byte[])_canvas.Cells.Clone(), (byte[])_canvas.Baseline.Clone());
            UpdateState();
            Host.Info("保存成功",
                $"地形图 {slot.MapId} 已保存。改动 {report.ChangedCells} 格 / {report.ChangedBytes} 字节。\n备份：{report.BackupPath}");
            return true;
        }
        catch (Exception ex)
        {
            Host.Error("写回失败", ex.Message);
            return false;
        }
    }

    private static TerrainBinding BuildBinding(TerrainMapInfo slot) => new()
    {
        MapId = slot.MapId,
        DirectoryEntryIndex = slot.DirectoryIndex,
        Width = slot.GridWidth,
        Height = slot.GridHeight,
        Source = TerrainBindingSource.ExactMapNumber,
        Evidence = "地图编号与 Hexzmap 目录项索引一致（index = LogicalId）。",
    };

    private void ExportPng()
    {
        var slot = _canvas.Slot;
        if (slot is null || slot.GridWidth <= 0) return;
        var path = Host.PickPngSavePath($"{slot.MapId}_terrain.png");
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            using var bitmap = HexTerrainPainter.RenderCells(_canvas.Cells, slot.GridWidth, slot.GridHeight);
            bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            Host.Info("导出完成", "已导出 PNG：" + path);
        }
        catch (Exception ex)
        {
            Host.Error("导出失败", ex.Message);
        }
    }

    // ---- 替换 / 新增底图 ----

    private void ReplaceBaseMap()
    {
        var view = _selectedView;
        if (view is null || _gameRoot is null || _mapDir is null)
        {
            Host.Info("地形设定", OfflineHint);
            return;
        }

        if (!view.CanReplaceBaseMap)
        {
            Host.Warn("替换底图", $"{view.MapId} 的地形网格不可推导，无法确定底图画布尺寸。");
            return;
        }

        var source = Host.PickImageFile($"选择 {view.MapId} 的新底图");
        if (string.IsNullOrWhiteSpace(source)) return;

        MapBaseImageService.Plan plan;
        try
        {
            var mapNumber = view.IsOrphan ? view.SortKey : view.DirectoryIndex;
            plan = _baseMapService.Build(_mapDir, mapNumber, view.GridWidth, view.GridHeight, source);
        }
        catch (Exception ex)
        {
            Host.Error("替换底图失败", ex.Message);
            return;
        }

        var confirm =
            $"目标：{plan.TargetPath}\n" +
            $"动作：{(plan.Creates ? "新建底图" : "覆盖已有底图（写前备份 .bak）")}\n" +
            $"画布：{plan.OutputSize.Width} × {plan.OutputSize.Height}" +
            $"（{plan.GridWidth}×{plan.GridHeight} 格 × 48 px）\n" +
            $"源图：{plan.SourceSize.Width} × {plan.SourceSize.Height} → 拉伸铺满、黑底、编码 JPG\n\n是否继续？";
        if (!Host.Confirm("替换底图", confirm)) return;

        try
        {
            var result = _baseMapService.Commit(plan, _notesRoot);
            var mapNumber = view.IsOrphan ? view.SortKey : view.DirectoryIndex;
            _stateLabel.Text = $"底图已写入：{Path.GetFileName(result.TargetPath)}（{result.OutputSize.Width}×{result.OutputSize.Height}）" +
                               (result.BackupPath is null ? "" : $"；备份 {Path.GetFileName(result.BackupPath)}");
            _stateLabel.ForeColor = ManagerUiStyle.SavedColor;
            ReloadCatalog(mapNumber);
        }
        catch (Exception ex)
        {
            Host.Error("替换底图失败", ex.Message);
        }
    }

    // ---- 修复地形槽（孤儿底图） ----

    private void RepairSlot()
    {
        var view = _selectedView;
        if (view is null || !view.IsOrphan || _hexPath is null || _hexBytes is null || _gameRoot is null || _mapDir is null)
        {
            Host.Info("地形设定", "请先选中一个标有「无地形槽」的孤儿底图。");
            return;
        }

        if (!view.CanAppendSlot)
        {
            Host.Warn("修复地形槽",
                $"{view.MapId} 的底图尺寸 {view.BasePixelWidth}×{view.BasePixelHeight} 不是 48 的整数倍，无法据此生成地形网格。");
            return;
        }

        TerrainSlotRepairService.Plan plan;
        try
        {
            plan = _repairService.Build(new TerrainSlotRepairService.Request(
                _hexPath, _hexBytes, _entries, view.OrphanImagePath!, view.OrphanGridWidth, view.OrphanGridHeight, _mapDir));
        }
        catch (Exception ex)
        {
            Host.Error("修复地形槽失败", ex.Message);
            return;
        }

        var renameText = plan.RenameRequired
            ? $"  2) 底图重命名：{Path.GetFileName(plan.RenameFrom)} → {Path.GetFileName(plan.RenameTo)}"
            : "  2) 底图编号已与新段号一致，无需重命名";

        var confirm =
            $"孤儿底图：{view.OrphanImagePath}\n" +
            $"底图尺寸：{view.BasePixelWidth}×{view.BasePixelHeight}（{plan.GridWidth}×{plan.GridHeight} 格）\n\n" +
            "将执行：\n" +
            $"  1) Hexzmap.e5 末尾追加第 {plan.NewIndex} 段（编号 {plan.NewMapId}），尺寸 {plan.GridWidth}×{plan.GridHeight}，" +
            $"全 0（平原），段长 {plan.SegmentLength} B，文件增长 {plan.FileGrowth} B\n" +
            renameText + "\n\n" +
            "注意：地图编号会变，游戏内调用该地图的指令需同步修改。\n" +
            "写前会备份 Hexzmap.e5 与底图。是否继续？";
        if (!Host.Confirm("修复地形槽", confirm)) return;

        try
        {
            var result = _repairService.Commit(plan, _hexPath, _hexBytes, _notesRoot);
            _stateLabel.Text = $"已追加 {result.NewMapId} 地形段（{plan.SegmentLength} B）；底图：{Path.GetFileName(result.RenamedTo)}";
            _stateLabel.ForeColor = ManagerUiStyle.SavedColor;
            ReloadCatalog(plan.NewIndex);
            Host.Info("修复完成",
                $"已为 {result.NewMapId} 追加 {plan.GridWidth}×{plan.GridHeight} 全 0 地形段（{result.SegmentLength} B）。\n" +
                $"Hexzmap 备份：{result.HexBackupPath}\n底图备份：{result.ImageBackupPath}");
        }
        catch (Exception ex)
        {
            Host.Error("修复地形槽失败", ex.Message);
        }
    }

    // ---- 旧版段修复（保持原行为） ----

    private void UpdateRepairState()
    {
        var count = _slots.Count(view => !view.IsOrphan && view.State == TerrainSlotState.LegacyTruncated);
        _toolbar.SetRepairState(_gameRoot is not null && count > 0, count);
    }

    private void RepairLegacySegments()
    {
        if (_gameRoot is null || _hexPath is null || _hexBytes is null || _entries.Count == 0)
        {
            Host.Info("地形设定", "请先打开工程，再修复旧版段。");
            return;
        }

        var targets = _slots.Where(view => !view.IsOrphan && view.State == TerrainSlotState.LegacyTruncated).ToList();
        if (targets.Count == 0)
        {
            Host.Info("地形设定", "当前工程没有旧版缺 2 字节段。");
            UpdateRepairState();
            return;
        }

        var ids = string.Join("、", targets.Take(12).Select(view => view.MapId));
        if (targets.Count > 12) ids += $" 等 {targets.Count} 张";
        var confirm =
            $"检测到 {targets.Count} 张旧版缺 2 字节地图：\n{ids}\n\n" +
            "修复会为每张补 2 个“平原”格，重建 Hexzmap.e5 的段偏移，并先备份原文件。\n" +
            "修复后这些地图可正常编辑；未修复前保存它们会覆盖下一张地图的尺寸头。\n" +
            "如果某张的下一段头已经被之前的保存覆盖，本次只修复当前段，不恢复已损坏的下一段。\n\n是否继续？";
        if (!Host.Confirm("修复旧版段", confirm)) return;

        var selectedIndex = _selectedView?.SortKey ?? 0;
        try
        {
            FlushCurrentDraft();
            var repairTool = new LegacyHexRepair();
            var repair = repairTool.Build(_hexBytes, _entries, _slots.Where(v => !v.IsOrphan).Select(v => v.Slot).ToArray());
            var write = repairTool.WriteWithBackup(
                _hexPath, repair, _notesRoot ?? Path.Combine(_gameRoot, "notes"));

            ReloadCatalog(selectedIndex);

            var message = $"已修复 {repair.RepairedCount} 张旧版段，文件增加 {repair.BytesAdded} 字节。\n备份：{write.BackupPath}";
            if (repair.DamagedNextMaps.Count > 0)
                message += "\n\n以下下一段头此前已被覆盖，本次未恢复：\n" + string.Join("、", repair.DamagedNextMaps);
            Host.Info("修复完成", message);
        }
        catch (Exception ex)
        {
            Host.Error("修复失败", ex.Message);
        }
    }

    // ---- 草稿 ----

    private void StashCurrentToDrafts()
    {
        var slot = _canvas.Slot;
        if (slot is null || _canvas.Cells.Length != slot.CellCount) return;
        _openDrafts[slot.MapId] = ((byte[])_canvas.Cells.Clone(), (byte[])_canvas.Baseline.Clone());
    }

    private void ScheduleAutosave()
    {
        var slot = _canvas.Slot;
        if (slot is null || !slot.CanEdit || _notesRoot is null || _profileName is null) return;
        _draftTimerMapId = slot.MapId;
        _draftTimer.Stop();
        _draftTimer.Start();
    }

    private void FlushAutosave()
    {
        _draftTimer.Stop();
        var slot = _canvas.Slot;
        if (slot is null || !slot.CanEdit) return;
        if (!slot.MapId.Equals(_draftTimerMapId, StringComparison.OrdinalIgnoreCase)) return;
        if (!_canvas.IsDirty) return;

        StashCurrentToDrafts();
        PersistDraft(slot.MapId, _canvas.Cells, _canvas.Baseline);
    }

    private void FlushCurrentDraft()
    {
        _draftTimer.Stop();
        var slot = _canvas.Slot;
        if (slot is null || !slot.CanEdit || !_canvas.IsDirty) return;
        StashCurrentToDrafts();
        PersistDraft(slot.MapId, _canvas.Cells, _canvas.Baseline);
    }

    public void FlushPending() => FlushCurrentDraft();

    private void PersistDraft(string mapId, byte[] cells, byte[] baseline)
    {
        if (_notesRoot is null || _profileName is null) return;
        var view = _slots.FirstOrDefault(item => item.MapId.Equals(mapId, StringComparison.OrdinalIgnoreCase));
        if (view is null || view.IsOrphan || cells.Length != view.CellCount) return;

        try
        {
            var draft = new TerrainDraft
            {
                MapId = mapId,
                GridWidth = view.GridWidth,
                GridHeight = view.GridHeight,
                PrefixW = view.Slot.PrefixW,
                PrefixH = view.Slot.PrefixH,
                OriginalCells = (byte[])baseline.Clone(),
                Cells = (byte[])cells.Clone(),
                Binding = BuildBinding(view.Slot),
            };
            _draftStore.SaveDraft(_notesRoot, _profileName, draft);
        }
        catch (Exception ex)
        {
            ShowDraftErrorOnce(ex);
        }
    }

    private void ShowDraftErrorOnce(Exception ex)
    {
        if (_draftErrorShown) return;
        _draftErrorShown = true;
        _stateLabel.Text = "草稿自动保存失败：" + ex.Message;
        _stateLabel.ForeColor = ManagerUiStyle.ReadOnlyColor;
    }

    // ---- 离开与快捷键 ----

    public TerrainLeaveDecision ConfirmLeave()
    {
        if (!HasPendingChanges)
        {
            FlushPending();
            return TerrainLeaveDecision.KeepDraft;
        }

        var slot = _canvas.Slot;
        if (slot is null || !_canvas.IsDirty)
        {
            FlushPending();
            return TerrainLeaveDecision.KeepDraft;
        }

        var changed = 0;
        for (var index = 0; index < _canvas.Cells.Length && index < _canvas.Baseline.Length; index++)
            if (_canvas.Cells[index] != _canvas.Baseline[index]) changed++;

        var decision = Host.AskLeave("地形有未写回的修改",
            $"地形图 {slot.MapId} 有 {changed} 格笔迹尚未写回 Hexzmap.e5。\n草稿已自动保存到 notes。\n\n" +
            "“是”立即写回；“否”仅保留草稿；“取消”继续编辑。");

        if (decision == TerrainLeaveDecision.Save)
            return SaveCurrent() ? TerrainLeaveDecision.Save : TerrainLeaveDecision.Cancel;
        if (decision == TerrainLeaveDecision.KeepDraft)
        {
            FlushPending();
            return TerrainLeaveDecision.KeepDraft;
        }
        return TerrainLeaveDecision.Cancel;
    }

    public bool ExecuteShortcut(Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.S: SaveCurrent(); return true;
            case Keys.Control | Keys.Z: _canvas.UndoLast(); UpdateState(); return true;
            case Keys.Control | Keys.Y:
            case Keys.Control | Keys.Shift | Keys.Z: _canvas.RedoLast(); UpdateState(); return true;
            case Keys.Escape:
                _toolbar.BrushCheck.Checked = false;
                return true;
            case Keys.Space: return true;
        }
        return false;
    }

    // ---- 状态 ----

    private void UpdateTerrainReadiness()
    {
        var editable = _selectedView is { CanEditTerrain: true };
        var canBrush = _toolbar.BrushCheck.Checked && editable;
        _canvas.SetBrushMode(canBrush);
        _canvas.SetBrushTerrain(_toolbar.SelectedTerrainId);
        _canvas.SetBrushSize(_toolbar.BrushSize);
    }

    private void UpdateState()
    {
        var view = _selectedView;

        if (_gameRoot is null)
        {
            _stateLabel.Text = OfflineHint;
            _stateLabel.ForeColor = ManagerUiStyle.ReadOnlyColor;
        }
        else if (view is null)
        {
            _stateLabel.Text = "已打开工程，请在左侧选择地形图";
            _stateLabel.ForeColor = ManagerUiStyle.SavedColor;
        }
        else if (view.IsOrphan)
        {
            _stateLabel.Text = $"{view.MapId} 无地形槽（底图 {view.BasePixelWidth}×{view.BasePixelHeight}）" +
                               (view.CanAppendSlot ? " — 可替换底图或修复地形槽" : " — 底图非 48 倍数，仅可替换");
            _stateLabel.ForeColor = view.CanAppendSlot ? ManagerUiStyle.WarningColor : ManagerUiStyle.ReadOnlyColor;
        }
        else if (!view.Slot.CanEdit)
        {
            _stateLabel.Text = WithBaseMapWarning(
                $"{view.MapId} 只读（{ReadOnlyReason(view.State)}）— 可浏览网格与坐标，不能编辑", view.Slot);
            _stateLabel.ForeColor = ManagerUiStyle.ReadOnlyColor;
        }
        else
        {
            var dirty = _canvas.IsDirty;
            var legacy = view.State switch
            {
                TerrainSlotState.LegacyRowAligned => "（6.4 行对齐段）",
                TerrainSlotState.LegacyTruncated => "（旧版缺2字节：保存会覆盖下一段头，建议先修复）",
                _ => string.Empty,
            };
            _stateLabel.Text = WithBaseMapWarning($"{view.MapId} {(dirty ? "未保存修改 *" : "已保存")}{legacy}", view.Slot);
            _stateLabel.ForeColor = view.State == TerrainSlotState.LegacyTruncated
                ? ManagerUiStyle.WarningColor
                : dirty ? ManagerUiStyle.DirtyColor : ManagerUiStyle.SavedColor;
        }

        _actionHint.Text = BuildActionHint(view);

        _replaceBaseMapButton.Enabled = _gameRoot is not null && view is { CanReplaceBaseMap: true };
        _repairSlotButton.Enabled = _gameRoot is not null && view is { IsOrphan: true, CanAppendSlot: true };
        _reloadButton.Enabled = _gameRoot is not null;
        _toolbar.SetActionState(
            projectOpen: _gameRoot is not null,
            canUndo: _undo.CanUndo,
            canRedo: _undo.CanRedo,
            editable: view is { CanEditTerrain: true });

        StatusChanged?.Invoke(this, _stateLabel.Text);

        var pending = HasPendingChanges;
        if (pending != _lastPending)
        {
            _lastPending = pending;
            PendingChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static string BuildActionHint(TerrainSlotView? view)
    {
        if (view is null) return "选择左侧地图后，可替换/新增底图；孤儿底图可修复地形槽。";
        if (view.IsOrphan)
            return $"{view.MapId}：有底图、无地形槽 → 可「修复地形槽」（追加全 0 段并改名）或「替换底图」。";
        if (!view.HasBaseMap) return $"{view.MapId}：缺底图 → 「替换底图」会新建 Map/{view.MapId}.JPG。";
        return $"{view.MapId}：已有底图 → 「替换底图」覆盖并备份。";
    }

    private static string ReadOnlyReason(TerrainSlotState state) => state switch
    {
        TerrainSlotState.LegacyTruncated => "旧版行对齐段末尾缺 2 字节，仅预览",
        TerrainSlotState.CompressedReadOnly => "压缩段",
        TerrainSlotState.MissingTerrainBlock => "无地形块",
        TerrainSlotState.InvalidGeometry => "段尺寸异常",
        _ => state.ToString(),
    };

    private static string WithBaseMapWarning(string text, TerrainMapInfo slot)
        => string.IsNullOrWhiteSpace(slot.BaseMapWarning) ? text : $"{text}｜{slot.BaseMapWarning}";

    private void RaiseSlotsChanged() => SlotsChanged?.Invoke(this, EventArgs.Empty);

    // ---- 目录定位 ----

    private static string? FindHexzmap(string root)
    {
        var direct = Path.Combine(root, "hexzmap.e5");
        if (File.Exists(direct)) return direct;

        foreach (var directory in Subdirectories(root).Prepend(root))
        {
            var hit = Directory.EnumerateFiles(directory)
                .FirstOrDefault(path => Path.GetFileName(path).Equals("hexzmap.e5", StringComparison.OrdinalIgnoreCase));
            if (hit is not null) return hit;
        }
        return null;
    }

    private static string? FindMapDirectory(string root)
    {
        var direct = Subdirectories(root)
            .FirstOrDefault(path => Path.GetFileName(path).Equals("map", StringComparison.OrdinalIgnoreCase));
        if (direct is not null) return direct;

        foreach (var sub in Subdirectories(root))
        {
            var nested = Subdirectories(sub)
                .FirstOrDefault(path => Path.GetFileName(path).Equals("map", StringComparison.OrdinalIgnoreCase));
            if (nested is not null) return nested;
        }
        return null;
    }

    private static IEnumerable<string> Subdirectories(string root)
    {
        try { return Directory.EnumerateDirectories(root).ToArray(); }
        catch { return Array.Empty<string>(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _draftTimer.Stop();
            FlushCurrentDraft();
            _draftTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
