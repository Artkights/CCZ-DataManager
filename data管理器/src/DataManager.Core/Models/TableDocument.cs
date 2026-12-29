using System.ComponentModel;
using System.Data;
using System.Globalization;

namespace DataManager.Core.Models;

public sealed class TableDocument
{
    // Each capture is immutable after publication. Recovery can retain the old
    // baseline without duplicating a dictionary entry for every editable cell.
    private Dictionary<string, object?[]> _originalValues = new(StringComparer.Ordinal);
    private bool? _dirtyCache;
    private bool _observingChanges;
    private long _revision;
    // Incremental dirty tracking: rows whose editable cells differ from the captured baseline.
    // Any event we cannot attribute to a single cell (bulk load, row add/delete, schema change)
    // sets _dirtyWhole so IsDirty/EnumerateChanges fall back to a full comparison.
    private Dictionary<DataRow, int>? _rowIndex;
    private readonly Dictionary<int, HashSet<string>> _dirtyCells = new();
    private readonly HashSet<DataRow> _columnReported = new();
    private HashSet<string> _editableFields = new(StringComparer.Ordinal);
    private bool _dirtyWhole = true;
    public Domain.AccessoryRule AccessoryRule { get; internal set; }
    public long Revision => _revision;
    private void InvalidateDataVersion() { _dirtyCache = null; _revision++; }

    public required TableDefinition Definition { get; init; }
    public required string FilePath { get; init; }
    public required DataTable Data { get; init; }
    public required byte[] OriginalFileBytes { get; set; }
    public required string OriginalFileHash { get; set; }

    public bool IsDirty
    {
        get
        {
            if (_dirtyCache is { } cached) return cached;
            if (!_dirtyWhole)
            {
                _dirtyCache = _dirtyCells.Count != 0;
                return _dirtyCache.Value;
            }
            var dirty = ComputeDirtyByScan();
            // A clean full scan proves the draft matches its baseline again, so re-enable the
            // incremental path instead of rescanning for the rest of the session.
            if (!dirty) RebuildTracking();
            _dirtyCache = dirty;
            return dirty;
        }
    }

    private bool ComputeDirtyByScan() => Definition.Fields
        .Where(field => field.Policy == FieldPolicy.Editable && Data.Columns.Contains(field.Name))
        .Any(field => Enumerable.Range(0, Data.Rows.Count).Any(row =>
            !ValuesEqual(GetOriginal(row, field.Name), Data.Rows[row][field.Name])));

    public void CaptureOriginalValues()
    {
        if (!_observingChanges)
        {
            // Pending text and layout notifications do not mutate the table.
            // Invalidate only when data changes, rather than rescanning the
            // million cells in Effect.e5 on every UI notification.
            Data.ColumnChanged += OnColumnChanged;
            Data.RowChanged += OnRowChanged;
            Data.RowDeleted += OnRowDeleted;
            Data.TableCleared += OnTableCleared;
            Data.Columns.CollectionChanged += OnSchemaChanged;
            _observingChanges = true;
        }
        var originals = new Dictionary<string, object?[]>(StringComparer.Ordinal);
        foreach (var field in Definition.Fields.Where(field => field.Policy == FieldPolicy.Editable && Data.Columns.Contains(field.Name)))
        {
            var values = new object?[Data.Rows.Count];
            var column = Data.Columns[field.Name]!;
            var rowIndex = 0;
            foreach (DataRow row in Data.Rows)
            {
                var value = row[column];
                values[rowIndex++] = value == DBNull.Value ? null : value;
            }
            originals[field.Name] = values;
        }
        Data.AcceptChanges();
        _originalValues = originals;
        RebuildTracking();
        _dirtyCache = false;
        _revision++;
    }

    /// <summary>Reset incremental tracking to the current rows and editable fields.</summary>
    private void RebuildTracking()
    {
        _dirtyWhole = false;
        _dirtyCells.Clear();
        _columnReported.Clear();
        _editableFields = Definition.Fields
            .Where(field => field.Policy == FieldPolicy.Editable && Data.Columns.Contains(field.Name))
            .Select(field => field.Name)
            .ToHashSet(StringComparer.Ordinal);
        var index = new Dictionary<DataRow, int>(Data.Rows.Count);
        for (var row = 0; row < Data.Rows.Count; row++) index[Data.Rows[row]] = row;
        _rowIndex = index;
    }

