using System.Drawing;

namespace TerrainMapManager.Models;

/// <summary>30 类引擎地形 ID → 名称 → ARGB。色值互不重复，规避原 16 色板撞色问题。
/// HasArt 标记素材库中有贴图的 15 类。</summary>
public sealed record TerrainCategory(byte Id, string Name, int Argb, bool HasArt)
{
    public Color Color => Color.FromArgb(Argb);
}

public static class TerrainPalette
{
    public const int TerrainTypeCount = 30;

    // HasArt=true = 素材库有贴图的 15 类：0/1/2/3/4/5/6/7/9/10/11/12/13/16/29
    private static readonly TerrainCategory[] Categories =
    {
        new(0,  "平原",   unchecked((int)0xFF5E8C4A), true),
        new(1,  "草原",   unchecked((int)0xFF7FB069), true),
        new(2,  "树林",   unchecked((int)0xFF2F6B3C), true),
        new(3,  "荒地",   unchecked((int)0xFF9B8B5E), true),
        new(4,  "山地",   unchecked((int)0xFF8A7B5C), true),
        new(5,  "岩山",   unchecked((int)0xFF6F6F63), true),
        new(6,  "山崖",   unchecked((int)0xFF565A5E), true),
        new(7,  "雪原",   unchecked((int)0xFFE8EEF2), true),
        new(8,  "桥梁",   unchecked((int)0xFFA9764A), false),
        new(9,  "浅滩",   unchecked((int)0xFFCBB68A), true),
        new(10, "沼泽",   unchecked((int)0xFF6E7F4A), true),
        new(11, "池塘",   unchecked((int)0xFF3E8FBF), true),
        new(12, "小河",   unchecked((int)0xFF2F7FC4), true),
        new(13, "大河",   unchecked((int)0xFF1F5FA8), true),
        new(14, "栅栏",   unchecked((int)0xFF8D6E43), false),
        new(15, "城墙",   unchecked((int)0xFF6E6E72), false),
        new(16, "城内",   unchecked((int)0xFFC9A24B), true),
        new(17, "城门",   unchecked((int)0xFFB07A2A), false),
        new(18, "城池",   unchecked((int)0xFFD2B04A), false),
        new(19, "关隘",   unchecked((int)0xFF8C6239), false),
        new(20, "鹿砦",   unchecked((int)0xFF8FA05A), false),
        new(21, "村庄",   unchecked((int)0xFFB58B5A), false),
        new(22, "兵营",   unchecked((int)0xFF9C6B4A), false),
        new(23, "民居",   unchecked((int)0xFFC2A273), false),
        new(24, "宝物库", unchecked((int)0xFFD4AF37), false),
        new(25, "水池",   unchecked((int)0xFF4A90C2), false),
        new(26, "火",     unchecked((int)0xFFE24A2A), false),
        new(27, "船",     unchecked((int)0xFF7A6A52), false),
        new(28, "祭坛",   unchecked((int)0xFFB05FC0), false),
        new(29, "地下",   unchecked((int)0xFF4A4A63), true),
    };

    public static IReadOnlyList<TerrainCategory> All => Categories;

    public static Color ColorOf(byte id)
        => id < Categories.Length ? Categories[id].Color : Color.Magenta;

    public static string NameOf(byte id)
        => id < Categories.Length ? Categories[id].Name : $"未知({id})";

    // 供测试验证 30 色互不撞色
    public static bool HasDuplicateColors()
        => Categories.Select(c => c.Argb).Distinct().Count() != Categories.Length;
}
