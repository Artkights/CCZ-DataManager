using System.Windows.Forms;

namespace DataManager.App;

/// <summary>「更新检查」顶级页的接入：标签、视图切换与启动自动检查。</summary>
public sealed partial class MainForm
{
    private readonly UpdateCheckPanel _updateCheckPanel = new() { Visible = false };
    internal const string UpdateTabKey = "__update";
    private bool _updateAutoCheckStarted;

    private void InitializeUpdateCheckPanel()
    {
        _updateCheckPanel.StatusChanged += (_, e) => SetStatus(e.Message, e.Error);
        _updateCheckPanel.ApplyRequested += (_, path) => ApplyUpdateAndRestart(path);
    }

    /// <summary>更新检查是独立顶级页；左侧导航隐藏，右侧显示更新面板。</summary>
    private void ShowUpdateView()
    {
        _businessEditor.Visible = false;
        _imageEditor.Visible = false;
        _grid.Visible = false;
        _engineDetail.Visible = false;
        _engineSubTabs.Visible = false;
        _constantPanel.Visible = false;
        _battleFormulaPanel.Visible = false;
        _transformPanel.Visible = false;
        _rangeHost.Visible = false;
        _terrainHost.Visible = false;
        _engineItemAssignments.Visible = false;
        _engineSelectorAssignments.Visible = false;
        _engineJobAssignments.Visible = false;
        _enginePersonAssignments.Visible = false;
        _engineFilterHost.Visible = false;
        _resourcePreview.Visible = false;
        _entityList.Visible = false;
        _quickLookup.Visible = false;
        _updateCheckPanel.Visible = true;
        _updateCheckPanel.BringToFront();
        _updateCheckPanel.Bind(Application.ProductVersion.Split('+')[0]);
        SetStatus("更新检查：可手动检查，或在启动时自动检查。");
    }

    /// <summary>启动时触发一次后台自动检查（仅一次）。</summary>
    private void StartAutoUpdateCheck()
    {
        if (_updateAutoCheckStarted) return;
        _updateAutoCheckStarted = true;
        _ = RunAutoUpdateCheckAsync();
    }

    private async Task RunAutoUpdateCheckAsync()
    {
        try
        {
            await Task.Yield();
            await _updateCheckPanel.AutoCheckAsync();
        }
        catch (Exception ex)
        {
            SetStatus("更新检查失败：" + ex.Message, true);
        }
    }

    private void ApplyUpdateAndRestart(string newExePath)
    {
        if (!UpdateApplier.TryApply(newExePath, out var message))
        {
            SetStatus(message, true);
            MessageBox.Show(this, message, "更新安装", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        SetStatus(message);
        Application.Exit();
    }

    internal UpdateCheckPanel UpdatePanelForSmokeTest => _updateCheckPanel;
}
