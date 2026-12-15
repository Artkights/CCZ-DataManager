using System.Buffers.Binary;

namespace TerrainMapManager.Core;

/// <summary>
/// Hexzmap.e5 容器重建（目录项数可变）。算法与 LegacyHexRepair 的私有 Rebuild 一致：
/// 头部原样复制、目录逐项重写大端三元组、gap 原样保留、数据段按序紧排。
/// 追加段与旧版修复共用该实现，但校验规则各自独立。
/// </summary>
internal static class HexContainerRebuilder
{
    public static byte[] Rebuild(byte[] original, int entryCount, byte[] directoryGap, IReadOnlyList<byte[]> segments)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(directoryGap);
        ArgumentNullException.ThrowIfNull(segments);
        if (segments.Count != entryCount)
            throw new InvalidOperationException("Hexzmap 目录数量与数据段数量不一致。");

        var directoryEnd = HexContainerReader.DirectoryOffset + entryCount * HexContainerReader.DirectoryStride;
        var firstDataOffset = checked(directoryEnd + directoryGap.Length);
        var totalLength = checked(firstDataOffset + segments.Sum(segment => segment.Length));
        var output = new byte[totalLength];

        original.AsSpan(0, HexContainerReader.DirectoryOffset).CopyTo(output);
        directoryGap.CopyTo(output, directoryEnd);

        var dataOffset = firstDataOffset;
        for (var index = 0; index < segments.Count; index++)
        {
            var entryOffset = HexContainerReader.DirectoryOffset + index * HexContainerReader.DirectoryStride;
            WriteInt32BE(output, entryOffset, segments[index].Length);
            WriteInt32BE(output, entryOffset + 4, segments[index].Length);
            WriteInt32BE(output, entryOffset + 8, dataOffset);
            segments[index].CopyTo(output, dataOffset);
            dataOffset += segments[index].Length;
        }

        return output;
    }

    /// <summary>追加一段后复读校验：目录项 +1、旧段逐字节不变、新段结构合法、末段结束于文件尾。</summary>
    public static void ValidateAppend(byte[] output, byte[] original,
        IReadOnlyList<HexDirectoryEntry> entries, int width, int height)
    {
        var parsed = HexContainerReader.ParseDirectory(output);
        if (parsed.Count != entries.Count + 1)
            throw new InvalidOperationException(
                $"追加后目录项数应为 {entries.Count + 1}，实际 {parsed.Count}，已拒绝写入。");

        for (var index = 0; index < entries.Count; index++)
        {
            var old = entries[index];
            var now = parsed[index];
            if (now.SegmentLength != old.SegmentLength)
                throw new InvalidOperationException($"追加后 M{index:000} 段长被改动，已拒绝写入。");
            var oldBytes = original.AsSpan(old.FileOffset, old.SegmentLength);
            var newBytes = output.AsSpan(now.FileOffset, now.SegmentLength);
            if (!oldBytes.SequenceEqual(newBytes))
                throw new InvalidOperationException($"追加后 M{index:000} 地形数据被改动，已拒绝写入。");
        }

        var added = parsed[^1];
        var cellCount = checked(width * height);
        if (added.DecodedLength != cellCount + HexSegmentCodec.PrefixSize ||
            added.SegmentLength != added.DecodedLength)
            throw new InvalidOperationException("追加段长度与推导网格不一致，已拒绝写入。");
        if (width > 85 || height > 85 ||
            output[added.FileOffset] != checked((byte)(width * 3)) ||
            output[added.FileOffset + 1] != checked((byte)(height * 3)))
            throw new InvalidOperationException("追加段前缀尺寸不正确，已拒绝写入。");
        if (!output.AsSpan(added.FileOffset + HexSegmentCodec.PrefixSize, cellCount)
                .SequenceEqual(new byte[cellCount]))
            throw new InvalidOperationException("追加段地形格不是全 0（平原），已拒绝写入。");

        var last = parsed[^1];
        if (last.FileOffset + last.SegmentLength != output.Length)
            throw new InvalidOperationException("追加后最后一个数据段没有结束在文件末尾，已拒绝写入。");
    }

    public static void WriteInt32BE(byte[] bytes, int offset, int value)
        => BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(offset, 4), value);
}
