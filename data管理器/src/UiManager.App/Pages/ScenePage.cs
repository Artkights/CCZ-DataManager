using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using UiManager.App.Canvas;
using UiManager.App.Controls;
using UiManager.Core;
using UiManager.Core.Commit;
using UiManager.Core.Dialogs;
using UiManager.Core.Editing;
using UiManager.Core.Hints;
using UiManager.Core.Scenes;

namespace UiManager.App.Pages;

/// <summary>场景页：左场景树/图层，中合成画布，右属性/控件表/提示。</summary>
public sealed class ScenePage : UserControl, IUiPage
{
    private readonly UiWorkspace _workspace;
    private readonly UiSceneDocument _document;
    private readonly DialogBaseUnit _unit;
    private CanvasMetrics _metrics;
    private readonly SceneEditSession _session;
    private readonly SceneImageCache _cache;
    private readonly UiHintDocument? _hints;

    private readonly TreeView _tree = new();
    private readonly ListView _layers = new();
    private readonly SceneCanvas _canvas = new();
    private readonly DataGridView _grid = new();
    private readonly ListView _hintList = new();
    private readonly Label _status = new();
    private readonly Label _banner = new();
    private readonly Label _info = new();
    private readonly TextBox _text = new();
    private readonly NumericUpDown _nx = new(), _ny = new(), _ncx = new(), _ncy = new(), _nrot = new();
    private readonly NumericUpDown _nscale = new(), _nopacity = new();
    private readonly NumericUpDown _gcols = new(), _grows = new(), _gcellw = new(), _gcellh = new(), _ggapx = new(), _ggapy = new();
    private readonly CheckBox _flipX = new() { Text = "水平翻转" };
    private readonly CheckBox _flipY = new() { Text = "垂直翻转" };
    private readonly ComboBox _fit = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label _coord = new();
    private readonly ManagerSplit _outerSplit = new();
    private readonly ManagerSplit _innerSplit = new();
    private readonly Button _applyScale = new() { Text = "应用显示（布局）", AutoSize = true };
    private readonly Button _goAsset = new() { Text = "跳转素材", AutoSize = true, Enabled = false };
    private readonly Button _goTitle = new() { Text = "跳转标题", AutoSize = true, Enabled = false };

    private readonly CheckBox _liveMode = new() { Text = "实机演示" };
    private readonly CheckBox _refVisible = new() { Text = "显示参考层", Checked = true };
    private readonly CheckBox _refDrag = new() { Text = "对齐拖动" };
    private readonly NumericUpDown _refX = new(), _refY = new(), _refScale = new(), _refOpacity = new();
    private readonly Label _refInfo = new() { AutoSize = true, ForeColor = Color.DimGray };
    private Bitmap? _referenceBitmap;
    private SceneReference _reference = new();

    private UiScene? _scene;
    private bool _editableScene;
    private bool _suppressGridSelection;
    private bool _syncingReference;
    private bool _skipTitleLabelPatch;
    private Control? _propertiesPanel;
    private bool _layoutDirty;
    private LaidOutNode? _selectedNode;

