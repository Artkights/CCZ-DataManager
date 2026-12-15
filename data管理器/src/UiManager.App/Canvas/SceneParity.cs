using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using UiManager.Core.Editing;

namespace UiManager.App.Canvas;

/// <summary>实机截图对齐与三栏对比报告（预览 | 实机 | 差异）。</summary>
public static class SceneParity
{
    public static Bitmap ComposeReference(Bitmap source, SceneReference calibration, Size canvas, Color background)
    {
        var result = new Bitmap(canvas.Width, canvas.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(result);
        g.Clear(background);
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        var target = new Rectangle(
            calibration.OffsetX,
            calibration.OffsetY,
            Math.Max(1, (int)Math.Round(source.Width * calibration.Scale)),
            Math.Max(1, (int)Math.Round(source.Height * calibration.Scale)));
        g.DrawImage(source, target);
        return result;
    }

    public static (Bitmap Report, double DiffPercent) BuildReport(Bitmap preview, Bitmap reference,
        SceneReference calibration, Size canvas, Color background)
    {
        using var aligned = ComposeReference(reference, calibration, canvas, background);
        using var diff = BuildDiff(preview, aligned);
        double percent = DiffPercent(preview, aligned);

        const int gap = 4;
        var report = new Bitmap(canvas.Width * 3 + gap * 2, canvas.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(report))
        {
            g.Clear(Color.FromArgb(28, 28, 30));
            g.DrawImage(preview, new Point(0, 0));
            g.DrawImage(aligned, new Point(canvas.Width + gap, 0));
            g.DrawImage(diff, new Point(canvas.Width * 2 + gap * 2, 0));

            using var font = new Font("Microsoft YaHei UI", 10f, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, "预览", font, new Point(4, 4), Color.White);
            TextRenderer.DrawText(g, "实机", font, new Point(canvas.Width + gap + 4, 4), Color.White);
            TextRenderer.DrawText(g, $"差异 {percent:0.00}%", font,
                new Point(canvas.Width * 2 + gap * 2 + 4, 4), Color.FromArgb(255, 220, 140));
        }
        return (report, percent);
    }

    private static Bitmap BuildDiff(Bitmap preview, Bitmap aligned)
    {
        var a = ToArgb(preview);
        var b = ToArgb(aligned);
        try
        {
            var rect = new Rectangle(0, 0, a.Width, a.Height);
            var dataA = a.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var dataB = b.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int bytes = Math.Abs(dataA.Stride) * a.Height;
                var bufferA = new byte[bytes];
                var bufferB = new byte[bytes];
                Marshal.Copy(dataA.Scan0, bufferA, 0, bytes);
                Marshal.Copy(dataB.Scan0, bufferB, 0, bytes);

                var result = new Bitmap(a.Width, a.Height, PixelFormat.Format32bppArgb);
                var dataR = result.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    var output = new byte[bytes];
                    for (int i = 0; i + 3 < bytes; i += 4)
                    {
                        int db = Math.Abs(bufferA[i] - bufferB[i]);
                        int dg = Math.Abs(bufferA[i + 1] - bufferB[i + 1]);
                        int dr = Math.Abs(bufferA[i + 2] - bufferB[i + 2]);
                        int value = Math.Min(255, Math.Max(db, Math.Max(dg, dr)) * 3);
                        byte gray = (byte)value;
                        output[i] = gray;
                        output[i + 1] = gray;
                        output[i + 2] = gray;
                        output[i + 3] = 255;
                    }
                    Marshal.Copy(output, 0, dataR.Scan0, bytes);
                }
                finally
                {
                    result.UnlockBits(dataR);
                }
                return result;
            }
            finally
            {
                a.UnlockBits(dataA);
                b.UnlockBits(dataB);
            }
        }
        finally
        {
            a.Dispose();
            b.Dispose();
        }
    }

    public static double DiffPercent(Bitmap preview, Bitmap aligned)
    {
        var a = ToArgb(preview);
        var b = ToArgb(aligned);
        try
        {
            var rect = new Rectangle(0, 0, a.Width, a.Height);
            var dataA = a.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var dataB = b.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int bytes = Math.Abs(dataA.Stride) * a.Height;
                var bufferA = new byte[bytes];
                var bufferB = new byte[bytes];
                Marshal.Copy(dataA.Scan0, bufferA, 0, bytes);
                Marshal.Copy(dataB.Scan0, bufferB, 0, bytes);

                long different = 0;
                long total = bytes / 4;
                for (int i = 0; i + 3 < bytes; i += 4)
                {
                    int db = Math.Abs(bufferA[i] - bufferB[i]);
                    int dg = Math.Abs(bufferA[i + 1] - bufferB[i + 1]);
                    int dr = Math.Abs(bufferA[i + 2] - bufferB[i + 2]);
                    if (Math.Max(db, Math.Max(dg, dr)) > 24) different++;
                }
                return total == 0 ? 0 : different * 100.0 / total;
            }
            finally
            {
                a.UnlockBits(dataA);
                b.UnlockBits(dataB);
            }
        }
        finally
        {
            a.Dispose();
            b.Dispose();
        }
    }

    private static Bitmap ToArgb(Bitmap source)
    {
        var copy = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(copy);
        g.DrawImage(source, new Rectangle(0, 0, source.Width, source.Height));
        return copy;
    }
}
