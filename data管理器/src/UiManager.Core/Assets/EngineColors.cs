using System.Drawing;

namespace UiManager.Core.Assets;

/// <summary>引擎烘焙进 E5/DLL 位图的透明色键（BMP 字节序 FF 00 F7）。</summary>
public static class EngineColors
{
    public static readonly Color TransparentKey = Color.FromArgb(247, 0, 255);

    public const string TransparentKeyHex = "0x00F700FF";
}
