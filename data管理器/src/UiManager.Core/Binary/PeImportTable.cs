using System.Buffers.Binary;
using System.Text;

namespace UiManager.Core.Binary;

/// <summary>一条导入项：IAT 槽位的绝对 VA、所属 DLL、函数名或序号。</summary>
public sealed record ImportEntry(string Dll, string Name, int Ordinal, uint Hint, uint IatVa, uint ThunkRva)
{
    public string Display => Ordinal >= 0 ? $"{Dll}!ord{Ordinal}" : $"{Dll}!{Name}";
}

/// <summary>
/// 解析 PE32 导入表：把 IAT 槽位 VA 映射到 DLL!函数名。
/// 引擎侧所有 GDI/USER32 调用都靠它识别（BitBlt / TextOut / MoveWindow / GetDlgItem …）。
/// </summary>
public sealed class PeImportTable
{
    public const int DirectoryImport = 1;

    private PeImportTable(List<ImportEntry> entries)
    {
        Entries = entries;
        ByIatVa = entries.ToDictionary(e => e.IatVa);
    }

    public static PeImportTable Empty { get; } = new(new List<ImportEntry>());

    public IReadOnlyList<ImportEntry> Entries { get; }
    public IReadOnlyDictionary<uint, ImportEntry> ByIatVa { get; }

    public bool TryGet(uint iatVa, out ImportEntry entry) => ByIatVa.TryGetValue(iatVa, out entry!);

    public static PeImportTable Parse(PeImage image)
    {
        var directory = image.GetDirectory(DirectoryImport);
        if (directory.VirtualAddress == 0 || directory.Size == 0) return Empty;
        if (!image.TryRvaToOffset(directory.VirtualAddress, out int offset)) return Empty;

        var entries = new List<ImportEntry>();
        var seen = new HashSet<uint>();
        int guard = 0;

        while (offset + 20 <= image.Length && guard++ < 512)
        {
            var descriptor = image.Bytes.Slice(offset, 20);
            uint originalFirstThunk = BinaryPrimitives.ReadUInt32LittleEndian(descriptor[..4]);
            uint nameRva = BinaryPrimitives.ReadUInt32LittleEndian(descriptor.Slice(12, 4));
            uint firstThunk = BinaryPrimitives.ReadUInt32LittleEndian(descriptor.Slice(16, 4));
            if (originalFirstThunk == 0 && nameRva == 0 && firstThunk == 0) break;

            string dll = ReadCString(image, nameRva) ?? "?";
            uint thunkRva = originalFirstThunk != 0 ? originalFirstThunk : firstThunk;

            for (int i = 0; i < 65536; i++)
            {
                if (!image.TryGetBytesAtRva(thunkRva + (uint)(i * 4), 4, out var thunk)) break;
                uint value = BinaryPrimitives.ReadUInt32LittleEndian(thunk);
                if (value == 0) break;

                uint iatVa = image.ImageBase + firstThunk + (uint)(i * 4);
                if (!seen.Add(iatVa)) continue;

                if ((value & 0x8000_0000) != 0)
                {
                    int ordinal = (int)(value & 0xFFFF);
                    entries.Add(new ImportEntry(dll, $"ord{ordinal}", ordinal, 0, iatVa, thunkRva));
                    continue;
                }

                uint hint = 0;
                if (image.TryGetBytesAtRva(value, 2, out var hintBytes))
                    hint = BinaryPrimitives.ReadUInt16LittleEndian(hintBytes);
                string name = ReadCString(image, value + 2) ?? $"ord_{value:X}";
                entries.Add(new ImportEntry(dll, name, -1, hint, iatVa, thunkRva));
            }

            offset += 20;
        }

        return entries.Count == 0 ? Empty : new PeImportTable(entries);
    }

    private static string? ReadCString(PeImage image, uint rva)
    {
        if (rva == 0) return null;
        if (!image.TryRvaToOffset(rva, out int offset)) return null;
        int limit = Math.Min(image.Length - offset, 512);
        if (limit <= 0) return null;

        int length = 0;
        while (length < limit && image.Bytes[offset + length] != 0) length++;
        if (length == 0) return string.Empty;
        return Encoding.ASCII.GetString(image.Bytes.Slice(offset, length));
    }
}
