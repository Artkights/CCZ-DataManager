using System.Buffers.Binary;
using System.Text;

namespace UiManager.Core.Dialogs;

internal sealed class TemplateCursor
{
    private readonly byte[] _bytes;
    private readonly int _start;
    private readonly int _limit;
    private int _position;

    public TemplateCursor(byte[] bytes, int offset, int size)
    {
        _bytes = bytes;
        _start = offset;
        _limit = Math.Min(bytes.Length, offset + size);
        _position = offset;
    }

    public int Relative => _position - _start;

    public int Length => _limit - _start;

    public void Align4()
    {
        int misalign = Relative % 4;
        if (misalign != 0) Advance(4 - misalign);
    }

    public void Advance(int count)
    {
        _position += count;
        if (_position > _limit) throw new DialogParseException("模板读取越界。");
    }

    public ushort U16()
    {
        Ensure(2);
        ushort value = BinaryPrimitives.ReadUInt16LittleEndian(_bytes.AsSpan(_position));
        _position += 2;
        return value;
    }

    public short I16() => unchecked((short)U16());

    public uint U32()
    {
        Ensure(4);
        uint value = BinaryPrimitives.ReadUInt32LittleEndian(_bytes.AsSpan(_position));
        _position += 4;
        return value;
    }

    public byte U8()
    {
        Ensure(1);
        return _bytes[_position++];
    }

    public byte[] ReadBytes(int count)
    {
        Ensure(count);
        var value = _bytes.AsSpan(_position, count).ToArray();
        _position += count;
        return value;
    }

    public byte[] Remaining()
    {
        int count = _limit - _position;
        if (count <= 0) return Array.Empty<byte>();
        return ReadBytes(count);
    }

    public DialogString ReadString()
    {
        Ensure(2);
        ushort first = BinaryPrimitives.ReadUInt16LittleEndian(_bytes.AsSpan(_position));
        if (first == 0)
        {
            _position += 2;
            return new DialogString(new byte[] { 0, 0 });
        }
        if (first == 0xFFFF)
        {
            Ensure(4);
            var ordinal = _bytes.AsSpan(_position, 4).ToArray();
            _position += 4;
            return new DialogString(ordinal);
        }

        int start = _position;
        while (true)
        {
            Ensure(2);
            ushort ch = BinaryPrimitives.ReadUInt16LittleEndian(_bytes.AsSpan(_position));
            _position += 2;
            if (ch == 0) break;
        }
        int length = _position - start;
        return new DialogString(_bytes.AsSpan(start, length).ToArray());
    }

    private void Ensure(int count)
    {
        if (_position + count > _limit) throw new DialogParseException("模板读取越界（数据不足）。");
    }
}

public static class DialogTemplateParser
{
    public static DialogCalibration Calibrate(string key, uint rva, byte[] data, DialogLayoutVariant variant)
    {
        try
        {
            var parsed = Parse(data, variant);
            var round = DialogTemplateWriter.Write(parsed, variant);
            if (round.Length == data.Length && round.AsSpan().SequenceEqual(data))
                return new DialogCalibration(key, rva, (uint)data.Length, variant, true, parsed.Items.Count, "逐字节闭合");
            return new DialogCalibration(key, rva, (uint)data.Length, variant, false, parsed.Items.Count,
                $"闭合失败：重写 {round.Length} B / 原 {data.Length} B");
        }
        catch (Exception ex)
        {
            return new DialogCalibration(key, rva, (uint)data.Length, variant, false, 0, ex.Message);
        }
    }

    public static DialogTemplate Parse(byte[] data, DialogLayoutVariant variant)
    {
        var c = new TemplateCursor(data, 0, data.Length);
        var template = new DialogTemplate { IsExtended = variant.IsExtended };

        if (variant.IsExtended)
        {
            ushort version = c.U16();
            ushort signature = c.U16();
            if (version != 1 || signature != 0xFFFF) throw new DialogParseException("不是 DIALOGEX。");
            template.HelpId = c.U32();
            template.ExStyle = c.U32();
            template.Style = c.U32();
        }
        else
        {
            template.Style = c.U32();
            template.ExStyle = c.U32();
        }

        int count = c.U16();
        template.X = c.I16();
        template.Y = c.I16();
        template.Cx = c.I16();
        template.Cy = c.I16();

        template.Menu = c.ReadString();
        template.WindowClass = c.ReadString();
        template.Title = c.ReadString();

        bool hasFont = variant.FontMode switch
        {
            DialogFontMode.Always => true,
            DialogFontMode.IfStyleFlag => (template.Style & 0x40) != 0,
            DialogFontMode.Compact => (template.Style & 0x40) != 0,
            _ => false
        };

        if (hasFont)
        {
            template.HasFontBlock = true;
            template.PointSize = c.I16();
            if (variant.FontMode == DialogFontMode.Compact)
            {
                template.Weight = 400;
                template.Italic = 0;
                template.Charset = 0;
                template.TypeFace = c.ReadString();
            }
            else
            {
                template.Weight = c.I16();
                template.Italic = c.U8();
                template.Charset = c.U8();
                template.TypeFace = c.ReadString();
            }
        }

        if (variant.HeaderPad > 0) c.Advance(variant.HeaderPad);
        c.Align4();

        for (int i = 0; i < count; i++)
        {
            var item = new DialogItem();
            if (variant.IsExtended)
            {
                item.HelpId = c.U32();
                item.ExStyle = c.U32();
                item.Style = c.U32();
            }
            else
            {
                item.Style = c.U32();
                item.ExStyle = c.U32();
            }

            item.X = c.I16();
            item.Y = c.I16();
            item.Cx = c.I16();
            item.Cy = c.I16();
            item.Id = variant.IsExtended ? c.U32() : c.U16();

            item.ClassName = c.ReadString();
            item.Title = c.ReadString();

            int extra = c.U16();
            item.CreationData = c.ReadBytes(extra);

            int misalign = c.Relative % 4;
            if (misalign != 0)
            {
                int pad = 4 - misalign;
                if (c.Relative + pad <= c.Length)
                {
                    c.Align4();
                }
                else
                {
                    // 末项被模板长度截断，没有对齐填充
                    template.TailAlignmentSkipped = true;
                }
            }

            if (variant.ItemPad > 0) c.Advance(variant.ItemPad);

            template.Items.Add(item);
        }

        template.Trailer = c.Remaining();
        return template;
    }
}
