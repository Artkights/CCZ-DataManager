using System.Runtime.InteropServices;

namespace UiManager.Core.Assets;

/// <summary>DLL 中 RT_BITMAP 的写回（BeginUpdateResourceW → UpdateResourceW → EndUpdateResourceW）。</summary>
public static class DllBitmapWriter
{
    private const uint RtBitmap = 2;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr BeginUpdateResourceW(string fileName, bool deleteExistingResources);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateResourceW(IntPtr handle, IntPtr type, IntPtr name, ushort language,
        byte[]? data, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool EndUpdateResourceW(IntPtr handle, bool discard);

    /// <summary>把完整 BMP 文件字节转为 RT_BITMAP 需要的 DIB（去掉 14 字节文件头）。</summary>
    public static byte[] ToDib(byte[] bmpOrDib)
    {
        if (bmpOrDib.Length > 54 && bmpOrDib[0] == 'B' && bmpOrDib[1] == 'M')
            return bmpOrDib.AsSpan(14).ToArray();
        return bmpOrDib;
    }

    public static byte[]? ReadDib(string dllPath, int resourceId)
    {
        if (!Binary.PeImage.TryLoad(dllPath, out var image, out _) || image == null) return null;
        var entry = Binary.PeResourceDirectory.ReadType(image, Binary.PeResourceDirectory.TypeBitmap)
            .FirstOrDefault(e => e.NameId == resourceId);
        return entry == null ? null : Binary.PeResourceDirectory.ReadData(image, entry);
    }

    /// <summary>写入单个位图；失败时返回错误文本（不抛异常，避免 REST 资源句柄泄漏）。</summary>
    public static string? Replace(string dllPath, int resourceId, byte[] dib, ushort language = 0)
    {
        var handle = BeginUpdateResourceW(dllPath, false);
        if (handle == IntPtr.Zero)
            return $"BeginUpdateResource 失败：{Marshal.GetLastWin32Error()}";

        string? error = null;
        bool updated = UpdateResourceW(handle, (IntPtr)RtBitmap, (IntPtr)resourceId, language, dib, (uint)dib.Length);
        if (!updated) error = $"UpdateResource 失败：{Marshal.GetLastWin32Error()}";

        bool ended = EndUpdateResourceW(handle, !updated);
        if (updated && !ended) error = $"EndUpdateResource 失败：{Marshal.GetLastWin32Error()}";

        return error;
    }
}
