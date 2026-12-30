using DataManager.Core.Binary;
using DataManager.Core.Models;
using DataManager.Core.Editing;

namespace DataManager.Core.Domain;

/// <summary>
/// Per-effect treasure/equipment suffix type table.
///
/// 6.6: Ekd5.exe +0x4CB6BA, one byte per effect id 0x1A..0x87.
/// 6.4: Ekd5.exe +0x462309 (file +0x61709), one byte per effect id 0x1A..0x7F;
///      the extension pool 0x80..0xFE is supplied by the dedicated code cave
///      table at VA 0x41A540 (file +0x19940) when the current base carries the
///      suffix-extension patch.
/// 6.5: no independently verified treasure suffix table in the current profile.
///
/// The type code is not the personal/job name-slot +0x0F suffix byte.
/// </summary>
public sealed record ItemEffectSuffixSlot(
    int EffectId,
    int TypeCode,
    long FileOffset = -1,
    long TableOffset = -1,
    bool IsWritable = false);

public static class ItemEffectSuffixService
{
    /// <summary>Ekd5.exe file offset for the 6.6 table; disassembly uses VA 0x004CB6BA.</summary>
    public const long SuffixTableOffset66 = 0xCB6BA;
    /// <summary>Ekd5.exe file offset for the 6.4 table; disassembly uses VA 0x00462309.</summary>
    public const long SuffixTableOffset64 = 0x61709;
    /// <summary>Ekd5.exe file offset for the 6.4 extension pool; VA 0x0041A540.</summary>
    public const long SuffixExtensionOffset64 = 0x19940;
    public const int FirstEffectId = 0x1A;
    public const int LastEffectId66 = 0x87;
    public const int LastEffectId64 = 0x7F;
    public const int ExtensionFirstEffectId64 = 0x80;
    public const int ExtensionLastEffectId64 = 0xFE;

