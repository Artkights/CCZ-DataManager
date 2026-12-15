using System.Buffers.Binary;

namespace UiManager.Core.Assets;

public sealed record E5WritePlan(
    int EntryNumber,
    int OriginalLength,
    int NewLength,
    bool Appended,
    string Detail);

/// <summary>E5 单条替换：同长/更短原位覆写；更大则改索引并追加到文件尾（旧载荷零移动）。</summary>
public static class E5AssetWriter
{
    public static E5WritePlan Plan(byte[] file, int entryNumber, byte[] payload)
    {
        var index = E5ArchiveIndex.Parse(file);
        var entry = index.Find(entryNumber)
            ?? throw new InvalidOperationException($"条目 #{entryNumber} 不存在。");

        bool inPlace = !entry.IsCompressed && payload.Length <= entry.StoredLength;
        return new E5WritePlan(
            entryNumber,
            entry.StoredLength,
            payload.Length,
            !inPlace,
            inPlace ? "原位覆写（文件长度不变）" : "追加到文件尾（仅改该索引 12 B）");
    }

    public static byte[] Apply(byte[] file, int entryNumber, byte[] payload, out E5WritePlan plan)
    {
        var index = E5ArchiveIndex.Parse(file);
        var entry = index.Find(entryNumber)
            ?? throw new InvalidOperationException($"条目 #{entryNumber} 不存在。");

        plan = Plan(file, entryNumber, payload);
        var output = new byte[plan.Appended ? file.Length + payload.Length : file.Length];
        Buffer.BlockCopy(file, 0, output, 0, file.Length);

        if (!plan.Appended)
        {
            Buffer.BlockCopy(payload, 0, output, (int)entry.Offset, payload.Length);
            for (int i = payload.Length; i < entry.StoredLength; i++)
                output[entry.Offset + i] = 0;

            // 载荷变小时同步缩短索引，避免残留字节被当作有效数据
            int shrinkAt = E5ArchiveIndex.IndexStart + (entryNumber - 1) * E5ArchiveIndex.EntrySize;
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(shrinkAt), (uint)payload.Length);
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(shrinkAt + 4), (uint)payload.Length);
            return output;
        }

        int entryOffset = E5ArchiveIndex.IndexStart + (entryNumber - 1) * E5ArchiveIndex.EntrySize;
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(entryOffset), (uint)payload.Length);
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(entryOffset + 4), (uint)payload.Length);
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(entryOffset + 8), (uint)file.Length);
        Buffer.BlockCopy(payload, 0, output, file.Length, payload.Length);
        return output;
    }

    /// <summary>写后校验：目录仍可解析、条目数不变、目标条目载荷与期望一致。</summary>
    public static string? Verify(byte[] output, int expectedEntries, int entryNumber, byte[] expectedPayload)
    {
        var index = E5ArchiveIndex.Parse(output);
        if (!index.IsValid) return "写后目录解析失败。";
        if (index.Entries.Count != expectedEntries)
            return $"条目数变化：{index.Entries.Count} ≠ {expectedEntries}。";
        var payload = index.ReadStored(output, entryNumber);
        if (payload == null || !payload.AsSpan().SequenceEqual(expectedPayload))
            return $"条目 #{entryNumber} 载荷校验不一致。";
        return null;
    }
}
