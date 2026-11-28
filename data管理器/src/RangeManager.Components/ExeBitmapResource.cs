using System.Buffers.Binary;

namespace RangeManager.App;

/// <summary>One numeric RT_BITMAP resource leaf.</summary>
public sealed record ExeResourceEntry(
    int TypeId,
    int NameId,
    int LangId,
    int DataEntryFileOffset,
    uint DataRva,
    int Size,
    int DataFileOffset);

/// <summary>Decoded BITMAPINFOHEADER view of a persisted RT_BITMAP.</summary>
public sealed record ExeBitmapInfo(
    ExeResourceEntry Entry,
    int Width,
    int Height,
    int BitCount,
    int Compression,
    int ClrUsed,
    int PaletteEntries,
    int PixelOffset)
{
    public int Stride => BitCount switch
    {
        8 => (Width + 3) / 4 * 4,
        24 => (Width * 3 + 3) / 4 * 4,
        _ => 0
    };
    public int PaletteOffset => Entry.DataFileOffset + 40;
    public bool IsSupported => BitCount is 8 or 24 && Compression == 0 && Width > 0 && Height > 0;
}

/// <summary>
/// Minimal numeric RT_BITMAP reader for Ekd5.exe. It deliberately resolves
/// data entries through the PE section table instead of assuming the data
/// lives inside .rsrc, so blocks relocated to a dedicated section still read.
/// </summary>
public static class ExeBitmapResource
{
    public const int TypeBitmap = 2;

    public static IReadOnlyList<ExeResourceEntry> Enumerate(PeFile exe)
    {
        var section = exe.Sections.FirstOrDefault(item => item.Name == ".rsrc");
        if (section == null) return [];
        var rows = new List<ExeResourceEntry>();
        Walk(exe, (int)section.RawOffset, 0, [], rows);
        return rows;
    }

    private static void Walk(PeFile exe, int resourceBase, int directoryOffset,
        List<int> path, List<ExeResourceEntry> rows)
    {
        byte[] bytes = exe.Bytes;
        int named = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(resourceBase + directoryOffset + 12));
        int ids = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(resourceBase + directoryOffset + 14));
        for (int i = 0; i < named + ids; i++)
        {
            int entryOffset = resourceBase + directoryOffset + 16 + i * 8;
            uint nameField = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(entryOffset));
            uint offsetField = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(entryOffset + 4));
            if ((nameField & 0x80000000) != 0) continue; // Named resources are not our target.
            int id = (int)nameField;
            var childPath = new List<int>(path) { id };
            if ((offsetField & 0x80000000) != 0)
            {
                Walk(exe, resourceBase, (int)(offsetField & 0x7FFFFFFF), childPath, rows);
                continue;
            }
            if (childPath.Count != 3) continue;
            int dataEntry = resourceBase + (int)offsetField;
            uint rva = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(dataEntry));
            int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(dataEntry + 4));
            if (!exe.TryVaToOffset(exe.ImageBase + rva, out int dataOffset)) continue;
            rows.Add(new ExeResourceEntry(childPath[0], childPath[1], childPath[2],
                dataEntry, rva, size, dataOffset));
        }
    }

    public static ExeResourceEntry? Find(PeFile exe, int id, int typeId = TypeBitmap)
    {
        var matches = Enumerate(exe)
            .Where(item => item.TypeId == typeId && item.NameId == id)
            .ToList();
        return matches.FirstOrDefault(item => item.LangId == 2052) ?? matches.FirstOrDefault();
    }

    public static ExeBitmapInfo? Read(PeFile exe, int id, out string error)
    {
        error = "";
        var entry = Find(exe, id);
        if (entry == null)
        {
            error = $"找不到 RT_BITMAP {id}";
            return null;
        }
        if (entry.Size < 40 || entry.DataFileOffset + 40 > exe.Bytes.Length)
        {
            error = $"RT_BITMAP {id} 数据越界";
            return null;
        }
        uint headerSize = BinaryPrimitives.ReadUInt32LittleEndian(exe.Bytes.AsSpan(entry.DataFileOffset));
        if (headerSize < 40)
        {
            error = $"RT_BITMAP {id} 头长度 {headerSize} 无效";
            return null;
        }
        int width = BinaryPrimitives.ReadInt32LittleEndian(exe.Bytes.AsSpan(entry.DataFileOffset + 4));
        int height = BinaryPrimitives.ReadInt32LittleEndian(exe.Bytes.AsSpan(entry.DataFileOffset + 8));
        int planes = BinaryPrimitives.ReadUInt16LittleEndian(exe.Bytes.AsSpan(entry.DataFileOffset + 12));
        int bitCount = BinaryPrimitives.ReadUInt16LittleEndian(exe.Bytes.AsSpan(entry.DataFileOffset + 14));
        int compression = (int)BinaryPrimitives.ReadUInt32LittleEndian(exe.Bytes.AsSpan(entry.DataFileOffset + 16));
        int clrUsed = (int)BinaryPrimitives.ReadUInt32LittleEndian(exe.Bytes.AsSpan(entry.DataFileOffset + 32));
        if (planes != 1 || width <= 0 || height <= 0 || width > 1024 || height > 1024)
        {
            error = $"RT_BITMAP {id} 尺寸/平面数无效（{width}x{height}, planes={planes}）";
            return null;
        }
        int palette = clrUsed != 0 ? clrUsed : bitCount <= 8 ? 1 << bitCount : 0;
        int pixelOffset = entry.DataFileOffset + 40 + palette * 4;
        if (pixelOffset > entry.DataFileOffset + entry.Size)
        {
            error = $"RT_BITMAP {id} 调色板越界";
            return null;
        }
        return new ExeBitmapInfo(entry, width, height, bitCount, compression, clrUsed, palette, pixelOffset);
    }

    /// <summary>Copy of the complete raw resource payload (header + palette + pixels).</summary>
    public static byte[]? ReadRaw(PeFile exe, int id)
    {
        var entry = Find(exe, id);
        if (entry == null || entry.DataFileOffset < 0 || entry.DataFileOffset + entry.Size > exe.Bytes.Length)
            return null;
        return exe.Bytes.AsSpan(entry.DataFileOffset, entry.Size).ToArray();
    }

    public static bool TryGetPixel(byte[] image, ExeBitmapInfo info, int x, int y, out byte b, out byte g, out byte r)
    {
        b = g = r = 0;
        if (!info.IsSupported || x < 0 || y < 0 || x >= info.Width || y >= info.Height) return false;
        int row = info.Height - 1 - y;
        if (info.BitCount == 24)
        {
            int offset = info.PixelOffset + row * info.Stride + x * 3;
            if (offset + 2 >= image.Length) return false;
            b = image[offset];
            g = image[offset + 1];
            r = image[offset + 2];
            return true;
        }
        int index = info.PixelOffset + row * info.Stride + x;
        if (index >= image.Length) return false;
        b = image[index];
        return true;
    }
}
