namespace TerrainMapManager.Core;

/// <summary>地形图段编解码：段 = [prefixW=gridW*3][prefixH=gridH*3][cells[w*h]]，每格 1 字节地形 ID。
/// prefix 的 ×3 编码已对照 HexzmapLayoutWriter.cs:194-195 实证。</summary>
public static class HexSegmentCodec
{
    public const int PrefixSize = 2;

    /// <summary>引擎地形格缓冲 0x640 = 1600 字节（知识库 0x44C1C2 条目）。</summary>
    public const int MaxCellCount = 1600;

    public enum HexSegmentLayout
    {
        Standard,          // DecodedLength = 宽×高 + 2
        LegacyRowAligned,  // 6.4 行对齐段：DecodedLength = 对齐行宽×高，尾部有填充
        LegacyTruncated,   // 6.4 行对齐段：DecodedLength = 宽×高，末尾少 2 字节
        Invalid,
    }

    /// <summary>行宽按 4 字节对齐（旧版 6.4 写入器口径）。</summary>
    public static int RowAlignedStride(int width) => (width + 3) / 4 * 4;

    /// <summary>按目录长度与 prefix 尺寸判定段布局。</summary>
    public static HexSegmentLayout ClassifySegmentLayout(int width, int height, int decodedLength)
    {
        if (width < 1 || height < 1) return HexSegmentLayout.Invalid;
        var cells = (long)width * height;
        if (cells > MaxCellCount) return HexSegmentLayout.Invalid;

        if (decodedLength == cells + PrefixSize) return HexSegmentLayout.Standard;

        var stride = RowAlignedStride(width);
        if (decodedLength == (long)stride * height)
            return decodedLength >= cells + PrefixSize
                ? HexSegmentLayout.LegacyRowAligned
                : HexSegmentLayout.LegacyTruncated;

        return HexSegmentLayout.Invalid;
    }

    /// <summary>读取未压缩段的 prefix 尺寸（/3 还原格数）。</summary>
    public static (int Width, int Height) ReadDimensions(byte[] fileBytes, HexDirectoryEntry entry)
    {
        if (entry.FileOffset < 0 || entry.FileOffset + PrefixSize > fileBytes.Length) return (0, 0);
        var rw = fileBytes[entry.FileOffset];
        var rh = fileBytes[entry.FileOffset + 1];
        if (rw == 0 || rh == 0 || rw % 3 != 0 || rh % 3 != 0) return (0, 0);
        return (rw / 3, rh / 3);
    }

    /// <summary>读取地形格（未压缩段）。返回 cells 与格首绝对偏移。</summary>
    public static (byte[] Cells, int DataOffset) ReadCells(byte[] fileBytes, HexDirectoryEntry entry, int width, int height)
    {
        var expected = checked(width * height);
        var dataOffset = checked(entry.FileOffset + PrefixSize);
        if (dataOffset < 0 || (long)dataOffset + expected > fileBytes.Length)
            throw new InvalidDataException($"Hexzmap 段 {entry.Index} 地形格读取越界。");
        var cells = fileBytes.AsSpan(dataOffset, expected).ToArray();
        return (cells, dataOffset);
    }

    /// <summary>构造完整段（用于校验/导出），prefix 按 ×3 写回。</summary>
    public static byte[] BuildSegment(int width, int height, byte[] cells)
    {
        if (width < 1 || height < 1 || width > 85 || height > 85 ||
            (long)width * height > MaxCellCount)
            throw new InvalidOperationException(
                $"地形图尺寸必须在 1 到 {MaxCellCount} 格之间，单边不超过 85。");
        if (cells.Length != checked(width * height))
            throw new InvalidOperationException($"地形格长度 {cells.Length} 与 {width}×{height} 不一致。");
        var segment = new byte[checked(PrefixSize + cells.Length)];
        segment[0] = checked((byte)(width * 3));
        segment[1] = checked((byte)(height * 3));
        cells.CopyTo(segment, PrefixSize);
        return segment;
    }
}
