using System.Buffers.Binary;

namespace UiManager.Core.Binary;

public sealed record PeSection(
    string Name,
    uint VirtualSize,
    uint VirtualAddress,
    uint RawSize,
    uint RawPointer,
    uint Characteristics,
    int HeaderOffset)
{
    public uint EndVirtual => VirtualAddress + Math.Max(VirtualSize, RawSize);
    public uint EndRaw => RawPointer + RawSize;
    public bool IsExecutable => (Characteristics & 0x20000000) != 0;
    public bool IsWritable => (Characteristics & 0x80000000) != 0;
}

public readonly record struct PeDataDirectory(uint VirtualAddress, uint Size);

/// <summary>可读/可改的 PE 映像。仅覆盖本工具需要的头部、节表与数据目录。</summary>
public sealed class PeImage
{
    public const int DirectoryResource = 2;

    private readonly byte[] _bytes;
    private readonly int _optionalHeaderOffset;
    private readonly int _sectionTableOffset;
    private readonly PeDataDirectory[] _directories;

    private PeImage(byte[] bytes, int peOffset, bool pe32Plus, int optionalHeaderOffset,
        int sectionTableOffset, PeDataDirectory[] directories, List<PeSection> sections,
        int sectionAlignment, int fileAlignment, uint sizeOfImage, uint sizeOfInitializedData,
        uint imageBase, int checksumOffset)
    {
        _bytes = bytes;
        PeOffset = peOffset;
        IsPe32Plus = pe32Plus;
        _optionalHeaderOffset = optionalHeaderOffset;
        _sectionTableOffset = sectionTableOffset;
        _directories = directories;
        Sections = sections;
        SectionAlignment = sectionAlignment;
        FileAlignment = fileAlignment;
        SizeOfImage = sizeOfImage;
        SizeOfInitializedData = sizeOfInitializedData;
        ImageBase = imageBase;
        CheckSumOffset = checksumOffset;
    }

    public int PeOffset { get; }
    public int OptionalHeaderOffset => _optionalHeaderOffset;
    public bool IsPe32Plus { get; }
    public uint ImageBase { get; }
    public int SectionAlignment { get; }
    public int FileAlignment { get; }
    public uint SizeOfImage { get; }
    public uint SizeOfInitializedData { get; }
    public int CheckSumOffset { get; }
    public IReadOnlyList<PeSection> Sections { get; }
    public ReadOnlySpan<byte> Bytes => _bytes;

    /// <summary>可写视图（写入事务在同一份字节上完成后再落盘）。</summary>
    public Span<byte> MutableBytes => _bytes;
    public int Length => _bytes.Length;

    public PeDataDirectory GetDirectory(int index) =>
        index >= 0 && index < _directories.Length ? _directories[index] : default;

    public static PeImage Load(string path) => FromBytes(File.ReadAllBytes(path));

    public static bool TryLoad(string path, out PeImage? image, out string error)
    {
        try
        {
            image = FromBytes(File.ReadAllBytes(path));
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            image = null;
            error = ex.Message;
            return false;
        }
    }

    public static PeImage FromBytes(byte[] bytes)
    {
        if (bytes.Length < 0x200) throw new InvalidDataException("文件过小，不是 PE。");
        if (bytes[0] != (byte)'M' || bytes[1] != (byte)'Z') throw new InvalidDataException("缺少 MZ 头。");

        int pe = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(0x3C));
        if (pe <= 0 || pe + 24 > bytes.Length) throw new InvalidDataException("e_lfanew 非法。");
        if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(pe)) != 0x00004550) throw new InvalidDataException("缺少 PE 签名。");

        int coff = pe + 4;
        int numberOfSections = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(coff + 2));
        int sizeOfOptional = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(coff + 16));
        int optional = coff + 20;
        ushort magic = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(optional));
        bool pe32Plus = magic == 0x20b;
        if (magic != 0x10b && magic != 0x20b) throw new InvalidDataException($"未知可选头 magic=0x{magic:X}。");

        // PE32 与 PE32+ 的可选头字段偏移不同
        int dirOffset = optional + (pe32Plus ? 112 : 96);
        int dirCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(dirOffset - 4));
        if (dirCount > 16) dirCount = 16;
        var dirs = new PeDataDirectory[16];
        for (int i = 0; i < dirCount; i++)
        {
            int at = dirOffset + i * 8;
            dirs[i] = new PeDataDirectory(
                BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)),
                BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 4)));
        }

        int sectionTable = optional + sizeOfOptional;
        var sections = new List<PeSection>(numberOfSections);
        for (int i = 0; i < numberOfSections; i++)
        {
            int at = sectionTable + i * 40;
            if (at + 40 > bytes.Length) throw new InvalidDataException("节表越界。");
            string name = System.Text.Encoding.ASCII.GetString(bytes, at, 8).TrimEnd('\0');
            sections.Add(new PeSection(
                name,
                BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 8)),
                BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 12)),
                BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 16)),
                BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 20)),
                BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at + 36)),
                at));
        }

        int sectionAlignment = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(optional + 32));
        int fileAlignment = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(optional + 36));
        uint sizeOfImage = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(optional + 56));
        uint sizeOfInitData = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(optional + 8));
        uint imageBase = pe32Plus
            ? (uint)BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(optional + 24))
            : BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(optional + 28));
        int checksumOffset = optional + 64;

        return new PeImage(bytes, pe, pe32Plus, optional, sectionTable, dirs, sections,
            sectionAlignment, fileAlignment, sizeOfImage, sizeOfInitData, imageBase, checksumOffset);
    }

    public PeSection? SectionOfRva(uint rva)
    {
        foreach (var section in Sections)
            if (rva >= section.VirtualAddress && rva < section.EndVirtual)
                return section;
        return null;
    }

    public int RvaToOffset(uint rva)
    {
        var section = SectionOfRva(rva)
            ?? throw new InvalidDataException($"RVA 0x{rva:X} 不在任何节内。");
        return (int)(rva - section.VirtualAddress + section.RawPointer);
    }

    public bool TryRvaToOffset(uint rva, out int offset)
    {
        var section = SectionOfRva(rva);
        if (section == null) { offset = 0; return false; }
        offset = (int)(rva - section.VirtualAddress + section.RawPointer);
        return offset >= 0 && offset < _bytes.Length;
    }

    public uint OffsetToRva(int offset)
    {
        foreach (var section in Sections)
            if (offset >= section.RawPointer && offset < section.EndRaw)
                return (uint)(offset - section.RawPointer + section.VirtualAddress);
        throw new InvalidDataException($"偏移 0x{offset:X} 不在任何节内。");
    }

    public bool TryGetBytesAtRva(uint rva, uint size, out ReadOnlySpan<byte> data)
    {
        data = default;
        if (!TryRvaToOffset(rva, out int offset)) return false;
        if (size > int.MaxValue || offset + (int)size > _bytes.Length) return false;
        data = _bytes.AsSpan(offset, (int)size);
        return true;
    }

    /// <summary>节尾余量：RawPointer+RawSize 与「实际已用数据尾」之差。用于 L2 判断能否零改 PE 头塞入。</summary>
    public int GetResourceTailSlack(int usedDataEndOffset)
    {
        var section = SectionOfRva(GetDirectory(DirectoryResource).VirtualAddress);
        if (section == null) return 0;
        return (int)(section.RawPointer + section.RawSize) - usedDataEndOffset;
    }
}
