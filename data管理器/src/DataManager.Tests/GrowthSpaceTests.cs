using EngineGrowth.Core;
using DataManager.App;
using TransformManager.App;
using TierManager.App;
using DataManager.Core.Editing;
using DataManager.Core.Domain;
using static DataManager.Tests.TestSupport;

namespace DataManager.Tests;
internal static class GrowthSpaceTests
{
    public static void Run(string source, string output)
    {
        var root = CreateCoreCopy(source, false);
        try
        {
            Directory.CreateDirectory(output);
            var path = Path.Combine(root, "Ekd5.exe");
            var baseline = File.ReadAllBytes(path);
            var game = TreasureTransformService.Load(root);
            var pe = game.Base.Exe;
            const int start = 0x9E186;
            const uint va = 0x4CBF86;
            Assert(pe.VaToOffset(va)==start && baseline.AsSpan(start,2048).IndexOfAnyExcept((byte)0)<0, "测试需要原始洗隋");
            var installed = baseline.ToArray();
            var old = game.Base.Cave!;
            var entry = pe.VaToOffset(game.Base.TransformEntryVa);
            old.OriginalBytes.CopyTo(installed,pe.VaToOffset(old.Address));
            var rules = game.Rules.Select(kv=>new EffectRule(kv.Key,kv.Value)).ToList();
            var blob = RuleCompiler.Build(rules,va,game.Base.TransformEntryVa,0,2048).Blob;
            Assert(blob.Length<=2048,"历史质变超长");
            blob.CopyTo(installed,start);
            BitConverter.GetBytes(unchecked((int)(va-game.Base.TransformEntryVa-5))).CopyTo(installed,entry+1);
            var tier = TierScanner.Load(root);
            tier.CaveVa=va; tier.CaveLength=1024;
            var oldTier = TierPatchBuilder.Prepare(tier,tier.Entries,baseline).AfterBytes;
            var tail = installed.ToArray();
            tail[start+2045] = 0x5A;
            var broken = installed.ToArray();
            broken[start+15] ^= 1;
            try
            {
                GrowthPatchCoordinator.Prepare(root,broken,null,[new SlotEdit(172,null,[new RuleStage(7,3)])],null);
                throw new InvalidOperationException("不应回收被篡改的质变块");
            }
            catch (InvalidDataException e) { Console.WriteLine("REJECT_UNKNOWN_OK "+e.Message); }
            foreach (var (name,bytes) in new[]{("legacy-rule",installed),("legacy-tier",oldTier),("legacy-tail",tail),("clean",baseline)})
            {
                Console.WriteLine("CASE "+name);
                File.WriteAllBytes(path,bytes);
                var ws=new ProjectWorkspace(); ws.Open(root);
                var draft=EngineGrowthDraftService.For(ws);
                var slot = new EffectNamePoolService().Read(ws,EffectNameChannel.Item).Single(s=>s.EffectId==254);
                Assert(slot.IsWritable == (name=="clean"),"迁移前 FE 写保护错误");
                if (name=="legacy-tail")
                {
                    var entries=draft.TierEntries.ToList();
                    entries[0].Label="甲";
                    draft.SetTiers(entries);
                }
                draft.SetRules(0xAC,[new RuleStage(7,3),new RuleStage(10,4)]);
                var saved=ws.Save();
                Assert(saved.Saved,string.Join(" ",saved.Messages));
                var current=File.ReadAllBytes(path);
                var check=TreasureTransformService.Load(root);
                Assert(check.Rules[0xAC].OrderBy(r=>r.Level).SequenceEqual(new[]{new RuleStage(7,3),new RuleStage(10,4)}),"截图规则复读错误");
                Assert(game.Rules.All(p=>p.Key==0xAC || check.Rules[p.Key].SequenceEqual(p.Value)), "先前规则丢失");
                Assert(current.AsSpan(0x9D9A0,127*16).SequenceEqual(baseline.AsSpan(0x9D9A0,127*16)), "名称区未恢复");
                var t=TierScanner.Load(root);
                Console.WriteLine($"OK {name} rule={check.Base.Cave!.Address:X}/{check.Base.Cave.Length} tier={t.CaveVa:X}/{t.CaveLength}");
                if(name=="legacy-tail") Assert(current[start+2045]==0x5A && t.Entries[0].Label=="甲","尾部或档位未保留");
                Assert(check.Preview(0x83,[],0xFE,ExtraMode.Auto,20,5).All(r=>r.Value==5),"原生扩展号误套用倍率");
                var repeat=GrowthPatchCoordinator.Prepare(root,current,null,[new SlotEdit(172,null,[new RuleStage(7,3),new RuleStage(10,4),new RuleStage(18,8)])],null);
                repeat.Verify(repeat.AfterBytes);
                Assert(repeat.AfterBytes.AsSpan(0x9D9A0,127*16).SequenceEqual(baseline.AsSpan(0x9D9A0,127*16)), "重复保存改动名称");
                var fresh = new ProjectWorkspace(); fresh.Open(root);
                Assert(fresh.UndoSaved().Success && bytes.SequenceEqual(File.ReadAllBytes(path)), "历史撤销不一致");
            }
            File.WriteAllBytes(path,installed);
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            using var form = new MainForm(false) { StartPosition=FormStartPosition.Manual, Location=new(-20000,-20000), ShowInTaskbar=false, Size=new(1480,820) };
            void Pump(int ms) { var end=DateTime.UtcNow.AddMilliseconds(ms); do {Application.DoEvents();Thread.Sleep(10);} while(DateTime.UtcNow<end); }
            form.Show(); form.LoadProjectForSmokeTest(root); form.SelectModuleForSmokeTest("__engine");
            form.EngineSubTabsForSmokeTest.SelectedIndex=4;
            Pump(600);
            var list=form.EntityListForSmokeTest;
            list.SelectedIndex=list.Items.Cast<object>().ToList().FindIndex(i=>i.ToString()!.Contains("0xAC：融会贯通"));
            Pump(150);
            var panel=form.TransformForSmokeTest;
            var grid=panel.RulesForSmokeTest;
            foreach (var (lev,val) in new[]{(7,3),(10,4)})
            {
                panel.AddForSmokeTest.PerformClick();
                var row=grid.CurrentRow!;
                foreach (var (col,v) in new[]{(0,lev),(1,val)})
                {
                    grid.CurrentCell=row.Cells[col];
                    Assert(grid.BeginEdit(true),"单元格未进入编辑");
                    ((TextBox)grid.EditingControl!).Text=v.ToString();
                    Assert(grid.EndEdit(),"编辑未完成");
                }
                Assert(panel.Flush(),"界面录入失败");
                Pump(150);
            }
            Assert(form.CommitIntegratedForSmokeTest(),form.StatusForSmokeTest);
            Pump(500);
            var result=TreasureTransformService.Load(root);
            Console.WriteLine(string.Join(",",result.Rules[172]));
            Assert(result.Rules[172].OrderBy(r=>r.Level).SequenceEqual(new[]{new RuleStage(7,3),new RuleStage(10,4)}),"界面提交复读失败");
            using var bmp=new Bitmap(form.Width,form.Height);
            form.DrawToBitmap(bmp,new Rectangle(Point.Empty,bmp.Size));
            bmp.Save(Path.Combine(output,"AC.png"));
            form.Close();
            Console.WriteLine("AC_UI_SAVE_OK");
            var bulk = Enumerable.Range(128,127).Select(id=>new SlotEdit(id,null,
                Enumerable.Range(1,8).Select(i=>new RuleStage(i*3,(i+id)&255)).ToArray())).ToArray();
            var large = GrowthPatchCoordinator.Prepare(root,baseline,null,bulk,TierScanner.LoadFromBytes(path,baseline,root).Entries);
            large.Verify(large.AfterBytes);
            var stress = TreasureTransformService.Load(root,large.AfterBytes);
            Assert(bulk.All(e=>stress.Rules[e.EffectId].Count==8),"大批量规则丢失");
            File.WriteAllBytes(Path.Combine(output,"bulk.bin"),large.AfterBytes);
            var updated = GrowthPatchCoordinator.Prepare(root,large.AfterBytes,null,
                [new SlotEdit(172,null,[new RuleStage(7,3),new RuleStage(10,4)])],null);
            updated.Verify(updated.AfterBytes);
            Console.WriteLine($"BULK_OK {stress.Base.Cave!.Address:X} {stress.Base.Cave.Length}");
        }
        finally { Directory.Delete(root,true); }
    }
}
