using System.Globalization;
using DataManager.Core.Models;

namespace DataManager.Core.Domain;

public enum PersonIdRemapMode
{
    Swap,
    Mapping,
    MoveRange
}

public sealed record PersonIdRemapPair(int OldId, int NewId);

public sealed record PersonIdRemapRequest(
    PersonIdRemapMode Mode,
    int SourceId = 0,
    int TargetId = 0,
    IReadOnlyList<PersonIdRemapPair>? Pairs = null,
    int RangeStart = 0,
    int RangeEnd = 0,
    int TargetStart = 0);

public sealed record PersonIdRemapImpact(string TableKey, string DisplayName, string Action, int RowCount, int ByteCount);

public sealed record PersonIdRemapPreviewRow(int OldId, int NewId, string SourceName, string TargetNameBefore);

public sealed class PersonIdRemapPlan
{
    public required PersonIdRemapRequest Request { get; init; }
    public required IReadOnlyDictionary<int, int> Mapping { get; init; }
    public IReadOnlyList<PersonIdRemapPreviewRow> Rows { get; init; } = [];
    public IReadOnlyList<PersonIdRemapImpact> Impacts { get; init; } = [];
    public IReadOnlyList<string> Errors { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public bool CanApply => Errors.Count == 0 && Mapping.Any(pair => pair.Key != pair.Value);
}

public sealed record PersonIdRemapApplyResult(
    bool Saved,
    int ChangedFiles,
    int ChangedBytes,
    string Summary,
    SaveResult Save,
    string AppearanceSummary)
{
    public static PersonIdRemapApplyResult Blocked(string message)
        => new(false, 0, 0, message, new SaveResult(false, 0, 0, 0, null, [message]), string.Empty);
}
