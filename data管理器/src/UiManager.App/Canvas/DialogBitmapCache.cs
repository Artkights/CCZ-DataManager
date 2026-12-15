using System.Drawing;
using System.Drawing.Drawing2D;
using UiManager.App.Controls;
using UiManager.Core.Assets;
using UiManager.Core.Dialogs;

namespace UiManager.App.Canvas;

/// <summary>
/// 对话框预览图缓存。默认走 <see cref="DialogTemplateRenderer"/> 的纯软件模板渲染：
/// - 所有标准控件按类/样式/字体绘制；
/// - owner-draw 控件显示占位与 OD 标记（真实 CreateDialog 只能得到空白）；
/// - STATIC SS_BITMAP/SS_ICON 的 EXE 资源 ID（341..344、RT_ICON）会真正解码显示；
/// - 自定义窗口类显示类名占位，不会整框创建失败。
/// 真实 CreateDialog 截图保留为 <see cref="GetWindow"/> 对照路径。
/// </summary>
public sealed class DialogBitmapCache : IDisposable
{
    private readonly Dictionary<string, Bitmap?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly EmbeddedAssetCatalog? _catalog;

    public DialogBitmapCache(EmbeddedAssetCatalog? catalog = null) => _catalog = catalog;

    /// <summary>真实建框截图（整窗，含非客户区）；仅用于对照/诊断。</summary>
    public Bitmap? GetWindow(DialogResource resource)
    {
        if (_cache.TryGetValue(resource.Key, out var cached)) return cached;
        Bitmap? bitmap = null;
        try
        {
            if (resource.Template != null && resource.Variant != null)
            {
                var bytes = DialogTemplateWriter.Write(resource.Template, resource.Variant);
                var rendered = DialogRenderer.RenderDetailed(bytes);
                if (rendered != null)
                {
                    bitmap = rendered.Window;
                    _cache[$"{resource.Key}:client"] = rendered.ClientBitmap();
                }
            }
        }
        catch
        {
            bitmap = null;
        }

        _cache[resource.Key] = bitmap;
        return bitmap;
    }

    /// <summary>取客户区图：优先模板渲染（按目标尺寸直接绘制），失败再回退真实建框截图缩放。</summary>
    public Bitmap? GetClientImage(DialogResource resource, Size target)
    {
        if (target.Width <= 0 || target.Height <= 0) return null;

        string templateKey = $"{resource.Key}:template@{target.Width}x{target.Height}";
        if (_cache.TryGetValue(templateKey, out var templateCached) && templateCached != null)
            return templateCached;

        if (resource.Template != null)
        {
            try
            {
                var template = resource.Template;
                var unit = DialogBaseUnit.FromDluScale(
                    target.Width / (double)Math.Max(1, (int)template.Cx),
                    target.Height / (double)Math.Max(1, (int)template.Cy));
                using var assets = new DialogPaintAssets { Unit = unit, Catalog = _catalog };
                var bitmap = DialogTemplateRenderer.Render(template, assets, includeOutOfBounds: false);
                _cache[templateKey] = bitmap;
                return bitmap;
            }
            catch
            {
                _cache[templateKey] = null;
            }
        }

        // 回退：真实 CreateDialog 客户区 + 缩放
        GetWindow(resource);
        if (!_cache.TryGetValue($"{resource.Key}:client", out var client) || client == null)
            return null;

        if (client.Width == target.Width && client.Height == target.Height) return client;

        string key = $"{resource.Key}@{target.Width}x{target.Height}";
        if (_cache.TryGetValue(key, out var cached)) return cached;

        var result = new Bitmap(target.Width, target.Height);
        using (var g = Graphics.FromImage(result))
        {
            g.Clear(Color.FromArgb(212, 208, 200));
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(client, new Rectangle(0, 0, target.Width, target.Height),
                new Rectangle(0, 0, client.Width, client.Height), GraphicsUnit.Pixel);
        }
        _cache[key] = result;
        return result;
    }

    public Bitmap? GetScaled(DialogResource resource, Size target) => GetClientImage(resource, target);

    public string ModeOf(DialogResource resource)
    {
        foreach (var key in _cache.Keys)
            if (key.StartsWith($"{resource.Key}:template@", StringComparison.OrdinalIgnoreCase) &&
                _cache[key] != null)
                return "template";
        return _cache.ContainsKey($"{resource.Key}:client") && _cache[$"{resource.Key}:client"] != null
            ? "native"
            : "fallback";
    }

    public void Invalidate(string dialogKey)
    {
        foreach (var key in _cache.Keys.Where(k => k.StartsWith(dialogKey, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            _cache[key]?.Dispose();
            _cache.Remove(key);
        }
    }

    public void InvalidateAll()
    {
        foreach (var key in _cache.Keys.ToArray())
        {
            _cache[key]?.Dispose();
            _cache.Remove(key);
        }
    }

    public void Dispose()
    {
        foreach (var bitmap in _cache.Values) bitmap?.Dispose();
        _cache.Clear();
    }
}