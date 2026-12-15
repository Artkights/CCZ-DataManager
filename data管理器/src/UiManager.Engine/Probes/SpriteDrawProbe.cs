using Iced.Intel;
using UiManager.Core.Binary;
using UiManager.Engine.Disassembly;

namespace UiManager.Engine.Probes;

public sealed record SpriteDrawSite(int Index, ulong Address, string Bytes, string Mode,
    string CoordinatesSource, string Confidence, string Note);

/// <summary>从 U_SELECT.E5 装载链出发找「索引 12」的绘制点；证据不足一律 unresolved。</summary>
public static class SpriteDrawProbe
{
    public static IReadOnlyList<SpriteDrawSite> Find(PeImage image, int targetIndex = 12)
    {
        var index = InstructionIndex.Build(image);
        var results = new List<SpriteDrawSite>();

        // 锚点一：U_SELECT.E5 字符串出现处附近装载点（知识库 0x42BE92 / 0x43E86D）
        var loaderAnchors = new[]
        {
            0x42BE92UL, 0x43E86DUL, 0x43E782UL, 0x40D065UL
        }.Where(a => index.At(a) != null).ToArray();

        // 锚点二：立即数 12（0x0C）在装载之后的用途
        var uses = index.UsesOf(targetIndex).ToArray();

        foreach (var anchor in loaderAnchors)
        {
            var nearby = uses.Where(a => Math.Abs((long)a - (long)anchor) < 0x2000).Take(12);
            foreach (var address in nearby)
            {
                var window = index.Window(address, 18, 18);
                bool hasBlit = window.Any(i =>
                    i.Instruction.Mnemonic is Mnemonic.Call or Mnemonic.Jmp
                    && i.Instruction.GetOpKind(0) is OpKind.Immediate32 or OpKind.NearBranch32);
                if (!hasBlit) continue;

                var bytes = BitConverter.ToString(index.BytesAt(address, 16)).Replace('-', ' ');
                results.Add(new SpriteDrawSite(
                    targetIndex, address, bytes,
                    "unresolved",
                    "immediate-12-near-loader",
                    "guess",
                    "索引 12 与装载/调用链相邻，但尚未证明该调用就是四标签绘制；需人工按调用链复核"));
            }
        }

        return results.GroupBy(r => r.Address).Select(g => g.First())
            .OrderBy(r => r.Address).Take(16).ToArray();
    }
}
