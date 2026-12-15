using System.Text;
using UiManager.Core.Binary;

namespace UiManager.Engine.Disassembly;

public sealed record StringEntry(uint Rva, string Text, string Encoding);

/// <summary>
/// 可执行节之外的字符串表（ASCII / GBK / UTF-16LE），用于把指令里的绝对地址还原成文本
/// （控件文字、e5 文件名、格式串、消息常量说明等）。
/// </summary>
public sealed class StringIndex
{
    private static readonly Encoding Gbk = CreateGbk();

    private readonly Dictionary<uint, StringEntry> _byRva;
    private readonly List<StringEntry> _entries;

    private StringIndex(List<StringEntry> entries)
    {
        _entries = entries;
        _byRva = entries.ToDictionary(e => e.Rva);
    }

    public IReadOnlyList<StringEntry> Entries => _entries;

    private static Encoding CreateGbk()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(936);
    }

    public static StringIndex Build(PeImage image)
    {
        var entries = new List<StringEntry>();

        foreach (var section in image.Sections)
        {
            if (section.IsExecutable || section.RawSize == 0) continue;
            int start = (int)section.RawPointer;
            int length = (int)Math.Min(section.RawSize, (uint)(image.Length - start));
            if (length <= 8) continue;
            var bytes = image.Bytes.Slice(start, length);

            int i = 0;
            while (i < length)
            {
                int ascii = ScanAscii(bytes, i);
                if (ascii >= 6)
                {
                    entries.Add(new StringEntry(section.VirtualAddress + (uint)i,
                        Encoding.ASCII.GetString(bytes.Slice(i, ascii)), "ascii"));
                    i += ascii;
                    continue;
                }

                int gbk = ScanGbk(bytes, i);
                if (gbk >= 4)
                {
                    entries.Add(new StringEntry(section.VirtualAddress + (uint)i,
                        Gbk.GetString(bytes.Slice(i, gbk)), "gbk"));
                    i += gbk;
                    continue;
                }

                int utf16 = ScanUtf16(bytes, i);
                if (utf16 >= 8)
                {
                    entries.Add(new StringEntry(section.VirtualAddress + (uint)i,
                        Encoding.Unicode.GetString(bytes.Slice(i, utf16)), "utf16"));
                    i += utf16;
                    continue;
                }

                i++;
            }
        }

        return new StringIndex(entries);
    }

    public bool TryGet(uint rva, out StringEntry entry) => _byRva.TryGetValue(rva, out entry!);

    public IReadOnlyList<StringEntry> Find(string text) =>
        _entries.Where(e => e.Text.Contains(text, StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.Rva)
                .ToArray();

    private static int ScanAscii(ReadOnlySpan<byte> bytes, int start)
    {
        int i = start;
        while (i < bytes.Length && bytes[i] is >= 0x20 and <= 0x7E) i++;
        return i - start;
    }

    private static int ScanGbk(ReadOnlySpan<byte> bytes, int start)
    {
        int i = start;
        int doubleByte = 0;
        while (i < bytes.Length)
        {
            byte b = bytes[i];
            if (b is >= 0x20 and <= 0x7E)
            {
                i++;
                continue;
            }
            if (b is >= 0x81 and <= 0xFE && i + 1 < bytes.Length)
            {
                byte trail = bytes[i + 1];
                if (trail is >= 0x40 and <= 0xFE && trail != 0x7F)
                {
                    i += 2;
                    doubleByte++;
                    continue;
                }
            }
            break;
        }

        int length = i - start;
        return doubleByte > 0 && length >= 4 ? length : 0;
    }

    private static int ScanUtf16(ReadOnlySpan<byte> bytes, int start)
    {
        int i = start;
        int chars = 0;
        int cjk = 0;
        while (i + 1 < bytes.Length)
        {
            ushort value = (ushort)(bytes[i] | (bytes[i + 1] << 8));
            bool printable = value is >= 0x20 and <= 0x7E or >= 0x4E00 and <= 0x9FFF
                             or >= 0x3000 and <= 0x303F or >= 0xFF00 and <= 0xFFEF;
            if (!printable) break;
            if (value > 0x7E) cjk++;
            i += 2;
            chars++;
        }

        if (chars < 4) return 0;
        if (cjk == 0 && chars < 6) return 0;
        return i - start;
    }
}
