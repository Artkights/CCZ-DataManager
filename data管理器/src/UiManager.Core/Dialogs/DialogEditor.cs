using System.Text;

namespace UiManager.Core.Dialogs;

/// <summary>L1 编辑：等长文本 / 控件矩形。序列化后必须与原模板同长。</summary>
public static class DialogEditor
{
    /// <summary>生成与原模板等长的定长文本（UTF-16LE + 零填充）。</summary>
    public static DialogString FixedText(string text, int capacityBytes)
    {
        if (capacityBytes < 2) throw new ArgumentOutOfRangeException(nameof(capacityBytes));
        var encoded = Encoding.Unicode.GetBytes(text);
        if (encoded.Length + 2 > capacityBytes)
            throw new InvalidOperationException(
                $"文本过长：\"{text}\" 需要 {encoded.Length + 2} B，槽位只有 {capacityBytes} B。");
        var buffer = new byte[capacityBytes];
        encoded.CopyTo(buffer, 0);
        return new DialogString(buffer);
    }

    /// <summary>把编辑后的模型序列化，并断言长度未变（否则拒绝写入）。</summary>
    public static byte[] SerializeSameLength(byte[] original, DialogTemplate template, DialogLayoutVariant variant)
    {
        var bytes = DialogTemplateWriter.Write(template, variant);
        if (bytes.Length != original.Length)
            throw new InvalidOperationException(
                $"模板长度变化 {original.Length} → {bytes.Length} B，L1 只允许等长修改。");
        return bytes;
    }

    public static byte[] SetItemText(byte[] original, DialogTemplate template, DialogLayoutVariant variant,
        DialogItem item, string text)
    {
        item.Title = FixedText(text, item.Title.Raw.Length);
        return SerializeSameLength(original, template, variant);
    }

    public static byte[] SetItemRect(byte[] original, DialogTemplate template, DialogLayoutVariant variant,
        DialogItem item, short x, short y, short cx, short cy)
    {
        item.X = x;
        item.Y = y;
        item.Cx = cx;
        item.Cy = cy;
        return SerializeSameLength(original, template, variant);
    }
}
