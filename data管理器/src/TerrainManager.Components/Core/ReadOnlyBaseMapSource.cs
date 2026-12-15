using System.Drawing;
using TerrainMapManager.Models;

namespace TerrainMapManager.Core;

/// <summary>地图底图只读源：只读取尺寸/像素，绝不提供任何写接口。
/// 唯一职责是为地形图编辑器提供只读参照与格数推导依据。</summary>
public sealed class ReadOnlyBaseMapSource
{
    // 快照：一旦载入，任何写回目标若落在该集合内即被硬拒绝。
    private readonly HashSet<string> _readOnlyPaths = new(StringComparer.OrdinalIgnoreCase);

    public void RegisterBaseMap(string path)
    {
        if (!string.IsNullOrWhiteSpace(path))
            _readOnlyPaths.Add(Path.GetFullPath(path));
    }

    public void RegisterDirectory(string mapDirectory)
    {
        if (!Directory.Exists(mapDirectory)) return;
        foreach (var file in Directory.EnumerateFiles(mapDirectory))
            _readOnlyPaths.Add(Path.GetFullPath(file));
    }

    public bool IsReadOnlyPath(string path)
        => _readOnlyPaths.Contains(Path.GetFullPath(path));

    public IReadOnlyCollection<string> ReadOnlyPaths => _readOnlyPaths;

    /// <summary>只读载入底图尺寸（读进内存流后立即释放文件锁）。</summary>
    public static bool TryReadDimensions(string path, out int width, out int height)
    {
        width = height = 0;
        try
        {
            if (!File.Exists(path)) return false;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            ms.Position = 0;
            using var image = Image.FromStream(ms);
            width = image.Width;
            height = image.Height;
            return width > 0 && height > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>只读载入底图位图副本（供显示，调用方负责 Dispose）。</summary>
    public static Bitmap? LoadBitmap(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            ms.Position = 0;
            return new Bitmap(Image.FromStream(ms));
        }
        catch
        {
            return null;
        }
    }
}
