using System.Globalization;
using System.Text.RegularExpressions;
using TerrainMapManager.Core;

namespace TerrainMapManager.App;

/// <summary>
/// 地形槽列表构建：以 Hexzmap 目录项为主表（全量，不做任何隐藏），
/// 再并入“有 Mxxx 图片但 Hexzmap 没有对应地形槽”的孤儿底图。
/// </summary>
public sealed class TerrainSlotCatalog
{
    private static readonly Regex MapFilePattern = new(@"^M(?<id>\d{3})\.(?:jpg|jpeg|png|bmp)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public IReadOnlyList<TerrainSlotView> Build(
        ReadOnlyBaseMapSource baseMaps,
        string baseMapDir,
        IReadOnlyList<HexDirectoryEntry> entries,
        byte[] hexBytes)
    {
        ArgumentNullException.ThrowIfNull(baseMaps);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(hexBytes);

        var slots = new TerrainCatalog(baseMaps).WithHexBytes(hexBytes).Build(baseMapDir, entries);
        var views = new List<TerrainSlotView>(slots.Count + 8);

        foreach (var slot in slots)
        {
            var (pw, ph) = ReadPixelSize(slot.ReadOnlyBaseMapPath);
            views.Add(new TerrainSlotView
            {
                Slot = slot,
                SortKey = slot.DirectoryIndex,
                BasePixelWidth = pw,
                BasePixelHeight = ph,
            });
        }

        // 孤儿底图：文件存在、编号合法，但超出目录项范围（目录在异常处提前中止时也会落在这里）。
        // 目录为空时 TerrainCatalog 已按底图编号兜底列出，此处不再重复。
        if (entries.Count > 0)
            foreach (var orphan in ScanOrphans(baseMapDir, entries.Count))
                views.Add(orphan);

        return views.OrderBy(view => view.SortKey).ThenBy(view => view.IsOrphan ? 1 : 0).ToArray();
    }

    /// <summary>扫描孤儿底图：编号 ≥ 目录项数量的图片。</summary>
    public IReadOnlyList<TerrainSlotView> ScanOrphans(string baseMapDir, int slotCount)
    {
        var result = new List<TerrainSlotView>();
        if (string.IsNullOrWhiteSpace(baseMapDir) || !Directory.Exists(baseMapDir)) return result;

        var seen = new HashSet<int>();
        foreach (var file in Directory.EnumerateFiles(baseMapDir)
                     .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            var match = MapFilePattern.Match(Path.GetFileName(file));
            if (!match.Success) continue;
            if (!int.TryParse(match.Groups["id"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                continue;
            if (id < slotCount) continue;
            if (!seen.Add(id)) continue;
            if (!ReadOnlyBaseMapSource.TryReadDimensions(file, out var pw, out var ph)) continue;

            result.Add(TerrainSlotView.ForOrphan($"M{id:000}", id, file, pw, ph));
        }

        return result;
    }

    /// <summary>解析 Mxxx 图片的地图编号；不是地图底图时返回 -1。</summary>
    public static int ParseMapId(string path)
    {
        var match = MapFilePattern.Match(Path.GetFileName(path));
        return match.Success && int.TryParse(match.Groups["id"].Value, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var id) ? id : -1;
    }

    private static (int Width, int Height) ReadPixelSize(string? path)
        => string.IsNullOrEmpty(path) ? (0, 0)
            : ReadOnlyBaseMapSource.TryReadDimensions(path, out var w, out var h) ? (w, h) : (0, 0);
}
