using System.Text;

namespace UiManager.Core.Dialogs;

/// <summary>
/// 对话框标题（模板 title 字段，UTF-16LE）的等长读写。
///
/// 为什么必须等长：RT_DIALOG 在 EXE 内是固定长度的资源，标题槽变长会让
/// DialogTemplateWriter 的输出长度变化，后续控件偏移/资源大小全部失效。
/// 因此只允许 ≤ 原槽（UTF-16 字节 + 终止 0），不足部分补 0。
/// </summary>
public static class DialogTitlePatch
{
    public static bool CanEdit(DialogTemplate template) =>
        !template.Title.IsEmpty && !template.Title.IsOrdinal;

    public static int CapacityBytes(DialogTemplate template) =>
        Math.Max(0, template.Title.Raw.Length - 2);

    public static string Read(DialogTemplate template) => template.Title.Text;

    /// <summary>按原模板重写为新标题，返回等长资源字节（长度与原资源 Size 一致）。</summary>
    public static byte[] BuildResource(DialogTemplate template, DialogLayoutVariant variant,
        string newText, int resourceSize)
    {
        if (!CanEdit(template))
            throw new InvalidOperationException("该对话框标题槽为空或为序数，不能等长写入。");

        int capacity = CapacityBytes(template);
        var encoded = Encoding.Unicode.GetBytes(newText);
        if (encoded.Length > capacity)
            throw new InvalidOperationException(
                $"标题过长：需要 {encoded.Length} B，可用 {capacity} B（UTF-16，等长槽）。");

        var slot = new byte[template.Title.Raw.Length];
        encoded.CopyTo(slot, 0);
        // 其余字节保持 0：既作为终止符，也作为槽内填充。

        var original = template.Title;
        template.Title = new DialogString(slot);
        try
        {
            var bytes = DialogTemplateWriter.Write(template, variant);
            if (bytes.Length != resourceSize)
                throw new InvalidOperationException(
                    $"标题改写后模板长度 {bytes.Length} B 与原资源 {resourceSize} B 不一致（等长校验失败）。");
            return bytes;
        }
        finally
        {
            template.Title = original;
        }
    }
}