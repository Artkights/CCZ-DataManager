using System.Globalization;
using DataManager.Core.Editing;

namespace DataManager.Core.Domain;

public sealed record PageCopyResult(int TargetCount, int ChangedCells);

/// <summary>
/// Copies all editable, entity-owned fields of one business-page record to a
/// user-supplied list of target IDs.  Names and global/shared pools are
/// intentionally excluded; the write is one undoable draft transaction.
/// </summary>
public sealed class PageDataCopyService(ProjectWorkspace workspace)
{
    private readonly ProjectWorkspace _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));

    public IReadOnlyList<int> GetEntityIds(BusinessPageKind kind)
        => new PageWideTableService(_workspace).GetEntityIds(kind);

    public int GetCopyFieldCount(BusinessPageKind kind, int sourceId)
    {
        var table = new PageWideTableService(_workspace).Build(kind);
        if (table.Rows.All(row => row.Id != sourceId)) throw new KeyNotFoundException($"当前业务页不存在编号 {sourceId}。");
        return table.Columns.Count(column => column.Editable && !column.IsName);
    }

    public IReadOnlyList<int> ParseTargetIds(BusinessPageKind kind, string text, int sourceId)
    {
        var valid = GetEntityIds(kind).ToHashSet();
        var result = new SortedSet<int>();
        foreach (var token in (text ?? string.Empty).Split([',', '，', '、', ';', '；', ' ', '\t', '\r', '\n'],
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var range = token.Split(['-', '~'], StringSplitOptions.TrimEntries);
            if (range.Length == 2 &&
                int.TryParse(range[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var start) &&
                int.TryParse(range[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var end))
            {
                if (start > end) throw new InvalidDataException($"编号区间“{token}”的起点大于终点。");
                if ((long)end - start + 1 > 10000) throw new InvalidDataException($"编号区间“{token}”过大。");
                for (var id = start; id <= end; id++) Add(id);
                continue;
            }
            if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var single))
                throw new InvalidDataException($"无法识别编号“{token}”。");
            Add(single);
        }
        if (result.Count == 0) throw new InvalidDataException("请输入至少一个目标编号或编号区间。");
        return result.ToArray();

        void Add(int id)
        {
            if (!valid.Contains(id)) throw new InvalidDataException($"编号 {id} 不属于当前业务页。");
            if (id != sourceId) result.Add(id);
        }
    }

    public PageCopyResult Copy(BusinessPageKind kind, int sourceId, IReadOnlyList<int> targetIds)
    {
        var table = new PageWideTableService(_workspace).Build(kind);
        var source = table.Rows.FirstOrDefault(row => row.Id == sourceId)
            ?? throw new KeyNotFoundException($"当前业务页不存在编号 {sourceId}。");
        var copyColumns = table.Columns.Where(column => column.Editable && !column.IsName).ToArray();
        if (copyColumns.Length == 0) throw new InvalidOperationException("当前业务页没有可复制的字段。");
        var indexes = table.Columns.Select((column, index) => (column, index))
            .Where(item => item.column.Editable && !item.column.IsName)
            .Select(item => item.index).ToArray();
        var targets = targetIds.Distinct().Where(id => id != sourceId).ToArray();
        if (targets.Length == 0) throw new InvalidDataException("没有可复制到的目标编号。");
        var targetRows = targets.Select(id => new PageWideRow(id,
            indexes.Select(index => source.Values[index]).ToArray())).ToArray();
        var imported = new PageWideCsvService(_workspace).ImportTable(kind,
            new PageWideTable(kind, copyColumns, targetRows), "复制业务数据");
        return new(targets.Length, imported.ChangedCells);
    }
}