    private void MarkWholeDirty()
    {
        _dirtyWhole = true;
        _dirtyCells.Clear();
    }

    private void OnColumnChanged(object? sender, DataColumnChangeEventArgs e)
    {
        InvalidateDataVersion();
        _columnReported.Add(e.Row);
        var field = e.Column?.ColumnName;
        if (field == null) { MarkWholeDirty(); return; }
        // Read-only / derived columns never contribute to IsDirty or EnumerateChanges,
        // so ignore them instead of forcing an expensive full scan on unrelated updates.
        if (!_editableFields.Contains(field)) return;
        if (_rowIndex == null || !_rowIndex.TryGetValue(e.Row, out var rowIndex))
        {
            MarkWholeDirty();
            return;
        }
        if (ValuesEqual(GetOriginal(rowIndex, field), e.ProposedValue))
        {
            if (_dirtyCells.TryGetValue(rowIndex, out var set) && set.Remove(field) && set.Count == 0)
                _dirtyCells.Remove(rowIndex);
        }
        else
        {
            if (!_dirtyCells.TryGetValue(rowIndex, out var set))
                _dirtyCells[rowIndex] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(field);
        }
    }

    private void OnRowChanged(object? sender, DataRowChangeEventArgs e)
    {
        InvalidateDataVersion();
        if (e.Action is DataRowAction.Add or DataRowAction.Rollback)
        {
            _columnReported.Remove(e.Row);
            MarkWholeDirty();
            return;
        }
        // LoadDataRow / AcceptChanges and similar bulk operations may bypass per-column
        // notifications; if no ColumnChanged preceded this Change, fall back to a full scan.
        if (!_columnReported.Remove(e.Row)) MarkWholeDirty();
    }

    private void OnRowDeleted(object? sender, DataRowChangeEventArgs e)
    {
        InvalidateDataVersion();
        _columnReported.Remove(e.Row);
        MarkWholeDirty();
    }

    private void OnTableCleared(object? sender, DataTableClearEventArgs e)
    {
        InvalidateDataVersion();
        _columnReported.Clear();
        MarkWholeDirty();
    }

    private void OnSchemaChanged(object? sender, CollectionChangeEventArgs e)
    {
        InvalidateDataVersion();
        // Adding or removing a read-only/derived column cannot change the dirty state of any
        // editable cell, so avoid forcing a full scan on those unrelated schema updates.
        var current = Definition.Fields
            .Where(field => field.Policy == FieldPolicy.Editable && Data.Columns.Contains(field.Name))
            .Select(field => field.Name)
            .ToHashSet(StringComparer.Ordinal);
        if (current.SetEquals(_editableFields)) return;
        _editableFields = current;
        MarkWholeDirty();
    }

    public object? GetOriginal(int rowIndex, string fieldName)
        => _originalValues.TryGetValue(fieldName, out var values) && (uint)rowIndex < (uint)values.Length
            ? values[rowIndex] : null;

    public void MarkSaved(string newHash)
    {
        OriginalFileHash = newHash;
        OriginalFileBytes = File.ReadAllBytes(FilePath);
        CaptureOriginalValues();
    }

    public void MarkSaved(TableDocument verified)
    {
        if (verified.Definition.Key != Definition.Key || verified.Data.Rows.Count != Data.Rows.Count)
            throw new InvalidDataException("复读文档的身份或记录数不一致。");
        foreach (var field in Definition.Fields.Where(field => Data.Columns.Contains(field.Name) && verified.Data.Columns.Contains(field.Name)))
        {
            var column = Data.Columns[field.Name]!;
            var wasReadOnly = column.ReadOnly;
            column.ReadOnly = false;
            try
            {
                for (var row = 0; row < Data.Rows.Count; row++)
                {
                    var value = verified.Data.Rows[row][field.Name];
                    if (!ValuesEqual(Data.Rows[row][column], value)) Data.Rows[row][column] = value;
                }
            }
            finally { column.ReadOnly = wasReadOnly; }
        }
        OriginalFileBytes = verified.OriginalFileBytes;
        OriginalFileHash = verified.OriginalFileHash;
        Data.ExtendedProperties["TextDecodeWarnings"] = verified.Data.ExtendedProperties["TextDecodeWarnings"];
        CaptureOriginalValues();
    }

