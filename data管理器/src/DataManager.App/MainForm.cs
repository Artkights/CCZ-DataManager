﻿using System.Data;
using System.Globalization;
using DataManager.Core.Binary;
using DataManager.Core.Csv;
using DataManager.Core.Domain;
using DataManager.Core.Editing;
using DataManager.Core.Models;
using DataManager.Core.Migration;
using DataManager.Core.TableDefinitions;
using DataManager.Images;
using ImageManager.App;
using Ccz.ManagerUi;
using TerrainMapManager.App;

namespace DataManager.App;

public sealed partial class MainForm : Form
{
    private readonly Icon _applicationIcon;
    private ProjectWorkspace _workspace = new();
    private readonly ListBox _moduleList = new();
    private readonly TabControl _moduleTabs = new() { Dock = DockStyle.Fill, Height = 34 };
    private readonly ListBox _entityList = new();
    private readonly SearchableIdComboBox _quickLookup = new() { Width = 260, Visible = false };
    private readonly ComboBox _tableSelector = new() { IntegralHeight = false };
    private readonly ComboBox _profileSelector = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly ComboBox _variantSelector = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 250 };
    private readonly DataGridView _grid = new BufferedDataGridView();
    private readonly Label _scanLabel = new();
    private readonly ToolTip _shellTips = new() { AutoPopDelay = 20000 };
    private readonly Label _dirtyLabel = new();
    private readonly Label _statusLabel = new();
    private readonly TextBox _diagnosticBox = new();
    private readonly PictureBox _resourcePreview = new() { Dock = DockStyle.Right, Width = 220, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(248, 248, 248), Visible = false };
    private readonly TextBox _historyFilter = new() { Width = 260, PlaceholderText = "按时间、模块、文件或字段筛选历史", Visible = false };
    private readonly CheckBox _hideEmpty = new() { Text = "隐藏空白行", AutoSize = true };
    private readonly Button _saveButton = new() { Text = "保存", AutoSize = true };
    private readonly Button _undoButton = new() { Text = "撤回", AutoSize = true };
    private readonly Button _redoButton = new() { Text = "前进", AutoSize = true };
    private readonly Button _historyUndoButton = new() { Text = "历史撤回", AutoSize = true };
    private readonly Button _historyRedoButton = new() { Text = "历史前进", AutoSize = true };
    private readonly Button _batchButton = new() { Text = "批量修改", AutoSize = true };
    private readonly Button _copyButton = new() { Text = "复制", AutoSize = true, Visible = false };
    private readonly Button _numberButton = new() { Text = "人物编号", AutoSize = true, Visible = false };
    private readonly Button _importButton = new() { Text = "导入", AutoSize = true };
    private readonly Button _exportButton = new() { Text = "导出", AutoSize = true };
    private readonly Button _scanButton = new() { Text = "重新扫描", AutoSize = true };
    private readonly Button _migrationButton = new() { Text = "一键迁移", AutoSize = true };
    private readonly Button _diagnosticsButton = new() { Text = "诊断详情", AutoSize = true };
    private readonly Button _resourceAddButton = new() { Text = "资源新增", AutoSize = true, Visible = false };
    private readonly Button _resourceReplaceButton = new() { Text = "资源替换", AutoSize = true, Visible = false };
    private readonly Button _resourceDeleteButton = new() { Text = "资源删除", AutoSize = true, Visible = false };
    private TableDocument? _currentDocument;
    private string? _currentModule;
    private readonly Dictionary<(DataRow Row, string Column), object?> _editingValues = new();
    private bool _suppressGridEvents;
    private bool _suppressProfileEvents;
    private bool _resourceModule;
    private ResourceCatalogAdapter? _resourceAdapter = new();
    private BusinessEditorPanel _businessEditor;
    private readonly Dictionary<BusinessPageKind, BusinessEditorPanel> _businessEditors = [];
    private readonly Dictionary<string, string> _moduleTables = new(StringComparer.Ordinal);
    private string? _activeModuleKey;
    private bool _bindingModule;
    private readonly IntegratedResourcePanel _imageEditor;
    private BusinessPageKind? _businessKind;
    private bool _selectingBusinessEntity;
    private bool _refreshingResourceCategories;
    private bool _restoringTableSelection;
    private readonly Dictionary<string, UnifiedHistoryEntry> _historyEntries = new(StringComparer.Ordinal);
    private ByteTextInputGuard? _gridTextGuard;
    private TextBoxBase? _guardedGridEditor;
    private readonly Label _gridBudget = new() { Dock = DockStyle.Bottom, Height = 26, Visible = false, TextAlign = ContentAlignment.MiddleLeft };
    private bool HasPendingChanges => HasDataChanges || _terrainEditor?.HasPendingChanges == true;
    private bool HasDataChanges => _workspace.IsDirty || _businessEditors.Values.Any(editor => editor.HasPendingChanges) ||
        _grid.IsCurrentCellDirty || (_gridTextGuard?.HasPendingChanges == true && _grid.IsCurrentCellInEditMode) ||
        _battleFormulaPanel.HasPendingChanges || HasAnyEngineChanges || _constantDraft.Count > 0 || _transformPanel.HasPendingInput;

    public MainForm(bool openDefaultProject = true)
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        _rangeCatalog = new WorkspaceRangeCatalog(_resourceAdapter!);
        _applicationIcon = LoadApplicationIcon();
        Icon = _applicationIcon;
        _imageEditor = new IntegratedResourcePanel(_resourceAdapter) { Visible = false };
        _engineDetail = new EngineEffectDetailPanel { Visible = false };
        _businessEditor = CreateBusinessEditor();
        _businessEditors[BusinessPageKind.Persons] = _businessEditor;
        _imageEditor.CategoriesChanged += () => RefreshResourceCategories();
        _imageEditor.ResourcesChanged += RefreshBusinessResourcePickers;
        InitializeConstantsPanel();
        InitializeBattleFormulaPanel();
        InitializeUpdateCheckPanel();
        InitializeRangeManagement();
        InitializeTerrainEditor();
        Text = $"data 与形象管理器 - 曹操传加强版 6.4/6.5/6.6 · {Application.ProductVersion.Split('+')[0]}";
        StartPosition = FormStartPosition.CenterScreen;
        Width = 1500;
        Height = 900;
        MinimumSize = new Size(1100, 650);
        KeyPreview = true;
        FormClosing += OnFormClosing;
        SuspendLayout();
        try { BuildLayout(); }
        finally { ResumeLayout(true); }
        WireEvents();
        if (openDefaultProject)
            Shown += (_, _) =>
            {
                // Shown can be queued after a caller has already loaded an
                // explicit project. Never replace that selection at startup.
                if (string.IsNullOrWhiteSpace(_workspace.RootPath)) OpenDefaultOrPrompt();
                StartAutoUpdateCheck();
            };
    }

    private void RefreshBusinessResourcePickers()
    {
        foreach (var editor in _businessEditors.Values.Distinct())
            if (!editor.IsDisposed && !editor.Disposing) editor.RefreshResourcePickers();
    }

    private static Icon LoadApplicationIcon()
    {
        const string resourceName = "DataManager.App.Assets.About.Doro-white.ico";
        Icon? associated = null;
        try
        {
            // The apphost carries the ICO selected by ApplicationIcon.  Use it
            // first so Explorer, the taskbar and the running window all share
            // the exact shell icon selected for the published executable.
            associated = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            // When the UI is hosted by the test runner or `dotnet`, its
            // associated icon belongs to that host rather than this app.
            if (!Path.GetFileName(Application.ExecutablePath).Equals("data管理器.exe", StringComparison.OrdinalIgnoreCase))
            {
                associated?.Dispose();
                associated = null;
            }
        }
        catch { /* fall through to the embedded copy */ }
        using var stream = typeof(MainForm).Assembly.GetManifestResourceStream(resourceName);
        if (stream == null)
        {
            associated?.Dispose();
            return (Icon)SystemIcons.Application.Clone();
        }
        using var embedded = new Icon(stream);
        // A test host or an unpacked development DLL can have an unrelated
        // associated icon.  The apphost's ApplicationIcon is accepted when
        // it carries the same ICO size; otherwise retain the embedded source
        // that is guaranteed to travel with the single-file executable.
        if (associated != null && associated.Size == embedded.Size) return associated;
        associated?.Dispose();
        return (Icon)embedded.Clone();
    }

    private void BuildLayout()
    {
        var toolStrip = ManagerUiStyle.CreateToolbar();
        foreach (var button in new[] { _saveButton, _undoButton, _redoButton, _historyUndoButton, _historyRedoButton, _batchButton, _copyButton, _numberButton, _importButton, _exportButton, _scanButton, _migrationButton, _diagnosticsButton, _resourceAddButton, _resourceReplaceButton, _resourceDeleteButton })
        {
            button.Margin = new Padding(0, 0, 6, 0);
            toolStrip.Controls.Add(button);
        }
        var rootButton = new Button { Text = "打开项目", AutoSize = true, Margin = new Padding(18, 0, 6, 0) };
        rootButton.Click += (_, _) => OpenProjectFromDialog();
        toolStrip.Controls.Add(rootButton);
        var settingsStrip = BuildQuerySettingsStrip();

        foreach (var profile in _workspace.AvailableProfiles)
        {
            _profileSelector.Items.Add(new ProfileChoice(profile.Id, profile.DisplayName));
        }

        var header = new Panel { Dock = DockStyle.Top, Height = 34, Padding = new Padding(8, 1, 8, 1) };
        ManagerUiStyle.ConfigureTabs(_moduleTabs);
        header.Controls.Add(_moduleTabs);

        var left = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
        left.Controls.Add(_entityList);
        _engineFilterHost.Controls.Add(_engineOnlyWithCalls);
        _engineFilterHost.Controls.Add(_engineItemBySelector);
        _engineFilterHost.Controls.Add(_engineShowEmptySelectors);
        _engineFilterHost.Controls.Add(_engineEntityFilter);
        left.Controls.Add(_engineFilterHost);
        _entityList.Dock = DockStyle.Fill;
        _entityList.Font = new Font(Font.FontFamily, 10.5f);
        _entityList.SelectionMode = SelectionMode.One;
        _entityList.HorizontalScrollbar = true;
        _entityList.IntegralHeight = false;
        _moduleList.Visible = false;
        _moduleList.Font = new Font(Font.FontFamily, 10.5f);
        _moduleList.SelectionMode = SelectionMode.One;

        var rightHeader = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 24, WrapContents = false, Padding = new Padding(4, 1, 4, 0) };
        rightHeader.Controls.Add(_dirtyLabel);
        _dirtyLabel.AutoSize = true;
        _dirtyLabel.ForeColor = Color.DarkOrange;
        rightHeader.Controls.Add(_statusLabel);
        _statusLabel.AutoSize = false;
        _statusLabel.Size = new Size(620, 24);
        _statusLabel.AutoEllipsis = true;
        rightHeader.Controls.Add(_historyFilter);
        void FitShellText()
        {
            // Window sizes and the existing acceptance matrix use physical
            // pixels; DPI scaling belongs to the content, not this window cap.
            if (MinimumSize != new Size(1100, 650)) MinimumSize = new Size(1100, 650);
            settingsStrip.PerformLayout();
            ManagerUiStyle.FitShellText(this, toolStrip, header, _moduleTabs);
            rightHeader.Height = Math.Max(24 * DeviceDpi / 96, Font.Height + 6);
        }
        _ = new LayoutScheduler(this, FitShellText);
        FitShellText();

        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.AutoGenerateColumns = true;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = true;
        _grid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
        _grid.RowHeadersWidth = 44;
        _grid.BackgroundColor = Color.White;
        _grid.BorderStyle = BorderStyle.FixedSingle;
        SelectionAppearance.Configure(_grid, preserveCurrentRow: true);

        _diagnosticBox.Dock = DockStyle.Bottom;
        _diagnosticBox.Height = 86;
        _diagnosticBox.Multiline = true;
        _diagnosticBox.ReadOnly = true;
        _diagnosticBox.ScrollBars = ScrollBars.Vertical;
        _diagnosticBox.BackColor = Color.FromArgb(250, 250, 250);
        _diagnosticBox.Visible = false;

        var editor = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 8, 8) };
        editor.Controls.Add(_resourcePreview);
        editor.Controls.Add(_grid);
        editor.Controls.Add(_businessEditor);
        editor.Controls.Add(_imageEditor);
        editor.Controls.Add(_engineDetail);
        editor.Controls.Add(_engineItemAssignments);
        editor.Controls.Add(_engineSelectorAssignments);
        editor.Controls.Add(_engineJobAssignments);
        editor.Controls.Add(_enginePersonAssignments);
        editor.Controls.Add(_transformPanel);
        editor.Controls.Add(_engineSubTabs);
        editor.Controls.Add(_constantPanel);
        editor.Controls.Add(_battleFormulaPanel);
        editor.Controls.Add(_updateCheckPanel);
        editor.Controls.Add(_rangeHost);
        editor.Controls.Add(_terrainHost);
        editor.Controls.Add(_diagnosticBox);
        editor.Controls.Add(_gridBudget);
        _gridBudget.SizeChanged += (_, _) => RefreshGridBudget();
        editor.Controls.Add(rightHeader);
        editor.Controls.Add(_emptyQueryLabel);

        var split = new SplitContainer { Size = new Size(Width - 24, Height - 180), Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, IsSplitterFixed = true };
        _navigationSplit = split;
        split.Panel1MinSize = 180;
        split.Panel2MinSize = 480;
        split.SplitterDistance = 246;
        split.Panel1.Controls.Add(left);
        split.Panel2.Controls.Add(editor);

        Controls.Add(split);
        Controls.Add(header);
        Controls.Add(settingsStrip);
        Controls.Add(toolStrip);
        _scanLabel.Text = "未打开项目";
        _dirtyLabel.Text = "无未保存修改";
        _statusLabel.Text = "就绪";
    }

    private void WireEvents()
    {
        _moduleList.SelectedIndexChanged += (_, _) => SelectModule();
        _moduleTabs.SelectedIndexChanged += (_, _) => { if (!_bindingModule) SelectModuleTab(); };
        _moduleTabs.Deselecting += (_, e) =>
        {
            if (_bindingModule) return;
            if (!PreparePendingEdits()) { e.Cancel = true; return; }
            if (e.TabPage?.Tag as string == "__engine" && !ConfirmLeaveEngine()) e.Cancel = true;
            if (e.TabPage?.Tag as string == FormulaTabKey && !ConfirmLeaveFormula()) e.Cancel = true;
            if (e.TabPage?.Tag as string == TerrainTabKey && _terrainEditor?.ConfirmLeave() == TerrainLeaveDecision.Cancel) e.Cancel = true;
        };
        _entityList.SelectedIndexChanged += (_, _) => SelectEntity();
        _entityList.DoubleClick += (_, _) =>
        {
            // Left-list names are derived from the Ekd5.exe name pool; double-click
            // focuses the detail page's editable name slot so the derivation and
            // the write target stay visible in one place.
            if (IsEngineTab && EngineSubpage == EnginePage.Effects && _entityList.SelectedItem is EngineEffectChoice)
                _engineDetail.BeginRename();
        };
        _entityList.KeyDown += (_, args) =>
        {
            if (args.KeyCode == Keys.F2 && IsEngineTab && EngineSubpage == EnginePage.Effects &&
                _entityList.SelectedItem is EngineEffectChoice)
            {
                _engineDetail.BeginRename();
                args.Handled = true;
            }
        };
        _entityList.MouseMove += (_, args) =>
        {
            var index = _entityList.IndexFromPoint(args.Location);
            var text = _resourceModule && index >= 0 && _entityList.Items[index] is ResourceChoice resource
                ? resource.Name
                : index >= 0 && _entityList.Items[index] is BattleFormulaChoice formula
                    ? formula.DisplayName
                    : index >= 0 && _entityList.Items[index] is TerrainChoice terrain && IsTerrainTab
                        ? TerrainTooltip(terrain) ?? string.Empty
                        : index >= 0 ? _entityList.Items[index].ToString() ?? string.Empty : string.Empty;
            if (IsEngineTab && EngineSubpage == EnginePage.Effects && index >= 0 &&
                _entityList.Items[index] is EngineEffectChoice)
                text += Environment.NewLine + "双击或按 F2 改名（来源：Ekd5.exe 特效名称池）";
            if (_shellTips.GetToolTip(_entityList) != text) _shellTips.SetToolTip(_entityList, text);
        };
        _entityList.MouseLeave += (_, _) => _shellTips.SetToolTip(_entityList, string.Empty);
        _tableSelector.SelectedIndexChanged += (_, _) => { if (!_bindingModule) SelectTable(); };
        _hideEmpty.CheckedChanged += (_, _) => ChangeHideEmptyFilter();
        _engineOnlyWithCalls.CheckedChanged += (_, _) => EngineFilterChanged();
        _engineDetail.PendingChangesChanged += (_, _) =>
        {
            RefreshDirtyState();
            if (!IsEngineTab || EngineSubpage != EnginePage.Effects || _engineDetail.CurrentEffectId is not int id) return;
            var name = EngineRowName(id);
            if (_entityList.SelectedItem is EngineEffectChoice current && current.Id == id &&
                (current.Name != name || current.Pending != _engineDetail.IsPending(id)))
            {
                PopulateEngineEntityList();
                _quickLookup.SetOptions(_engineRows.Select(row => new IdNameOption(row.EffectId, EngineRowName(row.EffectId))));
                SetEngineLookup(id);
            }
        };
        _engineDetail.WriteCompleted += (_, _) => EngineWriteCompleted();
        InitializeEngineAssignmentNavigation();
        _transformPanel.PendingChangesChanged += (_, _) => RefreshDirtyState();
        _grid.CellBeginEdit += GridCellBeginEdit;
        _grid.CellValidating += GridCellValidating;
        _grid.CellValueChanged += GridCellValueChanged;
        _grid.EditingControlShowing += GridEditingControlShowing;
        _grid.CellEndEdit += (_, _) => { _gridTextGuard?.MarkSubmitted(); _gridBudget.Visible = false; };
        _grid.SelectionChanged += (_, _) =>
        {
            if (!_resourceModule) { ShowCurrentFieldDetails(); SyncQuerySelectionFromGrid(); }
        };
        _grid.KeyDown += GridKeyDown;
        _grid.DataError += (_, e) =>
        {
            e.ThrowException = false;
            SetStatus("输入值格式不正确，已保留原值。", true);
        };
        _saveButton.Click += (_, _) => SaveProject();
        _undoButton.Click += (_, _) => DraftUndo();
        _redoButton.Click += (_, _) => DraftRedo();
        _historyUndoButton.Click += (_, _) => HistoryUndo();
        _historyRedoButton.Click += (_, _) => HistoryRedo();
        _batchButton.Click += (_, _) => OpenBatchDialog();
        _copyButton.Click += (_, _) => OpenCopyDialog();
        _numberButton.Click += (_, _) => OpenPersonIdRemapDialog();
        _shellTips.SetToolTip(_copyButton, "将当前业务条目的可编辑字段批量复制到指定编号范围（不含名称和全局共享池）");
        _shellTips.SetToolTip(_numberButton, "批量调整人物 DATA 编号，并同步人物专属数据与引用");
        _importButton.Click += (_, _) => ImportCsv();
        _exportButton.Click += (_, _) => ExportCsv();
        _scanButton.Click += (_, _) => Rescan();
        _migrationButton.Click += (_, _) => RunMigrationWizard();
        _diagnosticsButton.Click += (_, _) => _diagnosticBox.Visible = !_diagnosticBox.Visible;
        _resourceAddButton.Click += (_, _) => MutateResourceAppend();
        _resourceReplaceButton.Click += (_, _) => MutateResourceReplace();
        _resourceDeleteButton.Click += (_, _) => MutateResourceDelete();
        _historyFilter.TextChanged += (_, _) => ApplyHistoryFilter();
        _profileSelector.SelectedIndexChanged += (_, _) => ProfileSelectionChanged();
        _variantSelector.SelectedIndexChanged += (_, _) => VariantSelectionChanged();
        _quickLookup.SelectionChangeCommitted += (_, _) => { if (_quickLookup.TryGetSelectedId(out var id)) SelectEntityById(id); };
        _quickLookup.UnknownValueSubmitted += (_, id) =>
        {
            if (_resourceModule) return;
            SelectEntityById(id);
        };

    }

    private void RunMigrationWizard()
    {
        if (!PreparePendingEdits()) return;
        if (!ConfirmLeaveFormula()) return;
        using var sourceDialog = new FolderBrowserDialog { Description = "选择迁移源基底（源 → 目标）" };
        if (sourceDialog.ShowDialog(this) != DialogResult.OK) return;
        using var targetDialog = new FolderBrowserDialog { Description = "选择迁移目标基底（源 → 目标）" };
        if (targetDialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var sourcePath = MigrationService.ResolveProjectRoot(sourceDialog.SelectedPath);
            var targetPath = MigrationService.ResolveProjectRoot(targetDialog.SelectedPath);
            if (string.Equals(sourcePath, targetPath, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "源基底和目标基底不能相同。", "一键迁移", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var sourceIsOpen = string.Equals(_workspace.RootPath, sourcePath, StringComparison.OrdinalIgnoreCase);
            var targetIsOpen = string.Equals(_workspace.RootPath, targetPath, StringComparison.OrdinalIgnoreCase);
            if ((sourceIsOpen || targetIsOpen) && HasPendingChanges && !ConfirmDiscardOrSave("迁移当前项目")) return;
            var service = new MigrationService(new ImageMigrationResourceConverter());
            var sourceProfile = sourceIsOpen ? _workspace.ActiveProfile.ProfileId : null;
            var sourceVariant = sourceIsOpen ? _workspace.ActiveProfile.VariantId : null;
            var targetProfile = targetIsOpen ? _workspace.ActiveProfile.ProfileId : null;
            var targetVariant = targetIsOpen ? _workspace.ActiveProfile.VariantId : null;
            var plan = MigrationProgressDialog.Run(this, "正在分析迁移差异", (progress, cancellationToken) =>
                service.Preview(sourcePath, targetPath, sourceProfile, sourceVariant, targetProfile, targetVariant, progress, cancellationToken));
            var changed = plan.WritableChanges.Count;
            var incompatible = plan.Changes.Count(change => change.Kind is MigrationChangeKind.Incompatible or MigrationChangeKind.MissingSourceTable or MigrationChangeKind.MissingTargetTable);
            var ignored = plan.IgnoredChanges.Count;
            var resources = plan.Changes.Count(change => change.Kind is MigrationChangeKind.ResourceAdded or MigrationChangeKind.ResourceChanged);
            var preview = string.Join(Environment.NewLine, plan.Changes.Take(18).Select(change =>
                $"{change.TableKey} ID={change.Id} {change.FieldName}: {change.DisplayValue(change.TargetValue)} -> {change.DisplayValue(change.SourceValue)}"));
            var message = $"源：{plan.SourceProfileId}/{plan.SourceVariantId}{Environment.NewLine}" +
                          $"目标：{plan.TargetProfileId}/{plan.TargetVariantId}{Environment.NewLine}" +
                          $"可迁移差异：{changed}（资源 {resources}）；不可映射/缺失：{incompatible}；整段忽略：{ignored}{Environment.NewLine}{Environment.NewLine}" +
                          (preview.Length == 0 ? "没有可展示的差异。" : preview) +
                          (plan.Changes.Count > 18 ? Environment.NewLine + "……其余差异请查看迁移报告。" : string.Empty) +
                          Environment.NewLine + Environment.NewLine +
                          "进入逐项选择后，默认全部跳过；目标目录会先创建备份。";
            if (MessageBox.Show(this, message, "迁移差异预览", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
            using var review = new MigrationReviewDialog(plan);
            if (review.ShowDialog(this) != DialogResult.OK) return;
            if (review.Choices.Count == 0)
            {
                SetStatus("迁移已取消：未选择任何需要应用的差异。");
                return;
            }
            var choices = review.Choices.ToDictionary(pair => pair.Key, pair => pair.Value);
            var result = MigrationProgressDialog.Run(this, "正在执行迁移", (progress, cancellationToken) =>
                service.Apply(plan, choices, progress: progress, cancellationToken: cancellationToken));
            var resultText = string.Join(Environment.NewLine, result.Messages);
            resultText = $"已应用 {result.AppliedChanges:N0} 项，跳过 {result.SkippedChanges:N0} 项。" + Environment.NewLine + resultText;
            if (result.Success && incompatible > 0)
                resultText += Environment.NewLine + $"本次仅完成所选兼容项；仍有 {incompatible:N0} 项不可映射/缺失，未自动写入。具体原因已保存在迁移日志的 Unmapped 中。";
            if (result.Success && ignored > 0)
                resultText += Environment.NewLine + $"有 {ignored:N0} 个逻辑段按迁移策略或目标支持能力忽略，未写入目标。详情已保存在迁移日志的 Ignored 中。";
            var appearanceWarning = result.AppearanceSync?.HasWarnings == true || result.Messages.Any(text => text.StartsWith("图片关联存档同步已跳过：", StringComparison.Ordinal));
            MessageBox.Show(this, resultText + (result.BackupPath == null ? string.Empty : Environment.NewLine + $"备份：{result.BackupPath}"),
                result.Success ? appearanceWarning ? "形象已保存，部分存档未同步" : "所选迁移项已完成" : "迁移失败", MessageBoxButtons.OK,
                result.Success ? appearanceWarning ? MessageBoxIcon.Warning : MessageBoxIcon.Information : MessageBoxIcon.Error);
            if (result.Success && string.Equals(_workspace.RootPath, plan.TargetRoot, StringComparison.OrdinalIgnoreCase))
            {
                var report = _workspace.Open(plan.TargetRoot, plan.TargetProfileId, plan.TargetVariantId);
                ApplyOpenedProject(report, plan.TargetRoot);
            }
        }
        catch (OperationCanceledException)
        {
            SetStatus("迁移已取消，目标未提交修改。");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"迁移未完成：{ex.Message}", "一键迁移", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private string? GetSelectedResourceKey()
    {
        if (!_resourceModule || _grid.CurrentRow == null || !_grid.Columns.Contains("资源键"))
        {
            MessageBox.Show(this, "请先在图片设定页选择一个资源。", "资源操作", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return null;
        }
        var key = Convert.ToString(_grid.CurrentRow.Cells["资源键"].Value, CultureInfo.InvariantCulture);
        return string.IsNullOrWhiteSpace(key) ? null : key;
    }

    private void MutateResourceAppend()
    {
        var key = GetSelectedResourceKey();
        if (key == null || string.IsNullOrWhiteSpace(_workspace.RootPath)) return;
        using var dialog = new OpenFileDialog { Multiselect = true, Filter = "图片素材|*.bmp;*.png;*.jpg;*.jpeg;*.gif;*.tif;*.tiff;*.ico;*.webp|动画资源包|*.e5;*.bin|所有文件|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var result = (_resourceAdapter ??= new ResourceCatalogAdapter()).Append(_workspace.RootPath, key, dialog.FileNames);
            ShowMutationResult(result);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "资源新增失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void MutateResourceReplace()
    {
        var key = GetSelectedResourceKey();
        if (key == null || string.IsNullOrWhiteSpace(_workspace.RootPath)) return;
        var idsText = PromptText("要替换的逻辑 ID（多个用逗号分隔）", "0");
        if (idsText == null) return;
        var ids = ParseIds(idsText);
        if (ids.Count == 0) return;
        using var dialog = new OpenFileDialog { Multiselect = true, Filter = "图片素材|*.bmp;*.png;*.jpg;*.jpeg;*.gif;*.tif;*.tiff;*.ico;*.webp|动画资源包|*.e5;*.bin|所有文件|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.FileNames.Length != ids.Count)
        {
            if (dialog.FileNames.Length > 0) MessageBox.Show(this, "素材数量必须与逻辑 ID 数量一致。", "资源替换", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            var result = (_resourceAdapter ??= new ResourceCatalogAdapter()).Replace(_workspace.RootPath, key, ids, dialog.FileNames);
            ShowMutationResult(result);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "资源替换失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void MutateResourceDelete()
    {
        var key = GetSelectedResourceKey();
        if (key == null || string.IsNullOrWhiteSpace(_workspace.RootPath)) return;
        var idsText = PromptText("要删除的逻辑 ID（多个用逗号分隔）", "0");
        if (idsText == null) return;
        var ids = ParseIds(idsText);
        if (ids.Count == 0) return;
        if (MessageBox.Show(this, "删除会使后续资源编号前移，外部 Data/策略/地图引用不会自动更新。继续？", "资源删除确认", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        try
        {
            var result = (_resourceAdapter ??= new ResourceCatalogAdapter()).Delete(_workspace.RootPath, key, ids);
            ShowMutationResult(result);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "资源删除失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void ShowMutationResult(ImageManager.Core.MutationResult result)
    {
        var unchanged = result.Outcome == ImageManager.Core.MutationOutcome.NoChange;
        MessageBox.Show(this, string.Join(Environment.NewLine, result.Diagnostics.DefaultIfEmpty(result.Summary)),
            unchanged ? "资源未变化" : result.Success ? "资源操作完成" : "资源操作失败", MessageBoxButtons.OK,
            unchanged || result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Error);
        if (result.Success) ShowResourceView();
    }

    private static IReadOnlyList<int> ParseIds(string text)
        => text.Split([',', '，', ';', '；', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(token => int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : -1)
            .Where(id => id >= 0).Distinct().ToArray();

    private string? PromptText(string caption, string initial)
    {
        using var dialog = new Form { Text = caption, Width = 460, Height = 140, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var box = new TextBox { Dock = DockStyle.Top, Text = initial, Margin = new Padding(8) };
        var ok = new Button { Text = "确定", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true };
        var panel = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
        panel.Controls.Add(cancel); panel.Controls.Add(ok);
        dialog.Controls.Add(panel); dialog.Controls.Add(box); dialog.AcceptButton = ok; dialog.CancelButton = cancel;
        return dialog.ShowDialog(this) == DialogResult.OK ? box.Text : null;
    }

    private void OpenDefaultOrPrompt() => OpenProjectFromDialog();

    private void OpenProjectFromDialog()
    {
        using var dialog = new FolderBrowserDialog { Description = "选择曹操传加强版 6.4、6.5 或 6.6 项目目录" };
        if (dialog.ShowDialog(this) == DialogResult.OK) OpenProject(dialog.SelectedPath);
    }

    private void OpenProject(string path)
    {
        if (_historyIoBusy) return;
        if (!PreparePendingEdits()) return;
        if (!ConfirmLeaveEngine()) return;
        if (!ConfirmLeaveFormula()) return;
        if (HasPendingChanges && !ConfirmDiscardOrSave("切换项目")) return;
        try
        {
            var candidates = ProjectRootLocator.GetCandidates(path);
            if (candidates.Count > 1)
            {
                using var choose = new ProjectRootSelectionDialog(candidates);
                if (choose.ShowDialog(this) != DialogResult.OK) return;
                path = choose.SelectedRoot;
            }
            else path = candidates[0];
            RangeManager.App.RangeSaveTransaction.Recover(path);
            var loaded = ProjectLoadDialog.LoadWorkspace(this, path);
            if (loaded == null) return;
            _workspace = loaded;
            ApplyOpenedProject(loaded.LastScan!, loaded.RootPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "打开项目失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ApplyOpenedProject(ScanReport report, string path)
    {
        _imageEditor.ClearProject();
        ReleaseTerrainWorkspace();
        if (_growthDraft != null) _growthDraft.Changed -= GrowthChanged;
        _growthDraft = null; _selectedTransform = null;
        ResetBusinessEditors();
        ResetQueryNavigation();
        _gridTextGuard?.Dispose(); _gridTextGuard = null; _guardedGridEditor = null;
        _editingValues.Clear();
        _currentDocument = null;
        _grid.DataSource = null;
        _engineReport = null;
        _engineRows.Clear();
        _engineDetail.Reset();
        _constantDraft.Clear();
        _workspace.RegisterDraftParticipant(this);
        _constantPanel.Reset();
        _battleFormulaPanel.Reset();
        // Recover image/save groups before any range or resource editor observes a partial prior commit.
        var imageProfile = DataManager.Images.ProjectImageHistory.Canonicalize(new ImageManager.Core.ProjectProfileService().Detect(_workspace.RootPath));
        if (DataManager.Images.ProjectImageHistory.Create(imageProfile).Recover(imageProfile))
            report = _workspace.Open(_workspace.RootPath, _workspace.ActiveProfile.ProfileId, _workspace.ActiveProfile.VariantId);
        LoadRangeWorkspace();
        LoadTerrainWorkspace();
        ResetEngineAssignments();
        UpdateScanSummary(report);
        _diagnosticBox.Text = FormatScanDiagnostics(report, 20);
        SyncProfileSelectors();
        _bindingModule = true;
        try
        {
            _moduleList.Items.Clear();
            foreach (var module in _workspace.Modules) _moduleList.Items.Add(module.DisplayName);
            foreach (var tab in _moduleTabs.TabPages.Cast<TabPage>().ToArray()) tab.Dispose();
            _moduleTabs.TabPages.Clear();
            foreach (var module in _workspace.Modules)
                _moduleTabs.TabPages.Add(new TabPage(module.DisplayName) { Tag = module.Key });
            _moduleTabs.TabPages.Add(new TabPage("图片设定") { Tag = "__resources" });
            _moduleTabs.TabPages.Add(new TabPage("范围管理") { Tag = RangeTabKey });
            _moduleTabs.TabPages.Add(new TabPage("地形设定") { Tag = TerrainTabKey });
            _moduleTabs.TabPages.Add(new TabPage("历史记录") { Tag = "__history" });
            _moduleTabs.TabPages.Add(new TabPage("引擎扫描") { Tag = "__engine" });
            _moduleTabs.TabPages.Add(new TabPage("公式设定") { Tag = "__formulas" });
            _moduleTabs.TabPages.Add(new TabPage("扫描诊断") { Tag = "__scan" });
            _moduleTabs.TabPages.Add(new TabPage("更新检查") { Tag = UpdateTabKey });
            if (_moduleTabs.TabPages.Count > 0) _moduleTabs.SelectedIndex = 0;
        }
        finally { _bindingModule = false; }
        if (_moduleTabs.TabPages.Count > 0)
        {
            _moduleTabs.SelectedIndex = 0;
            SelectModuleTab();
        }
        SetStatus($"已打开：{path}");
        RefreshDirtyState();
    }

    private void UpdateScanSummary(ScanReport report)
    {
        _scanLabel.Text = $"{report.ProfileDisplayName} / {report.VariantDisplayName} / {report.ProfileMatch?.MatchText} / {report.ProfileMatch?.DetectionMethod}：{report.Summary}";
        _shellTips.SetToolTip(_profileSelector, _scanLabel.Text);
        _shellTips.SetToolTip(_variantSelector, _scanLabel.Text);
        _shellTips.SetToolTip(_diagnosticsButton, _scanLabel.Text);
    }

    private string FormatScanDiagnostics(ScanReport report, int? limit = null)
        => $"程序：{Environment.ProcessPath}\r\n构建：{Application.ProductVersion}；布局：{_workspace.ActiveProfile.LayoutRevision}\r\n实际游戏目录：{_workspace.RootPath}\r\n" +
            _scanLabel.Text + Environment.NewLine + report.DisplayMode + Environment.NewLine +
            string.Join(Environment.NewLine, limit.HasValue ? report.Diagnostics.Take(limit.Value) : report.Diagnostics);

    private void SelectModuleTab()
    {
        using var timing = RuntimeTiming.Measure("MainForm.SelectModuleTab");
        if (_moduleTabs.SelectedTab?.Tag is not string key) return;
        if (_activeModuleKey == key) return;
        if (!PreparePendingEdits()) return;
        CancelRecordQuery();
        _quickLookupRecords = null;
        if (_activeModuleKey != null && _tableSelector.SelectedItem is TableChoice oldTable)
            _moduleTables[_activeModuleKey] = oldTable.Key;
        _activeModuleKey = key;
        RememberGridWidths();
        var layoutHost = _grid.Parent!;
        var bindingModule = _bindingModule;
        _bindingModule = true;
        SuspendLayout();
        _responsiveHeader?.SuspendLayout();
        _navigationSplit?.SuspendLayout();
        layoutHost.SuspendLayout();
        try
        {
        _businessKind = null;
        _copyButton.Visible = false;
        _numberButton.Visible = false;
        if (key.StartsWith("__", StringComparison.Ordinal) && !_grid.AutoGenerateColumns)
        {
            _grid.DataSource = null;
            _grid.Columns.Clear();
            _grid.AutoGenerateColumns = true;
        }
        if (key != "__resources")
        {
            var oldPreview = _resourcePreview.Image;
            _resourcePreview.Image = null;
            oldPreview?.Dispose();
        }
        _resourceModule = key == "__resources";
        _resourcePreview.Visible = false;
        _resourceAddButton.Visible = false;
        _resourceReplaceButton.Visible = false;
        _resourceDeleteButton.Visible = false;
        _engineDetail.Visible = false;
        _transformPanel.Visible = false;
        _constantPanel.Visible = false;
        _battleFormulaPanel.Visible = false;
        _businessEditor.DeactivateView();
        _rangeManagementPanel.DeactivateView();
        _rangeHost.Visible = false;
        _terrainHost.Visible = false;
        _updateCheckPanel.Visible = false;
        _entityList.DrawMode = DrawMode.Normal;
        if (_navigationSplit != null)
        {
            _tableSelector.Visible = key != "__engine";
            _hideEmpty.Visible = key != "__engine";
            _navigationSplit.Panel1Collapsed = key == RangeTabKey || key == UpdateTabKey;
            _navigationSplit.IsSplitterFixed = key != "__engine";
            if (key != "__engine") _navigationSplit.SplitterDistance = 246;
        }
        _engineItemAssignments.Visible = false;
        _engineSelectorAssignments.Visible = false;
        _engineJobAssignments.Visible = false;
        _enginePersonAssignments.Visible = false;
        _engineSubTabs.Visible = false;
        _engineFilterHost.Visible = false;
        _emptyQueryLabel.Visible = false;
        _queryGroup.Visible = !key.StartsWith("__", StringComparison.Ordinal);
        _entityList.Visible = true;
        _quickLookup.Visible = !_resourceModule && key is not "__history" and not "__scan" and not "__formulas" &&
                               key != RangeTabKey && key != TerrainTabKey && key != UpdateTabKey;
        if (key == TerrainTabKey)
        {
            ShowTerrainView();
            return;
        }
        if (key == RangeTabKey)
        {
            ShowRangeManagementView();
            return;
        }
        if (key == "__history")
        {
            _businessEditor.Visible = false; _imageEditor.Visible = false; _grid.Visible = true;
            _currentModule = null;
            _currentDocument = null;
            _tableSelector.Items.Clear();
            _tableSelector.Enabled = false;
            _entityList.Items.Clear();
            ShowHistoryView();
            return;
        }
        if (key == "__engine")
        {
            _businessEditor.Visible = false; _imageEditor.Visible = false; _grid.Visible = false;
            _currentModule = null;
            _currentDocument = null;
            _tableSelector.Items.Clear();
            _tableSelector.Enabled = false;
            ShowEngineScanView();
            return;
        }
        if (key == "__formulas")
        {
            _businessEditor.Visible = false; _imageEditor.Visible = false; _grid.Visible = false;
            _currentModule = null;
            _currentDocument = null;
            _tableSelector.Items.Clear();
            _tableSelector.Enabled = false;
            ShowFormulaSettingsView();
            return;
        }
        if (key == "__scan")
        {
            _businessEditor.Visible = false; _imageEditor.Visible = false; _grid.Visible = true;
            _currentModule = null;
            _currentDocument = null;
            _tableSelector.Items.Clear();
            _tableSelector.Enabled = false;
            _entityList.Items.Clear();
            ShowScanView();
            return;
        }
        if (key == UpdateTabKey)
        {
            _businessEditor.Visible = false; _imageEditor.Visible = false; _grid.Visible = false;
            _currentModule = null;
            _currentDocument = null;
            _tableSelector.Items.Clear();
            _tableSelector.Enabled = false;
            _entityList.Items.Clear();
            ShowUpdateView();
            return;
        }
        if (_resourceModule)
        {
            _currentModule = null;
            _currentDocument = null;
            _tableSelector.Items.Clear();
            _tableSelector.Enabled = false;
            ShowResourceView();
            return;
        }
        var module = _workspace.Modules.FirstOrDefault(item => item.Key == key);
        if (module == null) return;
        _tableSelector.Enabled = true;
        _currentModule = module.Key;
        _tableSelector.Items.Clear();
        if (GetBusinessKind(module.Key) != null) _tableSelector.Items.Add(new TableChoice("__business", "业务详情（关联物理表）"));
        foreach (var tableKey in module.TableKeys)
        {
            if (tableKey is "person-r-assign" or "person-s-assign") continue;
            var definition = _workspace.Definitions.FirstOrDefault(item => item.Key == tableKey);
            if (definition != null)
                _tableSelector.Items.Add(new TableChoice(tableKey, definition.DisplayName));
        }
        if (_tableSelector.Items.Count > 0)
        {
            _moduleTables.TryGetValue(key, out var savedTable);
            var selectedIndex = _tableSelector.Items.Cast<TableChoice>().ToList().FindIndex(choice => choice.Key == savedTable);
            _tableSelector.SelectedIndex = Math.Max(0, selectedIndex);
            SelectTable();
        }
        else ShowNoTable();
        }
        finally
        {
            _bindingModule = bindingModule;
            layoutHost.ResumeLayout(true);
            _navigationSplit?.ResumeLayout(true);
            _responsiveHeader?.ResumeLayout(true);
            ResumeLayout(true);
            if (_businessEditor.Visible) _businessEditor.ActivateView();
        }
    }

    private void SelectModule()
    {
        if (_moduleList.SelectedIndex < 0) return;
        if (_moduleList.SelectedIndex == _workspace.Modules.Count)
        {
            _currentModule = null;
            _currentDocument = null;
            _tableSelector.Items.Clear();
            _tableSelector.Enabled = false;
            ShowHistoryView();
            return;
        }
        if (_moduleList.SelectedIndex == _workspace.Modules.Count + 1)
        {
            _currentModule = null;
            _currentDocument = null;
            _tableSelector.Items.Clear();
            _tableSelector.Enabled = false;
            ShowEngineScanView();
            return;
        }
        if (_moduleList.SelectedIndex == _workspace.Modules.Count + 2)
        {
            _currentModule = null;
            _currentDocument = null;
            _tableSelector.Items.Clear();
            _tableSelector.Enabled = false;
            ShowScanView();
            return;
        }
        _tableSelector.Enabled = true;
        _currentModule = _workspace.Modules[_moduleList.SelectedIndex].Key;
        _tableSelector.Items.Clear();
        foreach (var key in _workspace.Modules[_moduleList.SelectedIndex].TableKeys)
        {
            if (key is "person-r-assign" or "person-s-assign") continue;
            var definition = _workspace.Definitions.FirstOrDefault(item => item.Key == key);
            if (definition != null)
                _tableSelector.Items.Add(new TableChoice(key, definition.DisplayName));
        }
        if (_tableSelector.Items.Count > 0) _tableSelector.SelectedIndex = 0;
        else ShowNoTable();
    }

    private void SelectTable()
    {
        using var timing = RuntimeTiming.Measure("MainForm.SelectTable");
        if (_restoringTableSelection) return;
        if (!PreparePendingEdits())
        {
            _restoringTableSelection = true;
            try
            {
                var previous = _businessEditor.Visible ? "__business" : _currentDocument?.Definition.Key;
                _tableSelector.SelectedItem = _tableSelector.Items.Cast<object>().FirstOrDefault(item => item is TableChoice choice && choice.Key == previous);
            }
            finally { _restoringTableSelection = false; }
            return;
        }
        _resourceModule = false;
        _resourcePreview.Visible = false;
        if (_tableSelector.SelectedItem is TableChoice { Key: "__business" } && GetBusinessKind(_currentModule) is { } kind)
        {
            ShowBusinessView(kind);
            return;
        }
        _businessKind = null;
        _copyButton.Visible = false;
        _numberButton.Visible = false;
        _businessEditor.Visible = false;
        _imageEditor.Visible = false;
        if (_tableSelector.SelectedItem is TableChoice unavailableChoice &&
            _workspace.Definitions.FirstOrDefault(item => item.Key == unavailableChoice.Key) is { Capability: TableCapability.Unavailable } unavailable)
        {
            ShowNoTable();
            _diagnosticBox.Text = $"{unavailable.DisplayName}：未提供布局证据。{Environment.NewLine}{unavailable.CapabilityEvidence}";
            SetStatus($"{unavailable.DisplayName}不可用：{unavailable.CapabilityEvidence}", true);
            return;
        }
        if (_tableSelector.SelectedItem is not TableChoice choice || !_workspace.Documents.TryGetValue(choice.Key, out var document))
        {
            ShowNoTable();
            if (_tableSelector.SelectedItem is TableChoice missing && _workspace.Definitions.FirstOrDefault(item => item.Key == missing.Key) is { } definition)
            {
                _diagnosticBox.Text = $"{definition.DisplayName}未加载。{Environment.NewLine}请检查 {definition.FileName} 是否存在，以及文件长度是否覆盖 +0x{definition.DataOffset:X} 至 +0x{definition.EndOffsetExclusive:X}。";
                SetStatus($"{definition.DisplayName}未加载；请查看文件与扫描诊断。", true);
            }
            return;
        }
        _currentDocument = document;
        _historyFilter.Visible = false;
        _suppressGridEvents = true;
        _grid.SuspendLayout();
        try
        {
            RememberGridWidths();
            if (!ReferenceEquals(_grid.DataSource, document.Data)) BindPhysicalTableDataSource(document.Data);
            _grid.ReadOnly = false;
            ConfigureReferenceColumns(document);
            ConfigureProjectedColumns(document);
            if (_grid.Columns["ID"] is DataGridViewColumn idColumn)
            {
                idColumn.Frozen = true;
                idColumn.DefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.FromArgb(242, 245, 248), ForeColor = Color.DimGray };
                idColumn.ReadOnly = true;
            }
            RefreshQueryNavigation(bindSelection: false);
            ApplyGridWidths(document.Definition.Key);
        }
        finally { _grid.ResumeLayout(); _suppressGridEvents = false; }
        // Show the completed view once, rather than first displaying the previous
        // table and recalculating its native rows before this binding is ready.
        _grid.Visible = true;
        SetStatus($"已读取 {document.Definition.DisplayName}：{document.Data.Rows.Count} 行");
    }

    private void PopulateEntityList(TableDocument document)
        => RefreshQueryNavigation(bindSelection: false);

    private void PopulateQuickLookup(TableDocument document)
        => _quickLookup.SetOptions(new RecordPresentationService(_workspace).GetTableRecords(document)
            .Select(record => new IdNameOption(record.Id, record.Name)));

    private void SelectEntity()
    {
        if (_refreshingResourceCategories || _selectingBusinessEntity) return;
        if (IsTerrainTab)
        {
            if (_refreshingTerrainList) return;
            if (_entityList.SelectedItem is TerrainChoice terrain) _terrainEditor?.SelectSlot(terrain.Slot);
            return;
        }
        if (IsFormulaTab)
        {
            if (_suppressFormulaSelection) return;
            if (_entityList.SelectedItem is not BattleFormulaChoice choice) return;
            if (!_battleFormulaPanel.TrySwitchFormula(choice.Id, out _))
            {
                RestoreFormulaSelection();
                return;
            }
            _formulaSelectionId = choice.Id;
            _battleFormulaPanel.Bind(_workspace, choice.Id);
            return;
        }
        if (IsEngineTab)
        {
            if (EngineSubpage == EnginePage.Transform)
            {
                if (!_suppressEngineSelection && _entityList.SelectedItem is TransformChoice transform) SelectTransform(transform.Id);
                return;
            }
            if (EngineSubpage != EnginePage.Effects)
            {
                if (!_suppressEngineSelection && _entityList.SelectedItem is EngineSelectorChoice selectorChoice)
                {
                    SelectEngineAssignmentSelector(selectorChoice.Selector);
                    return;
                }
                if (!_suppressEngineSelection && _entityList.SelectedItem is EngineAssignmentEntityChoice assignmentChoice)
                {
                    SelectEngineAssignmentEntity(assignmentChoice.Id);
                    return;
                }
                return;
            }
            if (_suppressEngineSelection || _entityList.SelectedItem is not EngineEffectChoice choice) return;
            if (!ConfirmSwitchEngineEffect(choice.Id)) { RestoreEngineSelection(); return; }
            SelectEngineChoice(choice.Id);
            _engineDetail.BindEffect(choice.Id);
            SetEngineLookup(choice.Id);
            return;
        }
        if (_resourceModule && _entityList.SelectedItem is ResourceChoice category)
        {
            _lastResourceCategory = category.Key;
            _imageEditor.ShowCategory(category.Key);
            return;
        }
        if (_businessEditor.Visible && _entityList.SelectedItem is EntityChoice businessEntity)
        {
            if (!_selectingBusinessEntity) SelectBusinessEntity(businessEntity.Id);
            return;
        }
        if (_resourceModule || _entityList.SelectedItem is not EntityChoice selected || _currentDocument == null) return;
        SelectEntityById(selected.Id);
    }

    private void SelectEntityById(int id)
    {
        if (IsEngineTab)
        {
            if (EngineSubpage == EnginePage.Effects) SelectEngineEffectById(id);
            else if (EngineSubpage == EnginePage.Transform) SelectTransform(id);
            else if (EngineSubpage == EnginePage.Items && _engineItemBySelector.Checked) SelectEngineAssignmentSelector(id);
            else SelectEngineAssignmentEntity(id);
            return;
        }
        if (!RevealQueryEntity(id)) return;
        if (_businessKind.HasValue) { SelectBusinessEntity(id); return; }
        if (_currentDocument == null || !_currentDocument.Data.Columns.Contains("ID")) return;
        if (!PreparePendingEdits()) return;
        var targetRow = _grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(row => row.DataBoundItem is DataRowView view &&
            Convert.ToInt32(view.Row["ID"], CultureInfo.InvariantCulture) == id);
        var rowIndex = targetRow?.Index ?? -1;
        if (rowIndex < 0)
        {
            SetStatus($"未找到 ID={id}；未知数字仍可保留并由物理表编辑。", true);
            return;
        }
        _suppressGridEvents = true;
        try
        {
            _grid.ClearSelection();
            _grid.CurrentCell = _grid.Rows[rowIndex].Cells[0];
            _grid.Rows[rowIndex].Selected = true;
            if (rowIndex < _grid.RowCount) _grid.FirstDisplayedScrollingRowIndex = Math.Max(0, rowIndex);
            SyncQuerySelectionFromGrid(force: true);
        }
        finally { _suppressGridEvents = false; }
    }

    private IEnumerable<TableDocument> ResolveReferenceDocuments(string referenceTable)
    {
        if (referenceTable.Equals("items", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var key in new[] { "items-low", "items-high", "items-extended" })
                if (_workspace.Documents.TryGetValue(key, out var item)) yield return item;
            yield break;
        }
        if (_workspace.Documents.TryGetValue(referenceTable, out var referenced)) yield return referenced;
    }

    private void ApplyEmptyFilter() => RefreshQueryNavigation(bindSelection: false);

    private void ShowNoTable()
    {
        _emptyQueryLabel.Visible = false;
        _querySummary.Text = string.Empty;
        _currentDocument = null;
        _entityList.Items.Clear();
        _quickLookup.SetOptions(Array.Empty<IdNameOption>());
        _historyFilter.Visible = false;
        _grid.DataSource = null;
        SetStatus("当前模块没有可读取的表。", true);
    }

    private UnifiedHistoryService CreateUnifiedHistory()
        => new(_workspace, _resourceAdapter ??= new ResourceCatalogAdapter());

    private int _historyViewRequestVersion;
    private async void ShowHistoryView()
    {
        var request = ++_historyViewRequestVersion;
        var root = _workspace.RootPath;
        _historyFilter.Visible = true;
        _grid.DataSource = null;
        _grid.ReadOnly = true;
        SetStatus("正在读取历史目录…");
        IReadOnlyList<UnifiedHistoryEntry> records;
        try { records = await CreateUnifiedHistory().ListAsync(); }
        catch (Exception ex)
        {
            if (!IsDisposed && !Disposing && request == _historyViewRequestVersion && _workspace.RootPath == root)
                SetStatus("历史读取失败：" + ex.Message, true);
            return;
        }
        if (IsDisposed || Disposing || request != _historyViewRequestVersion || _workspace.RootPath != root ||
            _moduleTabs.SelectedTab?.Tag as string != "__history") return;
        var table = new DataTable("历史记录");
        foreach (var name in new[] { "时间", "来源", "状态", "操作", "摘要", "文件", "操作ID", "详情", "修改前指纹", "修改后指纹" })
            table.Columns.Add(name);
        _historyEntries.Clear();
        try
        {
            foreach (var entry in records)
            {
                _historyEntries[entry.Source + ":" + entry.OperationId] = entry;
                table.Rows.Add(entry.Timestamp.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss"), entry.Source,
                    entry.Status, entry.Operation, entry.Summary, string.Join("、", entry.Targets), entry.OperationId,
                    entry.Details, entry.BeforeSha, entry.AfterSha);
            }
        }
        catch (Exception ex) { SetStatus("历史读取失败：" + ex.Message, true); }
        _suppressGridEvents = true;
        try
        {
            _grid.DataSource = table;
            _grid.ReadOnly = true;
            ApplyGridWidths("__history");
            foreach (var hidden in new[] { "操作ID", "详情", "修改前指纹", "修改后指纹" }) _grid.Columns[hidden].Visible = false;
            _grid.Columns["摘要"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            _diagnosticBox.Text = "选择记录后可撤回或重做。数据与形象记录保留各自的文件指纹检查。新历史使用 history-v3；历史恢复请使用新版管理器，旧记录和备份继续保留。";
        }
        finally { _suppressGridEvents = false; }
        ApplyHistoryFilter();
        SetStatus($"数据与形象历史：{table.Rows.Count} 条。选择记录可查看详情或恢复。 ");
    }

    private void ApplyHistoryFilter()
    {
        if (_grid.DataSource is not DataTable table || table.TableName != "历史记录") return;
        var value = _historyFilter.Text.Trim();
        if (value.Length == 0)
        {
            table.DefaultView.RowFilter = string.Empty;
            return;
        }
        var escaped = value.Replace("'", "''", StringComparison.Ordinal)
            .Replace("[", "[[]", StringComparison.Ordinal)
            .Replace("%", "[%]", StringComparison.Ordinal)
            .Replace("*", "[*]", StringComparison.Ordinal);
        table.DefaultView.RowFilter = string.Join(" OR ", table.Columns.Cast<DataColumn>().Select(column => $"[{column.ColumnName}] LIKE '%{escaped}%'"));
    }

    private void ShowScanView()
    {
        _historyFilter.Visible = false;
        var table = new DataTable("扫描诊断");
        table.Columns.Add("文件");
        table.Columns.Add("存在");
        table.Columns.Add("文件长度");
        table.Columns.Add("SHA-256");
        table.Columns.Add("说明");
        if (_workspace.LastScan != null)
        {
            foreach (var file in _workspace.LastScan.Files)
            {
                table.Rows.Add(file.RelativePath, file.Exists ? "是" : "否", file.ActualLength.ToString("N0", CultureInfo.InvariantCulture), file.Sha256, file.Message);
            }
            foreach (var definition in _workspace.Definitions)
            {
                table.Rows.Add(
                    $"表：{definition.DisplayName}",
                    _workspace.Documents.ContainsKey(definition.Key) ? "是" : "否",
                    $"{definition.RowCount} x {definition.RowSize}",
                    string.Empty,
                    $"codec={definition.RecordCodecKey}；验证={definition.VerificationLevel}；来源={definition.LayoutSource}");
            }
            _diagnosticBox.Text = FormatScanDiagnostics(_workspace.LastScan);
        }
        _suppressGridEvents = true;
        try
        {
            _grid.DataSource = table;
            _grid.ReadOnly = true;
            ApplyGridWidths("__scan");
        }
        finally { _suppressGridEvents = false; }
        SetStatus("扫描诊断：扫描状态不会改变读写权限。");
    }

    private void GridCellBeginEdit(object? sender, DataGridViewCellCancelEventArgs e)
    {
        if (_suppressGridEvents || e.RowIndex < 0 || e.ColumnIndex < 0) return;
        if (_grid.Rows[e.RowIndex].DataBoundItem is not DataRowView view) return;
        _editingValues.Clear();
        if (_grid.Columns[e.ColumnIndex].Tag is ProjectedField)
        {
            var source = ResolveGridField(e.RowIndex, _grid.Columns[e.ColumnIndex]);
            e.Cancel = source == null || source.Document.Definition.Capability != TableCapability.Editable || source.Field.Policy != FieldPolicy.Editable;
            return;
        }
        var column = _grid.Columns[e.ColumnIndex].DataPropertyName;
        _editingValues[(view.Row, column)] = view.Row[column];
    }

    private int PhysicalRowIndex(int displayIndex)
    {
        if (_currentDocument == null || displayIndex < 0 || displayIndex >= _grid.Rows.Count) return -1;
        return _grid.Rows[displayIndex].DataBoundItem is DataRowView view
            ? _currentDocument.Data.Rows.IndexOf(view.Row) : -1;
    }

    private string? _pendingEditError;
    private bool PreparePendingEdits(bool allowInvalidRanges = false)
    {
        using var timing = RuntimeTiming.Measure("MainForm.PreparePendingEdits");
        _pendingEditError = null;
        if (string.IsNullOrWhiteSpace(_workspace.RootPath)) return true;
        try
        {
        if (_grid.IsCurrentCellInEditMode && _gridTextGuard is { HasPendingChanges: true } && !_gridTextGuard.Prepare())
        { _grid.EditingControl?.Focus(); return false; }
        // EndEdit alone does not raise CellValidating when the editor keeps focus
        // (for example Enter in the separate query box or a programmatic action).
        if (_grid.IsCurrentCellInEditMode && _grid.CurrentCell is { } inputCell)
        {
            if (!ValidateGridCellInput(inputCell.RowIndex, inputCell.ColumnIndex, inputCell.EditedFormattedValue))
            { _grid.EditingControl?.Focus(); return false; }
        }
        if (!_grid.EndEdit()) { SetStatus("当前表格编辑无效，请先修正标出的单元格。", true); return false; }
        if (_grid.DataSource != null && BindingContext?[_grid.DataSource] is CurrencyManager manager) manager.EndCurrentEdit();
        if (!_battleFormulaPanel.PreparePendingEdits()) return false;
        if (!_transformPanel.Flush()) { _pendingEditError = "请修正质变规则中的无效输入。"; SetStatus(_pendingEditError, true); return false; }
        if (!_rangeManagementPanel.TryCommitPendingEdits(out var rangeError) && !allowInvalidRanges)
        { _pendingEditError = rangeError; SetStatus(rangeError, true); return false; }
            var prepared = _businessEditor.PreparePendingEdits();
            if (!prepared) _pendingEditError = _businessEditor.LastValidationError;
            return prepared;
        }
        catch (Exception ex) { _pendingEditError = $"当前输入无法提交：{ex.Message}"; SetStatus(_pendingEditError, true); return false; }
    }

    private SaveResult CommitPendingEdits()
    {
        if (!PreparePendingEdits()) return new SaveResult(false, 0, 0, 0, null,
            [_pendingEditError ?? "当前输入尚未通过验证，草稿已保留。"]);
        var previous = _suppressGridEvents;
        _suppressGridEvents = true;
        try
        {
            _workspace.RegisterDraftParticipant(this);
            var result = _workspace.Save();
            return CompletePendingSave(result);
        }
        finally { _suppressGridEvents = previous; }
    }

    private async Task<SaveResult> CommitPendingEditsAsync()
    {
        // SaveProject validated the active editor before disabling the window.
        var previous = _suppressGridEvents;
        _suppressGridEvents = true;
        try { _workspace.RegisterDraftParticipant(this); return CompletePendingSave(await _workspace.SaveAsync()); }
        finally { _suppressGridEvents = previous; }
    }

    private SaveResult CompletePendingSave(SaveResult result)
    {
        if (!result.Saved) FocusRangeValidationFailure(string.Join(Environment.NewLine, result.Messages));
        if (result.Saved)
        {
            try
            {
                foreach (var editor in _businessEditors.Values) editor.AcceptSavedChanges();
                RefreshSavedNames();
                RefreshRangeAfterInternalWrite();
                RefreshBusinessResourcePickers();
                if (_growthDraft != null) { _growthDraft.Reload(); UpdateDedicatedConstants(); }
                if (IsEngineTab) ShowEngineScanView(forceRescan: true);
                _constantPanel.RefreshValues();
                if (IsFormulaTab) _battleFormulaPanel.RefreshValues();
            }
            catch (Exception ex)
            {
                return result with { Messages = [result.Messages.FirstOrDefault() + $" 界面刷新未完成：{ex.Message}；可重新读取项目刷新显示。"] };
            }
        }
        return result;
    }

    private void GridEditingControlShowing(object? sender, DataGridViewEditingControlShowingEventArgs e)
    {
        if (e.Control is not TextBoxBase box || _currentDocument == null || _grid.CurrentCell == null) return;
        var source = ResolveGridField(_grid.CurrentCell.RowIndex, _grid.Columns[_grid.CurrentCell.ColumnIndex]);
        var field = source?.Field;
        if (field?.Kind != FieldKind.FixedString)
        {
            _gridTextGuard?.Dispose(); _gridTextGuard = null; _guardedGridEditor = null; _gridBudget.Visible = false;
            return;
        }
        if (_guardedGridEditor != box || _gridTextGuard == null)
        {
            _gridTextGuard?.Dispose(); _guardedGridEditor = box; _gridTextGuard = new ByteTextInputGuard(box);
            _gridTextGuard.StateChanged += (_, _) => { RefreshGridBudget(); RefreshDirtyState(); };
            _gridTextGuard.InputRejected += (_, _) => SetStatus(_gridTextGuard?.RejectionMessage ?? "输入被拒绝", true);
        }
        box.MaxLength = 0;
        box.AllowDrop = false;
        var constraint = TextFieldConstraints.Get(source!.Document.Definition, field);
        var rowIndex = source.RowIndex;
        if (rowIndex >= 0)
        {
            var offset = checked((int)(source.Document.Definition.DataOffset + (long)rowIndex * source.Document.Definition.RowSize + field.Offset));
            constraint = constraint.ForOriginalSlot(source.Document.OriginalFileBytes.AsSpan(offset, field.Size));
        }
        _gridTextGuard.Bind(constraint, box.Text);
        _shellTips.SetToolTip(_gridBudget, $"{ByteTextEditor.EncodingHint}\r\n物理槽 {constraint.StorageBytes} 字节；{constraint.Evidence}");
        RefreshGridBudget();
    }

    private void RefreshGridBudget()
    {
        if (_gridTextGuard?.Validation is not { } result) return;
        _gridBudget.Visible = _grid.Visible && _grid.IsCurrentCellInEditMode;
        _gridBudget.Text = (result.CanEncode
            ? $"已用 {result.ByteCount} / {result.Capacity} 字节 · 剩余 {result.RemainingBytes} 字节"
            : result.Error) + $" · {ByteTextEditor.EncodingHint}" + (_gridTextGuard.RejectionMessage != null ? " · 本次输入已整次拒绝" : string.Empty);
        _gridBudget.Height = TextRenderer.MeasureText(_gridBudget.Text, _gridBudget.Font,
            new Size(Math.Max(1, _gridBudget.ClientSize.Width), int.MaxValue), TextFormatFlags.WordBreak).Height + 8;
        _gridBudget.ForeColor = !result.CanEncode || _gridTextGuard.RejectionMessage != null ? Color.Firebrick
            : result.RemainingBytes <= result.Capacity / 10 ? Color.DarkOrange : Color.DimGray;
    }

    private void ShowCurrentFieldDetails()
    {
        if (!_suppressGridEvents && _grid.DataSource is DataTable { TableName: "历史记录" } && _grid.CurrentRow != null)
        {
            _diagnosticBox.Text = Convert.ToString(_grid.CurrentRow.Cells["详情"].Value, CultureInfo.InvariantCulture) +
                Environment.NewLine + "修改前指纹：" + Convert.ToString(_grid.CurrentRow.Cells["修改前指纹"].Value, CultureInfo.InvariantCulture) +
                Environment.NewLine + "修改后指纹：" + Convert.ToString(_grid.CurrentRow.Cells["修改后指纹"].Value, CultureInfo.InvariantCulture);
            return;
        }
        if (_suppressGridEvents || _currentDocument == null || _grid.CurrentCell == null) return;
        var source = ResolveGridField(_grid.CurrentCell.RowIndex, _grid.Columns[_grid.CurrentCell.ColumnIndex]);
        if (source == null) return;
        var field = source.Field;
        var reference = string.IsNullOrWhiteSpace(field.ReferenceTable) ? "无" : field.ReferenceTable;
        var physical = source.Document.Definition.RecordCodecKey == "item-66-15-v1" && field.Name is "宝物类型" or "装备特效号"
            ? "由行类别动态映射到 +0x11/+0x12"
            : $"行内 +0x{field.Offset:X}，{field.Size} 字节";
        _diagnosticBox.Text = $"{_workspace.ActiveProfile.Profile.DisplayName} / {_workspace.ActiveProfile.Variant.DisplayName}\r\n" +
                              $"表：{source.Document.Definition.DisplayName}；codec={source.Document.Definition.RecordCodecKey}；验证={source.Document.Definition.VerificationLevel}\r\n" +
                              $"字段：{field.Name}；{physical}；范围={field.Minimum}..{field.Maximum}；引用={reference}";
    }

    private void GridCellValueChanged(object? sender, DataGridViewCellEventArgs e)
    {
        if (_suppressGridEvents || _currentDocument == null || e.RowIndex < 0 || e.ColumnIndex <= 0) return;
        if (_grid.Columns[e.ColumnIndex].Tag is ProjectedField) return;
        var column = _grid.Columns[e.ColumnIndex].DataPropertyName;
        var editing = _editingValues.Keys.FirstOrDefault(key => key.Column == column);
        if (editing.Row == null) return;
        var physical = _currentDocument.Data.Rows.IndexOf(editing.Row);
        if (physical < 0) return;
        try { _workspace.RecordCellEdit(_currentDocument, physical, column, _editingValues[editing], editing.Row[column]); }
        catch (Exception ex) { SetStatus($"单元格修改未提交：{ex.Message}", true); }
        finally { _editingValues.Remove(editing); }
        RefreshDirtyState();
        QueueQueryRefresh();
    }

    private void GridCellValidating(object? sender, DataGridViewCellValidatingEventArgs e)
    {
        if (!ValidateGridCellInput(e.RowIndex, e.ColumnIndex, e.FormattedValue)) e.Cancel = true;
    }

    private bool ValidateGridCellInput(int rowIndex, int columnIndex, object? formattedValue)
    {
        if (_suppressGridEvents || _currentDocument == null || rowIndex < 0 || columnIndex <= 0) return true;
        var column = _grid.Columns[columnIndex];
        var source = ResolveGridField(rowIndex, column);
        if (source == null) return true;
        var field = source.Field;
        if (source.Document.Definition.Key == "persons" && PersonEquipmentService.CategoryForField(field.Name).HasValue &&
            !_grid.IsCurrentCellDirty) return true;
        try
        {
            var text = Convert.ToString(formattedValue, CultureInfo.InvariantCulture) ?? string.Empty;
            if (column is DataGridViewComboBoxColumn && field.Kind is FieldKind.UInt8 or FieldKind.UInt16 or FieldKind.UInt32 &&
                int.TryParse(text.Split('：', ':')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var referencedId))
                text = referencedId.ToString(CultureInfo.InvariantCulture);
            if (field.Kind is FieldKind.UInt8 or FieldKind.UInt16) BinaryValueCodec.ParseInteger(text, field.Minimum, field.Maximum, field.Name);
            _workspace.ValidateCellValue(source.Document, source.RowIndex, field.Name, text);
            _grid.Rows[rowIndex].Cells[columnIndex].ErrorText = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            _grid.Rows[rowIndex].Cells[columnIndex].ErrorText = ex.Message;
            SetStatus(ex.Message, true);
            return false;
        }
    }

    private void GridKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Delete || _currentDocument == null || _grid.ReadOnly) return;
        if (_grid.CurrentCell is not { RowIndex: >= 0, ColumnIndex: > 0 } current) return;
        _suppressGridEvents = true;
        try
        {
            var column = _grid.Columns[current.ColumnIndex];
            if (column.ReadOnly) return;
            var source = ResolveGridField(current.RowIndex, column);
            if (source == null) return;
            var field = source.Field;
            var oldValue = current.Value;
            object newValue = field.Kind == FieldKind.FixedString ? string.Empty : 0;
            _workspace.ValidateCellValue(source.Document, source.RowIndex, field.Name, newValue);
            if (column.Tag is ProjectedField projected)
            {
                var id = Convert.ToInt32(source.Row["ID"], CultureInfo.InvariantCulture);
                new BusinessDataService(_workspace).BeginTransaction(BusinessPageKind.Persons, $"人物 {id} {projected.Caption}")
                    .SetById(projected.TableKey, id, projected.FieldName, newValue).Apply();
                _grid.InvalidateCell(current);
            }
            else
            {
                current.Value = newValue;
                _workspace.RecordCellEdit(source.Document, source.RowIndex, field.Name, oldValue, newValue);
            }
        }
        catch (Exception ex) { SetStatus(ex.Message, true); }
        finally { _suppressGridEvents = false; }
        e.Handled = true;
        e.SuppressKeyPress = true;
        RefreshDirtyState();
        QueueQueryRefresh();
    }

    private void DraftUndo()
    {
        if (!PreparePendingEdits(allowInvalidRanges: true)) return;
        string? message;
        try { message = _workspace.Commands.Undo(); }
        catch (Exception ex) { SetStatus($"撤回未完成，命令仍保留：{ex.Message}", true); return; }
        if (message == null) { SetStatus("没有可撤回的未保存编辑。", true); return; }
        _grid.Refresh();
        RefreshDirtyState();
        RefreshBusinessSelection();
        RefreshQueryNavigation();
        SetStatus($"已撤回：{message}");
    }

    private void DraftRedo()
    {
        if (!PreparePendingEdits(allowInvalidRanges: true)) return;
        string? message;
        try { message = _workspace.Commands.Redo(); }
        catch (Exception ex) { SetStatus($"前进未完成，命令仍保留：{ex.Message}", true); return; }
        if (message == null) { SetStatus("没有可前进的未保存编辑。", true); return; }
        _grid.Refresh();
        RefreshDirtyState();
        RefreshBusinessSelection();
        RefreshQueryNavigation();
        SetStatus($"已前进：{message}");
    }

    private bool _historyIoBusy;
    private int _historyIoGeneration;

    private async void SaveProject()
    {
        if (_historyIoBusy) return;
        if (IsTerrainTab && _terrainEditor != null) { _terrainEditor.SaveCurrent(); return; }
        if (IsEngineTab) { TryCommitAllEngineChanges(); return; }
        if (!PreparePendingEdits()) return;
        SaveResult result;
        var wasEnabled = Enabled;
        var generation = ++_historyIoGeneration;
        try
        {
            _historyIoBusy = true; Enabled = false; UseWaitCursor = true;
            SetStatus("正在准备和压缩保存历史…");
            result = await CommitPendingEditsAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            SetStatus(ex.Message, true);
            return;
        }
        finally
        {
            _historyIoBusy = false;
            if (!IsDisposed && !Disposing) { Enabled = wasEnabled; UseWaitCursor = false; }
        }
        if (IsDisposed || Disposing || generation != _historyIoGeneration) return;
        SetStatus(result.Messages.FirstOrDefault() ?? "保存完成", !result.Saved || result.AppearanceSync?.HasWarnings == true);
        RefreshDirtyState();
        if (!result.Saved) MessageBox.Show(this, string.Join(Environment.NewLine, result.Messages), "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        else if (result.History != null) _diagnosticBox.Text = $"历史记录：{result.History.Summary}{Environment.NewLine}" +
            string.Join(Environment.NewLine, result.History.AppearanceSyncMessages.Concat(result.History.Tables.Take(12)
                .Select(change => $"{change.TableName} ID={change.Id} {change.FieldName}: {change.OldValue} -> {change.NewValue}")));
    }

    private void HistoryUndo() => RestoreHistory(redo: false);

    private void HistoryRedo() => RestoreHistory(redo: true);

    private async void RestoreHistory(bool redo)
    {
        if (_historyIoBusy) return;
        if (!PreparePendingEdits()) return;
        if (string.IsNullOrWhiteSpace(_workspace.RootPath)) return;
        if (HasPendingChanges && !ConfirmDiscardOrSave(redo ? "重做已保存历史" : "撤回已保存历史")) return;
        var root = _workspace.RootPath;
        var generation = ++_historyIoGeneration;
        var wasEnabled = Enabled;
        try
        {
            _historyIoBusy = true; Enabled = false; UseWaitCursor = true;
            SetStatus("正在读取并校验历史恢复快照…");
            UnifiedHistoryEntry? entry = null;
            if (_grid.DataSource is DataTable { TableName: "历史记录" } && _grid.CurrentRow != null)
            {
                var source = Convert.ToString(_grid.CurrentRow.Cells["来源"].Value, CultureInfo.InvariantCulture);
                var id = Convert.ToString(_grid.CurrentRow.Cells["操作ID"].Value, CultureInfo.InvariantCulture);
                _historyEntries.TryGetValue(source + ":" + id, out entry);
            }
            if (entry != null && !(redo ? entry.CanRedo : entry.CanUndo)) entry = null;
            if (entry == null)
            {
                var entries = (await CreateUnifiedHistory().ListAsync()).Where(item => redo ? item.CanRedo : item.CanUndo);
                entry = redo ? entries.OrderBy(item => item.Timestamp).FirstOrDefault() : entries.OrderByDescending(item => item.Timestamp).FirstOrDefault();
            }
            if (entry == null) { SetStatus(redo ? "没有可重做的历史记录。" : "没有可撤回的历史记录。"); return; }
            (bool Success, string Message) result;
            if (entry.Source == "数据")
            {
                using var prepared = await _workspace.History.PrepareRestoreAsync(root, _workspace.ActiveProfile.ProfileId,
                    _workspace.ActiveProfile.VariantId, _workspace.ActiveProfile.LayoutRevision, entry.OperationId, redo);
                if (IsDisposed || Disposing || generation != _historyIoGeneration || _workspace.RootPath != root) return;
                var restored = _workspace.History.RestorePrepared(prepared);
                result = (restored.Success, restored.Message);
            }
            else
            {
                var operationId = entry.OperationId;
                var restored = await Task.Run(() => redo ? new ResourceHistoryAdapter().Redo(root, operationId) : new ResourceHistoryAdapter().Undo(root, operationId));
                result = (restored.Success, restored.Message);
            }
            if (IsDisposed || Disposing || generation != _historyIoGeneration || _workspace.RootPath != root) return;
            if (result.Success)
            {
                _resourceAdapter?.Invalidate(_workspace.RootPath);
                _workspace.ReloadLoadedDocuments();
                ReloadRangeAfterHistory();
                _growthDraft?.Reload(discardChanges: true);
                _engineReportFingerprint = null; _engineAssignmentFingerprint = null;
                RefreshCurrentView();
            }
            SetStatus(result.Message, !result.Success);
            if (!result.Success) MessageBox.Show(this, result.Message, "历史操作未完成", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex) { SetStatus("历史操作失败：" + ex.Message, true); }
        finally
        {
            _historyIoBusy = false;
            if (!IsDisposed && !Disposing) { Enabled = wasEnabled; UseWaitCursor = false; }
        }
    }

    private void OpenPersonIdRemapDialog()
    {
        if (_businessKind != BusinessPageKind.Persons || !_businessEditor.Visible) return;
        if (!PreparePendingEdits() || !_businessEditor.Flush()) return;
        try
        {
            using var dialog = new PersonIdRemapDialog(_workspace, _businessEditor.CurrentId);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            RefreshSavedNames();
            RefreshBusinessSelection();
            RefreshQueryNavigation();
            RefreshDirtyState();
            SetStatus("人物编号调整已写入保存历史。");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "人物编号调整失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OpenCopyDialog()
    {
        if (_businessKind is not { } kind || !_businessEditor.Visible) return;
        if (!PreparePendingEdits() || !_businessEditor.Flush()) return;
        var sourceId = _businessEditor.CurrentId;
        var sourceName = (_entityList.SelectedItem as EntityChoice)?.Name ?? string.Empty;
        try
        {
            using var dialog = new CopyRangeDialog(kind, sourceId, sourceName, _workspace);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            RefreshSavedNames();
            RefreshBusinessSelection();
            RefreshDirtyState();
            SetStatus($"已复制 {dialog.TargetCount} 个条目，{dialog.ChangedCells} 个字段进入一条可撤销草稿。");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "复制失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OpenBatchDialog()
    {
        if (_currentDocument == null) return;
        if (!PreparePendingEdits()) return;
        var selected = _grid.SelectedRows.Cast<DataGridViewRow>().OrderBy(row => row.Index).Select(row => PhysicalRowIndex(row.Index)).Where(index => index >= 0).Distinct().ToList();
        if (selected.Count == 0) { MessageBox.Show(this, "请先选择至少一行。", "批量修改", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        var batchDocument = _currentDocument.Definition.Key == "persons" ? PersonBatchView(_currentDocument) : _currentDocument;
        using var dialog = new BatchDialog(batchDocument, selected, _workspace.ActiveProfile, _workspace);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            _suppressGridEvents = true;
            try
            {
                if (_currentDocument.Definition.Key == "persons") ApplyPersonBatch(batchDocument, selected, dialog.ColumnNames, dialog.Operation, dialog.InputValue);
                else _workspace.ApplyBatchMultiple(_currentDocument, selected, dialog.ColumnNames, dialog.Operation, dialog.InputValue);
            }
            finally { _suppressGridEvents = false; }
            _grid.Refresh();
            RefreshDirtyState();
            QueueQueryRefresh();
            SetStatus($"已批量修改 {selected.Count} 行。");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "批量修改失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ImportLegacyCsv()
    {
        if (!PreparePendingEdits()) return;
        if (_businessEditor.Visible && _businessKind is { } kind)
        {
            if (!_businessEditor.Flush()) return;
            using var folder = new FolderBrowserDialog { Description = "选择当前业务页的物理表 CSV 目录" };
            if (folder.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                var business = new BusinessDataService(_workspace);
                var allowed = business.GetAvailableTableKeys(kind).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var definitions = _workspace.Definitions.Where(definition => allowed.Contains(definition.Key)).ToArray();
                var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var path in Directory.EnumerateFiles(folder.SelectedPath, "*.csv"))
                {
                    string key;
                    try
                    {
                        // The destination filename takes precedence over optional
                        // source metadata, which may describe another project.
                        key = CsvDisplayNameRegistry.ResolveTableKey(Path.GetFileName(path), definitions);
                    }
                    catch (InvalidDataException)
                    {
                        var context = CsvService.ReadContext(path);
                        if (context == null || !allowed.Contains(context.TableKey)) continue;
                        key = context.TableKey;
                    }
                    if (!files.TryAdd(key, path)) throw new InvalidDataException($"目录包含重复的物理表 CSV：{key}。");
                }
                if (files.Count == 0) throw new InvalidDataException("所选目录没有当前页对应的 CSV 文件。");
                var result = business.ImportPageCsvAtomic(kind, files);
                RefreshBusinessSelection(); RefreshQueryNavigation(); RefreshDirtyState();
                SetStatus($"已原子导入 {result.Tables.Count} 张物理表，{result.ChangedCells} 个字段进入草稿；跳过 {result.SkippedReadOnlyCells} 个只读/保留单元格。");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "业务页 CSV 导入失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            return;
        }
        if (_currentDocument == null) return;
        using var dialog = new OpenFileDialog { Filter = "CSV 文件|*.csv|所有文件|*.*" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            _suppressGridEvents = true;
            CsvImportResult result;
            try { result = _workspace.ImportCsv(_currentDocument, dialog.FileName); }
            finally { _suppressGridEvents = false; }
            _grid.Refresh();
            RefreshQueryNavigation();
            RefreshDirtyState();
            SetStatus($"CSV 导入完成：{result.ImportedRows} 行，{result.ChangedCells} 个单元格已修改；跳过 {result.SkippedReadOnlyCells} 个只读/保留单元格。");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "CSV 导入失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void ExportLegacyCsv()
    {
        if (!PreparePendingEdits()) return;
        if (_businessEditor.Visible && _businessKind is { } kind)
        {
            if (!_businessEditor.Flush()) return;
            using var folder = new FolderBrowserDialog { Description = "选择导出目录，每张物理表生成独立 CSV" };
            if (folder.ShowDialog(this) != DialogResult.OK) return;
            try { var result = new BusinessDataService(_workspace).ExportPageCsv(kind, folder.SelectedPath); SetStatus($"已导出 {result.Count} 张物理表 CSV。"); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "业务页 CSV 导出失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            return;
        }
        if (_currentDocument == null) return;
        using var dialog = new SaveFileDialog { Filter = "CSV 文件|*.csv", FileName = CsvDisplayNameRegistry.GetFileName(_currentDocument.Definition) };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try { _workspace.ExportCsv(_currentDocument, dialog.FileName); SetStatus($"CSV 已导出：{dialog.FileName}"); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "CSV 导出失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void FindInCurrentTable()
    {
        if (_currentDocument == null) return;
        if (!PreparePendingEdits()) return;
        using var dialog = new FindDialog(_currentDocument, replaceMode: false);
        if (dialog.ShowDialog(this) != DialogResult.OK || string.IsNullOrEmpty(dialog.FindText)) return;

        var columnNames = dialog.ColumnName == "全部字段"
            ? _currentDocument.Data.Columns.Cast<DataColumn>().Where(column => column.ColumnName != "ID" && _grid.Columns[column.ColumnName]?.Visible == true).Select(column => column.ColumnName).ToArray()
            : _grid.Columns[dialog.ColumnName]?.Visible == true ? [dialog.ColumnName] : Array.Empty<string>();
        var count = _grid.Rows.Count;
        var start = _grid.CurrentCell?.RowIndex ?? -1;
        var first = count == 0 ? 0 : (start + 1 + count) % count;
        var rowIndexes = Enumerable.Range(0, count).Select(offset => (first + offset) % count).ToArray();
        foreach (var rowIndex in rowIndexes)
        {
            if (_hideEmpty.Checked && !_grid.Rows[rowIndex].Visible) continue;
            if (_grid.Rows[rowIndex].DataBoundItem is not DataRowView view) continue;
            var match = columnNames.FirstOrDefault(column =>
                Convert.ToString(view.Row[column], CultureInfo.InvariantCulture)
                    ?.Contains(dialog.FindText, StringComparison.OrdinalIgnoreCase) == true);
            if (match == null) continue;
            _grid.ClearSelection();
            _grid.CurrentCell = _grid.Rows[rowIndex].Cells[match];
            _grid.Rows[rowIndex].Selected = true;
            _grid.FirstDisplayedScrollingRowIndex = Math.Max(0, rowIndex);
            SetStatus($"已找到：ID={view.Row["ID"]} / {match}");
            return;
        }
        SetStatus("未找到匹配内容。", true);
    }

    private void FindReplaceInCurrentTable()
    {
        if (_currentDocument == null) return;
        if (!PreparePendingEdits()) return;
        using var dialog = new FindDialog(_currentDocument, replaceMode: true);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var rows = _grid.Rows.Cast<DataGridViewRow>()
                .Where(row => row.Visible).Select(row => PhysicalRowIndex(row.Index)).Where(index => index >= 0)
                .ToArray();
            _suppressGridEvents = true;
            int changed;
            try { changed = _workspace.ApplyFindReplace(_currentDocument, rows, dialog.ColumnName, dialog.FindText, dialog.ReplaceText); }
            finally { _suppressGridEvents = false; }
            _grid.Refresh();
            RefreshDirtyState();
            QueueQueryRefresh();
            SetStatus(changed == 0 ? "没有匹配内容。" : $"查找替换完成：{changed} 行。", changed == 0);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "查找替换失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void Rescan()
    {
        if (string.IsNullOrWhiteSpace(_workspace.RootPath)) return;
        if (!PreparePendingEdits()) return;
        if (!ConfirmLeaveEngine()) return;
        if (!ConfirmLeaveFormula()) return;
        if (HasPendingChanges && !ConfirmDiscardOrSave("重新扫描")) return;
        var report = _workspace.Rescan();
        RefreshRangeAfterInternalWrite();
        UpdateScanSummary(report);
        _diagnosticBox.Text = FormatScanDiagnostics(report, 20);
        SyncProfileSelectors();
        SetStatus("扫描完成，扫描结果不会改变读写权限。 ");
        if (IsEngineTab) ShowEngineScanView(forceRescan: true);
    }

    private void RefreshCurrentView()
    {
        RefreshRangeAfterInternalWrite();
        if (IsTerrainTab) { _terrainEditor?.ReloadCatalog(); RefreshTerrainList(); RefreshDirtyState(); return; }
        if (IsRangeTab) { ShowRangeManagementView(); RefreshDirtyState(); return; }
        if (_moduleTabs.SelectedTab?.Tag as string == "__history") { ShowHistoryView(); RefreshDirtyState(); return; }
        if (IsFormulaTab) { ShowFormulaSettingsView(); RefreshDirtyState(); return; }
        if (IsEngineTab) { ShowEngineScanView(forceRescan: true); RefreshDirtyState(); return; }
        if (_resourceModule) { ShowResourceView(); RefreshDirtyState(); return; }
        if (_businessKind.HasValue) { RefreshBusinessSelection(); RefreshQueryNavigation(); RefreshDirtyState(); return; }
        var key = (_tableSelector.SelectedItem as TableChoice)?.Key;
        if (!string.IsNullOrWhiteSpace(key) && _workspace.Documents.TryGetValue(key, out var document))
        {
            RememberGridWidths();
            var previous = _suppressGridEvents;
            _suppressGridEvents = true;
            try
            {
                // Reload callers have already validated the old editor. Do
                // not validate an old row against the replacement document.
                _grid.CancelEdit();
                _editingValues.Clear();
                _currentDocument = document;
                BindPhysicalTableDataSource(document.Data);
                _grid.ReadOnly = false;
                ConfigureReferenceColumns(document);
                ApplyEmptyFilter();
                ApplyGridWidths(key);
            }
            finally { _suppressGridEvents = previous; }
        }
        RefreshDirtyState();
    }

    private void RefreshDirtyState()
    {
        var dataDirty = _workspace.IsDirty || _businessEditors.Values.Any(editor => editor.HasPendingChanges) ||
                        _grid.IsCurrentCellDirty ||
                        (_gridTextGuard?.HasPendingChanges == true && _grid.IsCurrentCellInEditMode);
        var enginePending = HasAnyEngineChanges;
        var formulaPending = _battleFormulaPanel.HasPendingChanges;
        var terrainPending = _terrainEditor?.HasPendingChanges == true;
        var dirty = dataDirty || enginePending || formulaPending || terrainPending;
        _dirtyLabel.Text = dataDirty ? "● 有未保存修改"
            : terrainPending ? "● 有未写回的地形笔迹"
            : formulaPending ? "● 有未写入的公式修改"
            : enginePending ? "● 有未写入的引擎修改"
            : "无未保存修改";
        _dirtyLabel.ForeColor = dirty ? Color.DarkOrange : Color.SeaGreen;
        // Text editors flush on validation/save. Keep Save available while a
        // project is open so a focused text edit can be committed directly.
        _saveButton.Enabled = !string.IsNullOrWhiteSpace(_workspace.RootPath);
        _undoButton.Enabled = _workspace.Commands.CanUndo;
        _redoButton.Enabled = _workspace.Commands.CanRedo;
    }

    private void SetStatus(string text, bool error = false)
    {
        _statusLabel.Text = text;
        _statusLabel.ForeColor = error ? Color.Firebrick : Color.DimGray;
    }

    private bool ConfirmDiscardOrSave(string operation)
    {
        if (!ConfirmLeaveFormula()) return false;
        if (_terrainEditor?.ConfirmLeave() == TerrainLeaveDecision.Cancel) return false;
        if (!HasDataChanges) return true;
        var result = MessageBox.Show(this, $"当前存在未保存修改。是否先保存后再{operation}？", operation, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
        if (result == DialogResult.Yes)
        {
            try
            {
                var save = CommitPendingEdits();
                RefreshDirtyState();
                if (!save.Saved) MessageBox.Show(this, string.Join(Environment.NewLine, save.Messages), "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return save.Saved;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }
        if (result != DialogResult.No) return false;
        DiscardAllEditorInputs();
        _workspace.ReloadLoadedDocuments();
        RefreshCurrentView();
        return true;
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_historyIoBusy) { e.Cancel = true; SetStatus("正在完成保存或恢复事务，请稍候。"); return; }
        if (!PreparePendingEdits()) { e.Cancel = true; return; }
        if (!ConfirmLeaveEngine()) { e.Cancel = true; return; }
        if (!ConfirmLeaveFormula()) { e.Cancel = true; return; }
        if (_terrainEditor?.ConfirmLeave() == TerrainLeaveDecision.Cancel) { e.Cancel = true; return; }
        if (!HasDataChanges) return;
        var result = MessageBox.Show(this, "当前存在未保存修改。请选择保存并退出、不保存退出或取消。", "退出 data 管理器", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
        if (result == DialogResult.Cancel) { e.Cancel = true; return; }
        if (result == DialogResult.Yes)
        {
            try
            {
                var save = CommitPendingEdits();
                if (!save.Saved)
                {
                    e.Cancel = true;
                    MessageBox.Show(this, string.Join(Environment.NewLine, save.Messages), "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                e.Cancel = true;
                MessageBox.Show(this, ex.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    private bool _ownedResourcesDisposed;

    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing && !_ownedResourcesDisposed)
            {
                _ownedResourcesDisposed = true;
                CancelRecordQuery();
                WorkspaceReadCache.Reset(_workspace);
                ReleaseGridWidthSources();
                CancelEngineScan();
                _rangeCatalog.DetailedChanged -= RangeCatalogChanged;
                ReleaseRangeWorkspace();
                ReleaseTerrainWorkspace();
                _terrainEditor?.Dispose();
                _rangeCatalog.Dispose();
                foreach (var panel in _businessEditors.Values.Distinct()) panel.Dispose();
                _businessEditors.Clear();
                _imageEditor.Dispose();
                _resourceAdapter?.Dispose();
                _gridTextGuard?.Dispose();
                _shellTips.Dispose();
                ResetReferenceChoices();
                _referenceLookup.Dispose();
                _resourcePreview.Image?.Dispose();
                _resourcePreview.Image = null;
                _applicationIcon.Dispose();
            }
        }
        finally { base.Dispose(disposing); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_historyIoBusy) return true;
        if (_imageEditor.Visible)
        {
            if (_imageEditor.ExecuteShortcut(keyData)) return true;
            if (_imageEditor.SearchFocused && keyData is Keys.Delete or Keys.Space or
                (Keys.Control | Keys.A) or (Keys.Control | Keys.Z) or (Keys.Control | Keys.Y))
                return base.ProcessCmdKey(ref msg, keyData);
        }
        if (IsTerrainTab && _terrainEditor?.ExecuteShortcut(keyData) == true) return true;
        var ctrl = keyData.HasFlag(Keys.Control);
        var alt = keyData.HasFlag(Keys.Alt);
        var shift = keyData.HasFlag(Keys.Shift);
        var key = keyData & Keys.KeyCode;
        if (ctrl && alt && key == Keys.Z) { HistoryUndo(); return true; }
        if (ctrl && alt && key == Keys.Y) { HistoryRedo(); return true; }
        if (ctrl && key == Keys.S) { SaveProject(); return true; }
        if (ctrl && !alt && key is Keys.Z or Keys.Y)
        {
            var redoText = key == Keys.Y || shift;
            if (_businessEditor.ContainsFocus && _businessEditor.TryUndoFocusedText(redoText)) return true;
            if (_grid.IsCurrentCellInEditMode && _guardedGridEditor?.ContainsFocus == true && _gridTextGuard?.Undo(redoText) == true) return true;
        }
        if (ctrl && shift && key == Keys.Z) { DraftRedo(); return true; }
        if (ctrl && key == Keys.Z) { DraftUndo(); return true; }
        if (ctrl && key == Keys.Y) { DraftRedo(); return true; }
        if (ctrl && key == Keys.A && _grid.Focused)
        {
            _grid.SelectAll();
            return true;
        }
        if (ctrl && key == Keys.B) { OpenBatchDialog(); return true; }
        if (keyData == (Keys.Control | Keys.F))
        {
            if (_currentDocument != null && _grid.Visible) FindInCurrentTable();
            else if (_queryInputs.FirstOrDefault(input => input.CanFocus) is { } input)
            {
                input.Focus();
                input.SelectAll();
            }
            else return base.ProcessCmdKey(ref msg, keyData);
            return true;
        }
        if (ctrl && key == Keys.H) { FindReplaceInCurrentTable(); return true; }
        if (ctrl && key == Keys.E) { ExportCsv(); return true; }
        if (ctrl && key == Keys.I) { ImportCsv(); return true; }
        if (ctrl && key == Keys.R)
        {
            if (!PreparePendingEdits()) return true;
            if (!ConfirmLeaveFormula()) return true;
            if (!HasPendingChanges || ConfirmDiscardOrSave("重新读取"))
            {
                _resourceAdapter?.Invalidate(_workspace.RootPath);
                DiscardAllEditorInputs(); _workspace.ReloadLoadedDocuments(); RefreshCurrentView();
            }
            return true;
        }
        if (key == Keys.F5) { Rescan(); return true; }
        if (key == Keys.Escape && _grid.ContainsFocus)
        {
            if (_grid.IsCurrentCellInEditMode) _grid.CancelEdit();
            else _grid.ClearSelection();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private sealed record TableChoice(string Key, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    private sealed record ReferenceChoice(int Value, string Display);
    private sealed record EntityChoice(int Id, string Name)
    {
        public override string ToString() => string.IsNullOrWhiteSpace(Name)
            ? $"{Id.ToString(CultureInfo.InvariantCulture)}：未命名"
            : $"{Id.ToString(CultureInfo.InvariantCulture)}：{Name}";
    }

    private sealed record ResourceChoice(string Key, string Name)
    {
        public override string ToString() => Name;
    }
}
