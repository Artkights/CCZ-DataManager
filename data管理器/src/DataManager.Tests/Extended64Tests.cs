using DataManager.App;
using DataManager.Core.Domain;
using DataManager.Core.Editing;
using DataManager.Core.Scanner;
using TransformManager.App;
using static DataManager.Tests.TestSupport;

namespace DataManager.Tests;

internal static class Extended64Tests
{
    public static void Run(string source, string output)
    {
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        Directory.CreateDirectory(output);
        var root = CreateCoreCopy(source, false);
        try
        {
            var path = Path.Combine(root, "Ekd5.exe");
            var original = File.ReadAllBytes(path);
            var service = new EffectNamePoolService();
            var workspace = new ProjectWorkspace();
            workspace.Open(root);
            var slots = service.Read(workspace, EffectNameChannel.Item);
            var suffix = ItemEffectSuffixService.Read(workspace, "6.4");
            Console.WriteLine($"slots {slots.Count} / {slots.FirstOrDefault(s => s.EffectId == 131)}");
            Assert(slots.Count(s => s.EffectId >= 128 && s.IsWritable) == 127, "扩展槽未加载");
            Assert(suffix.Single(s => s.EffectId == 130) is { TypeCode: 2, IsWritable: false } &&
                suffix.Single(s => s.EffectId == 131) is { TypeCode: 1, IsWritable: false }, "后缀读取错误");
            var broken = original.ToArray();
            broken[0x4840D] ^= 1;
            Assert(!GameBase.HasExtendedNames64(new PeFile(path, broken)), "错误跳转仍开放名称");
            broken = original.ToArray(); broken[0x1F56C] ^= 1;
            Assert(!new GameBase(root, broken).SupportsRule(128), "缺少保护仍放行");
            foreach (var id in new[]{128,131,254})
            {
                service.WriteItemName(workspace, id, "验收测试");
                var bytes = File.ReadAllBytes(path);
                int start = 0x9D9A0 + (id-128)*16;
                Assert(bytes.AsSpan(0,start).SequenceEqual(original.AsSpan(0,start)) &&
                    bytes.AsSpan(start+16).SequenceEqual(original.AsSpan(start+16)), "名称越界");
                var fresh = new ProjectWorkspace(); fresh.Open(root);
                Assert(service.Read(fresh, EffectNameChannel.Item).Single(s => s.EffectId==id).Name == "验收测试" &&
                    TreasureTransformService.Load(root).Find(id)?.Name == "验收测试", "改名复读不一致");
                if (id == 128)
                {
                    var cat = new EngineEffectAssignmentService().Read(fresh,new EngineEffectScanService().Scan(fresh));
                    Assert(cat.Effects.Count(e => e.SharedSelector == 128) >= 2, "复合关联丢失");
                }
                Assert(fresh.UndoSaved().Success && original.SequenceEqual(File.ReadAllBytes(path)), "名称撤销失败");
                workspace = new ProjectWorkspace(); workspace.Open(root);
            }
            Console.WriteLine("EXTENDED_NAMES_SUFFIX_OK");
            using var form = new MainForm(false) { StartPosition = FormStartPosition.Manual, Location = new(-20000,-20000), ShowInTaskbar=false, Size=new(1280,720) };
            form.Show(); form.LoadProjectForSmokeTest(root); form.SelectModuleForSmokeTest("__engine");
            void Pump(int ms) { var end=DateTime.UtcNow.AddMilliseconds(ms); do {Application.DoEvents();Thread.Sleep(10);} while(DateTime.UtcNow<end); }
            var deadline=DateTime.UtcNow.AddSeconds(80);
            while(form.EngineCatalogForLifecycleTest == null && DateTime.UtcNow < deadline) Pump(50);
            var catalog=form.EngineCatalogForLifecycleTest!;
            var draft=form.GrowthForSmokeTest;
            Console.WriteLine($"CanEdit {draft.CanEditRules} {draft.RulesReadOnlyReason}");
            foreach(var slot in draft.Slots.Where(s=>s.Id>=128))
            {
                Assert(catalog.Selectors.Single(s=>s.Selector==slot.Id).Name==slot.Name, $"名称不一致 {slot.Id}");
                if(slot.Refs.Count>0) Console.WriteLine($"{slot.Id:X2} {slot.Name} refs={slot.Refs.Count}");
            }
            Assert(draft.Slots.Count(s=>s.Id>=128)==127 && draft.Slots.All(s=>s.Id!=127 && s.Id!=255),"质变范围错误");
            foreach(var page in new[]{1,4})
            {
                form.EngineSubTabsForSmokeTest.SelectedIndex=page; Pump(250);
                var list=form.EntityListForSmokeTest;
                var index=list.Items.Cast<object>().ToList().FindIndex(x=>x.ToString()!.Contains("0x83：雷噬"));
                Assert(index>=0, $"缺少雷噬 {page}");
                list.SelectedIndex=index; Pump(250);
                using var bmp=new Bitmap(form.Width,form.Height);
                form.DrawToBitmap(bmp,new Rectangle(Point.Empty,bmp.Size));
                bmp.Save(Path.Combine(output,$"page{page}.png"));
            }
            Assert(form.TransformForSmokeTest.AddForSmokeTest.Enabled,"不可添加规则");
            foreach (var id in new[]{128,131,254}) draft.SetRules(id,[new RuleStage(5,17),new RuleStage(9,23)]);
            Pump(200);
            Assert(original.SequenceEqual(File.ReadAllBytes(path)), "提交前文件变动");
            Assert(form.CommitIntegratedForSmokeTest(), "提交失败 "+form.StatusForSmokeTest);
            var after=File.ReadAllBytes(path);
            Console.WriteLine("Checking native coverage and extended name pool");
            Assert(after.AsSpan(0x6176F,101).SequenceEqual(original.AsSpan(0x6176F,101)) &&
                after.AsSpan(0x9D9A0,127*16).SequenceEqual(original.AsSpan(0x9D9A0,127*16)), "改写原生表");
            var reloaded=TreasureTransformService.Load(root);
            foreach (var id in new[]{128,131,254})
            {
                var slot=reloaded.Find(id)!;
                var preview=reloaded.Preview(id,slot.Stages,slot.Coverage,ExtraMode.Auto,20,1);
                Assert(slot.Stages.Count==2 && preview.Single(p=>p.Level==5).Value==17 &&
                    preview.Single(p=>p.Level==9).Value==23,"复读失败");
            }
            form.Close();
            var undo=new ProjectWorkspace(); undo.Open(root);
            Assert(undo.UndoSaved().Success && original.SequenceEqual(File.ReadAllBytes(path)), "质变撤销失败");
            Console.WriteLine("EXTENDED64_UI_RULES_REOPEN_UNDO_OK");
            var assignments = new EngineEffectAssignmentService();
            var scan = new EngineEffectScanService().Scan(undo);
            var binding = assignments.CreateDraft(assignments.Read(undo,scan));
            var weapon = binding.Catalog.Items.Single(i => i.Id == 30);
            var beforeItem = File.ReadAllBytes(weapon.FilePath);
            Assert(weapon.Selector == 0x83 && assignments.StageItemSelector(binding,30,0xFE).Success, "扩展号分配失败");
            var candidate = assignments.BuildPreview(undo,scan,binding);
            Assert(candidate.CanWrite, string.Join(" ",candidate.Errors));
            var saved = assignments.Commit(undo,scan,binding,candidate);
            Assert(saved.Success, saved.Message);
            var verify = new ProjectWorkspace(); verify.Open(root);
            var refs = EngineGrowthDraftService.For(verify).Slots;
            Assert(refs.Single(s=>s.Id==254).Refs.Any(i=>i.Id==30) &&
                !refs.Single(s=>s.Id==131).Refs.Any(i=>i.Id==30), "换号后质变引用错误");
            Assert(verify.UndoSaved().Success && beforeItem.SequenceEqual(File.ReadAllBytes(weapon.FilePath)), "宝物换号撤销失败");
            Console.WriteLine("EXTENDED64_ITEM30_83_FE_REOPEN_UNDO_OK");
        }
        finally { Directory.Delete(root,true); }
    }
}
