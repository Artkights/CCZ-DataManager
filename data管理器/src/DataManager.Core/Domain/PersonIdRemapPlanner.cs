using System.Data;
using System.Globalization;
using DataManager.Core.Binary;
using DataManager.Core.Editing;
using DataManager.Core.Models;

namespace DataManager.Core.Domain;

internal static class PersonIdRemapCatalog
{
    internal const int MaxPersonId = 1023;
    internal const int RetreatQuoteLastId = 48;

    internal static readonly string[] RowOwnedKeys =
        ["persons", "person-biography", "person-r-assign", "person-s-assign", "person-retreat-quotes", "person-r-images", "person-s-images"];

    internal static bool IsRowOwned(string key) => RowOwnedKeys.Contains(key, StringComparer.OrdinalIgnoreCase);

    internal static Dictionary<int, int> RowIndexById(TableDocument document)
    {
        var result = new Dictionary<int, int>();
        for (var index = 0; index < document.Data.Rows.Count; index++)
        {
            var value = document.Data.Rows[index]["ID"];
            if (value == DBNull.Value) continue;
            result[Convert.ToInt32(value, CultureInfo.InvariantCulture)] = index;
        }
        return result;
    }

    internal static IEnumerable<(TableDocument Document, TableFieldDefinition Field)> ReferenceFields(ProjectWorkspace workspace)
    {
        foreach (var document in workspace.Documents.Values)
        {
            if (IsRowOwned(document.Definition.Key)) continue;
            foreach (var field in document.Definition.Fields)
                if (field.ReferenceTable == "persons") yield return (document, field);
        }
    }

    internal static int? ReadInteger(TableDocument document, int rowIndex, TableFieldDefinition field)
    {
        if (document.Data.Columns.Contains(field.Name))
        {
            var value = document.Data.Rows[rowIndex][field.Name];
            return value == DBNull.Value ? null : Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
        var offset = checked((int)(document.Definition.DataOffset + (long)rowIndex * document.Definition.RowSize + field.Offset));
        if (offset < 0 || offset + field.Size > document.OriginalFileBytes.Length) return null;
        return field.Size switch
        {
            1 => document.OriginalFileBytes[offset],
            2 => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(document.OriginalFileBytes.AsSpan(offset, 2)),
            4 => checked((int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(document.OriginalFileBytes.AsSpan(offset, 4))),
            _ => null
        };
    }

    internal static void WriteInteger(byte[] bytes, int offset, int size, int value)
    {
        switch (size)
        {
            case 1: bytes[offset] = checked((byte)value); break;
            case 2: System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(offset, 2), checked((ushort)value)); break;
            case 4: System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), checked((uint)value)); break;
            default: throw new InvalidDataException($"人物引用字段宽度不受支持：{size}");
        }
    }
}

