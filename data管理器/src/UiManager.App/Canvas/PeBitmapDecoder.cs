using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using UiManager.Core.Assets;

namespace UiManager.App.Canvas;

/// <summary>
/// PE 内嵌 DIB / RT_ICON / RT_CURSOR 与 PNG 图标的解码/编码。
/// 引擎透明键为 RGB(247,0,255)；8bpp 图标另按调色板索引 0 保留键色。
/// </summary>
public static class PeBitmapDecoder
{
    public static readonly Color EngineKey = Color.FromArgb(247, 0, 255);

    public static Bitmap? Decode(byte[] raw, int typeId)
    {
        if (raw.Length == 0) return null;
        try
        {
            if (raw.Length >= 8 && raw[0] == 0x89 && raw[1] == (byte)'P')
            {
                using var stream = new MemoryStream(raw);
                using var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: false);
                return Clone32(image);
            }
            bool halfHeight = typeId is 1 or 3;
            return DecodeDib(raw, typeId == 1 ? PeImageKind.Cursor
                : halfHeight ? PeImageKind.Icon : PeImageKind.Bitmap);
        }
        catch
        {
            return null;
        }
    }

    public static Bitmap? DecodeDib(ReadOnlySpan<byte> raw, bool halfHeight) =>
        DecodeDib(raw, halfHeight ? PeImageKind.Icon : PeImageKind.Bitmap);

    /// <summary>
    /// 按资源类型解码 DIB。统一处理：
    /// - BITMAPINFOHEADER 与 BITMAPCOREHEADER（3 字节调色板）；
    /// - top-down（负高度）DIB；
    /// - RT_ICON/RT_CURSOR 的双半高（XOR + AND mask）；
    /// - RT_CURSOR 的 4 字节热点前缀。
    /// </summary>
    public static Bitmap? DecodeDib(ReadOnlySpan<byte> raw, PeImageKind kind)
    {
        if (!PeDibHeader.TryParse(raw, kind, out var header)) return null;
        int width = header.Width;
        int height = header.Height;
        int bpp = header.BitCount;

        var palette = new Color[header.PaletteCount];
        for (int i = 0; i < palette.Length; i++)
        {
            int at = header.DataOffset + header.HeaderSize + i * header.PaletteEntrySize;
            palette[i] = Color.FromArgb(raw[at + 2], raw[at + 1], raw[at]);
        }

        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            int dstStride = Math.Abs(data.Stride);
            var buffer = new byte[dstStride * height];
            for (int y = 0; y < height; y++)
            {
                int srcRow = header.TopDown
                    ? header.PixelOffset + y * header.Stride
                    : header.PixelOffset + (height - 1 - y) * header.Stride;
                int dstRow = y * dstStride;
                for (int x = 0; x < width; x++)
                {
                    Color color;
                    switch (bpp)
                    {
                        case 8:
                            color = palette[raw[srcRow + x]];
                            break;
                        case 4:
                        {
                            byte packed = raw[srcRow + x / 2];
                            int index = (x & 1) == 0 ? packed >> 4 : packed & 0xF;
                            color = palette[Math.Min(index, palette.Length - 1)];
                            break;
                        }
                        case 1:
                        {
                            byte packed = raw[srcRow + x / 8];
                            int index = (packed >> (7 - (x & 7))) & 1;
                            color = palette[Math.Min(index, palette.Length - 1)];
                            break;
                        }
                        case 24:
                        {
                            int at = srcRow + x * 3;
                            color = Color.FromArgb(raw[at + 2], raw[at + 1], raw[at]);
                            break;
                        }
                        case 16:
                        {
                            int at = srcRow + x * 2;
                            int value = raw[at] | (raw[at + 1] << 8);
                            int r = (value >> 10) & 0x1F, g = (value >> 5) & 0x1F, b = value & 0x1F;
                            color = Color.FromArgb(r * 8, g * 8, b * 8);
                            break;
                        }
                        default:
                        {
                            int at = srcRow + x * 4;
                            int b = raw[at], g = raw[at + 1], r = raw[at + 2], a = raw[at + 3];
                            color = Color.FromArgb(a == 0 ? 255 : a, r, g, b);
                            break;
                        }
                    }

                    bool transparent = color.R == EngineKey.R && color.G == EngineKey.G && color.B == EngineKey.B
                                       || (bpp <= 8 && IsColorKey(color));
                    byte alpha = transparent ? (byte)0 : (byte)255;
                    if (bpp == 32 && color.A == 0) alpha = 0;

                    int dst = dstRow + x * 4;
                    // 32bpp 源自身带 alpha 时保留
                    if (bpp == 32 && !transparent) alpha = (byte)Math.Min(255, (int)color.A);
                    buffer[dst] = color.B;
                    buffer[dst + 1] = color.G;
                    buffer[dst + 2] = color.R;
                    buffer[dst + 3] = alpha;
                }
            }

            if (header.MaskOffset > 0 && header.MaskStride > 0)
            {
                for (int y = 0; y < height; y++)
                {
                    int srcRow = header.TopDown
                        ? header.MaskOffset + y * header.MaskStride
                        : header.MaskOffset + (height - 1 - y) * header.MaskStride;
                    int dstRow = y * dstStride;
                    for (int x = 0; x < width; x++)
                    {
                        bool masked = (raw[srcRow + x / 8] & (0x80 >> (x & 7))) != 0;
                        if (masked) buffer[dstRow + x * 4 + 3] = 0;
                    }
                }
            }

            Marshal.Copy(buffer, 0, data.Scan0, buffer.Length);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return bitmap;
    }

    private static bool IsColorKey(Color color) =>
        color.R > 200 && color.G < 60 && color.B > 200;

    private static Bitmap Clone32(Image image)
    {
        var copy = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(copy);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImageUnscaled(image, 0, 0);
        return copy;
    }

    /// <summary>
    /// 把位图编码为 RT_BITMAP 需要的 DIB（BITMAPINFOHEADER + 调色板 + 像素）。
    /// bpp 8/24/32；透明像素在 8bpp 写索引 0（键色），24bpp 写键色，32bpp 保留 alpha。
    /// </summary>
    public static byte[] EncodeDib(Bitmap source, int bpp, int width, int height)
    {
        using var scaled = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(scaled))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(source, new Rectangle(0, 0, width, height));
        }

        var pixels = ReadPixels(scaled);
        int stride = ((width * bpp + 31) / 32) * 4;
        int paletteCount = bpp <= 8 ? 256 : 0;
        var dib = new byte[40 + paletteCount * 4 + stride * height];

        WriteInt(dib, 0, 40);
        WriteInt(dib, 4, width);
        WriteInt(dib, 8, height);
        WriteShort(dib, 12, 1);
        WriteShort(dib, 14, bpp);
        WriteInt(dib, 16, 0);
        WriteInt(dib, 20, stride * height);
        WriteInt(dib, 24, 2835);
        WriteInt(dib, 28, 2835);
        WriteInt(dib, 32, bpp <= 8 ? 256 : 0);
        WriteInt(dib, 36, 0);

        if (bpp <= 8)
        {
            var (palette, map) = BuildPalette(pixels);
            for (int i = 0; i < palette.Length; i++)
            {
                int at = 40 + i * 4;
                dib[at] = palette[i].B;
                dib[at + 1] = palette[i].G;
                dib[at + 2] = palette[i].R;
                dib[at + 3] = 0;
            }

            int pixelBase = 40 + paletteCount * 4;
            for (int y = 0; y < height; y++)
            {
                int dstRow = pixelBase + (height - 1 - y) * stride;
                for (int x = 0; x < width; x++)
                {
                    var color = pixels[y * width + x];
                    byte index = color.A < 128 ? (byte)0 : map(color);
                    dib[dstRow + x] = index;
                }
            }
        }
        else if (bpp == 24)
        {
            int pixelBase = 40;
            for (int y = 0; y < height; y++)
            {
                int dstRow = pixelBase + (height - 1 - y) * stride;
                for (int x = 0; x < width; x++)
                {
                    var color = pixels[y * width + x];
                    int at = dstRow + x * 3;
                    if (color.A < 128)
                    {
                        dib[at] = EngineKey.B;
                        dib[at + 1] = EngineKey.G;
                        dib[at + 2] = EngineKey.R;
                    }
                    else
                    {
                        dib[at] = color.B;
                        dib[at + 1] = color.G;
                        dib[at + 2] = color.R;
                    }
                }
            }
        }
        else
        {
            int pixelBase = 40;
            for (int y = 0; y < height; y++)
            {
                int dstRow = pixelBase + (height - 1 - y) * stride;
                for (int x = 0; x < width; x++)
                {
                    var color = pixels[y * width + x];
                    int at = dstRow + x * 4;
                    dib[at] = color.B;
                    dib[at + 1] = color.G;
                    dib[at + 2] = color.R;
                    dib[at + 3] = color.A;
                }
            }
        }

        return dib;
    }

    /// <summary>把位图编码为 RT_ICON 需要的 DIB：XOR(32bpp BGRA) + AND 掩码，高度字段为 2×h。</summary>
    public static byte[] EncodeIcon(Bitmap source, int width, int height)
    {
        using var scaled = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(scaled))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(source, new Rectangle(0, 0, width, height));
        }

        var pixels = ReadPixels(scaled);
        int xorStride = width * 4;
        int andStride = ((width + 31) / 32) * 4;
        var dib = new byte[40 + xorStride * height + andStride * height];

        WriteInt(dib, 0, 40);
        WriteInt(dib, 4, width);
        WriteInt(dib, 8, height * 2);
        WriteShort(dib, 12, 1);
        WriteShort(dib, 14, 32);
        WriteInt(dib, 16, 0);
        WriteInt(dib, 20, xorStride * height);
        WriteInt(dib, 24, 0);
        WriteInt(dib, 28, 0);
        WriteInt(dib, 32, 0);
        WriteInt(dib, 36, 0);

        for (int y = 0; y < height; y++)
        {
            int dstRow = 40 + (height - 1 - y) * xorStride;
            int andRow = 40 + xorStride * height + (height - 1 - y) * andStride;
            for (int x = 0; x < width; x++)
            {
                var color = pixels[y * width + x];
                int at = dstRow + x * 4;
                dib[at] = color.B;
                dib[at + 1] = color.G;
                dib[at + 2] = color.R;
                dib[at + 3] = color.A;
                if (color.A < 128)
                    dib[andRow + x / 8] |= (byte)(0x80 >> (x & 7));
            }
        }
        return dib;
    }

    /// <summary>
    /// 把位图编码为 RT_CURSOR：4 字节热点前缀 + BITMAPINFOHEADER(高度 2×) + 32bpp XOR + 1bpp AND。
    /// 热点必须原样保留，否则鼠标命中点会漂移。
    /// </summary>
    public static byte[] EncodeCursor(Bitmap source, int width, int height, int hotspotX, int hotspotY)
    {
        using var scaled = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(scaled))
        {
            g.Clear(Color.Transparent);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(source, new Rectangle(0, 0, width, height));
        }

        var pixels = ReadPixels(scaled);
        int xorStride = width * 4;
        int andStride = ((width + 31) / 32) * 4;
        const int dibBase = 4;
        var dib = new byte[dibBase + 40 + xorStride * height + andStride * height];

        WriteShort(dib, 0, hotspotX);
        WriteShort(dib, 2, hotspotY);
        WriteInt(dib, dibBase, 40);
        WriteInt(dib, dibBase + 4, width);
        WriteInt(dib, dibBase + 8, height * 2);
        WriteShort(dib, dibBase + 12, 1);
        WriteShort(dib, dibBase + 14, 32);
        WriteInt(dib, dibBase + 16, 0);
        WriteInt(dib, dibBase + 20, xorStride * height);
        WriteInt(dib, dibBase + 24, 0);
        WriteInt(dib, dibBase + 28, 0);
        WriteInt(dib, dibBase + 32, 0);
        WriteInt(dib, dibBase + 36, 0);

        int xorBase = dibBase + 40;
        int andBase = xorBase + xorStride * height;
        for (int y = 0; y < height; y++)
        {
            int dstRow = xorBase + (height - 1 - y) * xorStride;
            int andRow = andBase + (height - 1 - y) * andStride;
            for (int x = 0; x < width; x++)
            {
                var color = pixels[y * width + x];
                int at = dstRow + x * 4;
                dib[at] = color.B;
                dib[at + 1] = color.G;
                dib[at + 2] = color.R;
                dib[at + 3] = color.A;
                if (color.A < 128)
                    dib[andRow + x / 8] |= (byte)(0x80 >> (x & 7));
            }
        }
        return dib;
    }

    private static Color[] ReadPixels(Bitmap bitmap)
    {
        var result = new Color[bitmap.Width * bitmap.Height];
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var buffer = new byte[Math.Abs(data.Stride) * bitmap.Height];
            Marshal.Copy(data.Scan0, buffer, 0, buffer.Length);
            for (int y = 0; y < bitmap.Height; y++)
            {
                int row = y * Math.Abs(data.Stride);
                for (int x = 0; x < bitmap.Width; x++)
                {
                    int at = row + x * 4;
                    result[y * bitmap.Width + x] = Color.FromArgb(buffer[at + 3], buffer[at + 2],
                        buffer[at + 1], buffer[at]);
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return result;
    }

    private static (Color[] Palette, Func<Color, byte> Map) BuildPalette(Color[] pixels)
    {
        var unique = new List<Color> { EngineKey };
        var exact = new Dictionary<int, byte>();
        bool overflow = false;
        foreach (var color in pixels)
        {
            if (color.A < 128) continue;
            int key = color.R << 16 | color.G << 8 | color.B;
            if (exact.ContainsKey(key)) continue;
            if (unique.Count >= 256) { overflow = true; break; }
            exact[key] = (byte)unique.Count;
            unique.Add(color);
        }

        if (!overflow)
        {
            while (unique.Count < 256) unique.Add(Color.Black);
            return (unique.ToArray(), color =>
            {
                int key = color.R << 16 | color.G << 8 | color.B;
                return exact.TryGetValue(key, out var index) ? index : (byte)1;
            });
        }

        // 超过 256 色：6×6×6 色立方 + 39 级灰阶 + 索引 0 键色。
        var palette = new Color[256];
        palette[0] = EngineKey;
        int cursor = 1;
        for (int r = 0; r < 6; r++)
        for (int g = 0; g < 6; g++)
        for (int b = 0; b < 6; b++)
            palette[cursor++] = Color.FromArgb(r * 51, g * 51, b * 51);
        for (int i = 0; i < 39; i++)
        {
            int v = (int)Math.Round(i * 255.0 / 38);
            palette[cursor++] = Color.FromArgb(v, v, v);
        }

        return (palette, color =>
        {
            int nearest = 1;
            int best = int.MaxValue;
            for (int i = 1; i < palette.Length; i++)
            {
                int dr = color.R - palette[i].R, dg = color.G - palette[i].G, db = color.B - palette[i].B;
                int distance = dr * dr + dg * dg + db * db;
                if (distance < best) { best = distance; nearest = i; }
            }
            return (byte)nearest;
        });
    }

    private static void WriteInt(byte[] buffer, int offset, int value) =>
        BitConverter.TryWriteBytes(buffer.AsSpan(offset), value);

    private static void WriteShort(byte[] buffer, int offset, int value) =>
        BitConverter.TryWriteBytes(buffer.AsSpan(offset), (short)value);
}