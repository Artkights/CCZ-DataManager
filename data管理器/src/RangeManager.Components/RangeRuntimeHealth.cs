namespace RangeManager.App;

public enum RangeRuntimeStatus
{
    Healthy,
    NoManagedBlock,
    OrphanedBlock,
    CorruptBlock,
    OverwrittenHook,
    StalePointers,
    UnknownExternalPatch,
    LayoutIncompatible
}

public sealed record RangeRuntimeProbe(
    RangeRuntimeStatus Status,
    string Summary,
    IReadOnlyList<string> Evidence,
    uint BlockStartVa = 0,
    int ManagedBindingCount = 0)
{
    public bool RequiresRepair => Status is RangeRuntimeStatus.OrphanedBlock
        or RangeRuntimeStatus.CorruptBlock
        or RangeRuntimeStatus.OverwrittenHook
        or RangeRuntimeStatus.StalePointers;
}

public enum RangeRepairSourceKind { Snapshot, BackupFile, ReferenceFile, SelfBlock }

public sealed record RangeRepairSourceInfo(
    RangeRepairSourceKind Kind,
    string Label,
    string Path,
    DateTime? CreatedUtc,
    string VersionText,
    int BindingCount);

/// <summary>
/// Read-only health check for the persisted CCZRNG02/03 block. It never writes
/// files. Damage is judged from two kinds of evidence: a footer that fails
/// validation, or our own hook/pointer footprint left behind after the block
/// was overwritten by an external resource editor.
/// </summary>
public static class RangeRuntimeHealth
{
    private static readonly uint[] KnownEntries =
    [
        0x00435CE9, 0x00436579, 0x0043657E, 0x0041CE9D, 0x0041CE9E,
        0x00451EC5, 0x00451ECD, 0x0045456F, 0x004545F3, 0x00455372
    ];

    public static string VersionText(EngineVersion version) => version switch
    {
        EngineVersion.V64 => "6.4",
        EngineVersion.V65 => "6.5",
        EngineVersion.V66 => "6.6",
        _ => "?"
    };

    public static RangeRuntimeProbe Probe(string root)
    {
        string exePath = Path.Combine(Path.GetFullPath(root), "Ekd5.exe");
        if (!File.Exists(exePath)) throw new FileNotFoundException("找不到 Ekd5.exe", exePath);
        return Probe(new PeFile(exePath));
    }

    public static RangeRuntimeProbe Probe(GameBase game) => Probe(game.Exe);

    public static RangeRuntimeProbe Probe(PeFile exe)
    {
        var evidence = new List<string>();
        if (ManagedRangeRuntime.TryReadExisting(exe, verifyFootprint: true, out var state, out var failure, out var detail))
        {
            foreach (var hook in state!.Hooks)
                evidence.Add($"钩子 0x{hook.Address:X8}：已安装");
            if (exe.Sections.Count != 0 && ManagedRangeRuntime.TryGetBlockRegion(exe, out int start, out int end))
            {
                var last = exe.Sections[^1];
                uint blockVa = last.VirtualAddress + (uint)(start - last.RawOffset);
                evidence.Add($"扩展块：0x{blockVa:X8}（{end - start} 字节）");
                return new RangeRuntimeProbe(RangeRuntimeStatus.Healthy,
                    $"范围运行时正常：{state.Bindings.Count} 条扩展记录", evidence,
                    blockVa, state.Bindings.Count);
            }
            return new RangeRuntimeProbe(RangeRuntimeStatus.Healthy,
                $"范围运行时正常：{state.Bindings.Count} 条扩展记录", evidence,
                0, state.Bindings.Count);
        }

        evidence.Add("校验结果：" + detail);

        if (failure == RangeBlockFailure.LayoutIncompatible)
            return new RangeRuntimeProbe(RangeRuntimeStatus.LayoutIncompatible,
                "PE 布局不满足范围扩展条件", evidence);

        if (failure == RangeBlockFailure.NoFooter)
        {
            var footprint = ScanFootprint(exe, evidence, out uint hintVa);
            return footprint switch
            {
                Footprint.Managed => new RangeRuntimeProbe(RangeRuntimeStatus.OrphanedBlock,
                    "检测到本工具的运行时残留：范围扩展块已被其它工具覆盖", evidence, hintVa),
                Footprint.Unknown => new RangeRuntimeProbe(RangeRuntimeStatus.UnknownExternalPatch,
                    "检测到未知入口跳转，未做任何改动", evidence),
                _ => new RangeRuntimeProbe(RangeRuntimeStatus.NoManagedBlock, "未安装范围扩展区（正常）", evidence)
            };
        }

        // The footer exists but the block cannot be trusted. Metadata-only read
        // tells the repair dialog whether the block itself is still usable.
        int weakCount = 0;
        if (ManagedRangeRuntime.TryReadExisting(exe, verifyFootprint: false, out var weak, out _, out _) && weak != null)
        {
            weakCount = weak.Bindings.Count;
            evidence.Add($"块内元数据可读（{weakCount} 条扩展记录），可直接作为修复源");
        }

        return failure switch
        {
            RangeBlockFailure.HookOverwritten => new RangeRuntimeProbe(RangeRuntimeStatus.OverwrittenHook,
                "范围钩子被其它补丁改写，但扩展块元数据仍在", evidence, 0, weakCount),
            RangeBlockFailure.PointerMismatch => new RangeRuntimeProbe(RangeRuntimeStatus.StalePointers,
                "范围指针槽与扩展元数据不一致", evidence, 0, weakCount),
            _ => new RangeRuntimeProbe(RangeRuntimeStatus.CorruptBlock,
                "范围扩展区损坏：" + detail, evidence, 0, weakCount)
        };
    }

