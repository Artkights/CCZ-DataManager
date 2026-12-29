using System.Globalization;
using TerrainMapManager.Models;

namespace TerrainMapManager.Core;

/// <summary>扫描地形图槽位：以 Hexzmap 目录项为主表（含 M000），底图 Mxxx 图片仅作可选参照。
/// 编号规范化 M{D3}（M001），大小写去重；目录 index=LogicalId（M001→index 1）。
/// 6.4 式「4 字节行对齐」段按 HexSegmentCodec.ClassifySegmentLayout 识别：
/// 尾部有填充→可编辑；末尾少 2 字节→只读预览。底图规格不一致只产生警告，不阻断地形编辑。</summary>
public sealed class TerrainCatalog
{
    private readonly ReadOnlyBaseMapSource _baseMaps;

    public TerrainCatalog(ReadOnlyBaseMapSource baseMaps)
    {
        _baseMaps = baseMaps;
    }

    public string NormalizeMapId(string? mapId)
    {
        if (string.IsNullOrWhiteSpace(mapId)) return string.Empty;
        var text = mapId.Trim();
        if (text.Length < 2 || (text[0] != 'M' && text[0] != 'm')) return string.Empty;
        if (!int.TryParse(text.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < 0)
            return string.Empty;
        return $"M{n:000}";
    }

    /// <summary>构建全部地形图槽位。baseMapDir 只读扫描底图；hexEntries 来自 Hexzmap.e5 目录。</summary>
    public IReadOnlyList<TerrainMapInfo> Build(string baseMapDir, IReadOnlyList<HexDirectoryEntry> hexEntries)
    {
        var baseMaps = ScanBaseMaps(baseMapDir);

        // 目录为空才退回按底图编号列出，保证损坏/空容器仍可浏览底图。
        if (hexEntries.Count == 0) return BuildBaseMapFallback(baseMaps);

        var result = new List<TerrainMapInfo>(hexEntries.Count);
        for (var id = 0; id < hexEntries.Count; id++)
        {
            var entry = hexEntries[id];
            var (gw, gh) = HexSegmentCodec.ReadDimensions(_hexFileBytes ?? Array.Empty<byte>(), entry);
            var layout = HexSegmentCodec.ClassifySegmentLayout(gw, gh, entry.DecodedLength);

            var state = !entry.IsUncompressed
                ? TerrainSlotState.CompressedReadOnly
                : layout switch
                {
                    HexSegmentCodec.HexSegmentLayout.Standard => TerrainSlotState.Complete,
                    HexSegmentCodec.HexSegmentLayout.LegacyRowAligned => TerrainSlotState.LegacyRowAligned,
                    HexSegmentCodec.HexSegmentLayout.LegacyTruncated => TerrainSlotState.LegacyTruncated,
                    _ => TerrainSlotState.InvalidGeometry,
                };

            var hasBase = baseMaps.TryGetValue(id, out var baseMap);
            var warning = hasBase ? BuildBaseMapWarning(baseMap.W, baseMap.H, gw, gh) : null;

            result.Add(new TerrainMapInfo
            {
                MapId = $"M{id:000}", LogicalId = id, DirectoryIndex = id,
                GridWidth = gw, GridHeight = gh,
                SegmentLength = entry.SegmentLength, DecodedLength = entry.DecodedLength,
                FileOffset = entry.FileOffset,
                DataOffset = checked(entry.FileOffset + HexSegmentCodec.PrefixSize),
                PrefixW = gw is > 0 and <= 85 ? (byte)(gw * 3) : (byte)0,
                PrefixH = gh is > 0 and <= 85 ? (byte)(gh * 3) : (byte)0,
                BasePixelWidth = baseMap.W, BasePixelHeight = baseMap.H,
                ReadOnlyBaseMapPath = hasBase ? baseMap.Path : null,
                BaseMapWarning = warning,
                State = state,
            });
        }

        return result;
    }

    private Dictionary<int, (string Path, int W, int H)> ScanBaseMaps(string baseMapDir)
    {
        // 同一 LogicalId 去重，按路径排序保证确定性。
        var baseMaps = new Dictionary<int, (string Path, int W, int H)>();
        if (!Directory.Exists(baseMapDir)) return baseMaps;

        foreach (var file in Directory.EnumerateFiles(baseMapDir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            if (!IsImageFile(file)) continue;

            var stem = Path.GetFileNameWithoutExtension(file);
            var mapId = NormalizeMapId(stem);
            if (string.IsNullOrEmpty(mapId)) continue;
            var id = int.Parse(mapId.AsSpan(1), CultureInfo.InvariantCulture);

            if (!ReadOnlyBaseMapSource.TryReadDimensions(file, out var pw, out var ph)) continue;
            _baseMaps.RegisterBaseMap(file);
            baseMaps.TryAdd(id, (file, pw, ph));
        }

        return baseMaps;
    }

    private IReadOnlyList<TerrainMapInfo> BuildBaseMapFallback(Dictionary<int, (string Path, int W, int H)> baseMaps)
    {
        var result = new List<TerrainMapInfo>();
        if (baseMaps.Count == 0) return result;

        var maxId = baseMaps.Keys.Max();
        for (var id = 0; id <= maxId; id++)
        {
            var hasBase = baseMaps.TryGetValue(id, out var baseMap);
            result.Add(new TerrainMapInfo
            {
                MapId = $"M{id:000}", LogicalId = id, DirectoryIndex = id,
                GridWidth = 0, GridHeight = 0, SegmentLength = 0, DecodedLength = 0,
                FileOffset = 0, DataOffset = 0,
                BasePixelWidth = baseMap.W, BasePixelHeight = baseMap.H,
                ReadOnlyBaseMapPath = hasBase ? baseMap.Path : null,
                State = TerrainSlotState.MissingTerrainBlock,
            });
        }

        return result;
    }

    private static string? BuildBaseMapWarning(int pixelW, int pixelH, int gridW, int gridH)
    {
        if (gridW <= 0 || gridH <= 0) return null;
        if (pixelW % 48 != 0 || pixelH % 48 != 0)
            return $"底图 {pixelW}×{pixelH} 非 48 倍数（仅影响叠加显示）";
        if (pixelW / 48 != gridW || pixelH / 48 != gridH)
            return $"底图 {pixelW / 48}×{pixelH / 48} ≠ 段 {gridW}×{gridH}（仅影响叠加显示）";
        return null;
    }

    private static bool IsImageFile(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase);
    }

    private byte[]? _hexFileBytes;

    /// <summary>注入 Hexzmap.e5 原始字节供 prefix 读取（构建前调用）。</summary>
    public TerrainCatalog WithHexBytes(byte[] hexFileBytes)
    {
        _hexFileBytes = hexFileBytes;
        return this;
    }
}
