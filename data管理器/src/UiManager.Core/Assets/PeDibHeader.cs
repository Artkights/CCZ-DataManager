using System.Buffers.Binary;

namespace UiManager.Core.Assets;

public enum PeImageKind { Bitmap, Icon, Cursor }

public enum DibHeaderFormat { Info, Core }

/// <summary>
/// PE 图像资源（RT_BITMAP / RT_ICON / RT_CURSOR）的 DIB 头解析。
///
/// 三种资源的数据布局不同（这是本工具此前解析错位的根因）：
/// - RT_BITMAP：资源数据本身就是 DIB（无文件头、无热点前缀）。
/// - RT_ICON：DIB 的 biHeight 是 2×高度（XOR 半 + AND 掩码半），或整段是 PNG。
/// - RT_CURSOR：DIB 前有 4 字节热点（wHotspotX/wHotspotY），同样 XOR/AND 双半；
///   PE 的 RT_CURSOR 不是 .cur 文件，也没有 ICONDIRENTRY。
///
/// 另外兼容两种头：BITMAPINFOHEADER(≥40) 与 BITMAPCOREHEADER(12，老资源常见)，
/// 以及负高度（top-down DIB，列扫描顺序相反）。
/// </summary>
public readonly record struct PeDibHeader(
    DibHeaderFormat Format,
    int DataOffset,
    int HeaderSize,
    int Width,
    int Height,
    int BitCount,
    int Compression,
    int PaletteCount,
    int PaletteEntrySize,
    int PixelOffset,
    int MaskOffset,
    int MaskStride,
    bool TopDown)
{
    public int Stride => ((Width * BitCount + 31) / 32) * 4;

    public int PixelBytes => Stride * Height;

    public int MaskBytes => MaskStride * Height;

    public int TotalLength => PixelOffset + PixelBytes + MaskBytes;

    public static bool TryParse(ReadOnlySpan<byte> data, PeImageKind kind, out PeDibHeader header)
    {
        header = default;
        int skip = kind == PeImageKind.Cursor ? 4 : 0;
        if (data.Length < skip + 12) return false;

        int headerSize = BinaryPrimitives.ReadInt32LittleEndian(data[skip..]);
        int width, rawHeight, bpp, compression = 0, clrUsed = 0;
        int paletteEntrySize;

        if (headerSize == 12)
        {
            // BITMAPCOREHEADER：宽高为 16 位，调色板 RGBTRIPLE（3 字节）。
            width = BinaryPrimitives.ReadUInt16LittleEndian(data[(skip + 4)..]);
            rawHeight = BinaryPrimitives.ReadUInt16LittleEndian(data[(skip + 6)..]);
            bpp = BinaryPrimitives.ReadUInt16LittleEndian(data[(skip + 10)..]);
            paletteEntrySize = 3;
        }
        else if (headerSize >= 40 && data.Length >= skip + headerSize)
        {
            width = BinaryPrimitives.ReadInt32LittleEndian(data[(skip + 4)..]);
            rawHeight = BinaryPrimitives.ReadInt32LittleEndian(data[(skip + 8)..]);
            bpp = BinaryPrimitives.ReadUInt16LittleEndian(data[(skip + 14)..]);
            compression = BinaryPrimitives.ReadInt32LittleEndian(data[(skip + 16)..]);
            clrUsed = BinaryPrimitives.ReadInt32LittleEndian(data[(skip + 32)..]);
            paletteEntrySize = 4;
        }
        else
        {
            return false;
        }

        if (width <= 0 || rawHeight == 0 || bpp is not (1 or 4 or 8 or 16 or 24 or 32)) return false;

        bool topDown = rawHeight < 0;
        int absoluteHeight = Math.Abs(rawHeight);
        int height = absoluteHeight;
        bool halfHeight = kind is PeImageKind.Icon or PeImageKind.Cursor;
        if (halfHeight)
        {
            if ((absoluteHeight & 1) != 0) return false;
            height = absoluteHeight / 2;
        }
        if (height <= 0 || width > 4096 || height > 4096) return false;

        int paletteCount = clrUsed > 0 ? clrUsed : bpp <= 8 ? 1 << bpp : 0;
        int pixelOffset = skip + headerSize + paletteCount * paletteEntrySize;
        int stride = ((width * bpp + 31) / 32) * 4;
        int maskStride = halfHeight ? ((width + 31) / 32) * 4 : 0;
        long needed = (long)pixelOffset + (long)stride * height + (long)maskStride * height;
        if (needed > data.Length) return false;

        header = new PeDibHeader(
            headerSize == 12 ? DibHeaderFormat.Core : DibHeaderFormat.Info,
            skip, headerSize, width, height, bpp, compression, paletteCount, paletteEntrySize,
            pixelOffset, halfHeight ? pixelOffset + stride * height : 0, maskStride, topDown);
        return true;
    }
}