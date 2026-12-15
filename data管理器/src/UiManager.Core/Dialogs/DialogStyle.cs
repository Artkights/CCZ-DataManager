namespace UiManager.Core.Dialogs;

/// <summary>
/// 对话框模板 style 位判定（DLGTEMPLATE.style，Windows 对话框管理器语义）。
/// 摆放真值只来自这里：引擎自身不 reposition 任何弹出对话框（35 处 SetWindowPos / 全部 MoveWindow
/// 调用点已逐个核对，无一作用于弹出对话框本体），因此 Windows 默认摆放即实机摆放。
/// </summary>
public static class DialogStyle
{
    public const uint DsAbsAlign = 0x0001;   // 模板 x,y 为屏幕绝对坐标
    public const uint DsCenter = 0x0800;      // 在属主窗口上居中，忽略模板 x,y
    public const uint WsChild = 0x40000000;   // 子窗口，x,y 相对父窗口客户区

    /// <summary>DS_CENTER：Windows 在属主窗口上居中，模板 x/y 被忽略。</summary>
    public static bool HasDsCenter(uint style) => (style & DsCenter) != 0;

    /// <summary>DS_ABSALIGN：模板 x,y 相对屏幕原点，而非属主客户区。</summary>
    public static bool HasDsAbsAlign(uint style) => (style & DsAbsAlign) != 0;

    /// <summary>WS_CHILD：子对话框，x,y 相对父窗口客户区。</summary>
    public static bool IsChild(uint style) => (style & WsChild) != 0;

    /// <summary>模板 x,y 的基准描述（用于审计输出）。</summary>
    public static string OriginOf(uint style) =>
        IsChild(style) ? "parent-client"
        : HasDsAbsAlign(style) ? "screen-absolute"
        : "owner-client";
}
