using DataManager.Core.Domain;
using DataManager.Core.Editing;

namespace DataManager.Tests;

internal static class PersonIdRemapTests
{
    private static readonly string[] RowOwnedTables =
        ["persons", "person-biography", "person-r-assign", "person-s-assign", "person-retreat-quotes"];

    public static void Run(string source)
    {
        var root = TestSupport.CreateCoreCopy(source, restoreKnown65Snapshot: false);
        var workspace = new ProjectWorkspace();
        try
        {
            workspace.Open(root);
            var planner = new PersonIdRemapPlanner(workspace);
            var service = new PersonIdRemapService(workspace);
            DataManager.Core.Models.TableFieldDefinition? shopPersonField = null;
            if (workspace.Documents.TryGetValue("shops", out var shops) &&
                shops.Definition.Capability == DataManager.Core.Models.TableCapability.Editable &&
                shops.Data.Rows.Count > 0)
            {
                shopPersonField = shops.Definition.Fields.First(field => field.ReferenceTable == "persons");
                shops.Data.Rows[0][shopPersonField.Name] = 5;
                TestSupport.Assert(workspace.Save().Saved, "人物编号测试准备：商店人物引用保存失败");
            }
            DataManager.Core.Models.TableFieldDefinition? specialPersonField = null;
            if (workspace.Documents.TryGetValue("person-critical-special-map", out var specialMap) &&
                specialMap.Definition.Capability == DataManager.Core.Models.TableCapability.Editable &&
                specialMap.Data.Rows.Count > 0)
            {
                specialPersonField = specialMap.Definition.Fields.First(field => field.ReferenceTable == "persons");
                specialMap.Data.Rows[0][specialPersonField.Name] = 5;
                TestSupport.Assert(workspace.Save().Saved, "人物编号测试准备：特殊暴击人物引用保存失败");
            }

            var beforeSwap = CaptureRows(workspace, 1, 2, 3, 5, 6, 7, 8, 10, 11, 12);
            var swap = planner.Build(new PersonIdRemapRequest(PersonIdRemapMode.Swap, SourceId: 5, TargetId: 6));
            TestSupport.Assert(swap.Errors.Count == 0 && swap.CanApply && swap.Impacts.Count > 0,
                "人物交换计划未通过：" + string.Join("；", swap.Errors));
            if (shopPersonField != null)
                TestSupport.Assert(swap.Impacts.Any(impact => impact.TableKey == "shops"),
                    "人物交换计划没有包含商店人物引用");
            if (specialPersonField != null)
                TestSupport.Assert(swap.Impacts.Any(impact => impact.TableKey == "person-critical-special-map"),
                    "人物交换计划没有包含特殊暴击人物引用");
            var swapped = service.Apply(swap);
            TestSupport.Assert(swapped.Saved, "人物交换写入失败：" + swapped.Summary);
            AssertRowsMoved(workspace, beforeSwap, 5, 6);
            AssertRowsMoved(workspace, beforeSwap, 6, 5);
            if (shopPersonField != null)
                TestSupport.Assert(Convert.ToInt32(workspace.GetDocument("shops").Data.Rows[0][shopPersonField.Name], System.Globalization.CultureInfo.InvariantCulture) == 6,
                    "人物交换后商店人物引用没有跟着改写");
            if (specialPersonField != null)
                TestSupport.Assert(Convert.ToInt32(workspace.GetDocument("person-critical-special-map").Data.Rows[0][specialPersonField.Name], System.Globalization.CultureInfo.InvariantCulture) == 6,
                    "人物交换后特殊暴击人物引用没有跟着改写");
            TestSupport.Assert(workspace.UndoSaved().Success && RowBytes(workspace, "persons", 5).SequenceEqual(beforeSwap[("persons", 5)]),
                "人物交换无法通过保存历史撤回");

            var beforeCycle = CaptureRows(workspace, 1, 2, 3);
            var cycle = planner.Build(new PersonIdRemapRequest(PersonIdRemapMode.Mapping, Pairs:
                [new(1, 2), new(2, 3), new(3, 1)]));
            TestSupport.Assert(cycle.Errors.Count == 0 && cycle.CanApply &&
                cycle.Mapping.Count == 3 && cycle.Mapping[1] == 2 && cycle.Mapping[2] == 3 && cycle.Mapping[3] == 1,
                "批量循环映射计划错误：" + string.Join("；", cycle.Errors));
            var cycleResult = service.Apply(cycle);
            TestSupport.Assert(cycleResult.Saved, "批量循环映射写入失败：" + cycleResult.Summary);
            AssertRowsMoved(workspace, beforeCycle, 1, 3);
            AssertRowsMoved(workspace, beforeCycle, 2, 1);
            AssertRowsMoved(workspace, beforeCycle, 3, 2);
            TestSupport.Assert(workspace.UndoSaved().Success, "批量循环映射无法撤回");

            var move = planner.Build(new PersonIdRemapRequest(PersonIdRemapMode.MoveRange, RangeStart: 5, RangeEnd: 7, TargetStart: 10));
            TestSupport.Assert(move.Errors.Count == 0 && move.CanApply && move.Mapping[5] == 10 && move.Mapping[10] == 7,
                "移动顺延映射计划错误：" + string.Join("；", move.Errors));
            var beforeMove = CaptureRows(workspace, 5, 6, 7, 8, 9, 10, 11, 12);
            TestSupport.Assert(service.Apply(move).Saved, "移动顺延写入失败");
            AssertRowsMoved(workspace, beforeMove, 10, 5);
            AssertRowsMoved(workspace, beforeMove, 5, 8);
            AssertRowsMoved(workspace, beforeMove, 7, 10);
            TestSupport.Assert(workspace.UndoSaved().Success, "移动顺延无法撤回");

            var boundary = planner.Build(new PersonIdRemapRequest(PersonIdRemapMode.Mapping, Pairs: [new(1, 49), new(49, 1)]));
            TestSupport.Assert(boundary.Errors.Any(error => error.Contains("撤退台词", StringComparison.Ordinal)),
                "跨撤退台词边界没有被阻止");
            var nonPermutation = planner.Build(new PersonIdRemapRequest(PersonIdRemapMode.Mapping, Pairs: [new(5, 6)]));
            TestSupport.Assert(nonPermutation.Errors.Count > 0, "非置换映射没有被阻止");

            workspace.GetDocument("persons").Data.Rows[0]["名称"] = "脏草稿";
            var dirty = planner.Build(new PersonIdRemapRequest(PersonIdRemapMode.Swap, SourceId: 10, TargetId: 11));
            var blocked = service.Apply(dirty);
            TestSupport.Assert(!blocked.Saved && blocked.Summary.Contains("草稿", StringComparison.Ordinal),
                "脏工作区没有被阻止");
            workspace.Commands.Undo();
            Console.WriteLine("PERSON_ID_REMAP_TESTS_OK swap=5/6 cycle=1-3 move=5-7=>10 boundary=blocked dirty=blocked");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static Dictionary<(string Table, int Id), byte[]> CaptureRows(ProjectWorkspace workspace, params int[] ids)
    {
        var result = new Dictionary<(string, int), byte[]>();
        foreach (var table in RowOwnedTables)
        foreach (var id in ids)
            result[(table, id)] = RowBytes(workspace, table, id);
        return result;
    }

    private static void AssertRowsMoved(ProjectWorkspace workspace, Dictionary<(string Table, int Id), byte[]> before, int target, int source)
    {
        foreach (var table in RowOwnedTables)
        {
            var expected = before[(table, source)];
            TestSupport.Assert(RowBytes(workspace, table, target).SequenceEqual(expected),
                $"表 {table} 的 {target} 没有收到 {source} 的整行字节");
        }
    }

    private static byte[] RowBytes(ProjectWorkspace workspace, string tableKey, int id)
    {
        if (!workspace.Documents.TryGetValue(tableKey, out var document)) return [];
        var rowIndex = document.Data.Rows.Cast<System.Data.DataRow>()
            .Select((row, index) => new { Id = Convert.ToInt32(row["ID"], System.Globalization.CultureInfo.InvariantCulture), Index = index })
            .FirstOrDefault(item => item.Id == id);
        if (rowIndex == null) return [];
        var offset = checked((int)(document.Definition.DataOffset + (long)rowIndex.Index * document.Definition.RowSize));
        return document.OriginalFileBytes.AsSpan(offset, document.Definition.RowSize).ToArray();
    }
}
