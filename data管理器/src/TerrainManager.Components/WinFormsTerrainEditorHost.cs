using System.Windows.Forms;

namespace TerrainMapManager.App;

/// <summary>默认宿主实现：标准 WinForms 对话框与消息框。</summary>
public sealed class WinFormsTerrainEditorHost : ITerrainEditorHost
{
    private readonly Func<IWin32Window?> _owner;

    public WinFormsTerrainEditorHost(Func<IWin32Window?> owner)
    {
        _owner = owner;
    }

    public void Info(string title, string message)
        => MessageBox.Show(_owner(), message, title, MessageBoxButtons.OK, MessageBoxIcon.Information);

    public void Warn(string title, string message)
        => MessageBox.Show(_owner(), message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    public void Error(string title, string message)
        => MessageBox.Show(_owner(), message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);

    public bool Confirm(string title, string message)
        => MessageBox.Show(_owner(), message, title, MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    public TerrainLeaveDecision AskLeave(string title, string message)
    {
        var result = MessageBox.Show(_owner(), message, title, MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        return result switch
        {
            DialogResult.Yes => TerrainLeaveDecision.Save,
            DialogResult.No => TerrainLeaveDecision.KeepDraft,
            _ => TerrainLeaveDecision.Cancel,
        };
    }

    public string? PickImageFile(string title)
    {
        using var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "图片文件|*.jpg;*.jpeg;*.png;*.bmp|所有文件|*.*",
            CheckFileExists = true,
        };
        return dialog.ShowDialog(_owner()) == DialogResult.OK ? dialog.FileName : null;
    }

    public string? PickPngSavePath(string suggestedFileName)
    {
        using var dialog = new SaveFileDialog
        {
            Title = "导出地形图为 PNG（只读导出，不改动任何原始资源）",
            FileName = suggestedFileName,
            Filter = "PNG 图片|*.png",
        };
        return dialog.ShowDialog(_owner()) == DialogResult.OK ? dialog.FileName : null;
    }

    public void RequestReloadProject() { }
}
