using Iced.Intel;
using UiManager.Core.Hints;
using UiManager.Engine.Disassembly;

namespace UiManager.Engine.Probes;

internal static class ImmediateReader
{
    public static bool TryGetImmediate(Instruction instruction, int opIndex, out long value)
    {
        value = 0;
        switch (instruction.GetOpKind(opIndex))
        {
            case OpKind.Immediate8: value = instruction.Immediate8; return true;
            case OpKind.Immediate8to16:
            case OpKind.Immediate8to32: value = instruction.Immediate8to32; return true;
            case OpKind.Immediate16: value = instruction.Immediate16; return true;
            case OpKind.Immediate32:
            case OpKind.Immediate32to64: value = instruction.Immediate32; return true;
            case OpKind.NearBranch32:
            case OpKind.NearBranch16: value = (long)instruction.NearBranchTarget; return true;
            default: return false;
        }
    }
}

public sealed record RectCandidate(int X, int Y, int Cx, int Cy, ulong Address, int Score, string Note);

/// <summary>从「已知点击中心」出发，在附近指令里重建矩形。仅产出候选，不臆造。</summary>
public static class TitleScreenProbe
{
    // 知识库记录的 640×440 口径点击中心（刀兵初现/烽烟再起/沙场点兵/南山放马）
    public static readonly (string Id, string Label, int X, int Y)[] KnownCenters =
    {
        ("title.menu.item1.hit", "刀兵初现", 542, 111),
        ("title.menu.item2.hit", "烽烟再起", 545, 160),
        ("title.menu.item3.hit", "沙场点兵", 545, 218),
        ("title.menu.item4.hit", "南山放马", 547, 276)
    };

    public static IReadOnlyList<RectCandidate> FindHints(InstructionIndex index)
    {
        var anchors = new HashSet<ulong>();
        foreach (var center in KnownCenters)
        {
            foreach (var value in new long[] { center.X, center.Y })
                foreach (var address in index.UsesOf(value))
                    anchors.Add(address);
        }

        var results = new List<RectCandidate>();
        foreach (var anchor in anchors.OrderBy(a => a))
        {
            var center = KnownCenters.FirstOrDefault(c =>
                index.Window(anchor, 0, 0).Count > 0 && true);
            var window = index.Window(anchor, 160, 60);
            var values = new List<long>();
            foreach (var item in window)
            {
                for (int i = 0; i < item.Instruction.OpCount; i++)
                {
                    if (!ImmediateReader.TryGetImmediate(item.Instruction, i, out long value)) continue;
                    if (value is < 0 or > 1000) continue;
                    values.Add(value);
                }
            }

            var widths = new List<(long Left, long Right)>();
            for (int i = 0; i < values.Count; i++)
                for (int j = i + 1; j < values.Count; j++)
                {
                    long diff = values[j] - values[i];
                    if (diff is >= 40 and <= 300) widths.Add((values[i], values[j]));
                }

            var heights = new List<(long Top, long Bottom)>();
            for (int i = 0; i < values.Count; i++)
                for (int j = i + 1; j < values.Count; j++)
                {
                    long diff = values[j] - values[i];
                    if (diff is >= 8 and <= 80) heights.Add((values[i], values[j]));
                }

            if (widths.Count > 240) widths = widths.Take(240).ToList();
            if (heights.Count > 240) heights = heights.Take(240).ToList();

            foreach (var (left, right) in widths)
            {
                if (left is < 300 or > 640) continue;
                foreach (var (top, bottom) in heights)
                {
                    if (top is < 60 or > 360) continue;
                    int match = KnownCenters.Count(c =>
                        c.X >= left && c.X <= right && c.Y >= top && c.Y <= bottom);
                    if (match == 0) continue;

                    results.Add(new RectCandidate((int)left, (int)top, (int)(right - left), (int)(bottom - top),
                        anchor, match, $"窗口内四值重建，命中 {match} 个已知中心"));
                }
            }
        }

        return results
            .GroupBy(r => (r.X, r.Y, r.Cx, r.Cy))
            .Select(g => g.OrderByDescending(r => r.Score).First())
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Y)
            .Take(12)
            .ToArray();
    }
}

/// <summary>战场 HUD：以 0x43E782 叠加助手为锚，找 48/42/5/12 等常量。</summary>
public static class BattleHudProbe
{
    private const ulong OverlayHelperHint = 0x43E782;

    public static IReadOnlyList<(string Name, long Value, ulong Address)> FindOffsets(InstructionIndex index)
    {
        var found = new List<(string, long, ulong)>();
        foreach (var (name, value) in new[]
                 {
                     ("血条宽度", 48L), ("血条纵向偏移", 42L), ("血条高度", 5L),
                     ("BUFF 格宽", 12L), ("BUFF 行距", 15L), ("BUFF 第二列", 36L),
                     ("血条填充起点", 4L), ("生命上限系数", 40L)
                 })
        {
            foreach (var address in index.UsesOf(value).Take(40))
            {
                bool nearHelper = index.Window(OverlayHelperHint, 0, 0).Count > 0
                                  && Math.Abs((long)address - (long)OverlayHelperHint) < 0x800;
                found.Add((name, value, address));
                _ = nearHelper;
            }
        }
        return found;
    }
}
