using TerrainMapManager.Models;

namespace TerrainMapManager.Core;

/// <summary>旧版「行对齐但末尾少 2 字节」段的容器修复。
/// 只处理 LegacyTruncated：为每一段补 2 个平原格，重建目录偏移；其他段原样复制。
/// 修复前必须备份；若下一段头已被覆盖，仍修复当前段，但记录 DamagedNextMaps。</summary>
public sealed class LegacyHexRepair
{
    private const byte NewCellValue = 0; // 平原

    public sealed record RepairResult(
        byte[] Bytes,
        byte[] Original,
        int RepairedCount,
        int BytesAdded,
        IReadOnlyList<string> RepairedMapIds,
        IReadOnlyList<string> DamagedNextMaps);

    public sealed record WriteResult(RepairResult Repair, string BackupPath);

    public RepairResult Build(
        byte[] original, IReadOnlyList<HexDirectoryEntry> entries, IReadOnlyList<TerrainMapInfo> slots)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(slots);

        if (entries.Count == 0 || entries.Count != slots.Count)
            throw new InvalidOperationException("目录项数量与地形图列表不一致，无法修复。");
        if (original.Length < HexContainerReader.DirectoryOffset)
            throw new InvalidOperationException("Hexzmap.e5 过短，无法修复。");

        var directoryEnd = HexContainerReader.DirectoryOffset + entries.Count * HexContainerReader.DirectoryStride;
        var firstDataOffset = entries[0].FileOffset;
        if (firstDataOffset < directoryEnd)
            throw new InvalidOperationException("Hexzmap 目录与数据段重叠，无法修复。");

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (entry.Index != i || !entry.IsUncompressed ||
                entry.FileOffset < firstDataOffset ||
                (long)entry.FileOffset + entry.SegmentLength > original.Length)
                throw new InvalidOperationException($"Hexzmap 目录项 M{i:000} 不是可重建的未压缩段。");

