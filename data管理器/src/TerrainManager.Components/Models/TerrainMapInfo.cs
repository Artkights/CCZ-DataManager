using System.Drawing;

namespace TerrainMapManager.Models;

/// <summary>一个地形图槽位的元数据。地图底图路径仅供只读显示，绝不写回。</summary>
public sealed class TerrainMapInfo
{
    public required string MapId { get; init; }          // M001
    public int LogicalId { get; init; }                  // 1
    public int DirectoryIndex { get; init; }             // 目录 0-based index，= LogicalId
    public int GridWidth { get; init; }
    public int GridHeight { get; init; }
    public int SegmentLength { get; init; }
    public int DecodedLength { get; init; }
    public int FileOffset { get; init; }                 // 段起始（prefix）在 Hexzmap.e5 中的绝对偏移
    public int DataOffset { get; init; }                 // 地形格首字节在 Hexzmap.e5 中的绝对偏移
    public byte PrefixW { get; init; }                   // = GridWidth * 3
    public byte PrefixH { get; init; }                   // = GridHeight * 3
    public int BasePixelWidth { get; init; }
    public int BasePixelHeight { get; init; }
    public string? ReadOnlyBaseMapPath { get; init; }    // Mxxx.JPG，只读
    public string? BaseMapWarning { get; init; }         // 底图规格不一致提示；null = 无
    public TerrainSlotState State { get; init; }

    public int CellCount => GridWidth * GridHeight;
    public int SegmentEnd => FileOffset + SegmentLength;
    public bool CanEdit => State is TerrainSlotState.Complete
                           or TerrainSlotState.LegacyRowAligned
                           or TerrainSlotState.LegacyTruncated;
    public bool CanPreview => State is TerrainSlotState.Complete
                              or TerrainSlotState.LegacyRowAligned
                              or TerrainSlotState.LegacyTruncated;
    public string DisplayName => $"地形图 {MapId} [{GridWidth}×{GridHeight}]";
}

public enum TerrainSlotState
{
    Complete,             // 标准段：DecodedLength = 宽×高 + 2
    LegacyRowAligned,     // 6.4 行对齐段，尾部有填充，可读可写
    LegacyTruncated,      // 6.4 行对齐段末尾少 2 字节；可编辑，但保存会覆盖下一段头
    MissingTerrainBlock,  // 无对应 Hexzmap 目录项（仅目录为空时兜底）
    CompressedReadOnly,   // 压缩段，暂只读
    InvalidGeometry,      // prefix 非法 / 宽×高 > 1600 / 长度未知
}
