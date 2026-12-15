using System.Runtime.InteropServices;

namespace UiManager.Core.Assets;

/// <summary>
/// PE 内嵌资源写回。所有写入都在临时副本上完成，成功后才把副本字节交给调用方的事务层，
/// 不会直接修改游戏原文件。
/// </summary>
public static class PeResourceWriter
{
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr BeginUpdateResourceW(string fileName, bool deleteExistingResources);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateResourceW(IntPtr handle, IntPtr type, IntPtr name, ushort language,
        byte[]? data, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool EndUpdateResourceW(IntPtr handle, bool discard);

    public readonly record struct Replacement(int TypeId, int NameId, ushort Language, byte[] Data);

    /// <summary>在临时副本上按顺序写入多条资源，返回完整文件字节。</summary>
    public static bool TryApply(string sourcePath, IReadOnlyList<Replacement> replacements,
        out byte[]? result, out string error)
    {
        result = null;
        error = string.Empty;
        if (replacements.Count == 0)
        {
            error = "没有待写入资源。";
            return false;
        }

        string temp = Path.Combine(Path.GetTempPath(),
            $"uimanager-{Guid.NewGuid():N}{Path.GetExtension(sourcePath)}");
        try
        {
            File.Copy(sourcePath, temp, overwrite: true);
            var handle = BeginUpdateResourceW(temp, false);
            if (handle == IntPtr.Zero)
            {
                error = $"BeginUpdateResource 失败：{Marshal.GetLastWin32Error()}";
                return false;
            }

            bool updated = true;
            foreach (var item in replacements)
            {
                if (!UpdateResourceW(handle, (IntPtr)item.TypeId, (IntPtr)item.NameId,
                        item.Language, item.Data, (uint)item.Data.Length))
                {
                    error = $"UpdateResource 失败（类型 {item.TypeId} / ID {item.NameId} / 语言 {item.Language}）：" +
                            $"{Marshal.GetLastWin32Error()}";
                    updated = false;
                    break;
                }
            }

            bool ended = EndUpdateResourceW(handle, !updated);
            if (!updated) return false;
            if (!ended)
            {
                error = $"EndUpdateResource 失败：{Marshal.GetLastWin32Error()}";
                return false;
            }

            result = File.ReadAllBytes(temp);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    /// <summary>
    /// 原位同长写回：只覆盖 DataEntry 指向的数据，不重排资源树、不改变文件长度。
    /// 这是 Ekd5 的唯一安全路径——引擎有硬编码资源 RVA（例如攻击范围生成元 0x552C0C），
    /// UpdateResource 重排资源会让这些地址失效（见知识库「Ekd5改图标破坏攻击范围生成元」）。
    /// </summary>
    public static bool TryApplyInPlace(string sourcePath, IReadOnlyList<Replacement> replacements,
        out byte[]? result, out string error)
    {
        result = null;
        error = string.Empty;
        try
        {
            var bytes = File.ReadAllBytes(sourcePath);
            var image = Binary.PeImage.FromBytes(bytes);
            var entries = Binary.PeResourceDirectory.Read(image);
            var copy = (byte[])bytes.Clone();

            foreach (var item in replacements)
            {
                var entry = entries.FirstOrDefault(e =>
                    e.TypeId == item.TypeId && e.NameId == item.NameId && e.Language == item.Language);
                if (entry == null)
                {
                    error = $"找不到类型 {item.TypeId} / ID {item.NameId} / 语言 {item.Language}";
                    return false;
                }
                if (entry.Size != item.Data.Length)
                {
                    error = $"原位写回要求同长：{item.TypeId}/{item.NameId} 原 {entry.Size} B，" +
                            $"新 {item.Data.Length} B。位深/尺寸变化会移动后续资源，已拒绝。";
                    return false;
                }
                if (!image.TryRvaToOffset(entry.DataRva, out int offset) ||
                    offset < 0 || offset + (int)entry.Size > copy.Length)
                {
                    error = $"{item.TypeId}/{item.NameId} 数据偏移越界";
                    return false;
                }
                Array.Copy(item.Data, 0, copy, offset, item.Data.Length);
            }

            // 复读：资源数据一致，且资源树/文件头完全未动（长度与 RVA 不变）。
            var verifyImage = Binary.PeImage.FromBytes(copy);
            var verifyEntries = Binary.PeResourceDirectory.Read(verifyImage);
            foreach (var item in replacements)
            {
                var entry = verifyEntries.FirstOrDefault(e =>
                    e.TypeId == item.TypeId && e.NameId == item.NameId && e.Language == item.Language);
                if (entry == null)
                {
                    error = $"复读失败：找不到类型 {item.TypeId} / ID {item.NameId}";
                    return false;
                }
                var actual = Binary.PeResourceDirectory.ReadData(verifyImage, entry);
                if (!actual.AsSpan().SequenceEqual(item.Data))
                {
                    error = $"复读不一致：类型 {item.TypeId} / ID {item.NameId}";
                    return false;
                }
                if (entry.DataRva != entries.First(e =>
                        e.TypeId == item.TypeId && e.NameId == item.NameId && e.Language == item.Language).DataRva)
                {
                    error = $"复读失败：{item.TypeId}/{item.NameId} 的 RVA 被移动";
                    return false;
                }
            }
            if (copy.Length != bytes.Length)
            {
                error = "复读失败：文件长度发生变化";
                return false;
            }

            result = copy;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// 安全写回（三级）：
    /// 1) 新数据与原条目同长 → 原位覆盖，RVA/文件长度不变；
    /// 2) 不同长但资源节尾余量足够 → 追加到已用数据尾，只改 DataEntry 的 RVA/Size，
    ///    **所有现有资源 RVA 与文件长度均不变**（段尾 17,744 B 内零增长）；
    /// 3) 超出余量 → 扩展最后一节 .rsrc（文件增长，但现有资源 RVA 仍不变）。
    /// 绝不使用 UpdateResource 重排资源树。
    /// </summary>
    public static bool TryApplySmart(string sourcePath, IReadOnlyList<Replacement> replacements,
        out byte[]? result, out string error)
    {
        result = null;
        error = string.Empty;
        try
        {
            var bytes = File.ReadAllBytes(sourcePath);
            var image = Binary.PeImage.FromBytes(bytes);
            var entries = Binary.PeResourceDirectory.Read(image).ToArray();
            var directory = image.GetDirectory(Binary.PeImage.DirectoryResource);
            var section = image.SectionOfRva(directory.VirtualAddress);
            if (section == null)
            {
                error = "缺少资源节";
                return false;
            }

            int rawEnd = (int)(section.RawPointer + section.RawSize);
            int usedEnd = 0;
            foreach (var entry in entries)
                if (image.TryRvaToOffset(entry.DataRva, out int dataOffset))
                    usedEnd = Math.Max(usedEnd, dataOffset + (int)entry.Size);

            var before = new Dictionary<(int Type, int Name, uint Lang), uint>();
            foreach (var entry in entries)
                before[(entry.TypeId, entry.NameId ?? 0, entry.Language)] = entry.DataRva;

            int fileAlign = Math.Max(0x200, image.FileAlignment);
            int sectionAlign = Math.Max(0x1000, image.SectionAlignment);
            var copy = (byte[])bytes.Clone();
            int append = Align(usedEnd, 4);
            bool appended = false;

            foreach (var item in replacements)
            {
                var entry = entries.FirstOrDefault(e =>
                    e.TypeId == item.TypeId && e.NameId == item.NameId && e.Language == item.Language);
                if (entry == null)
                {
                    error = $"找不到类型 {item.TypeId} / ID {item.NameId} / 语言 {item.Language}";
                    return false;
                }

                int offset = image.RvaToOffset(entry.DataRva);
                if (item.Data.Length == entry.Size)
                {
                    // 同长：原位覆盖，不动 DataEntry。
                    Array.Copy(item.Data, 0, copy, offset, item.Data.Length);
                    continue;
                }

                appended = true;
                int newOffset = append;
                int needed = newOffset + item.Data.Length;
                if (needed > copy.Length)
                    Array.Resize(ref copy, Align(needed, fileAlign));
                Array.Copy(item.Data, 0, copy, newOffset, item.Data.Length);

                uint newRva = (uint)(section.VirtualAddress + (newOffset - section.RawPointer));
                WriteUInt32(copy, entry.DataEntryOffset, newRva);
                WriteUInt32(copy, entry.DataEntryOffset + 4, (uint)item.Data.Length);
                append = Align(needed, 4);
            }

            if (appended && append > rawEnd)
            {
                // 资源节是最后一节：在文件尾扩展，现有资源 RVA 不变。
                int newRawSize = Align(append - (int)section.RawPointer, fileAlign);
                int newRawEnd = (int)section.RawPointer + newRawSize;
                if (newRawEnd > copy.Length)
                    Array.Resize(ref copy, newRawEnd);

                WriteUInt32(copy, section.HeaderOffset + 16, (uint)newRawSize);
                uint newVSize = (uint)Math.Max(section.VirtualSize,
                    (uint)Align(append - (int)section.RawPointer, sectionAlign));
                WriteUInt32(copy, section.HeaderOffset + 8, newVSize);
                uint newSizeOfImage = (uint)Align(
                    (int)section.VirtualAddress + Math.Max((int)newVSize, newRawSize), sectionAlign);
                WriteUInt32(copy, image.OptionalHeaderOffset + 56, newSizeOfImage);
            }

            var afterImage = Binary.PeImage.FromBytes(copy);
            var afterEntries = Binary.PeResourceDirectory.Read(afterImage).ToArray();
            foreach (var item in replacements)
            {
                var entry = afterEntries.FirstOrDefault(e =>
                    e.TypeId == item.TypeId && e.NameId == item.NameId && e.Language == item.Language);
                if (entry == null)
                {
                    error = $"复读失败：找不到类型 {item.TypeId} / ID {item.NameId}";
                    return false;
                }
                var actual = Binary.PeResourceDirectory.ReadData(afterImage, entry);
                if (!actual.AsSpan().SequenceEqual(item.Data))
                {
                    error = $"复读不一致：类型 {item.TypeId} / ID {item.NameId}";
                    return false;
                }
            }

            // 未被替换的资源 RVA 必须原样；这是“不破坏硬编码资源地址”的核心断言。
            foreach (var entry in afterEntries)
            {
                var key = (entry.TypeId, entry.NameId ?? 0, entry.Language);
                if (replacements.Any(r => r.TypeId == entry.TypeId && r.NameId == (entry.NameId ?? 0) &&
                                          r.Language == entry.Language)) continue;
                if (before.TryGetValue(key, out var oldRva) && oldRva != entry.DataRva)
                {
                    error = $"失败：未替换资源 {entry.TypeId}/{entry.NameId} 的 RVA 被移动";
                    return false;
                }
            }

            result = copy;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static int Align(int value, int align) =>
        align <= 0 ? value : (value + align - 1) / align * align;

    private static void WriteUInt32(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
        buffer[offset + 2] = (byte)(value >> 16);
        buffer[offset + 3] = (byte)(value >> 24);
    }

    /// <summary>写回后用同一资源目录复读，逐字节确认。</summary>
    public static string? Verify(byte[] fileBytes, IReadOnlyList<Replacement> replacements)
    {
        try
        {
            var image = Binary.PeImage.FromBytes(fileBytes);
            foreach (var item in replacements)
            {
                var entry = Binary.PeResourceDirectory.Read(image).FirstOrDefault(e =>
                    e.TypeId == item.TypeId && e.NameId == item.NameId && e.Language == item.Language);
                if (entry == null)
                    return $"复读失败：找不到类型 {item.TypeId} / ID {item.NameId} / 语言 {item.Language}";
                var actual = Binary.PeResourceDirectory.ReadData(image, entry);
                if (!actual.AsSpan().SequenceEqual(item.Data))
                    return $"复读不一致：类型 {item.TypeId} / ID {item.NameId}";
            }
            return null;
        }
        catch (Exception ex)
        {
            return $"复读异常：{ex.Message}";
        }
    }
}