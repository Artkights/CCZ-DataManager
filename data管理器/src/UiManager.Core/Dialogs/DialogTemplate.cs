using System.Buffers.Binary;
using System.Text;

namespace UiManager.Core.Dialogs;

/// <summary>对话框模板中的变长字符串：可为空、序号（0xFFFF, n）或文本。</summary>
public sealed class DialogString
{
    public static readonly DialogString Empty = new(new byte[] { 0, 0 });

    public DialogString(byte[] raw) => Raw = raw;

    /// <summary>含终止符的原始字节（UTF-16LE / 序号 / 空串）。</summary>
    public byte[] Raw { get; private set; }

    public bool IsEmpty => Raw.Length == 2 && Raw[0] == 0 && Raw[1] == 0;

    public bool IsOrdinal => Raw.Length == 4 && Raw[0] == 0xFF && Raw[1] == 0xFF;

    public ushort Ordinal => IsOrdinal
        ? BinaryPrimitives.ReadUInt16LittleEndian(Raw.AsSpan(2))
        : (ushort)0;

    public string Text
    {
        get
        {
            if (IsEmpty) return string.Empty;
            if (IsOrdinal) return $"#{Ordinal}";
            int length = Math.Max(0, Raw.Length - 2);
            if (length % 2 != 0) length--;
            if (length <= 0) return string.Empty;
            // 优先按 UTF-16 解码；若含大量控制字符则回退 GBK（旧模板）。不能直接
            // Encoding.GetEncoding(936)：.NET 8 未内置 936，目标机也不保证有 CodePages 包。
            var text = Encoding.Unicode.GetString(Raw, 0, length);
            int controls = text.Count(ch => ch < 0x20 && ch != '\t');
            if (controls > 0 && controls * 4 >= text.Length)
                return UiManager.Core.Text.GbkCodec.Decode(Raw, 0, Math.Max(0, Raw.Length - 1));
            return text;
        }
    }

    public string Display => IsEmpty ? "（空）" : IsOrdinal ? $"序#{Ordinal}" : Text;

    public static DialogString FromText(string text) =>
        new(Encoding.Unicode.GetBytes(text + "\0"));

    public override string ToString() => Display;
}

public sealed class DialogItem
{
    public uint HelpId { get; set; }
    public uint ExStyle { get; set; }
    public uint Style { get; set; }
    public short X { get; set; }
    public short Y { get; set; }
    public short Cx { get; set; }
    public short Cy { get; set; }
    public uint Id { get; set; }
    public DialogString ClassName { get; set; } = DialogString.Empty;
    public DialogString Title { get; set; } = DialogString.Empty;
    public byte[] CreationData { get; set; } = Array.Empty<byte>();

    public string TitleText => Title.IsOrdinal ? string.Empty : Title.Text;
    public string ClassText => ClassName.IsEmpty ? "（默认）" : ClassName.Display;

    public override string ToString() => $"{Id}: {TitleText}";
}

public sealed class DialogTemplate
{
    public bool IsExtended { get; set; }
    public uint HelpId { get; set; }
    public uint ExStyle { get; set; }
    public uint Style { get; set; }
    public short X { get; set; }
    public short Y { get; set; }
    public short Cx { get; set; }
    public short Cy { get; set; }
    public DialogString Menu { get; set; } = DialogString.Empty;
    public DialogString WindowClass { get; set; } = DialogString.Empty;
    public DialogString Title { get; set; } = DialogString.Empty;

    public bool HasFontBlock { get; set; }
    public short PointSize { get; set; }
    public short Weight { get; set; }
    public byte Italic { get; set; }
    public byte Charset { get; set; }
    public DialogString TypeFace { get; set; } = DialogString.Empty;

    public List<DialogItem> Items { get; set; } = new();

    /// <summary>模板末尾的余量字节（若存在），round-trip 时原样写回。</summary>
    public byte[] Trailer { get; set; } = Array.Empty<byte>();

    /// <summary>末项的 4 字节对齐被截断（个别旧模板在项尾直接结束，不加对齐填充）。</summary>
    public bool TailAlignmentSkipped { get; set; }

    public string TitleText => Title.IsOrdinal ? $"序#{Title.Ordinal}" : Title.Text;

    public string FontSummary => HasFontBlock
        ? $"{TypeFace.Text} {PointSize}pt w{Weight} cs{Charset}"
        : "（无字体块）";

    public bool HasStyleFlag(uint flag) => (Style & flag) != 0;
}
