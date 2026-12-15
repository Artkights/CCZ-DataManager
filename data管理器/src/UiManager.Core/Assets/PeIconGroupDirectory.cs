using System.Buffers.Binary;

namespace UiManager.Core.Assets;

/// <summary>RT_GROUP_ICON / RT_GROUP_CURSOR 的一条目录项（14 字节）。</summary>
public readonly record struct PeIconGroupEntry(
    int Width, int Height, int ColorCount, int Reserved, int Planes,
    int BitCount, int BytesInRes, int ImageId)
{
    public string SizeText => $"{Width}×{Height}";
}

/// <summary>
/// 图标/指针组目录（Resource Hacker 在替换图标时会同步这里，否则 Explorer 与游戏
/// 选图仍按旧尺寸/旧字节数，表现为花屏或仍加载旧图）。
/// 结构：WORD reserved、WORD type(1=icon,2=cursor)、WORD count，随后 count×14 字节。
/// 宽/高字节为 0 表示 256。
/// </summary>
public static class PeIconGroupDirectory
{
    public const int EntrySize = 14;

    public static IReadOnlyList<PeIconGroupEntry> Read(byte[] data, bool cursor)
    {
        if (data.Length < 6) return Array.Empty<PeIconGroupEntry>();
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4));
        var list = new List<PeIconGroupEntry>(Math.Max(0, count));
        for (int i = 0; i < count; i++)
        {
            int at = 6 + i * EntrySize;
            if (at + EntrySize > data.Length) break;
            int w = data[at] == 0 ? 256 : data[at];
            int h = data[at + 1] == 0 ? 256 : data[at + 1];
            list.Add(new PeIconGroupEntry(
                w, h,
                data[at + 2], data[at + 3],
                BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at + 4)),
                BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at + 6)),
                (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 8)),
                BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at + 12))));
        }
        return list;
    }

    /// <summary>按图像 ID 更新目录项（尺寸/位深/字节数），保持条目数与总长度不变。</summary>
    public static byte[]? UpdateEntry(byte[] data, int imageId, int width, int height, int bitCount,
        int byteLength)
    {
        if (data.Length < 6) return null;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4));
        for (int i = 0; i < count; i++)
        {
            int at = 6 + i * EntrySize;
            if (at + EntrySize > data.Length) return null;
            int id = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at + 12));
            if (id != imageId) continue;

            var copy = (byte[])data.Clone();
            copy[at] = (byte)(width is >= 256 or <= 0 ? 0 : width);
            copy[at + 1] = (byte)(height is >= 256 or <= 0 ? 0 : height);
            copy[at + 2] = 0; // 32bpp 图标无调色板，颜色数写 0
            BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(at + 6), (ushort)bitCount);
            BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(at + 8), (uint)byteLength);
            return copy;
        }
        return null;
    }

    public static int? FindGroupContaining(byte[] data, int imageId)
    {
        foreach (var entry in Read(data, cursor: false))
            if (entry.ImageId == imageId) return entry.ImageId;
        return null;
    }
}