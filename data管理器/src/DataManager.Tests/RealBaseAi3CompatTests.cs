using DataManager.Core.Domain;
using DataManager.Core.Editing;
using DataManager.Core.Models;
using DataManager.Core.Scanner;

namespace DataManager.Tests;

/// <summary>
/// Regression matrix for the user-supplied 三国：霸王重生 base (6.6 山贼/复刻 family).
/// The base has a 1153024-byte Ekd5.exe and an 857117-byte Imsg.e5; its item
/// name pool uses the 山贼 sentinel slots and its swift-attack row carries an
/// empty FF job slot with the value byte left at 5.
/// </summary>
internal static class RealBaseAi3CompatTests
{
    public static void Run(string sourceRoot)
    {
        var copy = TestSupport.CreateCoreCopy(sourceRoot, restoreKnown65Snapshot: false);
        try
        {
            var effect = Path.Combine(sourceRoot, "Effect.e5");
            if (File.Exists(effect)) File.Copy(effect, Path.Combine(copy, "Effect.e5"));
            var workspace = new ProjectWorkspace();
            workspace.Open(copy);
            var report = new EngineEffectScanService().Scan(workspace);

            TestSupport.Assert(report.EngineVersion == "6.6", "基底应识别为 6.6：" + report.EngineVersion);
            TestSupport.Assert(report.NameCount == 255, "名称行数应为 255：" + report.NameCount);
            TestSupport.Assert(report.Effects.Count == 255, "特效行数应为 255：" + report.Effects.Count);
            TestSupport.Assert(report.Effects.All(row => row.HasNameSlot), "存在不可读名称槽。");
            TestSupport.Assert(report.Effects.All(row => row.HasDescriptionSlot), "存在不可读说明槽。");
            TestSupport.Assert(report.Effects.Count(row => !string.IsNullOrEmpty(row.Description)) >= 200,
                "可读说明数量异常：" + report.Effects.Count(row => !string.IsNullOrEmpty(row.Description)));
            TestSupport.Assert(report.Effects.Count(row => row.HasItemNameSlot) >= 220,
                "宝物特效名称槽数量异常：" + report.Effects.Count(row => row.HasItemNameSlot));

            var slots = new EngineEffectSlotService();
            var preview = slots.PreviewDescription(workspace, 0, "兼容性回归说明");
            TestSupport.Assert(preview.ValidationError == null, "说明预览失败：" + preview.ValidationError);

            var writer = new EngineEffectWriteService();
            var write = writer.BuildPreview(workspace, report,
                new EngineEffectWriteRequest { EffectId = 0, NewDescription = "兼容性回归说明" }, allowWorkspaceDirty: true);
            TestSupport.Assert(write.CanWrite, "说明写入预览不可写：" + string.Join("；", write.Errors));
            var result = writer.Commit(workspace, write);
            TestSupport.Assert(result.Success, "说明写入失败：" + result.Message);
            var after = new EngineEffectScanService().Scan(workspace);
            TestSupport.Assert(after.Effects.First(row => row.EffectId == 0).Description == "兼容性回归说明",
                "说明写入后复读不一致。");

            var itemName = new EffectNamePoolService().PreviewItemName(workspace, 26, "测试宝物名");
            TestSupport.Assert(itemName.NewName == "测试宝物名", "宝物特效名称预览失败。");
            var itemSuffix = ItemEffectSuffixService.Preview(workspace, 26, 1, "6.6");
            TestSupport.Assert(itemSuffix.ValidationError == null && itemSuffix.AfterBytes.Length == 1,
                "宝物后缀预览失败：" + itemSuffix.ValidationError);

            var constants = new EngineConstantService().Read(Path.Combine(copy, "Ekd5.exe"), "6.6");
            var swift = constants.First(value => value.Definition.Id == "swift-attack-bonus");
            TestSupport.Assert(swift.SignatureMatches && swift.Nature == "特效值槽" && swift.NumericValue == 5,
                $"疾风攻击每点增伤识别异常：match={swift.SignatureMatches} nature={swift.Nature} value={swift.NumericValue}");
            var offset = constants.First(value => value.Definition.Id == "swift-attack-offset");
            TestSupport.Assert(!offset.SignatureMatches, "无补正基底不应把 NOP 当成可写补正值。");

            Console.WriteLine("REAL_BASE_AI3_COMPAT_OK");
        }
        finally
        {
            try { Directory.Delete(copy, true); } catch (IOException) { }
        }
    }
}
