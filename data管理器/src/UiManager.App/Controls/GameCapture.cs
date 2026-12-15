using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace UiManager.App.Controls;

/// <summary>抓取游戏窗口（只截图，不模拟点击、不改存档）。</summary>
public static class GameCapture
{
    private const int SwShowNoActivate = 4;
    private const uint WmPrint = 0x0317;
    private const int PrfClient = 0x4 | 0x8 | 0x10;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr handle, System.Text.StringBuilder name, int max);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr handle, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr handle, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr handle, ref POINT point);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr handle, IntPtr hdc, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr handle, IntPtr hdc);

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

    private delegate bool EnumProc(IntPtr handle, IntPtr lParam);

    public sealed record CaptureResult(string PngPath, string MetaPath, int ClientWidth, int ClientHeight,
        uint Dpi, Rectangle WindowRect, string ClassName);

    public static CaptureResult? Capture(string outputPath, bool closeAfter = false)
    {
        var handle = FindGameWindow();
        if (handle == IntPtr.Zero)
        {
            Console.Error.WriteLine("未找到游戏窗口（类名 SOUSOU 或 Ekd5 进程）。");
            return null;
        }

        var name = new System.Text.StringBuilder(64);
        GetClassNameW(handle, name, name.Capacity);

        GetClientRect(handle, out var client);
        GetWindowRect(handle, out var window);
        var origin = new POINT();
        ClientToScreen(handle, ref origin);
        uint dpi = GetDpiForWindow(handle);
        if (dpi == 0) dpi = 96;

        int width = Math.Max(1, window.Right - window.Left);
        int height = Math.Max(1, window.Bottom - window.Top);

        var screen = GetDC(IntPtr.Zero);
        var memDc = CreateCompatibleDC(screen);
        var bitmap = CreateCompatibleBitmap(screen, width, height);
        var previous = SelectObject(memDc, bitmap);
        try
        {
            PrintWindow(handle, memDc, 2);
            using var image = Image.FromHbitmap(bitmap);
            using var copy = new Bitmap(image);
            CopyTo(copy, outputPath);
        }
        finally
        {
            SelectObject(memDc, previous);
            DeleteObject(bitmap);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screen);
        }

        var meta = new
        {
            @class = name.ToString(),
            window = new { x = window.Left, y = window.Top, w = width, h = height },
            client = new { w = client.Right - client.Left, h = client.Bottom - client.Top },
            clientOrigin = new { x = origin.X, y = origin.Y },
            dpi,
            scale = dpi / 96.0,
            logicalClient = new
            {
                w = (int)Math.Round((client.Right - client.Left) / (dpi / 96.0)),
                h = (int)Math.Round((client.Bottom - client.Top) / (dpi / 96.0))
            },
            capturedAt = DateTimeOffset.Now.ToString("O")
        };
        string metaPath = Path.ChangeExtension(outputPath, ".json");
        File.WriteAllText(metaPath, JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }));

        if (closeAfter) PostMessageW(handle, 0x0010, IntPtr.Zero, IntPtr.Zero);

        return new CaptureResult(outputPath, metaPath, client.Right - client.Left, client.Bottom - client.Top,
            dpi, new Rectangle(window.Left, window.Top, width, height), name.ToString());
    }

    private static void CopyTo(Bitmap source, string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        source.Save(path, ImageFormat.Png);
    }

    private static IntPtr FindGameWindow()
    {
        var byClass = FindWindowW("SOUSOU", null);
        if (byClass != IntPtr.Zero) return byClass;

        IntPtr found = IntPtr.Zero;
        EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle)) return true;
            GetWindowThreadProcessId(handle, out uint pid);
            string? processName = null;
            try { processName = Process.GetProcessById((int)pid).ProcessName; } catch { }
            if (processName == null || !processName.Equals("Ekd5", StringComparison.OrdinalIgnoreCase)) return true;

            var name = new System.Text.StringBuilder(64);
            GetClassNameW(handle, name, name.Capacity);
            if (name.ToString().Equals("SOUSOU", StringComparison.OrdinalIgnoreCase))
            {
                found = handle;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }
}
