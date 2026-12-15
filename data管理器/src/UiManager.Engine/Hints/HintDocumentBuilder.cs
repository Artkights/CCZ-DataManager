using UiManager.Core.Binary;
using UiManager.Core.Hints;
using UiManager.Engine.Disassembly;
using UiManager.Engine.Probes;

namespace UiManager.Engine.Hints;

public static class HintDocumentBuilder
{
    public static UiHintDocument Build(PeImage image, string profile, string exeSha256)
    {
        var index = InstructionIndex.Build(image);
        var document = new UiHintDocument
        {
            Profile = profile,
            ExeSha256 = exeSha256,
            GeneratedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz"),
            ScannerVersion = "ui-engine-scan/1"
        };

        var rects = TitleScreenProbe.FindHints(index);
        int indexOfCenter = 0;
        foreach (var center in TitleScreenProbe.KnownCenters)
        {
            indexOfCenter++;
            var best = rects
                .Where(r => center.X >= r.X && center.X <= r.X + r.Cx && center.Y >= r.Y && center.Y <= r.Y + r.Cy)
                .OrderBy(r => (long)r.Cx * r.Cy)
                .ThenByDescending(r => r.Score)
                .FirstOrDefault();

            if (best == null) continue;
            bool plausible = best.Cx is >= 60 and <= 260 && best.Cy is >= 20 and <= 60;
            document.Hints.Add(new UiHint
            {
                Id = $"title.menu.item{indexOfCenter}.hit",
                Scene = "S01",
                Kind = HintKind.Hit,
                Rect = new HintRect { Space = "scene", X = best.X, Y = best.Y, Cx = best.Cx, Cy = best.Cy },
                Label = $"{center.Label}（热区，文字烘焙在图内）",
                Confidence = plausible ? HintConfidence.Derived : HintConfidence.Guess,
                Evidence = new HintEvidence
                {
                    Addresses = new List<string> { $"0x{best.Address:X}" },
                    Bytes = ToHex(index.BytesAt(best.Address, 12)),
                    Notes = best.Note + "；由已知点击中心反推，需截图复核"
                },
                Bindings = new HintBinding { File = "Logo.e5", Index = 1 }
            });
        }

        if (document.Hints.Count(h => h.Scene == "S01") < 4)
        {
            document.Unresolved.Add(new UiHintUnresolved
            {
                Id = "title.menu.remaining.hit",
                Scene = "S01",
                Kind = HintKind.Hit,
                Reason = $"仅重建出 {document.Hints.Count(h => h.Scene == "S01")}/4 个热区，其余未能闭合成矩形。",
                Attempts = TitleScreenProbe.KnownCenters.SelectMany(c =>
                        index.UsesOf(c.X).Concat(index.UsesOf(c.Y)))
                    .Distinct().Take(12).Select(a => $"0x{a:X}").ToList(),
                Suggestion = "用 --scene-capture 抓实机截图，在 HintCalibrationForm 里手工标定剩余热区"
            });
        }

        var hud = BattleHudProbe.FindOffsets(index)
            .GroupBy(h => h.Value)
            .Select(g => g.First())
            .ToDictionary(h => h.Value);

        if (hud.TryGetValue(42, out var barOffset))
            document.Hints.Add(new UiHint
            {
                Id = "battle.hud.bar.visual",
                Scene = "S14",
                Kind = HintKind.Visual,
                Rect = new HintRect { Space = "anchor-px", Anchor = "unit", X = 0, Y = 42, Cx = 48, Cy = 5 },
                Label = "血条底框（48×10 的下 5 行）",
                Confidence = HintConfidence.Guess,
                Evidence = new HintEvidence
                {
                    Addresses = new List<string> { $"0x{barOffset.Address:X}" },
                    Notes = "常量 42 命中；宽度 48 见 U_select#16，需调用链复核"
                },
                Bindings = new HintBinding { File = "U_select.e5", Index = 16 }
            });

        if (document.Hints.Count(h => h.Scene == "S14") == 0)
            document.Unresolved.Add(new UiHintUnresolved
            {
                Id = "battle.hud.layout",
                Scene = "S14",
                Kind = HintKind.Visual,
                Reason = "未在反汇编中定位血条/BUFF 的偏移常量组合。",
                Attempts = new List<string> { "0x43E782" },
                Suggestion = "按知识库调用链 0x43EC60←0x43EC03←0x43EAE4 手工回溯"
            });

        return document;
    }

    private static string ToHex(byte[] bytes) =>
        string.Join(" ", bytes.Select(b => b.ToString("X2")));
}
