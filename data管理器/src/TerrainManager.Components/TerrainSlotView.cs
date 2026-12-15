using TerrainMapManager.Models;

namespace TerrainMapManager.App;

/// <summary>
/// 左侧列表的一行：要么是 Hexzmap 目录项对应的地形槽，要么是“有底图但没有地形槽”的孤儿底图。
/// 图形几何一律按 48 像素 = 1 格换算，与 Hexzmap 段前缀口径一致。
/// </summary>
public sealed class TerrainSlotView
{
    /// <summary>地形槽元数据；孤儿底图使用合成对象（DirectoryIndex = -1）。</summary>
    public required TerrainMapInfo Slot { get; init; }

    public bool IsOrphan { get; init; }

    /// <summary>孤儿底图的绝对路径；地形槽为 null。</summary>
    public string? OrphanImagePath { get; init; }

    /// <summary>排序键：地形槽取目录索引，孤儿取地图编号。</summary>
    public int SortKey { get; init; }

    public int BasePixelWidth { get; init; }
    public int BasePixelHeight { get; init; }

    public string MapId => Slot.MapId;
    public int DirectoryIndex => Slot.DirectoryIndex;

    public bool HasBaseMap => !string.IsNullOrEmpty(Slot.ReadOnlyBaseMapPath) || !string.IsNullOrEmpty(OrphanImagePath);

    public string? BaseMapPath => IsOrphan ? OrphanImagePath : Slot.ReadOnlyBaseMapPath;

    /// <summary>底图像素是否是合法的 48 倍数网格。</summary>
    public bool BaseMapIsGridAligned => BasePixelWidth > 0 && BasePixelHeight > 0 &&
                                        BasePixelWidth % 48 == 0 && BasePixelHeight % 48 == 0;

    public int OrphanGridWidth => BaseMapIsGridAligned ? BasePixelWidth / 48 : 0;
    public int OrphanGridHeight => BaseMapIsGridAligned ? BasePixelHeight / 48 : 0;

    public int GridWidth => IsOrphan ? OrphanGridWidth : Slot.GridWidth;
    public int GridHeight => IsOrphan ? OrphanGridHeight : Slot.GridHeight;

    public bool HasGeometry => GridWidth is > 0 and <= 85 && GridHeight is > 0 and <= 85 &&
                               (long)GridWidth * GridHeight is > 0 and <= 1600;

    public int CellCount => HasGeometry ? GridWidth * GridHeight : 0;

    /// <summary>仅地形槽可编辑地形格；孤儿底图没有地形数据。</summary>
    public bool CanEditTerrain => !IsOrphan && Slot.CanEdit;

    /// <summary>可替换/新增底图：几何可推导即可（孤儿也允许替换）。</summary>
    public bool CanReplaceBaseMap => HasGeometry;

    /// <summary>可修复地形槽：孤儿且底图尺寸是合法 48 网格。</summary>
    public bool CanAppendSlot => IsOrphan && BaseMapIsGridAligned && HasGeometry;

    public TerrainSlotState State => Slot.State;

    public override string ToString() => TerrainListStyle.BuildLabel(this);

    /// <summary>构造孤儿底图的视图（合成 TerrainMapInfo，DirectoryIndex = -1）。</summary>
    public static TerrainSlotView ForOrphan(string mapId, int logicalId, string imagePath, int pixelWidth, int pixelHeight)
    {
        var aligned = pixelWidth > 0 && pixelHeight > 0 && pixelWidth % 48 == 0 && pixelHeight % 48 == 0;
        var gridWidth = aligned ? pixelWidth / 48 : 0;
        var gridHeight = aligned ? pixelHeight / 48 : 0;
        return new TerrainSlotView
        {
            Slot = new TerrainMapInfo
            {
                MapId = mapId,
                LogicalId = logicalId,
                DirectoryIndex = -1,
                GridWidth = gridWidth,
                GridHeight = gridHeight,
                SegmentLength = 0,
                DecodedLength = 0,
                FileOffset = 0,
                DataOffset = 0,
                PrefixW = 0,
                PrefixH = 0,
                ReadOnlyBaseMapPath = null,
                BaseMapWarning = null,
                State = TerrainSlotState.MissingTerrainBlock,
            },
            IsOrphan = true,
            OrphanImagePath = imagePath,
            SortKey = logicalId,
            BasePixelWidth = pixelWidth,
            BasePixelHeight = pixelHeight,
        };
    }
}
