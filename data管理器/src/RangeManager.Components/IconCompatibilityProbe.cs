namespace RangeManager.App;

public enum IconCompatibilityStatus
{
    Missing,
    Native8bpp,
    Keyed24bpp,
    Unkeyed24bpp,
    Unsupported
}

public sealed record IconCompatibilityInfo(
    int Id,
    IconCompatibilityStatus Status,
    int Width,
    int Height,
    int BitCount,
    int TransparentIndexPixels,
    int MagentaKeyPixels,
    string Summary);

/// <summary>
/// Read-only compatibility check for the 48x48 UI bitmaps. The game's mask
/// generator treats palette index 0 as transparent for 8bpp and the hardcoded
/// RGB(247,0,255) key for 24bpp; a 24bpp bitmap without that key renders as an
/// opaque block.
/// </summary>
public static class IconCompatibilityProbe
{
    public static readonly int[] IconIds = [341, 343, 344];
    public const int TransparentIndex = 0;
    public const byte KeyBlue = 0xFF;
    public const byte KeyGreen = 0x00;
    public const byte KeyRed = 0xF7;

    public static IReadOnlyList<IconCompatibilityInfo> Probe(string exePath)
        => Probe(new PeFile(exePath));

    public static IReadOnlyList<IconCompatibilityInfo> Probe(PeFile exe)
        => IconIds.Select(id => ProbeOne(exe, id)).ToList();

    public static IconCompatibilityInfo ProbeOne(PeFile exe, int id)
    {
        var info = ExeBitmapResource.Read(exe, id, out string error);
        if (info == null)
        {
            var status = error.Contains("找不到") ? IconCompatibilityStatus.Missing : IconCompatibilityStatus.Unsupported;
            return new IconCompatibilityInfo(id, status, 0, 0, 0, 0, 0, error);
        }
        if (!info.IsSupported)
            return new IconCompatibilityInfo(id, IconCompatibilityStatus.Unsupported,
                info.Width, info.Height, info.BitCount, 0, 0,
                $"{info.Width}x{info.Height} {info.BitCount}bpp 压缩={info.Compression}，不支持自动修复");

        byte[] image = exe.Bytes;
        int indexPixels = 0;
        int keyPixels = 0;
        for (int y = 0; y < info.Height; y++)
        {
            for (int x = 0; x < info.Width; x++)
            {
                if (info.BitCount == 8)
                {
                    if (ExeBitmapResource.TryGetPixel(image, info, x, y, out byte b, out _, out _) &&
                        b == TransparentIndex) indexPixels++;
                }
                else
                {
                    if (ExeBitmapResource.TryGetPixel(image, info, x, y, out byte b, out byte g, out byte r) &&
                        b == KeyBlue && g == KeyGreen && r == KeyRed) keyPixels++;
                }
            }
        }

        return info.BitCount == 8
            ? new IconCompatibilityInfo(id, IconCompatibilityStatus.Native8bpp,
                info.Width, info.Height, info.BitCount, indexPixels, 0,
                $"8bpp 原生格式；索引 0 像素 {indexPixels} 个")
            : keyPixels > 0
                ? new IconCompatibilityInfo(id, IconCompatibilityStatus.Keyed24bpp,
                    info.Width, info.Height, info.BitCount, 0, keyPixels,
                    $"24bpp；洋红透明键像素 {keyPixels} 个")
                : new IconCompatibilityInfo(id, IconCompatibilityStatus.Unkeyed24bpp,
                    info.Width, info.Height, info.BitCount, 0, 0,
                    "24bpp 但不含 RGB(247,0,255) 透明键，游戏会画成不透明方块");
    }
}
