using System.Globalization;
using DataManager.Core.Csv;
using DataManager.Core.Domain;
using DataManager.Core.Editing;

namespace DataManager.Tests;

internal static class PageWideCsvTests
{
    public static void Run(string source)
    {
        var root = TestSupport.CreateCoreCopy(source, restoreKnown65Snapshot: false);
        var workspace = new ProjectWorkspace();
        var directory = Path.Combine(Path.GetTempPath(), "DataManagerPageWideTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            workspace.Open(root);
            var service = new PageWideCsvService(workspace);

            var kinds = new List<BusinessPageKind>
            {
                BusinessPageKind.Persons, BusinessPageKind.JobSeries, BusinessPageKind.DetailedJobs,
                BusinessPageKind.Items, BusinessPageKind.Shop, BusinessPageKind.Strategies
            };
            if (workspace.Documents.ContainsKey("effect-archive")) kinds.Add(BusinessPageKind.ExtendData);
            foreach (var kind in kinds)
            {
                var path = Path.Combine(directory, kind + ".csv");
                var export = service.Export(kind, path);
                TestSupport.Assert(export.RowCount > 0 && export.ColumnCount > 1 && File.Exists(path),
                    $"{kind} 合并 CSV 为空：{export}");
                var records = CsvService.ReadRecords(path, ["编号"]);
                var header = records[1];
                TestSupport.Assert(header.Count == export.ColumnCount && header.Distinct(StringComparer.OrdinalIgnoreCase).Count() == header.Count,
                    $"{kind} 合并 CSV 列头数量或唯一性错误：{header.Count}/{export.ColumnCount}");
                TestSupport.Assert(records.Count == export.RowCount + 2, $"{kind} 合并 CSV 行数错误。");
            }
            var detailedRecords = CsvService.ReadRecords(Path.Combine(directory, BusinessPageKind.DetailedJobs + ".csv"), ["编号"]);
            TestSupport.Assert(detailedRecords[1].Any(header => header.StartsWith("策略学习·", StringComparison.Ordinal)),
                "兵种合并 CSV 缺少策略学习等级矩阵列。");

            var personPath = Path.Combine(directory, "persons-roundtrip.csv");
            service.Export(BusinessPageKind.Persons, personPath);
            TestSupport.Assert(service.Import(BusinessPageKind.Persons, personPath).ChangedCells == 0,
                "合并 CSV 原样导入产生了变更。");
            var recordsToEdit = CsvService.ReadRecords(personPath, ["编号"]).Select(row => row.ToList()).ToList();
            var biographyColumn = recordsToEdit[1].FindIndex(value => value == "人物列传");
            TestSupport.Assert(biographyColumn >= 0, "合并 CSV 缺少人物列传列。");
            recordsToEdit[2][biographyColumn] = "合并大表测试";
            CsvService.WriteRecords(personPath, recordsToEdit.Select(row => (IReadOnlyList<string>)row.ToArray()));
            var imported = service.Import(BusinessPageKind.Persons, personPath);
            TestSupport.Assert(imported.ChangedCells == 1 &&
                Convert.ToString(workspace.GetDocument("person-biography").Data.Rows[0]["人物列传"], CultureInfo.InvariantCulture) == "合并大表测试",
                "合并 CSV 导入没有写入人物列传。");
            workspace.Commands.Undo();
            TestSupport.Assert(Convert.ToString(workspace.GetDocument("person-biography").Data.Rows[0]["人物列传"], CultureInfo.InvariantCulture) != "合并大表测试",
                "合并 CSV 导入无法撤回。");

            var jobPath = Path.Combine(directory, "job-series-roundtrip.csv");
            service.Export(BusinessPageKind.JobSeries, jobPath);
            TestSupport.Assert(service.Import(BusinessPageKind.JobSeries, jobPath).ChangedCells == 0,
                "兵种系合并 CSV 原样导入产生了变更。");
            var jobRecords = CsvService.ReadRecords(jobPath, ["编号"]).Select(row => row.ToList()).ToList();
            var attributeColumn = jobRecords[1].FindIndex(value => value == "兵种系-兵种属性·移动声音");
            TestSupport.Assert(attributeColumn >= 0, "兵种系合并 CSV 缺少兵种属性矩阵列。");
            var attributeTargetBefore = Convert.ToInt32(workspace.GetDocument("job-series-attributes").Data.Rows[0]["兵种系 1"], CultureInfo.InvariantCulture);
            jobRecords[3][attributeColumn] = (attributeTargetBefore == 0 ? 1 : 0).ToString(CultureInfo.InvariantCulture);
            CsvService.WriteRecords(jobPath, jobRecords.Select(row => (IReadOnlyList<string>)row.ToArray()));
            var jobImported = service.Import(BusinessPageKind.JobSeries, jobPath);
            TestSupport.Assert(jobImported.ChangedCells == 1 &&
                Convert.ToInt32(workspace.GetDocument("job-series-attributes").Data.Rows[0]["兵种系 1"], CultureInfo.InvariantCulture) != attributeTargetBefore,
                "兵种系合并 CSV 没有写入属性矩阵单元格。");
            workspace.Commands.Undo();

            var copy = new PageDataCopyService(workspace);
            var targetIds = copy.ParseTargetIds(BusinessPageKind.JobSeries, "1-2、3", 0);
            TestSupport.Assert(targetIds.SequenceEqual([1, 2, 3]), "复制目标编号解析错误。");
            var attributes = workspace.GetDocument("job-series-attributes");
            var sourceValue = Convert.ToInt32(attributes.Data.Rows[0]["兵种系 0"], CultureInfo.InvariantCulture);
            var targetValueBefore = Convert.ToInt32(attributes.Data.Rows[0]["兵种系 1"], CultureInfo.InvariantCulture);
            var targetNameBefore = Convert.ToString(workspace.GetDocument("job-series").Data.Rows[1]["名称"], CultureInfo.InvariantCulture);
            var copyResult = copy.Copy(BusinessPageKind.JobSeries, 0, targetIds);
            TestSupport.Assert(copyResult.TargetCount == 3 && copyResult.ChangedCells > 0,
                "复制功能没有产生预期的批量草稿。");
            TestSupport.Assert(Convert.ToString(workspace.GetDocument("job-series").Data.Rows[1]["名称"], CultureInfo.InvariantCulture) == targetNameBefore,
                "复制功能不应覆盖目标名称。");
            TestSupport.Assert(Convert.ToInt32(attributes.Data.Rows[0]["兵种系 1"], CultureInfo.InvariantCulture) == sourceValue,
                "复制功能没有复制兵种系属性矩阵。");
            workspace.Commands.Undo();
            TestSupport.Assert(Convert.ToInt32(attributes.Data.Rows[0]["兵种系 1"], CultureInfo.InvariantCulture) == targetValueBefore,
                "复制功能撤回失败。");
            Console.WriteLine($"PAGE_WIDE_CSV_TESTS_OK pages=6 copyTargets={targetIds.Count} changed={copyResult.ChangedCells}");
        }
        finally
        {
            Directory.Delete(root, true);
            Directory.Delete(directory, true);
        }
    }
}
