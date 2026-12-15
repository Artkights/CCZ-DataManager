using DataManager.Core.Binary;
using DataManager.Core.Editing;
using DataManager.Core.Scanner;
using DataManager.Core.Models;

namespace DataManager.Core.Domain;

/// <summary>
/// 6.6 宝物/装备特效的独立后缀类型表（Ekd5.exe +0x4CB6BA）。
/// 每特效号 1 字节，索引 特效号-0x1A（0x1A..0x87）；该字节同时被质变 ×3/2 门控读取，
/// 与个人/兵种特效的“名称槽 +0x0F 后缀码”是两套体系，不得混用。
/// </summary>
public sealed record ItemEffectSuffixSlot(int EffectId, int TypeCode);

public static class ItemEffectSuffixService
{
    /// <summary>Ekd5.exe file offset; the disassembly operand is the VA 0x004CB6BA (file = VA - 0x400000).</summary>
    public const long SuffixTableOffset = 0xCB6BA;
    public const int FirstEffectId = 0x1A;
    public const int LastEffectId = 0x87;

    public static IReadOnlyList<ItemEffectSuffixSlot> Read(ProjectWorkspace workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (string.IsNullOrWhiteSpace(workspace.RootPath)) return Array.Empty<ItemEffectSuffixSlot>();
        var path = ProjectFileLocator.Resolve(workspace.RootPath, "Ekd5.exe");
        if (!File.Exists(path)) return Array.Empty<ItemEffectSuffixSlot>();
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length <= SuffixTableOffset) return Array.Empty<ItemEffectSuffixSlot>();
        var result = new List<ItemEffectSuffixSlot>();
        for (var id = FirstEffectId; id <= LastEffectId; id++)
        {
            var offset = SuffixTableOffset + (id - FirstEffectId);
            if (offset >= bytes.Length) break;
            result.Add(new ItemEffectSuffixSlot(id, bytes[(int)offset]));
        }
        return result;
    }

    public static bool TryGetTypeCode(ProjectWorkspace workspace, int effectId, out int typeCode)
    {
        typeCode = -1;
        if (effectId < FirstEffectId || effectId > LastEffectId) return false;
        var slot = Read(workspace).FirstOrDefault(item => item.EffectId == effectId);
        if (slot == null) return false;
        typeCode = slot.TypeCode;
        return true;
    }

    /// <summary>宝物特效后缀类型显示名，口径来自 6.6装备特效后缀类型与质变门控.md。</summary>
    public static string Name(int typeCode) => typeCode switch
    {
        0x00 => "无后缀（--）",
        0x01 => "+N（值 255 显示“杀”）",
        0x02 => "+N%",
        0x03 => "-N%",
        0x04 => "N%",
        0x05 => "N",
        0x06 => "N次",
        0x07 => "策略名",
        0x08 => "属性名",
        0x09 => "五属性组合",
        0x0A => "位掩码 0x3F",
        0x0B => "位掩码 0x1F",
        0x0C => "范围/形状名",
        0x0D => "阵型/范围名",
        0x0E => "地形名",
        0x0F => "攻击/策略/ALL",
        0x10 => "攻击/策略/ALL（补丁扩展）",
        0x11 or 0x13 => "名称解析（补丁扩展）",
        _ => $"未定义 0x{typeCode:X2}"
    };

    /// <summary>该类型值 &lt; 7 时会应用质变 ×3/2；用于显示/写入前提示。</summary>
    public static bool AffectsMaterialGrowth(int typeCode) => typeCode < 7;

    public static string Describe(int typeCode)
        => $"0x{typeCode:X2} {Name(typeCode)}" +
           (AffectsMaterialGrowth(typeCode) ? "（同时触发质变 ×3/2 门控）" : string.Empty);
}