public sealed class PersonIdRemapPlanner(ProjectWorkspace workspace)
{
    private readonly ProjectWorkspace _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));

    public PersonIdRemapPlan Build(PersonIdRemapRequest request)
    {
        var errors = new List<string>();
        var mapping = BuildMapping(request, errors);
        var impacts = new List<PersonIdRemapImpact>();
        var warnings = new List<string>();
        if (mapping.Count > 0)
        {
            foreach (var (oldId, newId) in mapping)
            {
                if (oldId is < 0 or > PersonIdRemapCatalog.MaxPersonId || newId is < 0 or > PersonIdRemapCatalog.MaxPersonId)
                    errors.Add($"人物编号必须在 0..1023：{oldId}→{newId}");
                if ((oldId <= PersonIdRemapCatalog.RetreatQuoteLastId) != (newId <= PersonIdRemapCatalog.RetreatQuoteLastId))
                    errors.Add($"编号 {oldId}→{newId} 跨越了撤退台词槽边界 0..48；请把 0..48 与 49..1023 分开调整。");
            }
            ValidatePermutation(mapping, errors);
            ValidateRowOwnedTables(mapping, impacts, errors);
            ValidateReferenceFields(mapping, impacts, errors);
            if (mapping.All(pair => pair.Key == pair.Value))
                errors.Add("没有实际编号变化。");
            warnings.Add("人物编号调整只更新 Data 管理器可识别的数据表；剧本、战场出场、其他工具和未经验证的存档字段不会自动修改。");
            warnings.Add("撤退台词只覆盖人物编号 0..48；该范围以外的编号不会迁移撤退台词。");
        }
        var rows = BuildPreviewRows(mapping);
        return new PersonIdRemapPlan
        {
            Request = request,
            Mapping = mapping,
            Rows = rows,
            Impacts = impacts,
            Errors = errors,
            Warnings = warnings
        };
    }

    private static Dictionary<int, int> BuildMapping(PersonIdRemapRequest request, List<string> errors)
    {
        try
        {
            var mapping = new Dictionary<int, int>();
            switch (request.Mode)
            {
                case PersonIdRemapMode.Swap:
                    if (request.SourceId == request.TargetId) { errors.Add("交换的两个编号不能相同。"); return []; }
                    mapping[request.SourceId] = request.TargetId;
                    mapping[request.TargetId] = request.SourceId;
                    break;
                case PersonIdRemapMode.Mapping:
                    foreach (var pair in request.Pairs ?? [])
                    {
                        if (!mapping.TryAdd(pair.OldId, pair.NewId))
                            errors.Add($"旧编号 {pair.OldId} 重复出现在映射中。");
                    }
                    break;
                case PersonIdRemapMode.MoveRange:
                    mapping = BuildMoveRange(request.RangeStart, request.RangeEnd, request.TargetStart, errors);
                    break;
                default:
                    errors.Add("未知的人物编号操作模式。");
                    break;
            }
            return mapping;
        }
        catch (Exception ex)
        {
            errors.Add(ex.Message);
            return [];
        }
    }

    private static Dictionary<int, int> BuildMoveRange(int start, int end, int targetStart, List<string> errors)
    {
        if (start < 0 || end < 0 || start > PersonIdRemapCatalog.MaxPersonId || end > PersonIdRemapCatalog.MaxPersonId)
        {
            errors.Add("源编号范围必须位于 0..1023。");
            return [];
        }
        if (start > end) { errors.Add("源编号范围的起点不能大于终点。"); return []; }
        var length = end - start + 1;
        if (targetStart < 0 || targetStart + length - 1 > PersonIdRemapCatalog.MaxPersonId)
        {
            errors.Add("目标编号范围超出 0..1023。");
            return [];
        }
        if (targetStart >= start && targetStart <= end)
        {
            errors.Add("目标起始编号不能落在源区间内部。");
            return [];
        }
        var unionStart = Math.Min(start, targetStart);
        var unionEnd = Math.Max(end, targetStart + length - 1);
        var ids = Enumerable.Range(unionStart, unionEnd - unionStart + 1).ToArray();
        var mapping = new Dictionary<int, int>();
        for (var targetIndex = 0; targetIndex < ids.Length; targetIndex++)
        {
            var sourceIndex = targetStart > end
                ? (targetIndex + length) % ids.Length
                : (targetIndex - length + ids.Length * 2) % ids.Length;
            mapping[ids[sourceIndex]] = ids[targetIndex];
        }
        return mapping;
    }

    private static void ValidatePermutation(Dictionary<int, int> mapping, List<string> errors)
    {
        if (mapping.Count == 0) { errors.Add("没有可应用的编号映射。"); return; }
        var domain = mapping.Keys.ToHashSet();
        var values = mapping.Values.ToList();
        if (values.Distinct().Count() != values.Count)
        {
            errors.Add("映射目标编号重复；每个目标人物必须只接收一条记录。");
            return;
        }
        foreach (var value in values)
            if (!domain.Contains(value))
                errors.Add($"目标编号 {value} 不在映射的来源集合中；请把目标人物也纳入映射，以免数据丢失。");
    }

    private void ValidateRowOwnedTables(Dictionary<int, int> mapping, List<PersonIdRemapImpact> impacts, List<string> errors)
    {
        foreach (var key in PersonIdRemapCatalog.RowOwnedKeys)
        {
            if (!_workspace.Documents.TryGetValue(key, out var document)) continue;
            var rowIndex = PersonIdRemapCatalog.RowIndexById(document);
            var affected = mapping.Where(pair => pair.Key != pair.Value).Select(pair => pair.Key).Distinct()
                .Where(id => rowIndex.ContainsKey(id)).ToArray();
            if (affected.Length == 0) continue;
            if (document.Definition.Capability != TableCapability.Editable)
            {
                errors.Add($"表“{document.Definition.DisplayName}”包含将要移动的人物行，但当前布局不可写，已阻止操作。");
                continue;
            }
            foreach (var pair in mapping)
            {
                if (pair.Key == pair.Value) continue;
                var oldExists = rowIndex.ContainsKey(pair.Key);
                var newExists = rowIndex.ContainsKey(pair.Value);
                if (oldExists != newExists)
                    errors.Add($"“{document.Definition.DisplayName}”没有对应的编号 {pair.Key}→{pair.Value} 行，不能无损搬移。");
            }
            if (affected.Length > 0)
                impacts.Add(new(key, document.Definition.DisplayName, "整行搬移", affected.Length, affected.Length * document.Definition.RowSize));
        }
    }

    private void ValidateReferenceFields(Dictionary<int, int> mapping, List<PersonIdRemapImpact> impacts, List<string> errors)
    {
        foreach (var (document, field) in PersonIdRemapCatalog.ReferenceFields(_workspace))
        {
            if (document.Definition.Capability != TableCapability.Editable)
            {
                var values = document.Data.Rows.Cast<DataRow>()
                    .Select((_, index) => PersonIdRemapCatalog.ReadInteger(document, index, field))
                    .Where(value => value.HasValue).Select(value => value!.Value).ToArray();
                var changed = values.Count(value => mapping.TryGetValue(value, out var target) && target != value);
                if (changed > 0)
                    errors.Add($"表“{document.Definition.DisplayName}”有 {changed} 个人物引用需要更新，但当前布局不可写，已阻止操作。");
                continue;
            }
            var changedRows = 0;
            for (var index = 0; index < document.Data.Rows.Count; index++)
            {
                var value = PersonIdRemapCatalog.ReadInteger(document, index, field);
                if (value.HasValue && mapping.TryGetValue(value.Value, out var target) && target != value.Value)
                    changedRows++;
            }
            if (changedRows > 0)
                impacts.Add(new(document.Definition.Key, document.Definition.DisplayName, $"引用字段“{field.Name}”", changedRows,
                    changedRows * field.Size));
        }
    }

    private IReadOnlyList<PersonIdRemapPreviewRow> BuildPreviewRows(IReadOnlyDictionary<int, int> mapping)
    {
        if (!_workspace.Documents.TryGetValue("persons", out var persons)) return [];
        var rowIndex = PersonIdRemapCatalog.RowIndexById(persons);
        string NameOf(int id)
        {
            if (!rowIndex.TryGetValue(id, out var index)) return string.Empty;
            var value = persons.Data.Rows[index]["名称"];
            return value == DBNull.Value ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        }
        return mapping.Where(pair => pair.Key != pair.Value).OrderBy(pair => pair.Key)
            .Select(pair => new PersonIdRemapPreviewRow(pair.Key, pair.Value, NameOf(pair.Key), NameOf(pair.Value)))
            .ToArray();
    }
}
