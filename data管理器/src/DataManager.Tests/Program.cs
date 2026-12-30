﻿
using System.Globalization;
using DataManager.Core.Domain;
using DataManager.Core.Scanner;

namespace DataManager.Tests;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        DataManager.App.ApplicationBootstrap.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        var testHistoryBase = args.FirstOrDefault() == "--scene-terrain" && args.Length > 1
            ? Path.Combine(Path.GetFullPath(args[1]), "data管理器", "验证", "2026-10-23-内场景地形编辑")
            : Path.GetTempPath();
        var testHistoryRoot = Path.Combine(testHistoryBase, "DataManagerHistoryTests_" + Guid.NewGuid().ToString("N"));
        using var historyScope = DataManager.Core.History.ProjectHistoryPaths.UseBaseDirectory(testHistoryRoot);
        try
        {
            if (args.FirstOrDefault() == "--level-bind") { AccessoryAlignmentTests.RunLevelBind(args[1]); return 0; }
            if (args.FirstOrDefault() == "--growth-space") { GrowthSpaceTests.Run(args[1], args[2]); return 0; }
            if (args.FirstOrDefault() == "--extended64") { Extended64Tests.Run(args[1], args[2]); return 0; }
            if (args.FirstOrDefault() == "--engine-layout")
            {
                EngineLayoutTests.Run(args[1], args[2]);
                return 0;
            }
            if (args.FirstOrDefault() == "--item-roundtrip")
            {
                ProfileWriteTests.CheckItemRoundTrip(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--first-pages")
            {
                RuntimePerformanceTests.FirstPages(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--layout-audit" && args.Length == 3)
            {
                var workspace = new DataManager.Core.Editing.ProjectWorkspace();
                workspace.Open(Path.GetFullPath(args[1]));
                File.WriteAllText(args[2], System.Text.Json.JsonSerializer.Serialize(new
                {
                    workspace.ActiveProfile.VariantId,
                    Tables = workspace.Definitions.Select(d => new {
                        d.Key, d.FileName, d.DataOffset, d.RowCount, d.RowSize, d.BeginId, d.RecordCodecKey,
                        Capability = d.Capability.ToString(), Loaded = workspace.Documents.ContainsKey(d.Key),
                        Fields = d.Fields.Select(f => new { f.Name, f.Offset, f.Size, Policy = f.Policy.ToString(), Kind = f.Kind.ToString() })
                    })
                }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                return 0;
            }
            if (args.FirstOrDefault() == "--startup-audit")
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                using var form = new DataManager.App.MainForm(false) { ShowInTaskbar = false,
                    StartPosition = FormStartPosition.Manual, Location = new(-32000, -32000) };
                var ctor = clock.ElapsedMilliseconds;
                form.Show();
                Application.DoEvents();
                var shown = clock.ElapsedMilliseconds;
                form.LoadProjectForSmokeTest(Path.GetFullPath(args[1]));
                Application.DoEvents();
                var loaded = clock.ElapsedMilliseconds;
                var tabs = (TabControl)typeof(DataManager.App.MainForm).GetField("_moduleTabs",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(form)!;
                var editor = typeof(DataManager.App.MainForm).GetField("_terrainEditor",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
                TestSupport.Assert(editor.GetValue(form) == null, "地形编辑器提前创建");
                var terrain = tabs.TabPages.Cast<TabPage>().Single(p => p.Tag as string == "__terrain");
                tabs.SelectedTab = terrain;
                Application.DoEvents();
                var first = clock.ElapsedMilliseconds;
                var panel = editor.GetValue(form) ?? throw new Exception("未创建地形编辑器");
                TestSupport.Assert((bool)panel.GetType().GetProperty("HasProject")!.GetValue(panel)!, "地形未绑定");
                tabs.SelectedIndex = 0;
                Application.DoEvents();
                var again = clock.ElapsedMilliseconds;
                tabs.SelectedTab = terrain;
                Application.DoEvents();
                if (tabs.SelectedTab != terrain || editor.GetValue(form) != panel) throw new Exception("地形页未打开");
                Console.WriteLine($"ctor={ctor} show={shown-ctor} load={loaded-shown} ready={loaded} terrain={first-loaded} revisit={clock.ElapsedMilliseconds-again}");
                return 0;
            }
            if (args.FirstOrDefault() == "--accessory-ui") { ItemSemanticEditingTests.RunLevelUi(args[1]); return 0; }
            if (args.FirstOrDefault() == "--accessory-alignment") { AccessoryAlignmentTests.Run(args[1],args[2]); return 0; }
            if (args.FirstOrDefault() == "--terrain-slots")
                return TerrainSlotTests.Run();
            if (args.FirstOrDefault() == "--terrain-repair-state" && args.Length > 1)
                return TerrainRepairStateDiagnostic.Run(args[1]);
            if (args.FirstOrDefault() == "--effect-probe" && args.Length >= 2)
                return EffectProbeDiagnostic.Run(Path.GetFullPath(args[1]));
            if (args.FirstOrDefault() == "--person-half-body-66" && args.Length >= 3)
            {
                PersonHalfBody66Tests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--query-choice-binding" && args.Length >= 3)
            {
                QueryChoiceBindingPerformanceTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), args.Length > 3 ? int.Parse(args[3]) : 30);
                return 0;
            }
            if (args.FirstOrDefault() == "--runtime-session-lifecycle" && args.Length >= 3)
            {
                RuntimeSessionLifecycleTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--query-pipeline" && args.Length >= 2)
            {
                RecordQueryPipelineTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--query-cache")
            {
                RecordQueryCacheTests.Run();
                return 0;
            }
            if (args.FirstOrDefault() == "--responsive-header-layout" && args.Length >= 3)
            {
                ResponsiveHeaderLayoutTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--source-file-read-session" && args.Length >= 2)
            {
                SourceFileReadSessionTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--runtime-performance" && args.Length >= 3)
            {
                RuntimePerformanceTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), args.Length > 3 ? int.Parse(args[3]) : 30);
                return 0;
            }
            if (args.FirstOrDefault() == "--csv-format-only" && args.Length >= 2)
            {
                CsvFormatOnlyImportTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--growth-integration-ui" && args.Length >= 3)
            {
                GrowthIntegrationUiTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-general-constants" && args.Length >= 2)
            {
                EngineGeneralConstantTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--person-image-integration" && args.Length >= 3)
            {
                PersonImageIntegrationTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--strategy-effect-ui" && args.Length >= 2)
            {
                StrategyEffectUiTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--strategy-job-modifier-core" && args.Length >= 2)
            {
                StrategyJobModifierTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--strategy-job-modifier-ui" && args.Length >= 2)
            {
                StrategyJobModifierUiTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--strategy-workbooks" && args.Length >= 2)
            {
                StrategyWorkbookTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--strategy-layout" && args.Length >= 3)
            {
                StrategyLayoutTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]),
                    args.Length > 3 ? float.Parse(args[3], CultureInfo.InvariantCulture) : null);
                return 0;
            }
            if (args.FirstOrDefault() == "--strategy-effect-classes" && args.Length >= 2)
            {
                StrategyEffectClassTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--strategy-extension" && args.Length >= 2)
            {
                StrategyExtensionUiTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--extend-pager-lifecycle")
            {
                ExtendPagerLifecycleTests.Run();
                return 0;
            }
            if (args.FirstOrDefault() == "--extend-hidden-return")
            {
                ExtendHiddenReturnTests.Run();
                return 0;
            }
            if (args.FirstOrDefault() == "--business-preview-owner-lifecycle")
            {
                BusinessPreviewOwnerLifecycleTests.Run();
                return 0;
            }
            if (args.FirstOrDefault() == "--projected-column-reuse" && args.Length >= 2)
            {
                ProjectedColumnReuseTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--history-growth-optimization" && args.Length >= 3)
            {
                HistoryGrowthOptimizationTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--layout-optimization" && args.Length >= 3)
            {
                LayoutOptimizationTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]),
                    args.Length > 3 ? int.Parse(args[3]) : 30);
                return 0;
            }
            if (args.FirstOrDefault() == "--project-lifecycle-optimization" && args.Length >= 3)
            {
                ProjectLifecycleOptimizationTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--history-async-save" && args.Length >= 2)
            {
                HistoryAsyncSaveTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--page-binding-hotspots" && args.Length >= 3)
            {
                PageBindingHotspotTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--image-resource-optimization")
            {
                ImageResourceOptimizationTests.Run();
                return 0;
            }
            if (args.FirstOrDefault() is "--history-v3" or "--history-storage-v3")
            {
                HistoryStorageV3Tests.Run();
                return 0;
            }
            if (args.FirstOrDefault() == "--owned-temporary-workspace")
            {
                OwnedTemporaryWorkspaceTests.Run(args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "CCZOwnedWorkspaceChecks"));
                return 0;
            }
            if (args.FirstOrDefault() == "--optimization-audit" && args.Length >= 3)
            {
                OptimizationAuditTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]),
                    args.Length > 3 ? int.Parse(args[3]) : 30);
                return 0;
            }
            if (args.FirstOrDefault() == "--range-catalog-integration" && args.Length >= 2)
            {
                WorkspaceRangeCatalogTests.Run(Path.GetFullPath(args[1]),
                    args.Length > 2 ? Path.GetFullPath(args[2]) : null);
                return 0;
            }
            if (args.FirstOrDefault() == "--range-integration" && args.Length >= 2)
            {
                RangeIntegrationTests.Run(Path.GetFullPath(args[1]),
                    args.Length > 2 ? Path.GetFullPath(args[2]) : null);
                return 0;
            }
            if (args.FirstOrDefault() is "--r-orphan-append" or "--r-crud")
            {
                ImageWritebackIntegrationTests.CheckOrphan(Path.GetFullPath(args[1]), args[0] == "--r-crud");
                return 0;
            }
            if (args.FirstOrDefault() == "--image-writeback-integration")
            {
                ImageWritebackIntegrationTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : Directory.GetCurrentDirectory());
                return 0;
            }
            if (args.FirstOrDefault() == "--extended-item-storage" && args.Length >= 2)
            {
                ExtendedItemStorageTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--operand-sharing-safety-tests")
            {
                OperandSharingSafetyTests.Run();
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-effect-report-text" && args.Length >= 2)
            {
                EngineEffectReportTextTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-scan-lifecycle" && args.Length >= 3)
            {
                EngineScanLifecycleTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-effect-performance" && args.Length >= 2)
            {
                EngineEffectScanPerformanceTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--effect-binding-groups" && args.Length >= 2)
            {
                EffectBindingGroupTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--three-base-assignments" && args.Length >= 2)
            {
                ThreeBaseAssignmentTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--effect-assignment-layouts" && args.Length >= 2)
            {
                EffectAssignmentLayoutTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-effect-contracts" && args.Length >= 2)
            {
                EngineEffectContractTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-effect-native" && args.Length >= 2)
            {
                NativeEffectAdapterTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-disasm" && args.Length >= 3)
            {
                DumpDisassembly(args, EngineEffectDisassemblyProbe.Dump);
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-find-pattern" && args.Length >= 3)
            {
                var root = Path.GetFullPath(args[1]);
                var exe = Path.Combine(root, "Ekd5.exe");
                var pattern = args[2].Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Select(text => Convert.ToByte(text, 16)).ToArray();
                foreach (var hit in EngineEffectDisassemblyProbe.FindPattern(exe, pattern))
                    Console.WriteLine($"0x{hit:X8}");
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-disasm-fn" && args.Length >= 3)
            {
                var root = Path.GetFullPath(args[1]);
                var exe = Path.Combine(root, "Ekd5.exe");
                foreach (var line in EngineEffectDisassemblyProbe.DumpFunction(exe, Convert.ToUInt32(args[2], 16)))
                    Console.WriteLine(line);
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-disasm-bytes" && args.Length >= 3)
            {
                DumpDisassembly(args, EngineEffectDisassemblyProbe.DumpBytes);
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-constants" && args.Length >= 2)
            {
                EngineConstantTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-constant-audit" && args.Length >= 2)
            {
                EngineConstantAuditTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--battle-formulas" && args.Length >= 2)
            {
                EngineBattleFormulaTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--battle-formula-write" && args.Length >= 2)
            {
                EngineBattleFormulaWriteTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--battle-formula-status" && args.Length >= 2)
            {
                var root = Path.GetFullPath(args[1]);
                var version = args.Length > 2 ? args[2] : null;
                foreach (var value in new EngineBattleFormulaService().Read(
                             Path.Combine(root, "Ekd5.exe"), version))
                {
                    Console.WriteLine($"{value.Definition.Category}\t{value.Definition.DisplayName}\t" +
                        $"{value.Definition.Value64}/{value.Definition.Value65}/{value.Definition.Value66}\t" +
                        $"constants={value.Constants.Count}\teditable={value.EditableCount}");
                    foreach (var constant in value.Constants)
                        Console.WriteLine($"  {constant.Constant.Name}\t{constant.CurrentValue}\t" +
                            $"{constant.Status}\t{constant.Range}\tshared={constant.Shared}\t{constant.Diagnostic}");
                }
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-constant-status" && args.Length >= 2)
            {
                var root = Path.GetFullPath(args[1]);
                var workspace = new DataManager.Core.Editing.ProjectWorkspace();
                workspace.Open(root);
                Console.WriteLine($"PROFILE {workspace.ActiveProfile.ProfileId} {workspace.ActiveProfile.Profile.Version}");
                foreach (var value in new EngineConstantService().Read(workspace))
                    Console.WriteLine($"{value.Definition.Id}\t{value.Definition.DisplayName}\t" +
                        $"{value.NumericValue?.ToString() ?? value.TextValue}\t" +
                        $"{(value.SignatureMatches ? "可改" : "只读")}\t" +
                        $"{value.Definition.Minimum}..{value.Definition.Maximum}\t{value.Diagnostic}");
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-constant-relocations" && args.Length >= 2)
            {
                var root = Path.GetFullPath(args[1]);
                var version = args.Length > 2 ? args[2] : null;
                var checks = new EngineConstantService()
                    .ProbeRelocations(Path.Combine(root, "Ekd5.exe"), version);
                foreach (var check in checks.Where(item => item.Applicable))
                    Console.WriteLine($"{check.DefinitionId}\t{check.Label}\t" +
                        $"exact={check.ExactMatch}\trelocate={check.Relocate}\thits={check.SignatureHits}\t" +
                        string.Join(',', check.HitAddresses.Select(address => $"0x{address:X8}")));
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-constant-contexts" && args.Length >= 2)
            {
                var root = Path.GetFullPath(args[1]);
                var version = args.Length > 2 ? args[2] : null;
                foreach (var suggestion in new EngineConstantService()
                             .SuggestContexts(Path.Combine(root, "Ekd5.exe"), version))
                    Console.WriteLine($"{suggestion.DefinitionId}\t{suggestion.Label}\t" +
                        $"hits={suggestion.Hits}\taddress=0x{suggestion.HitAddress:X8}\t" +
                        $"prefix=[{string.Join(",", suggestion.Prefix.Select(value => $"0x{value:X2}"))}]\t" +
                        $"suffix=[{string.Join(",", suggestion.Suffix.Select(value => $"0x{value:X2}"))}]");
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-effect-assignments" && args.Length >= 2)
            {
                EngineEffectAssignmentTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--assignment-pool-audit" && args.Length >= 2)
            {
                AssignmentPoolAuditTests.Run(Path.GetFullPath(args[1]),
                    args.Length > 2 ? Path.GetFullPath(args[2]) : null);
                return 0;
            }
            if (args.FirstOrDefault() is "--save-appearance" or "--save-appearance-service" or "--save-appearance-images" or "--save-appearance-integration")
            {
                var root = args.Length > 1 ? Path.GetFullPath(args[1]) : Directory.GetCurrentDirectory();
                if (args[0] is "--save-appearance" or "--save-appearance-service") SaveAppearanceSyncTests.Run(root);
                if (args[0] == "--save-appearance-images") RsImageAppearanceSyncTests.Run(root);
                if (args[0] == "--save-appearance-integration") AppearanceSaveIntegrationTests.Run(root);
                if (args[0] == "--save-appearance")
                {
                    SaveAppearanceLayoutTests.Run(root);
                    CreationHistoryTests.Run(root);
                    RsImageAppearanceSyncTests.Run(root);
                    AppearanceSaveIntegrationTests.Run(root);
                }
                return 0;
            }
            if (args.FirstOrDefault() == "--scene-terrain")
            {
                SceneTerrainIntegrationTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : Directory.GetCurrentDirectory());
                return 0;
            }
            if (args.FirstOrDefault() == "--ccz64-configuration" && args.Length == 2)
            {
                Ccz64ConfigurationTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--ccz64-field-writeback" && args.Length == 2)
            {
                FieldWritebackMatrixTests.Run(Path.GetFullPath(args[1]), only64: true);
                return 0;
            }
            if (args.FirstOrDefault() == "--ccz64-compatibility" && args.Length == 4)
            {
                Ccz64CompatibilityTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), Path.GetFullPath(args[3]));
                return 0;
            }
            if (args.FirstOrDefault() == "--effects-removal")
            {
                EffectsRemovalTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--core-algorithm-performance")
            {
                CoreAlgorithmPerformanceTests.Run(Path.GetFullPath(args[1]), args.Length > 2 ? args[2] : "after");
                return 0;
            }
            if (args.FirstOrDefault() == "--workbook-performance")
            {
                WorkbookPerformanceTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--performance-self-audit")
            {
                PerformanceSelfAuditTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--workbook-native")
            {
                WorkbookNativeTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : Path.Combine(Directory.GetCurrentDirectory(), "基底", "加强版6.5未加密版"));
                return 0;
            }
            if (args.FirstOrDefault() == "--page-workbook")
            {
                PageWorkbookTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : Path.Combine(Directory.GetCurrentDirectory(), "基底", "加强版6.5未加密版"));
                WorkbookNativeTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : Path.Combine(Directory.GetCurrentDirectory(), "基底", "加强版6.5未加密版"));
                return 0;
            }
            if (args.FirstOrDefault() == "--save-history-21")
            {
                SaveHistory21RegressionTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : Path.Combine(Directory.GetCurrentDirectory(), "基底", "加强版6.5未加密版"));
                Console.WriteLine("SAVE_HISTORY_21_REGRESSION_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--workspace-file-transforms" && args.Length >= 2)
            {
                WorkspaceFileTransformTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--record-presentation")
            {
                RecordPresentationTests.Run();
                return 0;
            }
            if (args.FirstOrDefault() == "--record-query-bindings" && args.Length >= 2)
            {
                RecordQueryBindingTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--page-wide-csv" && args.Length >= 2)
            {
                PageWideCsvTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--person-id-remap" && args.Length >= 2)
            {
                PersonIdRemapTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--record-query-core" && args.Length >= 2)
            {
                RecordQueryServiceTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--record-query-ui" && args.Length >= 2)
            {
                RecordQueryUiTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--person-table-projection" && args.Length >= 2)
            {
                PersonTableProjectionTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--ui-font-scale")
            {
                UiFontScaleTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--ui-full-page-layout")
            {
                UiFullPageLayoutTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--ui-person-layout")
            {
                UiOptimizationReportTests.Run(args[1], args[2], personOnly: true);
                return 0;
            }
            if (args.FirstOrDefault() == "--ui-optimization-report")
            {
                UiOptimizationReportTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--ui-cleanup-navigation")
            {
                UiCleanupNavigationTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : Path.Combine(Directory.GetCurrentDirectory(), "基底", "加强版6.5未加密版"));
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-effect-scan" && args.Length >= 2)
            {
                EngineEffectScanTests.Run(Path.GetFullPath(args[1]), args.Length > 2 ? Path.GetFullPath(args[2]) : null);
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-effect-evidence" && args.Length >= 3)
            {
                EngineEffectEvidenceTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-effect-coverage" && args.Length >= 2)
            {
                EngineEffectCoverageTests.Run(Path.GetFullPath(args[1]), args.Length > 2 ? Path.GetFullPath(args[2]) : null);
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-effect-constant-coverage" && args.Length >= 2)
            {
                EngineEffectConstantCoverageTests.Run(Path.GetFullPath(args[1]),
                    args.Length > 2 ? Path.GetFullPath(args[2]) : null);
                return 0;
            }
            if (args.FirstOrDefault() == "--jump-table-probe" && args.Length >= 2)
            {
                JumpTableProbeTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-effect-write" && args.Length >= 2)
            {
                EngineEffectWriteTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-effect-ui" && args.Length >= 2)
            {
                EngineEffectUiTests.Run(Path.GetFullPath(args[1]), args.Length > 2 ? Path.GetFullPath(args[2]) : null);
                return 0;
            }
            if (args.FirstOrDefault() == "--real-base-ai3" && args.Length >= 2)
            {
                RealBaseAi3CompatTests.Run(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--engine-assignment-ui" && args.Length >= 3)
            {
                EngineAssignmentUiTests.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                return 0;
            }
            if (args.FirstOrDefault() == "--equipment-types")
            {
                EquipmentTypeCatalogTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : Path.Combine(Directory.GetCurrentDirectory(), "基底", "加强版6.5未加密版"));
                Console.WriteLine("EQUIPMENT_TYPE_CATALOG_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--item-semantic-editing")
            {
                ItemSemanticEditingTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : Directory.GetCurrentDirectory());
                return 0;
            }
            if (args.FirstOrDefault() == "--range-preview-compatibility")
            {
                RangePreviewCompatibilityTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : Directory.GetCurrentDirectory());
                return 0;
            }
            if (args.FirstOrDefault() == "--resource-previews")
            {
                ResourcePreviewTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) :
                    Path.Combine(Directory.GetCurrentDirectory(), "基底", "加强版6.5未加密版"));
                Console.WriteLine("RESOURCE_PREVIEW_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--animation-representative-frames")
            {
                AnimationRepresentativeFrameTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : Directory.GetCurrentDirectory());
                return 0;
            }
            if (args.FirstOrDefault() == "--page-loading")
            {
                PageLoadingTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : Path.Combine(Directory.GetCurrentDirectory(), "基底", "加强版6.5未加密版"));
                return 0;
            }
            var basePath = Environment.GetEnvironmentVariable("DATAMANAGER_TEST_BASE")
                ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "基底", "加强版6.5未加密版"));
            if (args.Length > 1 && args[0] is "--ui-integration" or "--ui-regression" or "--core-regression" or "--core-functional-regression" or "--migration-regression" or "--writeback-hardening")
                basePath = Path.GetFullPath(args[1]);
            if (args.FirstOrDefault() == "--forge-511")
            {
                TestSupport.Assert(new ExtendForgeSlot(0, 511, 3, true).IsConsumable &&
                    new ExtendForgeSlot(0, 511, 3, true).Amount == 3,
                    "511 消耗品未按消耗品解释");
                TestSupport.Assert(!new ExtendForgeSlot(0, 512, 3, true).IsConsumable,
                    "512 不应被识别为消耗品");
                Console.WriteLine("FORGE_511_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--extend-core")
            {
                ProjectRootLocatorTests.Run();
                ExtendDataTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                Console.WriteLine("EXTEND_DATA_CORE_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--extend-compatibility")
            {
                ExtendDataCompatibilityTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                Console.WriteLine("EXTEND_DATA_COMPATIBILITY_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--extend-ui")
            {
                ExtendDataUiTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath, args.Length > 2 ? Path.GetFullPath(args[2]) : null);
                Console.WriteLine("EXTEND_DATA_UI_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--extend-real-matrix")
            {
                var repository = args.Length > 1 ? Path.GetFullPath(args[1]) : TestSupport.RepositoryRootFromBase(basePath);
                var output = args.Length > 2 ? Path.GetFullPath(args[2]) : Path.Combine(repository, "data管理器", "验证", "拓展数据完善-20261019");
                ExtendDataRealBaseMatrixTests.Run(repository, output);
                return 0;
            }
            if (args.FirstOrDefault() == "--writeback-hardening")
            {
                TextConstraintTests.Run();
                ByteTextInputTests.Run();
                WritebackHardeningTests.Run(basePath);
                DraftOperationAtomicityTests.Run(basePath);
                TextPipelineWritebackTests.Run(basePath);
                UiWritebackHardeningTests.Run(basePath);
                Console.WriteLine("WRITEBACK_HARDENING_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--field-writeback-matrix")
            {
                FieldWritebackMatrixTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                Console.WriteLine("FIELD_WRITEBACK_MATRIX_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--draft-operation-atomicity")
            {
                DraftOperationAtomicityTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                return 0;
            }
            if (args.FirstOrDefault() == "--text-pipeline-writeback")
            {
                TextPipelineWritebackTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                return 0;
            }
            if (args.FirstOrDefault() == "--migration-resource-validation")
            {
                MigrationResourceValidationTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                MigrationVerificationTransactionTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                Console.WriteLine("MIGRATION_RESOURCE_VALIDATION_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--ui-writeback-hardening")
            {
                ByteTextInputTests.Run();
                UiWritebackHardeningTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                return 0;
            }
            if (args.FirstOrDefault() == "--resource-infrastructure")
            {
                ResourceInfrastructureTests.Run();
                OptionCatalogTests.Run();
                Console.WriteLine("RESOURCE_INFRASTRUCTURE_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--option-catalog")
            {
                OptionCatalogTests.Run();
                return 0;
            }
            if (args.FirstOrDefault() == "--ui-presentation")
            {
                UiPresentationTests.Run(basePath);
                Console.WriteLine("UI_PRESENTATION_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--atlas-dialog")
            {
                AtlasImportDialogTests.Run();
                Console.WriteLine("ATLAS_IMPORT_DIALOG_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--atlas-ui-acceptance")
            {
                var repository = args.Length > 1 ? Path.GetFullPath(args[1]) : TestSupport.RepositoryRootFromBase(basePath);
                AtlasImportDialogTests.RunAcceptance(repository, args.Length > 2 ? args[2] : null);
                Console.WriteLine("ATLAS_UI_ACCEPTANCE_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--s-image-location")
            {
                SImageLocationTests.Run();
                return 0;
            }
            if (args.FirstOrDefault() == "--animation-preview-ui")
            {
                AnimationPreviewUiTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                Console.WriteLine("ANIMATION_PREVIEW_UI_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--migration-ui")
            {
                MigrationUiTests.Run();
                Console.WriteLine("MIGRATION_UI_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--job-attributes-ui" && args.Length > 1)
            {
                WinFormsSmokeTests.RunJobAttributesIntegration(Path.GetFullPath(args[1]));
                return 0;
            }
            if (args.FirstOrDefault() == "--migration-performance")
            {
                MigrationFieldIsolationPerformanceTests.Run();
                Console.WriteLine("MIGRATION_PERFORMANCE_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--migration-bulk" && args.Length > 1)
            {
                SaveBulkPerformanceTests.Run(args[1]);
                Console.WriteLine("MIGRATION_BULK_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--migration-legacy" && args.Length > 1)
            {
                LegacyDynamicLayoutTests.Run(args[1]);
                Console.WriteLine("LEGACY_DYNAMIC_LAYOUT_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--migration-readonly" && args.Length > 1)
            {
                ReadonlyResourceRollbackTests.Run(args[1]);
                Console.WriteLine("READONLY_RESOURCE_ROLLBACK_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--migration-resources")
            {
                MigrationResourceTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                Console.WriteLine("MIGRATION_RESOURCE_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--migration-icons" && args.Length > 2)
            {
                ImageMigrationConversionTests.Run(args[1], args[2]);
                Console.WriteLine("MIGRATION_IMAGE_CONVERSION_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--migration-real" && args.Length >= 4)
            {
                RealProjectMigrationTests.Run(args[1], args[2], args[3], args.Length > 4 ? args[4] : "apply");
                return 0;
            }
            if (args.FirstOrDefault() == "--resource-bindings")
            {
                ResourceBindingMappingTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                Console.WriteLine("RESOURCE_BINDING_MAPPING_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--history-location")
            {
                HistoryLocationTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                Console.WriteLine("HISTORY_LOCATION_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--unified-history")
            {
                UnifiedHistoryTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                Console.WriteLine("UNIFIED_HISTORY_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() is "--ui-integration" or "--ui-regression")
            {
                WinFormsSmokeTests.RunProjectIntegration(basePath);
                if (args[0] == "--ui-regression") ResourcePreviewTests.Run(basePath);
                Console.WriteLine("UI_INTEGRATION_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--resource-preview")
            {
                ResourcePreviewTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                Console.WriteLine("RESOURCE_PREVIEW_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--migration-regression")
            {
                MigrationFieldIsolationPerformanceTests.Run();
                ReadonlyResourceRollbackTests.Run(basePath);
                AdvancedFeatureTests.Run(basePath);
                Console.WriteLine("MIGRATION_REGRESSION_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() is "--core-regression" or "--core-functional-regression")
            {
                var functionalOnly = args[0] == "--core-functional-regression";
                var failures = new List<Exception>();
                void RunCoreGroup(string name, Action run)
                {
                    if (!functionalOnly) { run(); return; }
                    try { run(); Console.WriteLine($"CORE_GROUP_OK {name}"); }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"CORE_GROUP_FAILED {name}: {ex.Message}");
                        failures.Add(new InvalidOperationException(name, ex));
                    }
                }
                RunCoreGroup(nameof(WorkspaceFileTransformTests), () => WorkspaceFileTransformTests.Run(basePath));
                if (!functionalOnly) FixtureSnapshotTests.Run(basePath);
                RunCoreGroup(nameof(ProfileTests), ProfileTests.Run);
                RunCoreGroup(nameof(RecordCodecTests), RecordCodecTests.Run);
                RunCoreGroup(nameof(PersonQuoteTests), () => PersonQuoteTests.Run(basePath));
                RunCoreGroup(nameof(AssignmentEvidenceTests), () => AssignmentEvidenceTests.Run(basePath));
                RunCoreGroup(nameof(DomainCodecTests), () => DomainCodecTests.Run(basePath));
                RunCoreGroup(nameof(BusinessTableWriteTests), () => BusinessTableWriteTests.Run(basePath));
                RunCoreGroup(nameof(AccessoryGroupCsvTests), () => AccessoryGroupCsvTests.Run(basePath));
                RunCoreGroup(nameof(ScannerTests), () => ScannerTests.Run(basePath));
                RunCoreGroup(nameof(WorkspaceTests), () => WorkspaceTests.Run(basePath));
                RunCoreGroup(nameof(CsvTests), () => CsvTests.Run(basePath));
                RunCoreGroup(nameof(HistoryTests), () => HistoryTests.Run(basePath));
                RunCoreGroup(nameof(UnifiedHistoryTests), () => UnifiedHistoryTests.Run(basePath));
                RunCoreGroup(nameof(ScanMatrixTests), () => ScanMatrixTests.Run(basePath));
                RunCoreGroup(nameof(ProfileWriteTests), () => ProfileWriteTests.Run(basePath));
                if (failures.Count > 0) throw new AggregateException("核心功能回归存在失败组。", failures);
                Console.WriteLine(args[0] == "--core-regression" ? "CORE_REGRESSION_TESTS_OK" : "CORE_FUNCTIONAL_REGRESSION_TESTS_OK");
                return 0;
            }
            if (args.FirstOrDefault() == "--business-table-write")
            {
                BusinessTableWriteTests.Run(args.Length > 1 ? Path.GetFullPath(args[1]) : basePath);
                Console.WriteLine("BUSINESS_TABLE_WRITE_TESTS_OK");
                return 0;
            }
            if (args.Length >= 2 && args[0] == "--person-equipment")
            {
                PersonEquipmentTests.Run(Path.GetFullPath(args[1]), include64: !args.Contains("--skip64"));
                return 0;
            }
            if (args.Length >= 2 && args[0] == "--item-migration")
            {
                ItemMigrationTests.Run(Path.GetFullPath(args[1]));
                Console.WriteLine("ITEM_MIGRATION_TESTS_OK");
                return 0;
            }
            ItemTypeTests.Run();
            if (args.Length > 0 && args[0] == "--item-types")
            {
                if (args.Length > 1) ItemTypeTests.RunProject(Path.GetFullPath(args[1]));
                Console.WriteLine("ITEM_TYPE_TESTS_OK");
                return 0;
            }
            if (args.Length == 2 && args[0] == "--resource-controls")
            {
                IntegratedResourcePanelTests.Run(Path.GetFullPath(args[1]));
                Console.WriteLine("RESOURCE_CONTROL_TESTS_OK");
                return 0;
            }
            if (args.Length == 2 && args[0] == "--portrait-frame-integration")
            {
                PortraitFrameIntegrationTests.Run(Path.GetFullPath(args[1]));
                Console.WriteLine("PORTRAIT_FRAME_INTEGRATION_OK");
                return 0;
            }
            ProfileTests.Run();
            RecordCodecTests.Run();
            OptionCatalogTests.Run();
            ResourceInfrastructureTests.Run();
            ResourceBindingMappingTests.Run(basePath);
            var snapshotPath = args.Length == 2 && args[0] == "--ui-snapshot" ? Path.GetFullPath(args[1]) : null;
            WinFormsSmokeTests.Run(snapshotPath);
            if (Directory.Exists(basePath))
            {
                FixtureSnapshotTests.Run(basePath);
                ItemTypeTests.RunProject(basePath);
                IntegratedResourcePanelTests.Run(basePath);
                PersonQuoteTests.Run(basePath);
                AssignmentEvidenceTests.Run(basePath);
                WinFormsSmokeTests.RunProjectIntegration(basePath);
                ResourcePreviewTests.Run(basePath);
                DomainCodecTests.Run(basePath);
                BusinessTableWriteTests.Run(basePath);
                AccessoryGroupCsvTests.Run(basePath);
                ScannerTests.Run(basePath);
                WorkspaceTests.Run(basePath);
                CsvTests.Run(basePath);
                HistoryTests.Run(basePath);
                UnifiedHistoryTests.Run(basePath);
                ScanMatrixTests.Run(basePath);
                ProfileWriteTests.Run(basePath);
                AdvancedFeatureTests.Run(basePath);
            }
            Console.WriteLine("DATA_MANAGER_CORE_TESTS_OK");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            if (Directory.Exists(testHistoryRoot)) Directory.Delete(testHistoryRoot, true);
        }
    }

    private static void DumpDisassembly(string[] arguments,
        Func<string, uint, int, IReadOnlyList<string>> dump)
    {
        var root = Path.GetFullPath(arguments[1]);
        var exe = Path.Combine(root, "Ekd5.exe");
        var address = Convert.ToUInt32(arguments[2], 16);
        var count = arguments.Length > 3 ? Convert.ToInt32(arguments[3], CultureInfo.InvariantCulture) : 96;
        foreach (var line in dump(exe, address, count)) Console.WriteLine(line);
    }
}
