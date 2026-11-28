using System.Security.Cryptography;
using System.Text.Json;

namespace RangeManager.App;

public sealed record RangeRepairReport(
    string SourceLabel,
    int BindingCount,
    uint BlockStartVa,
    string ExeSha256,
    string BackupPath,
    string IconSummary = "");

/// <summary>
/// Repairs a damaged managed range block from a trusted state
/// (successful-save snapshot, transaction backup, reference EXE, or the
/// metadata still readable inside the block). The block is always rebuilt;
/// raw block bytes are never copied because the append address may have moved.
/// </summary>
public static class RangeRepairService
{
    public static ManagedRangeRuntime.RuntimeState? LoadState(string path, out string error)
    {
        error = "";
        try
        {
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                var snapshot = JsonSerializer.Deserialize<ManagedRangeRuntime.RuntimeState>(File.ReadAllBytes(path));
                if (snapshot == null || snapshot.Format != 2 || snapshot.OriginalSectionHeader.Length != 40)
                {
                    error = "快照元数据无效";
                    return null;
                }
                return snapshot;
            }
            var fromImage = LoadStateFromImage(path, File.ReadAllBytes(path));
            if (fromImage == null) error = "该文件不含可用的范围扩展区";
            return fromImage;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    public static ManagedRangeRuntime.RuntimeState? LoadStateFromImage(string label, byte[] image)
        => ManagedRangeRuntime.ReadStateFromImage(label, image);

    /// <summary>
    /// Restores the source hooks, rebuilds the block on the current executable
    /// layout, and verifies the rebuilt metadata/pointers before returning.
    /// Returns null with a Chinese explanation when the image cannot be repaired.
    /// </summary>
    public static byte[]? BuildRepaired(GameBase current,
        ManagedRangeRuntime.RuntimeState source, out string detail)
    {
        detail = "";
        if (source.Version != current.Version)
        {
            detail = $"修复源版本（{RangeRuntimeHealth.VersionText(source.Version)}）与当前 EXE（{current.VersionText}）不一致";
            return null;
        }
        if (source.Bindings.Count == 0)
        {
            detail = "修复源没有可恢复的范围扩展记录";
            return null;
        }

        byte[] image = (byte[])current.Exe.Bytes.Clone();
        var pe = new PeFile(current.ExePath, image);
        foreach (var hook in source.Hooks)
        {
            if (hook.Original.Length == 0 || hook.Original.Length != hook.Installed.Length)
            {
                detail = $"修复源记录的钩子 0x{hook.Address:X8} 长度无效";
                return null;
            }
            if (!pe.TryVaToOffset(hook.Address, out int offset) ||
                offset + hook.Installed.Length > image.Length)
            {
                detail = $"钩子 0x{hook.Address:X8} 不在当前 EXE 的节映射内";
                return null;
            }
            var actual = image.AsSpan(offset, hook.Installed.Length);
            if (actual.SequenceEqual(hook.Installed))
                hook.Original.CopyTo(image, offset);
            else if (actual.SequenceEqual(hook.Original))
            {
                // Already restored by a previous attempt.
            }
            else if (RangeRuntimeHealth.IsManagedHook(pe, hook.Address))
            {
                // A different save revision of our own hook: the trampoline
                // address changed, but the entry is still an E9 into the last
                // section, so the stock bytes are safe to restore.
                hook.Original.CopyTo(image, offset);
            }
            else
            {
                detail = $"钩子 0x{hook.Address:X8} 已被其它补丁改写，无法安全恢复";
                return null;
            }
        }

        // Every currently installed managed hook must be covered by the source;
        // otherwise it would keep pointing into the destroyed block.
        var knownSourceHooks = source.Hooks.Select(hook => hook.Address).ToHashSet();
        foreach (uint entry in RangeRuntimeHealth.KnownHookEntries)
        {
            if (knownSourceHooks.Contains(entry)) continue;
            if (!RangeRuntimeHealth.IsManagedHook(pe, entry)) continue;
            detail = $"当前 EXE 在 0x{entry:X8} 存在修复源未登记的运行时钩子，请改用最新快照或参考 EXE";
            return null;
        }

        // Neutralize only the pointer slots the repair source owns. Build
        // rewrites them to the new generator table; any slot not listed by the
        // source is left alone so an unrecognized stale pointer still trips
        // Build's damage guard instead of being silently overwritten.
        foreach (uint slot in source.Bindings.SelectMany(binding => binding.PointerSlots).Distinct())
        {
            if (!pe.TryVaToOffset(slot, out int slotOffset) || slotOffset + 4 > image.Length)
            {
                detail = $"修复源登记的范围指针槽 0x{slot:X8} 不在当前 EXE 的节映射内";
                return null;
            }
            Array.Clear(image, slotOffset, 4);
        }

        try
        {
            using var restored = new GameBase(current.RootPath, image);
            var bindings = source.Bindings.Select(binding =>
            {
                binding.IsManaged = true;
                binding.IsModified = false;
                return binding;
            }).ToList();
            var extension = source.Mapping == null
                ? null
                : RangeExtensionMapping.FromManaged(source.Mapping.Values);
            byte[] candidate = ManagedRangeRuntime.Build(restored, bindings, extension,
                trace: source.TraceCapacity > 0);

            using var check = new GameBase(current.RootPath, candidate);
            var rebuilt = ManagedRangeRuntime.ReadState(check)
                ?? throw new InvalidDataException("修复后的范围扩展区无法复读");
            if (rebuilt.Bindings.Count != source.Bindings.Count)
                throw new InvalidDataException(
                    $"修复后扩展记录数不一致（{rebuilt.Bindings.Count}/{source.Bindings.Count}）");
            foreach (var expected in source.Bindings)
            {
                var actual = rebuilt.Bindings.FirstOrDefault(binding => binding.Key == expected.Key)
                    ?? throw new InvalidDataException($"修复后缺少 {expected.Key}");
                if (RangeBindingFingerprint.Of(actual) != RangeBindingFingerprint.Of(expected))
                    throw new InvalidDataException($"修复后 {expected.Key} 的几何或中心与来源不一致");
            }
            foreach (var hook in rebuilt.Hooks)
                if (!check.Exe.Match(hook.Address, hook.Installed))
                    throw new InvalidDataException($"修复后钩子 0x{hook.Address:X8} 未正确安装");
            foreach (var binding in rebuilt.Bindings)
                foreach (uint slot in binding.PointerSlots)
                    if (!check.Exe.TryVaToOffset(slot, out _) || check.Exe.ReadU32(slot) != binding.NativePointer)
                        throw new InvalidDataException($"修复后指针槽 0x{slot:X8} 未指向新的生成元");
            return candidate;
        }
        catch (Exception ex)
        {
            detail = "修复重建或复读失败：" + ex.Message;
            return null;
        }
    }

    public static RangeRepairReport RepairFromState(string root,
        ManagedRangeRuntime.RuntimeState source, string sourceLabel,
        Action<int>? beforeReplace = null,
        IconFixMode iconMode = IconFixMode.None,
        string? iconReferencePath = null,
        int iconTolerance = 24)
    {
        string fullRoot = Path.GetFullPath(root);
        string exePath = Path.Combine(fullRoot, "Ekd5.exe");
        if (!File.Exists(exePath)) throw new FileNotFoundException("找不到 Ekd5.exe", exePath);
        byte[] baseline = File.ReadAllBytes(exePath);
        string baselineHash = Convert.ToHexString(SHA256.HashData(baseline));
        using var current = new GameBase(fullRoot, baseline);
        byte[] candidate = BuildRepaired(current, source, out string detail)
            ?? throw new InvalidDataException(detail);

        string iconSummary = "";
        if (iconMode != IconFixMode.None)
        {
            byte[]? withIcons = IconRepairService.Apply(candidate, iconReferencePath,
                iconMode, iconTolerance, out var iconReport, out string iconError);
            if (withIcons == null) throw new InvalidDataException(iconError);
            candidate = withIcons;
            using var iconCheck = new GameBase(fullRoot, candidate);
            _ = ManagedRangeRuntime.ReadState(iconCheck)
                ?? throw new InvalidDataException("图标修改后范围扩展区无法复读");
            iconSummary = string.Join("；", iconReport!.Messages);
        }
        else
        {
            var icons = IconCompatibilityProbe.Probe(new PeFile(exePath, candidate));
            var incompatible = icons.Where(icon => icon.Status == IconCompatibilityStatus.Unkeyed24bpp).ToList();
            if (incompatible.Count != 0)
                iconSummary = "图标兼容性：" + string.Join("；", incompatible.Select(icon => $"{icon.Id} {icon.Summary}"));
        }

        RangeSaveTransaction.Commit(fullRoot,
            new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase) { [exePath] = candidate },
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [exePath] = baselineHash },
            beforeReplace);