    public ScenePage(UiWorkspace workspace)
    {
        _workspace = workspace;
        _document = workspace.Scenes;
        _metrics = CanvasMetrics.From(_document);
        _unit = _metrics.Unit;
        _session = new SceneEditSession(workspace, _unit);
        _cache = new SceneImageCache(workspace.Project, workspace.EmbeddedAssets);
        _hints = LoadHints(_document.Profile);

        View = this;
        BuildLayout();
        FillTree();
        _canvas.RectCommitted = CommitRect;
        _canvas.TransformCommitted = (node, rect, rotation, flipX, flipY) =>
        {
            node.Node.RotationDeg = rotation;
            node.Node.FlipX = flipX;
            node.Node.FlipY = flipY;

            bool applied = false;
            if (node.Node.Item != null)
            {
                if (rect != node.Bounds) applied = CommitRect(node, rect);
            }
            else if (_scene != null && !(node.Node.Kind is NodeKind.BackgroundImage or NodeKind.Icon
                     or NodeKind.Placeholder or NodeKind.Region or NodeKind.Anchor))
            {
                if (node.Node.Kind is NodeKind.Dialog or NodeKind.ChildDialog)
                    SceneLayoutStore.SetPlacement(_scene.Id, node.Node.Key, rect.X, rect.Y, rotation, flipX, flipY);
                else
                    SceneLayoutStore.SetRect(_scene.Id, node.Node.Key,
                        new SceneRect(rect.X, rect.Y, rect.Width, rect.Height), rotation, flipX, flipY);
                SceneLayoutStore.Save(); _layoutDirty = true;
                applied = true;
            }

            _nrot.Value = (decimal)Math.Clamp(rotation, -180, 180);
            _flipX.Checked = flipX;
            _flipY.Checked = flipY;
            return applied;
        };
        _canvas.NodeActivated = node =>
        {
            if (node.Source.File != null && node.Source.Index is int index)
            {
                if (node.Source.File.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    node.Source.File.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    EmbeddedAssetRequested?.Invoke(node.Source.File, 0, index);
                else
                    _status.Text = $"素材只读：{node.Source.File}#{index}（本工具不修改图片素材）";
            }
        };
        _canvas.SelectionChanged = OnSelectionChanged;
        _canvas.CursorMoved = p => _coord.Text = $"光标：{p.X},{p.Y}   DLU：{p.X / _unit.X:0.#},{p.Y / _unit.Y:0.#}";
        _canvas.StatusChanged = text => _status.Text = text;
        _canvas.ReferenceMoved = (x, y) =>
        {
            _reference.OffsetX = x;
            _reference.OffsetY = y;
            SyncReferenceInputs();
        };
        _canvas.ReferenceScaled = scale =>
        {
            _reference.Scale = scale;
            SyncReferenceInputs();
        };

        if (_tree.Nodes.Count > 0)
        {
            _tree.SelectedNode = _tree.Nodes[0].Nodes.Count > 0 ? _tree.Nodes[0].Nodes[0] : _tree.Nodes[0];
        }
    }

    public string PageTitle => "场景";
    /// <summary>双击 EXE/DLL 内嵌素材节点时，切到「图标素材」页并选中对应资源。</summary>
    public Action<string, int, int>? EmbeddedAssetRequested { get; set; }
    /// <summary>跳转到「标题与菜单」页并搜索该标题（标题类节点）。</summary>
    public Action<string>? TitleRequested { get; set; }
    public Control View { get; }
    public bool HasChanges => _session.HasChanges || _layoutDirty;
    public bool HasLayoutChanges => _layoutDirty;
    public int ChangeCount => _session.ChangeCount;

    private static UiHintDocument? LoadHints(string profile)
    {
        foreach (var directory in new[]
                 {
                     Path.Combine(AppContext.BaseDirectory, "ui-scenes"),
                     LocateConfigDirectory()
                 })
        {
            if (directory == null) continue;
            var path = Path.Combine(directory, $"hints-ccz-{profile}.json");
            if (!File.Exists(path)) continue;
            try { return UiHintDocument.Parse(File.ReadAllText(path)); }
            catch { }
        }
        return null;
    }

    private static string? LocateConfigDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 6 && directory != null; i++, directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "config", "ui-scenes");
            if (Directory.Exists(candidate)) return candidate;
        }
        return null;
    }

    private void BuildLayout()
    {
        var outer = _outerSplit;
        outer.LeftRatio = 0.18;
        outer.LeftMinimum = 200;
        outer.RightMinimum = 420;
        _tree.Dock = DockStyle.Fill;
        _tree.HideSelection = false;
        _tree.ShowNodeToolTips = true;
        _tree.Font = new Font("Microsoft YaHei UI", 9.5f);
        _tree.AfterSelect += (_, _) => OnSceneSelected();

        _layers.Dock = DockStyle.Bottom;
        _layers.Height = 170;
        _layers.View = System.Windows.Forms.View.Details;
        _layers.FullRowSelect = true;
        _layers.CheckBoxes = true;
        _layers.Columns.Add("层", 96);
        _layers.Columns.Add("类型", 108);
        _layers.Columns.Add("Z", 34);
        _layers.ItemCheck += (_, e) => ToggleLayer(e.Index, e.NewValue == CheckState.Checked);

        outer.Panel1.Controls.Add(_tree);
        outer.Panel1.Controls.Add(_layers);

        var inner = _innerSplit;
        inner.LeftRatio = 0.72;
        inner.LeftMinimum = 480;
        inner.RightMinimum = 260;
        inner.Panel1.Controls.Add(BuildCenter());
        inner.Panel2.Controls.Add(BuildRight());
        outer.Panel2.Controls.Add(inner);

        Controls.Add(outer);
        _outerSplit.HandleCreated += (_, _) => _outerSplit.ResetRatio();
        _innerSplit.HandleCreated += (_, _) => _innerSplit.ResetRatio();
    }

    private Control BuildCenter()
    {
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 66,
            Padding = new Padding(6, 3, 6, 3),
            BackColor = Color.FromArgb(245, 247, 250),
            WrapContents = true
        };

        foreach (var zoom in new[] { 1.0, 4.0 })
        {
            var value = zoom;
            var button = new Button { Text = $"{value * 100:0}%", AutoSize = true, Margin = new Padding(0, 0, 4, 0) };
            button.Click += (_, _) => _canvas.ZoomTo(value);
            toolbar.Controls.Add(button);
        }

        var fit = new Button { Text = "适应", AutoSize = true };
        fit.Click += (_, _) => _canvas.ZoomToFit();
        toolbar.Controls.Add(fit);

        var undo = new Button { Text = "撤销", AutoSize = true, Margin = new Padding(8, 0, 4, 0) };
        undo.Click += (_, _) => UndoLast();
        toolbar.Controls.Add(undo);

        var redo = new Button { Text = "重做", AutoSize = true };
        redo.Click += (_, _) => RedoLast();
        toolbar.Controls.Add(redo);

        var restoreLabels = new Button { Text = "还原标签代码", AutoSize = true, Margin = new Padding(8, 0, 4, 0) };
        restoreLabels.Click += (_, _) => RestoreTitleLabels();
        toolbar.Controls.Add(restoreLabels);

        var grid = new CheckBox { Text = "网格", AutoSize = true, Margin = new Padding(8, 6, 0, 0) };
        grid.CheckedChanged += (_, _) => { _canvas.ShowGrid = grid.Checked; _canvas.Invalidate(); };
        toolbar.Controls.Add(grid);

        var snap = new CheckBox { Text = "吸附", AutoSize = true, Checked = true, Margin = new Padding(8, 6, 0, 0) };
        snap.CheckedChanged += (_, _) => _canvas.SnapEnabled = snap.Checked;
        toolbar.Controls.Add(snap);

        var hints = new CheckBox { Text = "提示层", AutoSize = true, Margin = new Padding(8, 6, 0, 0) };
        hints.CheckedChanged += (_, _) => { _canvas.ShowHints = hints.Checked; _canvas.Invalidate(); };
        toolbar.Controls.Add(hints);

        var stateBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 72,
            Margin = new Padding(8, 0, 0, 0)
        };
        stateBox.Items.AddRange(new object[] { "默认", "悬停", "按下" });
        stateBox.SelectedIndex = 0;
        stateBox.SelectedIndexChanged += (_, _) => _canvas.SetNodeState((SceneNodeState)stateBox.SelectedIndex);
        toolbar.Controls.Add(stateBox);

        var collapseTree = new Button { Text = "‹", AutoSize = true, Width = 24, Margin = new Padding(8, 0, 0, 0) };
        collapseTree.Click += (_, _) => _outerSplit.Panel1Collapsed = !_outerSplit.Panel1Collapsed;
        toolbar.Controls.Add(collapseTree);

        var collapseProps = new Button { Text = "›", AutoSize = true, Width = 24 };
        collapseProps.Click += (_, _) => _innerSplit.Panel2Collapsed = !_innerSplit.Panel2Collapsed;
        toolbar.Controls.Add(collapseProps);

        _banner.Dock = DockStyle.Top;
        _banner.Height = 24;
        _banner.BackColor = Color.FromArgb(255, 246, 214);
        _banner.ForeColor = Color.FromArgb(120, 90, 0);
        _banner.Padding = new Padding(8, 4, 8, 0);
        _banner.Visible = false;

        _status.Dock = DockStyle.Bottom;
        _status.Height = 22;
        _status.Padding = new Padding(8, 3, 8, 0);
        _status.ForeColor = Color.DimGray;

        _canvas.Dock = DockStyle.Fill;
        _canvas.MinimumSize = new Size(420, 320);

        var panel = new Panel { Dock = DockStyle.Fill };
        panel.Controls.Add(_canvas);
        panel.Controls.Add(_banner);
        panel.Controls.Add(toolbar);
        panel.Controls.Add(_status);
        return panel;
    }

    private Control BuildRight()
    {
        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.Appearance = TabAppearance.FlatButtons;
        tabs.ItemSize = new Size(62, 26);
        tabs.SizeMode = TabSizeMode.FillToRight;

        tabs.TabPages.Add(new TabPage("属性") { Controls = { BuildProperties() } });
        tabs.TabPages.Add(new TabPage("网格") { Controls = { BuildGridProperties() } });
        tabs.TabPages.Add(new TabPage("控件表") { Controls = { BuildGrid() } });
        tabs.TabPages.Add(new TabPage("对齐") { Controls = { BuildAlignment() } });
        tabs.TabPages.Add(new TabPage("提示") { Controls = { BuildHints() } });
        return tabs;
    }

    private Control BuildProperties()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 12,
            Padding = new Padding(8),
            AutoScroll = false
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // 行高按内容权重分配并铺满整列：变换行需要容纳旋转+翻转+适应用三行，权重更高。
        var weights = new[] { 80, 90, 90, 90, 90, 90, 190, 90, 90, 90, 70, 55 };
        for (int i = 0; i < weights.Length; i++)
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, weights[i]));

        _info.Dock = DockStyle.Fill;
        _info.AutoSize = false;
        _info.ForeColor = Color.DimGray;
        panel.Controls.Add(_info, 0, 0);
        panel.SetColumnSpan(_info, 2);

        panel.Controls.Add(new Label { Text = "文本", AutoSize = true }, 0, 1);
        _text.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _text.Height = 24;
        panel.Controls.Add(_text, 1, 1);

        var applyText = new Button { Text = "应用文本（等长）", AutoSize = true, Dock = DockStyle.Right };
        applyText.Click += (_, _) => ApplyText();
        panel.Controls.Add(applyText, 1, 2);

        panel.Controls.Add(new Label { Text = "矩形 DLU", AutoSize = true }, 0, 3);
        var rectRow = new FlowLayoutPanel { Anchor = AnchorStyles.Left | AnchorStyles.Right, WrapContents = false, Height = 30 };
        foreach (var numeric in new[] { _nx, _ny, _ncx, _ncy })
        {
            numeric.Minimum = -32768;
            numeric.Maximum = 32767;
            numeric.Width = 58;
            rectRow.Controls.Add(numeric);
        }
        panel.Controls.Add(rectRow, 1, 3);

        var applyRect = new Button { Text = "应用矩形", AutoSize = true };
        applyRect.Click += (_, _) => ApplyRect();
        panel.Controls.Add(applyRect, 1, 4);

        var resize = new Button { Text = "应用尺寸（对话框）", AutoSize = true };
        resize.Click += (_, _) => ApplyDialogSize();
        panel.Controls.Add(resize, 1, 5);

        var transformRow = new FlowLayoutPanel { Anchor = AnchorStyles.Left | AnchorStyles.Right, WrapContents = true, Height = 112 };
        transformRow.Controls.Add(new Label { Text = "旋转", AutoSize = true, Margin = new Padding(0, 6, 2, 0) });
        _nrot.Minimum = -180;
        _nrot.Maximum = 180;
        _nrot.Width = 58;
        _fit.Items.AddRange(new object[] { "拉伸", "包含", "覆盖", "原始" });
        _fit.SelectedIndex = 0;
        _fit.Width = 110;
        transformRow.Controls.Add(_nrot);
        transformRow.Controls.Add(_flipX);
        transformRow.Controls.Add(_flipY);
        transformRow.Controls.Add(_fit);
        panel.Controls.Add(transformRow, 1, 6);

        var applyTransform = new Button { Text = "应用变换（布局）", AutoSize = true };
        applyTransform.Click += (_, _) => ApplyTransform();
        panel.Controls.Add(applyTransform, 1, 7);

        panel.Controls.Add(new Label { Text = "显示比例", AutoSize = true }, 0, 8);
        var imageRow = new FlowLayoutPanel { Anchor = AnchorStyles.Left | AnchorStyles.Right, WrapContents = false, Height = 30 };
        _nscale.Minimum = 10;
        _nscale.Maximum = 400;
        _nscale.Value = 100;
        _nscale.Width = 64;
        _nopacity.Minimum = 0;
        _nopacity.Maximum = 100;
        _nopacity.Value = 100;
        _nopacity.Width = 64;
        imageRow.Controls.Add(_nscale);
        imageRow.Controls.Add(new Label { Text = "不透明", AutoSize = true, Margin = new Padding(6, 6, 2, 0) });
        imageRow.Controls.Add(_nopacity);
        panel.Controls.Add(imageRow, 1, 8);

        _applyScale.Click += (_, _) => ApplyImageDisplay();
        panel.Controls.Add(_applyScale, 1, 9);

        var links = new FlowLayoutPanel { Anchor = AnchorStyles.Left | AnchorStyles.Right, WrapContents = false, Height = 28 };
        _goAsset.Click += (_, _) => JumpToAsset();
        _goTitle.Click += (_, _) => JumpToTitle();
        links.Controls.Add(_goAsset);
        links.Controls.Add(_goTitle);
        panel.Controls.Add(links, 0, 10);
        panel.SetColumnSpan(links, 2);

        _coord.Dock = DockStyle.Fill;
        _coord.AutoSize = false;
        _coord.ForeColor = Color.DimGray;
        _coord.Padding = new Padding(2, 4, 0, 0);
        _coord.Text = "光标：—  DLU：—";
        panel.Controls.Add(_coord, 0, 11);
        panel.SetColumnSpan(_coord, 2);

        _propertiesPanel = panel;
        return panel;
    }

    private Control BuildGridProperties()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 6,
            Padding = new Padding(10),
            AutoScroll = false
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (int i = 0; i < 6; i++)
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var info = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Color.DimGray,
            Text = "宝物图鉴超参数：每行几个 = 列。写预览布局 JSON，不改 EXE；" +
                   "引擎每行数量常量尚未闭合，实机以代码为准。选中 S16.gallery 节点后可改。"
        };
        panel.Controls.Add(info, 0, 0);
        panel.SetColumnSpan(info, 4);

        void Pair(int row, int col, string label, NumericUpDown box, int min, int max)
        {
            box.Minimum = min;
            box.Maximum = max;
            box.Width = 62;
            box.Anchor = AnchorStyles.Left;
            panel.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, col, row);
            panel.Controls.Add(box, col + 1, row);
        }

        Pair(1, 0, "列（每行）", _gcols, 1, 64);
        Pair(1, 2, "行", _grows, 1, 64);
        Pair(2, 0, "单元宽", _gcellw, 1, 256);
        Pair(2, 2, "单元高", _gcellh, 1, 256);
        Pair(3, 0, "间距X", _ggapx, 0, 64);
        Pair(3, 2, "间距Y", _ggapy, 0, 64);

        var apply = new Button { Text = "应用网格（同步预览）", AutoSize = true, Anchor = AnchorStyles.Left };
        apply.Click += (_, _) => ApplyGrid();
        panel.Controls.Add(apply, 0, 4);
        panel.SetColumnSpan(apply, 4);

        var note = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = Color.DimGray,
            Text = "预览会立即按新列/行重排；保存后写入 config/ui-scenes/layout-ccz-6.5.json。"
        };
        panel.Controls.Add(note, 0, 5);
        panel.SetColumnSpan(note, 4);

        return panel;
    }

    private Control BuildGrid()
    {
        _grid.Dock = DockStyle.Fill;
        _grid.ReadOnly = true;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.RowHeadersWidth = 36;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = false;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = Color.White;
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "ID", FillWeight = 50 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "类", FillWeight = 80 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "文本", FillWeight = 120 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "x/y/w/h", FillWeight = 90 });
        _grid.SelectionChanged += (_, _) => OnGridSelectionChanged();
        return _grid;
    }

    private void OnGridSelectionChanged()
    {
        if (_suppressGridSelection) return;
        if (_grid.SelectedRows.Count == 0) return;
        if (_grid.SelectedRows[0].Tag is UiNode node) _canvas.SelectByKey(node.Key);
    }

    private Control BuildAlignment()
    {
        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            Padding = new Padding(8),
            AutoScroll = true
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 84));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var load = new Button { Text = "载入截图…", AutoSize = true };
        load.Click += (_, _) => LoadReferenceFromFile();
        var capture = new Button { Text = "抓取实机", AutoSize = true };
        capture.Click += (_, _) => CaptureReference();
        var top = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Height = 32 };
        top.Controls.Add(load);
        top.Controls.Add(capture);
        panel.Controls.Add(top, 0, 0);
        panel.SetColumnSpan(top, 2);

        _liveMode.CheckedChanged += (_, _) =>
        {
            if (_syncingReference) return;
            _reference.Live = _liveMode.Checked;
            _canvas.SetLiveMode(_liveMode.Checked);
        };
        panel.Controls.Add(_liveMode, 0, 1);
        panel.SetColumnSpan(_liveMode, 2);

        _refVisible.CheckedChanged += (_, _) =>
        {
            if (_syncingReference) return;
            _reference.Visible = _refVisible.Checked;
            _canvas.SetReferenceVisible(_refVisible.Checked);
        };
        _refDrag.CheckedChanged += (_, _) => _canvas.ReferenceEditMode = _refDrag.Checked;
        var toggles = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Height = 32 };
        toggles.Controls.Add(_refVisible);
        toggles.Controls.Add(_refDrag);
        panel.Controls.Add(toggles, 0, 2);
        panel.SetColumnSpan(toggles, 2);

        panel.Controls.Add(new Label { Text = "位置 X/Y", AutoSize = true }, 0, 3);
        var position = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Height = 30 };
        _refX.Minimum = -20000; _refX.Maximum = 20000; _refX.Width = 64;
        _refY.Minimum = -20000; _refY.Maximum = 20000; _refY.Width = 64;
        _refX.ValueChanged += (_, _) => OnReferenceInputChanged();
        _refY.ValueChanged += (_, _) => OnReferenceInputChanged();
        position.Controls.Add(_refX);
        position.Controls.Add(_refY);
        panel.Controls.Add(position, 1, 3);

        panel.Controls.Add(new Label { Text = "缩放 %", AutoSize = true }, 0, 4);
        _refScale.Minimum = 10; _refScale.Maximum = 400; _refScale.Value = 100; _refScale.Width = 64;
        _refScale.ValueChanged += (_, _) => OnReferenceInputChanged();
        panel.Controls.Add(_refScale, 1, 4);

        panel.Controls.Add(new Label { Text = "透明度 %", AutoSize = true }, 0, 5);
        _refOpacity.Minimum = 0; _refOpacity.Maximum = 100; _refOpacity.Value = 50; _refOpacity.Width = 64;
        _refOpacity.ValueChanged += (_, _) => OnReferenceInputChanged();
        panel.Controls.Add(_refOpacity, 1, 5);

        var fit = new Button { Text = "按画布适配", AutoSize = true };
        fit.Click += (_, _) => FitReferenceToCanvas();
        var save = new Button { Text = "保存对齐", AutoSize = true };
        save.Click += (_, _) => SaveReference();
        var report = new Button { Text = "生成对比报告…", AutoSize = true };
        report.Click += (_, _) => BuildParityReport();
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true, Height = 64 };
        actions.Controls.Add(fit);
        actions.Controls.Add(save);
        actions.Controls.Add(report);
        panel.Controls.Add(actions, 0, 6);
        panel.SetColumnSpan(actions, 2);

        panel.Controls.Add(_refInfo, 0, 7);
        panel.SetColumnSpan(_refInfo, 2);

        return panel;
    }

    private Control BuildHints()
    {
        _hintList.Dock = DockStyle.Fill;
        _hintList.View = System.Windows.Forms.View.Details;
        _hintList.FullRowSelect = true;
        _hintList.Columns.Add("ID", 140);
        _hintList.Columns.Add("置信度", 70);
        _hintList.Columns.Add("矩形", 100);
        _hintList.Columns.Add("说明", 160);
        return _hintList;
    }

    private void FillTree()
    {
        _tree.BeginUpdate();
        _tree.Nodes.Clear();
        foreach (var group in _document.Scenes.GroupBy(s => s.Group))
        {
            var groupNode = _tree.Nodes.Add(group.Key);
            foreach (var scene in group)
            {
                bool editable = scene.Nodes.Any(n => n.Edit == Editability.Editable && n.Source.Kind == "dialog");
                var text = $"{scene.Id}：{scene.Name}{(editable ? "" : "（只读）")}";
                var node = new TreeNode(text) { Tag = scene, ToolTipText = text };
                groupNode.Nodes.Add(node);
            }
        }
        _tree.ExpandAll();
        _tree.EndUpdate();
    }

    private void OnSceneSelected()
    {
        if (_tree.SelectedNode?.Tag is not UiScene scene) return;
        _scene = scene;
        _metrics = CanvasMetrics.ForScene(_document, scene, _workspace.Dialogs);
        SceneBuilder.Build(scene, _workspace.Dialogs);
        _editableScene = SceneBuilder.HasEditableControls(scene);
        _canvas.Load(scene, _workspace.Dialogs, _metrics, _cache, _hints);
        LoadSceneReference();
        SetEditingEnabled(_editableScene);
        FillLayers();
        FillGrid();
        FillHints();
        UpdateBanner();
    }

    private void SetEditingEnabled(bool enabled)
    {
        if (_propertiesPanel != null) _propertiesPanel.Enabled = enabled;
        _text.Enabled = enabled;
        _nx.Enabled = _ny.Enabled = _ncx.Enabled = _ncy.Enabled = enabled;
        _nrot.Enabled = _flipX.Enabled = _flipY.Enabled = _fit.Enabled = enabled;
        _nscale.Enabled = enabled;
        _nopacity.Enabled = enabled;
        _applyScale.Enabled = enabled;
    }

    private void FillLayers()
    {
        _layers.BeginUpdate();
        _layers.Items.Clear();
        foreach (var layer in _scene!.Layers.OrderBy(l => l.Z))
        {
            var item = new ListViewItem(layer.Name) { Tag = layer, Checked = layer.Visible };
            item.SubItems.Add(layer.Kind.ToString());
            item.SubItems.Add(layer.Z.ToString());
            _layers.Items.Add(item);
        }
        _layers.EndUpdate();
    }

    private void ToggleLayer(int index, bool visible)
    {
        if (_scene == null || index < 0 || index >= _layers.Items.Count) return;
        if (_layers.Items[index].Tag is UiLayer layer)
        {
            layer.Visible = visible;
            _canvas.InvalidateCompose();
        }
    }

    private void FillGrid()
    {
        _suppressGridSelection = true;
        try
        {
            _grid.Rows.Clear();
            foreach (var control in _scene!.Controls)
            {
                var item = control.Item;
                if (item == null) continue;
                int row = _grid.Rows.Add(item.Id, item.ClassText, item.TitleText,
                    $"{item.X},{item.Y},{item.Cx},{item.Cy}");
                _grid.Rows[row].Tag = control;
            }
        }
        finally
        {
            _suppressGridSelection = false;
        }
    }

    private void FillHints()
    {
        _hintList.Items.Clear();
        if (_hints == null)
        {
            _hintList.Items.Add(new ListViewItem("（无 hints 文件）"));
            return;
        }

        foreach (var hint in _hints.Hints.Where(h => h.Scene == _scene!.Id))
        {
            var item = new ListViewItem(hint.Id);
            item.SubItems.Add(hint.Confidence.ToString());
            item.SubItems.Add($"{hint.Rect.X},{hint.Rect.Y},{hint.Rect.Cx},{hint.Rect.Cy}");
            item.SubItems.Add(hint.Label);
            item.ForeColor = hint.Confidence switch
            {
                HintConfidence.Verified => Color.ForestGreen,
                HintConfidence.Derived => Color.DarkOrange,
                _ => Color.Gray
            };
            _hintList.Items.Add(item);
        }

        foreach (var unresolved in _hints.Unresolved.Where(u => u.Scene == _scene!.Id))
        {
            var item = new ListViewItem(unresolved.Id) { ForeColor = Color.Gray };
            item.SubItems.Add("未解析");
            item.SubItems.Add("-");
            item.SubItems.Add(unresolved.Reason);
            _hintList.Items.Add(item);
        }
    }

    private void UpdateBanner()
    {
        var parts = new List<string>();
        var coverage = _scene!.Nodes.Where(n => n.Coverage != RuntimeCoverage.None)
            .Select(n => n.Coverage switch
            {
                RuntimeCoverage.MovedByCode => "运行时移动",
                RuntimeCoverage.RebuiltByCode => "运行时重建",
                RuntimeCoverage.HiddenByCode => "运行时隐藏",
                RuntimeCoverage.CreatedByCode => "运行时新建",
                _ => "运行时覆盖"
            }).Distinct().ToArray();
        if (coverage.Length > 0)
            parts.Add($"⚠ 本场景含{string.Join("/", coverage)}元素，改动后可能看不到效果");
        if (_scene.Id == "S01"
            && _scene.Nodes.Any(n => n.Key.StartsWith("S01.artlabel.", StringComparison.OrdinalIgnoreCase)))
            parts.Add("四项菜单为 U_select.e5#12 艺术字（控件素材，可移动并同步实机位置表）；193 模板无 WS_VISIBLE，实机隐藏");
        if (_scene.Nodes.Any(n => n.Coverage == RuntimeCoverage.HiddenByCode) && _scene.Id != "S01")
            parts.Add("本场景含实机隐藏模板，改动后不会显示");
        if (!_editableScene)
            parts.Add("本场景为引擎自绘/图片页，仅参考，不提供控件修改");

        _banner.Visible = parts.Count > 0;
        _banner.Text = string.Join("；", parts);

        var (dialogs, controls, assets, refs, _) = SceneBuilder.Summarize(_scene);
        var frameText = string.IsNullOrEmpty(_metrics.FrameNodeKey) ? "整页" : $"页框 {_metrics.FrameNodeKey}";
        _status.Text = $"{_scene.Id} {_scene.Name} · {frameText} · 画布 {_metrics.Width}×{_metrics.Height} · 缩放 {_canvas.Zoom * 100:0}% · DLU×{_metrics.Unit.X:0.##} · " +
                       $"可编对话框 {dialogs} · 控件 {controls} · 资产 {assets} · 参考 {refs}";
    }

    private void JumpToAsset()
    {
        var source = _selectedNode?.Node.Source;
        if (source?.File is not { Length: > 0 } file || source.Index is not { } index)
        {
            _status.Text = "当前节点没有可定位的素材（需 source.file + source.index）。";
            return;
        }
        EmbeddedAssetRequested?.Invoke(file, 0, index);
    }

    private void JumpToTitle()
    {
        var node = _selectedNode?.Node;
        string? text = node?.Source.Literal;
        if (string.IsNullOrWhiteSpace(text)) text = node?.Notes;
        if (string.IsNullOrWhiteSpace(text))
        {
            _status.Text = "当前节点没有标题文本。";
            return;
        }
        TitleRequested?.Invoke(text);
    }

    private void OnSelectionChanged(LaidOutNode? node)
    {
        _selectedNode = node;
        var linkSource = node?.Node.Source;
        bool hasAsset = linkSource?.File is { Length: > 0 } && linkSource.Index != null;
        _goAsset.Enabled = hasAsset;
        _goAsset.Text = hasAsset ? $"跳转素材 {linkSource!.File}#{linkSource.Index}" : "跳转素材";
        bool hasTitle = node?.Node.Kind == NodeKind.Text && !string.IsNullOrWhiteSpace(node.Node.Source.Literal ?? node.Node.Notes);
        _goTitle.Enabled = hasTitle;
        _goTitle.Text = hasTitle ? "跳转标题" : "跳转标题（无标题）";
        _nrot.Value = (decimal)Math.Clamp(node?.Node.RotationDeg ?? 0, -180, 180);
        _flipX.Checked = node?.Node.FlipX ?? false;
        _flipY.Checked = node?.Node.FlipY ?? false;
        _nscale.Value = (decimal)Math.Clamp((node?.Node.Scale ?? 1.0) * 100, 10, 400);
        _nopacity.Value = (decimal)Math.Clamp((node?.Node.Opacity ?? 1.0) * 100, 0, 100);

        bool imageNode = node?.Node.Kind is NodeKind.BackgroundImage or NodeKind.Icon or NodeKind.Placeholder;
        bool movableImage = imageNode && node?.Node.Movable == true;
        bool moveOnly = movableImage && node?.Node.MoveOnly == true;
        _nx.ReadOnly = _ny.ReadOnly = imageNode && !movableImage;
        _ncx.ReadOnly = _ncy.ReadOnly = imageNode;
        _nscale.Enabled = _editableScene && imageNode && !moveOnly;
        _nopacity.Enabled = _editableScene && imageNode && !moveOnly;
        _applyScale.Enabled = _editableScene && imageNode && !moveOnly;
        _fit.Enabled = _editableScene && !moveOnly;

        if (node?.Node.Item is { } item)
        {
            _text.Text = item.TitleText;
            _nx.Value = item.X;
            _ny.Value = item.Y;
            _ncx.Value = item.Cx;
            _ncy.Value = item.Cy;
            _info.Text = $"{node.Node.Key}\n类：{item.ClassText}   文本槽：{item.Title.Raw.Length} B\n" +
                         $"可编辑性：{node.Node.Edit}   覆盖：{node.Node.Coverage}";
        }
        else if (node != null)
        {
            _text.Text = "";
            _nx.Value = node.Node.Rect.X;
            _ny.Value = node.Node.Rect.Y;
            _ncx.Value = node.Node.Rect.Cx;
            _ncy.Value = node.Node.Rect.Cy;
            _info.Text = $"{node.Node.Key}\n类型：{node.Node.Kind}   显示 {node.Node.Scale * 100:0}%\n" +
                         $"可编辑性：{node.Node.Edit}   覆盖：{node.Node.Coverage}" +
                         (movableImage ? "\n控件素材：可移动，位置同步 Ekd5 标签表（图片只读）" : "") +
                         (node.Node.Coverage == RuntimeCoverage.HiddenByCode ? "\n实机隐藏：该模板无 WS_VISIBLE，改动不会显示" : "");
        }
        else
        {
            _info.Text = "未选中节点";
        }

        var grid = node?.Node.Grid;
        bool gridEditable = _editableScene && grid != null;
        foreach (var box in new[] { _gcols, _grows, _gcellw, _gcellh, _ggapx, _ggapy })
            box.Enabled = gridEditable;
        if (grid != null)
        {
            _gcols.Value = Math.Clamp(grid.Cols, 1, 64);
            _grows.Value = Math.Clamp(grid.Rows, 1, 64);
            _gcellw.Value = Math.Clamp(grid.CellW, 1, 256);
            _gcellh.Value = Math.Clamp(grid.CellH, 1, 256);
            _ggapx.Value = Math.Clamp(grid.GapX, 0, 64);
            _ggapy.Value = Math.Clamp(grid.GapY, 0, 64);
            _info.Text += $"\n图鉴网格：{grid.Cols}×{grid.Rows} 单元 {grid.CellW}×{grid.CellH} " +
                          $"间距 {grid.GapX}/{grid.GapY}（{grid.IconFile}）";
        }
    }

    private bool CommitRect(LaidOutNode node, Rectangle target)
    {
        if (node.Node.Item is not { } item || string.IsNullOrEmpty(node.Node.DialogKey))
        {
            if (_scene == null || !_canvas.CanTransform(node.Node)) return false;
            if (node.Node.Kind is NodeKind.Dialog or NodeKind.ChildDialog)
            {
                SceneLayoutStore.SetPlacement(_scene.Id, node.Node.Key, target.X, target.Y,
                    node.Node.RotationDeg, node.Node.FlipX, node.Node.FlipY);
                node.Node.Placement = new PlacementSpec
                {
                    Mode = PlacementMode.Solved,
                    X = target.X,
                    Y = target.Y,
                    Source = "editor"
                };
            }
            else
            {
                var rect = node.Node.Space == RectSpace.Scene
                    ? new SceneRect(
                        (int)Math.Round(target.X / _metrics.ImageScale),
                        (int)Math.Round(target.Y / _metrics.ImageScale),
                        Math.Max(1, (int)Math.Round(target.Width / _metrics.ImageScale)),
                        Math.Max(1, (int)Math.Round(target.Height / _metrics.ImageScale)))
                    : new SceneRect(target.X, target.Y, target.Width, target.Height);
                SceneLayoutStore.SetRect(_scene.Id, node.Node.Key, rect,
                    node.Node.RotationDeg, node.Node.FlipX, node.Node.FlipY);
                node.Node.Rect = rect;
            }
            SceneLayoutStore.Save(); _layoutDirty = true;
            if (node.Node.Movable) _skipTitleLabelPatch = false;
            return true;
        }
        var parent = _canvas.Nodes.FirstOrDefault(n =>
            string.Equals(n.Key, node.Node.ParentKey, StringComparison.OrdinalIgnoreCase));
        var parentBounds = parent?.Bounds ?? new Rectangle(0, 0, _scene!.Width, _scene!.Height);
        bool applied = _session.SetControlRect(node.Node.DialogKey, item, target, parentBounds);
        if (applied)
        {
            _canvas.InvalidateDialog(node.Node.DialogKey);
            FillGrid();
            _status.Text = $"{item.Id} → ({item.X},{item.Y},{item.Cx},{item.Cy}) DLU";
        }
        return applied;
    }

    private void ApplyText()
    {
        if (_canvas.Selected?.Node is not { Item: { } item, DialogKey: { } key }) return;
        var nodeKey = _canvas.Selected.Key;
        try
        {
            if (_session.SetControlText(key, item, _text.Text))
            {
                _canvas.InvalidateDialog(key);
                FillGrid();
                _canvas.RefreshAfterCommit(nodeKey);
                _status.Text = $"控件 {item.Id} 文本已写入（等长）";
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "文本未应用", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ApplyRect()
    {
        if (_canvas.Selected is { Node.Item: null } movable && movable.Node.Movable)
        {
            var node = movable.Node;
            var movableTarget = node.Space switch
            {
                RectSpace.SceneDevice => new Rectangle(
                    (int)_nx.Value, (int)_ny.Value, (int)_ncx.Value, (int)_ncy.Value),
                RectSpace.Scene => new Rectangle(
                    (int)Math.Round((double)_nx.Value * _metrics.ImageScale),
                    (int)Math.Round((double)_ny.Value * _metrics.ImageScale),
                    Math.Max(1, (int)Math.Round((double)_ncx.Value * _metrics.ImageScale)),
                    Math.Max(1, (int)Math.Round((double)_ncy.Value * _metrics.ImageScale))),
                _ => Rectangle.Empty
            };
            if (movableTarget.Width <= 0 || movableTarget.Height <= 0) return;
            if (CommitRect(movable, movableTarget))
            {
                _canvas.RefreshAfterCommit(node.Key);
                _status.Text = $"{node.Key} → {movableTarget.X},{movableTarget.Y}（布局层 + 实机标签表）";
            }
            return;
        }

        if (_canvas.Selected?.Node is not { Item: { } item, DialogKey: { } key }) return;
        var nodeKey = _canvas.Selected.Key;
        var parent = _canvas.Nodes.FirstOrDefault(n =>
            string.Equals(n.Key, _canvas.Selected.Node.ParentKey, StringComparison.OrdinalIgnoreCase));
        var parentBounds = parent?.Bounds ?? new Rectangle(0, 0, _scene!.Width, _scene!.Height);
        var target = new Rectangle(
            parentBounds.X + (int)Math.Round((double)_nx.Value * _unit.X),
            parentBounds.Y + (int)Math.Round((double)_ny.Value * _unit.Y),
            Math.Max(1, (int)Math.Round((double)_ncx.Value * _unit.X)),
            Math.Max(1, (int)Math.Round((double)_ncy.Value * _unit.Y)));

        if (_session.SetControlRect(key, item, target, parentBounds))
        {
            _canvas.InvalidateDialog(key);
            FillGrid();
            _canvas.RefreshAfterCommit(nodeKey);
            _status.Text = $"{item.Id} → ({item.X},{item.Y},{item.Cx},{item.Cy}) DLU";
        }
    }

    private void ApplyGrid()
    {
        if (_scene == null || _canvas.Selected?.Node is not { Grid: { } grid } node)
        {
            _status.Text = "当前节点没有图鉴网格（仅 S16.gallery 等 GridSpec 节点可改）";
            return;
        }

        grid.Cols = (int)_gcols.Value;
        grid.Rows = (int)_grows.Value;
        grid.CellW = (int)_gcellw.Value;
        grid.CellH = (int)_gcellh.Value;
        grid.GapX = (int)_ggapx.Value;
        grid.GapY = (int)_ggapy.Value;

        SceneLayoutStore.SetGrid(_scene.Id, node.Key, grid);
        SceneLayoutStore.Save(); _layoutDirty = true;
        _canvas.InvalidateCompose();
        _status.Text = $"{node.Key} 图鉴网格 {grid.Cols}×{grid.Rows} · 单元 {grid.CellW}×{grid.CellH} · " +
                       $"间距 {grid.GapX}/{grid.GapY}（预览布局，不改 EXE）";
    }

    private void ApplyImageDisplay()
    {
        if (_scene == null || _canvas.Selected == null) return;
        var node = _canvas.Selected.Node;
        if (node.Kind is not (NodeKind.BackgroundImage or NodeKind.Icon or NodeKind.Placeholder)) return;

        var fit = _fit.SelectedIndex switch
        {
            1 => FitMode.Contain,
            2 => FitMode.Cover,
            3 => FitMode.Native,
            _ => FitMode.Stretch
        };
        double scale = (double)_nscale.Value / 100.0;
        double opacity = (double)_nopacity.Value / 100.0;
        SceneLayoutStore.SetImageDisplay(_scene.Id, node.Key, scale, fit, opacity);
        SceneLayoutStore.Save(); _layoutDirty = true;
        node.Scale = scale;
        node.Fit = fit;
        node.Opacity = opacity;
        _canvas.InvalidateCompose();
        _status.Text = $"{node.Key} 显示 {scale * 100:0}% · {fit} · 不透明 {opacity * 100:0}%（位置固定，仅布局层）";
    }

    private void ApplyTransform()
    {
        if (_canvas.Selected == null) return;
        var node = _canvas.Selected.Node;
        node.RotationDeg = (double)_nrot.Value;
        node.FlipX = _flipX.Checked;
        node.FlipY = _flipY.Checked;
        node.Fit = _fit.SelectedIndex switch
        {
            1 => FitMode.Contain,
            2 => FitMode.Cover,
            3 => FitMode.Native,
            _ => FitMode.Stretch
        };
        if (node.Item != null) node.Rasterize = true;
        _canvas.InvalidateCompose();
        _status.Text = $"{node.Key}：变换已应用（{(node.Item != null ? "控件已栅格化，" : "")}仅布局层，不写回 exe）";
    }

    private void ApplyDialogSize()
    {
        if (_canvas.Selected?.Node.DialogKey is not { } key) return;
        var resource = _workspace.Dialogs.Find(key);
        if (resource == null) return;

        var risk = DialogResizeAdvisor.Assess(resource, _canvas.Selected.Node, (short)_ncx.Value, (short)_ncy.Value);
        if (risk.Blocked)
        {
            MessageBox.Show(this, risk.Message, "无法修改尺寸", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (risk.Level == "warning"
            && MessageBox.Show(this, risk.Message + "\n\n仍然继续？", "风险提示", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) != DialogResult.Yes)
            return;

        var (applied, detail) = _session.ResizeDialog(key, (short)_ncx.Value, (short)_ncy.Value);
        if (applied)
        {
            var keyName = _canvas.Selected.Node.Key;
            SceneBuilder.Build(_scene!, _workspace.Dialogs);
            _canvas.InvalidateDialog(key);

            // 画布随页框客户区尺寸变化。
            _metrics = CanvasMetrics.ForScene(_document, _scene!, _workspace.Dialogs);
            _canvas.Load(_scene!, _workspace.Dialogs, _metrics, _cache, _hints);
            LoadSceneReference();
            FillGrid();
            _canvas.SelectByKey(keyName);
            _status.Text = $"{detail} · 画布 {_metrics.Width}×{_metrics.Height}";
        }
    }

    private void UndoLast()
    {
        if (_scene == null || !_session.Undo.CanUndo) return;
        var key = _canvas.Selected?.Key;
        _session.Undo.Undo();
        AfterHistory(key, "已撤销");
    }

    private void RedoLast()
    {
        if (_scene == null || !_session.Undo.CanRedo) return;
        var key = _canvas.Selected?.Key;
        _session.Undo.Redo();
        AfterHistory(key, "已重做");
    }

    private void AfterHistory(string? key, string message)
    {
        var previous = _metrics;
        SceneBuilder.Build(_scene!, _workspace.Dialogs);
        _metrics = CanvasMetrics.ForScene(_document, _scene!, _workspace.Dialogs);
        _canvas.InvalidateDialogs();
        if (_metrics.Width != previous.Width || _metrics.Height != previous.Height)
        {
            _canvas.Load(_scene!, _workspace.Dialogs, _metrics, _cache, _hints);
            LoadSceneReference();
        }
        _canvas.RefreshAfterCommit(key);
        FillGrid();
        _status.Text = message;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.Z))
        {
            UndoLast();
            return true;
        }
        if (keyData == (Keys.Control | Keys.Y) || keyData == (Keys.Control | Keys.Shift | Keys.Z))
        {
            RedoLast();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void LoadSceneReference()
    {
        _referenceBitmap?.Dispose();
        _referenceBitmap = null;
        _reference = SceneReferenceStore.Get(_scene!.Id) ?? new SceneReference();
        if (!string.IsNullOrWhiteSpace(_reference.Path) && File.Exists(_reference.Path))
            _referenceBitmap = LoadBitmapCopy(_reference.Path);

        SyncReferenceInputs();
        _canvas.ReferenceEditMode = _refDrag.Checked;
        _canvas.SetReference(_referenceBitmap, _reference);
    }

    private void SyncReferenceInputs()
    {
        _syncingReference = true;
        try
        {
            _refX.Value = Math.Clamp(_reference.OffsetX, (int)_refX.Minimum, (int)_refX.Maximum);
            _refY.Value = Math.Clamp(_reference.OffsetY, (int)_refY.Minimum, (int)_refY.Maximum);
            _refScale.Value = Math.Clamp((decimal)(_reference.Scale * 100), _refScale.Minimum, _refScale.Maximum);
            _refOpacity.Value = Math.Clamp((decimal)(_reference.Opacity * 100), _refOpacity.Minimum, _refOpacity.Maximum);
            _refVisible.Checked = _reference.Visible;
            _liveMode.Checked = _reference.Live;
            _refInfo.Text = _referenceBitmap == null
                ? "未载入实机截图（可载入 PNG/JPG/BMP 或抓取运行中的游戏窗口）"
                : $"{Path.GetFileName(_reference.Path)} · {_referenceBitmap.Width}×{_referenceBitmap.Height}";
        }
        finally
        {
            _syncingReference = false;
        }
    }

    private void OnReferenceInputChanged()
    {
        if (_syncingReference) return;
        ApplyReferenceSettings();
    }

    private void ApplyReferenceSettings()
    {
        _reference.OffsetX = (int)_refX.Value;
        _reference.OffsetY = (int)_refY.Value;
        _reference.Scale = Math.Clamp((double)_refScale.Value / 100.0, 0.1, 4.0);
        _reference.Opacity = Math.Clamp((double)_refOpacity.Value / 100.0, 0, 1);
        _reference.Visible = _refVisible.Checked;
        _reference.Live = _liveMode.Checked;
        _canvas.ReferenceEditMode = _refDrag.Checked;
        _canvas.SetReference(_referenceBitmap, _reference);
    }

    private void LoadReferenceFromFile()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "载入实机截图",
            Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp|所有文件|*.*"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var bitmap = LoadBitmapCopy(dialog.FileName);
        if (bitmap == null)
        {
            MessageBox.Show(this, "截图无法解码。", "载入失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _referenceBitmap?.Dispose();
        _referenceBitmap = bitmap;
        _reference.Path = dialog.FileName;
        ApplyReferenceSettings();
        SyncReferenceInputs();
        _status.Text = $"已载入实机截图：{Path.GetFileName(dialog.FileName)}（{bitmap.Width}×{bitmap.Height}）";
    }

    private void CaptureReference()
    {
        if (_scene == null) return;
        var path = Path.Combine(Path.GetTempPath(), $"uimanager-live-{_scene.Id}-{DateTime.Now:HHmmss}.png");
        var result = GameCapture.Capture(path);
        if (result == null)
        {
            MessageBox.Show(this, "未找到正在运行的游戏窗口（类名 SOUSOU 或 Ekd5 进程）。", "抓取实机",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var bitmap = LoadBitmapCopy(path);
        if (bitmap == null)
        {
            MessageBox.Show(this, "抓取到的截图无法解码。", "抓取实机", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _referenceBitmap?.Dispose();
        _referenceBitmap = bitmap;
        _reference.Path = path;
        _reference.OffsetX = 0;
        _reference.OffsetY = 0;
        ApplyReferenceSettings();
        SyncReferenceInputs();
        _status.Text = $"已抓取实机窗口 {result.ClientWidth}×{result.ClientHeight}（DPI {result.Dpi}）";
    }

    private void FitReferenceToCanvas()
    {
        if (_referenceBitmap == null) return;
        double scale = Math.Min((double)_metrics.Width / _referenceBitmap.Width,
            (double)_metrics.Height / _referenceBitmap.Height);
        _reference.Scale = Math.Clamp(scale, 0.1, 4.0);
        _reference.OffsetX = (int)Math.Round((_metrics.Width - _referenceBitmap.Width * _reference.Scale) / 2);
        _reference.OffsetY = (int)Math.Round((_metrics.Height - _referenceBitmap.Height * _reference.Scale) / 2);
        ApplyReferenceSettings();
        SyncReferenceInputs();
    }

    private void SaveReference()
    {
        if (_scene == null) return;
        ApplyReferenceSettings();
        SceneReferenceStore.Set(_scene.Id, _reference);
        SceneReferenceStore.Save();
        _status.Text = $"已保存 {_scene.Id} 实机对齐（offset {_reference.OffsetX},{_reference.OffsetY} · {_reference.Scale * 100:0.##}%）";
    }

    private void BuildParityReport()
    {
        if (_scene == null || _referenceBitmap == null)
        {
            MessageBox.Show(this, "请先载入实机截图。", "对比报告", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Title = "保存对比报告",
            FileName = $"parity-{_scene.Id}-{DateTime.Now:yyyyMMdd-HHmmss}.png",
            Filter = "PNG|*.png"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        SceneBuilder.Build(_scene, _workspace.Dialogs);
        using var dialogCache = new DialogBitmapCache(_workspace.EmbeddedAssets);
        var render = SceneComposer.Render(_scene, _workspace.Dialogs, _metrics, _cache, dialogCache,
            new SceneRenderOptions { ShowHints = false, ShowScreenFrame = false, Hints = _hints });
        var background = string.IsNullOrEmpty(_metrics.FrameNodeKey)
            ? Color.FromArgb(28, 28, 30)
            : Color.FromArgb(212, 208, 200);
        var (report, diff) = SceneParity.BuildReport(render.Bitmap, _referenceBitmap, _reference,
            render.Bitmap.Size, background);
        try
        {
            report.Save(dialog.FileName, ImageFormat.Png);
            _status.Text = $"对比报告：{Path.GetFileName(dialog.FileName)} · 差异像素 {diff:0.00}%";
        }
        finally
        {
            report.Dispose();
            render.Bitmap.Dispose();
            _canvas.InvalidateCompose();
        }
    }

    private static Bitmap? LoadBitmapCopy(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            using var stream = new MemoryStream(bytes);
            using var source = new Bitmap(stream);
            return new Bitmap(source);
        }
        catch
        {
            return null;
        }
    }

    public IReadOnlyList<FileChange> BuildChanges()
    {
        ApplyTitleLabelsIfNeeded();
        return _session.BuildChanges();
    }

    private void ApplyTitleLabelsIfNeeded()
    {
        if (_skipTitleLabelPatch) return;
        if (!TitleLabelPatch.IsApplicable(_workspace.ExeBytes))
        {
            _status.Text = $"当前 profile（{_document.Profile}）未接入艺术字写回：位置已保存在布局 JSON，游戏内不生效；6.6 已定位 4 处 imul40 站点，待下一轮接入补丁。";
            return;
        }

        var scene = _document.Find("S01");
        if (scene == null) return;
        var labels = scene.Nodes
            .Where(n => n.Key.StartsWith("S01.artlabel.", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.Key, StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToArray();
        if (labels.Length != 4) return;

        var positions = labels
            .Select(n => TitleLabelPatch.ToBuffer(new Point(n.Rect.X, n.Rect.Y)))
            .ToArray();
        try
        {
            _session.ApplyTitleLabels(positions);
        }
        catch (Exception ex)
        {
            _status.Text = $"实机标签表未写入：{ex.Message}";
        }
    }

    private void RestoreTitleLabels()
    {
        try
        {
            _session.RestoreTitleLabels();
            _skipTitleLabelPatch = true;
            _status.Text = "已恢复标题标签原始代码；保存后写入（本次不再自动应用标签表）";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "还原失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    public void DiscardChanges()
    {
        _skipTitleLabelPatch = false;
        if (!_session.HasChanges) return;
        _session.Discard();
        _workspace.ReloadDialogs();
        _canvas.InvalidateDialogs();
        var current = _scene?.Id;
        OnSceneSelected();
        if (current != null) SelectScene(current);
    }

    public void SelectScene(string id)
    {
        foreach (TreeNode group in _tree.Nodes)
            foreach (TreeNode node in group.Nodes)
                if (node.Tag is UiScene scene && string.Equals(scene.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    _tree.SelectedNode = node;
                    return;
                }
    }

    public void ApplyFilter(string text)
    {
        _tree.BeginUpdate();
        foreach (TreeNode group in _tree.Nodes)
        {
            int visible = 0;
            foreach (TreeNode node in group.Nodes)
            {
                bool match = text.Length == 0 ||
                             (node.Tag is UiScene scene &&
                              (scene.Name.Contains(text, StringComparison.OrdinalIgnoreCase)
                               || scene.Id.Contains(text, StringComparison.OrdinalIgnoreCase)));
                node.BackColor = match ? Color.Empty : SystemColors.Window;
                node.ForeColor = match ? SystemColors.WindowText : Color.Silver;
                if (match) visible++;
            }
            group.Expand();
            _ = visible;
        }
        _tree.EndUpdate();
    }

    public SceneCanvas Canvas => _canvas;

    protected override void Dispose(bool disposing)
    {
        if (disposing) _cache.Dispose();
        base.Dispose(disposing);
    }
}
