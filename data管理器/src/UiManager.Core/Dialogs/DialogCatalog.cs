using UiManager.Core.Binary;

namespace UiManager.Core.Dialogs;

public sealed class DialogResource
{
    public required string Key { get; init; }
    public int? Id { get; init; }
    public string? Name { get; init; }
    public required uint DataRva { get; init; }
    public required uint Size { get; init; }
    public required int FileOffset { get; init; }
    public DialogLayoutVariant? Variant { get; init; }
    public bool Verified { get; init; }
    public DialogTemplate? Template { get; init; }
    public string Detail { get; init; } = string.Empty;

    public string DisplayName { get; init; } = string.Empty;

    public string ListLabel => $"{Key}：{DisplayName}";

    public string Geometry => Template == null
        ? "?"
        : $"{Template.Cx}×{Template.Cy} / {Template.Items.Count} 控件";

    public string StatusText => Verified ? $"✓ 已校准 {Variant}" : $"⚠ 未校准：{Detail}";
}

/// <summary>Ekd5.exe 的 RT_DIALOG 集合：解析 + 逐资源校准。</summary>
public sealed class DialogCatalog
{
    private static readonly Dictionary<int, string> KnownNames = new()
    {
        [166] = "武将情报",
        [167] = "物品信息",
        [179] = "装备页",
        [186] = "部队情报一览",
        [193] = "标题提示框",
        [236] = "选择武将",
        [279] = "行动菜单",
        [327] = "买进",
        [328] = "装备",
        [329] = "卖出",
        [330] = "练武场",
        [332] = "功勋分配",
        [337] = "读取进度",
        [338] = "出战位置",
        [340] = "确认框",
        [341] = "历史情报",
        [343] = "说明介绍",
        [344] = "商店总览",
        [348] = "辅助面板"
    };

    private DialogCatalog(IReadOnlyList<DialogResource> dialogs, PeImage image, int dataEnd, int slack)
    {
        Dialogs = dialogs;
        Image = image;
        ResourceDataEnd = dataEnd;
        TailSlack = slack;
    }

    public IReadOnlyList<DialogResource> Dialogs { get; }
    public PeImage Image { get; }
    public int ResourceDataEnd { get; }
    public int TailSlack { get; }

    public int VerifiedCount => Dialogs.Count(d => d.Verified);

    public string CoverageText => $"{VerifiedCount}/{Dialogs.Count} 已校准";

    public static DialogCatalog Load(string exePath)
    {
        var image = PeImage.Load(exePath);
        return Load(image);
    }

    public static DialogCatalog Load(PeImage image)
    {
        var entries = PeResourceDirectory.Read(image)
            .Where(e => e.TypeId == PeResourceDirectory.TypeDialog && e.TypeName == null)
            .ToArray();

        var result = new List<DialogResource>(entries.Length);
        foreach (var entry in entries)
        {
            string key = entry.NameText ?? (entry.NameId?.ToString() ?? "?");
            var data = PeResourceDirectory.ReadData(image, entry);
            if (data.Length == 0) continue;

            DialogCalibration? best = null;
            DialogTemplate? template = null;
            DialogLayoutVariant? variant = null;
            var verified = new List<(DialogCalibration Cal, DialogLayoutVariant Variant,
                DialogTemplate Template, double Score)>();

            foreach (var candidate in DialogLayoutVariant.Candidates())
            {
                var calibration = DialogTemplateParser.Calibrate(key, entry.DataRva, data, candidate);
                if (calibration.Verified)
                {
                    var parsed = DialogTemplateParser.Parse(data, candidate);
                    verified.Add((calibration, candidate, parsed, DialogTemplateScorer.Score(parsed)));
                    continue;
                }
                best ??= calibration;
            }

            if (verified.Count > 0)
            {
                // 闭合候选可能不止一个（字体块 Compact/Always 长度常相同、项尾 pad 也可能巧合），
                // 必须按语义评分选，而不是「第一个闭合」。评分相同才按 variant Key 稳定排序。
                var winner = verified.OrderByDescending(v => v.Score)
                    .ThenBy(v => v.Variant.Key, StringComparer.Ordinal)
                    .First();
                best = winner.Cal;
                variant = winner.Variant;
                template = winner.Template;
            }

            image.TryRvaToOffset(entry.DataRva, out int offset);
            result.Add(new DialogResource
            {
                Key = key,
                Id = entry.NameId,
                Name = entry.NameText,
                DataRva = entry.DataRva,
                Size = entry.Size,
                FileOffset = offset,
                Variant = variant,
                Verified = variant != null,
                Template = template,
                Detail = variant == null ? best?.Detail ?? "无法解析" : "逐字节闭合",
                DisplayName = entry.NameText != null
                    ? (entry.NameText == "KANKYOU" ? "环境设定" : entry.NameText)
                    : (entry.NameId is int id && KnownNames.TryGetValue(id, out var name) ? name : $"对话框 {entry.NameId}")
            });
        }

        var all = PeResourceDirectory.Read(image);
        int dataEnd = PeResourceDirectory.ComputeDataEnd(image, all);
        var rsrc = image.SectionOfRva(image.GetDirectory(PeImage.DirectoryResource).VirtualAddress);
        int slack = rsrc == null ? 0 : (int)(rsrc.RawPointer + rsrc.RawSize) - dataEnd;

        return new DialogCatalog(result.OrderBy(r => r.Id ?? -1).ToArray(), image, dataEnd, slack);
    }

    public DialogResource? Find(string key) =>
        Dialogs.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));
}
