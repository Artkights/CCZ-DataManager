using DataManager.Core.Appearance;
using DataManager.Core.Editing;
using DataManager.Core.Models;

namespace DataManager.Core.Domain;

/// <summary>
/// Executes an approved person ID remap as complete row moves and reference
/// field rewrites. Raw rows are copied so Preserve fields and invalid text
/// bytes travel with the person instead of being re-encoded.
/// </summary>
public sealed class PersonIdRemapService(ProjectWorkspace workspace)
{
    private readonly ProjectWorkspace _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));

    public PersonIdRemapApplyResult Apply(PersonIdRemapPlan plan)
    {
        if (plan.Errors.Count > 0) return PersonIdRemapApplyResult.Blocked(string.Join("；", plan.Errors));
        if (!plan.CanApply) return PersonIdRemapApplyResult.Blocked("没有实际编号变化。");
        if (_workspace.IsDirty)
            return PersonIdRemapApplyResult.Blocked("存在未保存的数据草稿，请先保存或撤销草稿，再执行人物编号调整。");

        var before = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var after = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var changedPairs = plan.Mapping.Where(pair => pair.Key != pair.Value).ToArray();
        foreach (var key in PersonIdRemapCatalog.RowOwnedKeys)
        {
            if (!_workspace.Documents.TryGetValue(key, out var document)) continue;
            var rowIndex = PersonIdRemapCatalog.RowIndexById(document);
            var pairs = changedPairs.Where(pair => rowIndex.ContainsKey(pair.Key) && rowIndex.ContainsKey(pair.Value)).ToArray();
            if (pairs.Length == 0) continue;
            var path = PrepareFile(document, before, after);
            foreach (var pair in pairs)
            {
                var sourceOffset = RowOffset(document, rowIndex[pair.Key]);
                var targetOffset = RowOffset(document, rowIndex[pair.Value]);
                Buffer.BlockCopy(before[path], sourceOffset, after[path], targetOffset, document.Definition.RowSize);
            }
        }

        foreach (var (document, field) in PersonIdRemapCatalog.ReferenceFields(_workspace))
        {
            if (document.Definition.Capability != TableCapability.Editable) continue;
            var path = string.Empty;
            for (var index = 0; index < document.Data.Rows.Count; index++)
            {
                var value = PersonIdRemapCatalog.ReadInteger(document, index, field);
                if (!value.HasValue || !plan.Mapping.TryGetValue(value.Value, out var target) || target == value.Value) continue;
                if (path.Length == 0) path = PrepareFile(document, before, after);
                var offset = checked((int)(document.Definition.DataOffset + (long)index * document.Definition.RowSize + field.Offset));
                PersonIdRemapCatalog.WriteInteger(after[path], offset, field.Size, target);
            }
        }

        var candidates = new List<WorkspaceBinaryCandidate>();
        foreach (var (path, bytes) in after)
        {
            if (before[path].AsSpan().SequenceEqual(bytes)) continue;
            candidates.Add(new WorkspaceBinaryCandidate(path, before[path], bytes, "人物编号"));
        }
        if (candidates.Count == 0)
            return new PersonIdRemapApplyResult(true, 0, 0, "没有需要写入的人物编号调整。",
                new SaveResult(true, 0, 0, 0, null, ["没有需要写入的人物编号调整。"]), string.Empty);

        var extraFiles = new List<WorkspaceBinaryCandidate>();
        var appearanceSummary = string.Empty;
        var ekdPath = Path.GetFullPath(Path.Combine(_workspace.RootPath, "Ekd5.exe"));
        if (before.TryGetValue(ekdPath, out var beforeExe) && after.TryGetValue(ekdPath, out var afterExe) &&
            !beforeExe.AsSpan().SequenceEqual(afterExe))
        {
            var updates = AppearanceSyncUpdates.CompareExecutables(beforeExe, afterExe, _workspace.ActiveProfile.ProfileId);
            if (updates.Count > 0)
            {
                var session = SaveAppearanceSyncService.Prepare(_workspace.RootPath, _workspace.ActiveProfile.ProfileId, afterExe, updates);
                foreach (var file in session.PreparedFiles)
                {
                    var path = Path.GetFullPath(Path.Combine(_workspace.RootPath, file.RelativePath));
                    if (extraFiles.Any(item => item.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase))) continue;
                    extraFiles.Add(new WorkspaceBinaryCandidate(path, file.BeforeBytes, file.AfterBytes, "存档形象同步"));
                }
                appearanceSummary = session.PreparedGroups.Count > 0
                    ? $"存档形象同步：{session.PreparedGroups.Count} 个存档、{session.PreparedFiles.Count} 个文件"
                    : session.Report.Summary;
            }
        }

        var allExpected = candidates.Concat(extraFiles).ToArray();
        var result = new WorkspaceBinaryTransaction().Commit(_workspace,
            $"人物编号调整：{changedPairs.Length} 个编号", candidates,
            () =>
            {
                foreach (var candidate in allExpected)
                {
                    var actual = File.ReadAllBytes(candidate.FilePath);
                    if (!actual.AsSpan().SequenceEqual(candidate.AfterBytes))
                        throw new InvalidDataException($"人物编号写入复读失败：{Path.GetFileName(candidate.FilePath)}");
                }
            }, extraFiles);
        var summary = result.Saved
            ? $"人物编号调整完成：{changedPairs.Length} 个编号，{result.ChangedTables} 个文件；" + appearanceSummary
            : string.Join("；", result.Messages);
        return new PersonIdRemapApplyResult(result.Saved, result.ChangedTables, result.ChangedBytes, summary, result, appearanceSummary);
    }

    private string PrepareFile(TableDocument document, IDictionary<string, byte[]> before, IDictionary<string, byte[]> after)
    {
        var path = Path.GetFullPath(document.FilePath);
        if (!before.TryGetValue(path, out var bytes))
        {
            bytes = File.ReadAllBytes(path);
            before[path] = bytes;
            after[path] = (byte[])bytes.Clone();
        }
        return path;
    }

    private static int RowOffset(TableDocument document, int rowIndex)
        => checked((int)(document.Definition.DataOffset + (long)rowIndex * document.Definition.RowSize));
}
