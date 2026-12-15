using System.Buffers.Binary;
using System.Text;

namespace UiManager.Core.Assets;

/// <summary>
/// 导出标准 Win32 二进制资源文件（.res），可直接交给 rc.exe/link.exe 重新链接，
/// 也是 Resource Hacker「Save as .res」的等价格式。
///
/// 每个资源的布局：
///   DWORD DataSize
///   DWORD HeaderSize = 16 + Type/Name 字段长度（含对齐）
///   IMAGE_RESOURCE_DATA_ENTRY (16 B，OffsetToData 指向文件内数据)
///   Type（ordinal：WORD 0xFFFF + WORD id；字符串：WORD 字符数 + UTF-16）
///   Name（同上）
///   DWORD 对齐
///   Data
/// </summary>
public static class ResFileWriter
{
    public readonly record struct Item(int TypeId, int NameId, byte[] Data);

    public static byte[] Build(IEnumerable<Item> items)
    {
        var list = items.ToArray();
        var output = new List<byte>(list.Sum(item => item.Data.Length + 64));
        foreach (var item in list)
        {
            int typeLength = 4;
            int nameLength = 4;
            int headerLength = 16 + typeLength + nameLength;

            int dataOffset = Align(output.Count + 8 + headerLength, 4);

            WriteDword(output, (uint)item.Data.Length);
            WriteDword(output, (uint)headerLength);

            WriteDword(output, (uint)dataOffset); // OffsetToData
            WriteDword(output, (uint)item.Data.Length);
            WriteDword(output, 0); // CodePage
            WriteDword(output, 0); // Reserved

            WriteWord(output, 0xFFFF);
            WriteWord(output, (ushort)item.TypeId);
            WriteWord(output, 0xFFFF);
            WriteWord(output, (ushort)item.NameId);

            while (output.Count < dataOffset) output.Add(0);
            output.AddRange(item.Data);

            // 下一个资源从 DWORD 边界开始。
            while ((output.Count & 3) != 0) output.Add(0);
        }
        return output.ToArray();
    }

    /// <summary>只有字符串名字（如 "KANKYOU"）时才需要；数字资源统一按 ordinal 写。</summary>
    public static byte[] BuildWithNames(IEnumerable<(int TypeId, string Name, byte[] Data)> items)
    {
        var output = new List<byte>();
        foreach (var item in items)
        {
            var nameBytes = Encoding.Unicode.GetBytes(item.Name);
            int typeLength = 4;
            int nameLength = 2 + nameBytes.Length;
            int headerLength = Align(16 + typeLength + nameLength, 4);
            int dataOffset = Align(output.Count + 8 + headerLength, 4);

            WriteDword(output, (uint)item.Data.Length);
            WriteDword(output, (uint)headerLength);
            WriteDword(output, (uint)dataOffset);
            WriteDword(output, (uint)item.Data.Length);
            WriteDword(output, 0);
            WriteDword(output, 0);
            WriteWord(output, 0xFFFF);
            WriteWord(output, (ushort)item.TypeId);
            WriteWord(output, (ushort)(nameBytes.Length / 2));
            output.AddRange(nameBytes);
            while (output.Count < dataOffset) output.Add(0);
            output.AddRange(item.Data);
            while ((output.Count & 3) != 0) output.Add(0);
        }
        return output.ToArray();
    }

    private static int Align(int value, int align) => (value + align - 1) / align * align;

    private static void WriteWord(List<byte> output, ushort value)
    {
        Span<byte> buffer = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(buffer, value);
        output.Add(buffer[0]);
        output.Add(buffer[1]);
    }

    private static void WriteDword(List<byte> output, uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
        output.Add(buffer[0]);
        output.Add(buffer[1]);
        output.Add(buffer[2]);
        output.Add(buffer[3]);
    }
}