    public static IReadOnlyList<ItemEffectSuffixSlot> Read(ProjectWorkspace workspace, string? version = null)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (string.IsNullOrWhiteSpace(workspace.RootPath)) return Array.Empty<ItemEffectSuffixSlot>();
        var path = ProjectFileLocator.Resolve(workspace.RootPath, "Ekd5.exe");
        if (!File.Exists(path)) return Array.Empty<ItemEffectSuffixSlot>();
        var bytes = File.ReadAllBytes(path);
        return NormalizeVersion(version) switch
        {
            "6.4" => ReadRange(bytes, SuffixTableOffset64, FirstEffectId, LastEffectId64, writable: true)
                .Concat(HasComputedSuffix64(bytes)
                    ? Enumerable.Range(0x80, 127).Select(id => new ItemEffectSuffixSlot(id, id is 0x82 or 0xAB or 0xAC ? 2 : 1))
                    : HasSuffixExtension(bytes)
                    ? ReadRange(bytes, SuffixExtensionOffset64, ExtensionFirstEffectId64,
                        ExtensionLastEffectId64, writable: true, tableOffsetOverride: SuffixExtensionOffset64)
                    : [])
                .ToArray(),
            "6.6" => ReadRange(bytes, SuffixTableOffset66, FirstEffectId, LastEffectId66, writable: true),
            _ => Array.Empty<ItemEffectSuffixSlot>()
        };
    }

    public static bool TryGetTypeCode(ProjectWorkspace workspace, int effectId, out int typeCode)
    {
        var version = workspace.ActiveProfile.Profile.Version;
        return TryGetTypeCode(workspace, effectId, out typeCode, version);
    }

    public static bool TryGetTypeCode(ProjectWorkspace workspace, int effectId, out int typeCode, string? version)
    {
        typeCode = -1;
        var slot = Read(workspace, version).FirstOrDefault(item => item.EffectId == effectId);
        if (slot == null) return false;
        typeCode = slot.TypeCode;
        return true;
    }

    /// <summary>Display name for the 6.4/6.6 item-effect suffix type code.</summary>
    public static string Name(int typeCode, string? version = null)
    {
        if (typeCode is < 0 or > byte.MaxValue) return "未定义";
        return NormalizeVersion(version) == "6.4"
            ? typeCode switch
            {
                0x00 => "无后缀（--）",
                0x01 => "+N",
                0x02 => "+N%",
                0x03 => "-N%",
                0x04 => "N%",
                0x05 => "N",
                0x06 => "组合/名称（6.4 实测 0x06）",
                0x07 => "策略名（6.4 实测 0x07）",
                _ => $"未定义 0x{typeCode:X2}"
            }
            : typeCode switch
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
    }

    public static bool AffectsMaterialGrowth(int typeCode) => typeCode < 7;

    public static string Describe(int typeCode, string? version = null)
        => $"0x{typeCode:X2} {Name(typeCode, version)}" +
           (AffectsMaterialGrowth(typeCode) ? "（同时触发质变 ×3/2 门控）" : string.Empty);

    public static bool IsWritable(string? version)
        => NormalizeVersion(version) is "6.4" or "6.6";

    public static IReadOnlyList<byte> Choices(string? version)
        => NormalizeVersion(version) == "6.4"
            ? Enumerable.Range(0, 7).Select(value => (byte)value).ToArray()
            : NormalizeVersion(version) == "6.6"
                ? Enumerable.Range(0, 0x12).Select(value => (byte)value).ToArray()
                : [];

    /// <summary>Preview a treasure suffix type write; no file is changed here.</summary>
    public static EngineEffectSlotEdit Preview(ProjectWorkspace workspace, int effectId, byte newTypeCode,
        string? version = null)
    {
        var normalizedVersion = NormalizeVersion(version);
        var slot = Read(workspace, normalizedVersion).FirstOrDefault(item => item.EffectId == effectId);
        if (slot == null)
            return new EngineEffectSlotEdit(string.Empty, -1, [], [], "宝物后缀",
                $"{normalizedVersion} 没有特效 {effectId} 的宝物后缀类型槽。");
        if (!slot.IsWritable)
            return new EngineEffectSlotEdit(string.Empty, slot.FileOffset, [], [], "宝物后缀",
                "该基底的宝物后缀类型表当前只读。");
        if (newTypeCode > Choices(normalizedVersion).Max())
            return new EngineEffectSlotEdit(string.Empty, slot.FileOffset, [], [], "宝物后缀",
                $"宝物后缀类型 0x{newTypeCode:X2} 超出 {normalizedVersion} 已验证范围。");
        var bytes = File.ReadAllBytes(ProjectFileLocator.Resolve(workspace.RootPath, "Ekd5.exe"));
        if (slot.FileOffset < 0 || slot.FileOffset >= bytes.LongLength)
            return new EngineEffectSlotEdit(string.Empty, slot.FileOffset, [], [], "宝物后缀",
                "宝物后缀类型槽超出 Ekd5.exe。");
        var before = new[] { bytes[checked((int)slot.FileOffset)] };
        if (before[0] == newTypeCode)
            return new EngineEffectSlotEdit(ProjectFileLocator.Resolve(workspace.RootPath, "Ekd5.exe"),
                slot.FileOffset, before, before, "宝物后缀");
        return new EngineEffectSlotEdit(ProjectFileLocator.Resolve(workspace.RootPath, "Ekd5.exe"),
            slot.FileOffset, before, [newTypeCode], "宝物后缀");
    }

    private static IReadOnlyList<ItemEffectSuffixSlot> ReadRange(byte[] bytes, long tableOffset,
        int firstEffectId, int lastEffectId, bool writable, long? tableOffsetOverride = null)
    {
        var result = new List<ItemEffectSuffixSlot>();
        for (var id = firstEffectId; id <= lastEffectId; id++)
        {
            var offset = tableOffset + (id - firstEffectId);
            if (offset < 0 || offset >= bytes.LongLength) break;
            result.Add(new ItemEffectSuffixSlot(id, bytes[checked((int)offset)], offset,
                tableOffsetOverride ?? tableOffset, writable));
        }
        return result;
    }

    // 洗隋 computes the type from the normalized selector. 0x19940 is unused here.
    private static bool HasComputedSuffix64(byte[] bytes) =>
        bytes.Length > 0x615C1 &&
        bytes.AsSpan(0x615BD, 5).SequenceEqual(Convert.FromHexString("E9C182FBFF")) &&
        bytes.AsSpan(0x19883, 11).SequenceEqual(Convert.FromHexString("3C65760B2C66E98E440100")) &&
        bytes.AsSpan(0x2DD1C, 5).SequenceEqual(Convert.FromHexString("E93F280000")) &&
        bytes.AsSpan(0x30560, 31).SequenceEqual(Convert.FromHexString("B9010000003C02740C3C2B74083C2C0F852493FEFFB902000000E91A93FEFF"));

    private static bool HasSuffixExtension(byte[] bytes)
    {
        const long patchOffset = 0x615BD;
        const long stubOffset = 0x19883;
        const long tableOffset = 0x19940;
        if (bytes.Length < tableOffset + 0x7F || patchOffset + 5 > bytes.Length || stubOffset + 8 > bytes.Length)
            return false;
        if (bytes[patchOffset] != 0xE9 || bytes[stubOffset] != 0x3C || bytes[stubOffset + 1] != 0x65)
            return false;
        return true;
    }

    private static string NormalizeVersion(string? version)
    {
        if (version?.StartsWith("6.4", StringComparison.Ordinal) == true) return "6.4";
        if (version?.StartsWith("6.6", StringComparison.Ordinal) == true) return "6.6";
        return "6.5";
    }
}
