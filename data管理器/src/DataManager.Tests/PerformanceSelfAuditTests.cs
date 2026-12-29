using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using DataManager.App;
using DataManager.Core.Editing;
using DataManager.Core.Models;

namespace DataManager.Tests;

internal static class PerformanceSelfAuditTests
{
    public static void Run(string source, string output)
    {
        var report = new Dictionary<string, object>();
        const int rows = 10000, columns = 36;
        var captures = new List<Sample>();
        long retained = 0;
        for (var pass = 0; pass < 5; pass++)
        {
            var document = DenseDocument(rows, columns);
            Collect(); var before = GC.GetTotalMemory(false);
            captures.Add(Measure(document.CaptureOriginalValues));
            Collect(); retained = GC.GetTotalMemory(false) - before;
            TestSupport.Assert(Equals(document.GetOriginal(rows - 1, "数值35"), (rows - 1) % 251), "原始值基线遗漏末行末列");
            TestSupport.Assert(document.GetOriginal(rows, "数值0") == null && document.GetOriginal(0, "未知") == null, "缺项原始值语义改变");
            var recovery = (Action)typeof(TableDocument).GetMethod("CaptureSaveRecovery", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(document, null)!;
            document.Data.Rows[rows - 1]["数值35"] = 254;
            TestSupport.Assert(document.IsDirty && document.EnumerateChanges().Single().RowIndex == rows - 1, "末格修改未定位");
            document.CaptureOriginalValues();
            recovery();
            TestSupport.Assert(!document.IsDirty && Equals(document.Data.Rows[rows - 1]["数值35"], (rows - 1) % 251), "基线接受失败恢复不完整");
            document.Data.Dispose();
            GC.KeepAlive(document);
        }
        report["DenseBaseline"] = new { Rows = rows, Columns = columns, Capture = Median(captures), RetainedBytes = retained };

        var incrementalDirty = new List<Sample>();
        var fullDirty = new List<Sample>();
        var scanMethod = typeof(TableDocument).GetMethod("ComputeDirtyByScan", BindingFlags.Instance | BindingFlags.NonPublic)!;
        for (var pass = 0; pass < 5; pass++)
        {
            var tracked = DenseDocument(rows, columns);
            tracked.CaptureOriginalValues();
            tracked.Data.Rows[rows - 1]["数值35"] = 254;
            incrementalDirty.Add(Measure(() => { _ = tracked.IsDirty; }));
            fullDirty.Add(Measure(() => { scanMethod.Invoke(tracked, null); }));
            tracked.Data.Dispose();
        }
        report["DirtyCheck"] = new { IncrementalMs = Median(incrementalDirty).Ms, FullScanMs = Median(fullDirty).Ms };

        var workspace = new ProjectWorkspace(); workspace.Open(source);
        var readCache = DataManager.Core.Domain.WorkspaceReadCache.For(workspace);
        var buildNavigation = typeof(DataManager.Core.Domain.WorkspaceReadCache).GetMethod("BuildNavigationDependencies", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var navigationKeys = new[] { "items-low", "items-high", "items-extended", "persons", "effect-archive", "strategies" };
        readCache.GetNavigationDependencies(navigationKeys);
        var cachedNavigation = MedianOf(() => ((IReadOnlyList<DataManager.Core.Domain.RecordQueryDependency>)readCache.GetNavigationDependencies(navigationKeys)).Count);
        var legacyNavigation = MedianOf(() => ((IReadOnlyList<DataManager.Core.Domain.RecordQueryDependency>)buildNavigation.Invoke(readCache, [navigationKeys])!).Count);
        report["NavigationDependencyMicro"] = new { LegacyMs = legacyNavigation, CachedMs = cachedNavigation };
        using (var panel = new BusinessEditorPanel(workspace))
        {
            var options = typeof(BusinessEditorPanel).GetMethod("OptionsFor", BindingFlags.Instance | BindingFlags.NonPublic)!;
            object Read(string key) => options.Invoke(panel, [key])!;
            Read("persons"); Read("items");
            var samples = new List<Sample>();
            for (var pass = 0; pass < 5; pass++)
                samples.Add(Measure(() => { for (var i = 0; i < 1000; i++) { Read("persons"); Read("items"); } }));
            report["ReferenceOptions2000"] = Median(samples);
            var people = workspace.GetDocument("persons");
            var original = people.Data.Rows[0]["名称"];
            people.Data.Rows[0]["名称"] = "缓存验证";
            var current = (IReadOnlyList<DataManager.App.IdNameOption>)Read("persons");
            TestSupport.Assert(current.First(option => option.Id == 0).Name == "缓存验证", "名称修改后引用缓存未刷新");
            people.Data.Rows[0]["名称"] = original;
            TestSupport.Assert(((IReadOnlyList<DataManager.App.IdNameOption>)Read("persons")).First(option => option.Id == 0).Name == Convert.ToString(original), "名称撤回后引用缓存未刷新");
        }
        VerifyBaselineRecovery();
        VerifyReferenceInvalidation();
        VerifyIncrementalDirtyTracking();
        VerifyReadMicroBenchmarks(report);
        report["Source"] = Path.GetFullPath(source);
        report["Runtime"] = Environment.Version.ToString();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllText(output, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(JsonSerializer.Serialize(report));
        Console.WriteLine("PERFORMANCE_SELF_AUDIT_TESTS_OK");
    }

    private static void VerifyBaselineRecovery()
    {
        var document = DenseDocument(3, 2);
        document.Data.Rows[1]["数值1"] = DBNull.Value;
        document.CaptureOriginalValues();
        document.Data.Rows[1]["数值1"] = 17;
        document.OriginalFileBytes = [1, 2]; document.OriginalFileHash = "before";
        document.Data.ExtendedProperties["TextDecodeWarnings"] = "warning-before";
        var recover = (Action)typeof(TableDocument).GetMethod("CaptureSaveRecovery", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(document, null)!;
        document.Data.Rows[0]["数值0"] = 9;
        document.OriginalFileBytes = [3]; document.OriginalFileHash = "after";
        document.Data.ExtendedProperties["TextDecodeWarnings"] = "warning-after";
        document.CaptureOriginalValues();
        recover();
        TestSupport.Assert(document.IsDirty && document.GetOriginal(1, "数值1") == null &&
            Equals(document.Data.Rows[1]["数值1"], 17) && document.EnumerateChanges().Single().RowIndex == 1,
            "恢复保存前的脏草稿、空值及原始基线失败");
        TestSupport.Assert(document.OriginalFileHash == "before" && document.OriginalFileBytes.SequenceEqual(new byte[] { 1, 2 }) &&
            Equals(document.Data.ExtendedProperties["TextDecodeWarnings"], "warning-before"), "恢复保存来源或文本诊断失败");
        document.Data.Dispose();
    }

    private static void VerifyReferenceInvalidation()
    {
        TableDocument Make(string name)
        {
            var document = DenseDocument(2, 1);
            document.Data.Columns.Add("名称", typeof(string));
            document.Data.Rows[0]["名称"] = name;
            document.Data.Rows[1]["名称"] = "第二条";
            document.Data.AcceptChanges();
            return document;
        }
        var first = Make("第一来源"); var second = Make("第二来源");
        using var cache = new LookupIndexCache();
        var documents = new Dictionary<string, TableDocument> { ["items-low"] = first, ["items-high"] = second };
        IReadOnlyList<IdNameOption> Read() => cache.ReferenceOptions("items", documents);
        var initial = Read();
        TestSupport.Assert(initial.Count == 3 && initial[0].Name == "第一来源" && initial[^1].Id == 255 && ReferenceEquals(initial, Read()),
            "引用去重顺序、空槽或缓存复用改变");
        first.Data.Rows[0]["数值0"] = 25;
        TestSupport.Assert(ReferenceEquals(initial, Read()), "无关数值编辑导致引用重建");
        first.Data.Rows[0]["名称"] = "改名";
        TestSupport.Assert(Read()[0].Name == "改名", "名称变化未刷新");
        first.Data.RejectChanges();
        TestSupport.Assert(Read()[0].Name == "第一来源", "回滚名称未刷新");
        first.Data.Rows[0]["ID"] = 7;
        TestSupport.Assert(Read()[0].Id == 7 && Read().Count == 4, "ID变化未刷新");
        first.Data.RejectChanges();
        first.Data.Rows.Add(8, 0, "新增");
        TestSupport.Assert(Read().Any(option => option.Id == 8), "新增行未刷新");
        first.Data.Rows[0].Delete();
        TestSupport.Assert(Read().First(option => option.Id == 0).Name == "第二来源", "删除行未刷新或去重优先级改变");
        first.Data.RejectChanges();
        first.Data.Columns["名称"]!.ColumnName = "别称";
        TestSupport.Assert(Read()[0].Name == string.Empty, "名称列结构变化未刷新");
        first.Data.Clear();
        TestSupport.Assert(Read()[0].Name == "第二来源", "清空表未刷新");
        documents["items-low"] = Make("项目重载");
        cache.Prune(documents.Values);
        TestSupport.Assert(Read()[0].Name == "项目重载", "替换项目文档后仍引用旧快照");
        documents.Clear(); cache.Prune(documents.Values);
        TestSupport.Assert(Read().Count == 1 && Read()[0].Id == 255, "移除项目后仍残留旧引用");
        first.Data.Dispose(); second.Data.Dispose();
    }

    private static void VerifyReadMicroBenchmarks(Dictionary<string, object> report)
    {
        // Name-column resolution: old code scanned every field for every row, new code resolves
        // one DataColumn per document. Measure both implementations on the same wide table.
        const int rows = 1000, columns = 200;
        var table = new DataTable();
        table.Columns.Add("ID", typeof(int));
        var names = new List<string>(columns + 1);
        for (var index = 0; index < columns; index++) { table.Columns.Add("数值" + index, typeof(int)); names.Add("数值" + index); }
        table.Columns.Add("名称", typeof(string)); names.Add("名称");
        table.BeginLoadData();
        for (var row = 0; row < rows; row++)
        {
            var values = new object[columns + 2]; values[0] = row;
            for (var column = 1; column <= columns; column++) values[column] = row % 251;
            values[columns + 1] = "名称" + row;
            table.Rows.Add(values);
        }
        table.EndLoadData();
        var nameColumn = table.Columns["名称"]!;
        var legacyName = MedianOf(() =>
        {
            long sum = 0;
            foreach (DataRow row in table.Rows)
            {
                var field = names.Find(name => name is "名称" or "战役名称" or "策略名称");
                if (field != null) sum += Convert.ToString(row[field], CultureInfo.InvariantCulture)?.Length ?? 0;
            }
            return sum;
        });
        var cachedName = MedianOf(() =>
        {
            long sum = 0;
            foreach (DataRow row in table.Rows) sum += Convert.ToString(row[nameColumn], CultureInfo.InvariantCulture)?.Length ?? 0;
            return sum;
        });

        // Permission rows: old render located each row with DataRowCollection.IndexOf (O(n²)).
        const int permissionRows = 1500;
        var permission = new DataTable(); permission.Columns.Add("ID", typeof(int));
        for (var index = 0; index < permissionRows; index++) permission.Rows.Add(index);
        var legacyPermission = MedianOf(() =>
        {
            long sum = 0;
            foreach (DataRow row in permission.Rows) sum += permission.Rows.IndexOf(row);
            return sum;
        });
        var indexedPermission = MedianOf(() =>
        {
            long sum = 0;
            for (var index = 0; index < permission.Rows.Count; index++) sum += index;
            return sum;
        });

        // ID directories: old code formatted to string and parsed back per row.
        var ids = Enumerable.Range(0, 200_000).ToArray();
        var legacyIds = MedianOf(() =>
        {
            long sum = 0;
            foreach (var value in ids)
                if (int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) sum += id;
            return sum;
        });
        var typedIds = MedianOf(() => { long sum = 0; foreach (var value in ids) sum += value; return sum; });

        // Equipment summary: the legacy code re-scanned all job rows for every allowed item;
        // the new code builds one id->name map per equipment column.
        const int growthRows = 600, jobRows = 1200;
        var growth = new DataTable(); growth.Columns.Add("ID", typeof(int)); growth.Columns.Add("可装备", typeof(int));
        for (var index = 0; index < growthRows; index++) growth.Rows.Add(index, index % 3 == 0 ? 0 : 1);
        var jobs = new DataTable(); jobs.Columns.Add("ID", typeof(int)); jobs.Columns.Add("名称", typeof(string));
        for (var index = 0; index < jobRows; index++) jobs.Rows.Add(index, "兵种" + index);
        var legacySummary = MedianOf(() =>
        {
            var allowed = growth.Rows.Cast<DataRow>()
                .Where(row => Convert.ToInt32(row["可装备"], CultureInfo.InvariantCulture) != 0)
                .Select(row =>
                {
                    var id = Convert.ToInt32(row["ID"], CultureInfo.InvariantCulture);
                    var name = jobs.Rows.Cast<DataRow>()
                        .FirstOrDefault(job => Convert.ToInt32(job["ID"], CultureInfo.InvariantCulture) == id)?["名称"];
                    return name == null ? $"ID={id}" : $"ID={id} {name}";
                }).ToArray();
            return string.Join("、", allowed).Length;
        });
        var jobNames = jobs.Rows.Cast<DataRow>()
            .GroupBy(row => Convert.ToInt32(row["ID"], CultureInfo.InvariantCulture))
            .ToDictionary(group => group.Key, group => group.First()["名称"]);
        var cachedSummary = MedianOf(() =>
        {
            var allowed = growth.Rows.Cast<DataRow>()
                .Where(row => Convert.ToInt32(row["可装备"], CultureInfo.InvariantCulture) != 0)
                .Select(row =>
                {
                    var id = Convert.ToInt32(row["ID"], CultureInfo.InvariantCulture);
                    var name = jobNames.GetValueOrDefault(id);
                    return name == null ? $"ID={id}" : $"ID={id} {name}";
                }).ToArray();
            return string.Join("、", allowed).Length;
        });
        growth.Dispose(); jobs.Dispose();

        report["ReadMicro"] = new
        {
            NameLookupLegacyMs = legacyName,
            NameLookupCachedMs = cachedName,
            PermissionLookupLegacyMs = legacyPermission,
            PermissionLookupIndexedMs = indexedPermission,
            IdDirectoryLegacyMs = legacyIds,
            IdDirectoryTypedMs = typedIds,
            EquipmentSummaryLegacyMs = legacySummary,
            EquipmentSummaryCachedMs = cachedSummary
        };
        table.Dispose(); permission.Dispose();
    }

    private static double MedianOf(Func<long> action)
    {
        var samples = new List<double>();
        action();
        for (var index = 0; index < 5; index++)
        {
            var watch = Stopwatch.StartNew(); action(); watch.Stop();
            samples.Add(watch.Elapsed.TotalMilliseconds);
        }
        samples.Sort();
        return samples[samples.Count / 2];
    }

    private static void VerifyIncrementalDirtyTracking()
    {
        var document = DenseDocument(5, 3);
        document.CaptureOriginalValues();
        TestSupport.Assert(!document.IsDirty, "新捕获基线不应被判脏");
        document.Data.Rows[2]["数值1"] = 123;
        TestSupport.Assert(document.IsDirty, "单格修改未判脏");
        var changes = document.EnumerateChanges().ToArray();
        TestSupport.Assert(changes.Length == 1 && changes[0].RowIndex == 2 && changes[0].Field.Name == "数值1",
            "增量变更未精确到单格");
        document.Data.Rows[2]["数值1"] = 2;
        TestSupport.Assert(!document.IsDirty && !document.EnumerateChanges().Any(), "改回原值后仍保留脏状态");
        document.Data.Rows[1]["数值0"] = 99;
        document.Data.Rows[3]["数值2"] = 98;
        TestSupport.Assert(document.EnumerateChanges().Select(change => change.RowIndex).OrderBy(index => index)
            .SequenceEqual(new[] { 1, 3 }), "多行增量变更定位错误");
        document.Data.RejectChanges();
        TestSupport.Assert(!document.IsDirty && !document.EnumerateChanges().Any(), "拒绝修改后未恢复干净状态");
        document.Data.Rows[1]["数值1"] = 77;
        document.Data.Rows.Add(9, 1, 2, 3);
        TestSupport.Assert(document.IsDirty && document.EnumerateChanges().Any(change => change.RowIndex == 5),
            "新增行未触发全表兜底或遗漏新增记录");
        document.Data.Dispose();
    }

    private static TableDocument DenseDocument(int rows, int columns)
    {
        var table = new DataTable(); table.Columns.Add("ID", typeof(int));
        var fields = Enumerable.Range(0, columns).Select(index => new TableFieldDefinition("数值" + index, index * 4, 4, FieldKind.UInt32)).ToArray();
        foreach (var field in fields) table.Columns.Add(field.Name, typeof(int));
        table.BeginLoadData();
        for (var row = 0; row < rows; row++)
        {
            var values = new object[columns + 1]; values[0] = row;
            for (var column = 1; column <= columns; column++) values[column] = row % 251;
            table.Rows.Add(values);
        }
        table.EndLoadData();
        return new TableDocument
        {
            Definition = new("performance-dense", "基线内存基准", "Data.e5", 0, rows, columns * 4, 0, fields, "验证"),
            FilePath = "unused", Data = table, OriginalFileBytes = [], OriginalFileHash = "baseline"
        };
    }

    private sealed record Sample(double Ms, long AllocatedBytes);
    private static Sample Measure(Action action)
    {
        var allocated = GC.GetAllocatedBytesForCurrentThread(); var watch = Stopwatch.StartNew();
        action(); watch.Stop(); return new(watch.Elapsed.TotalMilliseconds, GC.GetAllocatedBytesForCurrentThread() - allocated);
    }
    private static Sample Median(IReadOnlyList<Sample> samples)
        => new(samples.Select(s => s.Ms).Order().ElementAt(samples.Count / 2), samples.Select(s => s.AllocatedBytes).Order().ElementAt(samples.Count / 2));
    private static void Collect() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
}
