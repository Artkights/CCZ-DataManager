using Iced.Intel;
using TransformManager.App;
using TierManager.App;

namespace EngineGrowth.Core;

public sealed record GrowthCaveReservation(uint Address, int Length, string Owner);

/// <summary>Old TMR1/TIER1 markers own their full recorded cave, not only used code.</summary>
public static class GrowthCaveAllocator
{
    internal const int NameStart = 0x9D9A0;
    internal const int NameEnd64 = NameStart + 127 * 16;
    internal static bool SameNamePool(byte[] left, byte[] right) =>
        left.AsSpan(NameStart, NameEnd64 - NameStart).SequenceEqual(right.AsSpan(NameStart, NameEnd64 - NameStart));

    public static IReadOnlyList<GrowthCaveReservation> ReadReservations(PeFile pe, GameBase game, TierProfile tiers)
    {
        var result = new List<GrowthCaveReservation>();
        if (game.IsPatched && game.Cave is { } cave)
            result.Add(new(cave.Address, cave.Length, "质变"));
        // Include every valid tier marker, including legacy full-cave reservations.
        foreach (var section in pe.Sections.Where(s => s.IsExecutable))
        {
            int start = pe.VaToOffset(section.VirtualAddress);
            int length = (int)Math.Min(section.MappedSize, (uint)(pe.Bytes.Length - start));
            for (int i = 0; i + 5 <= length; i++)
            {
                if (!pe.Bytes.AsSpan(start + i, 5).SequenceEqual("TIER1"u8)) continue;
                if (new MarkerReader(pe, section.VirtualAddress + (uint)i).TryRead(out var marker))
                    result.Add(new(marker.CaveVa, checked((int)marker.CaveLength), "档位"));
            }
        }
        if (tiers.HasMarker && !result.Any(r => r.Owner == "档位" && r.Address == tiers.CaveVa))
            result.Add(new(tiers.CaveVa, tiers.CaveLength, "档位"));
        return result.Distinct().ToArray();
    }

    public static void ValidateReservations(PeFile pe, IReadOnlyList<GrowthCaveReservation> reserved)
    {
        foreach (var item in reserved)
        {
            if (item.Length <= 0 || !pe.TryVaToOffset(item.Address, out int start) ||
                start < 0 || item.Length > pe.Bytes.Length - start ||
                !pe.SectionOf(item.Address).IsExecutable ||
                (ulong)item.Address + (uint)item.Length > (ulong)pe.SectionOf(item.Address).VirtualAddress + pe.SectionOf(item.Address).MappedSize)
                throw new InvalidDataException($"{item.Owner}记录的代码洞无效，停止写入。");
        }
        for (int i = 0; i < reserved.Count; i++)
            for (int j = i + 1; j < reserved.Count; j++)
                if (Overlaps(reserved[i].Address, reserved[i].Length, reserved[j].Address, reserved[j].Length))
                    throw new InvalidDataException("既有质变/档位补丁的代码洞所有权重叠，请恢复安装前备份后重新设置；不会覆盖现有补丁。");
    }

    internal static (GrowthCaveReservation Rule, GrowthCaveReservation? Tier) Plan(
        PeFile pe, IReadOnlyList<GrowthCaveReservation> reserved, int required, int indexed, bool needTier)
    {
        // Simulate both blocks before preparing any write. If the usual slack
        // fragments the remaining space, retry with the exact TMR1 footprint.
        int smallest = Math.Max(600, Math.Min(indexed, required));
        int normal = required > 4096 ? smallest : required;
        int preferred = Math.Max(1024, checked((normal + 255) / 256 * 256));
        foreach (int size in new[] { preferred, Math.Max(600, normal), smallest }.Distinct())
        {
            var rule = FindAvailable(pe, reserved, size, "质变");
            if (rule == null) continue;
            if (!needTier) return (rule, null);
            var tier = FindAvailable(pe, [.. reserved, rule], 1024, "档位");
            if (tier != null) return (rule, tier);
        }
        var need = needTier ? "，另需档位 1024 字节" : "";
        throw new InvalidDataException($"质变至少需要连续 {smallest} 字节{need}。排除名称表、已有补丁和被引用区后没有足够空间，请减少规则段数。");
    }

    public static GrowthCaveReservation Allocate(PeFile pe, IReadOnlyList<GrowthCaveReservation> reserved,
        int length, string owner)
        => FindAvailable(pe, reserved, length, owner)
            ?? throw new InvalidDataException($"没有可供{owner}使用的 {length} 字节独立安全代码洞；已有补丁保留整段所有权，不能覆盖。");

