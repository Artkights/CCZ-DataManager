using DataManager.App;
using DataManager.Core.Scanner;
using DataManager.Core.Domain;
using DataManager.Core.Editing;
using System.Drawing.Imaging;
namespace DataManager.Tests;

internal static class EngineLayoutTests
{
    public static void Run(string source, string output)
    {
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        Directory.CreateDirectory(output);
        var root = TestSupport.CreateCoreCopy(source, false);
        try
        {
            Control.CheckForIllegalCrossThreadCalls = true;
            using var form = new MainForm(false) { StartPosition = FormStartPosition.Manual, Location = new Point(-30000, -30000), ShowInTaskbar = false };
            form.Show();
            form.LoadProjectForSmokeTest(root);
            form.SelectModuleForSmokeTest("__engine");
            var deadline = DateTime.UtcNow.AddSeconds(75);
            void Pump(int ms)
            {
                var end = DateTime.UtcNow.AddMilliseconds(ms);
                do { Application.DoEvents(); Thread.Sleep(10); } while (DateTime.UtcNow < end);
            }
            while (form.EngineCatalogForLifecycleTest == null && DateTime.UtcNow < deadline) Pump(50);
            TestSupport.Assert(form.EngineCatalogForLifecycleTest != null, form.StatusForSmokeTest);
            foreach (var width in new[] { 1280, 1100, 1920 })
            {
                form.Size = new(width, width == 1280 ? 720 : width == 1100 ? 650 : 1080);
                foreach (var index in new[] { 0,1,2,3,4,5 })
                {
                    form.EngineSubTabsForSmokeTest.SelectedIndex = index;
                    Pump(350);
                    TestSupport.Assert(form.EngineSubTabsForSmokeTest.SelectedIndex == index, "子页切换失败");
                    if (index is 2 or 3)
                    {
                        var page = index == 2 ? form.EngineJobsForSmokeTest : form.EnginePersonForSmokeTest;
                        foreach (var grid in new[] {page.AssignedGridForSmokeTest, page.PoolGridForSmokeTest})
                            TestSupport.Assert(grid.Visible && (grid.RowCount == 0 || grid.DisplayedRowCount(false) >= 1),
                                $"{width} 子页 {index} 表格无法完整显示第一行");
                    }
                    using var bmp = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(bmp, form.Bounds with { X=0, Y=0 });
                    bmp.Save(Path.Combine(output, $"{width}-{index}.png"),ImageFormat.Png);
                    Console.WriteLine($"{width} {index} {form.StatusForSmokeTest}");
                    if (index is 0 or 1)
                    {
                        var nested = index == 0 ? form.EngineDetailForSmokeTest.EditorPages : form.EngineSelectorForSmokeTest.Views;
                        nested.SelectedIndex = 1;
                        Pump(100);
                        form.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
                        bmp.Save(Path.Combine(output, $"{width}-{index}-extra.png"), ImageFormat.Png);
                        nested.SelectedIndex = 0;
                    }
                }
            }
            TestSupport.Assert(!form.WorkspaceForSmokeTest.IsDirty, "切换引擎子页产生了改动");
            var editor = form.EngineDetailForSmokeTest;
            var pages = form.EngineSubTabsForSmokeTest;
            pages.SelectedIndex = 0;
            Pump(600);
            var catalog = form.EngineCatalogForLifecycleTest!;
            foreach (var item in editor.ItemIdComboForSmokeTest.Items.OfType<EngineEffectChoiceItem>().Where(c => !c.Fallback))
                if (catalog.ItemEffectNames.TryGetValue(item.Id, out var name))
                    TestSupport.Assert(item.Name == name, $"宝物特效号 {item.Id} 名称不一致");
            var report = form.EngineReportForSmokeTest!;
            foreach (var item in editor.PersonalIdComboForSmokeTest.Items.OfType<EngineEffectChoiceItem>().Where(c => !c.Fallback))
            {
                var effect = report.Effects.FirstOrDefault(row => row.EffectId == item.Id);
                if (!string.IsNullOrWhiteSpace(effect?.Name))
                    TestSupport.Assert(item.Name == effect.Name, $"特效行 {item.Id} 名称不一致");
            }
            form.SelectEngineEffectForSmokeTest(0);
            editor.EditorPages.SelectedIndex = 1;
            editor.BeginRename();
            TestSupport.Assert(editor.EditorPages.SelectedIndex == 0 && editor.NameEditorForSmokeTest.Enabled, "F2 未切回名称页");
            var original = editor.NameEditorForSmokeTest.Editor.Text;
            var suffix = editor.SuffixComboForSmokeTest.SelectedIndex;
            editor.NameEditorForSmokeTest.Editor.Text = "试改";
            Pump(100);
            TestSupport.Assert(form.EntityListForSmokeTest.SelectedItem!.ToString()!.Contains("试改"), "名称草稿未更新左栏");
            pages.SelectedIndex = 2;
            Pump(500);
            var jobs = form.EngineJobsForSmokeTest;
            var entries = new[] { jobs.AssignedGridForSmokeTest, jobs.PoolGridForSmokeTest }
                .SelectMany(grid => grid.Rows.Cast<DataGridViewRow>()).Select(row => row.Tag).OfType<EngineAssignmentDisplayRow>();
            TestSupport.Assert(entries.Any(row => row.Key == "effect:0" && row.Name.StartsWith("试改")), "兵种分配未使用名称草稿");
            pages.SelectedIndex = 0;
            Pump(500);
            TestSupport.Assert(editor.NameEditorForSmokeTest.Editor.Text == "试改" && editor.SuffixComboForSmokeTest.SelectedIndex == suffix,
                "切换子页丢失名称或后缀");
            editor.DiscardPendingChanges();
            Pump(100);
            TestSupport.Assert(editor.NameEditorForSmokeTest.Editor.Text == original && !editor.HasPendingChanges, "草稿撤销失败");
            using var picker = new EngineItemSelectorDialog("测试宝物", 26, id => $"特效{id}");
            picker.StartPosition = FormStartPosition.Manual;
            picker.Location = new(-30000, -30000);
            picker.Show(form);
            var combo = picker.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<ComboBox>().Single();
            combo.SelectedIndex = 27;
            TestSupport.Assert(picker.SelectedId == 27, "选择宝物特效号与实际编号不一致");
            combo.Text = "0x80";
            TestSupport.Assert(picker.SelectedId == 128, "十六进制解析错误");
            combo.Text = "254";
            TestSupport.Assert(picker.SelectedId == 254, "十进制解析错误");
            combo.Text = "255";
            TestSupport.Assert(picker.AcceptButton is Button { Enabled: false }, "允许选取保留编号");
            picker.Close();
            Console.WriteLine("ENGINE_LAYOUT_NAMES_DRAFT_OK");
            var sample = report.Effects.Where(e => e.CallSiteDetails.Count > 1 &&
                e.CallSiteDetails.Any(c => c.StackingMode is 0 or 1 && c.StackingPush.WritePlan.IsWritable)).First();
            form.SelectEngineEffectForSmokeTest(sample.EffectId);
            Pump(150);
            var site = sample.CallSiteDetails.Last(c => c.StackingMode is 0 or 1 && c.StackingPush.WritePlan.IsWritable);
            int position = sample.CallSiteDetails.ToList().IndexOf(site);
            editor.StackingSite.SelectedIndex = position;
            var quick = editor.QuickStacking;
            TestSupport.Assert(quick.Visible && quick.Enabled && quick.SelectedIndex == site.StackingMode, "叠加方式读取失败");
            var changed = 1 - site.StackingMode!.Value;
            quick.SelectedIndex = changed;
            editor.StackingSite.SelectedIndex = position == 0 ? 1 : 0;
            editor.StackingSite.SelectedIndex = position;
            editor.EditorPages.SelectedIndex = 1;
            Pump(100);
            TestSupport.Assert(editor.StackingComboForSmokeTest.SelectedIndex == changed, "叠加方式草稿不同步");
            editor.StackingComboForSmokeTest.SelectedIndex = site.StackingMode.Value;
            TestSupport.Assert(!editor.HasPendingChanges && quick.SelectedIndex == site.StackingMode, "叠加方式复原失败");
            editor.EditorPages.SelectedIndex = 0;
            quick.SelectedIndex = changed;
            var preview = editor.BuildPendingPreview(allowWorkspaceDirty: true)!;
            TestSupport.Assert(preview.CanWrite && preview.Changes.Count == 1, "叠加方式预览异常 " + string.Join(" ", preview.Errors));
            var before = File.ReadAllBytes(report.ExePath);
            TestSupport.Assert(form.CommitIntegratedForSmokeTest() && !editor.HasPendingChanges, "主窗口保存失败 " + form.StatusForSmokeTest);
            var reopened = new ProjectWorkspace();
            reopened.Open(root);
            var reread = new EngineEffectScanService().Scan(reopened).Effects.Single(e => e.EffectId == sample.EffectId);
            foreach (var c in sample.CallSiteDetails)
            {
                var actual = reread.CallSiteDetails.Single(a => a.CallAddress == c.CallAddress);
                TestSupport.Assert(actual.StackingMode == (c.Identity == site.Identity ? changed : c.StackingMode)
                    && actual.ValueMode == c.ValueMode && actual.PersonalEffectId == c.PersonalEffectId && actual.ItemEffectId == c.ItemEffectId,
                    "叠加方式复读或相邻参数异常");
            }
            TestSupport.Assert(reopened.UndoSaved().Success && before.SequenceEqual(File.ReadAllBytes(report.ExePath)), "撤销叠加方式失败");
            Console.WriteLine($"STACKING_UI_REOPEN_UNDO_OK {sample.EffectId} {site.CallAddress:X8} {site.StackingMode}->{changed}");
            form.Close();
            var workspace = new ProjectWorkspace();
            workspace.Open(root);
            var names = new EffectNamePoolService();
            var slots = names.Read(workspace, EffectNameChannel.Item);
            var target = slots.First(s => s.EffectId == 0x1A);
            var originalFile = File.ReadAllBytes(target.FilePath);
            names.WriteItemName(workspace, target.EffectId, "试");
            var fresh = new ProjectWorkspace();
            fresh.Open(root);
            var readback = names.Read(fresh, EffectNameChannel.Item);
            TestSupport.Assert(readback.Single(s => s.EffectId == target.EffectId).Name == "试" &&
                slots.Where(s => s.EffectId != target.EffectId).Select(s => (s.EffectId, s.Name, s.FileOffset))
                .SequenceEqual(readback.Where(s => s.EffectId != target.EffectId).Select(s => (s.EffectId, s.Name, s.FileOffset))),
                "特效号改名后相邻名称或偏移发生变化");
            TestSupport.Assert(fresh.UndoSaved().Success && originalFile.SequenceEqual(File.ReadAllBytes(target.FilePath)),
                "名称撤回没有恢复原文件");
            Console.WriteLine("ENGINE_SELECTOR_RENAME_REOPEN_UNDO_OK");
        }
        finally { Directory.Delete(root,true); }
    }
}
