using System.Drawing;

namespace TerrainMapManager.App;

/// <summary>宿主提供的对话框出口；独立工具与 data管理器 各给一份实现，面板本身不直接弹窗。</summary>
public interface ITerrainEditorHost
{
    void Info(string title, string message);
    void Warn(string title, string message);
    void Error(string title, string message);

    /// <summary>是/否确认（默认“否”）。</summary>
    bool Confirm(string title, string message);

    /// <summary>离开前的三态选择：写回 / 仅留草稿 / 取消。</summary>
    TerrainLeaveDecision AskLeave(string title, string message);

    /// <summary>选择一张新底图；取消返回 null。</summary>
    string? PickImageFile(string title);

    /// <summary>选择 PNG 导出路径；取消返回 null。</summary>
    string? PickPngSavePath(string suggestedFileName);

    /// <summary>宿主重新载入整个工程（可选）。</summary>
    void RequestReloadProject();
}

public enum TerrainLeaveDecision
{
    Save,
    KeepDraft,
    Cancel,
}
