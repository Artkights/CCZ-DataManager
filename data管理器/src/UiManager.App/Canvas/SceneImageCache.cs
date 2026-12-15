using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using UiManager.Core;
using UiManager.Core.Assets;
using UiManager.App.Controls;

namespace UiManager.App.Canvas;

/// <summary>E5 图片按 (文件, 图号) 懒解码并缓存。</summary>
public sealed class SceneImageCache : IDisposable
{
    private readonly UiProject _project;
    private readonly EmbeddedAssetCatalog? _embedded;
    private readonly Dictionary<(string File, int Index), Bitmap?> _cache = new();
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

    public SceneImageCache(UiProject project, EmbeddedAssetCatalog? embedded = null)
    {
        _project = project;
        _embedded = embedded;
    }

    public Bitmap? Get(string fileName, int index)
    {
        var key = (fileName.ToLowerInvariant(), index);
        if (_cache.TryGetValue(key, out var cached)) return cached;

        Bitmap? bitmap = IsPeContainer(fileName)
            ? GetPe(fileName, index)
            : GetE5(fileName, index);

        _cache[key] = bitmap;
        return bitmap;
    }

    /// <summary>按资源类型读取 PE 内嵌图（RT_BITMAP=2 / RT_ICON=3）。</summary>
    public Bitmap? GetEmbedded(string fileName, int typeId, int nameId)
    {
        if (_embedded == null) return null;
        var slot = _embedded.Find(fileName, typeId, nameId);
        if (slot == null) return null;
        var raw = _embedded.ReadRaw(slot);
        return raw.Length == 0 ? null : PeBitmapDecoder.Decode(raw, slot.TypeId);
    }

    private static bool IsPeContainer(string fileName) =>
        fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);

    private Bitmap? GetPe(string fileName, int index)
    {
        if (_embedded == null) return null;
        var slot = _embedded.FindImage(fileName, index);
        if (slot == null) return null;
        var raw = _embedded.ReadRaw(slot);
        return raw.Length == 0 ? null : PeBitmapDecoder.Decode(raw, slot.TypeId);
    }

    private Bitmap? GetE5(string fileName, int index)
    {
        Bitmap? bitmap = null;
        try
        {
            if (!_files.TryGetValue(fileName, out var bytes))
            {
                var path = _project.FindFile(fileName, "E5", "e5");
                if (path == null) return null;
                bytes = File.ReadAllBytes(path);
                _files[fileName] = bytes;
            }

            var archive = E5ArchiveIndex.Parse(bytes);
            var payload = archive.ReadStored(bytes, index);
            if (payload != null)
            {
                var decoded = ImagePayload.Decode(payload);
                if (decoded != null)
                {
                    // 引擎色键 247,0,255 对所有 E5 位图都生效；24bpp BMP 的洋红抗锯齿边
                    // 需要容差键控，JPEG/PNG 只抠精确色，避免误伤背景画面。
                    var format = ImageHeader.Sniff(payload).Format;
                    bitmap = MakeEngineKeyTransparent(decoded, tolerance: format == "BMP");
                }
            }
        }
        catch
        {
            bitmap = null;
        }

        return bitmap;
    }

    private static Bitmap MakeEngineKeyTransparent(Bitmap source, bool tolerance)
    {
        var copy = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(copy))
            g.DrawImageUnscaled(source, 0, 0);

        // 精确色键 247,0,255；BMP 额外抠掉洋红-暗红过渡像素，避免 1.5× 预览出现紫色描边。
        var rect = new Rectangle(0, 0, copy.Width, copy.Height);
        var data = copy.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            int bytes = Math.Abs(data.Stride) * copy.Height;
            var buffer = new byte[bytes];
            Marshal.Copy(data.Scan0, buffer, 0, bytes);
            for (int i = 0; i + 3 < bytes; i += 4)
            {
                int b = buffer[i], g = buffer[i + 1], r = buffer[i + 2];
                bool key = (r == 247 && g == 0 && b == 255)
                           || (tolerance && r >= 150 && b >= 120 && g <= 60 && r > g + 60 && b > g + 50);
                if (!key) continue;
                buffer[i] = 0;
                buffer[i + 1] = 0;
                buffer[i + 2] = 0;
                buffer[i + 3] = 0;
            }
            Marshal.Copy(buffer, 0, data.Scan0, bytes);
        }
        finally
        {
            copy.UnlockBits(data);
        }
        return copy;
    }

    public void Clear()
    {
        foreach (var bitmap in _cache.Values) bitmap?.Dispose();
        _cache.Clear();
        _files.Clear();
    }

    public void Dispose() => Clear();
}
