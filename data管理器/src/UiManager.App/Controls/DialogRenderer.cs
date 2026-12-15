using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace UiManager.App.Controls;

/// <summary>用 Windows 对话框管理器真实建框并抓图，生成对照预览。</summary>
public static class DialogRenderer
{
    private const int SwShowNoActivate = 4;
    private const uint WmPrint = 0x0317;
    private const int PrfClient = 0x4 | 0x8 | 0x10;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageW(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDialogIndirectParamW(IntPtr instance, IntPtr template, IntPtr parent,
        IntPtr dialogProc, IntPtr initParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr handle, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr handle, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr handle, int command);

    [DllImport("user32.dll")]
    private static extern bool UpdateWindow(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr handle, IntPtr hdc, uint flags);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr handle, ref POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr handle, IntPtr hdc);

    private delegate IntPtr DialogProc(IntPtr hDlg, uint message, IntPtr wParam, IntPtr lParam);

    // 返回 0 让对话框管理器走默认处理
    private static readonly DialogProc Stub = (_, _, _, _) => IntPtr.Zero;
    private static readonly IntPtr StubPointer = Marshal.GetFunctionPointerForDelegate(Stub);

    public sealed record DialogRender(Bitmap Window, Rectangle ClientInWindow, Size ClientSize)
    {
        public Bitmap ClientBitmap()
        {
            var area = Rectangle.Intersect(ClientInWindow, new Rectangle(0, 0, Window.Width, Window.Height));
            if (area.Width <= 0 || area.Height <= 0) return new Bitmap(Window);
            return Window.Clone(area, Window.PixelFormat);
        }
    }

    public static Bitmap? Render(byte[] templateBytes) => RenderDetailed(templateBytes)?.Window;

    public static DialogRender? RenderDetailed(byte[] templateBytes)
    {
        if (templateBytes.Length < 32) return null;
        IntPtr memory = Marshal.AllocHGlobal(templateBytes.Length);
        try
        {
            Marshal.Copy(templateBytes, 0, memory, templateBytes.Length);
            var dialog = CreateDialogIndirectParamW(IntPtr.Zero, memory, IntPtr.Zero, StubPointer, IntPtr.Zero);
            if (dialog == IntPtr.Zero) return null;

            try
            {
                ShowWindow(dialog, SwShowNoActivate);
                UpdateWindow(dialog);
                Application.DoEvents();
                if (!GetWindowRect(dialog, out var rect)) return null;
                if (!GetClientRect(dialog, out var client)) return null;
                var clientOrigin = new POINT { X = 0, Y = 0 };
                ClientToScreen(dialog, ref clientOrigin);
                var clientInWindow = new Rectangle(clientOrigin.X - rect.Left, clientOrigin.Y - rect.Top,
                    Math.Max(1, client.Right - client.Left), Math.Max(1, client.Bottom - client.Top));
                int width = rect.Right - rect.Left;
                int height = rect.Bottom - rect.Top;
                if (width <= 0 || height <= 0 || width > 2000 || height > 2000) return null;

                var screen = GetDC(IntPtr.Zero);
                var memDc = CreateCompatibleDC(screen);
                var bitmap = CreateCompatibleBitmap(screen, width, height);
                var previous = SelectObject(memDc, bitmap);
                try
                {
                    if (!PrintWindow(dialog, memDc, 0))
                    {
                        PrintWindow(dialog, memDc, 2);
                        SendMessageW(dialog, WmPrint, memDc, (IntPtr)PrfClient);
                    }
                    using var result = Image.FromHbitmap(bitmap);
                    return new DialogRender(new Bitmap(result), clientInWindow,
                        new Size(client.Right - client.Left, client.Bottom - client.Top));
                }
                finally
                {
                    SelectObject(memDc, previous);
                    DeleteObject(bitmap);
                    DeleteDC(memDc);
                    ReleaseDC(IntPtr.Zero, screen);
                }
            }
            finally
            {
                DestroyWindow(dialog);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }
}
