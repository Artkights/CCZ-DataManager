using System.Runtime.InteropServices;
using System.Text;

namespace UiManager.Core.Text;

/// <summary>
/// GBK(936) 编解码。.NET 8 不再内置 936，而项目不能假设目标机有
/// System.Text.Encoding.CodePages（界面管理器走框架依赖单文件发布），
/// 因此直接调 Windows 的 MultiByteToWideChar/WideCharToMultiByte；
/// 非 Windows 平台回退 Latin1（仅用于诊断，不参与写回）。
/// </summary>
public static class GbkCodec
{
    public const int CodePage = 936;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int MultiByteToWideChar(uint codePage, uint flags, byte[] bytes, int byteCount,
        IntPtr wideChars, int charCount);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int WideCharToMultiByte(uint codePage, uint flags, [MarshalAs(UnmanagedType.LPWStr)] string text,
        int charCount, byte[]? bytes, int byteCount, IntPtr defaultChar, IntPtr usedDefaultChar);

    public static string Decode(byte[] bytes, int offset, int count)
    {
        if (count <= 0) return string.Empty;
        var slice = bytes.AsSpan(offset, count).ToArray();
        if (!OperatingSystem.IsWindows()) return Encoding.Latin1.GetString(slice);

        int chars = MultiByteToWideChar(CodePage, 0, slice, slice.Length, IntPtr.Zero, 0);
        if (chars <= 0) return Encoding.Latin1.GetString(slice);
        IntPtr buffer = Marshal.AllocHGlobal(chars * 2);
        try
        {
            int written = MultiByteToWideChar(CodePage, 0, slice, slice.Length, buffer, chars);
            return written <= 0 ? Encoding.Latin1.GetString(slice) : Marshal.PtrToStringUni(buffer, written);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public static byte[] Encode(string text)
    {
        if (string.IsNullOrEmpty(text)) return Array.Empty<byte>();
        if (!OperatingSystem.IsWindows()) return Encoding.Latin1.GetBytes(text);

        int count = WideCharToMultiByte(CodePage, 0, text, text.Length, null, 0, IntPtr.Zero, IntPtr.Zero);
        if (count <= 0) return Encoding.Latin1.GetBytes(text);
        var buffer = new byte[count];
        int written = WideCharToMultiByte(CodePage, 0, text, text.Length, buffer, count, IntPtr.Zero, IntPtr.Zero);
        return written <= 0 ? Encoding.Latin1.GetBytes(text) : buffer;
    }
}