            if (i > 0 && entries[i - 1].FileOffset + entries[i - 1].SegmentLength != entry.FileOffset)
                throw new InvalidOperationException($"Hexzmap 数据段 M{i - 1:000} 与 M{i:000} 不连续，无法修复。");
        }

        var last = entries[^1];
        if (last.FileOffset + last.SegmentLength != original.Length)
            throw new InvalidOperationException("Hexzmap 最后一个数据段没有结束在文件末尾，暂不支持结构修复。");

        var repairedIds = new List<string>();
        var damaged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var segments = new List<byte[]>(entries.Count);

        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            var slot = slots[i];
            var segment = original.AsSpan(entry.FileOffset, entry.SegmentLength).ToArray();

            if (slot.State == TerrainSlotState.LegacyTruncated)
            {
                var (w, h) = HexSegmentCodec.ReadDimensions(original, entry);
                var cells = w * h;
                if (w < 1 || h < 1 || entry.DecodedLength != cells ||
                    entry.SegmentLength != entry.DecodedLength)
                {
                    // 自身段头已被之前的保存覆盖，无法确定宽高；原样保留并报告。
                    damaged.Add(slot.MapId);
                    segments.Add(segment);
                    continue;
                }

                // 下一段头若已被之前的保存覆盖，仍继续修复当前段，但记录受损地图。
                if (i + 1 < entries.Count && !IsValidPrefix(original, entries[i + 1].FileOffset))
                    damaged.Add($"M{entries[i + 1].Index:000}");

                var grown = new byte[segment.Length + 2];
                segment.CopyTo(grown, 0);
                grown[^2] = NewCellValue;
                grown[^1] = NewCellValue;
                segment = grown;
                repairedIds.Add(slot.MapId);
            }

            segments.Add(segment);
        }

        var gap = original.AsSpan(directoryEnd, firstDataOffset - directoryEnd).ToArray();
        var output = Rebuild(original, entries.Count, gap, segments);

        Validate(output, original, entries, segments, repairedIds);
        return new RepairResult(
            output, original, repairedIds.Count, repairedIds.Count * 2, repairedIds, damaged.ToList());
    }

    public WriteResult WriteWithBackup(string hexPath, RepairResult repair, string notesRoot)
    {
        ArgumentNullException.ThrowIfNull(hexPath);
        ArgumentNullException.ThrowIfNull(repair);

        var backupDir = Path.Combine(notesRoot, "地形图管理器", "备份");
        Directory.CreateDirectory(backupDir);
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
        var backupPath = Path.Combine(backupDir, $"Hexzmap_{stamp}.e5");
        var suffix = 1;
        while (File.Exists(backupPath))
            backupPath = Path.Combine(backupDir, $"Hexzmap_{stamp}_{suffix++}.e5");

        File.WriteAllBytes(backupPath, repair.Original);

        var temp = hexPath + ".repair." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (!File.ReadAllBytes(hexPath).AsSpan().SequenceEqual(repair.Original))
                throw new InvalidOperationException("修复预览后 Hexzmap.e5 已被外部修改，请重新载入。");

            File.WriteAllBytes(temp, repair.Bytes);
            if (!File.ReadAllBytes(temp).AsSpan().SequenceEqual(repair.Bytes))
                throw new InvalidOperationException("修复临时文件复读校验失败。");

            File.Move(temp, hexPath, overwrite: true);
        }
        catch
        {
            try { File.WriteAllBytes(hexPath, repair.Original); } catch { /* ignore */ }
            throw;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* ignore */ }
        }

        return new WriteResult(repair, backupPath);
    }

    private static byte[] Rebuild(
        byte[] original, int entryCount, byte[] gapBytes, IReadOnlyList<byte[]> segments)
    {
        if (segments.Count != entryCount)
            throw new InvalidOperationException("Hexzmap 目录数量与数据段数量不一致。");

        var firstDataOffset = checked(
            HexContainerReader.DirectoryOffset + entryCount * HexContainerReader.DirectoryStride + gapBytes.Length);
        var totalLength = checked(firstDataOffset + segments.Sum(s => s.Length));
        var output = new byte[totalLength];

        original.AsSpan(0, HexContainerReader.DirectoryOffset).CopyTo(output);
        gapBytes.CopyTo(output, HexContainerReader.DirectoryOffset + entryCount * HexContainerReader.DirectoryStride);

        var dataOffset = firstDataOffset;
        for (var i = 0; i < segments.Count; i++)
        {
            var entryOffset = HexContainerReader.DirectoryOffset + i * HexContainerReader.DirectoryStride;
            WriteInt32BE(output, entryOffset, segments[i].Length);
            WriteInt32BE(output, entryOffset + 4, segments[i].Length);
            WriteInt32BE(output, entryOffset + 8, dataOffset);
            segments[i].CopyTo(output, dataOffset);
            dataOffset += segments[i].Length;
        }

        return output;
    }

    private static void Validate(
        byte[] output, byte[] original, IReadOnlyList<HexDirectoryEntry> entries,
        IReadOnlyList<byte[]> segments, IReadOnlyList<string> repairedIds)
    {
        var parsed = HexContainerReader.ParseDirectory(output);
        if (parsed.Count != entries.Count)
            throw new InvalidOperationException("修复后目录项数量不一致，已拒绝写入。");

        var repaired = new HashSet<string>(repairedIds, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < entries.Count; i++)
        {
            var old = entries[i];
            var now = parsed[i];
            var mapId = $"M{i:000}";
            if (repaired.Contains(mapId))
            {
                var (w, h) = HexSegmentCodec.ReadDimensions(output, now);
                if (HexSegmentCodec.ClassifySegmentLayout(w, h, now.DecodedLength) !=
                    HexSegmentCodec.HexSegmentLayout.Standard)
                    throw new InvalidOperationException($"修复后 {mapId} 仍不是标准段，已拒绝写入。");

                if (now.SegmentLength != old.SegmentLength + 2)
                    throw new InvalidOperationException($"修复后 {mapId} 段长不正确，已拒绝写入。");

                var oldBytes = original.AsSpan(old.FileOffset, old.SegmentLength);
                var newBytes = output.AsSpan(now.FileOffset, old.SegmentLength);
                if (!oldBytes.SequenceEqual(newBytes) ||
                    output[now.FileOffset + old.SegmentLength] != 0 ||
                    output[now.FileOffset + old.SegmentLength + 1] != 0)
                    throw new InvalidOperationException($"修复后 {mapId} 原格数据被改动，已拒绝写入。");
            }
            else
            {
                var oldBytes = original.AsSpan(old.FileOffset, old.SegmentLength);
                var newBytes = output.AsSpan(now.FileOffset, now.SegmentLength);
                if (!oldBytes.SequenceEqual(newBytes))
                    throw new InvalidOperationException($"修复后 {mapId} 的非目标段被改动，已拒绝写入。");
            }
        }

        var last = parsed[^1];
        if (last.FileOffset + last.SegmentLength != output.Length)
            throw new InvalidOperationException("修复后最后一个段没有结束在文件末尾，已拒绝写入。");
    }

    private static bool IsValidPrefix(byte[] bytes, int offset)
    {
        if (offset < 0 || offset + 2 > bytes.Length) return false;
        var rawW = bytes[offset];
        var rawH = bytes[offset + 1];
        if (rawW == 0 || rawH == 0 || rawW % 3 != 0 || rawH % 3 != 0) return false;
        var w = rawW / 3;
        var h = rawH / 3;
        return w > 0 && h > 0 && (long)w * h <= HexSegmentCodec.MaxCellCount;
    }

    private static void WriteInt32BE(byte[] bytes, int offset, int value)
    {
        bytes[offset] = (byte)(value >> 24);
        bytes[offset + 1] = (byte)(value >> 16);
        bytes[offset + 2] = (byte)(value >> 8);
        bytes[offset + 3] = (byte)value;
    }
}
