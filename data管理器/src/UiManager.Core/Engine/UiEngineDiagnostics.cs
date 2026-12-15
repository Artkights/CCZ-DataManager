using System.Text;
using UiManager.Core.Assets;
using UiManager.Core.Dialogs;

namespace UiManager.Core.Engine;

public sealed record DiagnosticItem(string Category, string Name, string Value, string Status, string Note);

/// <summary>引擎级只读诊断：字体、字库、分辨率。所有条目均标注是否可写。</summary>
public static class UiEngineDiagnostics
{
    public static IReadOnlyList<DiagnosticItem> Collect(UiProject project, DialogCatalog dialogs)
    {
        var items = new List<DiagnosticItem>();

        var fonts = dialogs.Dialogs
            .Where(d => d.Template?.HasFontBlock == true)
            .Select(d => d.Template!)
            .GroupBy(t => (Face: t.TypeFace.Text, Pt: t.PointSize))
            .OrderByDescending(g => g.Count())
            .ToArray();

        foreach (var group in fonts)
        {
            string face = string.IsNullOrWhiteSpace(group.Key.Face) ? "（空字体名）" : group.Key.Face;
            items.Add(new DiagnosticItem(
                "字体", "对话框字体",
                $"{face} {group.Key.Pt}pt ×{group.Count()}",
                "只读",
                "字号/行距已实机证伪不可调（pointsize 只影响 DLU 换算）"));
        }

        var exe = File.ReadAllBytes(project.ExePath);
        foreach (var name in new[] { "楷体", "黑体", "仿宋", "微软雅黑" })
        {
            var hits = Text.GbkTextTable.Find(exe, name);
            items.Add(new DiagnosticItem(
                "字体", $"字体名表：{name}",
                hits.Count == 0 ? "未找到" : $"{hits.Count} 处 {string.Join(", ", hits.Take(3).Select(h => h.OffsetText))}",
                hits.Count == 0 ? "N/A" : "只读",
                "5 项字体名表是 6.6 专有；6.4/6.5 对话框字体硬编码"));
        }

        var fontE5 = project.Resolve("Font.e5");
        if (fontE5 != null)
        {
            var bytes = File.ReadAllBytes(fontE5);
            var header = string.Join(" ", bytes.Take(16).Select(b => b.ToString("X2")));
            bool isLs12 = bytes.Length >= 4 && bytes[0] == (byte)'L' && bytes[1] == (byte)'s';
            items.Add(new DiagnosticItem(
                "字库", "Font.e5",
                $"{bytes.Length} B · 头部 {header}",
                isLs12 ? "可解析" : "只诊断",
                isLs12 ? "Ls12 索引封包" : "非 Ls12，疑似位图字模；格式未解析，禁止写入"));
        }

        var ini = project.Resolve("AutoDLL.ini", @"AutoDll.ini");
        if (ini != null)
        {
            var text = ReadText(ini);
            var resizeLine = text.Split('\n')
                .FirstOrDefault(line => line.TrimStart().StartsWith("Resize", StringComparison.OrdinalIgnoreCase));
            items.Add(new DiagnosticItem(
                "分辨率", "AutoDLL.ini · Resize",
                resizeLine?.Trim() ?? "未找到 Resize 键",
                "只诊断",
                "窗口尺寸相关的只有该 ini 键；扩展分辨率无已验证方案"));
        }
        else
        {
            items.Add(new DiagnosticItem("分辨率", "AutoDLL.ini", "缺失", "N/A", "此基底无该配置文件"));
        }

        items.Add(new DiagnosticItem(
            "分辨率", "战场视口上下文",
            "运行时推断 640×480",
            "只诊断",
            "视口宽高在运行时内存（0x4B4250 +0x20/+0x22），静态文件无可靠初值"));

        return items;
    }

    private static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        try { return Text.GbkTextTable.Decode(bytes); }
        catch { return Encoding.Latin1.GetString(bytes); }
    }

    /// <summary>按 exe 长度 / 资源特征粗判引擎版本。</summary>
    public static string DetectVersion(UiProject project, DialogCatalog dialogs)
    {
        if (project.Resolve(@"E5\Item.e5") != null || project.Resolve("Tou.dll") != null)
            return "6.6";
        if (dialogs.Dialogs.Count >= 41) return "6.6";

        var length = new FileInfo(project.ExePath).Length;
        return length switch
        {
            1162240 => "6.4",
            1213440 => "6.5",
            _ => dialogs.Dialogs.Count == 40 ? "6.5（或 6.4）" : "未知"
        };
    }
}
