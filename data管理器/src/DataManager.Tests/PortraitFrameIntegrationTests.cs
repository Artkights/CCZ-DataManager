using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using DataManager.Images;
using ImageManager.App;
using ImageManager.Core;

namespace DataManager.Tests;

internal static class PortraitFrameIntegrationTests
{
    public static void Run(string basePath)
    {
        var root = TestSupport.CreateCoreCopy(basePath);
        try
        {
            File.WriteAllBytes(Path.Combine(root, "Face.e5"), BuildFaceArchive());
            using var panel = new IntegratedResourcePanel();
            panel.LoadProject(root, "Face");
            WaitLoaded(panel);
            var page = Descendants(panel).OfType<ImageGridPage>().Single();
            var buttons = Descendants(page).OfType<Button>().Select(button => button.Text).ToArray();
            TestSupport.Assert(buttons.Contains("套头像框"), "Face 分类没有“套头像框”入口。");
            TestSupport.Assert(buttons.Contains("像素编辑"), "Face 分类缺少原有像素编辑入口。");
        }
        finally { Directory.Delete(root, true); }
    }

    private static void WaitLoaded(IntegratedResourcePanel panel)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!panel.LoadingTask.IsCompleted)
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(20)) throw new InvalidOperationException("头像框集成测试加载超时。");
            Application.DoEvents();
            Thread.Sleep(5);
        }
        panel.LoadingTask.GetAwaiter().GetResult();
        Application.DoEvents();
    }

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private static byte[] BuildFaceArchive()
    {
        var payloads = Enumerable.Range(0, 9).Select(_ => Bmp(120, 120, Color.Blue)).ToArray();
        var offset = E5Archive.IndexOffset + payloads.Length * E5Archive.EntrySize + 4;
        var result = new byte[offset + payloads.Sum(payload => payload.Length)];
        "Ls11"u8.CopyTo(result);
        for (var index = 0; index < 256; index++) result[16 + index] = (byte)index;
        for (var index = 0; index < payloads.Length; index++)
        {
            var at = E5Archive.IndexOffset + index * 12;
            BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(at), payloads[index].Length);
            BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(at + 4), payloads[index].Length);
            BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(at + 8), offset);
            payloads[index].CopyTo(result, offset);
            offset += payloads[index].Length;
        }
        return result;
    }

    private static byte[] Bmp(int width, int height, Color color)
    {
        using var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(color);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Bmp);
        return stream.ToArray();
    }
}
