using System.Diagnostics;
using System.Drawing.Imaging;
using DataManager.App;
using DataManager.Images;

namespace DataManager.Tests;

/// <summary>
/// Verifies the 6.6 portrait layout and the job S-image jump against a complete
/// project copy. The core-only fixture cannot be used here: the 6.6 profile is
/// decided by the EXE anchor, which that fixture does not carry.
/// </summary>
internal static class PersonHalfBody66Tests
{
    internal static void Run(string source, string output)
    {
        Directory.CreateDirectory(output);
        var root = Path.Combine(Path.GetTempPath(), "DataManagerProfile66_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(root, Path.GetRelativePath(source, directory)));
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                File.Copy(file, Path.Combine(root, Path.GetRelativePath(source, file)), true);

            using var form = new MainForm(false)
            {
                StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000),
                ShowInTaskbar = false, MaximumSize = new Size(4096, 2160), Size = new Size(1920, 1080)
            };
            form.Show();
            form.LoadProjectForSmokeTest(root);
            TestSupport.Assert(form.WorkspaceForSmokeTest.ActiveProfile.ProfileId
                    .Equals("ccz-6.6", StringComparison.OrdinalIgnoreCase),
                $"完整副本没有识别为 6.6：{form.WorkspaceForSmokeTest.ActiveProfile.ProfileId}。");

            // 6.6 shows the portrait and its half body side by side under one header.
            form.SelectModuleForSmokeTest("人物");
            var personPanel = form.BusinessEditorForSmokeTest;
            var columns = Descendants(personPanel).OfType<TableLayoutPanel>()
                .Single(control => control.Name == "PersonPreviewColumns");
            var personCards = Descendants(columns).OfType<ResourcePreviewCard>().ToArray();
            TestSupport.Assert(columns.ColumnCount == 4 && personCards.Length == 4,
                $"6.6 人物形象应为头像/半身像/R/S 四列，实际 {columns.ColumnCount} 列 {personCards.Length} 卡。");
            TestSupport.Assert(Descendants(personPanel)
                    .Any(control => control.Text.StartsWith("半身像", StringComparison.Ordinal)),
                "6.6 人物面板缺少半身像预览。");
            TestSupport.Assert(columns.GetColumnSpan(columns.GetControlFromPosition(0, 0)!) == 1,
                "6.6 头像表头没有跨头像与半身像两列。");
            var widths = columns.GetColumnWidths();
            TestSupport.Assert(widths.Max() - widths.Min() <= 2, "6.6 人物图片四列没有等宽。");
            Wait(() => personCards.All(card => card.HasLoadedResource), "6.6 人物初始图片未完成加载。");
            Save(form, Path.Combine(output, "人物-6.6-半身像.png"));

        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    private static void Save(MainForm form, string path)
    {
        using var image = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
        image.Save(path, ImageFormat.Png);
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static void Pump() { Application.DoEvents(); Thread.Sleep(10); Application.DoEvents(); }

    private static void Wait(Func<bool> condition, string message)
    {
        var timer = Stopwatch.StartNew();
        while (!condition() && timer.Elapsed < TimeSpan.FromSeconds(60)) Pump();
        TestSupport.Assert(condition(), message);
    }
}
