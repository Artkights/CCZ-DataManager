using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using DataManager.App;
using DataManager.Core.Models;
using DataManager.Core.Scanner;

namespace DataManager.Tests;

internal static class EngineAssignmentUiTests
{
    public static void Run(string sourceRoot, string outputDirectory)
    {
        var copy = TestSupport.CreateCoreCopy(sourceRoot, restoreKnown65Snapshot: false);
        try
        {
            Directory.CreateDirectory(outputDirectory);
            RunSelectionContractChecks();
            RunValueModeChecks();
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            using var form = new MainForm(openDefaultProject: false) { StartPosition = FormStartPosition.Manual, Location = new Point(-30000, -30000), ShowInTaskbar = false };
            form.Show();
            form.LoadProjectForSmokeTest(copy);
            form.SelectModuleForSmokeTest("__engine");
            var scanDeadline = DateTime.UtcNow.AddSeconds(60);
            do { Pump(); } while (form.EngineScanPendingForSmokeTest && DateTime.UtcNow < scanDeadline);
            Pump();
            TestSupport.Assert(!form.EngineScanPendingForSmokeTest, "后台引擎扫描没有及时完成。");
            var subpages = form.EngineSubTabsForSmokeTest;
            TestSupport.Assert(subpages.TabPages.Count == 6, "引擎扫描必须包含质变设定在内的六个子页。");
            TestSupport.Assert(subpages.TabPages.Cast<TabPage>()
                    .All(page => page.Text != "战斗公式"), "引擎扫描仍包含战斗公式子页。");
            TestSupport.Assert(subpages.Visible, "引擎扫描子页导航不可见。");
            var effectSelection = form.EntityListForSmokeTest.SelectedItem?.ToString();
            var detail = form.EngineDetailForSmokeTest;
            var choiceCatalog = form.EngineAssignmentDraftForSmokeTest!.Catalog;
            var itemChoices = detail.ItemIdComboForSmokeTest.Items.Cast<EngineEffectChoiceItem>()
                .Where(choice => !choice.Fallback).ToArray();
            var jobChoices = detail.PersonalIdComboForSmokeTest.Items.Cast<EngineEffectChoiceItem>()
                .Where(choice => !choice.Fallback).ToArray();
            var expectedItemIds = choiceCatalog.KnownItemSelectors
                .Concat(choiceCatalog.Effects.SelectMany(effect => effect.ItemSelectors))
                .Concat(choiceCatalog.ItemEffectSlotIds)
                .Where(id => id is >= 0 and < 255).Distinct().Order().ToArray();
            var expectedJobIds = choiceCatalog.Effects
                .Where(effect => effect.PersonalEffectId is >= 0 and < 255)
                .Select(effect => effect.PersonalEffectId!.Value).Distinct().Order().ToArray();
            TestSupport.Assert(itemChoices.Select(choice => choice.Id).SequenceEqual(expectedItemIds),
                "宝物特效号下拉数量与基底数据不一致。");
            TestSupport.Assert(jobChoices.Select(choice => choice.Id).SequenceEqual(expectedJobIds),
                "兵种特效号下拉数量与基底数据不一致。");
            TestSupport.Assert(itemChoices.All(choice => choice.ToString().StartsWith(choice.Id + "：", StringComparison.Ordinal)) &&
                jobChoices.All(choice => choice.ToString().StartsWith(choice.Id + "：", StringComparison.Ordinal)),
                "特效号下拉没有使用“立即数：名称”格式。");
            TestSupport.Assert(itemChoices.Any(choice => choice.Name != "未分配"),
                "宝物特效号下拉没有显示宝物名称。");
            TestSupport.Assert(jobChoices.Any(choice => choice.Name != "未分配"),
                "兵种特效号下拉没有显示兵种名称。");
            TestSupport.Assert(detail.CallFieldLabelsForSmokeTest.Contains("兵种特效号", StringComparison.Ordinal) &&
                !detail.CallFieldLabelsForSmokeTest.Contains("个人/兵种", StringComparison.Ordinal),
                "调用点栏位没有改成“兵种特效号”。");
            TestSupport.Assert(detail.CallsGridForSmokeTest.Columns[7].HeaderText == "兵种特效号",
                "调用点表头没有改成“兵种特效号”。");
            Console.WriteLine($"ENGINE_EFFECT_CHOICES_OK {Path.GetFileName(sourceRoot)} items={itemChoices.Length} jobs={jobChoices.Length}");
            Console.WriteLine("ENGINE_EFFECT_CHOICES_SAMPLE item=" +
                itemChoices.FirstOrDefault(choice => choice.Name != "未分配") +
                " job=" + jobChoices.FirstOrDefault(choice => choice.Name != "未分配"));
            subpages.SelectedIndex = 1;
            Pump();
            var selectorPanel = form.EngineSelectorForSmokeTest;
            TestSupport.Assert(selectorPanel.Visible && !form.EngineItemsForSmokeTest.Visible && !form.EngineDetailForSmokeTest.Visible,
                "宝物子页默认没有显示 selector 只读视图。");
            TestSupport.Assert(form.EntityListForSmokeTest.Items.Count > 0, "selector 视图左列为空。");
            TestSupport.Assert(form.EntityListForSmokeTest.Items[0]?.ToString()?.StartsWith("0x", StringComparison.Ordinal) == true,
                "selector 视图左列没有以 0x 开头。");
            TestSupport.Assert(selectorPanel.OwnersGridForSmokeTest.Columns.Cast<DataGridViewColumn>()
                    .Select(column => column.HeaderText).SequenceEqual(new[] { "宝物ID", "宝物名", "类型", "特效值" }),
                "拥有宝物子表没有保持四列约定。");
            TestSupport.Assert(selectorPanel.AssignedGridForSmokeTest.Columns.Cast<DataGridViewColumn>()
                    .Select(column => column.HeaderText).SequenceEqual(new[] { "特效行号", "特效名", "绑定类型", "宝物特效号", "特效值", "特效说明" }),
                "已绑定效果表没有 selector 列。");
            TestSupport.Assert(selectorPanel.SharedForSmokeTest.Contains("宝物特效号", StringComparison.Ordinal),
                "selector 视图没有显示宝物特效号摘要。");
            TestSupport.Assert(selectorPanel.OwnersGridForSmokeTest.Rows.Count > 0 || selectorPanel.AssignedGridForSmokeTest.Rows.Count > 0,
                "selector 视图的 owner/效果表为空。");
            selectorPanel.Views.SelectedIndex = 1;
            Pump();
            TestSupport.Assert(selectorPanel.OwnersGridForSmokeTest.Height >= 50, "selector 视图拥有宝物表被压缩。");
            selectorPanel.Views.SelectedIndex = 0;
            Pump();
            TestSupport.Assert(selectorPanel.AssignedGridForSmokeTest.Height >= 65, "selector 视图已绑定效果表被压缩。");
            TestSupport.Assert(selectorPanel.PoolGridForSmokeTest.Height >= 65, "selector 视图可分配效果表被压缩。");
            var poolSearch = selectorPanel.PoolSearchForSmokeTest;
            var staticSample = choiceCatalog.Effects.FirstOrDefault(effect => effect.Kind == EngineEffectAssignmentKind.StaticStat && effect.CanBindItem);
            if (staticSample != null)
            {
                poolSearch.Text = staticSample.Name;
                Pump();
                TestSupport.Assert(selectorPanel.PoolGridForSmokeTest.Rows.Cast<DataGridViewRow>()
                    .Any(row => row.Tag is EngineAssignmentDisplayRow { Name: var rowName } && rowName == staticSample.Name),
                    "特效搜索没有检索到静态数值型效果。");
            }
            if (choiceCatalog.ItemEffectNames.Values.Contains("利兵", StringComparer.Ordinal))
            {
                poolSearch.Text = "利兵";
                Pump();
                TestSupport.Assert(form.EntityListForSmokeTest.Items.Cast<object>()
                    .Any(item => item.ToString()!.Contains("利兵", StringComparison.Ordinal)),
                    "物品名称池中的“利兵”没有出现在 selector 左栏。");
            }
            var sharedName = choiceCatalog.ItemEffectNames.FirstOrDefault(pair => pair.Value == "缮甲利兵");
            if (sharedName.Value != null)
            {
                var sharedKeys = choiceCatalog.Effects.Where(effect => effect.SharedSelector == sharedName.Key)
                    .Select(effect => effect.Key).ToArray();
                TestSupport.Assert(sharedKeys.Contains("effect:165") && sharedKeys.Contains("effect:166"),
                    "0x80 缮甲利兵没有映射锋刃和缮甲两个共享效果。");
            }
            var aliasEffect = choiceCatalog.Effects.FirstOrDefault(effect => effect.Aliases.Count > 0);
            if (aliasEffect != null)
            {
                TestSupport.Assert(choiceCatalog.ItemEffectAliases.Values.Contains(aliasEffect.Key),
                    "利兵别名没有建立 selector→效果映射。");
                poolSearch.Text = aliasEffect.Aliases[0];
                Pump();
                TestSupport.Assert(selectorPanel.PoolGridForSmokeTest.Rows.Cast<DataGridViewRow>()
                    .Any(row => row.Tag is EngineAssignmentDisplayRow { Name: var rowName } &&
                        rowName.Contains(aliasEffect.Name, StringComparison.Ordinal) &&
                        rowName.Contains(aliasEffect.Aliases[0], StringComparison.Ordinal)),
                    "利兵别名搜索没有命中锋刃效果。");
            }
            if (choiceCatalog.Effects.Any(effect => effect.Name == "雷噬"))
            {
                poolSearch.Text = "雷噬";
                Pump();
                TestSupport.Assert(selectorPanel.PoolGridForSmokeTest.Rows.Cast<DataGridViewRow>()
                    .Any(row => row.Tag is EngineAssignmentDisplayRow { Name: "雷噬" }),
                    "特效搜索没有检索到“雷噬”。");
            }
            poolSearch.Clear();
            Pump();
            var selectorDraft = form.EngineAssignmentDraftForSmokeTest!;
            var selectorService = new EngineEffectAssignmentService();
            var selectorTarget = selectorDraft.Catalog.Selectors.First(selector => selector.Selector is > 0 and < 255 && selector.HasActiveItems).Selector;
            var selectorEffect = selectorDraft.Catalog.Effects.First(effect => effect.Kind == EngineEffectAssignmentKind.SharedLookup &&
                effect.CanBindItem && effect.ItemPoolVisible && !effect.ItemSelectors.Contains(selectorTarget));
            var selectorBind = selectorService.StageSelectorBind(selectorDraft, selectorEffect.Key, selectorTarget);
            TestSupport.Assert(selectorBind.Success && selectorDraft.ItemTargets.ContainsKey(selectorEffect.Key),
                "selector 视图分配没有建立草稿。");
            selectorDraft.Clear();
            var emptySelector = selectorDraft.Catalog.Selectors.First(selector => !selector.HasActiveItems &&
                selector.Selector is >= 0x1A and < 0xFF);
            var emptyEffect = selectorDraft.Catalog.Effects.First(effect => effect.Kind == EngineEffectAssignmentKind.SharedLookup &&
                effect.CanBindItem && effect.ItemPoolVisible && !effect.ItemSelectors.Contains(emptySelector.Selector));
            var emptyBind = selectorService.StageSelectorBind(selectorDraft, emptyEffect.Key, emptySelector.Selector);
            TestSupport.Assert(emptyBind.Success &&
                selectorService.GetSelectorAssignments(selectorDraft, emptySelector.Selector).Any(effect => effect.Key == emptyEffect.Key),
                "空 selector 没有建立调用点型效果预分配。");
            selectorDraft.Clear();
            var staticEffect = selectorDraft.Catalog.Effects.First(effect => effect.Kind == EngineEffectAssignmentKind.StaticStat &&
                effect.CanBindItem && effect.PersonalEffectId is not null);
            var staticTarget = selectorDraft.Catalog.Selectors.First(selector => selector.HasActiveItems &&
                selector.Selector is > 0 and < 255 && selector.Selector != staticEffect.PersonalEffectId).Selector;
            var staticBind = selectorService.StageSelectorStaticBind(selectorDraft, staticEffect.Key, staticTarget);
            TestSupport.Assert(staticBind.Success && selectorDraft.ItemSelectorTargets.Count > 0,
                "静态数值型效果没有建立 selector 草稿。");
            var staticItem = selectorDraft.Catalog.Items.First(item => item.NeedsSpecialType && item.SelectorFileOffset >= 0);
            var staticItemBind = selectorService.StageItemBind(selectorDraft, staticEffect.Key, staticItem.Id);
            TestSupport.Assert(staticItemBind.Success && selectorDraft.SpecialItemIds.Contains(staticItem.Id) &&
                selectorDraft.ItemSelectorTargets.ContainsKey(staticItem.Id),
                "静态数值型效果分配到普通装备时没有自动转换为特殊类型。");
            selectorDraft.Clear();
            var ownerItem = selectorDraft.Catalog.Items.First(item => item.SelectorFileOffset >= 0 && !item.NeedsSpecialType);
            var ownerSelector = ownerItem.Selector == 254 ? 253 : ownerItem.Selector + 1;
            var ownerSelectorResult = selectorService.StageItemSelector(selectorDraft, ownerItem.Id, ownerSelector);
            TestSupport.Assert(ownerSelectorResult.Success && selectorDraft.ItemSelectorTargets.ContainsKey(ownerItem.Id),
                "拥有宝物表修改 selector 没有建立草稿。");
            selectorDraft.Clear();
            using (var selectorBitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(selectorBitmap, new Rectangle(Point.Empty, selectorBitmap.Size));
                selectorBitmap.Save(Path.Combine(outputDirectory, "宝物-selector视图.png"), ImageFormat.Png);
            }
            form.EngineItemBySelectorForSmokeTest.Checked = false;
            Pump();
            var items = form.EngineItemsForSmokeTest;
            TestSupport.Assert(items.Visible && !selectorPanel.Visible, "取消“按宝物特效号”后没有回到按宝物视图。");
            TestSupport.Assert(items.Visible && !form.EngineDetailForSmokeTest.Visible, "宝物子页可见性不正确。");
            TestSupport.Assert(form.EntityListForSmokeTest.Items.Count > 100, "宝物页左列没有同步。");
            TestSupport.Assert(items.SharedForSmokeTest.Contains("当前宝物特效号：", StringComparison.Ordinal), "宝物页没有显示共享匹配号。");
            if (Path.GetFileName(sourceRoot).Contains("国庆", StringComparison.Ordinal))
                TestSupport.Assert(!items.SharedForSmokeTest.Contains("165：", StringComparison.Ordinal), "共享装备号错误地纳入独立namespace中的消耗品165。");
            AssertColumns(items);
            var itemSelection = form.EntityListForSmokeTest.SelectedItem?.ToString();
            items.FilterForSmokeTest.Text = "HP";
            var filteredRows = items.PoolGridForSmokeTest.Rows.Count;
            var draft = form.EngineAssignmentDraftForSmokeTest!;
            var service = new EngineEffectAssignmentService();
            var effect = draft.Catalog.Effects.FirstOrDefault(effect => effect.CanBindItem && effect.ItemSelectors.Count == 1 && effect.ItemSelectors[0] != 255);
            if (effect != null)
            {
                var result = service.StageItemUnbind(draft, effect.Key);
                TestSupport.Assert(result.Success && draft.HasPendingChanges, "UI分配草稿没有建立。");
            }
            subpages.SelectedIndex = 2;
            Pump();
            var jobs = form.EngineJobsForSmokeTest;
            TestSupport.Assert(jobs.Visible && !items.Visible, "兵种子页可见性不正确。");
            TestSupport.Assert(form.EntityListForSmokeTest.Items.Count == draft.Catalog.Jobs.Count, "兵种页左列没有同步。");
            AssertColumns(jobs);
            TestSupport.Assert(jobs.PoolGridForSmokeTest.Rows.Count > 0, "兵种特效池为空。");
            foreach (DataGridViewRow row in jobs.PoolGridForSmokeTest.Rows)
            {
                var data = (EngineAssignmentDisplayRow)row.Tag!;
                TestSupport.Assert(!data.Full || data.Name.EndsWith("*0", StringComparison.Ordinal), "兵种满槽标识不正确。");
                if (data.Full && data.Selectable) TestSupport.Assert(row.Cells[1].Style.ForeColor == Color.Firebrick, "*0条目没有红色提示。");
                if (!data.Selectable) TestSupport.Assert(row.DefaultCellStyle.ForeColor == Color.Gray, "未验证条目没有灰色提示。");
                if (!data.Selectable) TestSupport.Assert(!string.IsNullOrWhiteSpace(data.ReadOnlyReason), "兵种灰行没有真实只读原因。");
                var binding = draft.Catalog.Effects.Single(effect => effect.Key == data.Key);
                if (binding.SharedJobValue && binding.JobSlots.Count > 0)
                    TestSupport.Assert(data.Value == "共用N=" + binding.JobSlots[0].Value, "共享N兵种池没有显示本行实际N。");
            }
            subpages.SelectedIndex = 3;
            Pump();
            var persons = form.EnginePersonForSmokeTest;
            TestSupport.Assert(persons.Visible && !jobs.Visible && !items.Visible, "个人子页可见性不正确。");
            TestSupport.Assert(form.EntityListForSmokeTest.Items.Count == draft.Catalog.Persons.Count, "个人页左列没有同步。");
            AssertColumns(persons);
            TestSupport.Assert(persons.PoolGridForSmokeTest.Rows.Count > 0, "个人特效池为空。");
            foreach (DataGridViewRow row in persons.PoolGridForSmokeTest.Rows)
            {
                var data = (EngineAssignmentDisplayRow)row.Tag!;
                TestSupport.Assert(!data.Full || data.Name.EndsWith("*0", StringComparison.Ordinal), "个人满槽标识不正确。");
                if (data.Full && data.Selectable) TestSupport.Assert(row.Cells[1].Style.ForeColor == Color.Firebrick, "*0条目没有红色提示。");
                if (!data.Selectable) TestSupport.Assert(!string.IsNullOrWhiteSpace(data.ReadOnlyReason), "个人灰行没有真实只读原因。");
            }
            subpages.SelectedIndex = 1;
            Pump();
            TestSupport.Assert(form.EntityListForSmokeTest.SelectedItem?.ToString() == itemSelection, "切回宝物页丢失左列选择。");
            TestSupport.Assert(items.FilterForSmokeTest.Text == "HP" && items.PoolGridForSmokeTest.Rows.Count > 0, "切换子页丢失筛选状态。");
            TestSupport.Assert(effect == null || draft.HasPendingChanges, "切换子页丢失草稿。");
            items.FilterForSmokeTest.Clear();
            foreach (var size in new[] { new Size(1280, 720), new Size(1920, 1080) })
            {
                form.Size = size;
                if (form.Size != size) SetWindowPos(form.Handle, IntPtr.Zero, -30000, -30000, size.Width, size.Height, 0x0010 | 0x0004 | 0x0400);
                foreach (var page in new[] { 1, 2 })
                {
                    subpages.SelectedIndex = page;
                    form.PerformLayout();
                    Pump(10);
                    var panel = page == 1 ? items : jobs;
                    TestSupport.Assert(subpages.Bounds.Bottom <= panel.Bounds.Top || !subpages.Bounds.IntersectsWith(panel.Bounds), "三子页导航被Fill面板覆盖。");
                    TestSupport.Assert(panel.AssignedGridForSmokeTest.Height >= 65, $"{size} 已分配表被压缩。");
                    TestSupport.Assert(panel.PoolGridForSmokeTest.Height >= 65, $"{size} 特效池被压缩。");
                    TestSupport.Assert(panel.DetailsForSmokeTest.Height >= panel.Font.Height * 2, $"{size} 来源详情被压缩。");
                    TestSupport.Assert(panel.PoolGridForSmokeTest.Columns.Cast<DataGridViewColumn>().Sum(column => column.Width) <= panel.PoolGridForSmokeTest.ClientSize.Width + 2, $"{size} 四列出现水平溢出。");
                    using var bitmap = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                    bitmap.Save(Path.Combine(outputDirectory, $"{(page == 1 ? "宝物" : "兵种")}-特效分配-{size.Width}x{size.Height}.png"), ImageFormat.Png);
                    Console.WriteLine($"ASSIGNMENT_UI {page}/{size.Width}x{size.Height}: assigned={panel.AssignedGridForSmokeTest.Size} pool={panel.PoolGridForSmokeTest.Size} detail={panel.DetailsForSmokeTest.Size}");
                }
            }
            subpages.SelectedIndex = 2;
            var grayPoolRows = jobs.PoolGridForSmokeTest.Rows.Cast<DataGridViewRow>()
                .Where(row => row.Tag is EngineAssignmentDisplayRow { Selectable: false }).ToArray();
            if (draft.Catalog.Effects.Any(effect => effect.JobPoolVisible && !effect.CanBindJob))
                TestSupport.Assert(grayPoolRows.Length > 0, "真实兵种池未保留原生能力的灰色只读条目。");
            jobs.PoolGridForSmokeTest.FirstDisplayedScrollingRowIndex = Math.Max(0,
                jobs.PoolGridForSmokeTest.RowCount - jobs.PoolGridForSmokeTest.DisplayedRowCount(false));
            Pump(10);
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                bitmap.Save(Path.Combine(outputDirectory, "兵种-灰色能力池-1920x1080.png"), ImageFormat.Png);
            }
            draft.Clear();
            VerifyLiveSelectionFlow(form);
            draft.Clear();
            subpages.SelectedIndex = 0;
            Pump();
            TestSupport.Assert(form.EntityListForSmokeTest.SelectedItem?.ToString() == effectSelection, "切回管理页丢失特效选择。");
            form.Close();
            File.WriteAllText(Path.Combine(outputDirectory, "UI验收结果.txt"),
                "ENGINE_ASSIGNMENT_UI_TESTS_OK\r\n1280x720 / 1920x1080\r\n四列、选择与筛选保持、鼠标/键盘选择预处理、取消无草稿、未知条目清选择、开关/数值/混合模式、独立槽新值必填、单槽复用全行N、继承来源卸下影响范围。\r\n");
            Console.WriteLine("ENGINE_ASSIGNMENT_UI_TESTS_OK");
        }
        finally { Directory.Delete(copy, true); }
    }

    private static void RunSelectionContractChecks()
    {
        using var host = new Form { Location = new Point(-30000, -30000), ShowInTaskbar = false };
        using var panel = new EngineAssignmentPanel(true);
        host.Controls.Add(panel); host.Show();
        var full = new EngineAssignmentDisplayRow("full", "effect:1", "1", "满槽效果 *0", "双击后填写", "说明", "来源和影响", true, true);
        var available = full with { SelectionKey = "free", Key = "effect:2", Name = "空槽效果 *2", Full = false };
        const string rawReason = "未找到：尚未识别完整的装备绑定点。";
        var unknown = full with { SelectionKey = "unknown", Key = "effect:3", Selectable = false, ReadOnlyReason = rawReason };
        var preparationCalls = 0; var staged = 0; var allow = false;
        panel.PreparePoolSelection = _ => { preparationCalls++; return allow; };
        panel.BindRequested += (_, _) => staged++;
        panel.BindEntity("测试兵种", "来源", [], [full, available, unknown], false);
        Pump();
        TestSupport.Assert(preparationCalls == 0, "初始填表不应弹出替换槽提示。");
        SelectRow(panel.PoolGridForSmokeTest, 0); Pump();
        TestSupport.Assert(preparationCalls == 1 && staged == 0, "选中满槽条目必须准备而不stage。");
        TestSupport.Assert(panel.PoolGridForSmokeTest.SelectedRows.Count == 0 && panel.PreparedPoolKeyForSmokeTest == null, "取消满槽选择后仍有有效选择。");
        allow = true;
        SelectRow(panel.PoolGridForSmokeTest, 0); Pump();
        TestSupport.Assert(preparationCalls == 2 && staged == 0 && panel.PreparedPoolKeyForSmokeTest == "full", "满槽确认不应产生草稿。");
        // CurrentCell transitions are the same path used by keyboard arrows.
        SelectRow(panel.PoolGridForSmokeTest, 1); Pump();
        TestSupport.Assert(preparationCalls == 3 && staged == 0, "键盘切换选择没有进入准备流程。");
        panel.BindSelectedForSmokeTest();
        TestSupport.Assert(staged == 1 && preparationCalls == 3, "双击应复用确认后只stage一次。");
        SelectRow(panel.PoolGridForSmokeTest, 2); Pump();
        TestSupport.Assert(panel.PoolGridForSmokeTest.SelectedRows.Count == 0 && panel.PreparedPoolKeyForSmokeTest == null, "未找到条目没有清有效选择。");
        TestSupport.Assert(panel.DetailsForSmokeTest.Text.StartsWith(rawReason, StringComparison.Ordinal), "未找到提示没有保留原文。");
        using var blank = new EngineAssignmentValueDialog("新槽", null);
        TestSupport.Assert(blank.ValueForSmokeTest.Text.Length == 0 && !blank.CanAcceptForSmokeTest, "新槽不应默认N=1或允许空白提交。");
        blank.ValueForSmokeTest.Text = "256";
        TestSupport.Assert(!blank.CanAcceptForSmokeTest, "超出单字节值仍可提交。");
        blank.ValueForSmokeTest.Text = "0";
        TestSupport.Assert(blank.CanAcceptForSmokeTest, "显式输入0应可提交。");
        panel.BindEntity("开关模式", "来源", [full with { CanEditValue = false, Value = "开关／不读取装备数值" }], [], false);
        TestSupport.Assert(!panel.ValueButtonForSmokeTest.Enabled, "开关模式条目仍允许修改共享N。");
        host.Close();
    }

    private static void RunValueModeChecks()
    {
        var item = new EngineEffectItemEntity(16, "测试宝物", 37, "武器", 50, "Data.e5 +0x16", [16]) { ValueFileOffset = 100 };
        var point = new EngineEffectCallSite { ValueMode = 1 };
        var effect = new EngineEffectAssignmentEffect { BindingPoints = [point] };
        var info = MainForm.DescribeItemValue(effect, item);
        TestSupport.Assert(info.Display == "开关／不读取装备数值" && !info.Editable, "模式1错误地显示或允许修改共享N。");
        info = MainForm.DescribeItemValue(effect with { BindingPoints = [new EngineEffectCallSite { ValueMode = 0 }] }, item);
        TestSupport.Assert(info.Display == "N=50" && info.Editable && info.Explanation.Contains(item.ValueSource, StringComparison.Ordinal), "模式0缺少数值或来源。");
        info = MainForm.DescribeItemValue(effect with { BindingPoints = [point, new EngineEffectCallSite { ValueMode = 0 }] }, item);
        TestSupport.Assert(info.Display.Contains("混合", StringComparison.Ordinal) && info.Explanation.Contains("仅模式0", StringComparison.Ordinal), "混合值模式没有说明读取差异。");
    }

    private static void VerifyLiveSelectionFlow(MainForm form)
    {
        var tabs = form.EngineSubTabsForSmokeTest;
        var draft = form.EngineAssignmentDraftForSmokeTest!;
        tabs.SelectedIndex = 2; tabs.SelectedIndex = 1; Pump();
        var panel = form.EngineItemsForSmokeTest;
        panel.FilterForSmokeTest.Clear();
        var occupied = panel.PoolGridForSmokeTest.Rows.Cast<DataGridViewRow>().FirstOrDefault(row => row.Tag is EngineAssignmentDisplayRow { Full: true, Selectable: true });
        if (occupied != null)
        {
            var messages = new List<string>();
            form.AssignmentConfirmationForSmokeTest = (_, text) => { messages.Add(text); return false; };
            SelectRow(panel.PoolGridForSmokeTest, occupied.Index); Pump();
            TestSupport.Assert(messages.Count == 1 && messages[0].Contains("该特效已分配给：", StringComparison.Ordinal), "选中占用条目没有立即提示全部owner。");
            TestSupport.Assert(!draft.HasPendingChanges && panel.PoolGridForSmokeTest.SelectedRows.Count == 0, "取消转移后产生了草稿或残留选择。");
            form.AssignmentConfirmationForSmokeTest = (_, text) => { messages.Add(text); return true; };
            SelectRow(panel.PoolGridForSmokeTest, occupied.Index); Pump();
            TestSupport.Assert(!draft.HasPendingChanges, "转移确认阶段不应stage。");
            panel.BindSelectedForSmokeTest(); Pump();
            TestSupport.Assert(draft.HasPendingChanges, "双击没有stage已准备的转移。");
            draft.Clear();
        }
        tabs.SelectedIndex = 2; Pump();
        var jobs = form.EngineJobsForSmokeTest;
        var full = jobs.PoolGridForSmokeTest.Rows.Cast<DataGridViewRow>().FirstOrDefault(row => row.Tag is EngineAssignmentDisplayRow { Full: true, Selectable: true });
        if (full != null)
        {
            var selectedEffect = draft.Catalog.Effects.Single(effect => effect.Key == ((EngineAssignmentDisplayRow)full.Tag!).Key);
            var choices = 0;
            form.AssignmentSlotChoiceForSmokeTest = (_, _) => { choices++; return null; };
            SelectRow(jobs.PoolGridForSmokeTest, full.Index); Pump();
            TestSupport.Assert(choices == 1 && !draft.HasPendingChanges && jobs.PoolGridForSmokeTest.SelectedRows.Count == 0, "选中*0后取消没有保持干净状态。");
            form.AssignmentSlotChoiceForSmokeTest = (_, _) => { choices++; return selectedEffect.JobSlots.Count - 1; };
            SelectRow(jobs.PoolGridForSmokeTest, full.Index); Pump();
            TestSupport.Assert(choices == 2 && !draft.HasPendingChanges, "选择替换槽时提前stage。");
            var sawBlank = false;
            var valueRequests = 0;
            form.AssignmentValueForSmokeTest = (_, current) => { valueRequests++; sawBlank = current == null; return 19; };
            jobs.BindSelectedForSmokeTest(); Pump();
            TestSupport.Assert(draft.HasPendingChanges, "双击未暂存真实兵种槽。");
            if (selectedEffect.SharedJobValue)
                TestSupport.Assert(valueRequests == 0 && draft.JobTargets[selectedEffect.Key][0].Value == selectedEffect.JobSlots[0].Value,
                    "单兵种槽绑定未复用全行N，或不必要地要求输入新N。");
            else TestSupport.Assert(sawBlank && valueRequests == 1, "独立槽新值没有要求空白填写。");
            draft.Clear();
        }
        var inheritedEffect = draft.Catalog.Effects.FirstOrDefault(effect => effect.CanBindJob && effect.JobSlots.Any(slot => !slot.IsFree && slot.AffectedJobIds.Any(id => id != slot.JobId)));
        if (inheritedEffect != null)
        {
            var inheritedSlot = inheritedEffect.JobSlots.First(slot => !slot.IsFree && slot.AffectedJobIds.Any(id => id != slot.JobId));
            var inheritedId = inheritedSlot.AffectedJobIds.First(id => id != inheritedSlot.JobId);
            form.SelectEngineAssignmentForSmokeTest(inheritedId); Pump();
            var selected = jobs.AssignedGridForSmokeTest.Rows.Cast<DataGridViewRow>().First(row => row.Tag is EngineAssignmentDisplayRow data && data.Key == inheritedEffect.Key && data.Slot == inheritedSlot.Slot);
            SelectRow(jobs.AssignedGridForSmokeTest, selected.Index);
            string? removalText = null;
            form.AssignmentConfirmationForSmokeTest = (_, text) => { removalText = text; return false; };
            jobs.UnbindSelectedForSmokeTest();
            TestSupport.Assert(removalText?.Contains("通过继承", StringComparison.Ordinal) == true && removalText.Contains("当前受影响兵种", StringComparison.Ordinal) && !draft.HasPendingChanges, "卸下继承槽前没有展示范围或取消后仍产生草稿。");
        }
    }

    private static void SelectRow(DataGridView grid, int index)
    {
        grid.ClearSelection(); grid.CurrentCell = grid.Rows[index].Cells[0]; grid.Rows[index].Selected = true;
    }
    private static void AssertColumns(EngineAssignmentPanel panel)
    {
        foreach (var grid in new[] { panel.AssignedGridForSmokeTest, panel.PoolGridForSmokeTest })
            TestSupport.Assert(grid.Columns.Cast<DataGridViewColumn>().Select(column => column.HeaderText).SequenceEqual(new[] { "特效行号", "特效名", "特效值", "特效说明" }), "分配页没有保持四列约定。");
    }
    private static void Pump(int rounds = 6) { for (var i = 0; i < rounds; i++) { TestSupport.PumpUi(); Thread.Sleep(8); } }
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