    /// <summary>Keep both the saved baseline and the user's current draft recoverable until acceptance finishes.</summary>
    internal Action CaptureSaveRecovery()
    {
        var originalBytes = OriginalFileBytes;
        var originalHash = OriginalFileHash;
        var originalValues = _originalValues;
        var values = Data.Rows.Cast<DataRow>().Select(row => row.ItemArray).ToArray();
        var warnings = Data.ExtendedProperties["TextDecodeWarnings"];
        return () =>
        {
            foreach (DataColumn column in Data.Columns)
            {
                if (column.Expression.Length != 0) continue;
                var readOnly = column.ReadOnly; column.ReadOnly = false;
                try { for (var row = 0; row < values.Length; row++) Data.Rows[row][column] = values[row][column.Ordinal]; }
                finally { column.ReadOnly = readOnly; }
            }
            OriginalFileBytes = originalBytes; OriginalFileHash = originalHash;
            _originalValues = originalValues;
            _dirtyCache = null;
            MarkWholeDirty();
            Data.ExtendedProperties["TextDecodeWarnings"] = warnings;
        };
    }

    public IEnumerable<TableCellChange> EnumerateChanges()
    {
        if (_dirtyWhole || _rowIndex == null)
        {
            foreach (var change in EnumerateAllChanges()) yield return change;
            yield break;
        }
        var fields = Definition.Fields.Where(field => field.Policy == FieldPolicy.Editable && Data.Columns.Contains(field.Name))
            .Select(field => (Field: field, Column: Data.Columns[field.Name]!)).ToArray();
        foreach (var pair in _dirtyCells.OrderBy(entry => entry.Key))
        {
            var rowIndex = pair.Key;
            if (rowIndex < 0 || rowIndex >= Data.Rows.Count) continue;
            var row = Data.Rows[rowIndex];
            if (row.RowState == DataRowState.Deleted) continue;
            foreach (var (field, column) in fields)
            {
                if (!pair.Value.Contains(field.Name)) continue;
                var oldValue = GetOriginal(rowIndex, field.Name);
                var value = row[column];
                var newValue = value == DBNull.Value ? null : value;
                if (!ValuesEqual(oldValue, newValue))
                {
                    yield return new TableCellChange(
                        Definition,
                        rowIndex,
                        Definition.BeginId + rowIndex,
                        field,
                        oldValue,
                        newValue);
                }
            }
        }
    }

    private IEnumerable<TableCellChange> EnumerateAllChanges()
    {
        var fields = Definition.Fields.Where(field => field.Policy == FieldPolicy.Editable && Data.Columns.Contains(field.Name))
            .Select(field => (Field: field, Column: Data.Columns[field.Name]!)).ToArray();
        var rowIndex = 0;
        foreach (DataRow row in Data.Rows)
        {
            foreach (var (field, column) in fields)
            {
                var oldValue = GetOriginal(rowIndex, field.Name);
                var value = row[column];
                var newValue = value == DBNull.Value ? null : value;
                if (!ValuesEqual(oldValue, newValue))
                {
                    yield return new TableCellChange(
                        Definition,
                        rowIndex,
                        Definition.BeginId + rowIndex,
                        field,
                        oldValue,
                        newValue);
                }
            }
            rowIndex++;
        }
    }

    private static bool ValuesEqual(object? left, object? right)
    {
        if (left is DBNull) left = null;
        if (right is DBNull) right = null;
        if (left is null || right is null) return left is null && right is null;
        // Values normally share the destination column type; comparing them directly avoids two
        // boxing format conversions per cell on the hot dirty/change paths.
        if (left.GetType() == right.GetType()) return left.Equals(right);
        return string.Equals(
            Convert.ToString(left, CultureInfo.InvariantCulture),
            Convert.ToString(right, CultureInfo.InvariantCulture),
            StringComparison.Ordinal);
    }
}

public sealed record TableCellChange(
    TableDefinition Table,
    int RowIndex,
    int Id,
    TableFieldDefinition Field,
    object? OldValue,
    object? NewValue);
