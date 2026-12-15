using System.Buffers.Binary;

namespace UiManager.Core.Assets;

public readonly record struct E5EntryInfo(int Number, int StoredLength, int DecodedLength, long Offset)
{
    public bool IsCompressed => StoredLength != DecodedLength;
    public int Length => StoredLength;
}

/// <summary>Ls12 索引封包的只读目录（0x110 起，12 B/项，大端 stored/decoded/offset）。</summary>
public sealed class E5ArchiveIndex
{
    public const int IndexStart = 0x110;
    public const int EntrySize = 12;

    private E5ArchiveIndex(string magic, IReadOnlyList<E5EntryInfo> entries, int trailing)
    {
        Magic = magic;
        Entries = entries;
        TrailingStart = trailing;
    }

    public string Magic { get; }
    public IReadOnlyList<E5EntryInfo> Entries { get; }
    public bool IsValid => Magic.StartsWith("Ls", StringComparison.Ordinal) && Entries.Count > 0;
    public int TrailingStart { get; }
    public int CompressedCount => Entries.Count(e => e.IsCompressed);

    public static E5ArchiveIndex Parse(byte[] bytes)
    {
        if (bytes.Length < IndexStart + EntrySize) return new E5ArchiveIndex(string.Empty, Array.Empty<E5EntryInfo>(), bytes.Length);

        string magic = System.Text.Encoding.ASCII.GetString(bytes, 0, 4);
        if (!magic.StartsWith("Ls", StringComparison.Ordinal))
            return new E5ArchiveIndex(magic, Array.Empty<E5EntryInfo>(), bytes.Length);

        var list = new List<E5EntryInfo>();
        long minOffset = long.MaxValue;
        for (int i = 0; ; i++)
        {
            int at = IndexStart + i * EntrySize;
            if (at + EntrySize + 4 > bytes.Length) break;

            int stored = (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at));
            int decoded = (int)BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at + 4));
            long offset = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at + 8));

            if (stored <= 0 || decoded <= 0) break;
            if (stored > decoded) break;
            if (offset < IndexStart || offset + stored > bytes.Length) break;

            // 目录不能与任何载荷重叠（载荷允许乱序：替换时可能追加到文件尾）
            if (minOffset != long.MaxValue && at + EntrySize + 4 > minOffset) break;

            minOffset = Math.Min(minOffset, offset);
            list.Add(new E5EntryInfo(list.Count + 1, stored, decoded, offset));
        }

        int trailingStart = list.Count == 0
            ? IndexStart
            : (int)Math.Min(bytes.Length, list[^1].Offset + list[^1].StoredLength);
        return new E5ArchiveIndex(magic, list, trailingStart);
    }

    public E5EntryInfo? Find(int number) =>
        number >= 1 && number <= Entries.Count ? Entries[number - 1] : null;

    public byte[]? ReadStored(byte[] bytes, int number)
    {
        var entry = Find(number);
        if (entry == null) return null;
        var span = bytes.AsSpan((int)entry.Value.Offset, entry.Value.StoredLength);
        return span.ToArray();
    }
}
