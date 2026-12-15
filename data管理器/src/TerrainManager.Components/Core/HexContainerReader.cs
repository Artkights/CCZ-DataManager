using System.Buffers.Binary;

namespace TerrainMapManager.Core;

/// <summary>Hexzmap.e5 目录项（0-based Index，= MapNumber）。对应 Ls12 索引表一条，3×uint32 大端。</summary>
public sealed record HexDirectoryEntry(
    int Index,
    int EntryOffset,
    int SegmentLength,
    int DecodedLength,
    int FileOffset)
{
    public bool IsUncompressed => SegmentLength == DecodedLength;
    public bool IsValid => SegmentLength > 0 && DecodedLength >= SegmentLength &&
                           FileOffset >= 0 && (long)FileOffset + SegmentLength <= int.MaxValue;
}

/// <summary>解析 Hexzmap.e5 的 Ls12 目录。图号 0-based，M001 对应 index 1（index 0 = M000）。</summary>
public static class HexContainerReader
{
    public const int DirectoryOffset = 0x110;
    public const int DirectoryStride = 12;

    public static IReadOnlyList<HexDirectoryEntry> ParseDirectory(byte[] fileBytes)
    {
        ArgumentNullException.ThrowIfNull(fileBytes);
        var entries = new List<HexDirectoryEntry>();
        if (fileBytes.Length < DirectoryOffset) return entries;

        var firstDataOffset = 0;
        for (var offset = DirectoryOffset; offset + DirectoryStride <= fileBytes.Length; offset += DirectoryStride)
        {
            if (firstDataOffset > 0 && offset >= firstDataOffset) break;

            var segmentLength = ReadInt32BE(fileBytes, offset);
            var decodedLength = ReadInt32BE(fileBytes, offset + 4);
            var fileOffset = ReadInt32BE(fileBytes, offset + 8);

            if (segmentLength == 0 && decodedLength == 0 && fileOffset == 0) break;

            var valid = segmentLength > 0 && decodedLength >= segmentLength &&
                        fileOffset >= 0 && (long)fileOffset + segmentLength <= fileBytes.Length;
            if (!valid) break;

            if (firstDataOffset == 0) firstDataOffset = fileOffset;

            entries.Add(new HexDirectoryEntry(
                entries.Count, offset, segmentLength, decodedLength, fileOffset));
        }

        return entries;
    }

    public static bool IsLsMagic(byte[] fileBytes)
    {
        if (fileBytes.Length < 4) return false;
        var magic = System.Text.Encoding.ASCII.GetString(fileBytes, 0, 4);
        return magic is "Ls12" or "Ls11" or "Ls10";
    }

    private static int ReadInt32BE(byte[] bytes, int offset)
        => BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset, 4));
}
