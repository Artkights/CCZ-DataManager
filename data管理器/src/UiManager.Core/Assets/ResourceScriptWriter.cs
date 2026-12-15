using System.Text;

namespace UiManager.Core.Assets;

/// <summary>
/// 生成 Resource Hacker 风格的 .rc 资源脚本（二进制资源以 RCDATA 引用同名 .bin）。
/// 语义资源（BITMAP/ICON/CURSOR）在注释中给出对应的 RC 写法，方便手工改回。
/// </summary>
public static class ResourceScriptWriter
{
    public static string Build(IReadOnlyList<(EmbeddedAssetSlot Slot, byte[] Data)> slots, string binPrefix,
        out List<(string FileName, byte[] Data)> binaries)
    {
        var builder = new StringBuilder();
        var files = new List<(string, byte[])>();
        var catalogFile = slots.Select(item => item.Slot.FileName).Distinct(StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault() ?? "Ekd5.exe";

        builder.AppendLine($"// 由 界面管理器 导出：{catalogFile}");
        builder.AppendLine("// 每个资源的数据保存在同名 .bin；数字 ID 按 ordinal 写出。");
        builder.AppendLine("// BITMAP/ICON/CURSOR 也可改成语义写法（见每个条目注释）。");
        builder.AppendLine("#include <windows.h>");
        builder.AppendLine();
        builder.AppendLine("LANGUAGE LANG_CHINESE, SUBLANG_CHINESE_SIMPLIFIED");
        builder.AppendLine();

        foreach (var (slot, data) in slots)
        {
            string container = Sanitize(Path.GetFileNameWithoutExtension(slot.FileName));
            string fileName = $"{binPrefix}_{container}_{slot.TypeId}_{slot.NameId}.bin";
            files.Add((fileName, data));
            string hint = slot.Kind switch
            {
                EmbeddedResourceKind.Bitmap => $"BITMAP \"{binPrefix}_{slot.NameId}.bmp\"",
                EmbeddedResourceKind.Icon => $"ICON \"{binPrefix}_{slot.NameId}.ico\"",
                EmbeddedResourceKind.Cursor => $"CURSOR \"{binPrefix}_{slot.NameId}.cur\"",
                EmbeddedResourceKind.IconGroup => $"ICON \"{binPrefix}_{slot.NameId}.ico\"",
                EmbeddedResourceKind.CursorGroup => $"CURSOR \"{binPrefix}_{slot.NameId}.cur\"",
                _ => "RCDATA"
            };
            builder.AppendLine($"// {slot.TypeName} {slot.NameId} · {slot.SizeText} · {slot.BitCount}bpp · 语言 {slot.LangId}");
            builder.AppendLine($"// 语义写法：{slot.NameId} {hint}");
            builder.AppendLine($"{slot.NameId} RCDATA \"{fileName}\"");
            builder.AppendLine();
        }

        binaries = files;
        return builder.ToString();
    }

    private static string Sanitize(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }
}