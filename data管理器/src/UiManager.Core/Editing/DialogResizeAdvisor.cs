using UiManager.Core.Dialogs;
using UiManager.Core.Scenes;

namespace UiManager.Core.Editing;

public sealed record ResizeRisk(string Level, string Message, bool Blocked);

/// <summary>对话框尺寸变更的风险评估：运行时覆盖、DS_CENTER、int16 上限。</summary>
public static class DialogResizeAdvisor
{
    public static ResizeRisk Assess(DialogResource resource, UiNode? node, short newCx, short newCy)
    {
        if (newCx <= 0 || newCy <= 0)
            return new ResizeRisk("error", "尺寸必须为正整数。", true);
        if (newCx > 32767 || newCy > 32767)
            return new ResizeRisk("error", "超出 DLU 的 int16 上限（32767）。", true);

        if (node?.Coverage is RuntimeCoverage.MovedByCode or RuntimeCoverage.RebuiltByCode)
            return new ResizeRisk("warning",
                "该对话框在运行时会被引擎代码重排（MoveWindow/SetWindowPos），改尺寸可能看不到效果。", false);

        var template = resource.Template;
        if (template != null && (template.Style & 0x00000800) != 0)
            return new ResizeRisk("warning",
                "该对话框使用 DS_CENTER，尺寸变化后居中位置会重算，所有控件视觉上会平移 Δ/2。", false);

        return new ResizeRisk("ok", "尺寸变更可用；贴右/贴下的控件会随边缘平移。", false);
    }
}
