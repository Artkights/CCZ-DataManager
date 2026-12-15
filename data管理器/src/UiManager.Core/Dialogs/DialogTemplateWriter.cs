using System.Buffers.Binary;
using System.Text;

namespace UiManager.Core.Dialogs;

public static class DialogTemplateWriter
{
    public static byte[] Write(DialogTemplate template, DialogLayoutVariant variant)
    {
        var buffer = new List<byte>(4096);

        if (variant.IsExtended)
        {
            PutU16(buffer, 1);
            PutU16(buffer, 0xFFFF);
            PutU32(buffer, template.HelpId);
            PutU32(buffer, template.ExStyle);
            PutU32(buffer, template.Style);
        }
        else
        {
            PutU32(buffer, template.Style);
            PutU32(buffer, template.ExStyle);
        }

        PutU16(buffer, checked((ushort)template.Items.Count));
        PutU16(buffer, unchecked((ushort)template.X));
        PutU16(buffer, unchecked((ushort)template.Y));
        PutU16(buffer, unchecked((ushort)template.Cx));
        PutU16(buffer, unchecked((ushort)template.Cy));

        PutString(buffer, template.Menu);
        PutString(buffer, template.WindowClass);
        PutString(buffer, template.Title);

        if (template.HasFontBlock)
        {
            PutU16(buffer, unchecked((ushort)template.PointSize));
            if (variant.FontMode != DialogFontMode.Compact)
            {
                PutU16(buffer, unchecked((ushort)template.Weight));
                buffer.Add(template.Italic);
                buffer.Add(template.Charset);
            }
            PutString(buffer, template.TypeFace);
        }

        if (variant.HeaderPad > 0) Pad(buffer, variant.HeaderPad);
        Align4(buffer);

        foreach (var item in template.Items)
        {
            if (variant.IsExtended)
            {
                PutU32(buffer, item.HelpId);
                PutU32(buffer, item.ExStyle);
                PutU32(buffer, item.Style);
            }
            else
            {
                PutU32(buffer, item.Style);
                PutU32(buffer, item.ExStyle);
            }

            PutU16(buffer, unchecked((ushort)item.X));
            PutU16(buffer, unchecked((ushort)item.Y));
            PutU16(buffer, unchecked((ushort)item.Cx));
            PutU16(buffer, unchecked((ushort)item.Cy));

            if (variant.IdSize == 4) PutU32(buffer, item.Id);
            else PutU16(buffer, checked((ushort)item.Id));

            PutString(buffer, item.ClassName);
            PutString(buffer, item.Title);

            PutU16(buffer, checked((ushort)item.CreationData.Length));
            buffer.AddRange(item.CreationData);

            bool isLast = ReferenceEquals(item, template.Items[^1]);
            if (!(isLast && template.TailAlignmentSkipped)) Align4(buffer);
            if (variant.ItemPad > 0) Pad(buffer, variant.ItemPad);
        }

        if (template.Trailer.Length > 0) buffer.AddRange(template.Trailer);
        return buffer.ToArray();
    }

    private static void PutU16(List<byte> buffer, ushort value)
    {
        Span<byte> tmp = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(tmp, value);
        buffer.Add(tmp[0]);
        buffer.Add(tmp[1]);
    }

    private static void PutU32(List<byte> buffer, uint value)
    {
        Span<byte> tmp = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(tmp, value);
        buffer.Add(tmp[0]);
        buffer.Add(tmp[1]);
        buffer.Add(tmp[2]);
        buffer.Add(tmp[3]);
    }

    private static void PutString(List<byte> buffer, DialogString value)
    {
        if (value.Raw.Length == 0) buffer.AddRange(new byte[] { 0, 0 });
        else buffer.AddRange(value.Raw);
    }

    private static void Pad(List<byte> buffer, int count)
    {
        for (int i = 0; i < count; i++) buffer.Add(0);
    }

    private static void Align4(List<byte> buffer)
    {
        while (buffer.Count % 4 != 0) buffer.Add(0);
    }

    /// <summary>把文本按 UTF-16LE 写入（供 L1 等长编辑使用）。</summary>
    public static byte[] EncodeText(string text, int capacityBytes, bool requireTerminator = true)
    {
        var bytes = Encoding.Unicode.GetBytes(text);
        if (bytes.Length + (requireTerminator ? 2 : 0) > capacityBytes)
            throw new InvalidOperationException($"文本过长：需要 {bytes.Length + 2} B，可用 {capacityBytes} B。");
        var result = new byte[capacityBytes];
        bytes.CopyTo(result, 0);
        return result;
    }
}
