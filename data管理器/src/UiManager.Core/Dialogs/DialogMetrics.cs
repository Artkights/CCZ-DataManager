using System.Drawing;

namespace UiManager.Core.Dialogs;

/// <summary>
/// 对话框基准单位：1 DLU 对应的像素数。<b>各向异性</b>——x 用 baseUnitX，y 用 baseUnitY。
/// <para>
/// Win32 对话框管理器的换算是固定的，引擎无法干预：
/// <code>xPixel = MulDiv(xDLU, baseUnitX, 8);  yPixel = MulDiv(yDLU, baseUnitY, 8)</code>
/// 其中 <c>MAKELONG(baseUnitX, baseUnitY) = GetDialogBaseUnits()</c>。
/// </para>
/// <para>
/// 本机实测（96 DPI、DPI-unaware 进程，与 Ekd5.exe 同一口径）：
/// <c>GetDialogBaseUnits() = 0x00100008</c> → baseUnitX=8、baseUnitY=16
/// ⇒ <b>逻辑像素下 x = 1.0 px/DLU，y = 2.0 px/DLU</b>。
/// </para>
/// <para>
/// 早先工具用的「各向同性 2.25 px/DLU」来自把 <c>GetStockObject(SYSTEM_FONT)</c> 的
/// TEXTMETRIC（tmAveCharWidth=6、tmHeight=12）除以 4 和 8，两个除数都错：
/// 正确除数都是 8，且取值来源必须是 <c>GetDialogBaseUnits()</c>，不是系统字体度量。
/// </para>
/// </summary>
public readonly record struct DialogBaseUnit(double X, double Y)
{
    /// <summary>96 DPI 下 GetDialogBaseUnits() 的低 16 位（本机实测）。</summary>
    public const int BaseUnitX96 = 8;

    /// <summary>96 DPI 下 GetDialogBaseUnits() 的高 16 位（本机实测）。</summary>
    public const int BaseUnitY96 = 16;

    /// <summary>96 DPI 逻辑像素下的系统基准单位：x=1.0、y=2.0 px/DLU。</summary>
    public static readonly DialogBaseUnit System96 = new(BaseUnitX96 / 8.0, BaseUnitY96 / 8.0);

    /// <summary>直接由 GetDialogBaseUnits() 的返回值构造（逻辑像素口径）。</summary>
    public static DialogBaseUnit FromBaseUnits(int baseUnitX, int baseUnitY) =>
        new(baseUnitX / 8.0, baseUnitY / 8.0);

    /// <summary>逻辑像素 → 画布像素（× 界面缩放）。</summary>
    public DialogBaseUnit Scale(double factor) => new(X * factor, Y * factor);

    /// <summary>
    /// 画布像素口径 = 系统基准单位 × 界面缩放。
    /// <paramref name="fontPoint"/> 保留仅为兼容旧调用：经典 DLGTEMPLATE（无内嵌字体）
    /// 的换算只取决于系统基准单位，与模板字号无关，故此处忽略它。
    /// </summary>
    public static DialogBaseUnit FromImageScale(double imageScale, double fontPoint = 9) =>
        System96.Scale(imageScale <= 0 ? 1.0 : imageScale);

    /// <summary>显式指定的各向同性换算（仅用于历史数据/人工覆盖）。</summary>
    public static DialogBaseUnit FromDluScale(double dlu) => new(dlu, dlu);

    /// <summary>显式指定的各向异性换算（画布像素口径）。</summary>
    public static DialogBaseUnit FromDluScale(double dluX, double dluY) => new(dluX, dluY);

    /// <summary>相对 96 DPI 系统基准的横向倍率（%）。</summary>
    public double DpiPercent => X / (BaseUnitX96 / 8.0) * 100.0;

    public int ToPxX(int dlu) => (int)Math.Round(dlu * X, MidpointRounding.AwayFromZero);
    public int ToPxY(int dlu) => (int)Math.Round(dlu * Y, MidpointRounding.AwayFromZero);
    public short FromPxX(int px) => (short)Math.Round(px / X, MidpointRounding.AwayFromZero);
    public short FromPxY(int px) => (short)Math.Round(px / Y, MidpointRounding.AwayFromZero);

    public override string ToString() => $"{X:0.###}×{Y:0.###} px/DLU";
}

public static class DialogMetrics
{
    /// <summary>
    /// 由 <c>GetDialogBaseUnits()</c> 的两个分量换算（Core 不依赖 GDI）。
    /// <b>注意</b>：参数是 base unit，不是字体度量——tmAveCharWidth/tmHeight 与之不同。
    /// </summary>
    public static DialogBaseUnit FromBaseUnits(int baseUnitX, int baseUnitY) =>
        DialogBaseUnit.FromBaseUnits(baseUnitX, baseUnitY);

    public static Rectangle ToPixels(int x, int y, int cx, int cy, DialogBaseUnit unit) =>
        new(unit.ToPxX(x), unit.ToPxY(y), Math.Max(1, unit.ToPxX(cx)), Math.Max(1, unit.ToPxY(cy)));

    public static (short X, short Y, short Cx, short Cy) FromPixels(Rectangle rect, DialogBaseUnit unit) =>
        (unit.FromPxX(rect.X), unit.FromPxY(rect.Y),
         unit.FromPxX(Math.Max(1, rect.Width)), unit.FromPxY(Math.Max(1, rect.Height)));

    /// <summary>对话框客户区尺寸（不含边框/标题栏）。</summary>
    public static Size ClientSize(DialogTemplate template, DialogBaseUnit unit) =>
        new(Math.Max(1, unit.ToPxX(template.Cx)), Math.Max(1, unit.ToPxY(template.Cy)));
}
