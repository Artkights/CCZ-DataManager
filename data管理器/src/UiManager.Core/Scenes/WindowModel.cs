namespace UiManager.Core.Scenes;

/// <summary>
/// 引擎主窗口客户区尺寸模型（静态反汇编定案，非推断）。
/// <para>RVA <c>0x0753CD</c>：<c>SystemParametersInfoA(SPI_GETWORKAREA=0x30)</c> 取工作区，
/// 宽高各按 <c>((n/16)+1)*16</c> 取整，再与 640×480 取大（<c>0x07540D</c> / <c>0x07541A</c>）。</para>
/// <para>RVA <c>0x07ED10</c>：<c>SetWindowPos(hwnd,0,0,0,W,H,SWP_NOMOVE|SWP_NOZORDER)</c> 迭代，
/// 把 <c>(W-客户宽)</c> / <c>(H-客户高)</c> 补回请求尺寸，直到 <c>GetClientRect</c> 恰好等于 (W,H)。</para>
/// <para>因此主窗口客户区恒等于 <see cref="Width"/>×<see cref="Height"/>（逻辑像素，EXE 无 DPI 感知声明）。
/// 全部对话框以该窗口为父窗口（全局 <c>[0x4B6A68]</c>，唯一写入点 RVA <c>0x0753C1</c>），
/// 故模板 x/y 即相对其客户区原点；呈现路径 <c>fn_07C966 → BitBlt</c> 为 1:1 同坐标，无拉伸无居中。</para>
/// </summary>
public sealed record WindowModel(int Width, int Height, string Source)
{
    public const int MinWidth = 640;
    public const int MinHeight = 480;

    /// <summary>按引擎算法由工作区推导主窗口客户区尺寸。</summary>
    public static WindowModel FromWorkArea(int workAreaWidth, int workAreaHeight, string source = "workarea")
    {
        int w = RoundUp16(workAreaWidth);
        int h = RoundUp16(workAreaHeight);
        return new WindowModel(Math.Max(w, MinWidth), Math.Max(h, MinHeight), source);
    }

    /// <summary>固定尺寸（用于复现指定机器或离线比对）。</summary>
    public static WindowModel Fixed(int width, int height, string source = "fixed") =>
        new(Math.Max(1, width), Math.Max(1, height), source);

    /// <summary>引擎取整方式：<c>(n/16 + 1) * 16</c>——n 为 16 的倍数时仍会再 +16。</summary>
    public static int RoundUp16(int n) => ((n / 16) + 1) * 16;

    /// <summary>引擎最小客户区（工作区小于此值时仍按此值）。</summary>
    public static WindowModel Minimum => new(MinWidth, MinHeight, "engine-minimum");

    public override string ToString() => $"{Width}×{Height}（{Source}）";
}
