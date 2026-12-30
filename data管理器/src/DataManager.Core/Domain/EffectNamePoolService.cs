using System.Globalization;
using System.Text;
using DataManager.Core.Binary;
using DataManager.Core.Editing;
using DataManager.Core.Scanner;

namespace DataManager.Core.Domain;

public enum EffectNameChannel
{
    PersonalJob,
    Item
}

public enum EffectNameStorageKind
{
    FixedExeSlotPool,
    LegacyNullSeparatedExePool
}

/// <summary>
/// Reads the native effect-name pools without treating their bytes as an
/// ordinary fixed DataTable.  The 6.5 item pool is a packed, null-separated
/// GBK segment while the 6.6 item pool and the personal/job pool are fixed
/// 16-byte slots.  The raw bytes and evidence are returned with every slot so
/// callers can show why a value is read-only.
/// </summary>
public sealed class EffectNamePoolService
{
    public const long PersonalJobOffset = 0x9E800;
    public const long PersonalJobOffset64 = 0xD0D60;
    public const int PersonalJobCount64 = 180;
    public const long ItemFixedOffset66 = 0x9D9A0;
    public const int FixedSlotSize = 16;
    public const int FixedMaxNameBytes = 15;

    public IReadOnlyList<EffectNameSlot> Read(ProjectWorkspace workspace, EffectNameChannel channel)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (string.IsNullOrWhiteSpace(workspace.RootPath)) return Array.Empty<EffectNameSlot>();
        if (channel == EffectNameChannel.PersonalJob)
        {
            var definition = workspace.Definitions.FirstOrDefault(table => table.Key == "effect-names");
            var is64 = Is64(workspace);
            if (is64 && definition?.Capability == Models.TableCapability.Unavailable)
                return Array.Empty<EffectNameSlot>();
            var fallbackOffset = is64 ? PersonalJobOffset64 : PersonalJobOffset;
            var fallbackCount = is64 ? PersonalJobCount64 : 255;
            var slots = ReadFixed(workspace, 0,
                definition is { RowCount: > 0 } ? definition.RowCount : fallbackCount,
                definition is { DataOffset: > 0 } ? definition.DataOffset : fallbackOffset,
                "人物/兵种特效名称",
                definition?.CapabilityEvidence ?? "6.5/6.6 Ekd5.exe 固定 16 字节名称池",
                suffixSlot: true);
            // The physical effect-names column is 16 bytes wide and decodes up to
            // the first NUL; it must not replace the 15-byte slot name when
            // +0x0F carries a suffix code. The table is read-only in all profiles,
            // so this override only matters if a future layout makes it writable.
            if (definition?.IsWriteSupported == true &&
                workspace.Documents.TryGetValue("effect-names", out var document))
                return slots.Select(slot => slot with { IsWritable = true,
                    Name = slot.SlotIndex < document.Data.Rows.Count ? Convert.ToString(document.Data.Rows[slot.SlotIndex]["名称"], CultureInfo.InvariantCulture) ?? slot.Name : slot.Name }).ToArray();
            return slots;
        }
        return Is66(workspace)
                ? ReadFixed66(workspace)
                : ReadLegacyItems(workspace);
    }

    /// <summary>
    /// The 6.6 item pool geometry is profile-driven so derivative engines whose
    /// name pool moved (and the 山贼/复刻 6.6 family with different sentinel names)
    /// still read and rename the same physical slots.
    /// </summary>
    private static IReadOnlyList<EffectNameSlot> ReadFixed66(ProjectWorkspace workspace)
    {
        var definition = workspace.Definitions.FirstOrDefault(table => table.Key == "item-effect-names-66");
        var beginId = definition is { RowCount: > 0 } ? definition.BeginId : 0x1A;
        var count = definition is { RowCount: > 0 } ? definition.RowCount : 0xE6;
        var offset = definition is { DataOffset: > 0 } ? definition.DataOffset : ItemFixedOffset66;
        var evidence = definition?.CapabilityEvidence ?? "6.6 Ekd5.exe +0x9D9A0，230 个 16 字节槽";
        return ReadFixed(workspace, beginId, count, offset, "装备特效名称", evidence);
    }

    public IReadOnlyDictionary<int, string> BuildLookup(ProjectWorkspace workspace, EffectNameChannel channel)
        => Read(workspace, channel)
            .Where(slot => !string.IsNullOrWhiteSpace(slot.Name))
            .GroupBy(slot => slot.EffectId)
            .ToDictionary(group => group.Key,
                group => string.Join(" / ", group.Select(slot => slot.Name).Distinct(StringComparer.CurrentCulture)),
                EqualityComparer<int>.Default);

    public bool TryGetName(ProjectWorkspace workspace, EffectNameChannel channel, int effectId, out string name)
    {
        name = BuildLookup(workspace, channel).GetValueOrDefault(effectId, string.Empty);
        return !string.IsNullOrWhiteSpace(name);
    }

    private static IReadOnlyList<EffectNameSlot> ReadFixed(ProjectWorkspace workspace, int beginId, int count,
        long offset, string displayName, string evidence, bool suffixSlot = false)
    {
        var path = ProjectFileLocator.Resolve(workspace.RootPath, "Ekd5.exe");
        if (!File.Exists(path)) return Array.Empty<EffectNameSlot>();
        var bytes = File.ReadAllBytes(path);
        if (offset < 0 || offset + (long)count * FixedSlotSize > bytes.LongLength) return Array.Empty<EffectNameSlot>();
        var result = new List<EffectNameSlot>(count);
        for (var index = 0; index < count; index++)
        {
            var fileOffset = checked(offset + index * (long)FixedSlotSize);
            var raw = bytes.AsSpan(checked((int)fileOffset), FixedSlotSize).ToArray();
            result.Add(new EffectNameSlot(
                beginId + index,
                index,
                displayName,
                EffectNameStorageKind.FixedExeSlotPool,
                path,
                fileOffset,
                raw,
                suffixSlot
                    ? EngineEffectSlotRules.DecodeName(raw)
                    : EncodingService.DecodeFixedStringPreservingInvalidBytes(raw),
                false,
                evidence));
        }
        return result;
    }

    private static IReadOnlyList<EffectNameSlot> ReadLegacyItems(ProjectWorkspace workspace)
    {
        var result = new List<EffectNameSlot>();
        foreach ((string key, int beginId) in new[] { ("item-effect-names-low", 0x1A), ("item-effect-names-high", 0x58) })
        {
            var definition = workspace.Definitions.FirstOrDefault(item => item.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (definition == null) continue;
            var path = ProjectFileLocator.Resolve(workspace.RootPath, definition.FileName);
            if (!File.Exists(path) || definition.DataOffset < 0 || definition.EndOffsetExclusive > new FileInfo(path).Length) continue;
            var bytes = File.ReadAllBytes(path);
            var segment = bytes.AsSpan(checked((int)definition.DataOffset), checked(definition.RowSize * definition.RowCount)).ToArray();
            var parsed = SplitLegacySlots(segment, key.EndsWith("low", StringComparison.OrdinalIgnoreCase) ? 62 : 40);
            for (var slot = 0; slot < parsed.Count; slot++)
            {
                var native = parsed[slot];
                result.Add(new EffectNameSlot(
                    beginId + slot,
                    slot,
                    "装备特效名称",
                    EffectNameStorageKind.LegacyNullSeparatedExePool,
                    path,
                    definition.DataOffset + native.Offset,
                    native.Raw,
                    EncodingService.DecodeFixedStringPreservingInvalidBytes(native.Raw.AsSpan(0, native.NameLength)),
                    false,
                    "6.5 Ekd5.exe GBK 变长名称池；物理表只读，保留槽尾/分隔符"));
            }
        }

        // 6.4/6.5 extended fixed-slot item effect pool (0x80-0xFE).
        // The native name lookup is routed to file 0x9D9A0 for normalized
        // ids >= 0x66; keep the same 16-byte fixed-slot format as 6.6 so the
        // existing editor can read the extension without moving legacy slots.
        var extension = workspace.Definitions.FirstOrDefault(item => item.Key.Equals("item-effect-names-ext", StringComparison.OrdinalIgnoreCase));
        if (Is64(workspace) && TransformManager.App.GameBase.HasExtendedNames64(
            new TransformManager.App.PeFile(ProjectFileLocator.Resolve(workspace.RootPath, "Ekd5.exe"))))
        {
            result.AddRange(ReadFixed(workspace, 0x80, 127, 0x9D9A0, "装备特效名称（扩展）",
                "6.4 扩展名称查表入口及固定槽已验证").Select(slot => slot with { IsWritable = slot.OriginalBytes.Contains((byte)0) &&
                    (slot.EffectId != 0xFE || !HasLegacyGrowthCode(slot.OriginalBytes)) }));
        }
        else if (extension is { RowCount: > 0, RowSize: 16, DataOffset: >= 0 })
        {
            result.AddRange(ReadFixed(workspace, 0x80, extension.RowCount, extension.DataOffset,
                "装备特效名称（扩展）", "6.4/6.5 扩展固定 16 字节名称池 0x80-0xFE", false));
        }
        return result;
    }

    // An early growth block could start at the first NUL of the last name.
    // A name write must not overwrite that live code before migration.
    private static bool HasLegacyGrowthCode(ReadOnlySpan<byte> slot) =>
        slot.IndexOf(new byte[] { 0x0F,0xB6,0xD2,0x80,0x78,0xFE }) >= 0 ||
        slot.IndexOf(new byte[] { 0x55,0x8B,0xEC,0x8B,0x45,0x08 }) >= 0;

    /// <summary>Validates a logical rename against the target native slot without writing any file.</summary>
    public EffectNameWritePreview PreviewItemName(ProjectWorkspace workspace, int effectId, string? newName)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (effectId < 0) throw new ArgumentOutOfRangeException(nameof(effectId));
        if (newName == null || newName.Contains('\0'))
            throw new InvalidOperationException("名称不能为 null 或包含零结束字符。");
        var slot = Read(workspace, EffectNameChannel.Item).FirstOrDefault(item => item.EffectId == effectId)
            ?? throw new InvalidOperationException($"没有找到装备特效 {effectId} 的原生名称槽。");
        var current = File.ReadAllBytes(slot.FilePath);
        var output = (byte[])current.Clone();
        if (slot.StorageKind == EffectNameStorageKind.FixedExeSlotPool)
        {
            if (Is64(workspace))
            {
                if (!slot.IsWritable || effectId is < 0x80 or > 0xFE ||
                    slot.FileOffset != 0x9D9A0 + (effectId - 0x80) * 16 ||
                    !TransformManager.App.GameBase.HasExtendedNames64(new TransformManager.App.PeFile(slot.FilePath, current)) ||
                    !current.AsSpan((int)slot.FileOffset, 16).SequenceEqual(slot.OriginalBytes))
                    throw new InvalidDataException("6.4 扩展名称槽校验失败，请重新扫描。");
            }
            else ValidateFixedItemPool66(workspace, current);
            var next = EncodeFixedPreservingTail(slot.OriginalBytes, newName);
            next.CopyTo(output, checked((int)slot.FileOffset));
        }
        else
        {
            if (string.IsNullOrWhiteSpace(newName))
                throw new InvalidOperationException("6.5 变长名称池不能写入空名称，否则后续名称的逻辑 ID 会前移。");
            var encoded = StrictGbk.GetBytes(newName);
            if (encoded.Length >= slot.OriginalBytes.Length)
                throw new InvalidOperationException($"名称超过本槽含零填充的容量 {slot.OriginalBytes.Length - 1} 字节；不能移动后续名称或非零保留区。");
            // Native code can reference individual strings by address. Keep every
            // other slot and the suffix at its original offset, consuming only
            // this slot's own trailing zero padding when the name grows.
            var next = new byte[slot.OriginalBytes.Length];
            encoded.CopyTo(next, 0);
            next.CopyTo(output, checked((int)slot.FileOffset));
        }

        // Use the same lossless decoder as the physical table before writing.
        var nativeBytes = output.AsSpan(checked((int)slot.FileOffset), slot.OriginalBytes.Length);
        if (!EncodingService.DecodeFixedString(nativeBytes).Equals(newName, StringComparison.Ordinal))
            throw new InvalidOperationException("名称不能按原始 GBK 字节无损复读。");

        return new EffectNameWritePreview(slot, newName, current, output,
            HashService.Sha256(current), HashService.Sha256(output));
    }

    public EffectNameWriteResult WriteItemName(ProjectWorkspace workspace, int effectId, string? newName)
    {
        var preview = PreviewItemName(workspace, effectId, newName);
        var (slot, normalizedName, current, output, beforeHash, afterHash) = preview;
        if (beforeHash.Equals(afterHash, StringComparison.OrdinalIgnoreCase))
            return new EffectNameWriteResult(slot.FilePath, effectId, slot.Name, normalizedName, 0, beforeHash, afterHash);
        var result = new WorkspaceBinaryTransaction().Commit(workspace, $"修改装备特效 {effectId} 名称",
            [new WorkspaceBinaryCandidate(slot.FilePath, current, output, "宝物设定")], () =>
        {
            var reread = Read(workspace, EffectNameChannel.Item).FirstOrDefault(item => item.EffectId == effectId);
            if (reread == null || !string.Equals(reread.Name, normalizedName, StringComparison.Ordinal))
                throw new InvalidDataException("装备特效名称写入后复读不一致。");
        });
        if (!result.Saved) throw new InvalidOperationException(string.Join(Environment.NewLine, result.Messages));
        return new EffectNameWriteResult(slot.FilePath, effectId, slot.Name, normalizedName,
            CountChangedBytes(current, output), beforeHash, afterHash);
    }

    private static Encoding StrictGbk => Encoding.GetEncoding(EncodingService.GameEncoding.CodePage,
        EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

    private static byte[] EncodeFixedPreservingTail(byte[] original, string? value)
        => EncodingService.EncodeFixedStringPreservingTail(value, original,
            new(original.Length, Math.Min(FixedMaxNameBytes, original.Length - 1), true,
                "装备特效固定槽保留 NUL 及非零尾部参数。"));

    private static List<(int Offset, int NameLength, byte[] Raw)> SplitLegacySlots(byte[] segment, int maximumCount)
    {
        var result = new List<(int Offset, int NameLength, byte[] Raw)>();
        var start = 0;
        while (start < segment.Length && result.Count < maximumCount)
        {
            while (start < segment.Length && segment[start] == 0) start++;
            if (start == segment.Length) break;
            var end = Array.IndexOf(segment, (byte)0, start);
            if (end < 0) break;
            var nextStart = end + 1;
            while (nextStart < segment.Length && segment[nextStart] == 0) nextStart++;
            result.Add((start, end - start, segment.AsSpan(start, nextStart - start).ToArray()));
            start = nextStart;
        }
        return result;
    }

    private static void ValidateFixedItemPool66(ProjectWorkspace workspace, byte[] current)
    {
        if (!Is66(workspace)) throw new InvalidOperationException("固定装备特效名称槽仅适用于 6.6。");
        var definition = workspace.Definitions.FirstOrDefault(table => table.Key == "item-effect-names-66");
        var count = definition is { RowCount: > 0 } ? definition.RowCount : 0xE6;
        var offset = definition is { DataOffset: > 0 } ? definition.DataOffset : ItemFixedOffset66;
        var end = checked((int)offset + count * FixedSlotSize);
        if (current.Length < end) throw new InvalidDataException("6.6 装备特效名称池越界。");
        var snapshots = new List<byte[]> { current };
        snapshots.AddRange(workspace.Documents.Values.Where(document => Path.GetFileName(document.FilePath).Equals("Ekd5.exe", StringComparison.OrdinalIgnoreCase))
            .Select(document => document.OriginalFileBytes).Take(1));
        if (snapshots.Any(bytes => HasFixedItemSentinels(bytes, offset, count))) return;

        // Names are user editable. Reconstruct a prior checked snapshot from our
        // own saved deltas so renaming the sentinel slots never locks the pool.
        var prior = current.ToArray();
        foreach (var metadata in workspace.GetHistoryMetadata().Where(entry => entry.Status == DataManager.Core.Models.HistoryStatus.Active)
                     .OrderByDescending(entry => entry.CreatedAt))
        {
            var hash = HashService.Sha256(prior);
            if (!metadata.Files.Any(file => Path.GetFileName(file.RelativePath).Equals("Ekd5.exe", StringComparison.OrdinalIgnoreCase) &&
                file.AfterHash.Equals(hash, StringComparison.OrdinalIgnoreCase))) continue;
            var entry = workspace.History.LoadOperation(workspace.RootPath, metadata.OperationId);
            foreach (var file in entry.Files.Where(file => Path.GetFileName(file.RelativePath).Equals("Ekd5.exe", StringComparison.OrdinalIgnoreCase)))
            {
                if (!HashService.Sha256(prior).Equals(file.AfterHash, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var chunk in file.Chunks) chunk.OldBytes.CopyTo(prior, checked((int)chunk.Offset));
                if (!HashService.Sha256(prior).Equals(file.BeforeHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("名称池历史快照 SHA-256 不一致。");
                if (HasFixedItemSentinels(prior, offset, count)) return;
            }
        }

        // A mod may already have custom sentinel names before first opening.
        // Require structural proof across the entire fixed-slot pool in that case.
        var nonEmpty = 0;
        for (var index = 0; index < count; index++)
        {
            var bytes = current.AsSpan(checked((int)offset + index * FixedSlotSize), FixedSlotSize);
            var terminator = bytes.IndexOf((byte)0);
            if (terminator < 0) throw new InvalidDataException($"6.6 名称槽 {index} 缺少结束字节，哨兵与结构均未通过。");
            if (terminator == 0) continue;
            var name = StrictGbk.GetString(bytes[..terminator]);
            if (name.Any(char.IsControl)) throw new InvalidDataException($"6.6 名称槽 {index} 含控制字符，布局证据不足。");
            nonEmpty++;
        }
        if (nonEmpty < 40) throw new InvalidDataException("6.6 装备特效名称池哨兵不匹配，且有效名称槽不足以确认结构。");
    }

    private static bool HasFixedItemSentinels(byte[] bytes, long offset, int count)
    {
        // The official 6.6 pool and the common 山贼/复刻 6.6 derivative use
        // different first slots; both are valid fixed-slot pools of the same
        // geometry. Matching either set proves the table, not just the names.
        var candidates = new[]
        {
            new[] { (Index: 0, Name: "恢复HP和状态"), (Index: 28, Name: "引导攻击"), (Index: 56, Name: "回复周围HP状态"), (Index: 72, Name: "策略连击") },
            new[] { (Index: 0, Name: "横戈跃马"), (Index: 1, Name: "深谋远虑"), (Index: 28, Name: "引导攻击"), (Index: 72, Name: "策略连击") }
        };
        return candidates.Any(group => group.All(item => item.Index < count &&
            bytes.Length >= offset + (long)(item.Index + 1) * FixedSlotSize &&
            EncodingService.DecodeFixedString(bytes.AsSpan(checked((int)(offset + item.Index * FixedSlotSize)), FixedSlotSize)) == item.Name));
    }

    private static int CountChangedBytes(byte[] before, byte[] after)
        => before.Zip(after).Count(pair => pair.First != pair.Second);

    private static bool Is64(ProjectWorkspace workspace)
        => workspace.ActiveProfile.ProfileId.Equals("ccz-6.4", StringComparison.OrdinalIgnoreCase) ||
           workspace.ActiveProfile.Profile.Version.StartsWith("6.4", StringComparison.Ordinal);

    private static bool Is66(ProjectWorkspace workspace)
        => workspace.ActiveProfile.ProfileId.Equals("ccz-6.6", StringComparison.OrdinalIgnoreCase) ||
           workspace.ActiveProfile.Profile.Version.StartsWith("6.6", StringComparison.Ordinal);
}

public sealed record EffectNameSlot(
    int EffectId,
    int SlotIndex,
    string DisplayName,
    EffectNameStorageKind StorageKind,
    string FilePath,
    long FileOffset,
    byte[] OriginalBytes,
    string Name,
    bool IsWritable,
    string Evidence)
{
    public string Source => $"{Path.GetFileName(FilePath)}+0x{FileOffset:X}";
    public int GbkByteLength => OriginalBytes.AsSpan().IndexOf((byte)0) is var end && end >= 0 ? end : OriginalBytes.Length;
    public string IdDisplay => $"{EffectId.ToString(CultureInfo.InvariantCulture)}：{Name}";
}

public sealed record EffectNameWriteResult(
    string FilePath,
    int EffectId,
    string OldName,
    string NewName,
    int ChangedBytes,
    string BeforeSha256,
    string AfterSha256);

public sealed record EffectNameWritePreview(
    EffectNameSlot Slot,
    string NewName,
    byte[] BeforeBytes,
    byte[] AfterBytes,
    string BeforeSha256,
    string AfterSha256);
