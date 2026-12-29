using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using DataManager.App;
using DataManager.Core.Models;
using DataManager.Core.Scanner;

namespace DataManager.Tests;

/// <summary>Temporary diagnostic harness: observe the engine-effect page as the UI builds it.</summary>
internal static class DmUiProbe
{
    public static void Run(string sourceRoot, string? outputDirectory = null)
    {
        var copy = TestSupport.CreateCoreCopy(sourceRoot, restoreKnown65Snapshot: false);
        try
        {
            using var form = new MainForm(openDefaultProject: false)
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-30000, -30000),
                ShowInTaskbar = false
            };
            form.Show();
            form.LoadProjectForSmokeTest(copy);
            form.SelectModuleForSmokeTest("__engine");
            var deadline = DateTime.UtcNow.AddSeconds(60);
            do { Pump(); } while (form.EngineScanPendingForSmokeTest && DateTime.UtcNow < deadline);
            Pump();
            Console.WriteLine($"PENDING={form.EngineScanPendingForSmokeTest}");
            var report = form.EngineReportForSmokeTest;
            Console.WriteLine($"REPORT={(report == null ? "null" : report.EngineVersion + "/" + report.NameCount + "/" + report.Effects.Count)}");
            var detail = form.EngineDetailForSmokeTest;
            Console.WriteLine($"TITLE={detail.TitleForSmokeTest}");
            Console.WriteLine($"DESC_ENABLED={detail.DescriptionEditorForSmokeTest.Editor.Enabled} DESC_HEIGHT={detail.DescriptionEditorForSmokeTest.Height}/{detail.DescriptionEditorForSmokeTest.Editor.Height} DESC_TEXT={detail.DescriptionEditorForSmokeTest.Editor.Text}");
            Console.WriteLine($"NAME_ENABLED={detail.NameEditorForSmokeTest.Editor.Enabled}");
            Console.WriteLine($"SUFFIX_ENABLED={detail.SuffixComboForSmokeTest.Enabled}");

            var list = form.EntityListForSmokeTest;
            Console.WriteLine($"LIST_COUNT={list.Items.Count} FIRST={list.Items[0]}");
            list.SelectedIndex = 0;
            Pump();
            detail.DescriptionEditorForSmokeTest.Editor.Text = "探针说明ABC";
            Pump();
            Console.WriteLine($"HAS_PENDING_AFTER_DESC={detail.HasPendingChanges} WRITE_ENABLED={detail.WriteButtonForSmokeTest.Enabled}");
            var save = form.SavePendingForSmokeTest();
            Console.WriteLine($"SAVE={save.Saved} MSGS={string.Join(" | ", save.Messages)}");
            Pump(20);
            var after = new EngineEffectScanService().Scan(form.WorkspaceForSmokeTest);
            var row0 = after.Effects.FirstOrDefault(row => row.EffectId == 0);
            Console.WriteLine($"AFTER_DESC={row0?.Description}");
            Console.WriteLine($"AFTER_HAS_PENDING={detail.HasPendingChanges}");

            if (!string.IsNullOrWhiteSpace(outputDirectory))
            {
                Directory.CreateDirectory(outputDirectory);
                form.Size = new Size(1600, 1000);
                form.PerformLayout();
                Pump(10);
                using var bitmap = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                bitmap.Save(Path.Combine(outputDirectory, "engine-page.png"), ImageFormat.Png);
                Console.WriteLine("SCREENSHOT=" + Path.Combine(outputDirectory, "engine-page.png"));
            }
            form.Close();
        }
        finally
        {
            try { Directory.Delete(copy, true); } catch (IOException) { }
        }
    }

    private static void Pump(int rounds = 6)
    {
        for (var index = 0; index < rounds; index++)
        {
            TestSupport.PumpUi();
            Thread.Sleep(8);
        }
    }
}