    /// <summary>
    /// True when the image still carries our hooks or generator pointers but
    /// the block footer is gone. Used by the save path to refuse writing a
    /// fresh block over a damaged runtime.
    /// </summary>
    public static bool HasManagedFootprint(PeFile exe)
    {
        var evidence = new List<string>();
        return ScanFootprint(exe, evidence, out _) == Footprint.Managed;
    }

    /// <summary>Known legal hook entries for all three engine generations.</summary>
    public static IReadOnlyList<uint> KnownHookEntries => KnownEntries;

    /// <summary>
    /// True when the entry is an E9 jump into the last section (our block
    /// area). Different saves may point at different trampolines, so repair
    /// must accept any such jump as our own hook.
    /// </summary>
    public static bool IsManagedHook(PeFile exe, uint entry)
    {
        if (!ManagedRangeRuntime.TryGetHookTarget(exe, entry, out uint target)) return false;
        if (exe.Sections.Count == 0) return false;
        return target >= exe.Sections[^1].VirtualAddress;
    }

    private enum Footprint { None, Managed, Unknown }

    private static Footprint ScanFootprint(PeFile exe, List<string> evidence, out uint hintVa)
    {
        hintVa = 0;
        if (exe.Sections.Count == 0) return Footprint.None;
        var last = exe.Sections[^1];
        bool unknown = false;

        foreach (uint entry in KnownEntries)
        {
            if (!ManagedRangeRuntime.TryGetHookTarget(exe, entry, out uint target)) continue;
            evidence.Add($"入口 0x{entry:X8}：E9 → 0x{target:X8}");
            if (target >= last.VirtualAddress)
            {
                hintVa = target;
                return Footprint.Managed;
            }
            unknown = true;
        }

        // Native range pointers never point into the resource section. A slot
        // that does is our old generator table, even when the footer is gone.
        for (int index = 0; index < GameBase.RangeShapeCount; index++)
        {
            uint slot = GameBase.RangeShapeTableVa + (uint)(index * 4);
            try
            {
                uint value = exe.ReadU32(slot);
                if (value < last.VirtualAddress) continue;
                evidence.Add($"指针槽 0x{slot:X8}：0x{value:X8} 指向末节（旧生成元表位置）");
                hintVa = value;
                return Footprint.Managed;
            }
            catch (ArgumentOutOfRangeException)
            {
            }
        }

        return unknown ? Footprint.Unknown : Footprint.None;
    }

    /// <summary>
    /// Repair candidates in priority order: successful-save snapshots, the
    /// transaction's pre-save backups and the current block's own metadata.
    /// Reference executables are added by the dialog.
    /// </summary>
    public static IReadOnlyList<RangeRepairSourceInfo> FindRepairSources(string root)
    {
        var sources = new List<RangeRepairSourceInfo>();
        string fullRoot = Path.GetFullPath(root);
        foreach (var snapshot in RangeRuntimeSnapshotStore.Enumerate(fullRoot))
            sources.Add(new RangeRepairSourceInfo(RangeRepairSourceKind.Snapshot,
                $"自快照 {snapshot.Id}", snapshot.StatePath, snapshot.CreatedUtc,
                snapshot.VersionText, snapshot.BindingCount));

        string exePath = Path.Combine(fullRoot, "Ekd5.exe");
        if (!File.Exists(exePath)) return sources;
        foreach (string path in Directory.EnumerateFiles(fullRoot, "Ekd5.exe.bak-range-*")
                     .OrderByDescending(File.GetLastWriteTimeUtc))
        {
            var state = RangeRepairService.LoadStateFromImage(path, File.ReadAllBytes(path));
            if (state == null) continue;
            sources.Add(new RangeRepairSourceInfo(RangeRepairSourceKind.BackupFile,
                $"备份 {Path.GetFileName(path)}", path, File.GetLastWriteTimeUtc(path),
                VersionText(state.Version), state.Bindings.Count));
        }
        try
        {
            var exe = new PeFile(exePath);
            if (ManagedRangeRuntime.TryReadExisting(exe, verifyFootprint: false, out var state, out _, out _) && state != null)
                sources.Add(new RangeRepairSourceInfo(RangeRepairSourceKind.SelfBlock,
                    "当前 EXE 的块内元数据", exePath, null,
                    VersionText(state.Version), state.Bindings.Count));
        }
        catch
        {
        }
        return sources;
    }
}
