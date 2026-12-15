using System.Drawing;
using UiManager.Core.Assets;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace UiManager.App.Controls;

/// <summary>E5 / DLL 载荷与位图之间的转换。</summary>
public static class ImagePayload
{
    public static Bitmap? Decode(byte[] payload)
    {
        if (payload.Length < 16) return null;
        try
        {
            if (payload[0] == 'B' && payload[1] == 'M' || IsPng(payload) || IsJpeg(payload))
            {
                using var stream = new MemoryStream(payload, writable: false);
                using var source = new Bitmap(stream);
                // GDI+ 的 Bitmap(Stream) 依赖流生命周期；必须在流释放前复制成独立位图，
                // 否则后续 DrawImage/保存会读到错位或损坏的数据。
                return new Bitmap(source);
            }
        }
        catch
        {
            // 损坏或非标准头
        }
        return null;
    }

    public static Bitmap? DecodeDib(byte[] dib)
    {
        if (dib.Length < 40) return null;
        try
        {
            int headerSize = BitConverter.ToInt32(dib, 0);
            int width = BitConverter.ToInt32(dib, 4);
            int height = Math.Abs(BitConverter.ToInt32(dib, 8));
            int bpp = BitConverter.ToUInt16(dib, 14);
            int paletteEntries = bpp <= 8 ? (int)Math.Pow(2, bpp) : 0;
            int paletteBytes = paletteEntries * 4;
            int pixelOffset = 14 + headerSize + paletteBytes;

            var bmp = new byte[14 + dib.Length];
            bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
            BitConverter.GetBytes(bmp.Length).CopyTo(bmp, 2);
            BitConverter.GetBytes(pixelOffset).CopyTo(bmp, 10);
            Buffer.BlockCopy(dib, 0, bmp, 14, dib.Length);
            using var stream = new MemoryStream(bmp, writable: false);
            using var source = new Bitmap(stream);
            return new Bitmap(source);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>把任意位图编码为 24bpp、top-down 的 BMP 文件字节（匹配引擎内 BMP 习惯）。</summary>
    public static byte[] ToBmp24(Bitmap source, bool topDown = true)
    {
        int width = source.Width;
        int height = source.Height;
        int stride = (width * 3 + 3) & ~3;
        int imageSize = stride * height;
        int fileSize = 54 + imageSize;
        var bytes = new byte[fileSize];

        bytes[0] = (byte)'B'; bytes[1] = (byte)'M';
        BitConverter.GetBytes(fileSize).CopyTo(bytes, 2);
        BitConverter.GetBytes(54).CopyTo(bytes, 10);
        BitConverter.GetBytes(40).CopyTo(bytes, 14);
        BitConverter.GetBytes(width).CopyTo(bytes, 18);
        BitConverter.GetBytes(topDown ? -height : height).CopyTo(bytes, 22);
        BitConverter.GetBytes((short)1).CopyTo(bytes, 26);
        BitConverter.GetBytes((short)24).CopyTo(bytes, 28);
        BitConverter.GetBytes(imageSize).CopyTo(bytes, 34);

        using var normalized = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(normalized))
        {
            g.Clear(EngineColors.TransparentKey);
            g.DrawImage(source, 0, 0, width, height);
        }

        var data = normalized.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly,
            PixelFormat.Format24bppRgb);
        try
        {
            var row = new byte[stride];
            for (int y = 0; y < height; y++)
            {
                int sourceY = topDown ? y : height - 1 - y;
                Marshal.Copy(IntPtr.Add(data.Scan0, sourceY * data.Stride), row, 0, Math.Min(stride, Math.Abs(data.Stride)));
                Buffer.BlockCopy(row, 0, bytes, 54 + y * stride, stride);
            }
        }
        finally
        {
            normalized.UnlockBits(data);
        }

        return bytes;
    }

    private static bool IsPng(byte[] b) => b.Length > 8 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G';

    private static bool IsJpeg(byte[] b) => b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8;
}
