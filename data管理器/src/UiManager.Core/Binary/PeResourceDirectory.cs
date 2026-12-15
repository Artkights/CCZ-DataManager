using System.Buffers.Binary;
using System.Text;

namespace UiManager.Core.Binary;

/// <summary>资源树中的一条叶子（类型 / 名称 / 语言 → 数据）。</summary>
public sealed record PeResourceEntry(
    int TypeId,
    string? TypeName,
    int? NameId,
    string? NameText,
    uint Language,
    uint DataRva,
    uint Size,
    int DataEntryOffset)
{
    public string TypeKey => TypeName ?? $"#{TypeId}";
    public string NameKey => NameText ?? (NameId is int id ? id.ToString() : "?");
    public bool IsNamed => TypeName != null || NameText != null;
}

/// <summary>IMAGE_RESOURCE_DIRECTORY 树解析（只读枚举 + DataEntry 定位）。</summary>
public static class PeResourceDirectory
{
    public const int TypeCursor = 1;
    public const int TypeBitmap = 2;
    public const int TypeIcon = 3;
    public const int TypeMenu = 4;
    public const int TypeDialog = 5;

    public static IReadOnlyList<PeResourceEntry> Read(PeImage image)
    {
        var directory = image.GetDirectory(PeImage.DirectoryResource);
        if (directory.VirtualAddress == 0 || directory.Size == 0) return Array.Empty<PeResourceEntry>();

        int rootOffset = image.RvaToOffset(directory.VirtualAddress);
        var result = new List<PeResourceEntry>();
        Walk(image, rootOffset, 0, null, null, null, null, result);
        return result;
    }

    public static IReadOnlyList<PeResourceEntry> ReadType(PeImage image, int typeId) =>
        Read(image).Where(entry => entry.TypeId == typeId && entry.TypeName == null).ToArray();

    private static void Walk(PeImage image, int directoryOffset, int depth,
        int? typeId, string? typeName, int? nameId, string? nameText, List<PeResourceEntry> sink)
    {
        if (depth > 2) return;
        var span = image.Bytes;
        if (directoryOffset < 0 || directoryOffset + 16 > span.Length) return;

        int named = BinaryPrimitives.ReadUInt16LittleEndian(span[(directoryOffset + 12)..]);
        int ids = BinaryPrimitives.ReadUInt16LittleEndian(span[(directoryOffset + 14)..]);
        int count = named + ids;
        if (count <= 0 || count > 8192) return;

        int root = BaseOffset(image);
        for (int i = 0; i < count; i++)
        {
            int entryOffset = directoryOffset + 16 + i * 8;
            if (entryOffset + 8 > span.Length) return;

            uint nameField = BinaryPrimitives.ReadUInt32LittleEndian(span[entryOffset..]);
            uint dataField = BinaryPrimitives.ReadUInt32LittleEndian(span[(entryOffset + 4)..]);

            bool nameIsString = (nameField & 0x80000000) != 0;
            string? entryName = nameIsString
                ? ReadResourceString(image, root + (int)(nameField & 0x7FFFFFFF))
                : null;
            int entryId = (int)(nameField & 0xFFFF);

            bool isDirectory = (dataField & 0x80000000) != 0;
            int child = root + (int)(dataField & 0x7FFFFFFF);

            if (isDirectory)
            {
                switch (depth)
                {
                    case 0:
                        Walk(image, child, 1, entryId, entryName, null, null, sink);
                        break;
                    case 1:
                        Walk(image, child, 2, typeId, typeName, entryId, entryName, sink);
                        break;
                    default:
                        Walk(image, child, 3, typeId, typeName, nameId, nameText, sink);
                        break;
                }
                continue;
            }

            if (depth == 2)
            {
                if (child + 16 > span.Length) continue;
                uint rva = BinaryPrimitives.ReadUInt32LittleEndian(span[child..]);
                uint size = BinaryPrimitives.ReadUInt32LittleEndian(span[(child + 4)..]);
                sink.Add(new PeResourceEntry(
                    typeId ?? 0, typeName,
                    nameId, nameText,
                    (uint)entryId,
                    rva, size, child));
            }
        }
    }

    private static int BaseOffset(PeImage image)
    {
        var directory = image.GetDirectory(PeImage.DirectoryResource);
        return image.RvaToOffset(directory.VirtualAddress);
    }

    private static string ReadResourceString(PeImage image, int offset)
    {
        var span = image.Bytes;
        if (offset + 2 > span.Length) return string.Empty;
        int length = BinaryPrimitives.ReadUInt16LittleEndian(span[offset..]);
        if (length < 0 || offset + 2 + length * 2 > span.Length) return string.Empty;
        return Encoding.Unicode.GetString(span.Slice(offset + 2, length * 2));
    }

    public static byte[] ReadData(PeImage image, PeResourceEntry entry)
    {
        if (!image.TryRvaToOffset(entry.DataRva, out int offset)) return Array.Empty<byte>();
        if (entry.Size > int.MaxValue || offset + (int)entry.Size > image.Length) return Array.Empty<byte>();
        return image.Bytes.Slice(offset, (int)entry.Size).ToArray();
    }

    /// <summary>改写 DataEntry 的 RVA/Size。</summary>
    public static void SetDataEntry(PeImage image, PeResourceEntry entry, uint rva, uint size)
    {
        var span = image.MutableBytes;
        BinaryPrimitives.WriteUInt32LittleEndian(span[entry.DataEntryOffset..], rva);
        BinaryPrimitives.WriteUInt32LittleEndian(span[(entry.DataEntryOffset + 4)..], size);
    }

    /// <summary>资源数据区的尾界（文件偏移），用于计算段尾余量。</summary>
    public static int ComputeDataEnd(PeImage image, IEnumerable<PeResourceEntry> entries)
    {
        int end = 0;
        foreach (var entry in entries)
        {
            if (entry.Size == 0) continue;
            if (!image.TryRvaToOffset(entry.DataRva, out int offset)) continue;
            end = Math.Max(end, offset + (int)entry.Size);
        }
        return end;
    }
}