    public static GrowthCaveReservation? FindAvailable(PeFile pe, IReadOnlyList<GrowthCaveReservation> reserved,
        int length, string owner)
    {
        ValidateReservations(pe, reserved);
        // Fixed names end with padding. A zero run may start INSIDE the last
        // slot, even when the only machine reference points to the pool base.
        // Never lend these bytes to a growth patch, even on an empty pool.
        bool extended64 = GameBase.HasExtendedNames64(pe);
        var blocked = new List<(int Start, int End)>
        {
            (NameStart, extended64 ? NameEnd64 : NameStart + 230 * 16),
            (0x9F800, 0x9F800 + 368),
            (0x61709, 0x6176F + 101)
        };
        if (extended64)
        {
            blocked.Add((0xD0D60, 0xD0D60 + 180 * 16));
            blocked.Add((0x19940, 0x19940 + 127));
        }
        else blocked.Add((0x9E800, 0x9E800 + 255 * 16));
        foreach (var block in reserved)
        {
            int pos = pe.VaToOffset(block.Address);
            blocked.Add((pos, pos + block.Length));
        }
        blocked.Sort((a,b) => a.Start.CompareTo(b.Start));
        var absolute = new List<uint>();
        var sections = pe.Sections.Where(s => s.IsExecutable).ToArray();
        // Treat address-shaped data anywhere in the PE as an absolute reference.
        for (int i = 0; i + 4 <= pe.Bytes.Length; i++)
        {
            uint value = BitConverter.ToUInt32(pe.Bytes, i);
            foreach (var section in sections)
                if (value >= section.VirtualAddress && value < (ulong)section.VirtualAddress + section.MappedSize)
                { absolute.Add(value); break; }
        }
        var targets = new List<uint>();
        foreach (var section in sections)
        {
            var decoder = Decoder.Create(32, new ByteArrayCodeReader(pe.Bytes,
                (int)section.RawPointer, (int)section.MappedSize), section.VirtualAddress, DecoderOptions.None);
            ulong end = (ulong)section.VirtualAddress + section.MappedSize;
            while (decoder.IP < end)
            {
                var ins = decoder.Decode();
                if (ins.Length == 0) break;
                if (ins.IsInvalid || ins.FlowControl is not (FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch or FlowControl.Call)) continue;
                for (int op = 0; op < ins.OpCount; op++)
                    if (ins.GetOpKind(op) is OpKind.NearBranch16 or OpKind.NearBranch32 or OpKind.NearBranch64)
                        targets.Add((uint)ins.NearBranchTarget);
            }
        }
        absolute.AddRange(targets); absolute.Sort();
        bool Referenced(uint va, int count)
        {
            int index = absolute.BinarySearch(va); if (index < 0) index = ~index;
            return index < absolute.Count && absolute[index] < (ulong)va + (uint)count;
        }
        GrowthCaveReservation? best = null;
        int bestRun = int.MaxValue;
        foreach (var section in sections)
        {
            if (section.RawSize > (ulong)section.MappedSize + 0x1000) continue;
            int start = (int)section.RawPointer;
            int end = Math.Min(pe.Bytes.Length, start + (int)section.MappedSize);
            int cursor = start;
            // Scan free intervals separately: even a single uniform run can
            // span slots, historical reservations and unrelated padding.
            void ScanUntil(int stop)
            {
                while (cursor < stop)
                {
                    int first = cursor++;
                    byte fill = pe.Bytes[first];
                    if (fill is not (0 or 0x90 or 0xCC)) continue;
                    while (cursor < stop && pe.Bytes[cursor] == fill) cursor++;
                    int run = cursor - first;
                    uint address = section.VirtualAddress + (uint)(first - start);
                    if (run < length || run >= bestRun || Referenced(address, run)) continue;
                    best = new(address, length, owner);
                    bestRun = run; // preserve long contiguous runs for later growth
                }
            }
            foreach (var block in blocked)
            {
                if (block.End <= cursor) continue;
                if (block.Start >= end) break;
                ScanUntil(block.Start);
                cursor = Math.Max(cursor, block.End);
            }
            ScanUntil(end);
        }
        return best;
    }

    private static bool Overlaps(uint a, int alen, uint b, int blen)
        => a < (ulong)b + (uint)blen && b < (ulong)a + (uint)alen;
}
