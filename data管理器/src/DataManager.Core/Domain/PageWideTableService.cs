using System.Globalization;
using DataManager.Core.Csv;
using DataManager.Core.Editing;
using DataManager.Core.Models;
using DataManager.Core.Workbooks;

namespace DataManager.Core.Domain;

/// <summary>One human-readable column of the merged page CSV.</summary>
public sealed record PageWideColumn(
    string Header,
    string DatasetKey,
    string? FieldName,
    int? MatrixRowIndex,
    string? MatrixFieldPattern,
    bool Editable,
    bool IsName);

/// <summary>One logical page entity. Values are aligned with PageWideTable.Columns.</summary>
public sealed record PageWideRow(int Id, string[] Values);

public sealed record PageWideTable(BusinessPageKind Kind, IReadOnlyList<PageWideColumn> Columns, IReadOnlyList<PageWideRow> Rows);

/// <summary>
/// Flattens all entity-aligned physical tables of one business page into one
/// table.  Transposed matrices (job-series attributes and job learning levels)
/// are expanded into ordinary columns; global/shared pools are omitted.
/// </summary>
public sealed class PageWideTableService(ProjectWorkspace workspace)
{
    private static readonly string[] JobAttributeNames =
        ["移动声音", "移动速度", "攻击声音", "远程兵种", "攻击延迟", "兵种类型", "策略伤害", "参与围攻"];