        string backup = Directory.EnumerateFiles(fullRoot, "Ekd5.exe.bak-range-*")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault() ?? "";
        uint blockVa = 0;
        try
        {
            var repaired = new PeFile(exePath, candidate);
            if (ManagedRangeRuntime.TryGetBlockRegion(repaired, out int start, out _))
            {
                var last = repaired.Sections[^1];
                blockVa = last.VirtualAddress + (uint)(start - last.RawOffset);
            }
            using var game = new GameBase(fullRoot, candidate);
            var state = ManagedRangeRuntime.ReadState(game);
            if (state != null) RangeRuntimeSnapshotStore.TrySave(fullRoot, candidate, state);
        }
        catch
        {
        }
        return new RangeRepairReport(sourceLabel, source.Bindings.Count, blockVa,
            Convert.ToHexString(SHA256.HashData(candidate)), backup, iconSummary);
    }

    public static RangeRepairReport RepairFromReference(string root, string referenceExePath,
        Action<int>? beforeReplace = null,
        IconFixMode iconMode = IconFixMode.None,
        int iconTolerance = 24)
    {
        var state = LoadState(referenceExePath, out string error)
            ?? throw new InvalidDataException(error);
        return RepairFromState(root, state, "参考 EXE " + Path.GetFileName(referenceExePath),
            beforeReplace, iconMode, referenceExePath, iconTolerance);
    }
}
