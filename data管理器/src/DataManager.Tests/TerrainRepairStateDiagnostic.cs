using System.Reflection;
using System.Windows.Forms;
using TerrainMapManager.App;
using TerrainMapManager.Models;

namespace DataManager.Tests;

internal static class TerrainRepairStateDiagnostic
{
    public static int Run(string root)
    {
        root = Path.GetFullPath(root);
        var form = new Form();
        var panel = new TerrainEditorPanel();
        panel.Host = new WinFormsTerrainEditorHost(() => form);
        form.Controls.Add(panel);
        panel.BindProject(root, Path.Combine(root, "notes"), "diagnostic");

        var toolbar = typeof(TerrainEditorPanel)
            .GetField("_toolbar", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel)!;
        var repairBtn = (Button)toolbar.GetType()
            .GetProperty("RepairButton", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(toolbar)!;
        var openBtn = (Button)toolbar.GetType()
            .GetProperty("OpenButton", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(toolbar)!;
        var slotBtn = (Button)typeof(TerrainEditorPanel)
            .GetField("_repairSlotButton", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel)!;

        var legacy = panel.Slots.Count(v => !v.IsOrphan && v.State == TerrainSlotState.LegacyTruncated);
        var rowAligned = panel.Slots.Count(v => !v.IsOrphan && v.State == TerrainSlotState.LegacyRowAligned);
        Console.WriteLine($"ROOT={root}");
        Console.WriteLine($"SLOTS={panel.Slots.Count} LEGACY_TRUNC={legacy} LEGACY_ROW={rowAligned}");
        Console.WriteLine($"REPAIR_OLD_ENABLED={repairBtn.Enabled} TEXT={repairBtn.Text}");
        Console.WriteLine($"REPAIR_SLOT_ENABLED={slotBtn.Enabled}");
        Console.WriteLine($"OPEN_BUTTON_TEXT={openBtn.Text}");

        panel.ReleaseProject();
        form.Dispose();
        return 0;
    }
}