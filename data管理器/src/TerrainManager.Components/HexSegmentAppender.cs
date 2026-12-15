using TerrainMapManager.Core;

namespace TerrainMapManager.App;

/// <summary>
/// 在 Hexzmap.e5 末尾追加一段地形（全 0 = 平原），用于“有底图但无地形槽”的孤儿修复。
/// 目录尾部 gap 足够时原地扩展索引（数据零移动，文件只增长 段长）；
/// gap 不足时整容器重建（数据整体右移 12 字节）。
/// </summary>
public sealed class HexSegmentAppender
{
    public sealed record Plan(
        byte[] Output,
        int NewIndex,
        string NewMapId,
        int GridWidth,
        int GridHeight,
        int SegmentLength,
        int FileGrowth,
        bool DirectoryExpandedInPlace);

    public Plan Build(byte[] original, IReadOnlyList<HexDirectoryEntry> entries, int gridWidth, int gridHeight)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(entries);

        if (original.Length < HexContainerReader.DirectoryOffset)
            throw new InvalidOperationException("Hexzmap.e5 过短，无法追加地形段。");
        if (entries.Count == 0)
            throw new InvalidOperationException("Hexzmap.e5 目录为空，追加段需要至少一个可信目录项作为锚点。");

        var directoryEnd = HexContainerReader.DirectoryOffset + entries.Count * HexContainerReader.DirectoryStride;
        var firstDataOffset = entries[0].FileOffset;
        if (firstDataOffset < directoryEnd)
            throw new InvalidOperationException("Hexzmap 目录与数据段重叠，无法追加。");

        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            if (entry.Index != index || !entry.IsUncompressed ||
                entry.FileOffset < firstDataOffset ||
                (long)entry.FileOffset + entry.SegmentLength > original.Length)
                throw new InvalidOperationException($"Hexzmap 目录项 M{index:000} 不是可重建的未压缩段，无法追加。");

            if (index > 0 && entries[index - 1].FileOffset + entries[index - 1].SegmentLength != entry.FileOffset)
                throw new InvalidOperationException(
                    $"Hexzmap 数据段 M{index - 1:000} 与 M{index:000} 不连续，无法追加。");
        }

        var last = entries[^1];
        if (last.FileOffset + last.SegmentLength != original.Length)
            throw new InvalidOperationException("Hexzmap 最后一个数据段没有结束在文件末尾，暂不支持追加。");

        if (gridWidth < 1 || gridHeight < 1 || gridWidth > 85 || gridHeight > 85 ||
            (long)gridWidth * gridHeight > HexSegmentCodec.MaxCellCount)
            throw new InvalidOperationException(
                $"地形网格 {gridWidth}×{gridHeight} 非法（单边 1–85，总格数不超过 {HexSegmentCodec.MaxCellCount}）。");

        var segment = HexSegmentCodec.BuildSegment(gridWidth, gridHeight, new byte[checked(gridWidth * gridHeight)]);
        var gap = firstDataOffset - directoryEnd;

        byte[] output;
        bool expandedInPlace;
        if (gap >= HexContainerReader.DirectoryStride)
        {
            expandedInPlace = true;
            output = new byte[checked(original.Length + segment.Length)];
            original.CopyTo(output, 0);

            // 新目录项写入 gap 头部；gap 余下部分清零，保证目录解析在此处停止。
            HexContainerRebuilder.WriteInt32BE(output, directoryEnd, segment.Length);
            HexContainerRebuilder.WriteInt32BE(output, directoryEnd + 4, segment.Length);
            HexContainerRebuilder.WriteInt32BE(output, directoryEnd + 8, original.Length);
            output.AsSpan(directoryEnd + HexContainerReader.DirectoryStride, gap - HexContainerReader.DirectoryStride).Clear();

            segment.CopyTo(output, original.Length);
        }
        else
        {
            expandedInPlace = false;
            var segments = new List<byte[]>(entries.Count + 1);
            foreach (var entry in entries)
                segments.Add(original.AsSpan(entry.FileOffset, entry.SegmentLength).ToArray());
            segments.Add(segment);

            var gapBytes = original.AsSpan(directoryEnd, gap).ToArray();
            output = HexContainerRebuilder.Rebuild(original, entries.Count + 1, gapBytes, segments);
        }

        HexContainerRebuilder.ValidateAppend(output, original, entries, gridWidth, gridHeight);

        var newIndex = entries.Count;
        return new Plan(output, newIndex, $"M{newIndex:000}", gridWidth, gridHeight,
            segment.Length, output.Length - original.Length, expandedInPlace);
    }
}