    private readonly ProjectWorkspace _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));

    public PageWideTable Build(BusinessPageKind kind)
    {
        if (kind == BusinessPageKind.PhysicalTables)
            throw new InvalidOperationException("物理表页使用兼容 CSV，不生成合并页表。");

        var datasets = new PageDatasetRegistry(_workspace).Build(kind);
        var ids = GetEntityIds(kind);
        var plans = new List<ColumnPlan>();
        foreach (var dataset in datasets)
        {
            if (IsGlobalDataset(kind, dataset.Key)) continue;
            if (kind == BusinessPageKind.JobSeries && dataset.Key == "job-series-attributes")
            {
                AddMatrixColumns(dataset, plans, "兵种系 {0}", JobAttributeNames);
                continue;
            }
            if (kind == BusinessPageKind.DetailedJobs && dataset.Key == "strategies")
            {
                AddJobLearningColumns(dataset, plans);
                continue;
            }
            AddRegularColumns(dataset, plans);
        }

        MakeUniqueHeaders(plans);
        var rows = new List<PageWideRow>(ids.Count);
        foreach (var id in ids)
        {
            var values = new string[plans.Count];
            for (var index = 0; index < plans.Count; index++)
                values[index] = ReadValue(plans[index], id);
            rows.Add(new(id, values));
        }
        return new(kind, plans.Select(plan => plan.Column).ToArray(), rows);
    }

    public IReadOnlyList<int> GetEntityIds(BusinessPageKind kind)
    {
        var keys = kind switch
        {
            BusinessPageKind.Persons => new[] { "persons" },
            BusinessPageKind.JobSeries => ["job-series"],
            BusinessPageKind.DetailedJobs => ["detailed-jobs"],
            BusinessPageKind.Items => ["items-low", "items-high", "items-extended"],
            BusinessPageKind.Shop => ["shops"],
            BusinessPageKind.Strategies => ["strategies"],
            BusinessPageKind.ExtendData => ["effect-archive"],
            _ => []
        };
        var ids = new SortedSet<int>();
        foreach (var key in keys)
        {
            if (!_workspace.Documents.TryGetValue(key, out var document) || !document.Data.Columns.Contains("ID")) continue;
            foreach (System.Data.DataRow row in document.Data.Rows)
            {
                if (row.RowState == System.Data.DataRowState.Deleted) continue;
                ids.Add(Convert.ToInt32(row["ID"], CultureInfo.InvariantCulture));
            }
        }
        return ids.ToArray();
    }

    public static string GetPageDisplayName(BusinessPageKind kind) => kind switch
    {
        BusinessPageKind.Persons => "人物",
        BusinessPageKind.JobSeries => "兵种系",
        BusinessPageKind.DetailedJobs => "兵种",
        BusinessPageKind.Items => "宝物",
        BusinessPageKind.Shop => "商店",
        BusinessPageKind.Strategies => "策略",
        BusinessPageKind.ExtendData => "拓展数据",
        _ => kind.ToString()
    };

    private static bool IsGlobalDataset(BusinessPageKind kind, string key)
        => key switch
        {
            "person-critical-quotes" or "person-critical-special-map" => true,
            "job-series-accessory-groups" or PageDatasetRegistry.AccessoryKey => true,
            "strategy-terrain-availability" => true,
            "item-effect-names-low" or "item-effect-names-high" or "item-effect-names-ext" or "item-effect-names-66" => true,
            "equipment-type-names" or "equipment-type-display" => true,
            _ => kind == BusinessPageKind.Items && key == "detailed-job-growth"
        };

    private void AddRegularColumns(WorkbookDataset dataset, List<ColumnPlan> plans)
    {
        var rowLookup = dataset.Rows.ToDictionary(row => row.Id, StringComparer.Ordinal);
        var nameFields = NameFieldKeys(dataset);
        for (var index = 1; index < dataset.Columns.Length; index++)
        {
            var column = dataset.Columns[index];
            plans.Add(new ColumnPlan(
                new PageWideColumn(column.Label, dataset.Key, column.Key, null, null, column.Editable, nameFields.Contains(column.Key)),
                dataset, index, rowLookup));
        }
    }

    private void AddMatrixColumns(WorkbookDataset dataset, List<ColumnPlan> plans,
        string fieldPattern, IReadOnlyList<string> rowLabels)
    {
        var firstColumn = dataset.Columns.Skip(1).FirstOrDefault();
        var editable = firstColumn?.Editable == true;
        for (var rowIndex = 0; rowIndex < dataset.Rows.Length; rowIndex++)
        {
            var label = rowIndex < rowLabels.Count ? rowLabels[rowIndex] : $"属性{rowIndex}";
            plans.Add(new ColumnPlan(
                new PageWideColumn($"{dataset.Label}·{label}", dataset.Key, null, rowIndex, fieldPattern, editable, false),
                dataset, -1, null));
        }
    }

    private void AddJobLearningColumns(WorkbookDataset dataset, List<ColumnPlan> plans)
    {
        var nameIndex = Array.FindIndex(dataset.Columns, column => column.Key is "名称" or "策略名称");
        var sample = dataset.Columns.FirstOrDefault(column => column.Key.EndsWith("学习等级", StringComparison.Ordinal));
        var editable = sample?.Editable == true;
        for (var rowIndex = 0; rowIndex < dataset.Rows.Length; rowIndex++)
        {
            var row = dataset.Rows[rowIndex];
            var name = nameIndex > 0 && nameIndex < row.Values.Length && !string.IsNullOrWhiteSpace(row.Values[nameIndex])
                ? row.Values[nameIndex] : row.Id;
            plans.Add(new ColumnPlan(
                new PageWideColumn($"策略学习·{row.Id}：{name}", dataset.Key, null, rowIndex, "兵种{0:D2}学习等级", editable, false),
                dataset, -1, null));
        }
    }

    private HashSet<string> NameFieldKeys(WorkbookDataset dataset)
    {
        if (!_workspace.Documents.TryGetValue(dataset.Key, out var document)) return [];
        return document.Definition.Fields
            .Where(field => field.Name.Contains("名称", StringComparison.Ordinal) || field.ExportName.Contains("名称", StringComparison.Ordinal))
            .Select(field => field.Name).ToHashSet(StringComparer.Ordinal);
    }

    private static void MakeUniqueHeaders(List<ColumnPlan> plans)
    {
        var duplicated = plans.GroupBy(plan => plan.Column.Header, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var plan in plans)
        {
            var header = plan.Column.Header;
            if (duplicated.Contains(header)) header = $"{plan.Dataset.Label}·{header}";
            var candidate = header;
            var suffix = 2;
            while (!used.Add(candidate)) candidate = $"{header}#{suffix++}";
            if (candidate != plan.Column.Header) plan.Column = plan.Column with { Header = candidate };
        }
    }

    private static string ReadValue(ColumnPlan plan, int id)
    {
        if (plan.Column.MatrixRowIndex is int matrixRow && plan.Column.MatrixFieldPattern is { Length: > 0 } pattern)
        {
            if (matrixRow < 0 || matrixRow >= plan.Dataset.Rows.Length) return string.Empty;
            var field = string.Format(CultureInfo.InvariantCulture, pattern, id);
            var values = plan.Dataset.Rows[matrixRow].Values;
            var columnIndex = Array.FindIndex(plan.Dataset.Columns, column => column.Key == field);
            return columnIndex >= 0 && columnIndex < values.Length ? values[columnIndex] : string.Empty;
        }
        return plan.RowLookup != null && plan.RowLookup.TryGetValue(id.ToString(CultureInfo.InvariantCulture), out var row) &&
            plan.ColumnIndex >= 0 && plan.ColumnIndex < row.Values.Length
            ? row.Values[plan.ColumnIndex] : string.Empty;
    }

    private sealed class ColumnPlan(
        PageWideColumn column, WorkbookDataset dataset, int columnIndex,
        IReadOnlyDictionary<string, WorkbookRow>? rowLookup)
    {
        public PageWideColumn Column { get; set; } = column;
        public WorkbookDataset Dataset { get; } = dataset;
        public int ColumnIndex { get; } = columnIndex;
        public IReadOnlyDictionary<string, WorkbookRow>? RowLookup { get; } = rowLookup;
    }
}
