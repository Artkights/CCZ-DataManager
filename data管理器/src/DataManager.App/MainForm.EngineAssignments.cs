using System.Globalization;
using System.Text;
using DataManager.Core.Domain;
using DataManager.Core.Editing;
using DataManager.Core.Models;
using DataManager.Core.Scanner;

namespace DataManager.App;

public sealed partial class MainForm
{
    private readonly TabControl _engineSubTabs = new() { Dock = DockStyle.Top, Height = 34, Visible = false };
    private readonly EngineAssignmentPanel _engineItemAssignments = new(false) { Visible = false };
    private readonly EngineSelectorPanel _engineSelectorAssignments = new() { Visible = false };
    private readonly EngineAssignmentPanel _engineJobAssignments = new(true) { Visible = false };
    private readonly EngineAssignmentPanel _enginePersonAssignments = new(false, true) { Visible = false };
    private readonly CheckBox _engineItemBySelector = new() { Text = "按宝物特效号", AutoSize = true, Checked = true, Visible = false };
    private readonly CheckBox _engineShowEmptySelectors = new() { Text = "包含无宝物的特效号", AutoSize = true, Checked = true, Visible = false };
    private readonly TextBox _engineEntityFilter = new() { Width = 218, PlaceholderText = "筛选左侧编号或名称" };
    private readonly Dictionary<EnginePage, string> _engineEntityFilters = [];
    private readonly EngineEffectAssignmentService _engineAssignmentService = new();
    private EngineEffectAssignmentCatalog? _engineAssignmentCatalog;
    private EngineEffectAssignmentDraft? _engineAssignmentDraft;
    private EngineEffectScanReport? _engineAssignmentReport;
    private string? _engineAssignmentFingerprint;
    private int? _engineSelectedItem;
    private int? _engineSelectedSelector;
    private int? _engineSelectedJob;
    private int? _engineSelectedPerson;
    private EnginePage _enginePreviousSubpage;
    private bool _bindingEngineSubpage;
    private enum EnginePage { Effects, Items, Jobs, Persons, Transform, Constants }
    private EnginePage EngineSubpage => _engineSubTabs.SelectedTab?.Tag is EnginePage page ? page : EnginePage.Effects;
    private bool HasEngineAssignmentChanges => _engineAssignmentDraft?.HasPendingChanges == true;
    private bool HasAnyEngineChanges => _engineDetail.HasPendingChanges || HasEngineAssignmentChanges;

