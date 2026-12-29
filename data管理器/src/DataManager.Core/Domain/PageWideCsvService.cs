using System.Globalization;
using System.Text;
using DataManager.Core.Csv;
using DataManager.Core.Editing;
using DataManager.Core.Models;
using DataManager.Core.Workbooks;

namespace DataManager.Core.Domain;

public sealed record PageWideCsvExport(string Path, int RowCount, int ColumnCount);

/// <summary>
/// One CSV per business page: every logical entity is one row and every
/// entity-aligned physical field (including transposed matrices) is one column.
/// Import follows the same schema and applies all physical tables in one
/// undoable draft transaction.
/// </summary>
public sealed class PageWideCsvService(ProjectWorkspace workspace)
{
    public const string MetadataMarker = "#DataManagerPageCSV";
    private const string SchemaVersion = "1";

    private readonly ProjectWorkspace _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));

    public PageWideCsvExport Export(BusinessPageKind kind, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var table = new PageWideTableService(_workspace).Build(kind);
        if (table.Columns.Count == 0) throw new InvalidDataException("当前业务页没有可导出的字段。");
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var builder = new StringBuilder();
        builder.AppendLine(string.Join(',', new[]
        {
            MetadataMarker, SchemaVersion, _workspace.ActiveProfile.ProfileId,
            _workspace.ActiveProfile.VariantId, kind.ToString(),
            _workspace.ActiveProfile.LayoutRevision
        }.Select(CsvService.Escape)));
        builder.AppendLine(string.Join(',', new[] { CsvDisplayNameRegistry.IdColumnName }
            .Concat(table.Columns.Select(column => CsvService.Escape(column.Header)))));
        foreach (var row in table.Rows)
        {
            builder.Append(CsvService.Escape(row.Id.ToString(CultureInfo.InvariantCulture)));
            foreach (var value in row.Values) builder.Append(',').Append(CsvService.Escape(value));
            builder.AppendLine();
        }
        var temporary = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temporary, builder.ToString(), new UTF8Encoding(true)); File.Move(temporary, fullPath, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return new(fullPath, table.Rows.Count, table.Columns.Count + 1);
    }

    public CsvBundleImportResult Import(BusinessPageKind kind, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var expected = new PageWideTableService(_workspace).Build(kind);
        var knownHeaders = new[] { CsvDisplayNameRegistry.IdColumnName }
            .Concat(expected.Columns.Select(column => column.Header)).ToArray();
        var records = CsvService.ReadRecords(path, knownHeaders).ToList();
        if (records.Count == 0) throw new InvalidDataException("CSV 没有数据。");
        var hasMetadata = records[0].Count > 0 && records[0][0].Equals(MetadataMarker, StringComparison.Ordinal);
        if (hasMetadata)
        {
            var metadata = CsvService.NormalizeMetadata(records[0]);
            if (metadata.Count >= 5 && !metadata[4].Equals(kind.ToString(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"CSV 属于“{metadata[4]}”业务页，不能导入当前“{kind}”页。");
            if (metadata.Count >= 3 && !string.IsNullOrWhiteSpace(metadata[2]) &&
                !metadata[2].Equals(_workspace.ActiveProfile.ProfileId, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("CSV 的 Profile 与当前项目不一致；跨基底请使用一键迁移。");
            if (metadata.Count >= 4 && !string.IsNullOrWhiteSpace(metadata[3]) &&
                !metadata[3].Equals(_workspace.ActiveProfile.VariantId, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("CSV 的 Variant 与当前项目不一致；跨基底请使用一键迁移。");
            records.RemoveAt(0);
        }
        if (records.Count == 0) throw new InvalidDataException("CSV 缺少列名。");
        var headers = records[0].Select(value => value.Trim()).ToArray();
        var duplicate = headers.GroupBy(value => value, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1);
        if (duplicate != null) throw new InvalidDataException($"CSV 列名重复：{duplicate.Key}");
        var idIndex = Array.FindIndex(headers, CsvDisplayNameRegistry.IsIdHeader);
        if (idIndex < 0) throw new InvalidDataException("CSV 缺少“编号”列。");
        var expectedColumns = expected.Columns.ToDictionary(column => column.Header, column => column, StringComparer.OrdinalIgnoreCase);
        var selected = new List<PageWideColumn>();
        var inputIndexes = new List<int>();
        for (var index = 0; index < headers.Length; index++)
        {
            if (index == idIndex) continue;
            var header = headers[index];
            if (string.IsNullOrWhiteSpace(header)) continue;
            if (!expectedColumns.TryGetValue(header, out var column))
                throw new InvalidDataException($"CSV 列“{header}”不属于当前业务页。");
            selected.Add(column);
            inputIndexes.Add(index);
        }
        if (selected.Count == 0) throw new InvalidDataException("CSV 没有可导入的数据列。");
        var expectedIds = expected.Rows.Select(row => row.Id).ToHashSet();
        var rows = new List<PageWideRow>();
        foreach (var record in records.Skip(1))
        {
            if (record.All(string.IsNullOrWhiteSpace)) continue;
            if (record.Count != headers.Length) throw new InvalidDataException($"CSV 第 {rows.Count + 2} 行列数不一致。");
            if (!int.TryParse(record[idIndex], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                throw new InvalidDataException($"CSV 第 {rows.Count + 2} 行的编号无效：{record[idIndex]}");
            if (!expectedIds.Contains(id)) throw new InvalidDataException($"CSV 编号 {id} 不属于当前业务页。");
            if (rows.Any(row => row.Id == id)) throw new InvalidDataException($"CSV 包含重复编号：{id}");
            rows.Add(new(id, inputIndexes.Select(index => record[index]).ToArray()));
        }
        if (rows.Count == 0) throw new InvalidDataException("CSV 没有数据行。");
        return ImportTable(kind, new PageWideTable(kind, selected, rows));
    }

    /// <summary>Applies values that are already aligned with the supplied columns.</summary>
    public CsvBundleImportResult ImportTable(BusinessPageKind kind, PageWideTable table, string? description = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        var expected = new PageWideTableService(_workspace).Build(kind);
        var expectedByHeader = expected.Columns.ToDictionary(column => column.Header, column => column, StringComparer.OrdinalIgnoreCase);
        var columns = new List<PageWideColumn>();
        foreach (var column in table.Columns)
        {
            if (!expectedByHeader.TryGetValue(column.Header, out var canonical))
                throw new InvalidDataException($"CSV 列“{column.Header}”不属于当前业务页。");
            columns.Add(canonical);
        }
        var entityIds = expected.Rows.Select(row => row.Id).ToHashSet();
        var buffers = new Dictionary<string, DatasetBuffer>(StringComparer.OrdinalIgnoreCase);
        for (var columnIndex = 0; columnIndex < columns.Count; columnIndex++)
        {
            var column = columns[columnIndex];
            if (!column.Editable) continue;
            foreach (var row in table.Rows)
            {
                if (!entityIds.Contains(row.Id)) throw new InvalidDataException($"编号 {row.Id} 不属于当前业务页。");
                var value = columnIndex < row.Values.Length ? row.Values[columnIndex] : string.Empty;
                if (!buffers.TryGetValue(column.DatasetKey, out var buffer))
                    buffers[column.DatasetKey] = buffer = new DatasetBuffer();
                buffer.Add(column, row.Id, value);
            }
        }
        if (buffers.Count == 0) return new CsvBundleImportResult(new Dictionary<string, CsvImportResult>(), 0);
        var directory = Path.Combine(Path.GetTempPath(), "DataManagerPageWide_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var files = WriteDatasetCsvs(kind, buffers, directory);
            return files.Count == 0 ? new CsvBundleImportResult(new Dictionary<string, CsvImportResult>(), 0)
                : _workspace.ImportCsvBundle(files, description);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    private Dictionary<string, string> WriteDatasetCsvs(BusinessPageKind kind,
        IReadOnlyDictionary<string, DatasetBuffer> buffers, string directory)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var registry = new PageDatasetRegistry(_workspace);
        foreach (var (key, buffer) in buffers)
        {
            if (key.StartsWith("native-", StringComparison.Ordinal)) continue;
            var dataset = registry.Build(kind, [key]).FirstOrDefault();
            if (dataset == null) continue;
            var fieldNames = buffer.FieldNames.ToHashSet(StringComparer.Ordinal);
            var fields = dataset.Columns.Skip(1).Where(column => fieldNames.Contains(column.Key)).ToArray();
            if (fields.Length == 0) continue;
            var datasetColumnIndexes = dataset.Columns.Select((column, index) => (column.Key, Index: index))
                .ToDictionary(item => item.Key, item => item.Index, StringComparer.Ordinal);
            var builder = new StringBuilder();
            builder.AppendLine(string.Join(',', new[] { CsvDisplayNameRegistry.IdColumnName }
                .Concat(fields.Select(field => CsvService.Escape(field.Key)))));
            var rowCount = 0;
            if (buffer.Matrix)
            {
                foreach (var (matrixRow, valuesToApply) in buffer.MatrixRows.OrderBy(pair => pair.Key))
                {
                    if (matrixRow < 0 || matrixRow >= dataset.Rows.Length) continue;
                    var current = dataset.Rows[matrixRow].Values;
                    var values = new string[fields.Length + 1];
                    values[0] = dataset.Rows[matrixRow].Id;
                    for (var index = 0; index < fields.Length; index++)
                    {
                        var fieldName = fields[index].Key;
                        values[index + 1] = valuesToApply.TryGetValue(fieldName, out var value) ? value
                            : datasetColumnIndexes.TryGetValue(fieldName, out var datasetColumn) && datasetColumn < current.Length
                                ? current[datasetColumn] : string.Empty;
                    }
                    builder.AppendLine(string.Join(',', values.Select(CsvService.Escape)));
                    rowCount++;
                }
            }
            else
            {
                var rowLookup = dataset.Rows.ToDictionary(row => row.Id, StringComparer.Ordinal);
                foreach (var (id, valuesToApply) in buffer.RegularRows.OrderBy(pair => int.TryParse(pair.Key, out var value) ? value : int.MaxValue))
                {
                    if (!rowLookup.TryGetValue(id, out var row)) continue;
                    var values = new string[fields.Length + 1];
                    values[0] = id;
                    for (var index = 0; index < fields.Length; index++)
                    {
                        var fieldName = fields[index].Key;
                        values[index + 1] = valuesToApply.TryGetValue(fieldName, out var value) ? value
                            : datasetColumnIndexes.TryGetValue(fieldName, out var datasetColumn) && datasetColumn < row.Values.Length
                                ? row.Values[datasetColumn] : string.Empty;
                    }
                    builder.AppendLine(string.Join(',', values.Select(CsvService.Escape)));
                    rowCount++;
                }
            }
            if (rowCount == 0) continue;
            var path = Path.Combine(directory, key + ".csv");
            File.WriteAllText(path, builder.ToString(), new UTF8Encoding(true));
            result[key] = path;
        }
        return result;
    }

    private sealed class DatasetBuffer
    {
        public bool Matrix { get; private set; }
        public HashSet<string> FieldNames { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Dictionary<string, string>> RegularRows { get; } = new(StringComparer.Ordinal);
        public Dictionary<int, Dictionary<string, string>> MatrixRows { get; } = [];

        public void Add(PageWideColumn column, int entityId, string value)
        {
            if (column.MatrixRowIndex is int matrixRow && column.MatrixFieldPattern is { Length: > 0 } pattern)
            {
                Matrix = true;
                var fieldName = string.Format(CultureInfo.InvariantCulture, pattern, entityId);
                FieldNames.Add(fieldName);
                if (!MatrixRows.TryGetValue(matrixRow, out var values))
                    MatrixRows[matrixRow] = values = new(StringComparer.Ordinal);
                values[fieldName] = value;
                return;
            }
            if (column.FieldName is not { Length: > 0 } regularField) return;
            FieldNames.Add(regularField);
            var id = entityId.ToString(CultureInfo.InvariantCulture);
            if (!RegularRows.TryGetValue(id, out var regularValues))
                RegularRows[id] = regularValues = new(StringComparer.Ordinal);
            regularValues[regularField] = value;
        }
    }
}
