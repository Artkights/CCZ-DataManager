using DataManager.Core.Domain;
using DataManager.Core.Editing;
using DataManager.Core.Scanner;

namespace DataManager.Tests;
internal static class AccessoryAlignmentTests
{
    public static void RunLevelBind(string game)
    {
        var copy = TestSupport.CreateCoreCopy(game, false);
        try
        {
            var ws = new ProjectWorkspace();
            ws.Open(copy);
            var service = new EngineEffectAssignmentService();
            var report = new EngineEffectScanService().Scan(ws);
            var catalog = service.Read(ws,report);
            var draft = service.CreateDraft(catalog);
            var items = catalog.Items.Where(item => item.Category is "武器" or "防具" or "辅助装备").ToArray();
            foreach (var item in items)
            {
                var effect = catalog.Effects.Single(e => e.PersonalEffectId == (item.Id%2 == 0 ? 165 : 166));
                TestSupport.Assert(effect.SharedSelector == 128 && effect.CanBindItem, $"组合绑定不可用 {effect.Name}/{effect.SharedSelector}");
                var bind = service.StageItemBind(draft,effect.Key,item.Id);
                TestSupport.Assert(bind.Success,bind.Message);
                TestSupport.Assert(service.StageItemValue(draft,item.Id,5).Success,"数值修改失败");
                var target = service.EffectiveItem(draft,item);
                TestSupport.Assert(target.Selector == 128 && target.Value == 5, $"草稿值错误 {item.Id}");
            }
            var preview = service.BuildPreview(ws,report,draft);
            TestSupport.Assert(preview.CanWrite,string.Join(" ",preview.Errors));
            var result = service.Commit(ws,report,draft,preview);
            TestSupport.Assert(result.Success,result.Message);
            foreach (var item in items)
            {
                var raw = File.ReadAllBytes(item.FilePath);
                int selector = (int)item.SelectorFileOffset;
                bool aux = item.Category == "辅助装备";
                int row = selector - (aux ? 17 : 18);
                int actual = aux && raw[row+22] == 0 ? raw[row+21] : raw[row+22];
                TestSupport.Assert(raw[selector]==128 && actual==5, $"引擎值不一致 {item.Id}");
            }
            Console.WriteLine($"LEVEL_BIND_OK items={items.Length}");
        }
        finally { Directory.Delete(copy,true); }
    }

    public static void Run(string root, string game)
    {
        var bases = Path.Combine(root, "基底");
        foreach (var (source, rule) in new[] {
            (game, AccessoryRule.ExtendedWithFallback),
            (Path.Combine(bases,"洗隋"), AccessoryRule.Extended),
            (Path.Combine(bases,"加强版6.5未加密版","加强版6.5未加密版"), AccessoryRule.Standard),
            (Path.Combine(bases,"复刻版6.6山贼 国庆"), AccessoryRule.Standard) })
        {
            var copy = TestSupport.CreateCoreCopy(source, false);
            try
            {
                var ws = new ProjectWorkspace();
                ws.Open(copy);
                var scan = new EngineEffectScanService();
                var service = new EngineEffectAssignmentService();
                var report = scan.Scan(ws);
                var catalog = service.Read(ws,report);
                var accessories = catalog.Items.Where(x => x.Category == "辅助装备").ToArray();
                Console.WriteLine($"{source} {accessories.Length} {accessories.First().AccessoryRule}");
                TestSupport.Assert(accessories.All(x => x.AccessoryRule == rule), "引擎识别错误");
                var draft = service.CreateDraft(catalog);
                foreach (var item in accessories)
                {
                    int id = item.Id;
                    var offset = item.SelectorFileOffset - 17;
                    var bytes = File.ReadAllBytes(item.FilePath);
                    var dest = rule == AccessoryRule.Standard || rule == AccessoryRule.ExtendedWithFallback && bytes[offset+22] == 0 ? 21 : 22;
                    if (id%2 == 0) TestSupport.Assert(service.StageItemValue(draft,id,7).Success,"先改值");
                    TestSupport.Assert(service.StageItemSelector(draft,id,128).Success,"设置编号");
                    if (id%2 != 0) TestSupport.Assert(service.StageItemValue(draft,id,7).Success,"后改值");
                    TestSupport.Assert(service.EffectiveItem(draft,item).ValueFileOffset == offset+dest, $"目标字段{id}");
                }
                var preview = service.BuildPreview(ws,report,draft);
                TestSupport.Assert(preview.CanWrite,string.Join(" ",preview.Errors));
                var result = service.Commit(ws,report,draft,preview);
                TestSupport.Assert(result.Success,result.Message);
                foreach (var item in accessories)
                {
                    var record = File.ReadAllBytes(item.FilePath);
                    var offset = item.SelectorFileOffset-17;
                    var hi = rule == AccessoryRule.Extended || rule == AccessoryRule.ExtendedWithFallback && item.Value16 != 0;
                    TestSupport.Assert(record[offset+17]==128 && record[offset+(hi?22:21)]==7 &&
                        record[offset+(hi?21:22)]==(hi?item.Value15:item.Value16), $"字段错误{item.Id}");
                }
                if (rule == AccessoryRule.ExtendedWithFallback)
                {
                    ws.Open(copy);
                    report = scan.Scan(ws);
                    catalog = service.Read(ws,report);
                    draft = service.CreateDraft(catalog);
                    foreach (var id in new[]{110,147}) TestSupport.Assert(service.StageItemValue(draft,id,0).Success,"清零");
                    result = service.Commit(ws,report,draft,service.BuildPreview(ws,report,draft));
                    TestSupport.Assert(result.Success,result.Message);
                    var t = File.ReadAllBytes(Path.Combine(copy,"Star.e5"));
                    foreach (var id in new[]{110,147})
                        TestSupport.Assert(t[(id-104)*25+21]==0 && t[(id-104)*25+22]==0,"回退清零失败");
                }
                Console.WriteLine("PASS commit + reread");
            }
            finally { Directory.Delete(copy,true); }
        }
    }
}
