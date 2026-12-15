namespace UiManager.Core.Dialogs;

public enum DialogFontMode
{
    /// <summary>DIALOGEX 规范：字体块恒存在。</summary>
    Always,
    /// <summary>经典模板：仅 DS_SETFONT(0x40) 置位时存在。</summary>
    IfStyleFlag,
    /// <summary>不存在字体块。</summary>
    None,
    /// <summary>紧凑字体块：仅 pointsize + typeface（省略 weight/italic/charset），旧模板常见。</summary>
    Compact
}

/// <summary>同一 exe 内不同模板的结构方言（EX/经典、id 宽度、项尾填充）。</summary>
public sealed record DialogLayoutVariant(
    bool IsExtended,
    int IdSize,
    int ItemPad,
    DialogFontMode FontMode,
    int HeaderPad)
{
    public string Key => $"{(IsExtended ? "ex" : "cl")}-id{IdSize}-pad{ItemPad}-font{FontMode}-h{HeaderPad}";

    public override string ToString() => Key;

    public static IReadOnlyList<DialogLayoutVariant> Candidates()
    {
        var list = new List<DialogLayoutVariant>();
        foreach (bool ex in new[] { true, false })
        // id 宽度由模板格式决定：DIALOGEX 恒为 4 字节，经典 DLGTEMPLATE 恒为 2 字节。
        // 旧实现两类都试 4/2，经典模板会先命中「id4」，把 class 的 0xFFFF 吃掉，
        // 表现为 id=0xFFFE0002、class="取消"、title 空——闭合校验仍然通过，语义却是错的。
        foreach (int idSize in new[] { ex ? 4 : 2 })
        foreach (int itemPad in new[] { 0, 4 })
        foreach (var fontMode in new[] { DialogFontMode.Always, DialogFontMode.IfStyleFlag, DialogFontMode.Compact, DialogFontMode.None })
        foreach (int headerPad in new[] { 0, 4 })
            list.Add(new DialogLayoutVariant(ex, idSize, itemPad, fontMode, headerPad));
        return list;
    }
}

public sealed class DialogParseException : Exception
{
    public DialogParseException(string message) : base(message) { }
}

/// <summary>某个对话框资源的校准结果。</summary>
public sealed record DialogCalibration(
    string ResourceKey,
    uint DataRva,
    uint Size,
    DialogLayoutVariant? Variant,
    bool Verified,
    int ItemCount,
    string Detail)
{
    public string Status => Verified ? "已校准" : "未校准";
}
