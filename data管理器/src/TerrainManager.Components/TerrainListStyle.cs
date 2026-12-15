using System.Drawing;
using System.Text;
using TerrainMapManager.Core;
using TerrainMapManager.Models;

namespace TerrainMapManager.App;

/// <summary>
/// 左栏列表的标签、颜色与提示文本。规则：状态后缀永远显式，
/// 缺底图/底图不符/无地形槽一样展示，不隐藏任何编号。
/// </summary>
public static class TerrainListStyle
{
    public static string BuildLabel(TerrainSlotView view)
    {
        var suffix = BuildSuffix(view);
        return suffix.Length == 0 ? view.MapId : $"{view.MapId} {suffix}";
    }

    public static Color GetColor(TerrainSlotView view, bool selected)
    {
        if (selected) return SystemColors.HighlightText;
        if (view.IsOrphan) return view.BaseMapIsGridAligned ? ManagerUiStyle.WarningColor : ManagerUiStyle.ReadOnlyColor;

        return view.State switch
        {
            TerrainSlotState.CompressedReadOnly => ManagerUiStyle.ReadOnlyColor,
            TerrainSlotState.InvalidGeometry => ManagerUiStyle.ReadOnlyColor,
            TerrainSlotState.MissingTerrainBlock => ManagerUiStyle.ReadOnlyColor,
            TerrainSlotState.LegacyTruncated => ManagerUiStyle.WarningColor,
            TerrainSlotState.LegacyRowAligned => ManagerUiStyle.WarningColor,
            _ => !view.HasBaseMap
                ? ManagerUiStyle.ReadOnlyColor
                : string.IsNullOrEmpty(view.Slot.BaseMapWarning) ? ManagerUiStyle.SavedColor : ManagerUiStyle.WarningColor,
        };
    }

    private static string BuildSuffix(TerrainSlotView view)
    {
        if (view.IsOrphan)
            return view.BaseMapIsGridAligned
                ? $"[无地形槽] {view.OrphanGridWidth}×{view.OrphanGridHeight}"
                : "[无地形槽] 非48倍数";

        switch (view.State)
        {
            case TerrainSlotState.CompressedReadOnly: return "[压缩只读]";
            case TerrainSlotState.InvalidGeometry: return "[段尺寸异常]";
            case TerrainSlotState.MissingTerrainBlock: return "[无地形块]";
            case TerrainSlotState.LegacyTruncated: return "[旧版缺2字节]";
            case TerrainSlotState.LegacyRowAligned: return "[旧版行对齐]";
        }

        if (!view.HasBaseMap) return "[缺底图]";
        if (!view.BaseMapIsGridAligned)
            return $"[底图不符 {view.BasePixelWidth}×{view.BasePixelHeight}非48倍数]";
        if (view.BasePixelWidth / 48 != view.GridWidth || view.BasePixelHeight / 48 != view.GridHeight)
            return $"[底图不符 {view.BasePixelWidth / 48}×{view.BasePixelHeight / 48}≠{view.GridWidth}×{view.GridHeight}]";
        return string.Empty;
    }

    public static string BuildTooltip(TerrainSlotView view)
    {
        var text = new StringBuilder(BuildLabel(view));

        if (view.IsOrphan)
        {
            text.Append('\n').Append($"孤儿底图：{view.BaseMapPath}");
            text.Append('\n').Append($"像素 {view.BasePixelWidth}×{view.BasePixelHeight}");
            text.Append('\n').Append(view.CanAppendSlot
                ? $"可点「修复地形槽」：在 Hexzmap 末尾追加 {view.OrphanGridWidth}×{view.OrphanGridHeight} 全 0（平原）段，并把底图改名为新段号。"
                : "底图尺寸不是 48 的整数倍，无法据其推导地形网格，请先换成 48 倍数的图片。");
            return text.ToString();
        }

        text.Append('\n').Append($"Hexzmap 目录项 #{view.DirectoryIndex}：段 {view.GridWidth}×{view.GridHeight}，" +
                                 $"段长 {view.Slot.SegmentLength} B，偏移 0x{view.Slot.FileOffset:X6}");

        if (!string.IsNullOrEmpty(view.Slot.BaseMapWarning))
            text.Append('\n').Append("底图警告：").Append(view.Slot.BaseMapWarning);

        switch (view.State)
        {
            case TerrainSlotState.LegacyRowAligned:
                text.Append('\n').Append("旧版 6.4 行对齐段：可编辑，尾部填充保持原样。");
                break;
            case TerrainSlotState.LegacyTruncated:
                text.Append('\n').Append("旧版行对齐段末尾缺 2 字节：可编辑；保存会把最后 2 格写入下一段尺寸头，可能损坏下一张。建议先点“修复旧版”。");
                break;
            case TerrainSlotState.CompressedReadOnly:
                text.Append('\n').Append("压缩段：当前只读，仅可浏览。");
                break;
            case TerrainSlotState.InvalidGeometry:
                text.Append('\n').Append("段尺寸异常：无法推导网格，仅可查看编号与底图。");
                break;
            case TerrainSlotState.MissingTerrainBlock:
                text.Append('\n').Append("目录中没有可信地形块（目录可能在此处中止）。");
                break;
        }

        if (!view.HasBaseMap)
            text.Append('\n').Append(view.HasGeometry
                ? $"底图缺失：可点「替换底图」新建 Map/{view.MapId}.JPG，画布 {view.GridWidth * 48}×{view.GridHeight * 48}。"
                : "底图缺失，且地形网格不可推导。");
        else if (view.HasGeometry)
            text.Append('\n').Append($"底图：{view.BaseMapPath}");

        return text.ToString();
    }

    /// <summary>行高 = max(设计行高 22 按 DPI 缩放, 字体实际行高 + 上下留白)。</summary>
    public static int ComputeRowHeight(Font font, int dpi)
    {
        var designed = 22 * dpi / 96;
        var textHeight = (int)Math.Ceiling(font.GetHeight(dpi));
        return Math.Max(Math.Max(1, designed), textHeight + 4 * dpi / 96);
    }
}
