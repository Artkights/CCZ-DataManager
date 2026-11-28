using System.Buffers.Binary;

namespace RangeManager.App;

/// <summary>
/// Writes bitmap resource payloads without rebuilding the resource tree.
/// Only an in-place replacement is allowed: the managed range block lives at
/// the tail of the last section, so appending a new section after it would
/// break the loader contract that expects the block footer at the section end.
/// All three icon repairs (24bpp key, 8bpp conversion, restore) shrink the
/// 24bpp payload and therefore fit in place.
/// </summary>
public static class ExeResourceWriter
{
    public static bool TryReplaceInPlace(byte[] image, ExeResourceEntry entry, byte[] data, out string error)
    {
        error = "";
        if (entry.DataFileOffset < 0 || entry.DataFileOffset + entry.Size > image.Length ||
            entry.DataEntryFileOffset < 0 || entry.DataEntryFileOffset + 16 > image.Length)
        {
            error = $"资源 {entry.NameId} 的数据项越界";
            return false;
        }
        if (data.Length > entry.Size)
        {
            error = $"资源 {entry.NameId} 新数据 {data.Length} 字节超过原槽位 {entry.Size} 字节；" +
                    "为避免移动范围扩展块，拒绝写入（需要先把范围块迁到独立节）";
            return false;
        }
        data.CopyTo(image, entry.DataFileOffset);
        if (data.Length < entry.Size)
            Array.Clear(image, entry.DataFileOffset + data.Length, entry.Size - data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(
            image.AsSpan(entry.DataEntryFileOffset + 4), (uint)data.Length);
        return true;
    }
}