    private void InitializeEngineAssignmentNavigation()
    {
        _engineFilterHost.Controls.Add(_engineCancelScan);
        _engineFilterHost.SizeChanged += (_, _) =>
        {
            var width = _engineFilterHost.ClientSize.Width - _engineFilterHost.Padding.Horizontal - _engineEntityFilter.Margin.Horizontal;
            if (width > 60) _engineEntityFilter.Width = width;
        };
        _engineEntityFilter.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { _engineEntityFilter.Clear(); e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Enter) { _entityList.Focus(); e.SuppressKeyPress = true; }
        };
        _engineCancelScan.Click += (_, _) => { CancelEngineScan(); _engineCancelScan.Visible = false; SetStatus("引擎扫描已取消；再次进入子页可重新扫描。"); };
        _engineItemBySelector.CheckedChanged += (_, _) =>
        {
            _engineShowEmptySelectors.Visible = EngineSubpage == EnginePage.Items && _engineItemBySelector.Checked;
            if (!IsEngineTab || EngineSubpage != EnginePage.Items) return;
            ShowEngineAssignmentView();
        };
        _engineShowEmptySelectors.CheckedChanged += (_, _) =>
        {
            if (!IsEngineTab || EngineSubpage != EnginePage.Items) return;
            ShowEngineAssignmentView();
        };
        foreach (var (page, name) in new[] { (EnginePage.Effects, "特效管理"), (EnginePage.Items, "宝物特效"), (EnginePage.Jobs, "兵种特效"), (EnginePage.Persons, "个人特效"), (EnginePage.Transform, "质变设定"), (EnginePage.Constants, "常量") })
            _engineSubTabs.TabPages.Add(new TabPage(name) { Tag = page });
        _engineSubTabs.SelectedIndex = 0;
        _engineSubTabs.Selecting += (_, args) => { if (!PreparePendingEdits()) args.Cancel = true; };
        _engineSubTabs.SelectedIndexChanged += (_, _) =>
        {
            if (_bindingEngineSubpage) return;
            _engineEntityFilters[_enginePreviousSubpage] = _engineEntityFilter.Text;
            _enginePreviousSubpage = EngineSubpage;
            _bindingEngineSubpage = true;
            try { _engineEntityFilter.Text = _engineEntityFilters.GetValueOrDefault(EngineSubpage, string.Empty); }
            finally { _bindingEngineSubpage = false; }
            if (IsEngineTab) ShowEngineScanView();
        };
        _engineEntityFilter.TextChanged += (_, _) =>
        {
            if (_bindingEngineSubpage || !IsEngineTab) return;
            if (EngineSubpage == EnginePage.Effects) EngineFilterChanged();
            else if (EngineSubpage == EnginePage.Transform) PopulateTransformList();
            else PopulateAssignmentEntityList();
        };
        foreach (var panel in new[] { _engineItemAssignments, _engineJobAssignments, _enginePersonAssignments })
        {
            panel.PreparePoolSelection = row => PrepareEnginePoolSelection(panel.IsJob, panel.IsPerson, row);
            panel.BindRequested += (_, e) => StageEngineAssignment(panel.IsJob, panel.IsPerson, e.Row, remove: false);
            panel.UnbindRequested += (_, e) => StageEngineAssignment(panel.IsJob, panel.IsPerson, e.Row, remove: true);
            panel.ValueRequested += (_, e) => StageEngineAssignmentValue(panel.IsJob, panel.IsPerson, e.Row);
            panel.CommitRequested += (_, _) => TryCommitAllEngineChanges();
            panel.DiscardRequested += (_, _) =>
            {
                if (!HasEngineAssignmentChanges) return;
                if (MessageBox.Show(this, "撤销宝物、兵种和个人页面中的全部分配草稿？", "撤销分配草稿", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                DiscardEngineAssignmentChanges();
                ShowEngineAssignmentView();
                RefreshDirtyState();
            };
        }
        _engineSelectorAssignments.BindRequested += (_, e) => StageSelectorAssignment(e.Row, remove: false);
        _engineSelectorAssignments.UnbindRequested += (_, e) => StageSelectorAssignment(e.Row, remove: true);
        _engineSelectorAssignments.ValueRequested += (_, e) => StageSelectorAssignmentValue(e.Row);
        _engineSelectorAssignments.OwnerSelectorRequested += (_, e) => StageSelectorItemSelector(e.Row);
        _engineSelectorAssignments.NameEditRequested += (_, _) => EditSelectorName();
        _engineSelectorAssignments.SuffixEditRequested += (_, _) => EditSelectorSuffix();
        _engineSelectorAssignments.OwnerSelected += (_, e) =>
        {
            if (int.TryParse(e.Row.Number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var itemId))
                _engineSelectedItem = itemId;
        };
        _engineSelectorAssignments.CommitRequested += (_, _) => TryCommitAllEngineChanges();
        _engineSelectorAssignments.DiscardRequested += (_, _) =>
        {
            if (!HasEngineAssignmentChanges) return;
            if (MessageBox.Show(this, "撤销宝物、兵种和个人页面中的全部分配草稿？", "撤销分配草稿", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            DiscardEngineAssignmentChanges();
            ShowEngineAssignmentView();
            RefreshDirtyState();
        };
        _engineDetail.CommitAllRequested = _ => TryCommitAllEngineChanges();
    }

    private void ResetEngineAssignments()
    {
        CancelEngineScan();
        _engineReportFingerprint = null;
        _engineAssignmentFingerprint = null;
        _engineCancelScan.Visible = false;
        _engineAssignmentCatalog = null;
        _engineAssignmentDraft = null;
        _engineAssignmentReport = null;
        _engineSelectedItem = null;
        _engineSelectedSelector = null;
        _engineSelectedJob = null;
        _engineSelectedPerson = null;
        _engineEntityFilters.Clear();
        _enginePreparedAssignments.Clear();
        _engineItemAssignments.ShowEmpty("尚未打开项目。");
        _engineSelectorAssignments.ShowEmpty("尚未打开项目。");
        _engineJobAssignments.ShowEmpty("尚未打开项目。");
        _enginePersonAssignments.ShowEmpty("尚未打开项目。");
    }

    private void EnsureEngineAssignmentCatalog()
    {
        if (_engineReport == null) return;
        if (HasEngineAssignmentChanges) return;
        var fingerprint = _engineAssignmentService.Fingerprint(_workspace, _engineReport);
        if (_engineAssignmentCatalog != null && _engineAssignmentFingerprint == fingerprint) return;
        _engineAssignmentCatalog = _engineAssignmentService.Read(_workspace, _engineReport);
        _engineAssignmentDraft = _engineAssignmentService.CreateDraft(_engineAssignmentCatalog);
        _engineAssignmentReport = _engineReport;
        _engineAssignmentFingerprint = fingerprint;
    }

    /// <summary>特效管理的两个特效号下拉框与宝物/兵种特效页使用同一份编号和名称。</summary>
    private void BindEngineEffectChoices()
    {
        if (_engineReport == null) return;
        try
        {
            EnsureEngineAssignmentCatalog();
            if (_engineAssignmentCatalog is not { } catalog) return;
            var draft = _engineAssignmentDraft ?? _engineAssignmentService.CreateDraft(catalog);
            var effects = _engineAssignmentService.GetEffects(draft);
            _engineDetail.BindEffectChoices(BuildItemEffectChoices(catalog, effects), BuildJobEffectChoices(catalog, effects));
        }
        catch (Exception ex) { SetStatus("特效号下拉列表读取失败：" + ex.Message, true); }
    }

    private static string SelectorName(EngineEffectAssignmentCatalog catalog, int id)
    {
        if (id == 255) return "未分配";
        if (catalog.ItemEffectNames.TryGetValue(id, out var text) && !string.IsNullOrWhiteSpace(text)) return text;
        return catalog.Selectors.FirstOrDefault(slot => slot.Selector == id)?.Name ?? "未命名（空槽）";
    }

    private static IReadOnlyList<EngineEffectChoiceItem> BuildItemEffectChoices(
        EngineEffectAssignmentCatalog catalog, IReadOnlyList<EngineEffectAssignmentEffect> effects)
        => catalog.KnownItemSelectors.Concat(effects.SelectMany(effect => effect.ItemSelectors))
            .Concat(catalog.ItemEffectSlotIds).Where(id => id is >= 0 and < 255).Distinct().Order()
            .Select(id => new EngineEffectChoiceItem(id, SelectorName(catalog, id)) { ShowHex = true }).ToArray();

    private IReadOnlyList<EngineEffectChoiceItem> BuildJobEffectChoices(
        EngineEffectAssignmentCatalog catalog, IReadOnlyList<EngineEffectAssignmentEffect> effects)
        => effects.Where(effect => effect.PersonalEffectId is >= 0 and < 255)
            .Select(effect => effect.PersonalEffectId!.Value).Distinct().Order()
            .Select(id => new EngineEffectChoiceItem(id, EngineRowName(id))).ToArray();

    private string EngineRowName(int id)
    {
        var name = _engineDetail.DraftName(id) ?? _engineRows.FirstOrDefault(row => row.EffectId == id)?.Name;
        return string.IsNullOrWhiteSpace(name) ? $"未命名特效 {id}" : name;
    }

    private void ShowEngineAssignmentView()
    {
        _engineDetail.Visible = false;
        var useSelectorView = EngineSubpage == EnginePage.Items && _engineItemBySelector.Checked;
        if (_navigationSplit != null)
            _navigationSplit.SplitterDistance = EngineSubpage == EnginePage.Items ? 300 : 246;
        _engineItemAssignments.Visible = EngineSubpage == EnginePage.Items && !useSelectorView;
        _engineSelectorAssignments.Visible = useSelectorView;
        _engineJobAssignments.Visible = EngineSubpage == EnginePage.Jobs;
        _enginePersonAssignments.Visible = EngineSubpage == EnginePage.Persons;
        var panel = EngineSubpage == EnginePage.Jobs ? _engineJobAssignments
            : EngineSubpage == EnginePage.Persons ? _enginePersonAssignments
            : useSelectorView ? null : _engineItemAssignments;
        (useSelectorView ? (Control)_engineSelectorAssignments : panel!).BringToFront();
        _engineSubTabs.SendToBack();
        _engineOnlyWithCalls.Visible = false;
        try
        {
            EnsureEngineAssignmentCatalog();
            PopulateAssignmentEntityList();
        }
        catch (Exception ex)
        {
            if (useSelectorView) _engineSelectorAssignments.ShowEmpty("分配数据读取失败：" + ex.Message);
            else panel!.ShowEmpty("分配数据读取失败：" + ex.Message);
            SetStatus("分配数据读取失败：" + ex.Message, true);
        }
    }

    private void PopulateAssignmentEntityList()
    {
        if (_engineAssignmentCatalog is not { } catalog) return;
        var isJob = EngineSubpage == EnginePage.Jobs;
        var isPerson = EngineSubpage == EnginePage.Persons;
        var selectorView = !isJob && !isPerson && _engineItemBySelector.Checked;
        var current = isPerson ? _engineSelectedPerson : isJob ? _engineSelectedJob : selectorView ? _engineSelectedSelector : _engineSelectedItem;
        var entities = new List<object>();
        if (isPerson)
            entities.AddRange(catalog.Persons.Select(person => new EngineAssignmentEntityChoice(person.Id, person.Name)));
        else if (isJob)
            entities.AddRange(catalog.Jobs.Select(job => new EngineAssignmentEntityChoice(job.Id, job.Name)));
        else if (selectorView)
            entities.AddRange(catalog.Selectors.Where(selector => _engineShowEmptySelectors.Checked || selector.HasActiveItems)
                .Select(selector => new EngineSelectorChoice(selector.Selector, selector.Name, selector.ItemCount)));
        else
            entities.AddRange(catalog.Items.Select(item => new EngineAssignmentEntityChoice(item.Id, item.Name)));
        var text = _engineEntityFilter.Text.Trim();
        var choices = entities.Where(item => text.Length == 0 || item.ToString()!.Contains(text, StringComparison.OrdinalIgnoreCase)
            || item is EngineSelectorChoice choice && choice.Selector.ToString().Contains(text, StringComparison.Ordinal)).ToArray();
        _suppressEngineSelection = true;
        _entityList.BeginUpdate();
        try
        {
            _entityList.Items.Clear();
            _entityList.Items.AddRange(choices);
            var index = selectorView
                ? Array.FindIndex(choices, choice => choice is EngineSelectorChoice selector && selector.Selector == current)
                : Array.FindIndex(choices, choice => choice is EngineAssignmentEntityChoice entity && entity.Id == current);
            if (index < 0 && selectorView && choices.Length > 0) index = 0;
            if (index < 0 && !isJob && !isPerson && !selectorView && current == null)
                index = Array.FindIndex(choices, choice => choice is EngineAssignmentEntityChoice entity && entity.Id == 16);
            if (index < 0 && choices.Length > 0) index = 0;
            if (index >= 0) _entityList.SelectedIndex = index;
        }
        finally { _entityList.EndUpdate(); _suppressEngineSelection = false; }
        _quickLookup.SetOptions(isPerson ? catalog.Persons.Select(person => new IdNameOption(person.Id, person.Name))
            : isJob ? catalog.Jobs.Select(job => new IdNameOption(job.Id, job.Name))
            : selectorView ? catalog.Selectors.Where(selector => _engineShowEmptySelectors.Checked || selector.HasActiveItems)
                .Select(selector => new IdNameOption(selector.Selector, selector.Name))
            : catalog.Items.Select(item => new IdNameOption(item.Id, item.Name)));
        if (_entityList.SelectedItem is EngineSelectorChoice selectedSelector)
        {
            _engineSelectedSelector = selectedSelector.Selector;
            SetEngineLookup(selectedSelector.Selector);
        }
        else if (_entityList.SelectedItem is EngineAssignmentEntityChoice selected)
        {
            if (isPerson) _engineSelectedPerson = selected.Id;
            else if (isJob) _engineSelectedJob = selected.Id;
            else _engineSelectedItem = selected.Id;
            SetEngineLookup(selected.Id);
        }
        BindSelectedEngineAssignment();
    }

    private sealed record EngineSelectorChoice(int Selector, string Name, int ItemCount)
    {
        public override string ToString() => $"0x{Selector:X2}：{Name}";
    }

    private void BindSelectedEngineAssignment()
    {
        if (_engineAssignmentDraft is not { } draft || _engineAssignmentCatalog is not { } catalog) return;
        var isJob = EngineSubpage == EnginePage.Jobs;
        var isPerson = EngineSubpage == EnginePage.Persons;
        if (!isJob && !isPerson && _engineItemBySelector.Checked)
        {
            BindSelectorAssignment(draft, catalog);
            return;
        }
        var id = isPerson ? _engineSelectedPerson : isJob ? _engineSelectedJob : _engineSelectedItem;
        var panel = isPerson ? _enginePersonAssignments : isJob ? _engineJobAssignments : _engineItemAssignments;
        if (id == null || _entityList.Items.Count == 0) { panel.ShowEmpty("没有符合筛选条件的对象。"); return; }
        var item = !isJob && !isPerson ? catalog.Items.FirstOrDefault(entity => entity.Id == id) : null;
        if (item != null) item = _engineAssignmentService.EffectiveItem(draft, item);
        var job = isJob ? catalog.Jobs.FirstOrDefault(entity => entity.Id == id) : null;
        var person = isPerson ? catalog.Persons.FirstOrDefault(entity => entity.Id == id) : null;
        var effects = _engineAssignmentService.GetEffects(draft);
        var assigned = isPerson ? _engineAssignmentService.GetPersonAssignments(draft, id.Value)
            : isJob ? _engineAssignmentService.GetJobAssignments(draft, id.Value)
            : _engineAssignmentService.GetItemAssignments(draft, id.Value);
        var assignedRows = new List<EngineAssignmentDisplayRow>();
        foreach (var effect in assigned)
        {
            if (isJob)
            {
                foreach (var slot in effect.JobSlots.Where(slot => !slot.IsFree && (slot.JobId == id || slot.AffectedJobIds.Contains(id.Value))))
                    assignedRows.Add(AssignmentRow(effect, true, false, item, job, slot, null, false));
            }
            else if (isPerson)
            {
                foreach (var slot in effect.PersonSlots.Where(slot => !slot.IsFree &&
                             (slot.PersonId == id || slot.AffectedPersonIds.Contains(id.Value))))
                    assignedRows.Add(AssignmentRow(effect, false, true, item, job, null, slot, false));
            }
            else assignedRows.Add(AssignmentRow(effect, false, false, item, job, null, null, false));
        }
        var assignedKeys = assigned.Select(effect => effect.Key).ToHashSet(StringComparer.Ordinal);
        var pool = effects.Where(effect => (isPerson ? effect.PersonPoolVisible : isJob ? effect.JobPoolVisible : effect.ItemPoolVisible) &&
                !assignedKeys.Contains(effect.Key))
            .Select(effect => AssignmentRow(effect, isJob, isPerson, item, job, null, null, true)).ToArray();
        var shared = isPerson ? $"个人特效 · * 后的数字表示空余人物槽数。{catalog.PersonLayoutEvidence}"
            : isJob ? $"* 后的数字表示空余兵种槽数。{catalog.JobMatchMode}；{catalog.JobLayoutEvidence}"
            : item == null ? string.Empty : $"当前宝物特效号：{item.Selector}；共用：" +
                (item.NeedsSpecialType && !draft.SpecialItemIds.Contains(item.Id) ? "普通类型尚未启用装备特效；分配时转换为同类特殊装备" :
                    item.Selector == 255 || item.SelectorFileOffset < 0 ? "未分配有效特效号" :
                    string.Join("、", catalog.Items.Where(other => other.SelectorFileOffset >= 0 &&
                        (!other.NeedsSpecialType || draft.SpecialItemIds.Contains(other.Id)) &&
                        draft.ItemSelectorTargets.GetValueOrDefault(other.Id, other.Selector) == item.Selector).Select(other => other.Display)));
        var title = isPerson ? "个人特效 · " + person?.Display
            : isJob ? "兵种特效 · " + job?.Display : "宝物特效 · " + item?.Display;
        panel.BindEntity(title, shared, assignedRows, pool, HasAnyEngineChanges);
        var scope = isPerson ? "人物" : isJob ? "兵种" : "宝物";
        SetStatus($"{scope} {id}：已分配 {assignedRows.Count} 项；特效池 {pool.Length} 项。双击可用条目加入草稿。" + (HasEngineAssignmentChanges ? " 分配草稿尚未写入。" : string.Empty));
    }

    private void BindSelectorAssignment(EngineEffectAssignmentDraft draft, EngineEffectAssignmentCatalog catalog)
    {
        var selector = _engineSelectedSelector ?? catalog.Selectors
            .FirstOrDefault(entity => _engineShowEmptySelectors.Checked || entity.HasActiveItems)?.Selector;
        if (selector is not { } value || _entityList.Items.Count == 0)
        {
            _engineSelectorAssignments.ShowEmpty("没有符合筛选条件的宝物特效号。");
            return;
        }
        var owners = _engineAssignmentService.GetSelectorItems(draft, value)
            .Select(item => _engineAssignmentService.EffectiveItem(draft, item)).ToList();
        var owner = owners.FirstOrDefault(item => item.Id == _engineSelectedItem) ?? owners.FirstOrDefault();
        _engineSelectedItem = owner?.Id;
        var effectList = _engineAssignmentService.GetEffects(draft);
        var assigned = _engineAssignmentService.GetSelectorAssignments(draft, value);
        var assignedKeys = assigned.Select(effect => effect.Key).ToHashSet(StringComparer.Ordinal);
        var pool = effectList.Where(effect => !assignedKeys.Contains(effect.Key))
            .OrderBy(effect => effect.Kind == EngineEffectAssignmentKind.SharedLookup ? 0 :
                effect.Kind == EngineEffectAssignmentKind.StaticStat ? 1 : 2)
            .ThenBy(effect => effect.PersonalEffectId ?? int.MaxValue)
            .ToArray();
        var ownerRows = owners.Select(SelectorOwnerRow).ToArray();
        var assignedRows = assigned.Select(effect => AssignmentRow(effect, false, false, owner, null, null, null, false,
            BindingTypeText(effect), SelectorText(effect))).ToArray();
        if (owners.Count > 1)
            assignedRows = assignedRows.Select(row => row with { Value = "见关联宝物" }).ToArray();
        var poolRows = pool.Select(effect => AssignmentRow(effect, false, false, owner, null, null, null, true,
            BindingTypeText(effect), SelectorText(effect)) with { Value = "—" }).ToArray();
        var name = SelectorName(catalog, value);
        var shared = $"宝物特效号 {value}";
        if (owners.Count == 0 && assignedRows.Length > 0)
            shared += " · 尚无宝物";
        var canRename = value is >= 0x1A and < 0xFF && catalog.ItemEffectSlotIds.Contains(value) &&
            (value < 0x80 || catalog.WritableExtendedNames.Contains(value) || _engineAssignmentReport?.EngineVersion == "6.6");
        if (!canRename) shared += " · 名称只读";
        var suffixSlot = catalog.ItemSuffixSlots.GetValueOrDefault(value);
        if (suffixSlot is { IsWritable: false })
            shared += $" · 后缀 {ItemEffectSuffixService.Name(suffixSlot.TypeCode, _engineAssignmentReport?.EngineVersion)}（引擎计算）";
        _engineSelectorAssignments.BindEntity($"宝物特效 · 0x{value:X2}：{name}", shared, ownerRows, assignedRows, poolRows,
            value != 255, canRename, HasEngineAssignmentChanges, catalog.ItemEffectNames,
            suffixSlot?.IsWritable == true);
        SetStatus($"宝物特效号 0x{value:X2} · {owners.Count} 件宝物 · 已绑定 {assignedRows.Length} 项 · 可分配 {poolRows.Count(row => row.Selectable)} 项");
    }

    private static EngineAssignmentDisplayRow SelectorOwnerRow(EngineEffectItemEntity item)
    {
        var details = new StringBuilder()
            .AppendLine($"宝物：{item.Display}")
            .AppendLine($"类型：{item.Category}" + (item.NeedsSpecialType ? "（普通装备；分配时会转为特殊类型）" : string.Empty))
            .AppendLine( $"宝物特效号：0x{item.Selector:X2}")
            .AppendLine($"特效值来源：{item.ValueSource}");
        if (item.SharedItemIds.Count > 0)
            details.AppendLine("共用特效号的宝物：" + string.Join("、", item.SharedItemIds));
        return new EngineAssignmentDisplayRow(
            "item:" + item.Id, "item:" + item.Id, item.Id.ToString(CultureInfo.InvariantCulture), item.Name,
            item.Value?.ToString(CultureInfo.InvariantCulture) ?? "未确认",
            item.Category + (item.NeedsSpecialType ? "（需转特殊）" : string.Empty),
            details.ToString(), item.SelectorFileOffset >= 0 && !item.NeedsSpecialType, false, null, item.Value, item.ValueFileOffset >= 0);
    }

    private static string BindingTypeText(EngineEffectAssignmentEffect effect) => effect.Kind switch
    {
        EngineEffectAssignmentKind.StaticStat => "静态数值型",
        EngineEffectAssignmentKind.NativeHp => "原生HP",
        EngineEffectAssignmentKind.NativeMp => "原生MP",
        _ => "调用点型"
    };

    private static string SelectorText(EngineEffectAssignmentEffect effect)
        => effect.ItemSelectors.Count == 0 ? "—" : string.Join("/", effect.ItemSelectors.Select(value => $"0x{value:X2}"));

    private EngineAssignmentDisplayRow AssignmentRow(EngineEffectAssignmentEffect effect, bool isJob, bool isPerson,
        EngineEffectItemEntity? item, EngineEffectJobEntity? job, EngineEffectJobSlot? slot,
        EngineEffectPersonSlot? personSlot, bool pool, string? bindingType = null, string? selectorText = null)
    {
        if (effect.PersonalEffectId is int rowId && effect.Key.StartsWith("effect:", StringComparison.Ordinal))
        {
            var original = _engineRows.FirstOrDefault(row => row.EffectId == rowId)?.Name;
            var qualifier = !string.IsNullOrWhiteSpace(original) && effect.Name.StartsWith(original, StringComparison.Ordinal)
                ? effect.Name[original.Length..] : string.Empty;
            effect = effect with { Name = EngineRowName(rowId) + qualifier };
        }
        var number = effect.PersonalEffectId?.ToString(CultureInfo.InvariantCulture) ?? (effect.Kind == EngineEffectAssignmentKind.NativeHp ? "原生HP" : effect.Kind == EngineEffectAssignmentKind.NativeMp ? "原生MP" : "—");
        var name = pool && (isJob || isPerson) ? (isJob ? effect.JobPoolDisplay : effect.PersonPoolDisplay) : effect.Name;
        if (!isJob && !isPerson && effect.Aliases.Count > 0)
            name = $"{effect.Name}（{string.Join("、", effect.Aliases)}）";
        var canSelect = isPerson ? effect.CanBindPerson : isJob ? effect.CanBindJob : effect.CanBindItem;
        if (!isJob && !isPerson && effect.Kind is EngineEffectAssignmentKind.NativeHp or EngineEffectAssignmentKind.NativeMp)
            canSelect = false;
        var readOnlyReason = isPerson ? effect.PersonReadOnlyReason : isJob ? effect.JobReadOnlyReason : effect.ItemReadOnlyReason;
        if (!isJob && !isPerson && effect.Kind is EngineEffectAssignmentKind.NativeHp or EngineEffectAssignmentKind.NativeMp)
            readOnlyReason = "原生能力，使用专用适配器，不进入普通宝物特效号分配。";
        if (isJob && !canSelect)
            readOnlyReason = effect.Kind is EngineEffectAssignmentKind.NativeHp or EngineEffectAssignmentKind.NativeMp
                ? "此原生能力不使用兵种分配槽。"
                : _engineAssignmentCatalog?.JobLayoutVerified == false
                    ? _engineAssignmentCatalog.JobLayoutEvidence
                    : string.IsNullOrWhiteSpace(readOnlyReason) ? "尚未验证此特效的真实兵种分配槽。" : readOnlyReason;
        if (isPerson && !canSelect)
            readOnlyReason = _engineAssignmentCatalog?.PersonLayoutVerified == false
                ? _engineAssignmentCatalog.PersonLayoutEvidence
                : string.IsNullOrWhiteSpace(readOnlyReason) ? "尚未验证此特效的真实人物分配槽。" : readOnlyReason;
        var valueInfo = DescribeItemValue(effect, item);
        var value = isJob ? slot?.Value.ToString(CultureInfo.InvariantCulture) ??
            (effect.SharedJobValue && effect.JobSlots.Count > 0 ? "共用N=" + effect.JobSlots[0].Value : "双击后填写")
            : isPerson ? personSlot?.Value.ToString(CultureInfo.InvariantCulture) ??
            (effect.PersonSlots.Count > 0 ? "共用N=" + effect.PersonSlots[0].Value : "双击后填写")
            : valueInfo.Display;
        var description = string.IsNullOrWhiteSpace(effect.Description)
            ? string.Join("；", new[] { effect.Conditions, effect.ValueSource }.Where(text => !string.IsNullOrWhiteSpace(text)))
            : effect.Description;
        var details = new StringBuilder();
        details.AppendLine($"{number}：{effect.Name}").AppendLine(description);
        details.AppendLine("实现状态：" + effect.ImplementationStatus);
        details.AppendLine("来源：" + effect.Source).AppendLine("数值来源：" + effect.ValueSource);
        if (!isJob && !isPerson) details.AppendLine("装备值模式：" + valueInfo.Explanation);
        if (effect.BindingGroup != null) details.AppendLine("本绑定组关联特效：" + string.Join("、", effect.BindingGroup.EffectIds));
        if (effect.SharedJobValue) details.AppendLine("本行人物/兵种共用N；受影响人物ID：" + string.Join("、", effect.SharedPersonIds));
        if (item != null) details.AppendLine($"宝物：{item.Display}；{item.ValueSource}；共用特效号 {item.Selector}");
        if (effect.Conditions.Length > 0) details.AppendLine("生效条件：" + effect.Conditions);
        if (effect.ItemSelectors.Count > 0) details.AppendLine("宝物特效号：" + string.Join("、", effect.ItemSelectors));
        foreach (var point in effect.BindingPoints)
            details.AppendLine($"消费者：0x{point.CallAddress:X8}；入口 0x{point.EntryTarget:X8}；模式 {point.ValueMode}；叠加 {point.StackingMode}；{point.Pattern}");
        foreach (var binding in effect.JobSlots)
        {
            var nameForJob = _engineAssignmentCatalog?.Jobs.FirstOrDefault(candidate => candidate.Id == binding.JobId)?.Display ?? binding.JobId.ToString(CultureInfo.InvariantCulture);
            details.AppendLine(binding.IsFree ? $"槽 {binding.Slot + 1}：空闲（255）" : $"槽 {binding.Slot + 1}：{nameForJob}，N={binding.Value}；{binding.MatchScope}");
            if (!binding.IsFree) details.AppendLine("影响兵种：" + string.Join("、", binding.AffectedJobIds.Select(id => _engineAssignmentCatalog?.Jobs.FirstOrDefault(candidate => candidate.Id == id)?.Display ?? id.ToString(CultureInfo.InvariantCulture))));
            if (!binding.IsFree && binding.PotentialAffectedJobIds.Count > 0) details.AppendLine("切换为同族继承后可能影响：" + string.Join("、", binding.PotentialAffectedJobIds.Select(id => _engineAssignmentCatalog?.Jobs.FirstOrDefault(candidate => candidate.Id == id)?.Display ?? id.ToString(CultureInfo.InvariantCulture))));
        }
        foreach (var binding in effect.PersonSlots)
        {
            var nameForPerson = _engineAssignmentCatalog?.Persons.FirstOrDefault(candidate => candidate.Id == binding.PersonId)?.Display ?? binding.PersonId.ToString(CultureInfo.InvariantCulture);
            details.AppendLine(binding.IsFree ? $"人物槽 {binding.Slot + 1}：空闲（1024）" : $"人物槽 {binding.Slot + 1}：{nameForPerson}，N={binding.Value}；{binding.MatchScope}");
        }
        if (slot != null && job != null) details.AppendLine(slot.JobId == job.Id ? "当前选择由本兵种槽直接命中。" : $"当前选择由兵种 {slot.JobId} 的槽继承命中；修改或移除会影响该槽列出的全部兵种。");
        if (!canSelect) details.AppendLine("只读原因：" + readOnlyReason);
        if (HasEngineAssignmentChanges) details.AppendLine("当前显示包含未写入草稿；提交前会展示实际文件差异与影响。");
        var occupiedByOther = !isJob && !isPerson && pool && CurrentItemOwners(effect).Count > 0;
        if (!isJob && !isPerson && CurrentItemOwners(effect).Count > 0) details.AppendLine("已分配给：" + string.Join("、", CurrentItemOwners(effect)));
        var slotIndex = isPerson ? personSlot?.Slot : slot?.Slot;
        var full = pool && (isPerson ? effect.IsPersonPoolFull : isJob ? effect.IsJobPoolFull : occupiedByOther);
        var numeric = isJob ? slot?.Value : isPerson ? personSlot?.Value : valueInfo.Editable ? item?.Value : null;
        var selectorNames = effect.ItemSelectors
            .Select(selector => _engineAssignmentCatalog?.ItemEffectNames.GetValueOrDefault(selector, string.Empty) ?? string.Empty)
            .Where(text => !string.IsNullOrWhiteSpace(text)).Distinct().ToArray();
        var searchText = string.Join(" ", new[]
        {
            number, name, description, effect.Key,
            string.Join(" ", effect.ItemSelectors.Select(value => $"0x{value:X2}")),
            string.Join(" ", selectorNames),
            string.Join(" ", effect.Aliases),
            string.Join(" ", CurrentItemOwners(effect)),
            readOnlyReason
        }.Where(text => !string.IsNullOrWhiteSpace(text)));
        return new EngineAssignmentDisplayRow(effect.Key + (slotIndex == null ? string.Empty : ":" + slotIndex), effect.Key, number, name, value,
            description, details.ToString(), canSelect, full, slotIndex, numeric, isJob || isPerson || valueInfo.Editable, readOnlyReason,
            selectorText ?? SelectorText(effect), bindingType ?? BindingTypeText(effect), searchText);
    }

    private void SelectEngineAssignmentEntity(int id)
    {
        if (_entityList.Items.Cast<object>().OfType<EngineAssignmentEntityChoice>().All(choice => choice.Id != id)) _engineEntityFilter.Clear();
        var index = _entityList.Items.Cast<object>().ToList().FindIndex(item => item is EngineAssignmentEntityChoice choice && choice.Id == id);
        if (index < 0) { SetStatus($"没有找到{(EngineSubpage == EnginePage.Persons ? "人物" : EngineSubpage == EnginePage.Jobs ? "兵种" : "宝物")} {id}。", true); return; }
        _suppressEngineSelection = true;
        try { _entityList.SelectedIndex = index; }
        finally { _suppressEngineSelection = false; }
        if (EngineSubpage == EnginePage.Persons) _engineSelectedPerson = id;
        else if (EngineSubpage == EnginePage.Jobs) _engineSelectedJob = id;
        else _engineSelectedItem = id;
        SetEngineLookup(id);
        BindSelectedEngineAssignment();
    }

    private void SelectEngineAssignmentSelector(int selector)
    {
        if (EngineSubpage != EnginePage.Items || !_engineItemBySelector.Checked) return;
        if (_entityList.Items.Cast<object>().OfType<EngineSelectorChoice>().All(choice => choice.Selector != selector)) _engineEntityFilter.Clear();
        var index = _entityList.Items.Cast<object>().ToList().FindIndex(item => item is EngineSelectorChoice choice && choice.Selector == selector);
        if (index < 0) { SetStatus($"没有找到宝物特效号 0x{selector:X2}。", true); return; }
        _suppressEngineSelection = true;
        try { _entityList.SelectedIndex = index; }
        finally { _suppressEngineSelection = false; }
        _engineSelectedSelector = selector;
        SetEngineLookup(selector);
        BindSelectedEngineAssignment();
    }

    private void StageSelectorAssignment(EngineAssignmentDisplayRow row, bool remove)
    {
        if (_engineAssignmentDraft is not { } draft || _engineSelectedSelector is not { } selector || !row.Selectable) return;
        if (!remove && row.BindingType is not ("静态数值型" or "原生HP" or "原生MP") && !PrepareEnginePoolSelection(false, false, row)) return;
        var result = remove
            ? _engineAssignmentService.StageSelectorUnbind(draft, row.Key)
            : row.BindingType == "静态数值型"
                ? _engineSelectedItem is { } selectedItemId
                    ? _engineAssignmentService.StageItemBind(draft, row.Key, selectedItemId)
                    : EngineEffectAssignmentStageResult.Failed("请先在拥有宝物表中选中一件宝物，再分配静态效果。")
                : row.BindingType is "原生HP" or "原生MP"
                    ? EngineEffectAssignmentStageResult.Failed("原生能力使用专用适配器，不进入普通宝物特效号分配。")
                    : _engineAssignmentService.StageSelectorBind(draft, row.Key, selector);
        if (!result.Success) MessageBox.Show(this, result.Message, "特效分配", MessageBoxButtons.OK, MessageBoxIcon.Information);
        RefreshEngineAssignmentAfterStage();
        RefreshDirtyState();
        SetStatus(result.Message, !result.Success);
    }

    private void RefreshEngineAssignmentAfterStage()
    {
        if (EngineSubpage == EnginePage.Items && _engineItemBySelector.Checked)
            PopulateAssignmentEntityList();
        else
            BindSelectedEngineAssignment();
    }

    private void StageSelectorAssignmentValue(EngineAssignmentDisplayRow row)
    {
        if (_engineAssignmentDraft is not { } draft ||
            !int.TryParse(row.Number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var itemId) ||
            row.Key != $"item:{itemId}") return;
        _engineSelectedItem = itemId;
        var value = RequestEngineAssignmentValue(row.Name, row.NumericValue);
        if (value is not { } entered) return;
        var result = _engineAssignmentService.StageItemValue(draft, itemId, entered);
        if (!result.Success) MessageBox.Show(this, result.Message, "特效数值", MessageBoxButtons.OK, MessageBoxIcon.Information);
        BindSelectedEngineAssignment();
        RefreshDirtyState();
        SetStatus(result.Message, !result.Success);
    }

    private void StageSelectorItemSelector(EngineAssignmentDisplayRow row)
    {
        if (_engineAssignmentDraft is not { } draft ||
            !int.TryParse(row.Number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var itemId) ||
            row.Key != $"item:{itemId}") return;
        _engineSelectedItem = itemId;
        var item = draft.Catalog.Items.FirstOrDefault(candidate => candidate.Id == itemId);
        if (item == null) return;
        item = _engineAssignmentService.EffectiveItem(draft, item);
        using var picker = new EngineItemSelectorDialog(item.Display, item.Selector,
            id => SelectorName(draft.Catalog, id));
        if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedId == item.Selector) return;
        var parsed = picker.SelectedId;
        var result = _engineAssignmentService.StageItemSelector(draft, itemId, parsed);
        if (!result.Success) MessageBox.Show(this, result.Message, "修改宝物特效号", MessageBoxButtons.OK, MessageBoxIcon.Information);
        RefreshEngineAssignmentAfterStage();
        RefreshDirtyState();
        SetStatus(result.Message, !result.Success);
    }

    private void EditSelectorName()
    {
        if (_engineSelectedSelector is not { } selector || selector is < 0x1A or >= 0xFF)
        {
            MessageBox.Show(this, "当前宝物特效号没有可编辑的物品特效名称槽。", "修改名称", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (HasAnyEngineChanges || _growthDraft?.HasPendingChanges == true)
        {
            MessageBox.Show(this, "请先保存或撤销引擎及质变草稿，再修改宝物特效号名称。", "修改名称", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var current = _engineAssignmentCatalog?.ItemEffectNames.GetValueOrDefault(selector, string.Empty) ?? string.Empty;
        var entered = PromptText($"修改宝物特效号 0x{selector:X2} 的名称", current);
        if (entered == null) return;
        try
        {
            new EffectNamePoolService().WriteItemName(_workspace, selector, entered);
            _growthDraft?.Reload();
            RefreshBusinessResourcePickers();
            _engineAssignmentCatalog = null;
            _engineAssignmentFingerprint = null;
            _engineAssignmentDraft = null;
            ShowEngineScanView(forceRescan: true);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "修改名称失败：" + ex.Message, "修改名称", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void EditSelectorSuffix()
    {
        if (_engineSelectedSelector is not { } selector || selector is < 0x1A or >= 0xFF)
        {
            MessageBox.Show(this, "当前宝物特效号没有可编辑的宝物后缀类型槽。", "修改后缀",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (HasAnyEngineChanges || _growthDraft?.HasPendingChanges == true)
        {
            MessageBox.Show(this, "请先保存或撤销引擎及质变草稿，再修改宝物特效号后缀。", "修改后缀",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var version = _engineAssignmentReport?.EngineVersion ?? _workspace.ActiveProfile.Profile.Version;
        if (!ItemEffectSuffixService.IsWritable(version))
        {
            MessageBox.Show(this, $"当前基底 {version} 没有已验证的宝物后缀类型表。", "修改后缀",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        ItemEffectSuffixService.TryGetTypeCode(_workspace, selector, out var current, version);
        using var dialog = new ItemEffectSuffixDialog(version, current);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var parsed = dialog.SelectedTypeCode;
        if (parsed < 0)
        {
            MessageBox.Show(this, "请选择有效的宝物后缀类型。", "修改后缀",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            var report = _engineAssignmentReport ?? _engineReport;
            if (report == null) return;
            var service = new EngineEffectWriteService();
            var preview = service.BuildPreview(_workspace, report, new EngineEffectWriteRequest
            {
                EffectId = selector,
                NewItemSuffix = (byte)parsed
            });
            if (!preview.CanWrite)
            {
                MessageBox.Show(this, string.Join(Environment.NewLine, preview.Errors.DefaultIfEmpty("没有可写入的修改。")),
                    "修改后缀", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var result = service.Commit(_workspace, preview);
            if (!result.Success)
            {
                MessageBox.Show(this, result.Message, "修改后缀失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            _growthDraft?.Reload();
            _engineAssignmentCatalog = null;
            _engineAssignmentFingerprint = null;
            ShowEngineScanView(forceRescan: true);
            SetStatus(result.Message);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "修改后缀失败：" + ex.Message, "修改后缀", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void StageEngineAssignment(bool isJob, bool isPerson, EngineAssignmentDisplayRow row, bool remove)
    {
        if (_engineAssignmentDraft is not { } draft || !row.Selectable) return;
        if (!remove && !PrepareEnginePoolSelection(isJob, isPerson, row)) return;
        EngineEffectAssignmentStageResult result;
        if (isPerson)
        {
            if (_engineSelectedPerson is not { } personId) return;
            if (remove)
            {
                if (row.Slot is not { } slot) return;
                result = _engineAssignmentService.StagePersonUnbind(draft, row.Key, slot);
            }
            else
            {
                var personEffect = _engineAssignmentService.GetEffects(draft).FirstOrDefault(effect => effect.Key == row.Key);
                if (personEffect == null) return;
                var entered = RequestEngineAssignmentValue(personEffect.Name, null);
                if (entered is not { } personValue) return;
                result = _engineAssignmentService.StagePersonBind(draft, row.Key, personId, personValue);
            }
        }
        else if (!isJob)
        {
            if (_engineSelectedItem is not { } itemId) return;
            result = remove ? _engineAssignmentService.StageItemUnbind(draft, row.Key) : _engineAssignmentService.StageItemBind(draft, row.Key, itemId);
        }
        else
        {
            if (_engineSelectedJob is not { } jobId) return;
            if (remove)
            {
                if (row.Slot is not { } slot) return;
                var effect = _engineAssignmentService.GetEffects(draft).FirstOrDefault(effect => effect.Key == row.Key);
                var binding = effect?.JobSlots.FirstOrDefault(binding => binding.Slot == slot);
                if (binding == null || !ConfirmEngineSlotRemoval(effect!.Name, binding, jobId)) return;
                result = _engineAssignmentService.StageJobUnbind(draft, row.Key, slot);
            }
            else
            {
                var effect = _engineAssignmentService.GetEffects(draft).FirstOrDefault(effect => effect.Key == row.Key);
                if (effect == null) return;
                var replacement = _enginePreparedAssignments.GetValueOrDefault(PreparationKey(true, false, effect));
                var value = effect.SharedJobValue ? effect.JobSlots[0].Value : RequestEngineAssignmentValue(effect.Name, null);
                if (value is not { } enteredValue) return;
                result = _engineAssignmentService.StageJobBind(draft, row.Key, jobId, enteredValue, replacement);
            }
        }
        if (!result.Success) MessageBox.Show(this, result.Message, "特效分配", MessageBoxButtons.OK, MessageBoxIcon.Information);
        BindSelectedEngineAssignment();
        RefreshDirtyState();
        SetStatus(result.Message, !result.Success);
    }

    private void StageEngineAssignmentValue(bool isJob, bool isPerson, EngineAssignmentDisplayRow row)
    {
        if (_engineAssignmentDraft is not { } draft || !row.Selectable || !row.CanEditValue) return;
        var effect = draft.Catalog.Effects.FirstOrDefault(effect => effect.Key == row.Key);
        if ((isJob || isPerson) && effect?.SharedJobValue == true && !ConfirmEngineAssignment("修改本行共用N",
                "此值由本行人物/兵种共用。人物ID：" + string.Join("、", effect.SharedPersonIds) + "。继续修改？")) return;
        var value = RequestEngineAssignmentValue(row.Name, row.NumericValue);
        if (value is not { } enteredValue) return;
        var result = isPerson && row.Slot is { } personSlot ? _engineAssignmentService.StagePersonValue(draft, row.Key, personSlot, enteredValue)
            : isJob && row.Slot is { } slot ? _engineAssignmentService.StageJobValue(draft, row.Key, slot, enteredValue)
            : !isJob && !isPerson && _engineSelectedItem is { } item ? _engineAssignmentService.StageItemValue(draft, item, enteredValue)
            : EngineEffectAssignmentStageResult.Failed("没有可修改的数值来源。");
        if (!result.Success) MessageBox.Show(this, result.Message, "特效数值", MessageBoxButtons.OK, MessageBoxIcon.Information);
        BindSelectedEngineAssignment();
        RefreshDirtyState();
        SetStatus(result.Message, !result.Success);
    }

    private void DiscardEngineAssignmentChanges() { _engineAssignmentDraft?.Clear(); _enginePreparedAssignments.Clear(); }

    private bool TryCommitAllEngineChanges()
    {
        try
        {
            var result = CommitPendingEdits();
            SetStatus(string.Join(Environment.NewLine, result.Messages), !result.Saved);
            if (!result.Saved) MessageBox.Show(this, string.Join(Environment.NewLine, result.Messages), "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            RefreshDirtyState();
            return result.Saved;
        }
        catch (Exception ex) { SetStatus(ex.Message, true); return false; }
    }

    private static IReadOnlyList<EngineEffectWriteChange> UnifiedEngineChanges(IReadOnlyList<WorkspaceBinaryCandidate> candidates)
    {
        var changes = new List<EngineEffectWriteChange>();
        foreach (var candidate in candidates)
        {
            for (var offset = 0; offset < candidate.AfterBytes.Length;)
            {
                if (offset < candidate.BeforeBytes.Length && candidate.BeforeBytes[offset] == candidate.AfterBytes[offset]) { offset++; continue; }
                var start = offset++;
                while (offset < candidate.AfterBytes.Length && (offset >= candidate.BeforeBytes.Length || candidate.BeforeBytes[offset] != candidate.AfterBytes[offset])) offset++;
                changes.Add(new EngineEffectWriteChange { EffectId = -1, FilePath = candidate.FilePath, FileOffset = start, DisplayName = candidate.Module,
                    BeforeBytes = candidate.BeforeBytes.Skip(start).Take(offset - start).ToArray(), AfterBytes = candidate.AfterBytes[start..offset] });
            }
        }
        return changes;
    }

    internal TabControl EngineSubTabsForSmokeTest => _engineSubTabs;
    internal EngineAssignmentPanel EngineItemsForSmokeTest => _engineItemAssignments;
    internal EngineSelectorPanel EngineSelectorForSmokeTest => _engineSelectorAssignments;
    internal CheckBox EngineItemBySelectorForSmokeTest => _engineItemBySelector;
    internal EngineAssignmentPanel EngineJobsForSmokeTest => _engineJobAssignments;
    internal EngineAssignmentPanel EnginePersonForSmokeTest => _enginePersonAssignments;
    internal EngineEffectAssignmentDraft? EngineAssignmentDraftForSmokeTest => _engineAssignmentDraft;
    internal void SelectEngineAssignmentForSmokeTest(int id) => SelectEngineAssignmentEntity(id);
    internal void SelectEngineSelectorForSmokeTest(int selector) => SelectEngineAssignmentSelector(selector);
    private sealed record EngineAssignmentEntityChoice(int Id, string Name) { public override string ToString() => $"{Id}：{Name}"; }
}
